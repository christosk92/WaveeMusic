// ── Playback/Playback.Host.Context.cs ────────────────────────────────────────────────────────────────────────────────
// Playing a context: the context resolve and its start, rows a caller holds, radio, the queue reorder, a controller's
// add-to-queue, the launch restore, and the play report (registration, resume points and their local progress mirror,
// the play log), plus where an episode load starts (the row's progress, podcast plan §5.8). The inbound Connect
// intake (play / transfer / set_queue / update_context, in arrival order) is `Playback.Host.Remote.cs`; autoplay and its
// pages are `Playback.Host.Autoplay.cs`.
//
// Role: SHELL
// Owner: G
// Wave: gap batch B3 (+ B3c: the kept user queue, PlayRows, the station path, the resolved-start slot, the uid book;
//       + R4-1: context paging, the registration's playback id on the wire; the scope-switch rebind these writes call
//       first lives in `Playback.Host.Wire.cs`)
// Budget: 600 lines
// Spec: gap register G-070, G-071 (host half), G-074, G-075, G-076, G-078, G-079, G-080, G-241, G-242
//
// A NAMED PARTIAL OF `Playback.Host.cs`, declared when the loop passed 30 % over its 800-line budget. The same SHELL
// rules: the UI thread owns the queue and the tables (C1), blocking work runs on an api thread (`Spotify.Api.Run`) and
// comes back through `ToUi` or `Post` (C9), and every decision it applies is a pure rule in `Playback.Transitions.cs`
// (`RemotePlan`, `QueueUid`, `ShuffleOrder`, `RestorePoint`) rather than restated here.
//
// A CONTEXT LOAD, ONE PATH FOR THREE INTAKES:
//
//   PlayContext(uri | "spotify:station:…")  ─┐
//   StartRadio(seed), nothing live here      │   (seed → its inspiredby-mix playlist first; a LIVE deck parks it
//   RemoteLoadArrived(play)                  ├─▶ instead — §3a)
//   RemoteLoadArrived(transfer)             ─┘   rows (embedded, or ContextResolve on an api thread) ─▶ StartContext:
//                                                   history ≤ 50 │ now playing │ kept user queue (play) or the
//                                                   transfer's queue │ next up (shuffled?)
//                                                   ─▶ Queue.Replace ─▶ ShuffleOrdered · Repeat · PlayFrom(cause, paused, from)
//
//   PlayRows(rows, start) / PlayContext(a playable) ─▶ RemotePlan.Layout (the same shape, rows the caller holds)
//                                                   ─▶ Queue.Replace ─▶ Entities.Publish ─▶ Play
//
// A CONTEXT BIGGER THAN ONE PAGE (G-242): the resolve's next_page_url is kept with the context (`s_pageUrl`) and the
// reducer is told (`ContextPages`); its run-out asks for the page (`fx.Page` → RequestPage) before autoplay, the rows are
// appended as Context NextUp, and a station — which autoplay refuses — pages for as long as its pages name a next one.
//
// THE USER'S QUEUE SURVIVES A NEW CONTEXT (0.2.9 `SetContext(keepUserQueue: true)`): every play keeps the queued rows
// still waiting and lands them straight after the new deck row (`RemotePlan.KeptQueue`); only a transfer replaces them
// with the remote's own.
//
// THE AUTOPLAY TAIL SURVIVES THE SAME CONTEXT (`RemotePlan.SameContext` / `KeptAutoplay`): a play that lands the context
// already playing keeps the autoplay rows after the new context run and keeps the held autoplay page, so the reducer's
// Refill does not ask autoplay for the same context on every track change. A different context drops both.
//
// Every intake is sequence-numbered: a resolve answering after a newer load (or a takeover) is dropped, and its pooled
// buffer goes back either way.

using System.Buffers;
using System.Security.Cryptography;

using FluentGpu.Foundation;
using FluentGpu.Signals;

using ClusterBuffer = Wavee.Spotify.Decode.ClusterBuffer;
using ClusterTrack = Wavee.Spotify.Decode.ClusterTrack;
using RemoteCmd = Wavee.Spotify.Decode.RemoteCmd;
using RemoteLoad = Wavee.Spotify.Decode.RemoteLoad;
using RepeatMode = Wavee.Spotify.Decode.RepeatMode;

namespace Wavee;

public static partial class Playback
{
    // ── 1. the seams the shell installs ────────────────────────────────────────────────────────────────────────────

    /// <summary>A row's audio began — one call per registration, however many reloads it lives through (G-079). Owner
    /// I's `Shell.Host.cs` installs <c>(track, context, unixMs) =&gt; PlayLog.Append(...)</c>; null records nothing.</summary>
    public static Action<EntityId, EntityId, long>? PlayStarted { get; set; }

    /// <summary>Persist the deck for the next launch (G-078). Owner I's session document installs it; it is called on
    /// every snapshot-worthy transition (play, pause, seek on a parked deck, volume, sign-out) and must debounce its own
    /// write. <see cref="RestorePointNow"/> is the exit tail's final read.</summary>
    public static Action<RestorePoint>? PersistDeck { get; set; }

    /// <summary>The deck as a restore point, NOW (UI thread) — the exit tail's last write.</summary>
    public static RestorePoint RestorePointNow() => RestorePoint.Of(in s_state, FrameNowMs());

    /// <summary>Bumped by every context load — local, inbound or a held row set — so a resolve answering after a newer one
    /// is dropped. The inbound load's intake lives in `Playback.Host.Remote.cs`.</summary>
    static long s_contextSeq;

    // ── 3. playing a context (G-070) ───────────────────────────────────────────────────────────────────────────────

    /// <summary>Play a CONTEXT — an album, a playlist, an artist, a show, the collection, a station — from its head, from
    /// <paramref name="startAt"/> when named, at <paramref name="fromMs"/>. UI thread. A playable uri plays as a one-row
    /// context at once (<see cref="PlayRows"/>, which keeps the user's queue); anything else is resolved on an api thread
    /// first. Owner Q's <c>Queue.InstallUi</c> installs it as <c>Shell.OnPlayContext</c> and the Play verb.</summary>
    public static void PlayContext(EntityId context, EntityId startAt = default, int fromMs = -1)
    {
        if (context.IsEmpty || Entities.Current is null) return;
        // Another device owns playback: the click is a COMMAND to it, never a resolve here (StartContext would drop the
        // load anyway once it saw the foreign owner, and the listener saw nothing happen — 2026-09-16). The same desktop
        // `play` envelope a row click forwards from the reducer (DoPlay → ForwardPlay), sent straight from the host
        // because there is no row to post yet.
        if (ForwardPlayToOwner(context, startAt, fromMs)) return;
        // A list of files on this PC (Local Files) is no Spotify context: it plays from the rows it holds, never a resolve,
        // which Spotify refuses for a wavee:local: uri (Play all and Shuffle on "On this PC" did nothing, #240).
        if (context.Provider == EntityProvider.Local && context.Kind == EntityKind.Playlist)
        {
            PlayLocalList(context, startAt, fromMs);
            return;
        }
        if (context.IsPlayable)
        {
            EntityRef row = Entities.Ref(context);
            if (row.IsNone) return;
            LocalLibrary.RuleItem(context);   // a spotify:local: uri played on its own (a link, the inspector): ruled before its play
            Span<EntityRef> one = [row];
            PlayRows(one, 0, context, fromMs);
            return;
        }

        ClusterBuffer buffer = ClusterBuffer.Rent();
        var load = default(RemoteLoad);
        load.Kind = RemoteCmd.Play;
        load.SkipToIndex = -1;
        load.SeekToMs = Math.Max(-1, fromMs);
        load.Shuffle = -1;
        load.Repeat = -1;
        load.Speed = 1.0;
        Span<byte> text = stackalloc byte[512];
        load.ContextUri = buffer.AddText(text[..context.Format(text)]);
        if (!startAt.IsEmpty) load.SkipToUri = buffer.AddText(text[..startAt.Format(text)]);
        // A list served by a lexicon session (the DJ: its lexicon_context_url attribute) plays from that url, as the official client
        // builds {uri, url} for it (plan-dj §2.1.1, §3a); ResolveContext branches on it. Before the list's row holds its attributes (they
        // are not persisted), the url the session document kept for a restored DJ deck stands in (SeedDjUrl): never the bare uri.
        string lexicon = context.Kind == EntityKind.Playlist ? Dj.ListUrl(context) : "";
        if (!Dj.IsLexicon(lexicon) && context.Kind == EntityKind.Playlist) lexicon = SeedDjUrl(context);
        if (lexicon.Length > 0)
        {
            load.ContextUrl = buffer.AddText(System.Text.Encoding.UTF8.GetBytes(lexicon));
            // Its format attributes are the play's context metadata, as the official client's local start carries them into what its
            // player publishes beside the session's (plan-dj §1.9 f21; CaptureOrigin merges both).
            if (Dj.ListMetadataJson(context) is { Length: > 0 } attributes)
                load.ContextMetadata = buffer.AddText(System.Text.Encoding.UTF8.GetBytes(attributes));
        }
        ResolveContext(++s_contextSeq, context.Text, load, buffer, ClaimCause.UserPlay);
    }

    /// <summary>While another device owns playback (<see cref="Queue.LocalQueueWritable"/>), hand a play to IT — the
    /// desktop <c>play</c> envelope a row click forwards from the reducer (DoPlay → ForwardPlay) — and touch no local row.
    /// True when the play was the owner's (sent, or refused because it is not in the roster); false when it is ours to run.
    /// <paramref name="rows"/> / <paramref name="start"/> / <paramref name="facts"/> are the rows a page holds
    /// (<see cref="PlayRows"/>): a playlist's go inline in the order shown, the row by its list uid and index (remote-play
    /// plan 4.1, 4.2).</summary>
    static bool ForwardPlayToOwner(EntityId context, EntityId startAt, int fromMs, ReadOnlySpan<EntityRef> rows = default, int start = -1,
        PageFacts? facts = null, bool? shuffle = null)
    {
        if (!ForwardsPlays) return false;
        if (PlaysOnlyHere(context, startAt))
        {
            Log.Info("playback", "a file on this PC plays here: the play claims playback from " + Devices.NameOf(s_state.Own.Device));
            return false;
        }
        string target = Devices.IdOf(s_state.Own.Device);
        if (target.Length == 0) { Log.Warn("playback", "play dropped: the owner is not in the roster"); return true; }
        // The one play send (Playback.Host.Forward.cs): the Liked rule, then the envelope.
        SendPlay(target, s_state.Own.Device, ForwardPlayEnvelope.For(context, startAt), startAt, shuffle ?? s_state.Shuffle, fromMs, null, false,
            rows, start, facts);
        return true;
    }

    /// <summary>Does this play name a file on this PC (the row, or a list of them when no row is named)? Such a play is never handed to
    /// another device: none can open the file (#240). PURE.</summary>
    static bool PlaysOnlyHere(EntityId context, EntityId startAt)
        => startAt.Provider == EntityProvider.Local || (startAt.IsEmpty && context.Provider == EntityProvider.Local);

    /// <summary>A local list (Local Files) played from its own rows, from <paramref name="startAt"/> when it holds it; a shuffled play with
    /// no row named starts on a random row, as a shuffled context resolve does. UI thread.</summary>
    static void PlayLocalList(EntityId list, EntityId startAt, int fromMs)
    {
        EntityRef listRef = Entities.Ref(list);
        if (listRef.IsNone) return;
        ReadOnlySpan<int> slots = new Playlist(listRef.Slot).TrackSlots;
        if (slots.Length == 0) { Log.Info("playback", "local list has nothing to play"); return; }
        var rows = new EntityRef[slots.Length];
        int start = -1;
        for (int k = 0; k < slots.Length; k++)
        {
            rows[k] = new EntityRef(EntityKind.Track, slots[k]);
            if (start < 0 && !startAt.IsEmpty && rows[k].Id.Equals(startAt)) start = k;
        }
        if (start < 0 && !startAt.IsEmpty) start = 0;
        PlayRows(rows, start, list, fromMs);
    }

    /// <summary>Play a context named by its uri TEXT — a station (<c>spotify:station:track:…</c>), a radio, any context
    /// uri that is not a catalog row of its own. The text becomes a text-form <see cref="EntityId"/> (kind Unknown,
    /// provider Spotify), which is what <see cref="State.Context"/> and the PUT body carry, and from there the resolve, the
    /// queue build and autoplay's refusal of an infinite context are exactly the ones every other context takes. UI thread
    /// (the parse interns).</summary>
    public static void PlayContext(string contextUri, EntityId startAt = default, int fromMs = -1)
    {
        if (string.IsNullOrEmpty(contextUri) || Entities.Current is null) return;
        PlayContext(EntityId.Parse(contextUri.AsSpan()), startAt, fromMs);
    }

    // ── 3a. "Start radio" (G-251, D34 — 0.2.9 `PlaybackController.StartRadioAsync`) ──────────────────────────────────
    //
    //   StartRadio(seed) ─▶ api thread: RadioSeed(seed) → mediaItems[0].uri ─▶ ContextResolve(playlist) into ONE buffer
    //                    ─▶ UI thread, LandRadio:
    //                         no radio / empty / superseded        ─▶ RadioOutcome(Started: false)      → "Couldn't start radio"
    //                         RemotePlan.RadioParks == false        ─▶ Resolved(…) → the one context path → plays row 0 now
    //                         a track is live on this deck (PARK)  ─▶ ParkRadio: history │ deck (untouched) │ kept queue │
    //                                                                  radio rows as Context NextUp (the deck's own recording
    //                                                                  dropped) ─▶ Queue.Replace ─▶ SwitchContext (no Play,
    //                                                                  no load) ─▶ ContextPages follows the playlist's pages
    //
    // The park never touches the audio host: the deck row keeps its slot, cursor index, epoch and registration, and the
    // reducer's next-row arm simply reads the rewritten rows behind it. `done` is invoked on the UI thread exactly once.

    /// <summary>What "Start radio" did (G-251), for the toast the UI raises: <see cref="Started"/> with the radio
    /// <see cref="Playlist"/> (its page is the toast's "Open playlist" action), <see cref="Parked"/> when the current
    /// track was left to finish first; <c>Started == false</c> is "Couldn't start radio". <see cref="Name"/> is a display
    /// name a caller who knows one may fill in (the host does not know the playlist's title).</summary>
    public readonly record struct RadioOutcome(bool Started, EntityId Playlist, string? Name, bool Parked);

    /// <summary><c>ActionServices.StartRadio</c>: song radio or artist radio from <paramref name="seed"/>, 0.2.9's way.
    /// The seed resolves to its REAL radio playlist (<c>inspiredby-mix</c>, <see cref="Spotify.Api.RadioSeed"/>), the
    /// playlist resolves like any other context, and then: nothing live on this deck → it plays from its first row
    /// through the one context path; a track playing here → it is PARKED behind that track, which finishes untouched,
    /// and becomes the context (<see cref="RemotePlan.RadioParks"/>, <see cref="RemotePlan.RadioAfterCurrent"/>). A
    /// seed with no radio, a refused resolve or an empty playlist changes nothing. <paramref name="done"/> gets the
    /// outcome on the UI thread, exactly once. UI thread.</summary>
    public static void StartRadio(EntityUri seed, Action<RadioOutcome>? done = null)
    {
        string seedUri = RemotePlan.RadioSeedUri(seed.Id);
        if (seedUri.Length == 0 || Entities.Current is null)
        {
            Log.Info("playback", "radio: the seed has no radio (kind=" + seed.Kind + ")");
            done?.Invoke(default);
            return;
        }
        long seq = s_contextSeq;                           // a context loaded after this click wins over the radio
        ClusterBuffer buffer = ClusterBuffer.Rent();
        bool queued = Spotify.Api.Run(() =>
        {
            string playlist = "", pageUrl = "";
            int start = buffer.TrackCount, count = 0;
            var load = default(RemoteLoad);
            load.Kind = RemoteCmd.Play;
            load.SkipToIndex = -1;
            load.Shuffle = -1;
            load.Repeat = -1;
            load.Speed = 1.0;
            try
            {
                // Every answer here is decoded into the cluster buffer and dropped: lent, never a heap array (Platform/Bodies.cs).
                using Bodies.LendScope lent = Bodies.Lend();
                Spotify.Api.Result seedResult = Spotify.Api.RadioSeed(seedUri, CancellationToken.None);
                if (seedResult.Ok && seedResult.Length > 0) playlist = Spotify.Decode.RadioPlaylistUri(seedResult.Bytes) ?? "";
                else Log.Warn("playback", "radio: seed refused (" + seedResult.Status + ") " + seedUri);
                if (playlist.Length > 0)
                {
                    load.ContextUri = buffer.AddText(System.Text.Encoding.UTF8.GetBytes(playlist));
                    Spotify.Api.Result result = Spotify.Api.ContextResolve(playlist, CancellationToken.None);
                    if (result.Ok && result.Length > 0)
                    {
                        Spotify.Decode.ContextPage page = Spotify.Decode.ContextResolve(result.Bytes, buffer);
                        start = page.TrackStart;
                        count = page.TrackCount;
                        if (!page.NextPageUrl.IsEmpty) pageUrl = System.Text.Encoding.UTF8.GetString(buffer.Utf8(page.NextPageUrl));
                    }
                    else Log.Warn("playback", "radio: playlist resolve refused (" + result.Status + ") " + playlist);
                }
            }
            catch (Exception ex) { Log.Warn("playback", "radio: resolve failed", ex); }
            ToUi(() => LandRadio(seq, seedUri, playlist, in load, buffer, start, count, pageUrl, done));
        });
        if (queued) return;
        Log.Warn("playback", "radio: refused: the api queue is full");
        ClusterBuffer.Return(buffer);
        done?.Invoke(default);
    }

    /// <summary>UI thread: the radio resolved (or did not). Decides park-or-play on the deck AS IT IS NOW — not as it was
    /// at the click — hands the buffer to the context path's slot when it plays at once, and returns it otherwise.</summary>
    static void LandRadio(long seq, string seedUri, string playlist, in RemoteLoad load, ClusterBuffer buffer,
        int start, int count, string pageUrl, Action<RadioOutcome>? done)
    {
        bool owned = true, started = false, parked = false;
        EntityId playlistId = default;
        try
        {
            if (playlist.Length == 0 || count == 0 || Entities.Current is null)
            {
                Log.Info("playback", "radio: unavailable for " + seedUri + (playlist.Length == 0 ? " (no playlist)" : " (empty playlist)"));
                return;
            }
            if (seq != s_contextSeq) { Log.Info("playback", "radio: dropped, a newer context loaded meanwhile"); return; }
            playlistId = EntityId.Parse(playlist.AsSpan());
            Rebind();                                      // the deck and queue this decides on must be this scope's (G-241)
            int deck = s_state.Cursor.Index;
            if (Queue.RefAt(deck) != s_state.Current) deck = Queue.Divider(Queue.Rows, -1);
            bool deckLive = deck >= 0 && Queue.RefAt(deck) == s_state.Current;
            if (!RemotePlan.RadioParks(in s_state, deckLive))
            {
                // Nothing live here: the resolved playlist takes the one context path and plays from row 0 at once. The
                // slot owns the buffer from here (a newer resolve displaces and returns it; StartResolved returns it).
                Resolved(++s_contextSeq, in load, buffer, start, count, ClaimCause.UserPlay, pageUrl);
                owned = false;
                // Honest toast: while another device owns playback StartContext drops the load (as PlayContext does), so
                // nothing starts here — the outcome says so instead of announcing a radio that never plays.
                started = s_state.Owner != Owner.Foreign;
                Log.Info("playback", "radio: playing " + playlist + " now (rows=" + count + ", pages=" + (pageUrl.Length > 0 ? "more" : "one") + ")");
                return;
            }
            started = parked = ParkRadio(playlistId, buffer, start, count, pageUrl, deck);
            if (!started) Log.Info("playback", "radio: could not park " + playlist + " behind the deck");
        }
        finally
        {
            if (owned) ClusterBuffer.Return(buffer);
            done?.Invoke(new RadioOutcome(started, playlistId, null, parked));
        }
    }

    /// <summary>PARK the resolved radio behind the deck row at <paramref name="deck"/> (0.2.9
    /// <c>SwitchContextAfterCurrent</c>): the queue becomes history │ the deck row, untouched │ the user's still-waiting
    /// queued rows │ the radio as Context NextUp minus the deck's own recording (<see cref="RemotePlan.RadioAfterCurrent"/>),
    /// shuffled behind the deck when shuffle is on; the reducer is told the context changed under its row
    /// (<see cref="Input.SwitchContext"/> — no Play, no load) and that the radio's pages are what the run-out follows
    /// (<see cref="Input.ContextPages"/>). Moves the context sequence on, so an older resolve or page answering later is
    /// dropped. False, with nothing written, when the layout refused the deck.</summary>
    static bool ParkRadio(EntityId playlist, ClusterBuffer buffer, int start, int count, string pageUrl, int deck)
    {
        ReadOnlySpan<ClusterTrack> tracks = buffer.Tracks(start, count);
        int live = Math.Max(1, Queue.Count);
        int radioCap = Math.Min(count, RemotePlan.MaxRows);
        int cap = deck + 1 + live + radioCap;
        int[] keptPacked = ArrayPool<int>.Shared.Rent(live);
        QueueEdge[] keptRows = ArrayPool<QueueEdge>.Shared.Rent(live);
        EntityRef[] radioRefs = ArrayPool<EntityRef>.Shared.Rent(radioCap);
        QueueEdge[] radioRows = ArrayPool<QueueEdge>.Shared.Rent(radioCap);
        int[] radioPacked = ArrayPool<int>.Shared.Rent(radioCap);
        int[] packed = ArrayPool<int>.Shared.Rent(cap);
        QueueEdge[] rows = ArrayPool<QueueEdge>.Shared.Rent(cap);
        try
        {
            int kept = RemotePlan.KeptQueue(Queue.PackedRefs, Queue.Rows, keptPacked, keptRows);
            int r = 0;
            for (int k = 0; k < tracks.Length && r < radioCap; k++)
                AddRow(buffer, in tracks[k], QueueBucket.NextUp, radioRefs, radioRows, ref r);
            Queue.Pack(radioRefs.AsSpan(0, r), radioPacked);
            int n = RemotePlan.RadioAfterCurrent(Queue.PackedRefs, Queue.Rows, deck, keptPacked.AsSpan(0, kept), keptRows.AsSpan(0, kept),
                radioPacked.AsSpan(0, r), radioRows.AsSpan(0, r), packed.AsSpan(0, cap), rows.AsSpan(0, cap), out int dropped);
            if (n < 0) return false;
            ++s_contextSeq;
            s_orderRefs = null;
            s_orderRows = null;
            ClearHeldRows();
            FillQueueIds(playlist, packed.AsSpan(0, n), rows.AsSpan(0, n));
            if (UserShuffle) Reorder(packed.AsSpan(0, n), rows.AsSpan(0, n), deck, shuffle: true);
            Queue.Replace(packed.AsSpan(0, n), rows.AsSpan(0, n), contextStart: deck + 1);   // the old context stays history, outside the radio's wrap
            s_uids.Retain(Queue.Rows);
            Entities.Publish();                            // the rail answers the click in its own frame (PlayRows' rule)
            long now = FrameNowMs();
            Apply(Input.SwitchContext(playlist, Queue.CursorOf(deck), now));
            s_pageContext = playlist;
            s_pageUrl = pageUrl;
            ForgetAutoplayPage();
            Apply(Input.ContextPages(playlist, pageUrl.Length > 0, now));
            Log.Info("playback", "radio: parked " + playlist.Text + " behind the deck (radio rows=" + (r - dropped) + ", dropped=" + dropped
                + ", kept=" + kept + ", queue=" + n + ", pages=" + (pageUrl.Length > 0 ? "more" : "one") + ")");
            return true;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(keptPacked);
            ArrayPool<QueueEdge>.Shared.Return(keptRows);
            ArrayPool<EntityRef>.Shared.Return(radioRefs);
            ArrayPool<QueueEdge>.Shared.Return(radioRows);
            ArrayPool<int>.Shared.Return(radioPacked);
            ArrayPool<int>.Shared.Return(packed);
            ArrayPool<QueueEdge>.Shared.Return(rows);
        }
    }

    /// <summary>Play rows the caller already HOLDS as the context — a page's visible (sorted, filtered) order, a menu's one
    /// track — from <paramref name="start"/> (or a uniform random valid row when <paramref name="start"/> &lt; 0 and
    /// shuffling, else the first valid row), at <paramref name="fromMs"/>. UI thread. The queue is laid out by
    /// <see cref="RemotePlan.Layout"/> (or uniformly sampled across the whole list via <see cref="RemotePlan.SampleContext"/>
    /// when shuffling, #397), with rows past <see cref="RemotePlan.MaxRows"/> kept in <see cref="s_heldPending"/> so
    /// paging and shuffle toggles cover the entire list. Published at once so the queue surfaces answer the click in its own
    /// frame, and one Play is posted. A context resolve still in flight is superseded. <paramref name="facts"/> (a list page's,
    /// built only while another device owns playback: <see cref="ForwardsPlays"/>) tells that device the rows as shown.
    /// <paramref name="shuffle"/> starts this play shuffled without racing a separate <see cref="SetShuffle"/> post.</summary>
    public static void PlayRows(ReadOnlySpan<EntityRef> rows, int start, EntityId context, int fromMs = -1, PageFacts? facts = null, bool shuffle = false)
    {
        if (Entities.Current is null || rows.IsEmpty) return;
        bool shuffling = shuffle || UserShuffle;
        ulong seed = NextShuffleSeed();
        if (start < 0)
        {
            start = PickStartRow(rows, shuffling, ref seed);
            if (start < 0) return;
        }
        else if ((uint)start >= (uint)rows.Length || rows[start].IsNone) return;
        // A file on this PC claims playback here even while another device owns it (Input.HereBit): only this PC can open it.
        bool here = ForwardsPlays && PlaysOnlyHere(context.IsEmpty ? rows[start].Id : context, rows[start].Id);
        // Another device owns playback: the click is a command to IT, sent BEFORE any local layout, Replace or publish —
        // local rows laid out now would sit under the owner's untouched header. The panel follows its next cluster.
        if (ForwardPlayToOwner(context.IsEmpty ? rows[start].Id : context, rows[start].Id, fromMs, rows, start, facts, shuffling)) return;
        Rebind();                                          // the queue this play keeps from must be this scope's (G-241)
        int existing = Math.Max(1, Queue.Count);
        int[] targets = ArrayPool<int>.Shared.Rent(rows.Length);
        int[] keptTargets = ArrayPool<int>.Shared.Rent(existing);
        QueueEdge[] keptRows = ArrayPool<QueueEdge>.Shared.Rent(existing);
        int[] autoTargets = ArrayPool<int>.Shared.Rent(existing);
        QueueEdge[] autoRows = ArrayPool<QueueEdge>.Shared.Rent(existing);
        int[]? packed = null;
        QueueEdge[]? laid = null;
        try
        {
            Queue.Pack(rows, targets);
            // The same context again keeps its autoplay tail (and the held autoplay page), so the reducer does not re-ask.
            bool sameContext = RemotePlan.SameContext(context, s_state.Context);
            int kept = RemotePlan.KeptQueue(Queue.PackedRefs, Queue.Rows, keptTargets, keptRows);
            int auto = RemotePlan.KeptAutoplay(Queue.PackedRefs, Queue.Rows, sameContext, autoTargets, autoRows);
            int valid = 0, deckPos = -1;
            for (int k = 0; k < rows.Length; k++)
            {
                if (targets[k] <= 0) continue;
                if (k == start) deckPos = valid;
                valid++;
            }
            if (deckPos < 0) return;
            int cap = Math.Max(RemotePlan.MaxRows, kept + 1);
            packed = ArrayPool<int>.Shared.Rent(cap);
            laid = ArrayPool<QueueEdge>.Shared.Rent(cap);
            int n, deck;
            int[]? nextHeldAll = null;
            ulong[]? nextHeldIds = null;
            int[]? nextHeldPending = null;
            ulong[]? nextHeldPendingIds = null;
            if (valid > RemotePlan.MaxRows - kept || rows.Length > RemotePlan.MaxRows)
            {
                nextHeldAll = new int[valid];
                nextHeldIds = new ulong[valid];
                for (int k = 0, w = 0; k < rows.Length; k++) if (targets[k] > 0) nextHeldAll[w++] = targets[k];
                FillHeldItemIds(context, nextHeldAll, nextHeldIds);
                n = LayoutHeldList(nextHeldAll, nextHeldIds, deckPos, nextHeldAll[deckPos],
                    new QueueEdge(nextHeldIds[deckPos], (byte)QueueProvider.Context, (byte)QueueBucket.NowPlaying), shuffling, seed,
                    keepHistory: false, sameContext, liveDeck: 0,
                    packed.AsSpan(0, cap), laid.AsSpan(0, cap), out deck, out nextHeldPending, out nextHeldPendingIds);
            }
            else
            {
                n = RemotePlan.Layout(targets.AsSpan(0, rows.Length), start, keptTargets.AsSpan(0, kept), keptRows.AsSpan(0, kept),
                    autoTargets.AsSpan(0, auto), autoRows.AsSpan(0, auto),
                    packed.AsSpan(0, RemotePlan.MaxRows), laid.AsSpan(0, RemotePlan.MaxRows), out deck);
            }
            if (deck < 0) return;
            ++s_contextSeq;
            s_orderRefs = null;
            s_orderRows = null;
            ClearHeldRows();
            FillQueueIds(context, packed.AsSpan(0, n), laid.AsSpan(0, n));
            if (shuffling && nextHeldAll is null)
                deck = RelayContext(packed.AsSpan(0, n), laid.AsSpan(0, n), deck, contextStart: 0, shuffle: true);
            if (nextHeldAll is not null)
            {
                s_heldContext = context;
                s_heldAll = nextHeldAll;
                s_heldItemIds = nextHeldIds;
                s_heldPending = nextHeldPending;
                s_heldPendingIds = nextHeldPendingIds;
                s_heldCursor = 0;
            }
            Queue.Replace(packed.AsSpan(0, n), laid.AsSpan(0, n));
            Entities.Publish();
            EntityRef row = rows[start];
            long now = FrameNowMs();
            bool morePages = s_heldPending is { Length: > 0 };
            // A video-first list (PlaylistVideo) starts in video mode; the reducer's wish then carries it to the rows after.
            PlayableKind kind = PlaylistVideo.IsVideoFirst(context) && RowMayHaveVideo(row) ? PlayableKind.Video : PlayableKind.Audio;
            Post(Input.PlayFrom(row, row.Id, context, Queue.CursorOf(deck), kind, Math.Max(0, fromMs), now,
                ClaimCause.UserPlay, paused: false, explicitPosition: fromMs >= 0, here: here));
            if (shuffle) Post(Input.ShuffleOrdered(true));
            s_pageUrl = "";                                // the caller's rows ARE the context: nothing to page over HTTP (G-242)
            if (!sameContext) ForgetAutoplayPage();
            Dj.Leave(context);
            Post(Input.ContextPages(context, morePages: morePages, now));
        }
        finally
        {
            ArrayPool<int>.Shared.Return(targets);
            ArrayPool<int>.Shared.Return(keptTargets);
            ArrayPool<QueueEdge>.Shared.Return(keptRows);
            ArrayPool<int>.Shared.Return(autoTargets);
            ArrayPool<QueueEdge>.Shared.Return(autoRows);
            if (packed is not null) ArrayPool<int>.Shared.Return(packed);
            if (laid is not null) ArrayPool<QueueEdge>.Shared.Return(laid);
        }
    }

    static int PickStartRow(ReadOnlySpan<EntityRef> rows, bool random, ref ulong seed)
    {
        if (!random)
        {
            for (int i = 0; i < rows.Length; i++) if (!rows[i].IsNone) return i;
            return -1;
        }
        int c = (int)(RemotePlan.NextMix(ref seed) % (ulong)rows.Length);
        if (!rows[c].IsNone) return c;
        int valid = 0, pick = -1;
        for (int i = 0; i < rows.Length; i++)
            if (!rows[i].IsNone && RemotePlan.NextMix(ref seed) % (ulong)(++valid) == 0) pick = i;
        return pick;
    }

    /// <summary>Append the user's still-waiting queued rows of the queue about to be replaced (<see cref="RemotePlan.KeptQueue"/>)
    /// to a context build at <paramref name="n"/>, up to <paramref name="cap"/>.</summary>
    static void AddKeptQueue(EntityRef[] refs, QueueEdge[] rows, ref int n, int cap) => AddKept(refs, rows, ref n, cap, autoplay: false);

    /// <summary>Append the autoplay tail a same-context play keeps (<see cref="RemotePlan.KeptAutoplay"/>) after the context run.</summary>
    static void AddKeptAutoplay(EntityRef[] refs, QueueEdge[] rows, ref int n, int cap) => AddKept(refs, rows, ref n, cap, autoplay: true);

    static void AddKept(EntityRef[] refs, QueueEdge[] rows, ref int n, int cap, bool autoplay)
    {
        int count = Queue.Count;
        if (count == 0 || n >= cap) return;
        int[] packed = ArrayPool<int>.Shared.Rent(count);
        QueueEdge[] kept = ArrayPool<QueueEdge>.Shared.Rent(count);
        try
        {
            Span<int> room = packed.AsSpan(0, Math.Min(count, cap - n));
            int k = autoplay
                ? RemotePlan.KeptAutoplay(Queue.PackedRefs, Queue.Rows, sameContext: true, room, kept)
                : RemotePlan.KeptQueue(Queue.PackedRefs, Queue.Rows, room, kept);
            for (int i = 0; i < k; i++)
            {
                refs[n] = Queue.Unpack(packed[i]);
                rows[n] = kept[i];
                n++;
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(packed);
            ArrayPool<QueueEdge>.Shared.Return(kept);
        }
    }

    /// <summary>Resolve <paramref name="uri"/> on an api thread into the same buffer, then hand the rows — and the next
    /// page's url, when the context has one (G-242) — to the next drain (<see cref="Resolved"/>). The buffer is returned
    /// exactly once, whichever way it ends.</summary>
    static void ResolveContext(long seq, string uri, RemoteLoad load, ClusterBuffer buffer, ClaimCause cause)
    {
        // A lexicon session url (the DJ, plan-dj §2.1.2) is resolved through the lexicon session provider, never as the bare uri: a
        // local DJ start and a controller's DJ play alike (a controller's DJ play was acked and ignored before this).
        if (!load.ContextUrl.IsEmpty && Dj.IsLexicon(buffer.Utf8(load.ContextUrl)))
        {
            ResolveLexicon(seq, System.Text.Encoding.UTF8.GetString(buffer.Utf8(load.ContextUrl)), load, buffer, cause);
            return;
        }
        bool queued = Spotify.Api.Run(() =>
        {
            int start = buffer.TrackCount, count = 0;
            string pageUrl = "";
            try
            {
                using Bodies.LendScope lent = Bodies.Lend();   // decoded into the cluster buffer, then dropped (Platform/Bodies.cs)
                Spotify.Api.Result result = Spotify.Api.ContextResolve(uri, CancellationToken.None);
                if (result.Ok && result.Length > 0)
                {
                    Spotify.Decode.ContextPage page = Spotify.Decode.ContextResolve(result.Bytes, buffer);
                    start = page.TrackStart;
                    count = page.TrackCount;
                    load.ResolvedMetadata = page.Metadata;
                    if (!page.NextPageUrl.IsEmpty) pageUrl = System.Text.Encoding.UTF8.GetString(buffer.Utf8(page.NextPageUrl));
                }
                else Log.Warn("playback", "context resolve refused (" + result.Status + ")");
            }
            catch (Exception ex) { Log.Warn("playback", "context resolve failed", ex); }
            ToUi(() => Resolved(seq, in load, buffer, start, count, cause, pageUrl));
        });
        if (queued) return;
        Log.Warn("playback", "context resolve refused: the api queue is full");
        ClusterBuffer.Return(buffer);
        ReleaseHold(seq);
    }

    static long s_resolvedSeq;
    static RemoteLoad s_resolvedLoad;
    static ClusterBuffer? s_resolvedBuffer;
    static int s_resolvedStart, s_resolvedCount;
    static ClaimCause s_resolvedCause;
    static string s_resolvedPageUrl = "";
    static Dj.Resolve? s_resolvedDj;

    /// <summary>UI thread: a resolve answered. Its start is folded at the TOP of the next drain (<see cref="StartResolved"/>),
    /// never from this callback — a Connect verb held back behind an inbound load (`Playback.Host.Remote.cs`) must land
    /// after the load's Play, and inputs posted from here would reach the reducer after the mailbox. One slot: the newer
    /// load wins, and the buffer it displaces goes back.</summary>
    static void Resolved(long seq, in RemoteLoad load, ClusterBuffer buffer, int start, int count, ClaimCause cause, string pageUrl,
        Dj.Resolve? dj = null)
    {
        if (s_resolvedBuffer is { } waiting)
        {
            if (s_resolvedSeq > seq) { ClusterBuffer.Return(buffer); return; }
            ClusterBuffer.Return(waiting);
        }
        s_resolvedSeq = seq;
        s_resolvedLoad = load;
        s_resolvedBuffer = buffer;
        s_resolvedStart = start;
        s_resolvedCount = count;
        s_resolvedCause = cause;
        s_resolvedPageUrl = pageUrl;
        s_resolvedDj = dj;
        RequestDrain();
    }

    /// <summary>Inside the drain, first: start the resolved context (its inputs step inline) and release the hold its
    /// inbound load put on the mailbox.</summary>
    static void StartResolved(long now)
    {
        if (s_resolvedBuffer is not { } buffer) return;
        s_resolvedBuffer = null;
        long seq = s_resolvedSeq;
        RemoteLoad load = s_resolvedLoad;
        s_resolvedLoad = default;
        ReleaseHold(seq);
        string pageUrl = s_resolvedPageUrl;
        s_resolvedPageUrl = "";
        Dj.Resolve? dj = s_resolvedDj;
        s_resolvedDj = null;
        try { StartContext(seq, in load, buffer, s_resolvedStart, s_resolvedCount, s_resolvedCause, now, pageUrl, dj); }
        finally { ClusterBuffer.Return(buffer); }
    }

    /// <summary>UI thread: the rows are known — build the queue in reading order and fold the start. Dropped when a newer
    /// context load superseded this one, or another device took playback meanwhile. <paramref name="pageUrl"/> is the
    /// context's next page, kept for its run-out (G-242).</summary>
    static void StartContext(long seq, in RemoteLoad load, ClusterBuffer buffer, int contextStart, int contextCount,
        ClaimCause cause, long now, string pageUrl = "", Dj.Resolve? dj = null)
    {
        if (seq != s_contextSeq || Entities.Current is null) return;
        if (s_state.Owner == Owner.Foreign) return;
        CaptureOrigin(in load, buffer);

        ReadOnlySpan<ClusterTrack> context = buffer.Tracks(contextStart, contextCount);
        bool transfer = load.Kind == RemoteCmd.Transfer;
        // A DJ transferred here while a narration was its current item (plan-dj §1.5: uri spotify:media:<track id>, no index): the clip is
        // the other device's, so the deck is the track it belongs to, from its start; the welcome's all-zero id names none, so the deck is
        // the fresh session's first row. No welcome either way (a transfer, Dj.AtStart).
        if (dj is not null && transfer && load.HasCurrent && buffer.Utf8(load.Current.Uri).StartsWith("spotify:media:"u8))
        {
            RemoteLoad landed = load;
            Span<byte> uri = stackalloc byte[96];
            ReadOnlySpan<byte> media = buffer.Utf8(load.Current.Uri)["spotify:media:"u8.Length..];
            bool welcome = media.IndexOfAnyExcept((byte)'0') < 0;
            int n = 0;
            if (!welcome && media.Length <= uri.Length - 14) { "spotify:track:"u8.CopyTo(uri); media.CopyTo(uri[14..]); n = 14 + media.Length; }
            landed.Current = default;
            landed.Current.Uri = n > 0 ? buffer.AddText(uri[..n]) : context.Length > 0 ? context[0].Uri : default;
            landed.CurrentUid = default;
            landed.PositionAsOfMs = 0;
            landed.TimestampMs = 0;
            Log.Info("dj", "transfer into Wavee during a narration (" + (welcome ? "the welcome" : "a clip of " + System.Text.Encoding.UTF8.GetString(uri[14..n]))
                + "): the deck is " + (welcome ? "the session's first row" : "the track it belongs to") + ", from its start");
            StartContext(seq, in landed, buffer, contextStart, contextCount, cause, now, pageUrl, dj);
            return;
        }
        EntityId contextId = load.ContextUri.IsEmpty ? default : EntityId.Parse(buffer.Utf8(load.ContextUri));
        // The same context again keeps its autoplay tail (and the held autoplay page); a transfer brings the remote's queue.
        bool sameContext = !transfer && RemotePlan.SameContext(contextId, s_state.Context);
        int start = transfer
            ? (load.HasCurrent ? RemotePlan.StartIndex(buffer, context, load.CurrentUid.IsEmpty ? load.Current.Uid : load.CurrentUid, load.Current.Uri, -1) : -1)
            : RemotePlan.StartIndex(buffer, context, load.SkipToUid, load.SkipToUri, load.SkipToIndex);
        // ALWAYS-ON: the user asked for a specific row and the resolved context does not contain it. Silently starting
        // at row 0 is indistinguishable, from the outside, from "the click did nothing but a different song began" —
        // which is exactly how it was reported. Name the uri we wanted and what the context actually is, so the next
        // occurrence says WHY (a relinked uri, a shorter context page, a stale row) instead of only that it happened.
        if (start < 0 && !transfer && !load.SkipToUri.IsEmpty && context.Length > 0)
            Log.Warn("playback", "context start row is not in the resolved context: want="
                + System.Text.Encoding.UTF8.GetString(buffer.Utf8(load.SkipToUri))
                + " context=" + (load.ContextUri.IsEmpty ? "(none)" : System.Text.Encoding.UTF8.GetString(buffer.Utf8(load.ContextUri)))
                + " rows=" + context.Length
                + " first=" + System.Text.Encoding.UTF8.GetString(buffer.Utf8(context[0].Uri))
                + " last=" + System.Text.Encoding.UTF8.GetString(buffer.Utf8(context[^1].Uri))
                + " -> starting at row 0");
        // The context's own restrictions (the DJ: shuffle and repeat disallowed, plan-dj §2.5) win over the user's shuffle and a
        // controller's override; another context plays in the user's own shuffle, held while a locked one played.
        ToggleLock locks = dj is null ? ToggleLock.None : LocksOf(dj.Facts);
        bool shuffle = (locks & ToggleLock.Shuffle) == 0 && (load.Shuffle >= 0 ? load.Shuffle == 1 : UserShuffle);
        if (start < 0 && (!transfer || (!load.HasCurrent && load.AlwaysPlaySomething)) && context.Length > 0)
        {
            bool explicitSkip = !transfer && (!load.SkipToUid.IsEmpty || !load.SkipToUri.IsEmpty || load.SkipToIndex >= 0);
            if (!transfer && shuffle && !explicitSkip)
            {
                ulong pickSeed = NextShuffleSeed();
                start = PickPlayableStart(buffer, context, ref pickSeed);
            }
            else start = 0;
        }

        int cap = RemotePlan.MaxRows;
        EntityRef[] refs = ArrayPool<EntityRef>.Shared.Rent(cap);
        QueueEdge[] rows = ArrayPool<QueueEdge>.Shared.Rent(cap);
        try
        {
            int n = 0, at = 0;
            if (!transfer && dj is null && start >= 0 && context.Length > cap)
            {
                if (!CollectResolvedContext(contextId, buffer, context, start, out int[] heldAll, out ulong[] heldIds, out int deckPos))
                {
                    Log.Info("playback", "context load had nothing to play (rows=" + context.Length + ")");
                    return;
                }
                int keptCount = CountUpcomingQueue();
                int heldCap = Math.Max(cap, keptCount + 1);
                int[] heldPacked = ArrayPool<int>.Shared.Rent(heldCap);
                QueueEdge[] heldRows = ArrayPool<QueueEdge>.Shared.Rent(heldCap);
                try
                {
                    n = LayoutHeldList(heldAll, heldIds, deckPos, heldAll[deckPos],
                        new QueueEdge(heldIds[deckPos], (byte)QueueProvider.Context, (byte)QueueBucket.NowPlaying),
                        shuffle, NextShuffleSeed(), keepHistory: false, sameContext, liveDeck: 0,
                        heldPacked.AsSpan(0, heldCap), heldRows.AsSpan(0, heldCap), out at, out int[]? pending, out ulong[]? pendingIds);
                    s_orderRefs = null;
                    s_orderRows = null;
                    ClearHeldRows();
                    FillQueueIds(contextId, heldPacked.AsSpan(0, n), heldRows.AsSpan(0, n));
                    s_heldContext = contextId;
                    s_heldAll = heldAll;
                    s_heldItemIds = heldIds;
                    s_heldPending = pending;
                    s_heldPendingIds = pendingIds;
                    s_heldCursor = 0;
                    Queue.Replace(heldPacked.AsSpan(0, n), heldRows.AsSpan(0, n));
                    s_uids.Retain(Queue.Rows, s_heldItemIds);
                }
                finally
                {
                    ArrayPool<int>.Shared.Return(heldPacked);
                    ArrayPool<QueueEdge>.Shared.Return(heldRows);
                }
            }
            else
            {
                if (start > 0)
                    for (int k = RemotePlan.HistoryFrom(start, context.Length); k < start; k++)
                        AddRow(buffer, in context[k], QueueBucket.History, refs, rows, ref n);
                at = n;
                if (start >= 0) AddRow(buffer, in context[start], QueueBucket.NowPlaying, refs, rows, ref n);
                else if (transfer && load.HasCurrent) AddRow(buffer, in load.Current, QueueBucket.NowPlaying, refs, rows, ref n);
                if (n == at)
                {
                    Log.Info("playback", "context load had nothing to play (rows=" + context.Length + ")");
                    return;
                }
                // A play keeps the user's still-waiting queue right after the new deck row; a transfer brings the remote's.
                if (!transfer) AddKeptQueue(refs, rows, ref n, cap);
                else
                {
                    ReadOnlySpan<ClusterTrack> queued = buffer.Tracks(load.TrackStart, load.TrackCount);
                    for (int k = 0; k < queued.Length && n < cap; k++)
                    {
                        // A remote playing out of its user queue carries the current row at the queue's head.
                        if (k == 0 && load.IsPlayingQueue && buffer.Utf8(queued[k].Uri).SequenceEqual(buffer.Utf8(load.Current.Uri))) continue;
                        if (dj is not null && buffer.Utf8(queued[k].Uri).StartsWith("spotify:media:"u8)) continue;   // a DJ narration item is the sender's
                        AddRow(buffer, in queued[k], QueueBucket.UserQueue, refs, rows, ref n);
                    }
                }
                for (int k = start + 1; k < context.Length && n < cap; k++)
                    AddRow(buffer, in context[k], QueueBucket.NextUp, refs, rows, ref n);
                if (sameContext) AddKeptAutoplay(refs, rows, ref n, cap);
                // AI DJ (plan-dj §1.5): how this DJ play began decides its welcome (Dj.AtStart): a start on the session's first track puts the
                // welcome on the deck, the first track waits behind the user's kept queue, and the planner lays the first intro right before it
                // (Playback.Dj.Narration.cs). A transfer (and the launch restore, Playback.Dj.Restore.cs) carries on mid-session: no welcome.
                Dj.DjStart djStartLocal = transfer ? Dj.DjStart.Transfer : Dj.DjStart.Play;
                if (dj is not null && Dj.AtStart(contextId, dj, djStartLocal, start == 0 ? rows[at].ItemId : 0, refs[at].Id, now) is { Packed: not 0 } welcome
                    && n < cap)
                {
                    int first = at + 1;
                    while (first < n && rows[first].Bucket == (byte)QueueBucket.UserQueue) first++;
                    EntityRef firstRef = refs[at];
                    QueueEdge firstRow = rows[at] with { Bucket = (byte)QueueBucket.NextUp };
                    Array.Copy(refs, first, refs, first + 1, n - first);
                    Array.Copy(rows, first, rows, first + 1, n - first);
                    refs[first] = firstRef;
                    rows[first] = firstRow;
                    refs[at] = Queue.Unpack(welcome.Packed);
                    rows[at] = new QueueEdge(welcome.ItemId, (byte)QueueProvider.Narration, (byte)QueueBucket.NowPlaying);
                    n++;
                }
                // A DJ transferred here (plan-dj D4): the transferred track is the deck at its position, where the fresh session lists it
                // (StartIndex, by uid then uri) or alone before the session when it does not (a fresh session's segments are new ones); the
                // transfer's own queue, then the session's rows after it. Each row is laid once, so nothing plays twice.
                if (dj is not null && transfer)
                    Log.Info("dj", "transfer into Wavee: the transferred track " + (start >= 0 ? "is row " + start + " of the fresh session" : "is no row of the fresh session")
                        + ", on the deck at " + RemotePlan.StartPositionMs(in load, UnixNowMs()) + " ms; " + (context.Length - Math.Max(0, start + 1))
                        + " session row(s) follow " + load.TrackCount + " queued row(s) of its own; reason=" + dj.Reason);

                int[] packed = ArrayPool<int>.Shared.Rent(n);
                try
                {
                    Queue.Pack(refs.AsSpan(0, n), packed);
                    s_orderRefs = null;
                    s_orderRows = null;
                    ClearHeldRows();
                    FillQueueIds(contextId, packed.AsSpan(0, n), rows.AsSpan(0, n));
                    if (shuffle) at = RelayContext(packed.AsSpan(0, n), rows.AsSpan(0, n), at, contextStart: 0, shuffle: true);
                    Queue.Replace(packed.AsSpan(0, n), rows.AsSpan(0, n));
                    s_uids.Retain(Queue.Rows);
                }
                finally { ArrayPool<int>.Shared.Return(packed); }
            }
            Dj.DjStart djStart = transfer ? Dj.DjStart.Transfer : Dj.DjStart.Play;

            EntityRef row = Queue.RefAt(at);
            long from = RemotePlan.StartPositionMs(in load, UnixNowMs());
            Apply(Input.ContextLocks(contextId, locks, dj is null ? LockReason.None : ReasonOf(dj.Facts), now));
            Apply(Input.ShuffleOrdered(shuffle));
            if (load.Repeat >= 0 && !s_state.RepeatLocked((RepeatMode)load.Repeat)) Apply(Input.Repeat((RepeatMode)load.Repeat));
            s_wireOffered = load.SessionId;               // a controller's play names the session the owner publishes (WireStarted)
            // A controller's "song videos" play asks for the row's music video: it opens on the video host (all.saz 1831). So does
            // a play whose skip_to names the row's VIDEO rendition (SkipNamesVideo): a controller watching the context sends it.
            // A video-first list plays its music videos (PlaylistVideo): the controller's or the resolve's selected "Video" chip, or — for a
            // play started here — this playlist's own video-first state.
            bool video = RemotePlan.SingleTrackVideo(buffer.Utf8(load.ContextMetadata))
                || ((RemotePlan.VideoFirstSignals(buffer.Utf8(load.ContextMetadata)) || RemotePlan.VideoFirstSignals(buffer.Utf8(load.ResolvedMetadata))
                     || (cause == ClaimCause.UserPlay && PlaylistVideo.IsVideoFirst(contextId)))
                    && RowMayHaveVideo(row))
                || (!transfer && start >= 0 && !load.SkipToUid.IsEmpty
                    && buffer.Utf8(load.SkipToUid).SequenceEqual(buffer.Utf8(context[start].Uid))   // the uid chose the row
                    && SkipNamesVideo(buffer.Utf8(load.SkipToUri), buffer.Utf8(context[start].Uri)));
            PlayableKind kind = video ? PlayableKind.Video : PlayableKind.Audio;
            Apply(Input.PlayFrom(row, row.Id, contextId, Queue.CursorOf(at), kind,
                (int)Math.Min(from, int.MaxValue), now, cause, RemotePlan.StartsPaused(in load), explicitPosition: load.SeekToMs >= 0));
            s_pageContext = contextId;
            s_pageUrl = pageUrl;
            if (!sameContext) ForgetAutoplayPage();
            if (dj is not null) Dj.Begin(contextId, dj, pageUrl, djStart);   // before ContextPages: its refill reads the session
            else Dj.Leave(contextId);
            bool morePages = pageUrl.Length > 0 || s_heldPending is { Length: > 0 };
            Apply(Input.ContextPages(contextId, morePages, now));            // after the Play: it names the new context
            Log.Info("playback", "context load rows=" + n + " start=" + at + " shuffle=" + (shuffle ? 1 : 0)
                + " cause=" + cause + " pages=" + (morePages ? "more" : "one"));
        }
        finally
        {
            ArrayPool<EntityRef>.Shared.Return(refs);
            ArrayPool<QueueEdge>.Shared.Return(rows);
        }
    }

    /// <summary>The user's own shuffle: the deck's, or the one held while a context that forbids shuffle plays (the DJ). A new context
    /// is laid out in it (<see cref="ContextLocks"/>).</summary>
    static bool UserShuffle => s_state.Locks.Holding ? s_state.Locks.HeldShuffle : s_state.Shuffle;

    /// <summary>The toggles a lexicon session's restrictions forbid (plan-dj §1.3).</summary>
    static ToggleLock LocksOf(Dj.SessionFacts f)
        => (f.NoShuffle.Length > 0 ? ToggleLock.Shuffle : ToggleLock.None)
           | (f.NoRepeatContext.Length > 0 ? ToggleLock.RepeatContext : ToggleLock.None)
           | (f.NoRepeatTrack.Length > 0 ? ToggleLock.RepeatTrack : ToggleLock.None);

    /// <summary>Why they are forbidden: the first reason stated (<c>dj-disallow</c> for the DJ).</summary>
    static LockReason ReasonOf(Dj.SessionFacts f)
        => global::Wavee.Playback.ContextLocks.ReasonOf(f.NoShuffle.Length > 0 ? f.NoShuffle : f.NoRepeatContext.Length > 0 ? f.NoRepeatContext : f.NoRepeatTrack);

    /// <summary>Does a controller's <c>skip_to</c> uri name the matched row's MUSIC VIDEO rather than the row itself? A controller that
    /// watches a context (the web player in video mode, capture-20261107: <c>skip_to {uid row 0, uri 1EiJ…}</c> for "Today's Top
    /// Videos", whose row 0 resolves here as the song 3Zu0… whose kind-99 video IS 1EiJ…) sends the row's uid with the VIDEO's uri:
    /// the uid names the row, the uri the rendition it plays (the caller asks only when the uid chose the row). Reading only the
    /// uid played the song as audio under a controller that showed the video. True when the row's video association is that uri,
    /// or the uri is a self-contained video track; false when
    /// the uri is the row's own, its canonical (a market relink) or the row's known association names another; a row whose video
    /// is not known yet trusts the controller (a wrong guess faults on the video host and recovers to audio: DoVideoFault). UI thread.</summary>
    static bool SkipNamesVideo(ReadOnlySpan<byte> skipUri, ReadOnlySpan<byte> rowUri)
    {
        if (skipUri.IsEmpty || skipUri.SequenceEqual(rowUri) || Entities.Current is not { } scope) return false;
        EntityId skip = EntityId.Parse(skipUri), rowId = EntityId.Parse(rowUri);
        if (skip.Kind != EntityKind.Track || rowId.Kind != EntityKind.Track) return false;
        if (scope.Tracks.TryGetSlot(skip, out int skipSlot) && !new Track(skipSlot).VideoGidId.IsEmpty) return true;
        if (!scope.Tracks.TryGetSlot(rowId, out int rowSlot)) return true;
        var row = new Track(rowSlot);
        if (row.Knows(TrackFields.Canonical) && row.Canonical is { IsValid: true } canonical && canonical.Id.Equals(skip)) return false;
        if (!row.Knows(TrackFields.Video)) return true;
        return row.VideoCounterpart is { IsValid: true } counterpart && counterpart.Id.Equals(skip);
    }

    /// <summary>May <paramref name="row"/> have a music video? False only once the catalogue has RULED it has none (its Video group known,
    /// no association, not a self-contained video): a video-first play of such a row starts as audio instead of faulting the video host.
    /// A row whose video is not known yet is tried — the host resolves it, and a miss recovers to audio (DoVideoFault).</summary>
    static bool RowMayHaveVideo(EntityRef row)
    {
        if (row.Kind != EntityKind.Track || Entities.Current is null || (uint)row.Slot >= (uint)Entities.Current.Tracks.Count) return false;
        var t = new Track(row.Slot);
        return t.HasVideo || !t.VideoGidId.IsEmpty || !t.Knows(TrackFields.Video);
    }

    /// <summary>One wire row → a queue row: its identity (allocating the catalog row), its uid kept exactly
    /// (<see cref="UidBook"/>, G-075) and its provenance. A row with no playable identity — a page marker, a delimiter —
    /// is skipped rather than queued as a hole.</summary>
    static Dictionary<int, ulong>? ShowCanonicalIds(Scope? scope, EntityId context)
    {
        if (scope is null || context.Kind != EntityKind.Show || !scope.Shows.TryGetSlot(context, out int show)) return null;
        var targets = scope.Edges.ShowEpisodes.Targets(show);
        var payload = scope.Edges.ShowEpisodes.Payload(show);
        var canonical = new Dictionary<int, ulong>(targets.Length);
        for (int k = 0; k < targets.Length && k < payload.Length; k++)
            if (!payload[k].ItemId.IsEmpty)
                canonical[targets[k]] = s_uids.ItemIdOf(System.Text.Encoding.UTF8.GetBytes(Entities.Strings.Resolve(payload[k].ItemId)));
        return canonical;
    }

    static void FillQueueIds(EntityId context, ReadOnlySpan<int> packed, Span<QueueEdge> rows)
    {
        var scope = Entities.Current;
        Dictionary<int, ulong>? canonical = ShowCanonicalIds(scope, context);
        // A playlist's rows carry the list's own item ids (report 3.1: the item_id as lowercase hex IS the row's uid for connect-state,
        // play commands and pathfinder), so a controller names the row Wavee plays — a spotify:local: item included (#240 E2) — by the
        // uid every other client uses. A track listed twice takes its ids in list order; an id already in the queue is never reused.
        Dictionary<int, System.Collections.Generic.Queue<ulong>>? listed = scope is not null && context.Kind == EntityKind.Playlist ? ListedItemIds(scope, context) : null;
        HashSet<ulong>? used = null;
        if (listed is not null)
        {
            used = new HashSet<ulong>();
            for (int k = 0; k < rows.Length; k++) if (rows[k].ItemId != 0) used.Add(rows[k].ItemId);
        }
        for (int k = 0; k < rows.Length; k++)
        {
            if (rows[k].ItemId != 0) continue;
            var row = Queue.Unpack(packed[k]);
            ulong item = row.Kind == EntityKind.Episode && canonical is not null && canonical.TryGetValue(row.Slot, out ulong held)
                ? held : NextListed(listed, used, row) is var own and not 0 ? own : Queue.MintItemIds(1);
            used?.Add(item);
            rows[k] = rows[k] with { ItemId = item };
        }
    }

    /// <summary>Assign playlist/show/minted item ids to held rows in original LIST order before any shuffling (#397) so
    /// duplicate tracks keep their exact playlist occurrence uid across sampling, paging, and shuffle toggles.</summary>
    static void FillHeldItemIds(EntityId context, ReadOnlySpan<int> all, Span<ulong> ids)
    {
        var scope = Entities.Current;
        Dictionary<int, ulong>? canonical = ShowCanonicalIds(scope, context);
        Dictionary<int, System.Collections.Generic.Queue<ulong>>? listed = scope is not null && context.Kind == EntityKind.Playlist ? ListedItemIds(scope, context) : null;
        HashSet<ulong>? used = listed is not null ? new HashSet<ulong>(all.Length) : null;
        if (used is not null) for (int k = 0; k < ids.Length; k++) if (ids[k] != 0) used.Add(ids[k]);
        for (int k = 0; k < all.Length; k++)
        {
            if (ids[k] != 0) continue;
            var row = Queue.Unpack(all[k]);
            ulong item = row.Kind == EntityKind.Episode && canonical is not null && canonical.TryGetValue(row.Slot, out ulong held)
                ? held : NextListed(listed, used, row) is var own and not 0 ? own : Queue.MintItemIds(1);
            used?.Add(item);
            ids[k] = item;
        }
    }

    /// <summary>A playlist's track rows → their item ids in list order, booked in the uid book (a 16-hex id packs as itself). Null when the
    /// list is not loaded here.</summary>
    static Dictionary<int, System.Collections.Generic.Queue<ulong>>? ListedItemIds(Scope scope, EntityId playlist)
    {
        if (!scope.Playlists.TryGetSlot(playlist, out int list)) return null;
        ReadOnlySpan<int> targets = scope.Edges.PlaylistTracks.Targets(list);
        ReadOnlySpan<PlaylistTrackEdge> payload = scope.Edges.PlaylistTracks.Payload(list);
        if (targets.IsEmpty) return null;
        var listed = new Dictionary<int, System.Collections.Generic.Queue<ulong>>(targets.Length);
        for (int k = 0; k < targets.Length && k < payload.Length; k++)
        {
            if (payload[k].Kind != PlaylistItemKind.Track || payload[k].ItemId.IsEmpty) continue;
            ulong id = s_uids.ItemIdOf(System.Text.Encoding.UTF8.GetBytes(Entities.Strings.Resolve(payload[k].ItemId)));
            if (id == 0) continue;
            if (!listed.TryGetValue(targets[k], out System.Collections.Generic.Queue<ulong>? ids)) listed[targets[k]] = ids = new System.Collections.Generic.Queue<ulong>(1);
            ids.Enqueue(id);
        }
        return listed;
    }

    /// <summary>The next unused listed item id of <paramref name="row"/>, or 0.</summary>
    static ulong NextListed(Dictionary<int, System.Collections.Generic.Queue<ulong>>? listed, HashSet<ulong>? used, EntityRef row)
    {
        if (listed is null || used is null || row.Kind != EntityKind.Track || !listed.TryGetValue(row.Slot, out System.Collections.Generic.Queue<ulong>? ids)) return 0;
        while (ids.TryDequeue(out ulong id)) if (!used.Contains(id)) return id;
        return 0;
    }

    /// <summary>Append one controller row (its ref, its item id from the uid book, its provenance). With
    /// <paramref name="distinct"/> (a controller's <c>set_queue</c> / <c>update_context</c>, which may send the same uid on
    /// several rows: every lap of a repeated context) a uid already carried by a row of this build or by one of the
    /// <paramref name="kept"/> live rows the write keeps is booked under its next occurrence
    /// (<see cref="UidBook.ItemIdOf(ReadOnlySpan{byte}, int)"/>), so each row has its own item id; the first row keeps the
    /// plain booking, and an unchanged re-send answers the same ids.</summary>
    static void AddRow(ClusterBuffer buffer, in ClusterTrack track, QueueBucket bucket, EntityRef[] refs, QueueEdge[] rows, ref int n,
        bool distinct = false, ReadOnlySpan<QueueEdge> kept = default)
    {
        if (n >= refs.Length) return;
        ReadOnlySpan<byte> uri = buffer.Utf8(track.Uri);
        if (uri.IsEmpty) return;
        EntityId id = EntityId.Parse(uri);
        if (!id.IsPlayable) return;
        if (bucket == QueueBucket.NextUp && (Spotify.Library.IsBanned(id)
            || (!track.ArtistUri.IsEmpty && Spotify.Library.IsBanned(id.Text,
                [System.Text.Encoding.UTF8.GetString(buffer.Utf8(track.ArtistUri))])))) return;
        EntityRef row = Entities.Ref(id);
        if (row.IsNone) return;
        LocalLibrary.RuleItem(id);   // a playlist's spotify:local: row the controller's context names: matched → plays, else the gate steps over it
        QueueProvider provider = bucket == QueueBucket.UserQueue ? QueueProvider.Queue : RemotePlan.ProviderOf(buffer.Utf8(track.Provider));
        refs[n] = row;
        ulong itemId = distinct ? DistinctItemId(buffer.Utf8(track.Uid), kept, rows.AsSpan(0, n)) : s_uids.ItemIdOf(buffer.Utf8(track.Uid));
        if (provider == QueueProvider.Queue && itemId != 0)      // an owner's queued row keeps its own queued_by (possibly none)
            s_uids.NoteQueuedBy(itemId, System.Text.Encoding.UTF8.GetString(buffer.Utf8(track.QueuedBy)));
        if (track.DjPage > 0) Dj.Note(itemId, buffer, in track); // a lexicon row's DJ keys, booked under its item id
        rows[n] = new QueueEdge(itemId, (byte)provider, (byte)bucket);
        n++;
    }

    /// <summary>The item id of the first occurrence of <paramref name="uid"/> no row in <paramref name="kept"/> or
    /// <paramref name="built"/> carries yet; 0 for no uid. Each occurrence books its own id, so the walk ends.</summary>
    static ulong DistinctItemId(ReadOnlySpan<byte> uid, ReadOnlySpan<QueueEdge> kept, ReadOnlySpan<QueueEdge> built)
    {
        for (int occurrence = 0; ; occurrence++)
        {
            ulong id = s_uids.ItemIdOf(uid, occurrence);
            if (id == 0 || (Queue.IndexOfItem(kept, id) < 0 && Queue.IndexOfItem(built, id) < 0)) return id;
        }
    }

    // ── 4. the queue writes a Step asks for (G-074, G-080) ─────────────────────────────────────────────────────────

    /// <summary>The context's own order of the rows a shuffle moved, kept to put them back.</summary>
    static int[]? s_orderRefs;
    static QueueEdge[]? s_orderRows;

    /// <summary>Held rows backing a context larger than <see cref="RemotePlan.MaxRows"/> (#397):
    /// <see cref="s_heldAll"/> + <see cref="s_heldItemIds"/> keep every valid packed target and its list-order item id so
    /// toggling shuffle ON/OFF spans the whole list and preserves duplicate-track uids, and <see cref="s_heldPending"/> +
    /// <see cref="s_heldPendingIds"/> keep rows not yet paged into the queue so <see cref="RequestPage"/> pages locally.</summary>
    static EntityId s_heldContext;
    static int[]? s_heldAll;
    static ulong[]? s_heldItemIds;
    static int[]? s_heldPending;
    static ulong[]? s_heldPendingIds;
    static int s_heldCursor;
    static long s_seedSalt;

    static ulong NextShuffleSeed()
        => (ulong)System.Diagnostics.Stopwatch.GetTimestamp()
           ^ ((ulong)Interlocked.Increment(ref s_seedSalt) * 0x9E3779B97F4A7C15UL);

    static void ClearHeldRows()
    {
        s_heldContext = default;
        s_heldAll = null;
        s_heldItemIds = null;
        s_heldPending = null;
        s_heldPendingIds = null;
        s_heldCursor = 0;
    }

    static void ExtendHeldRows(EntityId context, ReadOnlySpan<int> targets, ReadOnlySpan<QueueEdge> rows)
    {
        if (!context.Equals(s_heldContext) || s_heldAll is null || s_heldItemIds is null || targets.IsEmpty) return;
        int oldLen = s_heldAll.Length, add = Math.Min(targets.Length, rows.Length);
        Array.Resize(ref s_heldAll, oldLen + add);
        Array.Resize(ref s_heldItemIds, oldLen + add);
        for (int k = 0; k < add; k++) { s_heldAll[oldLen + k] = targets[k]; s_heldItemIds[oldLen + k] = rows[k].ItemId; }
    }

    static int CountUpcomingQueue()
    {
        ReadOnlySpan<int> livePacked = Queue.PackedRefs;
        ReadOnlySpan<QueueEdge> liveRows = Queue.Rows;
        int div = Queue.Divider(liveRows, -1), kept = 0;
        for (int i = div + 1; i < liveRows.Length && i < livePacked.Length; i++)
            if (livePacked[i] > 0 && Queue.IsUpcoming(liveRows, div, i) && Queue.SectionOf(in liveRows[i]) == QueueSection.Queue) kept++;
        return kept;
    }

    static bool IsPlayableContextTrack(ClusterBuffer buffer, in ClusterTrack track, bool skipBanned)
    {
        ReadOnlySpan<byte> uri = buffer.Utf8(track.Uri);
        if (uri.IsEmpty) return false;
        EntityId id = EntityId.Parse(uri);
        if (!id.IsPlayable) return false;
        if (skipBanned && (Spotify.Library.IsBanned(id)
            || (!track.ArtistUri.IsEmpty && Spotify.Library.IsBanned(id.Text,
                [System.Text.Encoding.UTF8.GetString(buffer.Utf8(track.ArtistUri))])))) return false;
        return !Entities.Ref(id).IsNone;
    }

    static int PickPlayableStart(ClusterBuffer buffer, ReadOnlySpan<ClusterTrack> context, ref ulong seed)
    {
        int c = (int)(RemotePlan.NextMix(ref seed) % (ulong)context.Length);
        if (IsPlayableContextTrack(buffer, in context[c], skipBanned: true)) return c;
        int cleanCount = 0, cleanPick = -1, anyCount = 0, anyPick = -1;
        for (int i = 0; i < context.Length; i++)
        {
            if (IsPlayableContextTrack(buffer, in context[i], skipBanned: true))
            { if (RemotePlan.NextMix(ref seed) % (ulong)(++cleanCount) == 0) cleanPick = i; }
            else if (IsPlayableContextTrack(buffer, in context[i], skipBanned: false))
            { if (RemotePlan.NextMix(ref seed) % (ulong)(++anyCount) == 0) anyPick = i; }
        }
        return cleanPick >= 0 ? cleanPick : anyPick >= 0 ? anyPick : 0;
    }

    static bool CollectResolvedContext(EntityId contextId, ClusterBuffer buffer, ReadOnlySpan<ClusterTrack> context, int start,
        out int[] all, out ulong[] ids, out int deckPos)
    {
        int[] tmpTargets = ArrayPool<int>.Shared.Rent(context.Length);
        ulong[] tmpIds = ArrayPool<ulong>.Shared.Rent(context.Length);
        deckPos = -1;
        int valid = 0;
        try
        {
            for (int k = 0; k < context.Length; k++)
            {
                ReadOnlySpan<byte> uri = buffer.Utf8(context[k].Uri);
                if (uri.IsEmpty) continue;
                EntityId id = EntityId.Parse(uri);
                if (!id.IsPlayable) continue;
                if (k != start && (Spotify.Library.IsBanned(id)
                    || (!context[k].ArtistUri.IsEmpty && Spotify.Library.IsBanned(id.Text,
                        [System.Text.Encoding.UTF8.GetString(buffer.Utf8(context[k].ArtistUri))])))) continue;
                EntityRef row = Entities.Ref(id);
                if (row.IsNone) continue;
                int target = Queue.Pack(row);
                if (target <= 0) continue;
                LocalLibrary.RuleItem(id);
                if (k == start) deckPos = valid;
                tmpTargets[valid] = target;
                tmpIds[valid] = s_uids.ItemIdOf(buffer.Utf8(context[k].Uid));
                valid++;
            }
            if (valid == 0 || deckPos < 0) { all = []; ids = []; return false; }
            all = tmpTargets.AsSpan(0, valid).ToArray();
            ids = tmpIds.AsSpan(0, valid).ToArray();
            FillHeldItemIds(contextId, all, ids);
            return true;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(tmpTargets);
            ArrayPool<ulong>.Shared.Return(tmpIds);
        }
    }

    /// <summary>A controller's <c>add_to_queue</c>. The queue's version bump re-arms the next row on the next drain.</summary>
    static void EnqueueRemote(EntityId id)
    {
        if (!id.IsPlayable || Entities.Current is null) return;
        EntityRef row = Entities.Ref(id);
        if (row.IsNone) return;
        Queue.Enqueue(row);
        RequestDrain();
    }

    /// <summary>The shuffle toggle (#215): re-lay the WHOLE context around the deck (<see cref="ShuffleOrder.Relay"/>: shuffle
    /// on, every other context row after it in a fresh order; off, the context's own order with the deck back at its place),
    /// then move the reducer's cursor to the deck row's new index (<see cref="Input.Recursor"/>). Runs inside the drain,
    /// after the ring and before the queue follow, so the follow, the next-row arm and the announce all read the new order.</summary>
    static void ReorderQueue(bool shuffle, long now)
    {
        if (Entities.Current is null) return;
        int count = Queue.Count;
        if (count == 0) { s_orderRefs = null; s_orderRows = null; ClearHeldRows(); return; }
        int deck = s_state.Cursor.Index;
        if (!FollowsQueue(in s_state, Queue.RefAt(deck))) return;      // no local deck row to lay the context around
        int contextStart = Queue.ContextStart;
        if (contextStart == 0 && s_heldAll is not null && s_state.Context.Equals(s_heldContext)
            && ReorderHeldQueue(shuffle, deck, now)) return;
        int[] packed = ArrayPool<int>.Shared.Rent(count);
        QueueEdge[] rows = ArrayPool<QueueEdge>.Shared.Rent(count);
        try
        {
            Queue.PackedRefs.CopyTo(packed);
            Queue.Rows.CopyTo(rows);
            int at = RelayContext(packed.AsSpan(0, count), rows.AsSpan(0, count), deck, contextStart, shuffle);
            if (at < 0) return;
            Queue.Replace(packed.AsSpan(0, count), rows.AsSpan(0, count), contextStart);
            StepOne(Input.Recursor(Queue.CursorOf(at), now));
            WatchQueue(now);
        }
        finally
        {
            ArrayPool<int>.Shared.Return(packed);
            ArrayPool<QueueEdge>.Shared.Return(rows);
        }
    }

    /// <summary>Shared layout for a held list larger than <see cref="RemotePlan.MaxRows"/> (#397), used by
    /// <see cref="PlayRows"/>, <see cref="StartContext"/> and <see cref="ReorderHeldQueue"/>: reads kept
    /// user-queue/autoplay (and optional non-context history) from the live queue, lays the deck and a uniformly sampled or
    /// sequential context window up to <paramref name="outPacked"/>'s length while preserving each occurrence's
    /// <paramref name="allIds"/> item id, and returns overflow rows in <paramref name="pending"/> / <paramref name="pendingIds"/>.</summary>
    static int LayoutHeldList(ReadOnlySpan<int> all, ReadOnlySpan<ulong> allIds, int deckPos, int deckTarget, QueueEdge deckRow,
        bool shuffle, ulong seed, bool keepHistory, bool sameContext, int liveDeck,
        Span<int> outPacked, Span<QueueEdge> outRows, out int deck, out int[]? pending, out ulong[]? pendingIds)
    {
        ReadOnlySpan<int> livePacked = Queue.PackedRefs;
        ReadOnlySpan<QueueEdge> liveRows = Queue.Rows;
        int cap = Math.Min(outPacked.Length, outRows.Length), n = 0;
        pending = null;
        pendingIds = null;
        if (keepHistory)
            for (int i = 0; i < liveDeck && n < cap - 1; i++)
                if (liveRows[i].Provider != (byte)QueueProvider.Context) { outPacked[n] = livePacked[i]; outRows[n++] = liveRows[i] with { Bucket = (byte)QueueBucket.History }; }
        int histCount = n;
        if (!shuffle && deckPos > 0)
        {
            int histCap = Math.Max(n, cap - 1 - CountUpcomingQueue());
            for (int k = RemotePlan.HistoryFrom(deckPos, all.Length); k < deckPos && n < histCap; k++)
            { outPacked[n] = all[k]; outRows[n++] = new QueueEdge(allIds[k], (byte)QueueProvider.Context, (byte)QueueBucket.History); }
        }
        deck = n;
        outPacked[n] = deckTarget;
        outRows[n++] = deckRow with { Bucket = (byte)QueueBucket.NowPlaying };
        int kept = RemotePlan.KeptQueue(livePacked, liveRows, outPacked[n..cap], outRows[n..cap]);
        n += kept;
        if (shuffle)
        {
            int maxContext = Math.Max(deckPos >= 0 ? 1 : 0, cap - histCount - (deckPos < 0 ? 1 : 0) - kept);
            int[] pool = ArrayPool<int>.Shared.Rent(all.Length);
            try
            {
                int valid = RemotePlan.SampleContext(all, deckPos, maxContext, seed, pool, out int sampled, out _);
                for (int k = deckPos >= 0 ? 1 : 0; k < sampled && n < cap; k++)
                { int idx = pool[k]; outPacked[n] = all[idx]; outRows[n++] = new QueueEdge(allIds[idx], (byte)QueueProvider.Context, (byte)QueueBucket.NextUp); }
                if (valid > sampled)
                {
                    int rem = valid - sampled;
                    pending = new int[rem];
                    pendingIds = new ulong[rem];
                    for (int k = 0; k < rem; k++) { int idx = pool[sampled + k]; pending[k] = all[idx]; pendingIds[k] = allIds[idx]; }
                }
            }
            finally { ArrayPool<int>.Shared.Return(pool); }
        }
        else
        {
            int nextIdx = deckPos >= 0 ? deckPos + 1 : 0;
            while (nextIdx < all.Length && n < cap)
            { outPacked[n] = all[nextIdx]; outRows[n++] = new QueueEdge(allIds[nextIdx++], (byte)QueueProvider.Context, (byte)QueueBucket.NextUp); }
            if (nextIdx < all.Length) { pending = all[nextIdx..].ToArray(); pendingIds = allIds[nextIdx..].ToArray(); }
        }
        if (sameContext && n < cap) n += RemotePlan.KeptAutoplay(livePacked, liveRows, true, outPacked[n..cap], outRows[n..cap]);
        return n;
    }

    static int IndexOfHeldRow(ReadOnlySpan<int> all, ReadOnlySpan<ulong> allIds, int target, ulong itemId)
    {
        if (itemId != 0)
            for (int i = 0; i < all.Length && i < allIds.Length; i++)
                if (all[i] == target && allIds[i] == itemId) return i;
        return all.IndexOf(target);
    }

    /// <summary>Toggle shuffle ON or OFF over the ENTIRE held list (<see cref="s_heldAll"/>, #397).</summary>
    static bool ReorderHeldQueue(bool shuffle, int deck, long now)
    {
        int[]? all = s_heldAll;
        ulong[]? allIds = s_heldItemIds;
        int count = Queue.Count;
        if (all is null || allIds is null || all.Length == 0 || (uint)deck >= (uint)count) return false;
        int deckTarget = Queue.PackedRefs[deck];
        QueueEdge deckRow = Queue.Rows[deck];
        int deckPos = deckRow.Provider == (byte)QueueProvider.Context ? IndexOfHeldRow(all, allIds, deckTarget, deckRow.ItemId) : -1;
        int reserved = deckPos < 0 ? 1 : 0;
        ReadOnlySpan<QueueEdge> liveRows = Queue.Rows;
        for (int i = 0; i < deck; i++) if (liveRows[i].Provider != (byte)QueueProvider.Context) reserved++;
        for (int i = deck + 1; i < count; i++) if (liveRows[i].Provider == (byte)QueueProvider.Queue) reserved++;
        int cap = Math.Max(RemotePlan.MaxRows, reserved + 1);
        int[] outPacked = ArrayPool<int>.Shared.Rent(cap);
        QueueEdge[] outRows = ArrayPool<QueueEdge>.Shared.Rent(cap);
        try
        {
            int n = LayoutHeldList(all, allIds, deckPos, deckTarget, deckRow, shuffle, NextShuffleSeed(),
                keepHistory: true, sameContext: true, deck, outPacked.AsSpan(0, cap), outRows.AsSpan(0, cap),
                out int at, out int[]? pending, out ulong[]? pendingIds);
            s_orderRefs = null;
            s_orderRows = null;
            s_heldPending = pending;
            s_heldPendingIds = pendingIds;
            s_heldCursor = 0;
            FillQueueIds(s_state.Context, outPacked.AsSpan(0, n), outRows.AsSpan(0, n));
            Queue.Replace(outPacked.AsSpan(0, n), outRows.AsSpan(0, n), contextStart: 0);
            s_uids.Retain(Queue.Rows, s_heldItemIds);
            bool moreRemote = s_state.Context.Equals(s_pageContext) && RemotePlan.PageRoute(s_pageUrl).Length > 0;
            StepOne(Input.Recursor(Queue.CursorOf(at), now));
            StepOne(Input.ContextPages(s_state.Context, morePages: pending is { Length: > 0 } || moreRemote, now));
            WatchQueue(now);
            return true;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(outPacked);
            ArrayPool<QueueEdge>.Shared.Return(outRows);
        }
    }

    /// <summary>Mix newly appended context rows (<c>AppendRows</c>, #397) into the remaining upcoming Context NextUp
    /// window when shuffle is on, recording their list order in <see cref="s_orderRefs"/> / <see cref="s_orderRows"/> first.</summary>
    static void ShuffleAppendedContext(Span<int> packed, Span<QueueEdge> rows, int appendedFrom)
    {
        int appended = rows.Length - appendedFrom;
        if (s_orderRefs is not null && s_orderRows is not null && appended > 0)
        {
            int oldLen = s_orderRefs.Length;
            Array.Resize(ref s_orderRefs, oldLen + appended);
            Array.Resize(ref s_orderRows, oldLen + appended);
            packed.Slice(appendedFrom, appended).CopyTo(s_orderRefs.AsSpan(oldLen, appended));
            rows.Slice(appendedFrom, appended).CopyTo(s_orderRows.AsSpan(oldLen, appended));
        }
        int deck = s_state.Cursor.Index;
        if ((uint)deck >= (uint)rows.Length || Queue.Unpack(packed[deck]) != s_state.Current) deck = Queue.Divider(rows, -1);
        int room = rows.Length - deck - 1;
        if (deck < 0 || room < 2) return;
        int[] positions = ArrayPool<int>.Shared.Rent(room);
        try { ShuffleOrder.ShuffleUpcomingContext(packed, rows, deck, NextShuffleSeed(), positions.AsSpan(0, room)); }
        finally { ArrayPool<int>.Shared.Return(positions); }
    }

    /// <summary>Append the next chunk of a large held <see cref="PlayRows"/> context (<see cref="s_heldPending"/>, #397)
    /// into the queue locally with no HTTP call. True when the context was served by held rows (even if none remain).</summary>
    static bool PageHeldRows(EntityId context, long now)
    {
        if (!context.Equals(s_heldContext) || s_heldPending is null || s_heldCursor >= s_heldPending.Length) return false;
        if (Entities.Current is null || !Queue.LocalQueueWritable(s_state.Own.Kind))
        {
            Post(Input.Paged(context, 0, morePages: false, now));
            return true;
        }
        Rebind();
        int remaining = s_heldPending.Length - s_heldCursor;
        int take = Math.Min(remaining, RemotePlan.MaxRows);
        int existing = Queue.Count;
        int cap = existing + take;
        int[] packed = ArrayPool<int>.Shared.Rent(cap);
        QueueEdge[] rows = ArrayPool<QueueEdge>.Shared.Rent(cap);
        try
        {
            Queue.PackedRefs.CopyTo(packed);
            Queue.Rows.CopyTo(rows);
            int n = existing;
            for (int k = 0; k < take; k++)
            {
                int idx = s_heldCursor + k;
                int target = s_heldPending[idx];
                if (target <= 0) continue;
                ulong itemId = s_heldPendingIds is not null && (uint)idx < (uint)s_heldPendingIds.Length ? s_heldPendingIds[idx] : 0;
                packed[n] = target;
                rows[n] = new QueueEdge(itemId, (byte)QueueProvider.Context, (byte)QueueBucket.NextUp);
                n++;
            }
            s_heldCursor += take;
            int appended = n - existing;
            bool more = s_heldCursor < s_heldPending.Length;
            bool moreRemote = context.Equals(s_pageContext) && RemotePlan.PageRoute(s_pageUrl).Length > 0;
            if (appended > 0)
            {
                FillQueueIds(context, packed.AsSpan(0, n), rows.AsSpan(0, n));
                Queue.Replace(packed.AsSpan(0, n), rows.AsSpan(0, n), Queue.ContextStart);
                s_uids.Retain(Queue.Rows, s_heldItemIds);
            }
            Log.Info("playback", "held context page appended " + appended + " row(s), "
                + (more ? (s_heldPending.Length - s_heldCursor) + " remain" : "the last"));
            Post(Input.Paged(context, appended, morePages: appended > 0 && (more || moreRemote), now));
            return true;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(packed);
            ArrayPool<QueueEdge>.Shared.Return(rows);
        }
    }

    /// <summary>Re-lay <paramref name="packed"/> / <paramref name="rows"/> IN PLACE around <paramref name="deck"/>
    /// (<see cref="ShuffleOrder.Relay"/>). A shuffle first saves the context's own order (its rows from
    /// <paramref name="contextStart"/>, in list order) for the unshuffle; an unshuffle spends it. Answers the deck's new
    /// index, or <paramref name="deck"/> unchanged when nothing was re-laid.</summary>
    static int RelayContext(Span<int> packed, Span<QueueEdge> rows, int deck, int contextStart, bool shuffle)
    {
        int count = rows.Length;
        if (shuffle)
        {
            int m = 0;
            for (int i = Math.Max(0, contextStart); i < count; i++) if (rows[i].Provider == (byte)QueueProvider.Context) m++;
            s_orderRefs = new int[m];
            s_orderRows = new QueueEdge[m];
            m = 0;
            for (int i = Math.Max(0, contextStart); i < count; i++)
            {
                if (rows[i].Provider != (byte)QueueProvider.Context) continue;
                s_orderRefs[m] = packed[i];
                s_orderRows[m] = rows[i];
                m++;
            }
        }
        else if (s_orderRefs is null || s_orderRows is null) return deck;
        int[] outRefs = ArrayPool<int>.Shared.Rent(count);
        QueueEdge[] outRows = ArrayPool<QueueEdge>.Shared.Rent(count);
        int[] order = ArrayPool<int>.Shared.Rent(count);
        bool[] taken = ArrayPool<bool>.Shared.Rent(count);
        try
        {
            int at = ShuffleOrder.Relay(packed, rows, deck, contextStart, shuffle, (ulong)System.Diagnostics.Stopwatch.GetTimestamp(),
                s_orderRefs, s_orderRows, taken, order, outRefs, outRows);
            if (!shuffle) { s_orderRefs = null; s_orderRows = null; }
            if (at < 0) return deck;
            outRefs.AsSpan(0, count).CopyTo(packed);
            outRows.AsSpan(0, count).CopyTo(rows);
            return at;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(outRefs);
            ArrayPool<QueueEdge>.Shared.Return(outRows);
            ArrayPool<int>.Shared.Return(order);
            ArrayPool<bool>.Shared.Return(taken);
        }
    }

    /// <summary>Reorder the NextUp run after <paramref name="cursorIndex"/> in place, for a write that keeps the deck where it
    /// is (a radio parked behind it, a controller's <c>update_context</c>): shuffle it (remembering the context's order) or
    /// restore that order (<see cref="ShuffleOrder.Unshuffle"/>). The user queue is never moved, and neither is the autoplay
    /// tail: a suggestion is never shuffled into the context (#215). False when nothing changed.</summary>
    static bool Reorder(Span<int> packed, Span<QueueEdge> rows, int cursorIndex, bool shuffle)
    {
        int start = Math.Max(0, cursorIndex + 1);
        while (start < rows.Length && rows[start].Bucket != (byte)QueueBucket.NextUp) start++;
        int end = start;                                  // NextUp is the last bucket (Queue.Rank); the autoplay tail ends it
        while (end < rows.Length && rows[end].Provider != (byte)QueueProvider.Autoplay) end++;
        int length = end - start;
        Span<int> runRefs = packed.Slice(start, length);
        Span<QueueEdge> runRows = rows.Slice(start, length);
        if (!shuffle)
        {
            if (s_orderRefs is null || s_orderRows is null) return false;
            ShuffleOrder.Unshuffle(s_orderRefs, s_orderRows, runRefs, runRows);
            s_orderRefs = null;
            s_orderRows = null;
            return true;
        }
        if (length < 2) return false;
        s_orderRefs = runRefs.ToArray();
        s_orderRows = runRows.ToArray();
        int[] order = ArrayPool<int>.Shared.Rent(length);
        try
        {
            for (int k = 0; k < length; k++) order[k] = k;
            ShuffleOrder.Permute(order.AsSpan(0, length), (ulong)System.Diagnostics.Stopwatch.GetTimestamp());
            for (int k = 0; k < length; k++)
            {
                runRefs[k] = s_orderRefs[order[k]];
                runRows[k] = s_orderRows[order[k]];
            }
        }
        finally { ArrayPool<int>.Shared.Return(order); }
        return true;
    }

    // ── 5a. context paging (G-242) ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>The next page of the context on the deck, as its last page named it; "" when it had none.</summary>
    static string s_pageUrl = "";
    static EntityId s_pageContext;

    /// <summary>The context is running out and its next page is known: GET it on an api thread (the url's spclient path,
    /// <see cref="RemotePlan.PageRoute"/>), append its rows as Context NextUp, keep ITS next url, and answer with
    /// <see cref="Input.Paged"/>. A newer context load while the page is out drops the answer.</summary>
    static void RequestPage(EntityId context)
    {
        long now = FrameNowMs();
        if (PageHeldRows(context, now)) return;
        string path = context.Equals(s_pageContext) ? RemotePlan.PageRoute(s_pageUrl) : "";
        if (path.Length == 0 || Entities.Current is null) { Post(Input.Paged(context, 0, morePages: false, now)); return; }
        if (Dj.Of(context) is { } session) { RequestDjPage(context, session); return; }   // a lexicon session pages through its own fetch
        long seq = s_contextSeq;
        bool queued = Spotify.Api.Run(() =>
        {
            ClusterBuffer buffer = ClusterBuffer.Rent();
            FetchPage(path, buffer, "context page", out int start, out int count, out string next);
            ToUi(() =>
            {
                try
                {
                    int appended = seq == s_contextSeq ? AppendRows(context, buffer, start, count, QueueProvider.Context) : 0;
                    if (seq == s_contextSeq && context.Equals(s_pageContext)) s_pageUrl = appended > 0 ? next : "";
                    Log.Info("playback", "context page appended " + appended + " row(s), " + (next.Length > 0 ? "more follow" : "the last"));
                    Post(Input.Paged(context, appended, morePages: appended > 0 && next.Length > 0, FrameNowMs()));
                }
                finally { ClusterBuffer.Return(buffer); }
            });
        });
        if (!queued) Post(Input.Paged(context, 0, morePages: false, now));
    }

    /// <summary>GET one context-resolve page (a context's or an autoplay answer's next_page_url) on an api thread and
    /// decode it into <paramref name="buffer"/>: the rows' span and the page's own next url ("" when it is the last).
    /// A refused or failed page is logged as <paramref name="what"/> and answers no rows; the caller decides what that
    /// means.</summary>
    static void FetchPage(string path, ClusterBuffer buffer, string what, out int start, out int count, out string next)
    {
        start = 0;
        count = 0;
        next = "";
        try
        {
            var args = new Spotify.RequestArgs
            {
                Path = path,
                Host = Spotify.ApiHost.Spclient,
                Verb = Spotify.Verb.Get,
                Headers = Spotify.HeaderSet.Bearer | Spotify.HeaderSet.ClientToken | Spotify.HeaderSet.Identity
                          | Spotify.HeaderSet.AcceptLanguage | Spotify.HeaderSet.AcceptJson,
            };
            Spotify.Api.Result result = Spotify.Api.Send(Spotify.RequestKind.Custom, args, CancellationToken.None);
            if (result.Ok && result.Body.Length > 0)
            {
                Spotify.Decode.ContextPage page = Spotify.Decode.ContextResolve(result.Bytes, buffer);
                start = page.TrackStart;
                count = page.TrackCount;
                if (!page.NextPageUrl.IsEmpty) next = System.Text.Encoding.UTF8.GetString(buffer.Utf8(page.NextPageUrl));
            }
            else Log.Warn("playback", what + " refused (" + result.Status + ")");
        }
        catch (Exception ex) { Log.Warn("playback", what + " failed", ex); }
    }

    // ── 5b. the seed (bug I): a real current row must not sit next to an Unknown queue ────────────────────────────
    //
    // `Playback.Current` can go real with no `Queue.Replace` ever having run: a restored session (below), or a
    // mirrored remote cluster (`Playback.Host.Remote.cs`'s `SeedQueueFromCluster`) — the queue rail has no way to
    // tell "nobody has answered yet" from "this session genuinely has nothing queued" except `EdgeState.Unknown`
    // staying Unknown, and both callers landed here funnel through `Queue.DecideSeed` (the pure decision) and
    // `Queue.Replace` (the one write) — never a second path into the table.

    /// <summary>Separate from <see cref="s_contextSeq"/>: a background seed answers a different question than a real
    /// context load (Play) does, so the two are never compared against each other. The guard a landing seed checks is
    /// <c>Queue.State</c> — a real Play (or an earlier seed) already answering "what plays next" — not a race with
    /// this counter.</summary>
    static long s_seedSeq;

    /// <summary>The seed resolve on an api thread now (its <see cref="s_seedSeq"/>), 0 when none: while one is, the deck's own context
    /// answers "what plays next" and a local cluster echo must not seed the bare row under it (<c>SeedQueueFromCluster</c>), which
    /// left the queue answered and dropped the seed when it landed (a restored DJ deck resumed its old row with no session, 2026-11-29).</summary>
    static long s_seedInFlight;

    /// <summary>Is the seed <paramref name="seq"/> landing too late to seed anything? Says why in the log (a seed never vanishes
    /// silently), and ends its flight either way. UI thread.</summary>
    static bool SeedDropped(string what, long seq, EntityId currentId)
    {
        if (seq == s_seedInFlight) s_seedInFlight = 0;
        string why = seq != s_seedSeq ? "a newer seed was asked"
            : Entities.Current is null ? "no catalog scope"
            : Queue.State != EdgeState.Unknown ? "the queue already answered what plays next"
            : !s_state.CurrentId.Equals(currentId) ? "the deck moved on"
            : "";
        if (why.Length == 0) return false;
        Log.Info("playback", what + " was dropped: " + why);
        return true;
    }

    // ── 5b-i. the boot-time seed's online wait ─────────────────────────────────────────────────────────────────────
    //
    // A restore's context resolve asked before the session adopts its catalog scope answers 401 (the bug: it used to
    // land the bare row on that, the same as a genuinely empty context, which then blocked `Queue.DecideSeed` from
    // ever re-seeding once the session came online). The wait uses the SAME idiom `Spotify.Library`'s `WatchSession`
    // and `Entities.Home.Host`'s `WatchSession` use for "do X once, on the next transition into Online": a private
    // `ReactiveRuntime` with one `Effect` tracking `Spotify.Status`, flushed through this file's own `ToUi` — the
    // signal can be written off the UI thread, same as every other seam here (C9).

    static ReactiveRuntime? s_seedRuntime;
    static Effect? s_seedOnlineWatch;
    static bool s_seedFlushPosted;
    static bool s_seedArmed;
    static EntityId s_seedArmedContext, s_seedArmedCurrent;
    static readonly Action s_seedFlush = static () => { s_seedFlushPosted = false; s_seedRuntime?.Flush(); };

    static void RequestSeedFlush()
    {
        if (s_seedFlushPosted) return;
        s_seedFlushPosted = true;
        ToUi(s_seedFlush);
    }

    /// <summary>Arm the seed's context resolve to run once more on the session's next transition into Online, and
    /// leave the queue <see cref="EdgeState.Unknown"/> (the skeleton) until then. UI thread; idempotent — a second arm
    /// before the first fires just replaces which (context, current row) pair the retry targets.</summary>
    static void ArmSeedRetry(EntityId context, EntityId currentId)
    {
        s_seedArmed = true;
        s_seedArmedContext = context;
        s_seedArmedCurrent = currentId;
        if (s_seedRuntime is null)
        {
            s_seedRuntime = new ReactiveRuntime { FrameRequested = RequestSeedFlush };
            s_seedOnlineWatch = new Effect(s_seedRuntime, WatchSeedOnline);
        }
    }

    /// <summary>Drop an outstanding arm without firing it — the cluster seed (<c>Playback.Host.Remote.cs</c>'s
    /// <c>SeedQueueFromCluster</c>) or a real Play answered "what plays next" before the session came online. Safe to
    /// call when nothing is armed.</summary>
    static void CancelArmedSeedRetry()
    {
        if (!s_seedArmed) return;
        s_seedArmed = false;
        DisposeSeedWatch();
    }

    static void DisposeSeedWatch()
    {
        s_seedOnlineWatch?.Dispose();
        s_seedOnlineWatch = null;
        s_seedRuntime = null;
        s_seedFlushPosted = false;
    }

    /// <summary>Tracked: re-runs whenever <see cref="Spotify.Status"/> moves. One-shot — the watch is torn down the
    /// moment it fires, armed or not, so a reconnect's later transitions never fire it twice.</summary>
    static void WatchSeedOnline()
    {
        Spotify.SessionPhase phase = Spotify.Status.Value;
        if (phase != Spotify.SessionPhase.Online) return;
        bool armed = s_seedArmed;
        s_seedArmed = false;
        DisposeSeedWatch();
        if (armed) FireSeedRetry();
    }

    /// <summary>The armed retry's turn: re-decide from scratch rather than blindly resuming the stale request — a real
    /// Play, or the cluster seed, may have already answered "what plays next" while this waited
    /// (<see cref="Queue.DecideSeed"/> refuses outright once <see cref="Queue.State"/> left <see cref="EdgeState.Unknown"/>),
    /// or the current row itself may have moved on. Mirrors <see cref="Restore"/>'s own shape exactly, including its
    /// bare-row fallback when the resolve cannot even be sent (the api queue is full again).</summary>
    static void FireSeedRetry()
    {
        if (Entities.Current is null || !s_state.CurrentId.Equals(s_seedArmedCurrent)) return;
        bool hasContext = !s_seedArmedContext.IsEmpty && !s_seedArmedContext.Equals(s_seedArmedCurrent);
        if (Queue.DecideSeed(Queue.State, hasCurrent: true, hasClusterTracks: false, hasContext) != Queue.SeedSource.Context)
        {
            Log.Info("playback", "queue seed retry skipped: the queue already answered what plays next");
            return;
        }
        EntityRef row = Entities.Ref(s_seedArmedCurrent);
        if (row.IsNone) return;
        Log.Info("playback", "queue seed retrying now that the session is online");
        if (!ResolveSeedContext(++s_seedSeq, s_seedArmedContext, s_seedArmedCurrent))
        {
            SeedCurrentRow(row);
            s_state.Cursor = Queue.CursorOf(0);
            Log.Info("playback", "queue seeded the bare row: the retry's own api queue was full");
            RequestDrain();
        }
    }

    /// <summary>The bare current row alone (<see cref="Queue.SeedSource.CurrentOnly"/>): one row, no history, no next
    /// up, item id 0 (nothing this session queued itself) — the shape both the restore and the cluster seed fall back
    /// to when there is nothing richer to build from.</summary>
    static void SeedCurrentRow(EntityRef row)
    {
        if (row.IsNone) return;
        Span<EntityRef> refs = [row];
        Span<QueueEdge> rows = [new QueueEdge(Queue.MintItemIds(1), (byte)QueueProvider.Context, (byte)QueueBucket.NowPlaying)];
        Queue.Replace(refs, rows);
    }

    /// <summary>Resolve <paramref name="context"/> on an api thread PURELY TO SEED the queue: the exact same
    /// <c>ContextResolve</c> call <see cref="ResolveContext"/> makes for a Play, landed by
    /// <see cref="LandSeedContext"/> instead of <see cref="StartContext"/> — no claim, no load, no registration, just
    /// rows. Answers whether it actually armed the resolve (false — the api queue was full — leaves the buffer
    /// returned and the decision to the caller, which still has its own bare-row fallback); NO SYNC-OVER-ASYNC, so a
    /// caller that gets true must wait for <see cref="LandSeedContext"/>, never block here.</summary>
    static bool ResolveSeedContext(long seq, EntityId context, EntityId currentId)
    {
        // A DJ list resumes from its lexicon session, never as the bare playlist uri (plan-dj D4: Playback.Dj.Restore.cs).
        if (s_state.Own.Kind != Owner.Foreign && SeedDjUrl(context) is { Length: > 0 } djUrl) return ResolveDjSeed(seq, context, currentId, djUrl);
        ClusterBuffer buffer = ClusterBuffer.Rent();
        string uri = context.Text;
        bool queued = Spotify.Api.Run(() =>
        {
            int start = 0, count = 0, status = 0;
            try
            {
                using Bodies.LendScope lent = Bodies.Lend();   // decoded into the cluster buffer, then dropped (Platform/Bodies.cs)
                Spotify.Api.Result result = Spotify.Api.ContextResolve(uri, CancellationToken.None);
                status = result.Status;
                if (result.Ok && result.Length > 0)
                {
                    Spotify.Decode.ContextPage page = Spotify.Decode.ContextResolve(result.Bytes, buffer);
                    start = page.TrackStart;
                    count = page.TrackCount;
                }
                else if (!result.Ok) Log.Warn("playback", "queue seed resolve refused (" + status + ")");
            }
            catch (Exception ex) { status = 0; Log.Warn("playback", "queue seed resolve failed", ex); }
            ToUi(() =>
            {
                try { LandSeedContext(seq, context, currentId, buffer, start, count, status); }
                finally { ClusterBuffer.Return(buffer); }
            });
        });
        if (!queued)
        {
            Log.Warn("playback", "queue seed resolve refused: the api queue is full");
            ClusterBuffer.Return(buffer);
        }
        else s_seedInFlight = seq;
        return queued;
    }

    /// <summary>UI thread: the seed resolve answered (or was refused). Dropped when the queue already answered "what
    /// plays next" some other way while it was in flight (Queue.State is the guard, not <paramref name="seq"/> against
    /// a real Play — <see cref="Queue.DecideSeed"/> already refuses a non-Unknown queue) or the current row moved on.
    ///
    /// <para>A resolve that came back with NO tracks at all is not automatically "the context is empty": an
    /// authentication refusal (401/403 — the boot-time bug, asked before the session adopts its catalog scope) looks
    /// exactly like an empty context unless the status is checked (<see cref="Queue.SeedRetryOn"/>). Only that refusal
    /// arms a retry for the next Online transition and leaves the rail on its skeleton a little longer; every other
    /// empty answer lands the bare row rather than the skeleton forever, and sets the reducer's cursor directly
    /// (<see cref="Rebind"/>'s own pattern): nothing else relocates a <see cref="QueueCursor.None"/> once the queue
    /// changes under it.</para></summary>
    static void LandSeedContext(long seq, EntityId context, EntityId currentId, ClusterBuffer buffer, int start, int count, int status)
    {
        if (SeedDropped("queue seed", seq, currentId)) return;
        EntityRef current = Entities.Ref(currentId);
        if (current.IsNone) { Log.Warn("playback", "queue seed was dropped: the deck's track has no row"); return; }

        if (count == 0 && Queue.SeedRetryOn(status) == Queue.SeedRetryDecision.RetryOnline)
        {
            Log.Info("playback", "queue seed resolve refused (" + status + "): arming a retry for the next session online");
            ArmSeedRetry(context, currentId);
            return;
        }

        ReadOnlySpan<ClusterTrack> ctxTracks = buffer.Tracks(start, count);
        Span<byte> text = stackalloc byte[512];
        TextRef uriRef = buffer.AddText(text[..currentId.Format(text)]);
        int at = count > 0 ? RemotePlan.StartIndex(buffer, ctxTracks, default, uriRef, -1) : -1;
        int deck = 0;
        if (at < 0) SeedCurrentRow(current);
        else
        {
            int cap = RemotePlan.MaxRows;
            EntityRef[] refs = ArrayPool<EntityRef>.Shared.Rent(cap);
            QueueEdge[] rows = ArrayPool<QueueEdge>.Shared.Rent(cap);
            try
            {
                int n = 0;
                if (at > 0)
                    for (int k = RemotePlan.HistoryFrom(at, ctxTracks.Length); k < at; k++)
                        AddRow(buffer, in ctxTracks[k], QueueBucket.History, refs, rows, ref n);
                deck = n;
                AddRow(buffer, in ctxTracks[at], QueueBucket.NowPlaying, refs, rows, ref n);
                if (n == deck) { SeedCurrentRow(current); deck = 0; }
                else
                {
                    for (int k = at + 1; k < ctxTracks.Length && n < cap; k++)
                        AddRow(buffer, in ctxTracks[k], QueueBucket.NextUp, refs, rows, ref n);
                    int[] packed = ArrayPool<int>.Shared.Rent(n);
                    try
                    {
                        Queue.Pack(refs.AsSpan(0, n), packed);
                        FillQueueIds(context, packed.AsSpan(0, n), rows.AsSpan(0, n));
                        Queue.Replace(packed.AsSpan(0, n), rows.AsSpan(0, n));
                    }
                    finally { ArrayPool<int>.Shared.Return(packed); }
                    s_uids.Retain(Queue.Rows);
                }
            }
            finally
            {
                ArrayPool<EntityRef>.Shared.Return(refs);
                ArrayPool<QueueEdge>.Shared.Return(rows);
            }
        }
        s_state.Cursor = Queue.CursorOf(deck);
        Log.Info("playback", "queue seeded from a local context resolve, deck=" + deck);
        RequestDrain();
    }

    // ── 6. the launch restore (G-078) ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Put the persisted deck back, once at boot, after <c>Entities.Boot</c> (UI thread). Paused, parked, audio
    /// first and never claiming (<see cref="Input.Restore"/>): the first Resume loads it at the saved position. An empty
    /// queue is seeded (<see cref="Queue.DecideSeed"/>): a context distinct from the row itself is resolved in the
    /// background (armed, never awaited — <see cref="ResolveSeedContext"/> lands through <see cref="LandSeedContext"/>
    /// later, well after this call's own <c>Post</c> below has been folded, so its direct cursor write never races
    /// it) — UNLESS the session has not reached <c>SessionPhase.Online</c> yet (the catalog scope this resolve needs
    /// adopts there): asking now would just answer 401, so the resolve is deferred to the session's next Online
    /// transition instead (<see cref="ArmSeedRetry"/>), and the queue stays <see cref="EdgeState.Unknown"/> (the
    /// skeleton) rather than landing a bare row that then blocks the richer seed forever. Anything else falls back to
    /// the one row now, so Next and Previous have a cursor to walk immediately.
    /// <para>BUT FIRST THE DOCUMENT'S OWN ROWS: when the session document carried the queue (<see cref="RestorePoint.Rows"/>),
    /// they are laid back directly (<see cref="LayPersistedRows"/>) and no seed is decided at all — the queue leaves
    /// <see cref="EdgeState.Unknown"/> here, which is <see cref="Queue.DecideSeed"/>'s guard. That is what brings an
    /// autoplay queue, or one whose context ran out, back after a restart; the context seed alone could not.</para></summary>
    public static void Restore(in RestorePoint point)
    {
        if (point.IsEmpty || !point.Track.IsPlayable || Entities.Current is null) return;
        Rebind();                                          // a deck from a retired scope is carried before this one lands
        EntityRef row = Entities.Ref(point.Track);
        if (row.IsNone) return;
        LocalLibrary.RuleItem(point.Track);
        // A DJ deck (plan-dj D4) resumes from a fresh lexicon session, not from the document's rows: those are an old session's
        // segments, which no page of the new one holds (no DJ keys, no paging). The seed below resolves the session (ResolveDjSeed).
        bool dj = NoteSeedDj(point.Context, point.ContextUrl), djSeed = false;
        QueueCursor cursor = !dj && Queue.Count == 0 && point.Rows is { Length: > 0 } persisted
            ? LayPersistedRows(persisted, point.Track, point.CursorIndex)
            : QueueCursor.None;
        if (cursor.IsNone)
            cursor = point.CursorIndex >= 0 && Queue.RefAt(point.CursorIndex) == row
                ? Queue.CursorOf(point.CursorIndex)
                : QueueCursor.None;
        if (cursor.IsNone && Queue.Count == 0)
        {
            bool hasContext = !point.Context.IsEmpty && !point.Context.Equals(point.Track);
            Queue.SeedSource source = Queue.DecideSeed(Queue.State, hasCurrent: true, hasClusterTracks: false, hasContext);
            bool seeding;
            if (source == Queue.SeedSource.Context && !Spotify.Current.IsOnline && !(dj && Dj.AnswersOffline))
            {
                Log.Info("playback", "queue seed deferred: the session is not online yet, arming a retry");
                ArmSeedRetry(point.Context, point.Track);
                seeding = true;                            // stay Unknown (the skeleton), not CurrentOnly
            }
            else if (dj && source == Queue.SeedSource.Context) seeding = djSeed = true;   // asked below, after the deck's own post
            else seeding = source == Queue.SeedSource.Context && ResolveSeedContext(++s_seedSeq, point.Context, point.Track);
            if (!seeding)
            {
                SeedCurrentRow(row);
                Entities.Publish();                        // boot is no posted drain: publish the seeded row now
                cursor = Queue.CursorOf(0);
            }
        }
        long now = FrameNowMs();
        Post(Input.ShuffleOrdered(point.Shuffle));
        Post(Input.Repeat(point.Repeat));
        Post(Input.Restore(row, point.Track, point.Context, cursor, point.PositionMs, point.DurationMs, now));
        // A DJ seed's answer can come back at once (a lexicon answer served from memory): asked only now, its landing queues behind
        // the drain that folds the deck above, so it finds the deck it seeds (LandDjSeed's guard).
        if (djSeed && !ResolveSeedContext(++s_seedSeq, point.Context, point.Track))
        {
            SeedCurrentRow(row);
            Entities.Publish();
        }
        // A restored context has no page held (the document keeps rows, not urls): saying so lets the refill rule ask
        // autoplay now instead of at the last row's endgame. Offline the ask defers to the session watch.
        s_pageContext = point.Context;
        s_pageUrl = "";
        ForgetAutoplayPage();
        Post(Input.ContextPages(point.Context, morePages: false, now));
    }

    /// <summary>How many rows around the deck the restore asks the catalog for at playback priority; the rest of the
    /// document's rows go at prefetch priority, so the panel's first screen has titles before the tail does.</summary>
    const int RestoreHotRows = 30;

    /// <summary>Lay the session document's queue rows back (G-078), in their persisted reading order, and answer the
    /// deck's cursor. Each row is re-slotted by identity (<c>Entities.Ref</c> allocates an unseen one); a row whose kind
    /// has no table is dropped. The deck is the now-playing row that names <paramref name="track"/>, else the persisted
    /// cursor when it names the track. NOTHING IS WRITTEN — <see cref="QueueCursor.None"/>, the caller's seed path —
    /// when no row is the deck or the rows are not in bucket order (a hand-edited document): the queue must stay
    /// <see cref="EdgeState.Unknown"/> for <see cref="Queue.DecideSeed"/> to take over. UI thread, at boot.</summary>
    static QueueCursor LayPersistedRows(RestoreRow[] persisted, EntityId track, int cursorHint)
    {
        int n = persisted.Length;
        EntityRef[] refs = ArrayPool<EntityRef>.Shared.Rent(n);
        QueueEdge[] edges = ArrayPool<QueueEdge>.Shared.Rent(n);
        try
        {
            int count = 0, deck = -1, hinted = -1;
            for (int i = 0; i < n; i++)
            {
                RestoreRow r = persisted[i];
                if (!r.Id.IsPlayable) continue;
                EntityRef row = Entities.Ref(r.Id);
                if (row.IsNone) continue;
                LocalLibrary.RuleItem(r.Id);
                if (r.Id.Equals(track))
                {
                    if (deck < 0 && r.Edge.Bucket == (byte)QueueBucket.NowPlaying) deck = count;
                    if (i == cursorHint) hinted = count;
                }
                refs[count] = row;
                edges[count] = r.Edge;
                count++;
            }
            if (deck < 0) deck = hinted;
            if (count == 0 || deck < 0 || !Queue.IsOrdered(edges.AsSpan(0, count)))
            {
                Log.Info("playback", "the session document's queue rows were not laid: rows=" + count + " deck=" + deck);
                return QueueCursor.None;
            }
            Queue.Replace(refs.AsSpan(0, count), edges.AsSpan(0, count));
            s_uids.Retain(Queue.Rows);
            Entities.Publish();                            // boot is no posted drain: publish the laid rows now
            EnsureRestoredIdentities(refs.AsSpan(0, count), deck);
            Log.Info("playback", "queue restored from the session document rows=" + count + " deck=" + deck);
            return Queue.CursorOf(deck);
        }
        finally
        {
            ArrayPool<EntityRef>.Shared.Return(refs);
            ArrayPool<QueueEdge>.Shared.Return(edges);
        }
    }

    /// <summary>Ask the catalog for the laid rows' identities so the panel paints titles, not skeletons: the deck and
    /// <see cref="RestoreHotRows"/> around it at playback priority, the rest at prefetch. One batched <c>Ensure</c> per
    /// priority for tracks, and one more per priority for episodes (D4: a restored episode row used to be asked one
    /// at a time — rare in a queue, but still a per-row POST).</summary>
    static void EnsureRestoredIdentities(ReadOnlySpan<EntityRef> rows, int deck)
    {
        int hotFirst = Math.Max(0, deck - RestoreHotRows / 6);
        int hotEnd = Math.Min(rows.Length, hotFirst + RestoreHotRows);
        Track[] tracks = ArrayPool<Track>.Shared.Rent(rows.Length);
        Episode[] episodes = ArrayPool<Episode>.Shared.Rent(rows.Length);
        try
        {
            for (int pass = 0; pass < 2; pass++)
            {
                bool hot = pass == 0;
                FetchPriority priority = hot ? FetchPriority.Playback : FetchPriority.Prefetch;
                int n = 0, m = 0;
                for (int i = 0; i < rows.Length; i++)
                {
                    if ((i >= hotFirst && i < hotEnd) != hot) continue;
                    EntityRef r = rows[i];
                    if (r.Kind == EntityKind.Track) tracks[n++] = new Track(r.Slot);
                    else if (r.Kind == EntityKind.Episode) episodes[m++] = new Episode(r.Slot);
                }
                if (n > 0) Entities.Ensure(tracks.AsSpan(0, n), hot ? TrackFields.Identity | TrackFields.Video : TrackFields.Identity, priority);
                if (m > 0) Entities.Ensure(episodes.AsSpan(0, m), EpisodeFields.Identity, priority);
            }
        }
        finally
        {
            ArrayPool<Track>.Shared.Return(tracks);
            ArrayPool<Episode>.Shared.Return(episodes);
        }
    }

    // ── 7. the play report: registration, resume points, the play log (G-076, G-079) ───────────────────────────────

    static Spotify.Telemetry.Registration s_registration;

    /// <summary>The play registration the host holds for the playing row (the inspector's <c>transport do=telemetry</c>). UI thread.</summary>
    internal static Spotify.Telemetry.Registration RegistrationForInspect => s_registration;
    static EntityId s_registeredId;

    /// <summary>Run one Step's report, in order: a seek, a pause and a resume belong to the registration that is open;
    /// an end closes it; a start opens the next. Only Spotify rows are registered; every row reaches the play log.
    /// Telemetry never fails playback.</summary>
    static void RunPlayReport(in PlayReport r)
    {
        try { Report(in r); }
        catch (Exception ex) { Log.Warn("playback", "play report failed", ex); }
    }

    static void Report(in PlayReport r)
    {
        long unix = UnixNowMs();
        bool open = s_registration.Open;
        bool episode = IsSpotifyEpisode(s_registeredId);

        if ((r.Events & PlayEvents.Seeked) != 0 && open)
        {
            Spotify.Telemetry.Seeked(ref s_registration, r.SeekFromMs, r.SeekToMs);
            // A deliberate seek updates resume/filter state once, including while paused. Clock ticks themselves
            // remain presentation-only until the existing coarse mirror fires.
            if (episode && s_state.CurrentId.Equals(s_registeredId))
                Entities.MirrorEpisodeProgress(s_registeredId, r.SeekToMs, unix);
        }
        if ((r.Events & PlayEvents.Paused) != 0)
        {
            ArmProgressMirror(false);
            if (open) Spotify.Telemetry.Paused(ref s_registration, r.PausePosMs);
            if (episode) LeaveEpisode(s_registeredId, r.PausePosMs, unix, "pause");
        }
        if ((r.Events & PlayEvents.Resumed) != 0 && open)
        {
            Spotify.Telemetry.Resumed(ref s_registration, r.ResumePosMs);
            if (episode) ArmProgressMirror(true);
        }
        if ((r.Events & PlayEvents.Ended) != 0)
        {
            ArmProgressMirror(false);
            if (open)
            {
                NoteDjOverlap(s_registeredId);   // an AI DJ join this play was a side of: the ms it overlapped (plan-dj §2.9)
                Spotify.Telemetry.Ended(ref s_registration, r.EndPosMs, ReasonText(r.EndReason));
            }
            if (IsSpotifyEpisode(r.EndedId)) LeaveEpisode(r.EndedId, r.EndPosMs, unix, "end", r.EndReason);
            s_registration = default;
            s_registeredId = default;
        }
        if ((r.Events & PlayEvents.Started) == 0) return;

        EntityId id = r.StartedId;
        // #48 M5: a Mix preview is a listen in an editor, not a play: no play log, no registration (Playback.MixPreview.cs).
        if (MixPreview.IsPreviewContext(r.Context)) return;
        // An AI DJ narration: registered under its spotify:media: name (plan-dj §2.9, Playback.Dj.Telemetry.cs), never in the play log or the
        // play history (it is no track; D2).
        if (id.Provider == EntityProvider.Tts) { ReportNarration(in r, id); return; }
        PlayStarted?.Invoke(id, r.Context, unix);
        if (!id.IsPlayable) return;
        // A local file (#240 E7, E8) is reported under its spotify:local: uri, blanked in content_uri, real in local_content_uri and in the
        // play history, as the official client reports one (capture report 3.6, 3.8): a playlist's item by its own uri, a Wavee local file
        // by the name its wire row was minted with (its tags, never its path; no title, no report). Nothing else that is not Spotify's.
        string uri;
        bool localFile, playedAsFile = false;
        if (id.Provider == EntityProvider.Spotify && id.Kind == EntityKind.Track && LocalLibrary.PlayAsOf(id) is var file and not 0)
        {
            // "Your files and Spotify" phase 2: the Spotify song played one of your files by default. Reported as the local play it was (the
            // file's own spotify:local: name), never as a streamed play of the song; Connect keeps showing the song the user started.
            if (LocalLibrary.LocalUriOfFile(file) is not { } own) return;
            uri = own.Uri;
            localFile = playedAsFile = true;
        }
        else if (id.Provider == EntityProvider.Local && id.Kind == EntityKind.Track)
        {
            if (Entities.Current is not { } scope || !scope.Tracks.TryGetSlot(id, out int slot) || LocalUriOf(new Track(slot)) is not { } minted) return;
            uri = minted.Uri;
            localFile = true;
        }
        else if (id.Provider == EntityProvider.Spotify)
        {
            uri = id.Text;
            localFile = id.Form == EntityForm.Text && LocalTrackUri.Is(uri);
        }
        else return;
        // A row that plays as VIDEO never opens the audio pump: PlayingOpened is then default(Opened), whose Label is null, and
        // the registration's format name blew up at Ended (Telemetry.FormatName) - on every video track end and, through
        // RetireForSignOut, on every quit while a video played (the window never closed).
        Audio.Opened opened = Audio.PlayingOpened;
        string formatLabel = opened.Label ?? "";
        byte[] mediaGid = new byte[16];   // RawCoreStream.media_id: the track's own gid, the one thing the royalty row names it by
        // Our Local Files list is named as the official client names its own (E4): spotify:local-files.
        string contextUri = r.Context.IsEmpty ? "" : Spotify.Egress.IsLocalFiles(r.Context) ? Spotify.Egress.LocalFilesUri : r.Context.Text;
        s_registration = Spotify.Telemetry.Started(NewPlaybackIds(), uri, contextUri,
            ProviderText(), ReasonText(r.StartReason), !playedAsFile && id.WriteGid(mediaGid) == mediaGid.Length ? mediaGid : null,
            opened.BitrateKbps, formatLabel,
            r.DurationMs > 0 ? r.DurationMs : opened.DurationMs, r.StartPosMs,
            PlayerSession.TelemetryText(s_wireIds.SessionId, s_state.Kind == PlayableKind.Video),   // WireStarted already ran for this row
            localContentUri: localFile ? uri : "");
        s_registeredId = id;
        AttributeDjTrack(id);   // a DJ row: its decision id and attribution (plan-dj §2.9)
        if (s_state.ContentRate != 1f) Spotify.Telemetry.RateChanged(ref s_registration, r.StartPosMs, s_state.ContentRate);
        if (id.Kind == EntityKind.Episode)
        {
            ArmProgressMirror(true);
            // Where the episode's audio really began — its resume point, when the load named none (EmitLoad resolved it).
            if (r.StartPosMs > 0)
                Log.Info("podcast", "podcast.progress.resume fromMs=" + r.StartPosMs + " durationMs=" + r.DurationMs);
        }
        if (!Platform.Settings.Get(Platform.Keys.PrivateSession)) Spotify.Telemetry.PlayHistory(uri, unix);
    }

    static bool IsSpotifyEpisode(EntityId id) => id.Kind == EntityKind.Episode && id.Provider == EntityProvider.Spotify;

    /// <summary>The listener left an episode (a pause, an end, a skip): tell herodotus where, and mirror the SAME position
    /// at the SAME instant into the row at Local (podcast plan §5.8) — the row repaints now, the next launch reads it
    /// from disk, and a later hydrate recognises this device's own revision by that instant and keeps the row.</summary>
    /// <para>An end names its reason (<see cref="ReasonText"/>: trackdone, fwdbtn, clickrow, remote, trackerror…), so a chapter that
    /// changed under the listener reads from the log as a natural end, a skip or a fault rather than as a guess.</para>
    static void LeaveEpisode(EntityId id, int positionMs, long unixMs, string why, PlayReason reason = PlayReason.None)
    {
        Spotify.Telemetry.ResumePoint(id.Text, positionMs, unixMs);
        Entities.MirrorEpisodeProgress(id, positionMs, unixMs);
        Log.Info("podcast", "podcast.progress.mirror why=" + why
            + (reason == PlayReason.None ? "" : " reason=" + ReasonText(reason)) + " positionMs=" + positionMs);
    }

    // ── the local progress mirror's tick (P10, named: EpisodeProgress.MirrorIntervalMs) ──
    //
    // Herodotus hears this device on pause and end only, so without a tick a row would show the position the episode
    // STARTED at until the listener stopped. Armed by a Spotify episode's Started/Resumed report, disarmed by any
    // Paused/Ended one; the tick itself re-checks on the UI thread and disarms when the deck is no longer that episode,
    // playing. One Timer for the process, a cached tick delegate: nothing allocates per tick but the mirror's own
    // pooled staging and its write-behind job.

    static Timer? s_progressMirror;
    static readonly Action s_progressMirrorTick = ProgressMirrorTick;

    static void ArmProgressMirror(bool on)
    {
        if (!on)
        {
            s_progressMirror?.Change(Timeout.Infinite, Timeout.Infinite);
            return;
        }
        s_progressMirror ??= new Timer(static _ => ToUi(s_progressMirrorTick), null, Timeout.Infinite, Timeout.Infinite);
        s_progressMirror.Change(EpisodeProgress.MirrorIntervalMs, EpisodeProgress.MirrorIntervalMs);
    }

    /// <summary>UI THREAD (marshalled by <see cref="ToUi"/>): mirror the playing episode's position at Local.</summary>
    static void ProgressMirrorTick()
    {
        if (!s_registration.Open || !IsSpotifyEpisode(s_registeredId) || s_state.Phase != Phase.Playing
            || !s_state.CurrentId.Equals(s_registeredId))
        {
            ArmProgressMirror(false);
            return;
        }
        Entities.MirrorEpisodeProgress(s_registeredId, s_state.Position(FrameNowMs()), UnixNowMs());
    }

    /// <summary>The provenance word of the queue row the deck is on.</summary>
    static string ProviderText()
    {
        if (s_state.Cursor.IsNone || Entities.Current is null) return "context";
        ReadOnlySpan<QueueEdge> rows = Queue.Rows;
        int index = s_state.Cursor.Index;
        if ((uint)index >= (uint)rows.Length) return "context";
        return (QueueProvider)rows[index].Provider switch
        {
            QueueProvider.Queue => "queue",
            QueueProvider.Autoplay => "autoplay",
            _ => "context",
        };
    }

    /// <summary>The four ids a registration is keyed by, minted as the row's audio begins. The playback id is the one the
    /// connect-state PUT names the row by (<see cref="WireStarted"/>, G-240), as 0.2.9's was.</summary>
    static Spotify.Telemetry.PlaybackIds NewPlaybackIds()
    {
        byte[] playback = PlaybackIdBytes();
        byte[] stream = RandomNumberGenerator.GetBytes(16);
        return new Spotify.Telemetry.PlaybackIds(playback, stream, Convert.ToHexStringLower(playback),
            Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString(), Guid.NewGuid().ToString("N"));
    }


    // ── 8. test seam ───────────────────────────────────────────────────────────────────────────────────────────────

    static void ResetContextForTests()
    {
        if (s_resolvedBuffer is { } resolved) ClusterBuffer.Return(resolved);
        s_resolvedBuffer = null;
        s_resolvedLoad = default;
        s_resolvedSeq = 0;
        s_resolvedPageUrl = "";
        s_contextSeq = 0;
        s_seedSeq = 0;
        s_seedInFlight = 0;
        CancelArmedSeedRetry();
        s_seedArmedContext = default;
        s_seedArmedCurrent = default;
        s_orderRefs = null;
        s_orderRows = null;
        ClearHeldRows();
        s_registration = default;
        s_registeredId = default;
        ArmProgressMirror(false);                        // a fact's episode must not tick into the next fact's scope
        s_pageUrl = "";
        s_pageContext = default;
        ForgetAutoplayPage();
    }
}
