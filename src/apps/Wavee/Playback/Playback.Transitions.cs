// ── Playback/Playback.Transitions.cs ─────────────────────────────────────────────────────────────────────────────────
// The reducer's transition arms: the gapless hand-off and the next-row arm, the device reload, the video host switch
// and its recovery, the launch restore, remote volume and queue writes, autoplay, the play report — plus the pure
// planners the host feeds them (the inbound load, the queue uid, the shuffle order) and the pure host gates
// (MediaSwitch, SeekGate, GaplessJoinClock, DeviceRecoveryPlan), moved here from Playback.cs §4
//
// Role: CORE
// Owner: G
// Wave: gap batch B3 (+ B3c: the queue follow gate, the repeat-context wrap row, the kept user queue, the radio station,
//       the Connect intake order, a controller's queue splice, the uid book; + R4-1: context paging, the queue forward to
//       a foreign owner, the superseding inbound load, update_context's reshuffle, the queue announce)
// Budget: 1,000 lines
// Spec: gap register G-070/071/073/074/075/076/078/079/080/100/108/112/140/141/142/143, G-242/244/245/246/248;
//       decisions D4 and D13; WP-5.Q's asks (follow after a drain, `Queue.WrapIndex`, radio through the one context path,
//       0.2.9's keep-the-queue)
//
// A NAMED PARTIAL OF `Playback.cs`, declared when the reducer passed 30 % over its 1,790-line budget. The same CORE
// contract as the parent file, and nothing looser: no clock (every input carries its frame stamp), no I/O, no
// allocation after warm-up, no LINQ and no closures, UI thread only (C1). Every arm here mutates `State` in place and
// fills effect SLOTS; `Playback.Host.cs` executes them. The only table reads are the ones `Queue` already makes plus
// a row's flag word (`KindOfRow`) and an episode row's progress (`EpisodeStartOf`), all UI-thread column loads.
//
// THE TRACK BOUNDARY, AS ONE PICTURE (D4 — the pump's butt-join is kept; the reducer follows it):
//
//   load A ──▶ Prefetch(next)            warm only: head, mirrors, key — no ring, no decoder
//   pump: EndingSoon(A) ──▶ PrepareNext(B)  the full open, inside fade + 8 s
//   queue/shuffle/repeat changes the next row ──▶ PrepareNext(B′) (the pump replaces the slot) or CancelPrepared
//   pump: HandedOff(A, B) ──▶ cursor → B, epoch n → n+1, NO Load, Adopt(n → n+1)   the voice is already live
//   pump: Ended(A) with nothing prepared ──▶ Advance: the HARD-CUT fallback, a Load in the same drain
//
// A hand-off naming a row the queue no longer puts next is the wrong track in the listener's ear: the reducer hard-cuts
// to the truth instead of labelling the wrong one.

using System.Globalization;

using FluentGpu.Foundation;

using RemoteCmd = Wavee.Spotify.Decode.RemoteCmd;
using PlayerSignal = Wavee.Spotify.Decode.PlayerSignal;
using RepeatMode = Wavee.Spotify.Decode.RepeatMode;

namespace Wavee;

public static partial class Playback
{
    // ── 1. the play report (G-076 registration, G-079 play log) ────────────────────────────────────────────────────

    /// <summary>What a Step reports to play registration. Flags, because a hand-off both ENDS one registration and
    /// STARTS the next in one Step; the host consumes them in declaration order (a seek and a pause belong to the
    /// registration that is closing, the start to the one opening).</summary>
    [Flags]
    public enum PlayEvents : byte { None = 0, Seeked = 1, Paused = 2, Resumed = 4, Ended = 8, Started = 16 }

    /// <summary>Why a registration opened or closed — gabo's <c>reason_start</c> / <c>reason_end</c> words
    /// (<see cref="ReasonText"/>).</summary>
    public enum PlayReason : byte { None, ClickRow, TrackDone, ForwardButton, BackButton, PlayButton, Remote, EndPlay, TrackError, Logout }

    /// <summary>The report slot. Unlike every other slot it is a SEQUENCE, not a latest-wins value — a registration
    /// that ended must be closed before the next one opens — so the host drains it after EVERY Step, not once per
    /// drain, and <see cref="Effects.Any"/> deliberately does not read it.</summary>
    public struct PlayReport
    {
        public PlayEvents Events;
        /// <summary>The row whose registration closed, and the one that opened.</summary>
        public EntityId EndedId, StartedId;
        /// <summary>The context the opening registration plays from.</summary>
        public EntityId Context;
        public PlayReason EndReason, StartReason;
        public int EndPosMs, StartPosMs, SeekFromMs, SeekToMs, PausePosMs, ResumePosMs;
        /// <summary>The opening row's duration as the deck knows it (0 = not yet stated).</summary>
        public int DurationMs;
    }

    /// <summary>The wire word for a reason (gabo's vocabulary, 0.2.9's <c>RawCoreStreamProjection</c>).</summary>
    public static string ReasonText(PlayReason reason) => reason switch
    {
        PlayReason.ClickRow => "clickrow",
        PlayReason.TrackDone => "trackdone",
        PlayReason.ForwardButton => "fwdbtn",
        PlayReason.BackButton => "backbtn",
        PlayReason.PlayButton => "playbtn",
        PlayReason.Remote => "remote",
        PlayReason.EndPlay => "endplay",
        PlayReason.TrackError => "trackerror",
        PlayReason.Logout => "logout",
        _ => "",
    };

    /// <summary>Where autoplay stands for the current context (G-080). <see cref="Requested"/>: asked, the context has
    /// not run out yet; <see cref="Waiting"/>: the context ran out and the deck waits for the answer;
    /// <see cref="Exhausted"/>: the host declined or found nothing, so the next run-out simply ends;
    /// <see cref="Deferred"/>: the host could not ask (offline, or the session refused), so the next
    /// <see cref="InputKind.SessionOnline"/> asks again.</summary>
    public enum AutoplayPhase : byte { None, Requested, Waiting, Exhausted, Deferred }

    // ── 2. the launch restore point (G-078) ────────────────────────────────────────────────────────────────────────

    /// <summary>One persisted queue row: its identity and its edge (item id, provider, bucket), never a slot.</summary>
    public readonly record struct RestoreRow(EntityId Id, QueueEdge Edge);

    /// <summary>What the shell persists to put the deck back at launch: identities and numbers, never a slot (slots do
    /// not survive a process). Restored PAUSED, AUDIO-FIRST and WITHOUT CLAIMING (<see cref="Input.Restore"/>).
    /// <para><paramref name="Rows"/> is the queue itself, in reading order (history · now-playing · user queue · next
    /// up), when the document carried it; <c>null</c> for a point the reducer's state produced (<see cref="Of"/>) or a
    /// document written before rows were persisted — the HOST attaches rows, and <see cref="CursorIndex"/> indexes
    /// THEM when they are present. The array compares by reference, so a persisted point is compared through the
    /// document's shape (<c>Shell.SessionDeck.Same</c>), never through record equality.</para>
    /// <para><paramref name="ContextUrl"/> is the lexicon url a DJ deck plays from (plan-dj D4; null for every other context): the
    /// restore resolves the session from it before the list's own attributes are read again.</para></summary>
    public readonly record struct RestorePoint(
        EntityId Track, EntityId Context, int CursorIndex, int PositionMs, int DurationMs, bool Shuffle, RepeatMode Repeat,
        RestoreRow[]? Rows = null, string? ContextUrl = null)
    {
        public bool IsEmpty => Track.IsEmpty;
        /// <summary>The document carried the queue's rows, not just the deck.</summary>
        public bool HasRows => Rows is { Length: > 0 };

        /// <summary>The point a state persists. Empty unless the deck is OURS to restore: a foreign device's mirrored
        /// row (or the one it left behind) is not this device's session and must not come back as one.</summary>
        /// <para>An AI DJ narration on the deck is never the point (its <c>wavee:tts:</c> clip is this session's): the point is the track
        /// it belongs to, from its start, as Previous would land (<see cref="Dj.NarrationSkipTarget"/>); none when that row is gone.</para>
        public static RestorePoint Of(in State s, long nowMs)
        {
            if (!s.HasCurrent || !s.CurrentId.IsPlayable || !Ownership.ShowsLocalNowPlaying(in s.Own, hasLocalSession: true)) return default;
            bool shuffle = s.Locks.Holding ? s.Locks.HeldShuffle : s.Shuffle;   // the user's own modes
            RepeatMode repeat = s.Locks.Holding ? s.Locks.HeldRepeat : s.Repeat;
            if (!s.ClipCurrent) return new(s.CurrentId, s.Context, s.Cursor.Index, s.Position(nowMs), s.DurationMs, shuffle, repeat);
            int track = Dj.NarrationSkipTarget(Queue.Rows, s.Cursor.Index, forward: false);
            EntityRef row = track >= 0 ? Queue.RefAt(track) : default;
            if (row.IsNone || !row.Id.IsPlayable || Dj.IsNarrationId(row.Id)) return default;
            int duration = row.Kind == EntityKind.Track && Entities.Current is { } scope && (uint)row.Slot < (uint)scope.Tracks.Count
                ? new Track(row.Slot).DurationMs : 0;
            return new(row.Id, s.Context, track, 0, duration, shuffle, repeat);
        }
    }

    // ── 3. the inbound load planner (G-071 host half, G-070) ───────────────────────────────────────────────────────

    /// <summary>The pure decisions behind turning a controller's <c>play</c> / <c>transfer</c> (or a local "play this
    /// context") into a queue and a start: which row, from where, paused or not. The host owns the table writes; this
    /// owns the rules, so each is one assertion.</summary>
    public static class RemotePlan
    {
        /// <summary>How many already-played context rows the queue keeps before the start row (Previous has somewhere
        /// to go; a 10,000-row playlist started at row 9,000 does not become 9,000 history rows).</summary>
        public const int HistoryCap = 50;

        /// <summary>The most rows one context load lands in the queue. The rest is a resolve's next page, which is the
        /// context queue's job (owner Q), not this planner's.</summary>
        public const int MaxRows = 500;

        /// <summary>The first context row a layout keeps as history in front of <paramref name="start"/> (#215): the WHOLE
        /// context when it fits in <see cref="MaxRows"/>, so a repeat-context wrap reaches its first row and a shuffle covers
        /// every row (a context started at row 60 used to lose rows 0-9 for good); otherwise as many as fit, and never fewer
        /// than <see cref="HistoryCap"/>. PURE.</summary>
        public static int HistoryFrom(int start, int length)
            => Math.Max(0, Math.Min(start - HistoryCap, length - MaxRows));

        /// <summary>The row an inbound load starts at: the uid, then the uri, then the index — 0.2.9's order. -1 when
        /// none of the three names a row in <paramref name="tracks"/>.</summary>
        public static int StartIndex(Spotify.Decode.ClusterBuffer text, ReadOnlySpan<Spotify.Decode.ClusterTrack> tracks,
            TextRef uid, TextRef uri, int index)
        {
            if (!uid.IsEmpty)
            {
                ReadOnlySpan<byte> want = text.Utf8(uid);
                for (int k = 0; k < tracks.Length; k++)
                    if (!tracks[k].Uid.IsEmpty && text.Utf8(tracks[k].Uid).SequenceEqual(want)) return k;
            }
            if (!uri.IsEmpty)
            {
                ReadOnlySpan<byte> want = text.Utf8(uri);
                for (int k = 0; k < tracks.Length; k++)
                    if (text.Utf8(tracks[k].Uri).SequenceEqual(want)) return k;
            }
            return (uint)index < (uint)tracks.Length ? index : -1;
        }

        /// <summary>Is the load asked to start paused? A play says so itself (<c>initially_paused</c>); a transfer
        /// restores the remote's own pause unless <c>restore_paused: "kill"</c> forces play.</summary>
        public static bool StartsPaused(in Spotify.Decode.RemoteLoad load)
            => load.Kind == RemoteCmd.Transfer ? load.HasPlayback && load.Paused && !load.ForcePlay : load.InitiallyPaused;

        /// <summary>Where the load starts, in ms. A transfer resumes the remote's position, EXTRAPOLATED by the time
        /// since its stamp when it was playing and asked for it (<c>restore_position: "extrapolate"</c>) — without that
        /// a transfer replays the seconds the handshake took. A play starts at its <c>seek_to</c>, else 0.</summary>
        public static long StartPositionMs(in Spotify.Decode.RemoteLoad load, long unixNowMs)
        {
            if (load.Kind != RemoteCmd.Transfer) return Math.Max(0, load.SeekToMs);
            if (!load.HasPlayback) return 0;
            long at = Math.Max(0, load.PositionAsOfMs);
            if (load.Extrapolate && !StartsPaused(in load) && load.TimestampMs > 0 && unixNowMs > load.TimestampMs)
                at += (long)((unixNowMs - load.TimestampMs) * (load.Speed > 0 ? load.Speed : 1.0));
            return at;
        }

        /// <summary>The wire's provider word → the queue's provenance. Missing or unknown reads as the context.</summary>
        public static QueueProvider ProviderOf(ReadOnlySpan<byte> provider)
            => provider.SequenceEqual("queue"u8) ? QueueProvider.Queue
             : provider.SequenceEqual("autoplay"u8) ? QueueProvider.Autoplay
             : QueueProvider.Context;

        /// <summary>Does a context uri name something autoplay can continue? Albums, playlists, artists, shows and the
        /// collection do; an infinite context (a station, a radio, autoplay itself) pages instead. A bare track or
        /// episode "context" — a card's single-row play — continues too: Spotify's own clients keep going with the
        /// seed's track/episode station (<see cref="StationUri"/> shows the shape; the request itself sends the bare
        /// uri as <c>context_uri</c> and the server resolves the station server-side, G-080).</summary>
        /// <summary>Does a controller's <c>play</c> ask for the row's MUSIC VIDEO? Its context metadata carries
        /// <c>"is_single_track_video_content": "true"</c> (the desktop's "song videos" play, all.saz 1831). Reads the raw JSON
        /// object in place; allocation-free. PURE.</summary>
        public static bool SingleTrackVideo(ReadOnlySpan<byte> contextMetadataJson)
        {
            if (contextMetadataJson.IsEmpty) return false;
            var r = new System.Text.Json.Utf8JsonReader(contextMetadataJson);
            try
            {
                if (!r.Read() || r.TokenType != System.Text.Json.JsonTokenType.StartObject) return false;
                while (r.Read() && r.TokenType == System.Text.Json.JsonTokenType.PropertyName)
                {
                    bool hit = r.ValueTextEquals("is_single_track_video_content"u8);
                    if (!r.Read()) return false;
                    if (hit) return r.TokenType == System.Text.Json.JsonTokenType.True
                        || (r.TokenType == System.Text.Json.JsonTokenType.String && r.ValueTextEquals("true"u8));
                    r.Skip();
                }
            }
            catch (System.Text.Json.JsonException) { }
            return false;
        }

        /// <summary>Does a context's metadata pick VIDEO FIRST? Its <c>session_control.selected_signals</c> (the list's chosen session chip, as
        /// a controller's play or a context-resolve states it) names <see cref="PlaylistVideo.VideoFirstSignal"/> — Spotify's "Video" chip.
        /// Reads the raw JSON object in place; allocation-free. PURE.</summary>
        public static bool VideoFirstSignals(ReadOnlySpan<byte> contextMetadataJson)
        {
            if (contextMetadataJson.IsEmpty) return false;
            var r = new System.Text.Json.Utf8JsonReader(contextMetadataJson);
            try
            {
                if (!r.Read() || r.TokenType != System.Text.Json.JsonTokenType.StartObject) return false;
                while (r.Read() && r.TokenType == System.Text.Json.JsonTokenType.PropertyName)
                {
                    bool hit = r.ValueTextEquals("session_control.selected_signals"u8);
                    if (!r.Read()) return false;
                    if (hit) return r.TokenType == System.Text.Json.JsonTokenType.String && !r.ValueIsEscaped
                        && PlaylistVideo.NamesVideoFirst(r.ValueSpan);
                    r.Skip();
                }
            }
            catch (System.Text.Json.JsonException) { }
            return false;
        }

        public static bool AutoplayContinues(ReadOnlySpan<byte> contextUri)
            => contextUri.Length > 0
               && contextUri.IndexOf(":station:"u8) < 0 && contextUri.IndexOf(":radio:"u8) < 0
               && contextUri.IndexOf(":autoplay"u8) < 0
               && (contextUri.IndexOf(":album:"u8) >= 0 || contextUri.IndexOf(":playlist:"u8) >= 0
                   || contextUri.IndexOf(":artist:"u8) >= 0 || contextUri.IndexOf(":show:"u8) >= 0
                   || contextUri.IndexOf(":collection"u8) >= 0 || contextUri.IndexOf(":track:"u8) >= 0
                   || contextUri.IndexOf(":episode:"u8) >= 0);

        /// <summary>The station a "Start radio" seed plays — song radio <c>spotify:station:track:&lt;id&gt;</c>, artist
        /// radio <c>spotify:station:artist:&lt;id&gt;</c> — resolved like any other context. "" for a seed with no Spotify
        /// station (an episode, a local file, a module row, a text-form id). Cold: one string per user action.</summary>
        public static string StationUri(EntityId seed)
            => seed.Provider == EntityProvider.Spotify && seed.Form == EntityForm.Gid && !seed.IsPrerelease
               && (seed.Kind is EntityKind.Track or EntityKind.Artist)
                ? "spotify:station:" + seed.Text.Substring("spotify:".Length)
                : "";

        /// <summary>The seed uri "Start radio" resolves through <c>inspiredby-mix</c> (G-251): the literal
        /// <c>spotify:track:&lt;id&gt;</c> (song radio) or <c>spotify:artist:&lt;id&gt;</c> (artist radio). "" for a seed
        /// with no Spotify radio (an episode, a local file, a module row, a text-form id) — the same seeds
        /// <see cref="StationUri"/> refuses. Cold: one string per user action.</summary>
        public static string RadioSeedUri(EntityId seed)
            => seed.Provider == EntityProvider.Spotify && seed.Form == EntityForm.Gid && !seed.IsPrerelease
               && (seed.Kind is EntityKind.Track or EntityKind.Artist)
                ? seed.Text
                : "";

        /// <summary>Does a resolved radio PARK behind the deck (0.2.9 <c>StartRadioAsync</c>: the current track keeps
        /// playing, the radio becomes what follows it and the context it plays from) or PLAY at once from its first row?
        /// It parks only while THIS device has a row on the deck that is live in a host — playing, paused or loading, and
        /// not parked after an end or a restore — and <paramref name="deckIsLiveRow"/> says the queue still holds that
        /// row (there is nothing to lay the radio behind otherwise). A foreign owner, an idle deck and an ended queue all
        /// play the radio through the one context path instead. PURE.</summary>
        public static bool RadioParks(in State s, bool deckIsLiveRow)
            => s.RoutesLocal && s.HasCurrent && !s.Parked && deckIsLiveRow
               && s.Phase is Phase.Playing or Phase.Paused or Phase.Loading;

        /// <summary>Lay a radio BEHIND the deck (G-251): the live rows up to and including <paramref name="deck"/> are kept
        /// (history re-bucketed, the deck row NowPlaying — the reducer's cursor still names the row it is on, so nothing
        /// reloads), then the user's still-waiting <see cref="KeptQueue"/> rows (0.2.9's user queue drained before its
        /// context), then the radio's rows as Context NextUp — EXCEPT a radio row that is the deck's own recording: song
        /// radio leads with its seed, and the seed is what is playing, so it would play twice in a row. Rows past the
        /// output are dropped and an unrepresentable target (0) is skipped. Answers the rows written, with
        /// <paramref name="dropped"/> the radio rows left out for being the deck; −1, with nothing written, when the deck
        /// is not a live row or does not fit. PURE.</summary>
        public static int RadioAfterCurrent(ReadOnlySpan<int> livePacked, ReadOnlySpan<QueueEdge> liveRows, int deck,
            ReadOnlySpan<int> keptPacked, ReadOnlySpan<QueueEdge> keptRows,
            ReadOnlySpan<int> radioPacked, ReadOnlySpan<QueueEdge> radioRows,
            Span<int> packedOut, Span<QueueEdge> rowsOut, out int dropped)
        {
            dropped = 0;
            int cap = Math.Min(packedOut.Length, rowsOut.Length);
            if ((uint)deck >= (uint)liveRows.Length || deck >= livePacked.Length || deck >= cap || livePacked[deck] <= 0) return -1;
            int n = 0;
            for (int k = 0; k < deck; k++)
                Put(livePacked[k], liveRows[k] with { Bucket = (byte)QueueBucket.History }, packedOut, rowsOut, ref n);
            int current = livePacked[deck];
            Put(current, liveRows[deck] with { Bucket = (byte)QueueBucket.NowPlaying }, packedOut, rowsOut, ref n);
            for (int k = 0; k < keptPacked.Length && k < keptRows.Length && n < cap; k++)
                Put(keptPacked[k], keptRows[k] with { Bucket = (byte)QueueBucket.UserQueue }, packedOut, rowsOut, ref n);
            for (int k = 0; k < radioPacked.Length && k < radioRows.Length && n < cap; k++)
            {
                if (radioPacked[k] == current) { dropped++; continue; }
                Put(radioPacked[k], radioRows[k] with { Bucket = (byte)QueueBucket.NextUp }, packedOut, rowsOut, ref n);
            }
            return n;
        }

        /// <summary>The user's queued rows a NEW CONTEXT keeps (0.2.9 <c>PlaybackSession.SetContext</c>, whose
        /// <c>keepUserQueue</c> is true for every local and inbound play): each row still WAITING in the user queue — after
        /// the deck, "Next in queue" by provenance (<see cref="Queue.SectionOf"/>) — in its order, with its item id and
        /// provider, re-bucketed UserQueue. They land straight after the new deck row and ahead of the new context's
        /// continuation, because 0.2.9's user queue drained before its context did. A queued row already played (history,
        /// or the deck row itself), a context row and an autoplay row do not survive. A TRANSFER keeps none: it brings the
        /// remote's own queue (0.2.9 <c>SetTransferredContext(clearUserQueue: true)</c>), so the host never asks.
        /// <para>The deck is read off the queue's OWN buckets (<see cref="Queue.Divider"/> without a cursor): the host
        /// follows the queue to the reducer's cursor at the end of every drain and writes a consistent run with every load,
        /// so the NowPlaying row is the deck even while a play the host just posted has not been folded yet. Returns the
        /// rows written, capped by the shorter output.</para></summary>
        public static int KeptQueue(ReadOnlySpan<int> packed, ReadOnlySpan<QueueEdge> rows, Span<int> packedOut, Span<QueueEdge> rowsOut)
        {
            int divider = Queue.Divider(rows, -1);
            int cap = Math.Min(packedOut.Length, rowsOut.Length), n = 0;
            for (int i = divider + 1; i < rows.Length && i < packed.Length && n < cap; i++)
            {
                if (packed[i] <= 0 || !Queue.IsUpcoming(rows, divider, i) || Queue.SectionOf(in rows[i]) != QueueSection.Queue) continue;
                packedOut[n] = packed[i];
                rowsOut[n] = rows[i] with { Bucket = (byte)QueueBucket.UserQueue };
                n++;
            }
            return n;
        }

        /// <summary>A play that lands the context that is ALREADY playing: the same id, not a radio parked behind the deck
        /// (that path never comes here) and not an empty id. The autoplay tail survives such a play; any other drops it.</summary>
        public static bool SameContext(EntityId landing, EntityId current)
            => !landing.IsEmpty && landing.Equals(current);

        /// <summary>The autoplay rows a play KEEPS: when <paramref name="sameContext"/>, every still-upcoming row the
        /// Autoplay provider appended, in its order, re-bucketed NextUp — they land after the new context run, where the
        /// reducer's Refill finds them and does not ask for the same context's autoplay again (seven asks in 15 s, each
        /// after a track change, 2026-09-17). A different context, a transfer or a radio keeps none. Returns the rows
        /// written, capped by the shorter output. PURE.</summary>
        public static int KeptAutoplay(ReadOnlySpan<int> packed, ReadOnlySpan<QueueEdge> rows, bool sameContext, Span<int> packedOut, Span<QueueEdge> rowsOut)
        {
            if (!sameContext) return 0;
            int divider = Queue.Divider(rows, -1);
            int cap = Math.Min(packedOut.Length, rowsOut.Length), n = 0;
            for (int i = divider + 1; i < rows.Length && i < packed.Length && n < cap; i++)
            {
                if (packed[i] <= 0 || !Queue.IsUpcoming(rows, divider, i) || Queue.SectionOf(in rows[i]) != QueueSection.Autoplay) continue;
                packedOut[n] = packed[i];
                rowsOut[n] = rows[i] with { Bucket = (byte)QueueBucket.NextUp };
                n++;
            }
            return n;
        }

        /// <summary>Lay a context the caller already HOLDS (a page's visible order, one track) out as the queue, in reading
        /// order: the rows before <paramref name="start"/> as history (<see cref="HistoryFrom"/>), the start row on the deck,
        /// the <see cref="KeptQueue"/> rows, the rest of the context as next up, then the <see cref="KeptAutoplay"/> tail —
        /// at most <see cref="MaxRows"/> and the outputs' length. An unrepresentable packed target (0) is skipped. Answers
        /// the rows written and the deck row's index in <paramref name="deck"/>; −1, with nothing written, when the start
        /// row itself is not representable.</summary>
        public static int Layout(ReadOnlySpan<int> context, int start, ReadOnlySpan<int> keptPacked, ReadOnlySpan<QueueEdge> keptRows,
            ReadOnlySpan<int> tailPacked, ReadOnlySpan<QueueEdge> tailRows, Span<int> packedOut, Span<QueueEdge> rowsOut, out int deck)
        {
            deck = -1;
            int cap = Math.Min(Math.Min(packedOut.Length, rowsOut.Length), MaxRows);
            if ((uint)start >= (uint)context.Length || context[start] <= 0 || cap == 0) return 0;
            int n = 0;
            for (int k = HistoryFrom(start, context.Length); k < start && n < cap - 1; k++)
                Put(context[k], ContextRow(QueueBucket.History), packedOut, rowsOut, ref n);
            deck = n;
            Put(context[start], ContextRow(QueueBucket.NowPlaying), packedOut, rowsOut, ref n);
            for (int k = 0; k < keptPacked.Length && k < keptRows.Length && n < cap; k++)
                Put(keptPacked[k], keptRows[k], packedOut, rowsOut, ref n);
            for (int k = start + 1; k < context.Length && n < cap; k++)
                Put(context[k], ContextRow(QueueBucket.NextUp), packedOut, rowsOut, ref n);
            for (int k = 0; k < tailPacked.Length && k < tailRows.Length && n < cap; k++)
                Put(tailPacked[k], tailRows[k], packedOut, rowsOut, ref n);
            return n;
        }

        /// <summary>One splitmix64 step, advancing <paramref name="state"/> in place. PURE.</summary>
        public static ulong NextMix(ref ulong state)
        {
            state += 0x9E3779B97F4A7C15UL;
            ulong z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>Build a uniform random sample of up to <paramref name="maxContext"/> valid rows from
        /// <paramref name="context"/> for a shuffled play (#397), keeping <paramref name="start"/> on the deck (or
        /// picking a uniform random valid row when <paramref name="start"/> &lt; 0). Writes ALL valid indices of
        /// <paramref name="context"/> into <paramref name="pool"/>: <c>pool[0]</c> is <paramref name="chosenStart"/>,
        /// <c>pool[1..sampledCount)</c> are the other rows entering the initial queue window in uniform random order,
        /// and <c>pool[sampledCount..validCount)</c> are the remaining rows in uniform random order (ready to page in as
        /// the queue drains). Returns the total valid row count (0 when nothing playable or an explicit
        /// <paramref name="start"/> is invalid). PURE, allocation-free.</summary>
        public static int SampleContext(ReadOnlySpan<int> context, int start, int maxContext, ulong seed,
            Span<int> pool, out int sampledCount, out int chosenStart)
        {
            sampledCount = 0;
            chosenStart = -1;
            if (maxContext <= 0 || context.IsEmpty || pool.Length < context.Length) return 0;
            int valid = 0, startAt = -1;
            for (int i = 0; i < context.Length; i++)
            {
                if (context[i] <= 0) continue;
                if (i == start) startAt = valid;
                pool[valid++] = i;
            }
            if (valid == 0) return 0;
            if (start >= 0)
            {
                if (startAt < 0) return 0;
                (pool[0], pool[startAt]) = (pool[startAt], pool[0]);
            }
            else
            {
                int pick = (int)(NextMix(ref seed) % (ulong)valid);
                (pool[0], pool[pick]) = (pool[pick], pool[0]);
            }
            chosenStart = pool[0];
            if (valid > 2) ShuffleOrder.Permute(pool.Slice(1, valid - 1), seed);
            sampledCount = Math.Min(valid, maxContext);
            return valid;
        }

        /// <summary>A context page's <c>next_page_url</c> → the spclient path that answers it (G-242), the way librespot's
        /// <c>get_next_page</c> reads it: an <c>hm://</c> ident is the same path on spclient, an <c>https://</c> url loses its
        /// host, a bare path is kept. "" for no url. Cold: one string per page.</summary>
        public static string PageRoute(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            if (url.StartsWith("hm://", StringComparison.Ordinal)) return "/" + url["hm://".Length..].TrimStart('/');
            if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                int slash = url.IndexOf('/', "https://".Length);
                return slash < 0 ? "" : url[slash..];
            }
            return url[0] == '/' ? url : "/" + url;
        }

        static QueueEdge ContextRow(QueueBucket bucket) => new(0, (byte)QueueProvider.Context, (byte)bucket);

        static void Put(int target, QueueEdge row, Span<int> packed, Span<QueueEdge> rows, ref int n)
        {
            if (target <= 0) return;
            packed[n] = target;
            rows[n] = row;
            n++;
        }
    }

    /// <summary>The server-minted queue item id (<c>ProvidedTrack.uid</c>) packed into <see cref="QueueEdge.ItemId"/>
    /// and back (G-075). A 16-lowercase-hex uid (the autoplay tail's shape) is exactly 64 bits and packs; anything else
    /// answers 0 here, so a round trip is always EXACT — and <see cref="UidBook"/> keeps the shapes that do not pack.</summary>
    public static class QueueUid
    {
        public const int Chars = 16;

        public static ulong ItemIdOf(ReadOnlySpan<byte> uid)
        {
            if (uid.Length != Chars) return 0;
            ulong v = 0;
            for (int i = 0; i < Chars; i++)
            {
                int c = uid[i];
                int nibble = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
                if (nibble < 0) return 0;
                v = (v << 4) | (uint)nibble;
            }
            return v;
        }

        /// <summary>Write the uid back; 0 characters for "no uid" or a buffer under <see cref="Chars"/>.</summary>
        public static int Format(ulong itemId, Span<char> into)
        {
            if (itemId == 0 || into.Length < Chars) return 0;
            for (int i = Chars - 1; i >= 0; i--)
            {
                into[i] = "0123456789abcdef"[(int)(itemId & 0xF)];
                itemId >>= 4;
            }
            return Chars;
        }
    }

    /// <summary>The order of a shuffled "next up" run (G-080). Pure over spans, seeded by the caller (the core reads no
    /// clock and no RNG). Owner Q's Wave-5 <c>QueueOrder</c> in <c>Entities/Queue.cs</c> is the eventual home of this
    /// rule; until it lands the host shuffles through here.</summary>
    public static class ShuffleOrder
    {
        /// <summary>Fisher–Yates over <paramref name="order"/>, driven by a splitmix64 stream from
        /// <paramref name="seed"/>: the same seed always yields the same order, and nothing is allocated.</summary>
        public static void Permute(Span<int> order, ulong seed)
        {
            ulong x = seed;
            for (int i = order.Length - 1; i > 0; i--)
            {
                x += 0x9E3779B97F4A7C15UL;
                ulong z = x;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                z ^= z >> 31;
                int j = (int)(z % (ulong)(i + 1));
                (order[i], order[j]) = (order[j], order[i]);
            }
        }

        /// <summary>RE-LAY THE WHOLE CONTEXT around the deck (#215), as Spotify's players do. Shuffle ON puts every other row
        /// of the context, the ones already played included, after the deck in a fresh random order with the current track
        /// first (librespot <c>connect/src/state/options.rs:84-100</c> and <c>shuffle_vec.rs:59-90</c>; go-librespot
        /// <c>tracks/tracks.go:431-472</c>; librespot-java <c>StateWrapper.java:1379-1400</c>). Shuffle OFF puts the context
        /// back in its own order (<paramref name="savedRefs"/> / <paramref name="savedRows"/>, saved when it was shuffled) and
        /// the deck back at its place in it: the rows before it are history again, the rows after it next up (librespot
        /// <c>connect/src/state/handle.rs:12-35</c>; go-librespot <c>tracks/tracks.go:474-485</c>).
        /// <para>Only CONTEXT rows move. A row already played that the context did not provide (a queued row, an autoplay
        /// row) stays history; the user's waiting queue stays straight after the deck; the autoplay tail stays last, so a
        /// suggestion is never shuffled into the context. A context row the saved order does not hold (a page fetched since
        /// the shuffle) follows the saved ones, in list order. Writes every row once into the outputs (the same count) and
        /// answers the deck's new index; −1, writing nothing, when the deck is not a row or an unshuffle has no saved order.
        /// <paramref name="taken"/> is scratch, at least as long as the rows. PURE, allocation-free.</para></summary>
        public static int Relay(ReadOnlySpan<int> refs, ReadOnlySpan<QueueEdge> rows, int deck, int contextStart, bool shuffle, ulong seed,
            ReadOnlySpan<int> savedRefs, ReadOnlySpan<QueueEdge> savedRows, Span<bool> taken, Span<int> order,
            Span<int> refsOut, Span<QueueEdge> rowsOut)
        {
            int count = rows.Length;
            if ((uint)deck >= (uint)count || refs.Length < count || taken.Length < count || order.Length < count
                || refsOut.Length < count || rowsOut.Length < count) return -1;
            if (!shuffle && savedRefs.IsEmpty) return -1;
            // Rows before the context on the deck (a parked radio's old context: Queue.ContextStart) stay where they are.
            int frozen = Math.Clamp(contextStart, 0, deck + 1);
            taken[..count].Clear();
            for (int i = 0; i < frozen; i++) taken[i] = true;
            taken[deck] = true;
            // The context rows other than the deck, in the order they will be laid: `order[0..m)` are row indices, and the
            // first `before` of them go behind the deck (an unshuffle only).
            int m = 0, before = 0;
            if (shuffle)
            {
                for (int i = frozen; i < count; i++)
                    if (i != deck && rows[i].Provider == (byte)QueueProvider.Context) order[m++] = i;
                Permute(order[..m], seed);
            }
            else
            {
                bool deckSeen = false;
                for (int k = 0; k < savedRefs.Length && k < savedRows.Length; k++)
                {
                    if (!deckSeen && refs[deck] == savedRefs[k] && rows[deck].ItemId == savedRows[k].ItemId) { deckSeen = true; continue; }
                    for (int i = 0; i < count; i++)
                    {
                        if (taken[i] || rows[i].Provider != (byte)QueueProvider.Context
                            || refs[i] != savedRefs[k] || rows[i].ItemId != savedRows[k].ItemId) continue;
                        taken[i] = true;
                        order[m++] = i;
                        if (!deckSeen) before++;
                        break;
                    }
                }
                if (!deckSeen) before = 0;               // the deck is not a row of the saved order: everything follows it
                for (int i = 0; i < count; i++)
                    if (!taken[i] && rows[i].Provider == (byte)QueueProvider.Context) { taken[i] = true; order[m++] = i; }
            }

            int n = 0;
            for (int i = 0; i < frozen; i++) Put(refs[i], rows[i], i == deck ? QueueBucket.NowPlaying : QueueBucket.History, refsOut, rowsOut, ref n);
            for (int i = frozen; i < deck; i++)           // history the context did not provide stays history
                if (rows[i].Provider != (byte)QueueProvider.Context) Put(refs[i], rows[i], QueueBucket.History, refsOut, rowsOut, ref n);
            for (int k = 0; k < before; k++) Put(refs[order[k]], rows[order[k]], QueueBucket.History, refsOut, rowsOut, ref n);
            int at = deck < frozen ? deck : n;
            if (deck >= frozen) Put(refs[deck], rows[deck], QueueBucket.NowPlaying, refsOut, rowsOut, ref n);
            for (int i = deck + 1; i < count; i++)        // the user's waiting queue, straight after the deck
                if (rows[i].Provider == (byte)QueueProvider.Queue) Put(refs[i], rows[i], QueueBucket.UserQueue, refsOut, rowsOut, ref n);
            for (int k = before; k < m; k++) Put(refs[order[k]], rows[order[k]], QueueBucket.NextUp, refsOut, rowsOut, ref n);
            for (int i = deck + 1; i < count; i++)        // the autoplay tail, last
                if (rows[i].Provider == (byte)QueueProvider.Autoplay) Put(refs[i], rows[i], QueueBucket.NextUp, refsOut, rowsOut, ref n);
            return n == count ? at : -1;
        }

        static void Put(int target, QueueEdge row, QueueBucket bucket, Span<int> refs, Span<QueueEdge> rows, ref int n)
        {
            refs[n] = target;
            rows[n] = row with { Bucket = (byte)bucket };
            n++;
        }

        /// <summary>Put the rows still ahead of the cursor back into the context's own order, in place: every saved
        /// row still present moves to the front in saved order, and a row the saved order never had (queued since the
        /// shuffle) keeps its place after them. Matches on the packed row AND its item id, because the same recording
        /// may sit in a context twice.</summary>
        public static void Unshuffle(ReadOnlySpan<int> savedRefs, ReadOnlySpan<QueueEdge> savedRows, Span<int> refs, Span<QueueEdge> rows)
        {
            int w = 0;
            for (int k = 0; k < savedRefs.Length && w < refs.Length; k++)
            {
                for (int j = w; j < refs.Length; j++)
                {
                    if (refs[j] != savedRefs[k] || rows[j].ItemId != savedRows[k].ItemId) continue;
                    (refs[w], refs[j]) = (refs[j], refs[w]);
                    (rows[w], rows[j]) = (rows[j], rows[w]);
                    w++;
                    break;
                }
            }
        }

        /// <summary>Reshuffle the upcoming CONTEXT NextUp rows after <paramref name="deck"/> in place (#397) so a newly
        /// appended context page mixes uniformly into the remaining context window. History, the deck, the user's waiting
        /// queue and any autoplay tail stay untouched. PURE, allocation-free.</summary>
        public static void ShuffleUpcomingContext(Span<int> refs, Span<QueueEdge> rows, int deck, ulong seed, Span<int> positions)
        {
            int count = rows.Length;
            if ((uint)deck >= (uint)count || refs.Length < count) return;
            int m = 0;
            for (int i = deck + 1; i < count; i++)
                if (rows[i].Bucket == (byte)QueueBucket.NextUp && rows[i].Provider == (byte)QueueProvider.Context) positions[m++] = i;
            for (int i = m - 1; i > 0; i--)
            {
                int j = (int)(RemotePlan.NextMix(ref seed) % (ulong)(i + 1));
                int a = positions[i], b = positions[j];
                (refs[a], refs[b]) = (refs[b], refs[a]);
                (rows[a], rows[b]) = (rows[b], rows[a]);
            }
        }
    }

    // ── 3b. the Connect intake: the uid book, the controller's queue splice, arrival order (B3c) ────────────────────

    /// <summary>The official <c>q&lt;n&gt;</c> uids of custom-queued rows: one counter per player activation, increasing
    /// across contexts, restarting at <c>q0</c> on a re-activation; a track queued twice gets two uids. A <c>q&lt;n&gt;</c>
    /// that ARRIVED booked (<c>set_queue</c>, a transfer, a cluster row) raises the counter past it, so a minted uid can never
    /// duplicate a live one and make a <c>next_track</c> / remove / reorder ambiguous. Pure; UI thread only (the
    /// <see cref="UidBook"/>'s).</summary>
    public sealed class QueueUidCounter
    {
        long _next;

        /// <summary>The next uid, <c>q&lt;n&gt;</c>; the counter moves on.</summary>
        public string Next() => string.Concat("q", (_next++).ToString(CultureInfo.InvariantCulture));

        /// <summary>A uid that is live somewhere else: <c>q&lt;n&gt;</c> lifts the counter above <c>n</c>; any other shape is ignored.</summary>
        public void NoteBooked(ReadOnlySpan<char> uid)
        {
            if (uid.Length > 1 && uid[0] == 'q' && long.TryParse(uid[1..], NumberStyles.None, CultureInfo.InvariantCulture, out long n)
                && n >= _next && n < long.MaxValue) _next = n + 1;
        }

        /// <inheritdoc cref="NoteBooked(ReadOnlySpan{char})"/>
        public void NoteBooked(ReadOnlySpan<byte> uid)
        {
            if (uid.Length > 1 && uid[0] == (byte)'q' && long.TryParse(uid[1..], NumberStyles.None, CultureInfo.InvariantCulture, out long n)
                && n >= _next && n < long.MaxValue) _next = n + 1;
        }

        /// <summary>A fresh activation (a claim or takeover): back to <c>q0</c>. The caller re-seeds from the live rows.</summary>
        public void Reset() => _next = 0;
    }

    /// <summary>Every queue row's server uid, kept EXACT whatever its shape (G-075). A 16-hex uid packs into the item id
    /// itself (<see cref="QueueUid"/>); a context row's 20-hex uid does not fit 64 bits and a user-queue row's short
    /// <c>q2</c> is not hex (both captured, <c>set-queue-52.json</c>), so those get a locally minted item id and their text
    /// is kept here — and every shape echoes back in PutState as the controller sent it. The same text answers the same
    /// item id, so a controller re-sending its queue keeps the rows' identities. UI thread only; <see cref="Retain"/> after
    /// each queue write keeps it to the live rows. Allocates one string per new booked uid, never on a lookup.
    ///
    /// <para>A uid names a context TRACK, not a queue slot: an owner repeating its context lists the same tracks, with the
    /// same uids, once per lap, and the same row can sit in its history and its next tracks. The mirror books each further
    /// row carrying a uid under (uid, occurrence) (<see cref="ItemIdOf(ReadOnlySpan{byte}, int)"/>), so every row has its own
    /// item id and still echoes the uid the owner sent.</para></summary>
    public sealed class UidBook
    {
        /// <summary>The longest uid kept; a longer one is not a uid and answers 0 ("no uid").</summary>
        public const int MaxChars = 64;

        readonly Dictionary<ulong, string> _text = new();
        readonly Dictionary<ulong, ulong> _byHash = new();
        readonly Dictionary<(ulong Hash, int Occurrence), ulong> _repeats = new();
        readonly Dictionary<ulong, (ulong Hash, int Occurrence)> _repeatOf = new();
        readonly Dictionary<ulong, string> _queuedBy = new();
        readonly QueueUidCounter _counter = new();

        /// <summary>How many uids are kept as text.</summary>
        public int Count => _text.Count;

        /// <summary>Book a row this device queues (Add to queue, Play next, a controller's <c>add_to_queue</c> with no uid):
        /// a freshly minted item id under the next <c>q&lt;n&gt;</c>, whose text echoes back in PutState. Never 0.</summary>
        public ulong MintQueued()
        {
            ulong minted = Queue.MintItemIds(1);
            string uid = _counter.Next();
            _text[minted] = uid;
            _byHash[Hash(uid)] = minted;
            return minted;
        }

        /// <summary>A fresh activation: the counter restarts at <c>q0</c> and is lifted above every <c>q&lt;n&gt;</c> still
        /// booked on a live row, so the restart can never duplicate one.</summary>
        public void ReseedCounter(ReadOnlySpan<QueueEdge> live)
        {
            _counter.Reset();
            for (int i = 0; i < live.Length; i++)
                if (_text.TryGetValue(live[i].ItemId, out string? text)) _counter.NoteBooked(text);
        }

        /// <summary>Keep what the owner stated as <c>queued_by</c> for a queued row it sent ("" when it stated none): the row is
        /// then NOT this device's own, whatever its provenance (<see cref="QueueAttribution"/>).</summary>
        public void NoteQueuedBy(ulong itemId, string carried) { if (itemId != 0) _queuedBy[itemId] = carried; }

        /// <summary>Did an owner send <paramref name="itemId"/> (its <c>queued_by</c> is <paramref name="carried"/>, "" when it
        /// stated none)? False for a row queued here, and for no row at all.</summary>
        public bool TryQueuedBy(ulong itemId, out string carried)
        {
            if (itemId != 0 && _queuedBy.TryGetValue(itemId, out string? stated)) { carried = stated; return true; }
            carried = "";
            return false;
        }

        /// <summary>The item id a row with <paramref name="uid"/> is stored under: the packed value for a 16-hex uid, the
        /// id already booked for the same text, else a freshly minted one (never 0). 0 for an empty or oversized uid.</summary>
        public ulong ItemIdOf(ReadOnlySpan<byte> uid)
        {
            if (uid.IsEmpty || uid.Length > MaxChars) return 0;
            _counter.NoteBooked(uid);                        // a booked q<n> lifts the mint above itself
            ulong packed = QueueUid.ItemIdOf(uid);
            if (packed != 0 && !_text.ContainsKey(packed)) return packed;
            ulong hash = Hash(uid);
            if (_byHash.TryGetValue(hash, out ulong known) && _text.TryGetValue(known, out string? same) && Same(same, uid))
                return known;
            ulong minted = Queue.MintItemIds(1);
            _text[minted] = System.Text.Encoding.UTF8.GetString(uid);
            _byHash[hash] = minted;                          // a colliding hash re-points; the older id keeps its text
            return minted;
        }

        /// <summary>The item id of a row whose <paramref name="uid"/> other rows of the same queue carry too.
        /// <paramref name="occurrence"/> says which of them it is, counted outward from the deck: 0 the first in the next
        /// tracks (the same id as <see cref="ItemIdOf(ReadOnlySpan{byte})"/>), 1, 2, ... the later laps, −1, −2, ... the
        /// history from the newest back. The same (text, occurrence) answers the same id, so a refreshed mirror keeps its
        /// rows' identities; the id's booked text is the uid itself, so every lap echoes back as the owner spelled it. A
        /// controller naming the uid (<see cref="FindByHash"/>) finds occurrence 0, the nearest row ahead.</summary>
        public ulong ItemIdOf(ReadOnlySpan<byte> uid, int occurrence)
        {
            if (occurrence == 0) return ItemIdOf(uid);
            if (uid.IsEmpty || uid.Length > MaxChars) return 0;
            _counter.NoteBooked(uid);
            var key = (Hash(uid), occurrence);
            if (_repeats.TryGetValue(key, out ulong known) && _text.TryGetValue(known, out string? same) && Same(same, uid))
                return known;
            ulong minted = Queue.MintItemIds(1);
            _text[minted] = System.Text.Encoding.UTF8.GetString(uid);
            _repeats[key] = minted;                          // a colliding hash re-points; the older id keeps its text
            _repeatOf[minted] = key;
            return minted;
        }

        /// <summary>The item id a BOOKED uid is stored under, from the FNV-1a of its text (what a decoded command carries
        /// instead of a string), or 0. Never mints: a controller naming a uid we never booked finds nothing.</summary>
        public ulong FindByHash(ulong hash)
            => hash != 0 && _byHash.TryGetValue(hash, out ulong id) && _text.ContainsKey(id) ? id : 0;

        /// <summary>Write the uid <paramref name="itemId"/> was stored from: its booked text, else the packed 16-hex form.
        /// 0 characters for "no uid" or a buffer too short.</summary>
        public int Format(ulong itemId, Span<char> into)
        {
            if (itemId == 0) return 0;
            if (!_text.TryGetValue(itemId, out string? text)) return QueueUid.Format(itemId, into);
            if (text.Length > into.Length) return 0;
            text.AsSpan().CopyTo(into);
            return text.Length;
        }

        /// <summary>The uid <paramref name="itemId"/> was BOOKED from, as the controller spelled it, or null when it was not
        /// booked (a packed 16-hex uid, a locally minted id, 0). No allocation: the booked string itself (G-240's window).</summary>
        public string? TextOf(ulong itemId) => itemId != 0 && _text.TryGetValue(itemId, out string? text) ? text : null;

        /// <summary>Forget every booked uid no live (or held) row carries any more. The held rows are a whole context (Liked
        /// Songs: thousands), each booked once: they are looked up, never scanned per booked uid.</summary>
        public void Retain(ReadOnlySpan<QueueEdge> live, ReadOnlySpan<ulong> extra = default)
        {
            HashSet<ulong>? held = null;
            if (extra.Length > 0 && _text.Count > 0)
            {
                held = new HashSet<ulong>(extra.Length);
                foreach (ulong id in extra) held.Add(id);
            }
            // Removal while enumerating is defined for Dictionary (it never invalidates the enumerator).
            foreach (KeyValuePair<ulong, string> entry in _text)
            {
                bool present = held is not null && held.Contains(entry.Key);
                for (int i = 0; i < live.Length && !present; i++) present = live[i].ItemId == entry.Key;
                if (present) continue;
                _text.Remove(entry.Key);
                ulong hash = Hash(entry.Value);
                if (_byHash.TryGetValue(hash, out ulong id) && id == entry.Key) _byHash.Remove(hash);
                if (_repeatOf.Remove(entry.Key, out var key) && _repeats.TryGetValue(key, out ulong lap) && lap == entry.Key)
                    _repeats.Remove(key);
            }
            foreach (KeyValuePair<ulong, string> entry in _queuedBy)
            {
                bool present = false;
                for (int i = 0; i < live.Length && !present; i++) present = live[i].ItemId == entry.Key;
                if (!present) _queuedBy.Remove(entry.Key);
            }
        }

        public void Clear()
        {
            _text.Clear();
            _byHash.Clear();
            _repeats.Clear();
            _repeatOf.Clear();
            _queuedBy.Clear();
            _counter.Reset();
        }

        static bool Same(string text, ReadOnlySpan<byte> utf8)
        {
            if (text.Length != utf8.Length) return false;
            for (int i = 0; i < utf8.Length; i++) if (text[i] != utf8[i]) return false;
            return true;
        }

        // FNV-1a over the uid's characters; a uid is ASCII, so the byte and char forms hash alike.
        static ulong Hash(ReadOnlySpan<byte> utf8)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < utf8.Length; i++) { h ^= utf8[i]; h *= 1099511628211UL; }
            return h;
        }

        static ulong Hash(string text)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < text.Length; i++) { h ^= (byte)text[i]; h *= 1099511628211UL; }
            return h;
        }
    }

    /// <summary>A controller's rows spliced in BEHIND the deck (<c>set_queue</c>, <c>update_context</c> — G-074): the live
    /// rows up to and including <paramref name="deck"/> are kept (history and the current row, re-bucketed as such, so the
    /// reducer's cursor still names the row it is on and nothing reloads), and everything after is replaced by the given
    /// rows in reading order — user-queued rows (provider Queue) first, then the continuation, each in the order given.
    /// Rows past the output are dropped and an unrepresentable target (0) is skipped. Answers the rows written; −1, with
    /// nothing written, when the deck is not a live row or does not fit. PURE.</summary>
    public static int SpliceQueue(ReadOnlySpan<int> livePacked, ReadOnlySpan<QueueEdge> liveRows, int deck,
        ReadOnlySpan<int> nextPacked, ReadOnlySpan<QueueEdge> nextRows, Span<int> packedOut, Span<QueueEdge> rowsOut)
    {
        int cap = Math.Min(packedOut.Length, rowsOut.Length);
        if ((uint)deck >= (uint)liveRows.Length || deck >= livePacked.Length || deck >= cap) return -1;
        for (int i = 0; i <= deck; i++)
        {
            packedOut[i] = livePacked[i];
            rowsOut[i] = liveRows[i] with { Bucket = (byte)(i < deck ? QueueBucket.History : QueueBucket.NowPlaying) };
        }
        int n = deck + 1;
        for (int pass = 0; pass < 2; pass++)
            for (int k = 0; k < nextPacked.Length && k < nextRows.Length && n < cap; k++)
            {
                bool user = nextRows[k].Provider == (byte)QueueProvider.Queue;
                if (nextPacked[k] <= 0 || user != (pass == 0)) continue;
                packedOut[n] = nextPacked[k];
                rowsOut[n] = nextRows[k] with { Bucket = (byte)(user ? QueueBucket.UserQueue : QueueBucket.NextUp) };
                n++;
            }
        return n;
    }

    /// <summary>What a host-side Connect intake carries.</summary>
    public enum IntakeKind : byte { None, Load, Queue }

    /// <summary>One Connect intake the glue hands the host rather than the mailbox: a <c>play</c> / <c>transfer</c> body
    /// (<see cref="Load"/>) or a <c>set_queue</c> / <c>update_context</c> body (<see cref="Rows"/>), with the command that
    /// carried it and the pooled buffer its text and rows live in. <see cref="Ahead"/> is how many mailbox items it still
    /// waits behind.</summary>
    public struct Intake
    {
        public IntakeKind Kind;
        public Spotify.Decode.RemoteCommand Command;
        public Spotify.Decode.RemoteLoad Load;
        public Spotify.Decode.RemoteQueue Rows;
        public Spotify.Decode.ClusterBuffer? Buffer;
        public uint Epoch;
        public int Ahead;
    }

    /// <summary>ARRIVAL ORDER between the Connect mailbox and the host's own intakes (B3c). The glue fills both from one
    /// dealer thread, and a phone's "play, then pause" must reach the reducer in that order — draining the mailbox first
    /// applied the pause to the deck before the play and left the play playing. So an intake records how many mailbox items
    /// were already WAITING when it arrived (read under the host's gate, so no drain dequeue is in flight), the drain counts
    /// every item it takes, and the intake is taken once that many have gone — or when the mailbox is empty. A newer load
    /// supersedes an older one still waiting (its claim is repeated by the newer one); the queue is bounded and drops its
    /// oldest. An item the mailbox itself dropped on overflow is not counted, which can only delay an intake. PURE: the caller
    /// holds the gate; <paramref name="release"/> gets every buffer this lets go of.</summary>
    public sealed class IntakeQueue(Action<Spotify.Decode.ClusterBuffer> release)
    {
        /// <summary>How many intakes wait at most; the oldest goes first.</summary>
        public const int Depth = 8;

        readonly Intake[] _items = new Intake[Depth];
        int _head, _count;

        public int Count => _count;

        /// <summary>Is an inbound play / transfer waiting? A newer load supersedes one whose resolve is still in flight
        /// (G-244, <see cref="SupersedesHold"/>).</summary>
        public bool HasLoad
        {
            get
            {
                for (int i = 0; i < _count; i++) if (_items[(_head + i) % Depth].Kind == IntakeKind.Load) return true;
                return false;
            }
        }

        /// <summary>An intake arrived with <paramref name="pending"/> mailbox items already waiting.</summary>
        public void Arrive(in Intake intake, int pending)
        {
            if (_count == Depth)
            {
                Release(ref _items[_head]);
                _head = (_head + 1) % Depth;
                _count--;
            }
            ref Intake slot = ref _items[(_head + _count) % Depth];
            slot = intake;
            slot.Ahead = Math.Max(0, pending);
            _count++;
        }

        /// <summary>The drain took one mailbox item: every waiting intake is one item closer.</summary>
        public void Taken()
        {
            for (int i = 0; i < _count; i++) _items[(_head + i) % Depth].Ahead--;
        }

        /// <summary>The oldest intake, when it is due before the next mailbox item — or at all, once the mailbox is empty.</summary>
        public bool TryTake(bool mailboxEmpty, out Intake intake)
        {
            if (_count == 0 || (!mailboxEmpty && _items[_head].Ahead > 0)) { intake = default; return false; }
            intake = _items[_head];
            _items[_head] = default;
            _head = (_head + 1) % Depth;
            _count--;
            return true;
        }

        /// <summary>Let every waiting intake go.</summary>
        public void Clear()
        {
            for (int i = 0; i < _count; i++) Release(ref _items[(_head + i) % Depth]);
            _head = 0;
            _count = 0;
        }

        void Release(ref Intake item)
        {
            if (item.Buffer is { } buffer) release(buffer);
            item = default;
        }
    }

    /// <summary>May the drain take mailbox items and later intakes? Not while an inbound load it already took is still
    /// resolving its context (<paramref name="holdSeq"/> is the context load in flight), up to <paramref name="holdUntilMs"/>:
    /// a verb that followed the load must land on the load, not on the deck before it. A load superseded meanwhile (a local
    /// play moved <paramref name="contextSeq"/> on) holds nothing. PURE.</summary>
    public static bool HoldsMailbox(long holdSeq, long contextSeq, long nowMs, long holdUntilMs)
        => holdSeq != 0 && holdSeq == contextSeq && nowMs < holdUntilMs;

    /// <summary>The longest an inbound context resolve holds the Connect mailbox back.</summary>
    public const int InboundHoldMs = 3_000;

    /// <summary>Does a NEWER inbound play / transfer end the hold an older one's resolve put on the mailbox (G-244)? It
    /// does, whenever the hold is live and a load is waiting: the older start is superseded (the host moves the context
    /// sequence on, so its <c>StartContext</c> drops), and the items that arrived between the two loads fold in arrival
    /// order — before the newer load, on the deck it replaces — instead of waiting out the 3 s and then letting the older
    /// load play briefly. PURE.</summary>
    public static bool SupersedesHold(long holdSeq, long contextSeq, long nowMs, long holdUntilMs, bool loadWaiting)
        => loadWaiting && HoldsMailbox(holdSeq, contextSeq, nowMs, holdUntilMs);

    /// <summary>Does a controller's body that just replaced the rows behind the deck get SHUFFLED while shuffle is on
    /// (G-245)? <c>update_context</c> yes — it restates the context in its own order, and the saved unshuffle order becomes
    /// that order. <c>set_queue</c> no — the controller sends the order it wants played, already shuffled or not. PURE.</summary>
    public static bool ReshufflesAfter(RemoteCmd kind, bool shuffling) => shuffling && kind == RemoteCmd.UpdateContext;

    // ── 4. which host a row plays on (G-141) ───────────────────────────────────────────────────────────────────────

    /// <summary>The kind a row loads as: the video host when the placement wants video AND the row carries one, the
    /// audio host for a local file and everything else (<see cref="MediaSwitch.KindOf"/>). A row with no slot — a
    /// foreign device's track not fetched yet — is audio.</summary>
    public static PlayableKind KindOfRow(EntityRef row, bool videoWanted)
    {
        if (row.IsNone || Entities.Current is null) return PlayableKind.Audio;
        if (row.Kind == EntityKind.Episode)
            return videoWanted && (new Episode(row.Slot).Flags & EpisodeFlags.Video) != 0 ? PlayableKind.Video : PlayableKind.Audio;
        if (row.Kind != EntityKind.Track) return PlayableKind.Audio;
        TrackTable t = Entities.Current.Tracks;
        if ((uint)row.Slot >= (uint)t.Count) return PlayableKind.Audio;
        uint flags = t.Flags[row.Slot];
        bool local = (flags & (uint)TrackFlags.Local) != 0 || t.Id[row.Slot].Provider == EntityProvider.Local;
        // A self-contained music video has its own manifest id and may carry no association flag (the deck's facts read the same).
        // …and a track a local video file is linked to as its version plays that file (Video.LocalVideos).
        bool hasVideo = (flags & (uint)TrackFlags.VideoMask) != 0 || !t.VideoGid[row.Slot].IsEmpty || Video.LocalVideos.IsLinked(t.Id[row.Slot]);
        return MediaSwitch.KindOf(videoWanted && hasVideo, local);
    }

    /// <summary>Is <paramref name="row"/> a local VIDEO file (<see cref="TrackFlags.LocalVideoFile"/>: its own file has a picture)? Such a row
    /// asks for its picture whatever the wish: <see cref="DeckKind"/> loads it on the video host and the deck turns the surface on for it
    /// (<see cref="LocalVideoWish"/>). The user's "audio only" holds while the row plays (the wish then reads false); the next load of a
    /// local video asks for its picture again.</summary>
    public static bool IsLocalVideoRow(EntityRef row)
    {
        if (row.IsNone || row.Kind != EntityKind.Track || Entities.Current is null) return false;
        TrackTable t = Entities.Current.Tracks;
        if ((uint)row.Slot >= (uint)t.Count) return false;
        // …and a Spotify track whose chosen default version is a video of mine ("Play by default": LocalLink.PlaysAsVideo).
        return (t.Flags[row.Slot] & (uint)TrackFlags.LocalVideoFile) != 0 || LocalLink.PlaysAsVideo(t.Id[row.Slot]);
    }

    /// <summary>The kind a row goes on the deck in: <see cref="KindOfRow"/> under the wish the deck will hold for it. A local video file
    /// is wanted as video (the deck turns the wish on as it lands); while the wish is on only for a local video
    /// (<see cref="State.VideoByLocal"/>) any other row reads it off, as it will once it lands. Every load and every next-row arm reads this,
    /// so a prepared splice never disagrees with the load that follows.</summary>
    static PlayableKind DeckKind(in State s, EntityRef row)
        => KindOfRow(row, IsLocalVideoRow(row) || (s.VideoWanted && !s.VideoByLocal));

    /// <summary>A row the user chose or the queue reached is on the deck (a Claim or an Advance): a local video file turns the video mode on
    /// for itself (the surface opens at the preferred placement, as a "watch" does) when nothing had it on; leaving local videos turns
    /// it off again when they were what turned it on, so the songs after one play as they did before it. A wish the user set is never
    /// touched.</summary>
    static void LocalVideoWish(ref State s, ref Effects fx)
    {
        if (IsLocalVideoRow(s.Current))
        {
            if (s.VideoWanted || s.Kind != PlayableKind.Video) return;
            VideoMode(ref s, ref fx, on: true);
            s.VideoByLocal = true;
        }
        else if (s.VideoByLocal)
        {
            VideoMode(ref s, ref fx, on: false);
        }
    }

    // ── 4b. which rows the deck may land on ────────────────────────────────────────────────────────────────────────

    /// <summary>May the deck land on <paramref name="row"/>? False for no row at all, and for a track the catalog has
    /// RULED unavailable with no release instant (<see cref="Track.Unplayable()"/> — withdrawn, region-locked, gone):
    /// its load can only fail, and a natural end that lands there strands the session on "3:33 / 0:00". An unruled
    /// row, a row with no slot yet (a foreign device's track), a slot from a retired scope and every episode are
    /// playable — a verdict nobody gave is not a verdict, and refusing to play what we merely have not asked about
    /// would empty a cold queue.</summary>
    public static bool RowPlayable(EntityRef row)
    {
        if (row.IsNone) return false;
        if (Entities.Current is null) return true;
        if (Spotify.Library.IsBanned(row.Id)) return false;
        if (row.Kind == EntityKind.Episode) return (new Episode(row.Slot).Flags & EpisodeFlags.Unplayable) == 0;
        if (row.Kind != EntityKind.Track) return true;
        var t = new Track(row.Slot);
        return !t.IsValid || !t.Unplayable();
    }

    /// <summary>The live queue's rows answered through <see cref="RowPlayable"/> — what the reducer hands
    /// <see cref="Queue.NextPlayable"/>. Stateless, so <c>default</c> is the instance.</summary>
    readonly struct LiveRows : Queue.IPlayableRows
    {
        public bool IsPlayable(int index) => RowPlayable(Queue.RefAt(index));
    }

    /// <summary>The live queue's row identities — what <see cref="Queue.SkipTarget"/> matches an inbound skip's uri against.</summary>
    readonly struct LiveRowIds : Queue.IRowIds
    {
        public EntityId IdAt(int index) => Queue.RefAt(index).Id;
    }

    // ── 5. the next row: prefetch at load, prepare in the endgame (G-112) ──────────────────────────────────────────

    /// <summary>The row a NATURAL end continues into, and its cursor: the queue's next PLAYABLE row (a ruled-dead row is
    /// stepped past, so the pump never prepares a stream that cannot open — the same walk <c>Advance</c> runs), the wrap
    /// row under repeat-context (<see cref="Queue.WrapIndex"/> — the first row the context itself provided; a context
    /// with a page still to fetch continues into that page instead, G-242), nothing under repeat-track (the same row
    /// reloads; there is nothing to hand off) or at the end. An autoplay row only while autoplay may continue the context
    /// (<see cref="AutoplayAllowed"/>, #215).</summary>
    static EntityRef NaturalNext(in State s, out QueueCursor cursor)
    {
        cursor = QueueCursor.None;
        if (s.Cursor.IsNone || s.Repeat == RepeatMode.Track) return default;
        int next = Queue.NextPlayable(Queue.Rows, default(LiveRows), s.Cursor.Index, forward: true,
                                      wrap: s.Repeat == RepeatMode.Context && !s.MorePages, AutoplayAllowed(in s), Queue.ContextStart);
        if (next < 0) return default;
        cursor = Queue.CursorOf(next);
        return Queue.RefAt(next);
    }

    /// <summary>Re-arm the pump's idea of the next row. Called on every load, on the endgame signal and whenever the
    /// queue, the shuffle or the repeat mode may have changed what comes next. Idempotent: the same row in the same arm
    /// state emits nothing. A spliceable next row (both sides on the audio host: Spotify audio or a local file,
    /// <see cref="MediaSwitch.AllowCrossfade"/>) is PREFETCHED until the endgame opens, then PREPARED; a row that stops
    /// being next cancels the prepared slot.</summary>
    static void ArmNext(ref State s, ref Effects fx)
    {
        QueueCursor nextCursor = QueueCursor.None;
        EntityRef next = s.RoutesLocal && s.HasCurrent && s.Phase is Phase.Loading or Phase.Playing or Phase.Paused
            ? NaturalNext(in s, out nextCursor)
            : default;
        PlayableKind nextKind = next.IsNone ? PlayableKind.Audio : GatedKind(in s, next, DeckKind(in s, next));
        EntityId id = !next.IsNone && MediaSwitch.AllowCrossfade(s.Kind, nextKind)
            ? next.Id
            : default;
        // The row after the next one is warmed too, forward only (a wrap row's successor is never past the deck row).
        EntityRef next2 = default;
        EntityId id2 = default;
        bool podcast = s.CurrentId.Kind == EntityKind.Episode;
        if (podcast && !s.EndingSoon) id = default;
        if (!podcast && !id.IsEmpty)
        {
            int at = Queue.NextPlayable(Queue.Rows, default(LiveRows), nextCursor.Index, forward: true, wrap: false, AutoplayAllowed(in s));
            if (at >= 0 && at != s.Cursor.Index)
            {
                EntityRef row = Queue.RefAt(at);
                if (MediaSwitch.AllowCrossfade(nextKind, GatedKind(in s, row, DeckKind(in s, row)))) { next2 = row; id2 = row.Id; }
            }
        }
        // A parked deck (a restore, a stop) warms what follows it but prepares nothing: there is no voice to join.
        bool prepare = !podcast && s.EndingSoon && !s.Parked && !id.IsEmpty;
        bool next2Changed = !id2.Equals(s.Next2Id);
        if (id.Equals(s.NextId) && prepare == s.NextArmed && !next2Changed) return;

        bool wasArmed = s.NextArmed;
        s.NextId = id;
        s.NextArmed = prepare;
        s.Next2Id = id2;
        fx.Prefetch = false;
        fx.Prefetch2 = false;
        if (!id2.IsEmpty && next2Changed)
        {
            fx.Prefetch2 = true;
            fx.Prefetch2Row = next2;
            fx.Prefetch2Id = id2;
        }
        if (id.IsEmpty || !prepare)
        {
            fx.PrepareNext = false;
            if (wasArmed) fx.CancelPrepared = true;
            if (id.IsEmpty) return;
            fx.Prefetch = true;
            fx.PrefetchRow = next;
            fx.PrefetchId = id;
            return;
        }
        // The pump replaces a slot holding another id, so a re-prepare needs no cancel in front of it.
        fx.CancelPrepared = false;
        fx.PrepareNext = true;
        fx.NextRow = next;
        fx.NextId = id;
        fx.NextKind = nextKind;
    }

    /// <summary>The pump dropped the join it had scheduled for the prepared row — a seek moved the playhead out from under the
    /// planned join frame (S-5, V-PA33). The prepared slot no longer leads anywhere, so the arm is forgotten and
    /// <see cref="ArmNext"/> runs again: with the endgame open it re-emits <see cref="Effects.PrepareNext"/> (an unarmed
    /// <c>NextArmed</c> never matches the wanted one, so the idempotence gate lets it through); before the endgame
    /// there is nothing to re-prepare and it emits nothing. Stale for any other load epoch.</summary>
    static void DoPrepareLost(ref State s, in Input i, ref Effects fx)
    {
        if (i.Epoch != s.LoadEpoch) return;
        s.NextArmed = false;
        ArmNext(ref s, ref fx);
    }

    /// <summary>The pump's endgame window opened for this load. Prepare the next row now — and, when the context is
    /// about to run out with nothing after it, ask for more EARLY — its next page when the host holds one (G-242), else
    /// autoplay — so the first new row can be prepared and joined gaplessly instead of cut in after a silence.</summary>
    static void DoEndingSoon(ref State s, ref Effects fx)
    {
        if (s.EndingSoon || !s.RoutesLocal) return;
        s.EndingSoon = true;
        // Under repeat-context a context still paging asks for its page first (NaturalNext does not wrap past it); autoplay
        // is asked only while it may continue the context (repeat off, the setting on: #215).
        if ((s.MorePages ? s.Repeat != RepeatMode.Track : AutoplayAllowed(in s))
            && s.Autoplay == AutoplayPhase.None && !s.Context.IsEmpty
            && NaturalNext(in s, out _).IsNone)
        {
            s.Autoplay = AutoplayPhase.Requested;
            AskForMore(ref s, ref fx);
        }
        ArmNext(ref s, ref fx);
    }

    /// <summary>The context is running out: its next page when the host holds one, the autoplay answer's next page when
    /// the host holds that, autoplay otherwise (G-242).</summary>
    static void AskForMore(ref State s, ref Effects fx)
    {
        if (s.MorePages) { fx.Page = true; fx.PageContext = s.Context; return; }
        if (s.AutoplayPages) { fx.AutoplayPage = true; fx.AutoplayPageContext = s.Context; return; }
        fx.Autoplay = true;
        fx.AutoplayContext = s.Context;
    }

    /// <summary>"Let DJ pick" (AI DJ, plan-dj §1.8, §2.6): the rest of the playing segment is skipped (its rows stay behind the cursor:
    /// history, as a controller's named skip leaves them) and the next segment's first row, its <c>dj.jump_target</c>
    /// (<see cref="Dj.NextJumpTarget"/>), plays. Then one page is fetched, as the official client fetches one after every jump (unless
    /// the advance's own refill already asked for it). Refused, and the page asked for, while no later segment is loaded: the press
    /// that follows the page lands. Only a deck this device plays (a remote DJ player's jump is a Connect signal, D4).
    /// <para>The voice: the host laid the target's <c>narration.jump</c> clip right before it (<see cref="LayJumpClip"/>), and the deck lands on
    /// that clip; <see cref="Effects.DjJump"/> still names the target. The talk-over into it is D3's.</para></summary>
    static void DoDjJump(ref State s, in Input i, ref Effects fx)
    {
        // Another device plays a DJ (its cluster's locks say dj-disallow): "Let DJ pick" is the Connect signal `jump` to it (plan-dj §1.8).
        if (s.Own.Kind == Owner.Foreign && s.HasCurrent && s.LiveLockReason == LockReason.Dj)
        {
            Forward(ref s, RemoteCmd.Signal, ref fx, (long)PlayerSignal.Jump, false);
            return;
        }
        if (!s.RoutesLocal || !s.HasCurrent || Dj.Of(s.Context) is null) { fx.Refused = Refusal.NoJumpTarget; return; }
        int target = Dj.NextJumpTarget(Queue.Rows, s.Cursor.Index);
        if (target < 0)
        {
            fx.Refused = Refusal.NoJumpTarget;
            if (s.MorePages && s.Autoplay == AutoplayPhase.None) { s.Autoplay = AutoplayPhase.Requested; fx.Page = true; fx.PageContext = s.Context; }
            return;
        }
        ulong targetItem = Queue.Rows[target].ItemId;
        // The target's jump clip, laid right before it by the host (Playback.LayJumpClip), plays first; the target follows it (§1.8).
        int land = target > 0 && Dj.NarrationOf(Queue.Rows[target - 1].ItemId) is { Slot: Dj.Slot.Jump } clip && clip.BelongsTo == targetItem
            ? target - 1 : target;
        Advance(ref s, in i, ref fx, forward: true, PlayReason.ForwardButton, jumpTo: land);
        if (s.Cursor.Index != land) return;                // the walk refused it (a restriction) or stepped past a dead target
        if (s.MorePages && s.Autoplay == AutoplayPhase.None) { s.Autoplay = AutoplayPhase.Requested; fx.Page = true; fx.PageContext = s.Context; }
        fx.DjJump = true;
        fx.DjJumpTarget = targetItem;
    }

    /// <summary>The context about to play states its own toggle restrictions (AI DJ, plan-dj §2.5; <see cref="State.Locks"/>). Locks
    /// that forbid shuffle or a repeat HOLD the user's own shuffle and repeat (once: a second locked context keeps the first hold) and
    /// turn them off; a context that forbids nothing gives them back (<see cref="ReleaseLocks"/>). The host lays the queue in the order
    /// this leaves (<c>StartContext</c>), so no reorder follows.</summary>
    static void DoContextLocks(ref State s, in Input i, ref Effects fx)
    {
        var locks = (ToggleLock)(i.IntArg & 0xFF);
        if (locks == ToggleLock.None) { if (ReleaseLocks(ref s)) Announce(ref s, ref fx, PublishReason.PlayerStateChanged); return; }
        if (!s.Locks.Holding)
        {
            s.Locks.Holding = true;
            s.Locks.HeldShuffle = s.Shuffle;
            s.Locks.HeldRepeat = s.Repeat;
        }
        s.Locks.Context = i.Context;
        s.Locks.Bits = locks;
        s.Locks.Reason = (LockReason)((i.IntArg >> 8) & 0xFF);
        if ((locks & ToggleLock.Shuffle) != 0) s.Shuffle = false;
        if ((s.Repeat == RepeatMode.Context && (locks & ToggleLock.RepeatContext) != 0)
            || (s.Repeat == RepeatMode.Track && (locks & ToggleLock.RepeatTrack) != 0)) s.Repeat = RepeatMode.Off;
        Bump(ref s);
        fx.Snapshot = true;
    }

    /// <summary>The playing context's restrictions end (another context plays): the user's own shuffle and repeat, held while they
    /// applied, come back. True when anything was held.</summary>
    static bool ReleaseLocks(ref State s)
    {
        if (!s.Locks.Holding && s.Locks.Bits == ToggleLock.None) return false;
        bool held = s.Locks.Holding;
        if (held)
        {
            s.Shuffle = s.Locks.HeldShuffle;
            s.Repeat = s.Locks.HeldRepeat;
        }
        s.Locks = default;
        Bump(ref s);
        return held;
    }

    /// <summary>A new context on the deck: every "more rows" fact belongs to the old one.</summary>
    static void ResetRefill(ref State s)
    {
        s.Autoplay = AutoplayPhase.None;
        s.MorePages = false;
        s.PagesKnown = false;
        s.AutoplayPages = false;
    }

    /// <summary>The queue changed under the deck (an add, a reorder, an autoplay append, a context edit, a follow). While
    /// the deck is ours the controllers are told: their queue view is our PUT's next_tracks, and 0.2.9's publisher announced
    /// every queue change the same way (G-240). The announce slot coalesces with whatever else the drain changed.</summary>
    static void DoQueueChanged(ref State s, ref Effects fx)
    {
        ArmNext(ref s, ref fx);
        CheckRefill(ref s, ref fx);
        if (s.Own.Kind == Owner.Us && s.HasCurrent) Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
    }

    /// <summary>The host holds (or stopped holding) a next page for the context on the deck (G-242). From here the refill
    /// rule decides (<see cref="CheckRefill"/>): a context that landed complete asks autoplay at once, one that landed
    /// with a page and little ahead of the deck pages at once, and the rest wait until the run is nearly consumed.
    /// <see cref="DoEndingSoon"/> stays the fallback for a run that reaches the endgame with nothing asked.</summary>
    static void DoContextPages(ref State s, in Input i, ref Effects fx)
    {
        if (!i.Context.Equals(s.Context)) return;
        s.MorePages = i.IntArg != 0;
        s.PagesKnown = true;
        CheckRefill(ref s, ref fx);
    }

    /// <summary>The deck's CONTEXT changes under the row it is on, with NO load (G-251): "Start radio" while a track plays
    /// resolves the radio playlist, lays it behind the current row (<see cref="RemotePlan.RadioAfterCurrent"/>) and makes
    /// it the context that row is now playing from. The row, its audio, its position, its epoch and its registration are
    /// untouched — only what follows it and what "Playing from" names change. The autoplay / paging bookkeeping starts
    /// over for the new context exactly as a Play into it would (<see cref="DoPlay"/>), the next row is re-armed off the
    /// rewritten queue, controllers are told, and the restore point follows. A deck that had run out and was WAITING for
    /// the old context's answer advances into the radio at once — that answer names a context no longer on the deck and
    /// would otherwise strand it. Refused while another device owns playback or the deck is empty (nothing to park
    /// behind); a cursor that no longer names the deck row keeps the old one.</summary>
    static void DoSwitchContext(ref State s, in Input i, ref Effects fx)
    {
        if (!s.RoutesLocal || !s.HasCurrent || i.Context.IsEmpty) return;
        if (!i.Cursor.IsNone && Entities.Current is not null && Queue.RefAt(in i.Cursor) == s.Current) s.Cursor = i.Cursor;
        bool waiting = s.Autoplay == AutoplayPhase.Waiting;
        ResetRefill(ref s);
        if (!i.Context.Equals(s.Locks.Context)) ReleaseLocks(ref s);
        s.Context = i.Context;
        if (waiting) Advance(ref s, in i, ref fx, forward: true, PlayReason.TrackDone);
        else ArmNext(ref s, ref fx);
        if (s.Own.Kind == Owner.Us) Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        fx.Snapshot = true;
    }

    /// <summary>The host re-laid the queue around the deck (a whole-context shuffle or unshuffle, #215): the deck row moved to
    /// <see cref="Input.Cursor"/>. The cursor follows it when that row IS the deck (a newer load already replaced it
    /// otherwise), then the next row is re-armed off the new order and the controllers are told. Nothing loads.</summary>
    static void DoRecursor(ref State s, in Input i, ref Effects fx)
    {
        if (!s.RoutesLocal || !s.HasCurrent || i.Cursor.IsNone || Entities.Current is null) return;
        if (Queue.RefAt(in i.Cursor) != s.Current || i.Cursor == s.Cursor) return;
        s.Cursor = i.Cursor;
        Bump(ref s);
        ArmNext(ref s, ref fx);
        CheckRefill(ref s, ref fx);
        if (s.Own.Kind == Owner.Us) Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        fx.Snapshot = true;
    }

    /// <summary>A context page answered (G-242): rows were appended as Context NextUp, or none were. A deck waiting at the
    /// end advances into them; a page that brought nothing ends the paging, and the run-out then asks autoplay — or, under
    /// repeat-context, wraps to the head.</summary>
    static void DoPaged(ref State s, in Input i, ref Effects fx)
    {
        if (!i.Context.Equals(s.Context)) return;
        bool waiting = s.Autoplay == AutoplayPhase.Waiting;
        s.MorePages = i.IntArg > 0 && i.LongArg != 0;
        s.Autoplay = AutoplayPhase.None;
        if (i.IntArg <= 0)
        {
            if (!waiting) { CheckRefill(ref s, ref fx); return; }
            if (s.Repeat == RepeatMode.Context) Advance(ref s, in i, ref fx, forward: true, PlayReason.TrackDone);
            else EndOfContext(ref s, in i, ref fx, PlayReason.TrackDone);
            return;
        }
        if (waiting) Advance(ref s, in i, ref fx, forward: true, PlayReason.TrackDone);
        else { ArmNext(ref s, ref fx); CheckRefill(ref s, ref fx); }
    }

    /// <summary>The user queued rows while another device owns playback (G-248): a controller's queue edit is a command to
    /// the owner, never a write to our stale local queue. One row appended is <c>add_to_queue</c>; several, or "play next",
    /// is a <c>set_queue</c> of the owner's own queue with the rows spliced in. A deck that is ours (or nobody's) is the
    /// local queue's, and the caller already wrote it: nothing is forwarded.</summary>
    static void DoQueueToOwner(ref State s, in Input i, ref Effects fx)
    {
        if (i.IntArg <= 0) return;
        bool next = (i.LongArg & 1) != 0;
        long run = ((i.LongArg >> 1) << 32) | (uint)i.IntArg;          // the staged run: offset high, count low
        Forward(ref s, i.IntArg == 1 && !next ? RemoteCmd.AddToQueue : RemoteCmd.SetQueue, ref fx, run, next);
    }

    /// <summary>Does the host put the queue's buckets back under the reducer's cursor after a drain
    /// (<see cref="Queue.Follow"/>)? The reducer only MOVES the cursor; the surfaces that read buckets — the now-playing
    /// "Next up", the sidebar queue feed, the rail — would otherwise show the rows of the deck before the advance. Only
    /// while the deck is LOCAL and the queue still holds the deck's row at the cursor (<paramref name="atCursor"/>): a
    /// foreign owner's list is never re-bucketed under a stale local cursor, and a queue replaced by a play the reducer
    /// has not folded yet is left as it was written.</summary>
    public static bool FollowsQueue(in State s, EntityRef atCursor)
        => s.RoutesLocal && !s.Cursor.IsNone && !s.Current.IsNone && atCursor == s.Current;

    // ── 6. the gapless hand-off (G-100, D4) ────────────────────────────────────────────────────────────────────────

    /// <summary>The pump joined the prepared row. The voice is already live, so there is NO Load: the cursor moves, the
    /// epoch bumps, and the pump is handed the new epoch through <see cref="Effects.Adopt"/> so its next position tick
    /// is not dropped as stale. <c>Ended</c> with nothing prepared stays the hard-cut fallback (<see cref="DoEnded"/>).</summary>
    static void DoHandedOff(ref State s, in Input i, ref Effects fx)
    {
        if (!s.RoutesLocal) return;
        EntityRef next = NaturalNext(in s, out QueueCursor cursor);
        // The joined row is a repeat-context wrap: the rows after it become the next lap (Advance's rule).
        if (!next.IsNone && s.Repeat == RepeatMode.Context && cursor.Index <= s.Cursor.Index) fx.Lap = true;
        PlayableKind nextKind = next.IsNone ? PlayableKind.Audio : GatedKind(in s, next, DeckKind(in s, next));
        if (next.IsNone || !next.Id.Equals(i.Id) || !MediaSwitch.AllowCrossfade(s.Kind, nextKind))
        {
            // The listener hears a row the queue no longer puts next (an edit, a shuffle or a repeat change raced the
            // prepare). Hard-cut to the truth: the Load replaces the joined voice.
            s.HasBeenPlayingForMs += Math.Max(0, i.NowMs - s.PosQpc);
            Advance(ref s, in i, ref fx, forward: true, PlayReason.TrackDone);
            return;
        }

        uint from = s.LoadEpoch;
        s.HasBeenPlayingForMs += Math.Max(0, i.NowMs - s.PosQpc);
        ReportEnd(ref s, ref fx, PlayReason.TrackDone, s.DurationMs > 0 ? s.DurationMs : s.Position(i.NowMs));
        PutOnDeck(ref s, in i, next, i.Id, cursor, nextKind, (int)Math.Clamp(i.LongArg, 0, int.MaxValue), paused: false);
        s.Phase = Phase.Playing;                          // audible already: this is not a load
        s.StartReason = PlayReason.TrackDone;
        Bump(ref s);
        s.LoadEpoch = s.Epoch;
        s.LoadWhy = LoadOrigin.Advance;                   // the deck's own move: a dead joined row is skipped, not parked
        s.AutoSkips = 0;                                  // the joined row is audible: the dead-row run, if any, is over
        s.EndingSoon = false;                             // the prepared slot IS the live voice now
        s.NextId = default;
        s.NextArmed = false;
        fx.Adopt = true;
        fx.AdoptFrom = from;
        fx.AdoptTo = s.Epoch;
        ReportStart(ref s, ref fx, PlayReason.TrackDone, s.PosMs);
        ArmNext(ref s, ref fx);
        Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
        fx.Snapshot = true;
    }

    // ── 7. the load tails every transition shares ──────────────────────────────────────────────────────────────────

    /// <summary>Put a row on the deck with a fresh transport: what every load writes before it asks a host for
    /// anything. The caller decides the context, the claim and the reason.</summary>
    static void PutOnDeck(ref State s, in Input i, EntityRef row, EntityId id, QueueCursor cursor, PlayableKind kind,
        int fromMs, bool paused)
    {
        if (!id.Equals(s.CurrentId)) s.Video = default;   // another row: its video facts are its own (a host switch keeps them)
        // A screen that cannot carry HDCP: a protected video never loads, whoever asked for it (the wish, a video-first play, a retry).
        kind = GatedKind(in s, row, kind);
        s.Current = row;
        s.CurrentId = id;
        s.Kind = kind;
        s.Cursor = cursor;
        s.TargetUnder = false;                            // AI DJ: a talk-over's target under the voice is that voice's fact
        s.Phase = paused ? Phase.Paused : Phase.Loading;
        s.Buffering = false;
        s.Error = Fault.None;
        s.Recovery = RecoveryKind.None;
        s.PosMs = Math.Max(0, fromMs);
        s.PosQpc = i.NowMs;
        s.DurationMs = 0;
        s.StreamFormat = StringId.Empty;
        s.Live = LiveWindow.None;
        s.Edge = LiveEdgeState.AtEdge;
        s.TunedInAtMs = 0;
        s.VideoRetries = 0;
    }

    /// <summary>THE load tail: bump, mark the new load epoch, fill the Load slot, re-arm the next row, announce, and
    /// refresh the card. The pump's prepared slot dies with the session a Load replaces, so the arm resets first.
    /// <para>An EPISODE a Claim or an Advance starts "from the top" starts where it was left (<see cref="EpisodeStartOf"/>)
    /// — decided HERE, on the deck, so the position is the published one from the first frame: a paused load (a paused
    /// transfer, a restored context) paints 12:34 before any audio exists, where the host-side resolution painted 0:00
    /// until playback began. The host opens the stream at the same number (<see cref="Effects.LoadFromMs"/>). A reload
    /// (device, media kind, video recovery) is not a start and keeps its own position, 0 included.</para></summary>
    static void EmitLoad(ref State s, ref Effects fx, LoadOrigin why, bool paused, bool explicitPosition = false)
    {
        if (!explicitPosition && s.PosMs == 0 && why is LoadOrigin.Claim or LoadOrigin.Advance) s.PosMs = EpisodeStartOf(s.CurrentId);
        if (why is LoadOrigin.Claim or LoadOrigin.Advance) LocalVideoWish(ref s, ref fx);
        Bump(ref s);
        s.LoadEpoch = s.Epoch;
        s.LoadWhy = why;
        s.Parked = false;
        s.EndingSoon = false;
        s.NextId = default;
        s.NextArmed = false;
        fx.Load = true;
        fx.LoadRow = s.Current;
        fx.LoadId = s.CurrentId;
        fx.LoadKind = s.Kind;
        fx.LoadEpoch = s.Epoch;
        fx.LoadFromMs = s.PosMs;
        fx.LoadWhy = why;
        fx.LoadPaused = paused;
        fx.SeekGen = s.SeekGen;                           // seeds the pump's generation: its reports for THIS load must match it (V-PA2)
        fx.Adopt = false;                                 // a load supersedes any adoption earlier in this drain
        fx.CancelPrepared = false;
        ArmNext(ref s, ref fx);
        CheckRefill(ref s, ref fx);
        Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
    }

    /// <summary>Where an episode load that named no position starts (G-076, podcast plan §5.8, D-8): the row's own
    /// progress — hydrated at login, mirrored by this player, set by a mark — through
    /// <see cref="EpisodeProgress.ResumeFromMs"/>, so a finished episode starts over and an unknown one at 0 (§6.1: no
    /// state, never a guess). A TABLE READ on the UI thread, never a wire one (0.3 used to ask herodotus per load and
    /// seek once the answer came, after audio had begun). 0 for anything that is not a resident episode row, and without
    /// a scope.</summary>
    public static int EpisodeStartOf(EntityId id)
    {
        if (id.Kind != EntityKind.Episode || Entities.Current is null) return 0;
        EpisodeTable t = Entities.Current.Episodes;
        if (!t.TryGetSlot(id, out int slot)) return 0;
        return new Episode(slot).Completed ? 0 : EpisodeProgress.ResumeFromMs(t.Knows(slot, (uint)EpisodeFields.Progress), t.ProgressMs[slot], t.DurationMs[slot]);
    }

    /// <summary>Reload the row on the deck on <paramref name="kind"/>'s host at the current position, play intent kept:
    /// the device-format recovery, the audio ⇄ video switch and the video retry. The registration stays open — the
    /// listener is still on the same row.</summary>
    static void ReloadHost(ref State s, in Input i, ref Effects fx, PlayableKind kind, LoadOrigin why)
    {
        bool paused = s.Phase == Phase.Paused;
        int at = s.Position(i.NowMs);
        int duration = s.DurationMs;
        byte retries = s.VideoRetries;
        PutOnDeck(ref s, in i, s.Current, s.CurrentId, s.Cursor, kind, at, paused);
        s.DurationMs = duration;                          // the same row: its stated duration still holds
        s.VideoRetries = retries;
        EmitLoad(ref s, ref fx, why, paused);
    }

    /// <summary>The output device changed format under a graph that cannot render on it (G-108): reload at the
    /// position, intent kept. 0.2.9 soft-reloaded here; 0.3 sat "Playing" in silence.</summary>
    static void DoDeviceReload(ref State s, in Input i, ref Effects fx)
    {
        if (!s.RoutesLocal || !s.HasCurrent || s.Parked || s.Phase is Phase.Idle or Phase.Ended) return;
        ReloadHost(ref s, in i, ref fx, s.Kind, LoadOrigin.DeviceReload);
    }

    // ── 8. video: the placement fold and the recovery (G-140, G-141, G-142, G-143) ─────────────────────────────────

    /// <summary>How many times a failing video load is re-resolved before the placement is demoted to audio.</summary>
    public const int VideoRetryBudget = 1;

    /// <summary>The placement turned video on or off (owner K posts it on the <c>IsActive</c> edge). A row with a video
    /// switches hosts at the CARRIED position; a row without one only records the wish, so the next row with a video
    /// opens on the video host. Idle and parked decks just remember it. While a FOREIGN device owns playback our surface is ours alone:
    /// opening or closing it ("Turn off video", the panel's ✕) never touches the owner. Only the user's EXPLICIT switch (bit 1, the bar's
    /// video button: <see cref="SwitchVideo"/>) that the owner's mode does not already satisfy is forwarded as a Connect <c>signal</c> (the
    /// mirror never writes the wish back: <see cref="MirrorVideo"/> carries the owner's mode as facts only). A post that only echoes the mode
    /// the deck is already in (the shell answering the reducer's own <see cref="Effects.VideoIntent"/>) changes nothing.</summary>
    static void DoVideoPlacement(ref State s, in Input i, ref Effects fx)
    {
        bool wanted = (i.IntArg & 1) != 0, explicitSwitch = (i.IntArg & 2) != 0;
        if (s.VideoWanted != wanted) { s.VideoWanted = wanted; s.VideoRetries = 0; s.VideoByLocal = false; }   // a repeated "on" re-decides the row's kind (a lit badge's click); a changed wish is the user's
        if (!s.HasCurrent) return;
        if (!s.RoutesLocal)
        {
            if (s.Own.Kind != Owner.Foreign || !explicitSwitch || wanted == (s.Kind == PlayableKind.Video)) return;
            if (wanted && !s.Video.HasVideo) { fx.Refused = Refusal.NoVideo; return; }
            Forward(ref s, RemoteCmd.Signal, ref fx, (long)(wanted ? PlayerSignal.ToVideo : PlayerSignal.ToAudio), false);
            return;
        }
        // On video already and still wanted: nothing to re-decide (a row whose association flag has not landed would read audio).
        PlayableKind kind = GatedKind(in s, s.Current, wanted && s.Kind == PlayableKind.Video ? PlayableKind.Video : KindOfRow(s.Current, wanted));
        if (kind == s.Kind) return;
        if (s.Parked || s.Phase is Phase.Idle or Phase.Ended) { s.Kind = kind; return; }
        ReloadHost(ref s, in i, ref fx, kind, LoadOrigin.MediaKindRefresh);
    }

    /// <summary>The screen the video is on can or cannot carry HDCP (<c>Video.Hdcp</c>, <see cref="InputKind.VideoScreen"/>). Blocked: a
    /// row playing its protected video reloads on the AUDIO host at the carried position, through the video-recovery hand-off: the video is
    /// STOPPED (a paused protected session would keep its picture, and its HDCP, on the screen) and the parked song resumes in place
    /// (cold-loaded at the position when it is no longer parked). Cleared: a row the placement wants as video goes back to it through the
    /// placement's own hand-off (the song keeps playing while the video attaches under it, then the cut). The wish itself is never
    /// touched, so the same row and the next ones follow the screen, not a stale "off".</summary>
    static void DoVideoScreen(ref State s, in Input i, ref Effects fx)
    {
        bool blocked = i.IntArg != 0;
        if (s.VideoScreenBlocked == blocked) return;
        s.VideoScreenBlocked = blocked;
        if (!s.HasCurrent || !s.RoutesLocal) return;
        PlayableKind kind;
        if (blocked) kind = s.Kind == PlayableKind.Video && ScreenGatesVideo(s.Current) ? KindOfRow(s.Current, videoWanted: false) : s.Kind;
        else kind = s.Kind != PlayableKind.Video && s.VideoWanted ? KindOfRow(s.Current, videoWanted: true) : s.Kind;
        if (kind == s.Kind) return;
        if (s.Parked || s.Phase is Phase.Idle or Phase.Ended) { s.Kind = kind; return; }
        ReloadHost(ref s, in i, ref fx, kind, blocked ? LoadOrigin.VideoRecovery : LoadOrigin.MediaKindRefresh);
    }

    /// <summary><paramref name="kind"/>, or the row's audio when the screen cannot carry HDCP and the row's video is protected.</summary>
    static PlayableKind GatedKind(in State s, EntityRef row, PlayableKind kind)
        => kind == PlayableKind.Video && s.VideoScreenBlocked && ScreenGatesVideo(row) ? KindOfRow(row, videoWanted: false) : kind;

    /// <summary>Does a screen that cannot carry HDCP keep <paramref name="row"/> off its video? A catalogue music video is PlayReady-protected;
    /// the user's own clip (<see cref="TrackFlags.LinkedVideo"/>), a local video file (<see cref="TrackFlags.LocalVideoFile"/>) and a podcast
    /// episode's video are not gated: they play on any screen.</summary>
    public static bool ScreenGatesVideo(EntityRef row)
    {
        if (row.IsNone || row.Kind != EntityKind.Track || Entities.Current is null) return false;
        TrackTable t = Entities.Current.Tracks;
        if ((uint)row.Slot >= (uint)t.Count) return false;
        return (t.Flags[row.Slot] & (uint)(TrackFlags.LinkedVideo | TrackFlags.LocalVideoFile)) == 0;
    }

    /// <summary>A video load failed (<paramref name="retry"/>) or found no source at all (not a retry). A failing load spends
    /// one re-resolve first; then the placement is demoted (<see cref="State.VideoWanted"/> cleared) and the shell is told to
    /// turn the surface off and say why (<see cref="Effects.VideoIntent"/>). A row with NO source only falls back to audio for
    /// itself: the wish stays, so the next row with a video still opens on the video host, and the shell only says why. Either
    /// way the row reloads on the audio host at the carried position. 0.3 used to fold the fault as a dead track.</summary>
    static void DoVideoFault(ref State s, in Input i, ref Effects fx, bool retry, Fault fault)
    {
        if (retry && s.VideoRetries < VideoRetryBudget)
        {
            s.VideoRetries++;
            ReloadHost(ref s, in i, ref fx, PlayableKind.Video, LoadOrigin.VideoRecovery);
            return;
        }
        if (retry) { s.VideoWanted = false; s.VideoByLocal = false; }
        fx.VideoIntent = true;
        fx.VideoIntentOn = !retry;
        fx.VideoIntentWhy = fault == Fault.None ? Fault.Unavailable : fault;
        ReloadHost(ref s, in i, ref fx, KindOfRow(s.Current, videoWanted: false), LoadOrigin.VideoRecovery);
        s.VideoRetries = 0;
    }

    /// <summary>The catalogue's video facts for the row on the deck (the host observes them before every execute pass, so a
    /// track change that already knows them announces them in its own PUT). Local decks only: a foreign owner's facts are its
    /// cluster's (<see cref="MirrorRemote"/>). A change the PUT carries (has-video, the manifest id) is announced while the deck
    /// is ours — the desktop's own two-step: the track-change PUT, then the offer once the association lands. The FIRST
    /// ruling on a row the placement wants as video, playing on audio because nothing was known at its start, swaps it onto
    /// the video host at the carried position (the song keeps playing while the video attaches under it); a later change of
    /// the same row's facts never swaps hosts again.</summary>
    static void DoVideoFacts(ref State s, in Input i, ref Effects fx)
    {
        if (!i.Id.Equals(s.CurrentId) || !s.RoutesLocal) return;
        var facts = new RowVideo((i.IntArg & 1) != 0, (i.IntArg & 2) != 0, new StringId((int)i.LongArg), VideoSignals.None, VideoSignals.None);
        RowVideo was = s.Video;
        if (facts == was) return;
        s.Video = facts;
        if (s.Own.Kind == Owner.Us && (facts.HasVideo != was.HasVideo || facts.ManifestId != was.ManifestId))
            Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        bool firstRuling = facts.Known && !was.Known;
        if (firstRuling && facts.HasVideo && s.VideoWanted && s.Kind != PlayableKind.Video && !s.Parked
            && s.Phase is Phase.Loading or Phase.Playing or Phase.Paused
            && GatedKind(in s, s.Current, KindOfRow(s.Current, videoWanted: true)) == PlayableKind.Video)
            ReloadHost(ref s, in i, ref fx, PlayableKind.Video, LoadOrigin.MediaKindRefresh);
    }

    // ── 9. restore, remote volume, autoplay ────────────────────────────────────────────────────────────────────────

    /// <summary>Put the last session back on the deck at launch (G-078): PAUSED, PARKED (no host holds it until the
    /// first Resume loads it at the saved position), AUDIO-FIRST and WITHOUT CLAIMING. Refused over a live deck and
    /// while another device owns playback (<see cref="Ownership.AllowsLoad"/>).</summary>
    static void DoRestore(ref State s, in Input i, ref Effects fx)
    {
        if (s.HasCurrent || i.Id.IsEmpty || !i.Id.IsPlayable) return;
        if (!Ownership.AllowsLoad(in s.Own, LoadOrigin.Restore, paused: true)) return;
        s.Current = i.Row;
        s.CurrentId = i.Id;
        s.Video = default;
        s.Context = i.Context;
        s.Cursor = i.Cursor;
        s.Kind = KindOfRow(i.Row, videoWanted: false);
        s.Phase = Phase.Paused;
        s.Parked = true;
        s.PosMs = Math.Max(0, i.IntArg);
        s.PosQpc = i.NowMs;
        s.DurationMs = (int)Math.Clamp(i.LongArg, 0, int.MaxValue);
        s.StartReason = PlayReason.PlayButton;
        Bump(ref s);
        if (!i.Id.IsEmpty && !RowNamesId(i.Row, i.Id)) { fx.Fetch = true; fx.FetchId = i.Id; fx.FetchEpoch = s.Epoch; }
        ArmNext(ref s, ref fx);
        CheckRefill(ref s, ref fx);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
    }

    /// <summary>A controller set THIS device's volume (<c>connect/volume</c>, G-073). It is ours whoever owns playback,
    /// so it never forwards anywhere — not echoed back — and the PutState it causes is attributed to the sender's
    /// message id so its slider does not fight an unattributed update.</summary>
    static void DoRemoteVolume(ref State s, in Input i, ref Effects fx)
    {
        int wire = Math.Clamp(i.IntArg, 0, MaxWireVolume);
        float v = wire / (float)MaxWireVolume;
        if (i.LongArg != 0)
        {
            s.LastCommandMessageId = (uint)i.LongArg;
            s.LastCommandAtMs = i.NowMs;                  // aged like a player command's (G-246)
            s.LastCommandSender = 0;                      // connect/volume names no sender
        }
        if (Math.Abs(v - s.Volume) * MaxWireVolume < 1f) return;
        s.Volume = v;
        MarkVolumeDirty(ref s, i.NowMs);                  // persisted by the debounce in DoTick, like a local change (V-1)
        Bump(ref s);
        fx.Volume = true;
        fx.VolumeValue = v;
        fx.VolumeEpoch = s.Epoch;
        Announce(ref s, ref fx, PublishReason.VolumeChanged);
        fx.Snapshot = true;
    }

    /// <summary>The autoplay answer for <see cref="Input.Context"/> (G-080): rows were appended as
    /// <see cref="QueueProvider.Autoplay"/> NextUp, or none were. A deck waiting at the end advances into them. An
    /// answer the host could not get (offline, refused by the session) is <see cref="AutoplayPhase.Deferred"/>, not
    /// exhausted: the next <see cref="InputKind.SessionOnline"/> asks again.</summary>
    static void DoAutoplayed(ref State s, in Input i, ref Effects fx)
    {
        if (!i.Context.Equals(s.Context)) return;
        bool waiting = s.Autoplay == AutoplayPhase.Waiting;
        bool morePages = (i.LongArg & Input.AutoplayMorePagesBit) != 0;
        bool retry = (i.LongArg & Input.AutoplayRetryBit) != 0;
        s.AutoplayPages = i.IntArg > 0 && morePages;
        if (i.IntArg <= 0)
        {
            s.Autoplay = retry ? AutoplayPhase.Deferred : AutoplayPhase.Exhausted;
            if (waiting) EndOfQueue(ref s, in i, ref fx, PlayReason.TrackDone);
            return;
        }
        s.Autoplay = AutoplayPhase.None;                  // the run grew: the refill rule decides the next ask
        if (waiting) Advance(ref s, in i, ref fx, forward: true, PlayReason.TrackDone);
        else { ArmNext(ref s, ref fx); CheckRefill(ref s, ref fx); }
    }

    /// <summary>An autoplay page answered: rows were appended as <see cref="QueueProvider.Autoplay"/> NextUp, or none
    /// were. A deck waiting at the end advances into them; an empty page ends the paging and the run-out (or the refill
    /// rule) asks autoplay afresh.</summary>
    static void DoAutoplayPaged(ref State s, in Input i, ref Effects fx)
    {
        if (!i.Context.Equals(s.Context)) return;
        bool waiting = s.Autoplay == AutoplayPhase.Waiting;
        s.AutoplayPages = i.IntArg > 0 && i.LongArg != 0;
        s.Autoplay = AutoplayPhase.None;
        if (i.IntArg <= 0)
        {
            if (!waiting) { CheckRefill(ref s, ref fx); return; }
            EndOfContext(ref s, in i, ref fx, PlayReason.TrackDone);
            return;
        }
        if (waiting) Advance(ref s, in i, ref fx, forward: true, PlayReason.TrackDone);
        else { ArmNext(ref s, ref fx); CheckRefill(ref s, ref fx); }
    }

    /// <summary>The session came online. A deferred autoplay ask is asked again, and the prefetches the pump dropped
    /// while offline are re-issued; a prepared row stays prepared.</summary>
    static void DoSessionOnline(ref State s, ref Effects fx)
    {
        if (s.Autoplay == AutoplayPhase.Deferred) s.Autoplay = AutoplayPhase.None;
        if (!s.NextArmed) s.NextId = default;
        s.Next2Id = default;
        ArmNext(ref s, ref fx);
        CheckRefill(ref s, ref fx);
    }

    /// <summary>The context ran out (a natural end or a forward click past the last row). Its next page (G-242) or
    /// autoplay is asked once per run-out and the deck waits for the answer; a declined or empty autoplay answer — or a
    /// context autoplay cannot continue — ends the phase.</summary>
    static void EndOfContext(ref State s, in Input i, ref Effects fx, PlayReason why)
    {
        // Nothing more of the context to page and autoplay may not continue it (repeat on, or the setting off): playback
        // ends here, with no ask (#215).
        if (!s.MorePages && !AutoplayAllowed(in s)) { EndOfQueue(ref s, in i, ref fx, why); return; }
        // Exhausted with an autoplay page still held pages it; deferred (offline) ends here and SessionOnline asks again.
        bool exhausted = s.Autoplay == AutoplayPhase.Exhausted && !s.MorePages && !s.AutoplayPages;
        if (exhausted || s.Autoplay == AutoplayPhase.Deferred || s.Context.IsEmpty) { EndOfQueue(ref s, in i, ref fx, why); return; }
        if (s.Autoplay == AutoplayPhase.Waiting) return;
        if (s.Autoplay is AutoplayPhase.None or AutoplayPhase.Exhausted) AskForMore(ref s, ref fx);
        s.Autoplay = AutoplayPhase.Waiting;
        ReportEnd(ref s, ref fx, why, why == PlayReason.TrackDone && s.DurationMs > 0 ? s.DurationMs : s.Position(i.NowMs));
        s.PosMs = s.Position(i.NowMs);
        s.PosQpc = i.NowMs;
        s.Phase = Phase.Loading;
        s.Buffering = false;
        s.EndingSoon = false;
        s.NextId = default;
        s.NextArmed = false;
        Bump(ref s);
        s.LoadEpoch = s.Epoch;
        fx.Load = false;
        fx.Stop = true;
        fx.StopWhy = StopReason.EndOfQueue;
        fx.TransportEpoch = s.Epoch;
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
    }

    // ── 10. the report helpers (G-076) ─────────────────────────────────────────────────────────────────────────────

    static void ReportStart(ref State s, ref Effects fx, PlayReason why, int positionMs)
    {
        if (s.ReportOpen || s.CurrentId.IsEmpty) return;
        s.ReportOpen = true;
        fx.Play.Events |= PlayEvents.Started;
        fx.Play.StartedId = s.CurrentId;
        fx.Play.Context = s.Context;
        fx.Play.StartReason = why == PlayReason.None ? PlayReason.ClickRow : why;
        fx.Play.StartPosMs = Math.Max(0, positionMs);
        fx.Play.DurationMs = s.DurationMs;
    }

    static void ReportEnd(ref State s, ref Effects fx, PlayReason why, int positionMs)
    {
        if (!s.ReportOpen) return;
        s.ReportOpen = false;
        fx.Play.Events |= PlayEvents.Ended;
        fx.Play.EndedId = s.CurrentId;
        fx.Play.EndReason = why;
        fx.Play.EndPosMs = Math.Max(0, positionMs);
    }

    static void ReportPaused(ref State s, ref Effects fx, int positionMs)
    {
        if (!s.ReportOpen) return;
        fx.Play.Events |= PlayEvents.Paused;
        fx.Play.PausePosMs = Math.Max(0, positionMs);
    }

    static void ReportResumed(ref State s, ref Effects fx, int positionMs)
    {
        if (!s.ReportOpen) return;
        fx.Play.Events |= PlayEvents.Resumed;
        fx.Play.ResumePosMs = Math.Max(0, positionMs);
    }

    static void ReportSeeked(ref State s, ref Effects fx, int fromMs, int toMs)
    {
        if (!s.ReportOpen) return;
        fx.Play.Events |= PlayEvents.Seeked;
        fx.Play.SeekFromMs = Math.Max(0, fromMs);
        fx.Play.SeekToMs = Math.Max(0, toMs);
    }

    // ── 11. the pure host gates (ported from _old/Wavee/App + SpotifyLive/Audio; moved from Playback.cs §4) ───────

    /// <summary>The PURE decision rules for the ONE current media's host swap: which kind a playable is, whether a
    /// change reloads the current host or swaps hosts, whether a crossfade is allowed across the boundary, what
    /// <c>track_player</c> Connect should report, and whether the outgoing host must be stopped first. Ported from
    /// <c>_old/Wavee/App/MediaSwitchLogic.cs</c>.
    ///
    /// <para>0.2.9's <c>HasVideoMetadata</c> / <c>StampVideoAssociation</c> are deliberately NOT ported: both took an
    /// <c>IReadOnlyDictionary&lt;string,string&gt;</c> of wire metadata, and 0.3's cluster decode folds that map to
    /// typed fields on the way in (<c>Spotify.Decode.ClusterTrack</c>) — re-introducing the dictionary here would
    /// re-introduce the per-row allocation the decode exists to remove.</para></summary>
    public static class MediaSwitch
    {
        /// <summary>Classify the current media into the ONE kind that selects its host. A video track is always
        /// <see cref="PlayableKind.Video"/> regardless of origin (video wins over local); otherwise a local file is
        /// <see cref="PlayableKind.LocalFile"/>; everything else is <see cref="PlayableKind.Audio"/>.</summary>
        public static PlayableKind KindOf(bool isVideoTrack, bool isLocalFile)
            => isVideoTrack ? PlayableKind.Video
             : isLocalFile ? PlayableKind.LocalFile
             : PlayableKind.Audio;

        /// <summary>What the current-media owner should do to honour a change from one playable to another.</summary>
        public enum SwitchAction : byte
        {
            /// <summary>Same kind → the host is unchanged; just re-load the new playable onto it.</summary>
            LoadOnCurrent,
            /// <summary>Different kind → stop the outgoing host, swap for the new kind's host, then load.</summary>
            SwapThenLoad,
        }

        /// <inheritdoc cref="SwitchAction"/>
        public static SwitchAction Decide(PlayableKind current, PlayableKind next)
            => current == next ? SwitchAction.LoadOnCurrent : SwitchAction.SwapThenLoad;

        /// <summary>Whether a prepared-next splice (crossfade or gapless join) is allowed across this boundary: both sides
        /// play on the audio host, Spotify audio and local files alike (they share the mixer, and the prepare resamples the
        /// next voice for the live mix rate; #240 §3.13). Every boundary that touches video is a hard cut. Whether the
        /// outgoing track's LENGTH can carry a splice is the pump's question (an estimated local length never does).</summary>
        public static bool AllowCrossfade(PlayableKind from, PlayableKind to)
            => from != PlayableKind.Video && to != PlayableKind.Video;

        /// <summary>The Connect <c>track_player</c> metadata value: <c>"video"</c> for <see cref="PlayableKind.Video"/>,
        /// else <c>"audio"</c> (a local file plays through the audio host and therefore also reports audio).</summary>
        public static string TrackPlayer(PlayableKind kind) => kind == PlayableKind.Video ? "video" : "audio";

        /// <summary>How the OUTGOING host leaves when a load crosses (or does not cross) the video line (F151, §3.1.4).
        /// Two decoders never both OUTPUT audio at once, but that no longer means the outgoing one stops first.</summary>
        public enum HostHandoff : byte
        {
            /// <summary>Audio and LocalFile share the host: a plain reload, nothing to hand over.</summary>
            SameHost,
            /// <summary>Stop the outgoing host, then load the successor: silence from the click until the new host sounds.</summary>
            StopFirst,
            /// <summary>The song keeps PLAYING while the video attaches muted and paused at the carried position; the audio
            /// is parked on the video's first frame and the video starts at the audio clock (<c>ParkAndCut</c>).</summary>
            StopAfterSuccessor,
            /// <summary>Video to audio, the parked song still fresh: it resumes in place at the video position and the
            /// video only detaches — no cold audio load.</summary>
            ResumeParked,
        }

        /// <summary>The boundary decision, pure. <see cref="HostHandoff.StopAfterSuccessor"/> only for an Audio to Video
        /// switch the listener made while the song is PLAYING (<see cref="LoadOrigin.MediaKindRefresh"/>: the placement
        /// toggled; a natural end or a Next has nothing playing to keep). <see cref="HostHandoff.ResumeParked"/> only for
        /// Video to Audio where the same row's audio session is parked inside its TTL (<paramref name="parkedAgeMs"/> is
        /// negative when nothing is parked for the row). Everything else that changes host stops the outgoing one first.</summary>
        public static HostHandoff Handoff(PlayableKind current, PlayableKind next, LoadOrigin origin, bool outgoingPlaying, long parkedAgeMs)
        {
            if (!HostChanges(current, next)) return HostHandoff.SameHost;
            if (current == PlayableKind.Audio && next == PlayableKind.Video
                && origin == LoadOrigin.MediaKindRefresh && outgoingPlaying)
                return HostHandoff.StopAfterSuccessor;
            if (current == PlayableKind.Video && next == PlayableKind.Audio
                && (origin == LoadOrigin.MediaKindRefresh || origin == LoadOrigin.VideoRecovery)
                && Video.AudioHandoff.CanResumeParked(parkedAgeMs))
                return HostHandoff.ResumeParked;
            return HostHandoff.StopFirst;
        }

        /// <summary>What the executor does with one load, the hand-off window included (F151). While a video is ATTACHING
        /// (<paramref name="attaching"/>: the song still plays under the adopted epoch) a load for the SAME row is either the
        /// video's own recovery (a retry, or the demotion to audio) or the toggle undone before the cut; each keeps the song
        /// going. Any other load, or a song that is no longer alive, ends the window.</summary>
        public enum LoadPlan : byte
        {
            /// <summary>The ordinary path: stop the outgoing host when the host changes, then load.</summary>
            Plain,
            /// <summary>Audio to Video with the song kept: adopt its epoch, attach the video muted and paused.</summary>
            BeginAttach,
            /// <summary>Video to Audio: resume the parked song at the carried position, detach the video.</summary>
            ResumeParked,
            /// <summary>The attach faulted and retries: the song keeps playing, the video re-opens muted and paused.</summary>
            RetryAttach,
            /// <summary>The attach was demoted to audio (or the toggle undone before the cut): the video is torn down and
            /// the song, never stopped, carries on.</summary>
            KeepAudio,
            /// <summary>Another load while attaching: the window ends, both hosts stop, the load takes the ordinary path.</summary>
            AbortAttach,
        }

        /// <summary>Pure: <see cref="LoadPlan"/> from the executor's facts. <paramref name="outgoingPlaying"/> is the song
        /// audible when nothing is attaching, and the song's session still ALIVE (not faulted, not disposed) while one is.</summary>
        public static LoadPlan PlanLoad(bool attaching, bool sameRowAsAttach, PlayableKind current, PlayableKind next,
            LoadOrigin origin, bool outgoingPlaying, long parkedAgeMs)
        {
            if (attaching)
            {
                if (!outgoingPlaying || !sameRowAsAttach) return LoadPlan.AbortAttach;
                if (origin == LoadOrigin.VideoRecovery) return next == PlayableKind.Video ? LoadPlan.RetryAttach : LoadPlan.KeepAudio;
                if (origin == LoadOrigin.MediaKindRefresh && next != PlayableKind.Video) return LoadPlan.KeepAudio;
                return LoadPlan.AbortAttach;
            }
            return Handoff(current, next, origin, outgoingPlaying, parkedAgeMs) switch
            {
                HostHandoff.StopAfterSuccessor => LoadPlan.BeginAttach,
                HostHandoff.ResumeParked => LoadPlan.ResumeParked,
                _ => LoadPlan.Plain,
            };
        }

        /// <summary>Does transport (pause, resume, seek, scrub) go to the VIDEO host? The host that holds the row is the
        /// video, but while the video is still attaching the song is the audible one and takes the transport.</summary>
        public static bool VideoIsAudible(PlayableKind host, bool attaching) => host == PlayableKind.Video && !attaching;

        /// <summary>What the attach window's tick decides about the video that is attaching.</summary>
        public enum AttachVerdict : byte
        {
            /// <summary>Nothing yet: the song keeps playing.</summary>
            Wait,
            /// <summary>The paused open presented no frame: play it muted so it does (the cut still waits for the frame).</summary>
            Preroll,
            /// <summary>The video has a presented frame: park the song and start the video at the audio clock.</summary>
            Cut,
            /// <summary>Nothing presented inside the budget: a video fault, the song keeps playing.</summary>
            TimedOut,
        }

        /// <summary>How long a paused, open video may sit without a frame before it is played muted to get one.</summary>
        public const long AttachPrerollAfterMs = 2_500;

        /// <summary>How long the window waits for a frame before it gives up on the video.</summary>
        public const long AttachBudgetMs = 12_000;

        /// <summary>Pure: the attach window's verdict at <paramref name="sinceBeginMs"/> after it opened.</summary>
        public static AttachVerdict JudgeAttach(long sinceBeginMs, bool sessionOpen, bool framePresented, bool prerolled)
        {
            if (framePresented) return AttachVerdict.Cut;
            if (sinceBeginMs >= AttachBudgetMs) return AttachVerdict.TimedOut;
            if (sessionOpen && !prerolled && sinceBeginMs >= AttachPrerollAfterMs) return AttachVerdict.Preroll;
            return AttachVerdict.Wait;
        }

        /// <summary>Whether the ONE current-media HOST INSTANCE actually changes. <see cref="PlayableKind.Audio"/> and
        /// <see cref="PlayableKind.LocalFile"/> share the SAME host — only a <see cref="PlayableKind.Video"/> boundary
        /// flips to (or away from) the video host, so an Audio↔LocalFile change stays a same-host reload and keeps the
        /// fast-start / prepared-next path untouched.</summary>
        public static bool HostChanges(PlayableKind current, PlayableKind next)
            => (current == PlayableKind.Video) != (next == PlayableKind.Video);
    }

    /// <summary>What the audio host does with a seek request, decided against the state of the serialized pump at the
    /// moment the seek op RUNS (never earlier — the answer depends on ops that ran before it).</summary>
    public enum SeekAdmission : byte
    {
        /// <summary>Hand the seek to the engine now: a session is open and its byte source can serve the target.</summary>
        ApplyNow,
        /// <summary>Park the target and apply it after the next body attach / session open — the engine's seek would
        /// otherwise block the pump waiting for bytes that only a LATER pump op can attach.</summary>
        Defer,
    }

    /// <summary>The pure decision behind the audio host's seek. It exists because of one deadlock: the controller
    /// enqueues <c>LoadFastStart</c> → <c>Seek(resumePositionMs)</c> → (later) <c>SupplyBody</c> onto ONE serialized
    /// pump, and the engine's seek holds its replacement gate until the decode producer has PCM at the target. A
    /// fast-start session owns only the ~80 KB clear head; a target beyond it makes the decoder block waiting for the
    /// body attach that is the very next op in the pump, BEHIND the seek. Nothing completes; the bar buffers forever.
    /// A launch restore at a saved position and a video→audio swap mid-track both take this path.</summary>
    public static class SeekGate
    {
        /// <param name="hasSession">An engine session is open (a deferred-open load has none until its body attaches).</param>
        /// <param name="sourceCanServeBeyondHead">The active byte source can read past its clear head: a Spotify stream
        /// with its body attached, or a source that never had a head/body split (local file, module stream).</param>
        public static SeekAdmission Decide(bool hasSession, bool sourceCanServeBeyondHead)
            => hasSession && sourceCanServeBeyondHead ? SeekAdmission.ApplyNow : SeekAdmission.Defer;

        /// <summary>The position the host should REPORT while a seek is parked: the parked TARGET. The session's own
        /// clock still reads the pre-seek position (0 for a fresh load), and publishing that would show 0:00 for a
        /// track the user resumed at 3:45. A negative <paramref name="pendingSeekMs"/> means nothing is parked.</summary>
        public static long ReportedPositionMs(long pendingSeekMs, long clockPositionMs)
            => pendingSeekMs >= 0 ? pendingSeekMs : clockPositionMs;
    }

    /// <summary>The buffering-bar-on-a-paused-restored-track fix. A launch-recovery restore loads the current track
    /// PAUSED so the bar can show it at its saved position; the host announced Prebuffering/Buffering anyway while
    /// attaching the head and body — work it does whether or not anyone asked to HEAR it — and with no Play() ever
    /// called the ticker that retires the flag never started. The indeterminate bar latched until the user pressed
    /// play.</summary>
    public static class PlayIntentGate
    {
        /// <summary>A load nobody asked to hear announces nothing: buffering while attaching is expected work, not a
        /// state the UI needs to show. Once there IS play intent every buffering signal is real.</summary>
        public static bool ShouldAnnounceBuffering(bool playIntent) => playIntent;
    }

    /// <summary>Frame-domain arithmetic for the gapless join, in ONE place. A session's sample clock counts frames
    /// consumed since THAT session was built (a seek rebases the position clock, never the sample clock; a
    /// device-format soft reload builds a NEW session at clock 0 and seeks it to the saved playhead). Every writer of
    /// the active track's natural-end frame therefore expresses it as "clock now + frames still to play", never as
    /// "frames from track start" — computing it track-absolute once at open is what scheduled a mid-track reopen's
    /// join hundreds of seconds into the future.</summary>
    public static class GaplessJoinClock
    {
        public static long MsToFrames(long ms, int rate) => ms * rate / 1000L;

        /// <summary>The active track's natural-end frame, on the session clock, given where the playhead is now.</summary>
        public static long JoinFrameFor(long sampleClockNow, long durationMs, long playheadMs, int rate)
            => sampleClockNow + MsToFrames(Math.Max(0L, durationMs - playheadMs), rate);

        /// <summary>Where to start the next voice: never in the past, and never further out than the active track's own
        /// remaining time + 100 ms — a stale estimate degrades to a ≤100 ms butt-join instead of a 164 s stall.</summary>
        public static long ScheduleJoin(long activeJoinFrame, long sampleClockNow, long remainingMs, int rate)
        {
            long join = Math.Max(activeJoinFrame, sampleClockNow);
            long bound = sampleClockNow + MsToFrames(Math.Max(0L, remainingMs), rate) + rate / 10;
            return Math.Min(join, bound);
        }

        /// <summary>Where a crossfade starts and how long it runs, given the outgoing voice's end frame
        /// (<paramref name="activeEnd"/>, already bounded by <see cref="ScheduleJoin"/>): it ENDS on that frame, so the
        /// outgoing track's last sample is the fade's last frame and the two tracks overlap by exactly the fade. Never in the
        /// past: a commit that comes too late for the whole fade starts now and shortens the fade to what is left, so the
        /// fade-out still ends where the content does. Never longer than the incoming voice (<paramref name="incomingFrames"/>,
        /// −1 when unknown). PURE.</summary>
        public static (long Start, int Frames) ScheduleFade(long activeEnd, long sampleClockNow, int fadeFrames, long incomingFrames)
        {
            long start = Math.Max(activeEnd - fadeFrames, sampleClockNow);
            long frames = Math.Max(1L, Math.Min(fadeFrames, activeEnd - start));
            if (incomingFrames > 0) frames = Math.Min(frames, incomingFrames);
            return (start, (int)frames);
        }

        /// <summary>A primed voice is only spliceable into a mixer running at the rate it was resampled for.</summary>
        public static bool PrimedSlotMatches(int primedMixRate, int sessionRate) => primedMixRate == sessionRate;

        /// <summary>May the join commit right now? Never into a session a soft reload may replace, and never while the
        /// reported playhead is a stale 0 — with a stale playhead "duration − position" reads as "the whole track
        /// remains" and the join is scheduled off a clock that is not this track's.</summary>
        public static bool CanCommit(bool clockStale, bool softReloading) => !clockStale && !softReloading;
    }

    /// <summary>What the host does with the live session after the engine swapped the output sink underneath it.</summary>
    public enum DeviceRecoveryAction : byte
    {
        /// <summary>Rate changed, body reopenable: build a NEW session/graph at the live rate, restore the playhead.</summary>
        ReopenNewGraph,
        /// <summary>Same rate, reopenable body: the existing graph can still render on the new sink.</summary>
        AdoptIntoExistingGraph,
        /// <summary>Same rate, body not reopenable: keep the session and make sure it is audible (a swap can leave the
        /// transport parked).</summary>
        KeepSession,
        /// <summary>Rate changed, body not reopenable: the session stays SILENT and the host cannot rebuild in place —
        /// surface an honest fault so the reducer records it and the bar offers Retry.</summary>
        ReloadThroughController,
    }

    /// <summary>The pure decision behind a device-format recovery. A rate-changed sink rebuild latches "requires graph
    /// rebuild" one-way — the mixer/decoder graph bound at prepare time cannot render on the new device and the
    /// session stays SILENT until a new graph exists — so "leave the old session playing" is only a benign no-op for a
    /// SAME-rate swap. Every early exit of the soft reload routes through here, so a rate change ends in an audible
    /// session or a Retry, never in silence until the next track.</summary>
    public static class DeviceRecoveryPlan
    {
        public static DeviceRecoveryAction Decide(bool requiresGraphRebuild, bool canReopen)
            => canReopen
                ? (requiresGraphRebuild ? DeviceRecoveryAction.ReopenNewGraph : DeviceRecoveryAction.AdoptIntoExistingGraph)
                : requiresGraphRebuild ? DeviceRecoveryAction.ReloadThroughController : DeviceRecoveryAction.KeepSession;
    }

    /// <summary>How a this-PC output reaches it (an app's words for the engine's <c>AudioEndpointBus</c>).</summary>
    public enum OutputConnection : byte { Unknown, BuiltIn, Bluetooth, Usb, Hdmi, DisplayPort, Display }

    /// <summary>Which icon a this-PC output wears: what it is, not how it is connected (a USB adapter whose endpoint says
    /// "Speakers" is a USB device to its owner; built-in speakers are the laptop itself).</summary>
    public enum OutputLook : byte { Speakers, Headphones, Display, Usb, Laptop }

    /// <summary>How an OS audio endpoint is NAMED, which ones the picker offers and which icon each wears (the owner's complaint,
    /// 2026-11-19: Windows' raw endpoint names such as "Headphones (Alex's AirPods Max - Find My)" and "Speakers (Qualcomm(R)
    /// Aqstic(TM) Audio Adapter Device)", a headphones icon on speakers, and a hands-free twin of every Bluetooth headset). Pure:
    /// the facts in, the rows out, so the fake roster and a real machine take the same rules.
    /// <list type="bullet">
    /// <item>The label is the DEVICE's own name (its interface name, "Alex's AirPods Max"), cleaned of driver noise ("(R)", "(TM)",
    /// "Audio Adapter Device", " - Find My"); a part of this PC is "Built-in speakers" or "Headphone jack"; a display is its model
    /// name (the endpoint's description); two outputs that would read the same add their description.</item>
    /// <item>A hands-free twin is hidden: a headset endpoint that shares its device's container with a stereo endpoint (the
    /// Bluetooth hands-free profile beside A2DP; on Snapdragon the hands-free endpoint is offloaded to the audio adapter but keeps
    /// the headset's container). A part of this PC never counts: the headset jack shares the machine's container with the speakers.</item>
    /// <item>An endpoint whose container is a Bluetooth device's is Bluetooth too, whatever stack created it.</item>
    /// </list></summary>
    public static class AudioDeviceNaming
    {
        /// <summary>The OS facts of one active render endpoint.</summary>
        /// <param name="Id">The endpoint id.</param>
        /// <param name="FriendlyName">Windows' endpoint name ("Headphones (Alex's AirPods Max - Find My)").</param>
        /// <param name="DeviceName">The device's own name ("Alex's AirPods Max - Find My"), or "".</param>
        /// <param name="Description">The endpoint's description ("Headphones", a display's model), or "".</param>
        /// <param name="FormFactor">The Windows EndpointFormFactor (1 speakers, 3 headphones, 5 headset, 8 SPDIF, 9 digital display).</param>
        /// <param name="Connection">How it reaches the machine.</param>
        /// <param name="Container">The device's container id, or "" when not reported.</param>
        /// <param name="MachineContainer">The container is this computer's own (a part of this PC).</param>
        /// <param name="IsDefault">Windows plays on it by default.</param>
        public readonly record struct Facts(string Id, string FriendlyName, string DeviceName, string Description, uint FormFactor,
            OutputConnection Connection, string Container, bool MachineContainer, bool IsDefault);

        const uint Speakers = 1, Headphones = 3, Headset = 5, Spdif = 8, DigitalDisplay = 9;

        /// <summary>The noise drivers put in device names, removed wherever it stands (case-insensitive).</summary>
        static readonly string[] s_noise = ["(R)", "(TM)", "(C)", "®", "™", "©"];

        /// <summary>The trailing phrases a driver appends to an adapter's name; removed from the end, longest first.</summary>
        static readonly string[] s_suffixes =
        [
            " - Find My", " High Definition Audio Device", " Audio Adapter Device", " Audio Device", " Audio Adapter",
        ];

        /// <summary>A device or adapter name without its driver noise: "Qualcomm(R) Aqstic(TM) Audio Adapter Device" is "Qualcomm Aqstic",
        /// "Alex's AirPods Max - Find My" is "Alex's AirPods Max". Null or blank in, "" out.</summary>
        public static string Clean(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            string s = name;
            foreach (string n in s_noise) s = s.Replace(n, "", StringComparison.OrdinalIgnoreCase);
            s = Collapse(s);
            bool trimmed = true;
            while (trimmed)
            {
                trimmed = false;
                foreach (string suffix in s_suffixes)
                    if (s.Length > suffix.Length && s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    {
                        s = s[..^suffix.Length].TrimEnd(' ', '-', ',');
                        trimmed = true;
                    }
            }
            return s;
        }

        static string Collapse(string s)
        {
            var b = new System.Text.StringBuilder(s.Length);
            bool space = false;
            foreach (char c in s.Trim())
            {
                if (char.IsWhiteSpace(c)) { if (!space) b.Append(' '); space = true; }
                else { b.Append(c); space = false; }
            }
            return b.ToString();
        }

        /// <summary>The device inside Windows' "Description (Device)" name, or "".</summary>
        static string Parenthetical(string friendly)
        {
            int open = friendly.IndexOf(" (", StringComparison.Ordinal);
            return open > 0 && friendly.EndsWith(')') ? friendly[(open + 2)..^1] : "";
        }

        static bool IsDisplay(in Facts f)
            => f.FormFactor == DigitalDisplay || f.Connection is OutputConnection.Hdmi or OutputConnection.DisplayPort or OutputConnection.Display;

        /// <summary>The icon an output wears: headphones for headphones and headsets, a display for a display, the laptop for built-in
        /// speakers, USB for any other USB device, speakers otherwise.</summary>
        public static OutputLook LookOf(in Facts f)
            => f.FormFactor is Headphones or Headset ? OutputLook.Headphones
             : IsDisplay(in f) ? OutputLook.Display
             : f.Connection == OutputConnection.BuiltIn ? OutputLook.Laptop
             : f.Connection == OutputConnection.Usb ? OutputLook.Usb
             : OutputLook.Speakers;

        /// <summary>The plain label of one output (see the class summary). <paramref name="builtInSpeakers"/> and
        /// <paramref name="headphoneJack"/> are the localized words for a part of this PC.</summary>
        public static string Label(in Facts f, string builtInSpeakers, string headphoneJack)
        {
            if (f.Connection == OutputConnection.BuiltIn)
            {
                if (f.FormFactor is Headphones or Headset) return headphoneJack;
                if (f.FormFactor is Speakers or uint.MaxValue) return builtInSpeakers;
                return Clean(f.Description) is { Length: > 0 } built ? built : builtInSpeakers;
            }
            if (IsDisplay(in f) && Clean(f.Description) is { Length: > 0 } model) return model;
            if (Clean(f.DeviceName) is { Length: > 0 } device) return device;
            if (Clean(Parenthetical(f.FriendlyName)) is { Length: > 0 } inner) return inner;
            if (Clean(f.Description) is { Length: > 0 } description) return description;
            return Clean(f.FriendlyName) is { Length: > 0 } friendly ? friendly : f.Id;
        }

        /// <summary>A hands-free twin: a headset endpoint whose device (its container, never this PC's own) also has a stereo endpoint.</summary>
        public static bool IsHandsFreeTwin(in Facts f, ReadOnlySpan<Facts> all)
        {
            if (f.FormFactor != Headset || f.MachineContainer || f.Container.Length == 0) return false;
            foreach (ref readonly Facts other in all)
                if (other.Id != f.Id && other.FormFactor != Headset && string.Equals(other.Container, f.Container, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>The connection an endpoint shows: its own, else Bluetooth when it shares its container with a Bluetooth endpoint (the
        /// offloaded hands-free endpoint of a headset whose stereo endpoint is not up).</summary>
        static OutputConnection ConnectionOf(in Facts f, ReadOnlySpan<Facts> all)
        {
            if (f.Connection != OutputConnection.Unknown || f.MachineContainer || f.Container.Length == 0) return f.Connection;
            foreach (ref readonly Facts other in all)
                if (other.Connection == OutputConnection.Bluetooth && string.Equals(other.Container, f.Container, StringComparison.OrdinalIgnoreCase))
                    return OutputConnection.Bluetooth;
            return OutputConnection.Unknown;
        }

        /// <summary>The form factor folded to the wire's output type (<c>audio_output_device_info</c>), as it was before the picker named
        /// outputs: 1 speakers, 2 headphones or a headset, 4 a digital output, 0 anything else.</summary>
        static byte WireKind(uint formFactor) => formFactor switch { Headphones or Headset => 2, Spdif or DigitalDisplay => 4, Speakers => 1, _ => 0 };

        /// <summary>The outputs the picker offers, in the OS's order: hands-free twins hidden, each named, iconed and connected, two that
        /// would read the same told apart by their description.</summary>
        public static Audio.LocalAudioDevice[] Outputs(ReadOnlySpan<Facts> all, string builtInSpeakers, string headphoneJack)
        {
            var rows = new List<Audio.LocalAudioDevice>(all.Length);
            var descriptions = new List<string>(all.Length);
            foreach (ref readonly Facts f in all)
            {
                if (IsHandsFreeTwin(in f, all)) continue;
                var connected = f with { Connection = ConnectionOf(in f, all) };
                rows.Add(new Audio.LocalAudioDevice(f.Id, Label(in connected, builtInSpeakers, headphoneJack), WireKind(f.FormFactor), f.IsDefault)
                {
                    Connection = connected.Connection, Look = LookOf(in connected),
                });
                descriptions.Add(Clean(f.Description));
            }
            for (int i = 0; i < rows.Count; i++)
            {
                bool twin = false;
                for (int j = 0; j < rows.Count && !twin; j++)
                    twin = j != i && string.Equals(rows[i].Name, rows[j].Name, StringComparison.OrdinalIgnoreCase)
                           && !string.Equals(descriptions[i], descriptions[j], StringComparison.OrdinalIgnoreCase);
                if (twin && descriptions[i].Length > 0) rows[i] = rows[i] with { Name = rows[i].Name + " (" + descriptions[i] + ")" };
            }
            return rows.ToArray();
        }
    }
}
