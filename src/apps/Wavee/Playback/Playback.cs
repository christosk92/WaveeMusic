// ── Playback/Playback.cs ───────────────────────────────────────────────────────────────────────────────────────────
// State, Input, Effects, Step, the ownership fold; SmtcTimelineCoalescer (ch 14, +67); TimeFormat / LiveRail /
// LiveEdgeState (ch 20, +120)
//
// Role: CORE
// Owner: G
// Wave: 3
// Budget: 1790 lines
// Spec: plan + ch 14 §9 + ch 20 §9
// Named partial: `Playback.Transitions.cs` (gap batch B3) — the hand-off, next-row, device-reload, video-switch,
// restore, remote-volume, autoplay and play-report arms, their pure planners, and the pure host gates (§4 moved there)
// Named partial: `Playback.Wire.cs` (gap batch R4-1) — the PutState snapshot and its parity half (§10 moved there)
//
// THE REDUCER. One value in, one `State` mutated in place, a fixed set of effect SLOTS filled. Nothing here opens a
// socket, reads a clock, allocates or awaits: `Playback.Host.cs` (SHELL) drains a mailbox on the UI thread, calls
// `Step` once per input inside ONE engine Batch, and executes whatever the slots hold ONCE at the end of the drain.
// That is the whole of C1-C5:
//
//   C1  single writer — `State` and every signal are UI-thread only; every other thread posts a value.
//   C2  inputs are VALUES — a click is `Input.Next()`, a dealer push is `Input.Cluster(frame, remote)`, an audio
//       event is `Input.Audio(...)`. The core is synchronous; every test is "post these inputs, assert State and fx".
//   C3  coalescing by construction — one drain = one Batch = one render, however many inputs. Effects are SLOTS, not
//       a list: ten `Next` clicks are ten `Step`s and exactly ONE `Load`, the last one.
//   C4  epoch on everything that leaves the core — `State.Epoch` bumps on every Step that changes what a shell is
//       doing; a shell result carries the epoch it was started for and `Step` drops anything older.
//   C5  remote truth vs local claim — the ownership fold with the server-timestamp FENCE lives HERE, pure. A cluster
//       push older than the fence cannot revoke; the put-state RESPONSE is the judge.
//
// NO CLOCK IS READ IN THIS FILE. Every input that needs "now" carries it (`Input.NowMs`), stamped by the host off the
// frame clock — the memory rule (`animations-sample-frame-time`): motion and playback sample FRAME time, never
// `Environment.TickCount64`. The same discipline as `Entities.Now`, and the reason a position fold is deterministic
// in a unit test.
//
// WHAT IS DELIBERATELY NOT HERE:
//   • `QueueSlots` / `QueueMovePlan` / `QueueOrder` — ch 21 §8's three ported rule sets live in `Entities/Queue.cs`
//     (owner Q, Wave 5) on top of Wave 1's shape. This file READS `Queue` and never restates one of its rules.
//   • `PlacementCore` / `PlacementState` / `TransportOwner` — A13, owner K's `Shell/Video.cs` (ch 20 §9 is explicit
//     that these do NOT land here).
//   • `PlayerBarTier` / `PlayerBarResponsiveLayout` / `PlayerBarLayout` / `DevicePickerModel` / `PlayableLinks` —
//     owner I's `Shell/Shell.cs` (ch 20 §9).
//   • `VolumeTaper` and the local-endpoint service — owner H's `Playback.Audio.cs` (the UI slider stays LINEAR).
//   • The device ROSTER — `Playback.Host.cs`'s table, painted by `+Shell.PlayerBar.UI.cs`. This file keeps only the
//     ownership VERDICT and the active device's identity hash (the memory rule
//     `connect-ownership-single-authority`: one authority, never routing from raw cluster ids).
//
// Rules: no allocation after warm-up (P8); no LINQ, no closures, no async, no boxing (P9); UI thread only (C1).

using FluentGpu.Foundation;

using RemoteCmd = Wavee.Spotify.Decode.RemoteCmd;
using RemoteCommand = Wavee.Spotify.Decode.RemoteCommand;
using PlayerSignal = Wavee.Spotify.Decode.PlayerSignal;
using RepeatMode = Wavee.Spotify.Decode.RepeatMode;
using ClusterOrigin = Wavee.Spotify.Decode.ClusterOrigin;

namespace Wavee;

public static partial class Playback
{
    // ── 1. the small enums ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What the local transport is doing. Buffering is NOT a phase — it is a bit alongside
    /// <see cref="Phase.Playing"/>, because a buffering stream is still the playing one and a bar that drops to
    /// "paused" mid-rebuffer is the flicker 0.2.9 shipped.</summary>
    public enum Phase : byte { Idle, Loading, Playing, Paused, Ended }

    /// <summary>WHO owns playback right now — the one authority (memory rule
    /// <c>connect-ownership-single-authority</c>). Ported from 0.2.9's <c>OwnerKind</c> member-for-member so a
    /// side-by-side reviewer reads the same three names.</summary>
    public enum Owner : byte { Nobody, Us, Foreign }

    /// <summary>Only meaningful while <see cref="Owner.Us"/>. <see cref="Protected"/> = claimed, the server's verdict
    /// pending; <see cref="Adopted"/> = the cluster names us; <see cref="Unadopted"/> = we play but the cluster does
    /// not name us (a module / local-file context the server will not adopt, a lost registration, no publisher).
    /// </summary>
    public enum ClaimPhase : byte { None, Protected, Adopted, Unadopted }

    /// <summary>Why nobody owns playback — it decides what the bar shows (<see cref="FromForeign"/> keeps the departed
    /// device's snapshot) and that a stale "us" cluster is not ownership.</summary>
    public enum NobodyCause : byte { Launch, StaleSelf, FromUs, FromForeign }

    /// <summary>What made us claim. The three that RESTAMP <c>started_playing_at</c> — the stamp the server compares
    /// across devices to pick the newest starter — are the new-playback causes, never a resume or a skip.</summary>
    public enum ClaimCause : byte
    {
        UserPlay, UserResume, NobodyTransferToSelf,
        InboundPlay, InboundTransfer, InboundResume, InboundSkip, InboundQueueStart,
    }

    /// <summary>Why we gave playback up. Pause is not here on purpose: ownership is not audibility.</summary>
    public enum ReleaseCause : byte { TransferAway, EndOfContext, LoadFailed, Logout }

    /// <summary>Why the host is being asked to load. <see cref="Ownership.AllowsLoad"/> reads it: a launch RESTORE may
    /// seed a paused deck without claiming, everything else must own playback first.</summary>
    public enum LoadOrigin : byte { Claim, Advance, MediaKindRefresh, VideoRecovery, Restore, DeviceReload }

    /// <summary>What a fold decided the SHELL must do about it. Flags, because one cluster can both stop the host and
    /// oblige an inactive announce. Ported verbatim from 0.2.9's <c>OwnerFx</c>.</summary>
    [Flags]
    public enum OwnerFx : byte
    {
        None = 0,
        /// <summary>The frame is older than one already folded — drop it everywhere (state AND roster).</summary>
        DropFrame = 1,
        /// <summary>The audio/video host must not run: stop it (keep the session), bump the load epoch.</summary>
        StopHost = 2,
        /// <summary>We WERE the owner and lost it — close the listening segment, reset the publisher.</summary>
        EmitBecameInactive = 4,
        /// <summary>Tell the connect-state service we are no longer active.</summary>
        PublishInactive = 8,
        /// <summary>The server answered our claim by keeping another device — log <c>connect.claim.rejected</c>.</summary>
        ClaimRejected = 16,
    }

    /// <summary>Why we are announcing to the connect-state service. The ordinals ARE `connect.proto`'s
    /// <c>PutStateReason</c>, read off the proto itself — the encoder writes this value straight onto the wire.
    ///
    /// <para><b>The host maps to <see cref="Spotify.Connect.PutReason"/> BY NAME, never by a cast.</b> That Wave-2
    /// enum said it carried the proto's ordinals and gave <c>BecameInactive = 6</c> — 6 is <c>PICKER_OPENED</c>, and
    /// the proto's <c>BECAME_INACTIVE</c> is 7. Reported, and owner F has corrected it, so the two now agree
    /// numerically as well; the by-name map stays anyway, because the members of two enums in two files are free to
    /// drift again and announcing "I opened the picker" when we meant "I went inactive" is the kind of thing the
    /// service answers 422 to, silently.</para></summary>
    public enum PublishReason : byte
    {
        Unknown = 0, SpircHello = 1, SpircNotify = 2, NewDevice = 3,
        PlayerStateChanged = 4, VolumeChanged = 5, PickerOpened = 6, BecameInactive = 7,
        AliasChanged = 8, NewConnection = 9, PullPlayback = 10, AudioDriverInfoChanged = 11,
    }

    /// <summary>What the audio/video pump is telling us. Every one of these arrives stamped with the
    /// <see cref="State.LoadEpoch"/> it was started for; anything older is dropped (C4).</summary>
    public enum AudioSignal : byte
    {
        None = 0,
        /// <summary>First frame is out of the sink: the deck is audible. Carries the position it started at.</summary>
        Started,
        /// <summary>A position report from the pump's own 200 ms ticker.</summary>
        Position,
        /// <summary>The stream is refilling. The phase does NOT change — a buffering stream is the playing one.</summary>
        Buffering,
        /// <summary>Refilled.</summary>
        Buffered,
        /// <summary>A committed seek landed.</summary>
        Seeked,
        /// <summary>The source's duration became known (or changed on a variant switch).</summary>
        Duration,
        /// <summary>The load failed for this epoch. Carries a <see cref="Fault"/> in <see cref="Input.LongArg"/>.</summary>
        Failed,
        /// <summary>The sink is paused.</summary>
        Paused,
        /// <summary>The sink resumed.</summary>
        Resumed,
        /// <summary>The pump stopped and holds nothing.</summary>
        Stopped,
        /// <summary>The pump JOINED the prepared row — a gapless butt-join or a committed crossfade (D4). <c>Epoch</c> is
        /// the OUTGOING load's, <see cref="Input.Id"/> the prepared identity, <see cref="Input.LongArg"/> its position.
        /// The reducer advances WITHOUT a Load and hands the new epoch back through <see cref="Effects.Adopt"/>.</summary>
        HandedOff,
        /// <summary>This load's endgame window opened (the pump's <c>EndingSoonMs</c>: fade + 8 s) — prepare the next
        /// row now. Once per load.</summary>
        EndingSoon,
        /// <summary>The output device changed format under a graph that cannot render on it: reload the row at the
        /// current position, play intent kept (G-108).</summary>
        DeviceReload,
        /// <summary>The video host found no source for the row (the manifest resolve answered nothing): demote to audio.</summary>
        VideoUnavailable,
        /// <summary>#48 Mix: the playing row's own speed changed (a beatmatched B at its <c>speedB</c>, then each 0.005 step of its glide
        /// back to 1). <see cref="Input.LongArg"/> carries the factor (<see cref="BitConverter.DoubleToInt64Bits"/>); it rides the PUT as
        /// <c>playback_speed</c> and the playhead's extrapolation (<see cref="State.PlayRate"/>).</summary>
        MixSpeed,
        /// <summary>AI DJ talk-over (plan-dj §1.6): the track an intro or a welcome talks over started under it. The voice stays the current
        /// item to its end; the narration restrictions lift now (<see cref="State.TargetUnder"/>).</summary>
        TargetStarted,
    }

    /// <summary>Why the current playable is not playing. <see cref="Fault.None"/> is the ONLY value that lets the
    /// transport arm (ch 20 §7: <c>canTransport = Current != none &amp;&amp; Error == None</c>).</summary>
    /// <remarks><see cref="Unsupported"/> is the one DETERMINISTIC verdict: the bytes are a format no decoder in this build reads
    /// (a local file whose content names no decoder, or one its decoder refused). Opening the same file again can only fail the
    /// same way, so the bar offers no Retry for it.</remarks>
    public enum Fault : byte { None, Network, Unavailable, DrmRequired, DecodeFailed, RuntimeMissing, Unknown, Unsupported }

    /// <summary>THE auto-skip decision, pure: does a failed load step the deck onto the next playable row instead of
    /// parking it? Three things must all hold. The fault must be TERMINAL FOR THE ROW — the catalog has no playable
    /// file, refused the key for this file, or the bytes will not decode (<see cref="IsTerminal"/>) — and not a
    /// session-level one: <see cref="Fault.Network"/> means the next row would fail too, <see cref="Fault.RuntimeMissing"/>
    /// has its own door (the setup toast), and <see cref="Fault.Unknown"/> is nobody's verdict. The load must have been
    /// the deck's OWN move (<see cref="LoadOrigin.Advance"/> — a natural end, a hand-off gone wrong, a Next) and never a
    /// row the listener CHOSE (<see cref="LoadOrigin.Claim"/>: they clicked it, so it parks with Retry and says what is
    /// wrong). And the guard must hold: at most <see cref="MaxConsecutive"/> skips in a row before the deck parks
    /// anyway, so a context of dead rows cannot spin. Repeat-one never skips — the only next row is the dead one.</summary>
    public static class AutoSkip
    {
        /// <summary>Consecutive dead rows the deck steps past before it parks with the fault. The counter resets on the
        /// first audio that actually plays.</summary>
        public const int MaxConsecutive = 3;

        /// <summary>Is this fault about THE ROW, so the next row is worth trying?</summary>
        public static bool IsTerminal(Fault fault) => fault is Fault.Unavailable or Fault.DrmRequired or Fault.DecodeFailed or Fault.Unsupported;

        /// <inheritdoc cref="AutoSkip"/>
        public static bool Skips(Fault fault, LoadOrigin origin, bool repeatTrack, int consecutive)
            => IsTerminal(fault) && origin == LoadOrigin.Advance && !repeatTrack && consecutive < MaxConsecutive;
    }

    /// <summary>Where a RESUME (never a fresh <c>Play</c> — that one always starts where it was asked to) should
    /// actually start, given the position and duration already on the deck. PURE: no queue, no clock. The verdict
    /// names its own intent and stops there — <see cref="VerdictKind.StartNext"/> hands the CALLER the decision to
    /// go find that row (<c>Playback.Transitions.cs</c>'s <c>NaturalNext</c>), because a Wave-3 reducer file does not
    /// reach into Wave 1's queue for a lookup it can just as well be handed back.
    ///
    /// <para>Exists because the OLD rule was "resume at <c>PosMs</c>, whatever it is": right for a row the local pump
    /// tracked continuously, wrong for a MIRRORED row whose <c>PosMs</c> is a single cluster snapshot that can sit
    /// unfolded for hours (A2 stops <c>DoTick</c> from ratcheting it to the duration in the meantime, but a snapshot
    /// legitimately taken a second before the remote's own track ended is STILL "the end" once it is resumed) —
    /// reloading exactly there is the inaudible instant this whole plan exists to stop shipping
    /// (<c>docs/plans/wavee/explain-why-palyback-is-indexed-cat.md</c>, "what happened" #1-4).</para></summary>
    public readonly record struct ResumeStart(ResumeStart.VerdictKind Kind, int Ms)
    {
        /// <summary>The three shapes a resume can take.</summary>
        public enum VerdictKind : byte
        {
            /// <summary>Resume exactly at <see cref="ResumeStart.Ms"/>.</summary>
            StartAt,
            /// <summary>Close enough to the end that this row is effectively over: start the row
            /// <c>NaturalNext</c> names, or fall back to 0 on the same row when it names none.</summary>
            StartNext,
            /// <summary>Nothing to resume from (a non-positive position): start over, at 0.</summary>
            StartAtZero,
        }

        /// <summary>Within this much of a KNOWN duration, a resume means "start the next row" rather than reload an
        /// instant nobody will hear. Far tighter than an EPISODE's saved resume point gets (THE completion rule,
        /// <see cref="Episode.Rules.Completed"/>: 30 s or the last 2 % start over, <see cref="EpisodeProgress.ResumeFromMs"/>):
        /// a resume PRESS is the listener acting now, on whatever the deck shows now, not a stale point picked up later.</summary>
        public const int ResumeEndEpsilonMs = 1_500;

        static readonly ResumeStart Next = new(VerdictKind.StartNext, 0);
        static readonly ResumeStart Zero = new(VerdictKind.StartAtZero, 0);

        /// <summary>The verdict for a position/duration pair. <paramref name="durationMs"/> ≤ 0 (unknown) can never
        /// be judged "near the end", so it always resumes exactly at <paramref name="posMs"/> (clamped to 0).</summary>
        public static ResumeStart For(int posMs, int durationMs)
        {
            if (posMs <= 0) return Zero;
            if (durationMs > 0 && posMs >= durationMs - ResumeEndEpsilonMs) return Next;
            return new ResumeStart(VerdictKind.StartAt, posMs);
        }
    }

    /// <summary>Where a committed SEEK actually lands — the one clamp <see cref="DoSeek"/> and a controller's
    /// <c>SeekTo</c> (folded through the very same <see cref="DoSeek"/>) both run through, so a drag and a remote
    /// command agree (<c>PlaybackStepTests.A_controllers_seek_goes_through_the_same_clamp_as_a_local_one</c>). PURE:
    /// two numbers in, one out.</summary>
    public static class SeekTarget
    {
        /// <summary>How far before the very end a seek is still allowed to land. The same reasoning as
        /// <c>Video.HostRules.StartClampGuardMs</c> from the other host, sized for audio's much shorter open: a seek
        /// that lands EXACTLY at the duration hands the pump the identical inaudible instant a stale mirror used to
        /// (A2) — except this time it is the LOCAL listener asking for it. The guard lands it a moment earlier
        /// instead, where the natural end can still fire on its own once playback actually gets there.</summary>
        public const int TailGuardMs = 750;

        /// <summary>Clamp a requested position into <c>[0, durationMs - TailGuardMs]</c> (never past 0 either way).
        /// An unknown duration (≤ 0) clamps only the lower bound — there is no upper one to reserve a tail against.</summary>
        public static int Clamp(int requestedMs, int durationMs)
        {
            int ms = requestedMs < 0 ? 0 : requestedMs;
            if (durationMs <= 0) return ms;
            int cap = durationMs > TailGuardMs ? durationMs - TailGuardMs : 0;
            return ms > cap ? cap : ms;
        }
    }

    /// <summary>A recoverable interruption affecting the active stream. Deliberately coarse: byte-range and retry
    /// detail stay in diagnostics while playback surfaces only what the chrome can say — ch 20 W10's "Reconnecting"
    /// band and the top-edge sweep read exactly this.</summary>
    public enum RecoveryKind : byte { None, Network }

    /// <summary>Why the host is being told to stop. Carried on the effect rather than inferred, so a log line and a
    /// diagnostics row can say which of the four very different stops this was.</summary>
    public enum StopReason : byte { None, EndOfQueue, LostOwnership, Released, Failed }

    /// <summary>The kind of playable the app's ONE current media is, and therefore which host runs it. Ported from
    /// 0.2.9's <c>MediaSwitchLogic.PlayableKind</c>: a video track is a video wherever it came from, so
    /// <see cref="Video"/> wins over <see cref="LocalFile"/>.</summary>
    public enum PlayableKind : byte { Audio, Video, LocalFile }

    /// <summary>The largest volume the Connect wire carries. Our own <see cref="State.Volume"/> is 0..1; this is the
    /// scale the cluster and the PUT body speak.</summary>
    public const int MaxWireVolume = 65535;

    // ── 2. the live timeline (ch 20 §9) ─────────────────────────────────────────────────────────────────────────────

    /// <summary>The engine-authoritative shape of a LIVE broadcast's timeline: whether it is live at all, the seekable
    /// (DVR) window it exposes, where the live edge is, and where the playhead sits inside it. Ported verbatim from
    /// <c>_old/Wavee.Core/Playback/Playback.cs</c>.
    ///
    /// <para><b>Why one value and not four loose numbers.</b> "Live" is not one fact but four that must agree — a
    /// channel with a 4-hour DVR window and a station with no rewind are both live, and the difference decides whether
    /// the rail scrubs or breathes. Publishing them together means the bar can never render a half-updated mix (a
    /// window from the previous variant against this one's edge), which is exactly what a set of independent signals
    /// produces at a variant switch.</para>
    ///
    /// <para><b>Not inferred.</b> Every field is what the media pipeline STATED. A zero duration is not evidence of
    /// live-ness (it is also what "unknown length" looks like), and a finite duration is not evidence against it
    /// (Media Foundation reports a sliding DVR window as a finite number — the defect this type exists to end).</para>
    /// </summary>
    /// <param name="IsLive">Is this a broadcast with a moving live edge?</param>
    /// <param name="SeekableStartMs">The earliest position the source will accept, in ms.</param>
    /// <param name="SeekableEndMs">The latest position the source will accept, in ms (the DVR window's right end).</param>
    /// <param name="LiveEdgeMs">Where "now" is on the broadcast's own clock, in ms.</param>
    /// <param name="PositionMs">Where the playhead sits, in ms, on the same clock.</param>
    /// <param name="IsAtLiveEdge">Is the playhead riding the edge as the SOURCE judges it? NOT the decided state —
    /// that is <see cref="LiveEdgeState"/>, and every surface must read that one instead.</param>
    public readonly record struct LiveWindow(
        bool IsLive,
        long SeekableStartMs,
        long SeekableEndMs,
        long LiveEdgeMs,
        long PositionMs,
        bool IsAtLiveEdge)
    {
        /// <summary>The narrowest DVR window worth offering a rail for. Below this a scrub is a worse affordance than
        /// no scrub at all: the thumb would cover seconds per pixel and the window would slide out from under the
        /// gesture.</summary>
        public const long MinWindowMs = 30_000;

        /// <summary>Does this broadcast expose a REWINDABLE window (≥ <see cref="MinWindowMs"/>)? This — not
        /// <see cref="IsLive"/> — decides whether the seek bar is a DVR rail or a breathing line, and it is the whole
        /// of "can seek" while live (ch 20 §0 item 11: "live is a different rail, not a track with a weird
        /// duration").</summary>
        public bool HasWindow => SeekableEndMs - SeekableStartMs >= MinWindowMs;

        /// <summary>How far behind the live edge the playhead is, in ms (never negative).</summary>
        public long BehindMs => Math.Max(0, LiveEdgeMs - PositionMs);

        /// <summary>The window's span in ms (0 when there is none).</summary>
        public long WindowMs => Math.Max(0, SeekableEndMs - SeekableStartMs);

        /// <summary>"Not a live broadcast" — the honest default for every non-live playable.</summary>
        public static LiveWindow None => default;
    }

    /// <summary>
    /// The one fact every live surface asks — <b>am I at the live edge, or am I behind it?</b> — decided ONCE, with
    /// hysteresis, instead of re-derived from a raw threshold at each of the three places that need it. Ported
    /// verbatim from <c>_old/Wavee/Backend/Playback/LiveEdgeState.cs</c>; the memory rule
    /// <c>derived-facts-live-on-the-model</c> is why the UI may never recompute it.
    ///
    /// <para><b>Why a state machine and not a comparison.</b> A live playable does not sit ON the edge; it sits a few
    /// seconds inside it, and that distance BREATHES. The window is republished several times a second, the edge
    /// advances in bursts as segments land, and a healthy HLS playhead rides 5-8 s behind the window's end. A plain
    /// <c>behind &gt; threshold</c> comparison therefore flips on almost every report: the observed defect was the
    /// player bar's right slot FLICKERING between the LIVE mark and "GO LIVE −0:06" a few times a second, dragging the
    /// whole seek row's layout with it (parity item 66).</para>
    ///
    /// <para><b>The three rules</b>, asymmetric on purpose — the cost of the two mistakes is not the same. AT EDGE
    /// while <see cref="EnterBehindMs"/> or less behind; BEHIND only after <see cref="ConfirmReports"/> CONSECUTIVE
    /// reports past that line; back AT EDGE at <see cref="ReturnToEdgeMs"/> or less. Between the two lines the state
    /// HOLDS.</para>
    /// </summary>
    /// <param name="IsBehind">The decided state: true = BEHIND the edge (offer the way back), false = AT the edge.</param>
    /// <param name="PendingReports">How many consecutive reports have already been seen past
    /// <see cref="EnterBehindMs"/> while still AT EDGE. Zero in every settled state.</param>
    public readonly record struct LiveEdgeState(bool IsBehind, int PendingReports)
    {
        /// <summary>Past this much behind the edge, a playable is a CANDIDATE for BEHIND (confirmed by the next
        /// report). Wide enough that a healthy ride — 5-8 s inside the window's end — never crosses it.</summary>
        public const long EnterBehindMs = 15_000L;

        /// <summary>At or under this much behind, a BEHIND playable is back AT the edge. Strictly below
        /// <see cref="EnterBehindMs"/>: the gap between the two IS the hysteresis.</summary>
        public const long ReturnToEdgeMs = 5_000L;

        /// <summary>How many CONSECUTIVE reports past <see cref="EnterBehindMs"/> confirm the fall back. One report
        /// can be a window that jumped forward on a segment boundary; two in a row is a playhead.</summary>
        public const int ConfirmReports = 2;

        /// <summary>The settled AT-EDGE state — the honest start for every playable, and where GO LIVE puts the
        /// machine outright (the user asked to be at the edge; the next window report must not be able to answer
        /// "still behind" from a position the seek has already left — parity item 67).</summary>
        public static LiveEdgeState AtEdge => default;

        /// <summary>The settled BEHIND state.</summary>
        public static LiveEdgeState Behind => new(true, 0);

        /// <summary>Fold one window report into the state.</summary>
        /// <param name="previous">The state the last report left behind.</param>
        /// <param name="behindMs">How far behind the live edge the playhead is now, in ms (never negative).</param>
        /// <param name="hasWindow">Is there a REWINDABLE window to be behind IN? A station with nothing to rewind can
        /// never be behind, so it settles AT EDGE unconditionally, and so does every non-live playable.</param>
        public static LiveEdgeState Next(LiveEdgeState previous, long behindMs, bool hasWindow)
        {
            // Nothing to be behind IN: AT EDGE, and the counter resets, so a variant switch can never carry a
            // half-confirmed fall into the next playable.
            if (!hasWindow) return AtEdge;

            // Already behind: leave only at the LOWER line. Between the two lines the state holds.
            if (previous.IsBehind) return behindMs <= ReturnToEdgeMs ? AtEdge : Behind;

            // At the edge: anything inside the wide line is ordinary breathing, and it CLEARS the counter — the rule
            // is CONSECUTIVE reports, so one report back inside means the fall did not happen.
            if (behindMs <= EnterBehindMs) return AtEdge;

            int pending = previous.PendingReports + 1;
            return pending >= ConfirmReports ? Behind : new LiveEdgeState(false, pending);
        }
    }

    /// <summary>
    /// The DVR rail's arithmetic — the pure map between a live broadcast's SEEKABLE WINDOW and the 0..1 fraction a
    /// seek bar draws and drags. Ported verbatim from <c>_old/Wavee/Backend/Playback/LiveRail.cs</c>.
    ///
    /// <para><b>Why this is not the ordinary <c>position / duration</c>.</b> An ordinary track's rail is anchored at
    /// zero and scaled by a fixed length. A live broadcast has neither: the window's LEFT end is a wall-clock position
    /// that keeps moving forward, and its right end is the live edge, also moving. Scrubbing such a source with the
    /// position/duration formula puts the thumb where nothing means anything and commits seeks the source refuses. The
    /// rail therefore maps the WINDOW, and the window alone.</para>
    /// </summary>
    public static class LiveRail
    {
        /// <summary>Where the playhead sits inside the seekable window, as a 0..1 fraction (0 = the window's oldest
        /// position, 1 = the live edge). Clamped at both ends, and honest about the degenerate case: a window with no
        /// width answers 1 — a station with nothing to rewind IS at the live edge, and answering 0 would draw an empty
        /// rail under audio that is playing. A playhead a slid window has left behind answers 0, never a negative
        /// fraction.</summary>
        public static double Frac(long startMs, long endMs, long positionMs)
        {
            long span = endMs - startMs;
            if (span <= 0) return 1.0;
            double f = (double)(positionMs - startMs) / span;
            return f <= 0 ? 0.0 : f >= 1 ? 1.0 : f;
        }

        /// <summary>The fraction the DVR rail actually DRAWS — <see cref="Frac"/> with the live edge snapped.
        ///
        /// <para><b>Why the draw differs from the measurement.</b> At the edge, <see cref="Frac"/> answers a number
        /// honest about milliseconds and dishonest about MEANING: a healthy playhead rides a few seconds inside a
        /// window whose two ends are both moving, so it answers ~0.88 on a 50-second window and a DIFFERENT ~0.88 on
        /// every one of the four window reports a second. Drawn literally, that is a rail never full under a stream
        /// that IS live, and a fill sliding under a playhead that is not moving. Once <see cref="LiveEdgeState"/> has
        /// decided the playable is AT the edge, the rail says so: full fill, thumb on the live tick, and — because the
        /// answer no longer depends on two moving ends — dead still between reports.</para></summary>
        /// <param name="isBehind">The DECIDED edge state (<see cref="LiveEdgeState.IsBehind"/>), never a raw
        /// comparison.</param>
        public static double DisplayFrac(long startMs, long endMs, long positionMs, bool isBehind)
            => isBehind ? Frac(startMs, endMs, positionMs) : 1.0;

        /// <summary>The position a rail fraction commits to, in ms on the broadcast's own clock — the inverse of
        /// <see cref="Frac"/>. Clamped INTO the window at both ends, because a seek even a millisecond outside it is a
        /// request the source rejects (and, at the right end, one that can wedge a live session against a moving
        /// edge). A zero-width window commits to its own single position, which makes "scrub a station with no DVR" a
        /// no-op rather than an error.</summary>
        public static long Seek(long startMs, long endMs, double frac)
        {
            if (endMs <= startMs) return startMs;
            double f = double.IsNaN(frac) ? 0 : frac <= 0 ? 0 : frac >= 1 ? 1 : frac;
            long span = endMs - startMs;
            return startMs + (long)Math.Round(f * span);
        }

        /// <summary><see cref="Frac"/> against a whole <see cref="LiveWindow"/> (its own start/end/position).</summary>
        public static double Frac(in LiveWindow w) => Frac(w.SeekableStartMs, w.SeekableEndMs, w.PositionMs);

        /// <summary><see cref="Seek"/> against a whole <see cref="LiveWindow"/>.</summary>
        public static long Seek(in LiveWindow w, double frac) => Seek(w.SeekableStartMs, w.SeekableEndMs, frac);
    }

    /// <summary>Clock formatting for the transport's time labels — the ONE place a millisecond count becomes the
    /// <c>m:ss</c> / <c>h:mm:ss</c> string the player bar, the immersive stage, the queue and the deck all read.
    /// Ported verbatim from <c>_old/Wavee/Backend/Playback/TimeFormat.cs</c>.
    ///
    /// <para>The hours rung is the case that needed pinning: a live broadcast's elapsed-since-tune-in crosses 59:59 on
    /// any stream left running, and an <c>m:ss</c>-only formatter answered "73:04" for it. Hours are never wrapped —
    /// a 100-hour stream reads as 100 hours (parity item 64).</para>
    ///
    /// <para>Digits are written by hand rather than through a composite format string: these labels are rebuilt every
    /// second on the position tick, and the transport is the one surface where a per-tick boxed <c>long</c> and a
    /// culture lookup would be paid forever. The separator is the invariant colon.</para></summary>
    public static class TimeFormat
    {
        /// <summary>One hour, in ms — the rung where the label grows an hours field.</summary>
        public const long HourMs = 3_600_000L;

        /// <summary>A duration as a transport clock: <c>m:ss</c> below one hour, <c>h:mm:ss</c> at or above it (the
        /// minutes field takes a leading zero only once hours are present, which is what makes 1:05:07 read as an hour
        /// and not as "one minute five"). Negative input clamps to 0 — a clock never counts backwards.</summary>
        public static string Clock(long ms)
        {
            if (ms < 0L) ms = 0L;
            long totalSeconds = ms / 1000L;
            long s = totalSeconds % 60L;
            long totalMinutes = totalSeconds / 60L;
            if (ms < HourMs)
                return totalMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Two(s);
            long m = totalMinutes % 60L;
            long h = totalMinutes / 60L;
            return h.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Two(m) + ":" + Two(s);
        }

        static string Two(long v) => v < 10L
            ? "0" + v.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : v.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    // ── 3. the SMTC timeline coalescer (ch 14 §9, +67) ──────────────────────────────────────────────────────────────

    /// <summary>
    /// The newest-wins latch behind the OS bridges' position feed: it collapses a BURST of position ticks into exactly
    /// ONE <c>UpdateTimeline</c> push. Ported verbatim from <c>_old/Wavee/App/SmtcTimelineCoalescer.cs</c> (67 lines),
    /// re-homed here because it is a pure playback rule and ch 14 §9 asks for exactly that.
    ///
    /// <para><b>Why.</b> Every <c>UpdateTimeline</c> is a WinRT activation plus property puts plus a CROSS-PROCESS COM
    /// RPC to the shell (~1 ms). One per second is free; one per queued tick is not. The bridges are fed from
    /// UI-thread posts, so any frame that drains a BACKLOG of position ticks (each carrying a different whole second,
    /// so the steady-state per-second dedupe never fires) used to pay that RPC once per queued tick, synchronously, on
    /// the UI thread — the <c>frame.slow</c> signature. This turns N ticks in one drain into N field writes plus one
    /// deferred flush (ch 14 non-negotiable 2).</para>
    ///
    /// <para><b>Two coalescers, not one shared instance</b> (ch 14 §9): SMTC and the taskbar each own a FIELD of this
    /// type. They bail out on different conditions, and one shared latch would let one bridge consume the other's
    /// flush — leaving that surface frozen with no error anywhere.</para>
    ///
    /// <para><b>Cost.</b> A POD struct with four fields — no allocation on the per-tick path, and none on the flush
    /// path either. Dependency-free (<c>System</c> only) so the rule is unit-testable without a media session.</para>
    /// </summary>
    public struct SmtcTimelineCoalescer
    {
        long _pendingMs;   // newest position latched since the last flush
        long _lastSec;     // last whole second actually pushed to the OS (the steady-state dedupe)
        bool _hasLast;     // has _lastSec ever been written? (default(struct) must not dedupe against second 0)
        bool _flushQueued; // a flush is scheduled and not yet consumed

        /// <summary>Record a position tick. NEWEST WINS — an unconsumed pending value is simply overwritten, so a
        /// burst of N ticks costs N field writes and no OS call. Returns true IFF the caller must SCHEDULE a flush (no
        /// flush is outstanding); every subsequent tick of the same burst returns false, which is what makes the burst
        /// cost exactly one <c>UpdateTimeline</c>.</summary>
        public bool Push(long positionMs)
        {
            _pendingMs = positionMs;
            if (_flushQueued) return false;
            _flushQueued = true;
            return true;
        }

        /// <summary>Consume the latch — ALWAYS clears the scheduled-flush bit (ch 14 non-negotiable 3), so a caller
        /// that bails out (a disposed bridge, no session, a zero duration) cannot wedge the latch armed forever.
        /// Returns true, with the clamped position, IFF the OS timeline actually has to be pushed: a non-positive
        /// duration and a whole-second value equal to the last pushed one are both dropped here.</summary>
        public bool TryTake(long durationMs, out long positionMs)
        {
            _flushQueued = false;
            positionMs = 0;
            if (durationMs <= 0) return false;
            long pos = Math.Clamp(_pendingMs, 0, durationMs);
            long sec = pos / 1000;
            if (_hasLast && sec == _lastSec) return false;
            _hasLast = true;
            _lastSec = sec;
            positionMs = pos;
            return true;
        }
    }

    // ── 4. the pure host gates live in Playback.Transitions.cs §11 ──────────────────────────────────────────────────────

    // ── 5. the ownership fold, with the fence (C5) ──────────────────────────────────────────────────────────────────
    //
    // WHO OWNS PLAYBACK RIGHT NOW: this device (Us), another Connect device (Foreign), or nobody. Ported from
    // `_old/Wavee/Backend/PlaybackOwnership.cs`, which exists because 0.2.9 had TWO authorities that disagreed — a
    // sticky `_ownsActivePlayback` demoted only on an active-id TRANSITION, and a raw cluster `ActiveDeviceId` plus a
    // 5 s wall-clock "pending" window — plus several is_active writers that asked neither. Every Connect incident of
    // 2026-09-11 (the stray-reload loop, transfer-to-self playing here while the bar said "Playing on iPhone", the
    // PLAY glyph over audible playback, the launch slot steal) was the two of them answering differently.
    //
    // ORDERING. Only SERVER timestamps are ever compared with each other. A local claim cannot be ordered against a
    // cluster push by clocks (the claim is ours, the push is the server's, and a push the server built while our PUT
    // was still in flight carries a server time AFTER our claim yet knows nothing of it). So a claim is judged by the
    // server's own answer to it: the put-state RESPONSE is a Cluster, and its server_timestamp_ms becomes the FENCE.
    // Pushes older than the fence cannot revoke; a push newer than the fence naming another device is a real takeover.
    // The 5 s protection window bounds only the case where that response never arrives.
    //
    // WHAT CHANGED FROM 0.2.9: device ids are `ulong` FNV hashes, not strings. The fold only ever compares identity,
    // and a CORE file may not allocate, resolve an interner or walk a string per dealer push (P8/P9). The host hashes
    // once on the way in (`Playback.DeviceHash`), and the memory rule `connect-ownership-single-authority` is
    // preserved exactly: routing reads THIS verdict, never a raw cluster id.

    /// <summary>One cluster as the ownership fold sees it — the pure half of a <c>Spotify.Decode.ClusterDelta</c>,
    /// with its active-device id already reduced to an identity hash by the host.</summary>
    /// <param name="Origin">A dealer PUSH, or the RESPONSE to one of our put-states.</param>
    /// <param name="PutMsgId">The put-state message id this cluster answers (0 for a push).</param>
    /// <param name="ActiveDevice">The hash of the cluster's active device id; 0 = the cluster names nobody.</param>
    /// <param name="ServerTs">`server_timestamp_ms` — the ONLY clock the fold orders frames by.</param>
    /// <param name="UpdateReason">The push's own reason ordinal, carried for diagnostics.</param>
    /// <param name="ActiveStartedPlayingAt">The active device's started-playing stamp (the newest-starter rule).</param>
    public readonly record struct ClusterFrame(
        ClusterOrigin Origin,
        uint PutMsgId,
        ulong ActiveDevice,
        long ServerTs,
        int UpdateReason = 0,
        long ActiveStartedPlayingAt = 0,
        ulong AckId = 0);

    /// <summary>The whole ownership state, folded into <see cref="State.Own"/>. <see cref="Device"/> is the foreign
    /// owner (Foreign) or the device that just left (Nobody/FromForeign). <see cref="ClaimMsgId"/> is the first
    /// is_active put-state sent for the current claim (0 = not sent yet). <see cref="Fence"/> is the server time at
    /// which the server acknowledged our claim.</summary>
    public struct OwnerState
    {
        public Owner Kind;
        public ulong Device;
        public ClaimPhase Claim;
        public NobodyCause Cause;
        public long ClaimId;
        public uint ClaimMsgId;
        public long ClaimStartedAtMs;
        /// <summary>Frame-clock ms at which the protection window expires. 0 = no window.</summary>
        public long ProtectUntilMs;
        /// <summary>The server time at which the server acknowledged our claim — C5's FENCE.</summary>
        public long Fence;
        /// <summary>The newest server time folded so far — the stale guard (F0).</summary>
        public long LastServerTs;
        /// <summary>A foreign device seen DURING protection; decided at the verdict or at expiry (P2).</summary>
        public ulong LastSeenActive;
        public long LastSeenServerTs;

        public static OwnerState Initial => new() { Kind = Owner.Nobody, Cause = NobodyCause.Launch };
    }

    /// <summary>The fold. Every rule is a pure function of (state, frame, our identity) — no clock, no I/O, no
    /// logging, no string. <see cref="Fold"/> is 0.2.9's <c>PlaybackOwnership.OnCluster</c>, row for row.</summary>
    public static class Ownership
    {
        /// <summary>How long a claim waits for the server's verdict (its put-state response) before deciding on what
        /// it has seen. Bounds a LOST response only; the normal verdict arrives in one round trip.</summary>
        public const long ClaimProtectMs = 5000;

        /// <summary>THE cluster fold — rows F0-F6 (not ours), P1-P4 (claim pending), A1-A3 (claim settled). Mutates
        /// <paramref name="s"/> in place and answers what the SHELL must do.</summary>
        /// <param name="s">The ownership state, folded in place.</param>
        /// <param name="f">The cluster.</param>
        /// <param name="us">Our own device-id hash.</param>
        public static OwnerFx Fold(ref OwnerState s, in ClusterFrame f, ulong us)
        {
            bool isVerdict = s.Kind == Owner.Us && s.Claim == ClaimPhase.Protected
                             && f.Origin == ClusterOrigin.PutResponse
                             && s.ClaimMsgId != 0 && f.PutMsgId >= s.ClaimMsgId;

            // F0 — the ONE stale guard. A slow PUT's response can land after a newer push; folding it would regress
            // the active id. Frames without a server time are never dropped (nothing to order them by).
            if (f.ServerTs > 0 && f.ServerTs < s.LastServerTs)
            {
                // …except that the answer to our CLAIM still ends the wait: it was overtaken by a newer push, which
                // P2 recorded, so THAT push is the truth now. Dropping the verdict instead would sit Protected (and
                // audible) until expiry.
                if (!isVerdict) return OwnerFx.DropFrame;
                if (s.LastSeenActive != 0)
                {
                    ToForeign(ref s, s.LastSeenActive);
                    return OwnerFx.DropFrame | OwnerFx.StopHost | OwnerFx.EmitBecameInactive;
                }
                s.Claim = ClaimPhase.Unadopted;
                s.Fence = s.LastServerTs;
                ClearSeen(ref s);
                return OwnerFx.DropFrame;
            }

            if (f.ServerTs > s.LastServerTs) s.LastServerTs = f.ServerTs;
            ulong active = f.ActiveDevice;
            bool namesUs = active != 0 && active == us;
            bool namesForeign = active != 0 && !namesUs;

            switch (s.Kind)
            {
                case Owner.Nobody:
                    if (namesForeign) { ToForeign(ref s, active); return OwnerFx.StopHost; }            // F3
                    if (namesUs) { s.Cause = NobodyCause.StaleSelf; return OwnerFx.None; }              // F2
                    return OwnerFx.None;                                                                // F1

                case Owner.Foreign:
                    if (namesForeign) { ToForeign(ref s, active); return OwnerFx.StopHost; }            // F4, level-triggered
                    if (namesUs) { ToNobody(ref s, NobodyCause.StaleSelf, 0); return OwnerFx.None; }    // F6
                    ToNobody(ref s, NobodyCause.FromForeign, s.Device);                                 // F5
                    return OwnerFx.None;
            }

            // ── Us ──
            if (s.Claim == ClaimPhase.Protected)
            {
                if (namesUs)                                                                            // P1
                {
                    long fence = f.ServerTs > 0 ? f.ServerTs : s.LastServerTs;
                    s.Claim = ClaimPhase.Adopted;
                    s.Fence = fence;
                    // A push that arrived DURING protection and named another device with a server time past the
                    // fence was a real takeover racing our claim: honour it now rather than waiting for its next
                    // heartbeat.
                    if (s.LastSeenActive != 0 && s.LastSeenServerTs > fence)
                    {
                        ToForeign(ref s, s.LastSeenActive);
                        return OwnerFx.StopHost | OwnerFx.EmitBecameInactive;
                    }
                    ClearSeen(ref s);
                    return OwnerFx.None;
                }
                if (isVerdict && namesForeign)                                                          // P3
                {
                    ToForeign(ref s, active);
                    return OwnerFx.StopHost | OwnerFx.EmitBecameInactive | OwnerFx.ClaimRejected;
                }
                if (isVerdict)                                                                          // P4
                {
                    s.Claim = ClaimPhase.Unadopted;
                    s.Fence = Math.Max(f.ServerTs, s.LastServerTs);
                    ClearSeen(ref s);
                    return OwnerFx.None;
                }
                // P2 — a push (or the answer to a put sent BEFORE the claim) naming someone else may predate our
                // claim: remember it, decide at the verdict or at expiry.
                s.LastSeenActive = active;
                s.LastSeenServerTs = f.ServerTs;
                return OwnerFx.None;
            }

            // ── Adopted / Unadopted ──
            if (namesUs)                                                                                // A1
            {
                s.Claim = ClaimPhase.Adopted;
                if (f.ServerTs > s.Fence) s.Fence = f.ServerTs;
                return OwnerFx.None;
            }
            if (namesForeign && (f.ServerTs == 0 || f.ServerTs > s.Fence))                              // A2
            {
                ToForeign(ref s, active);
                return OwnerFx.StopHost | OwnerFx.EmitBecameInactive;
            }
            if (active == 0 && s.Claim == ClaimPhase.Adopted && f.ServerTs >= s.Fence)                  // A3
            {
                s.Claim = ClaimPhase.Unadopted;
                return OwnerFx.None;
            }
            return OwnerFx.None;
        }

        /// <summary>A claim: an explicit local play/resume, a transfer-to-self fallback, or an inbound command
        /// addressed to us.</summary>
        /// <param name="acknowledged">A publisher is attached that will send the claim and fold its response. Without
        /// one (unit tests, <c>--fake</c>) there is no verdict to wait for and the claim is Unadopted at once.</param>
        /// <param name="nowMs">The frame-clock stamp the protection window is measured from (never a clock read).</param>
        public static OwnerFx Claim(ref OwnerState s, ClaimCause c, long id, long startedAtMs, long nowMs, bool acknowledged)
        {
            if (s.Kind == Owner.Us)
            {
                // Already ours: keep the phase. A NEW playback (not a resume/skip) restamps started_at, which is what
                // the server's newest-starter rule compares across devices.
                bool restamp = c is ClaimCause.UserPlay or ClaimCause.InboundPlay or ClaimCause.InboundTransfer;
                if (restamp) { s.ClaimId = id; s.ClaimStartedAtMs = startedAtMs; }
                return OwnerFx.None;
            }
            long fence = acknowledged ? 0 : s.LastServerTs;
            s.Kind = Owner.Us;
            s.Device = 0;
            s.Claim = acknowledged ? ClaimPhase.Protected : ClaimPhase.Unadopted;
            s.Cause = NobodyCause.Launch;
            s.ClaimId = id;
            s.ClaimMsgId = 0;
            s.ClaimStartedAtMs = startedAtMs;
            s.ProtectUntilMs = acknowledged ? nowMs + ClaimProtectMs : 0;
            s.Fence = fence;
            ClearSeen(ref s);
            return OwnerFx.None;
        }

        /// <summary>Binds the claim to the first is_active put-state sent after it — its response is the verdict.</summary>
        public static void PutSent(ref OwnerState s, uint msgId, bool isActive)
        {
            if (s.Kind == Owner.Us && s.Claim == ClaimPhase.Protected && s.ClaimMsgId == 0 && isActive)
                s.ClaimMsgId = msgId;
        }

        /// <summary>The claim's put-state failed: no verdict will come. Keep playing, Unadopted; the next announce
        /// re-asserts is_active.</summary>
        public static OwnerFx PutFailed(ref OwnerState s, uint msgId)
        {
            if (s.Kind != Owner.Us || s.Claim != ClaimPhase.Protected || s.ClaimMsgId == 0 || msgId != s.ClaimMsgId)
                return OwnerFx.None;
            s.Claim = ClaimPhase.Unadopted;
            s.Fence = s.LastServerTs;
            ClearSeen(ref s);
            return OwnerFx.None;
        }

        /// <summary>Protection expiry (the verdict never arrived): decide on what was seen meanwhile.</summary>
        /// <param name="nowMs">The frame-clock stamp carried by the tick.</param>
        public static OwnerFx Tick(ref OwnerState s, long nowMs)
        {
            if (s.Kind != Owner.Us || s.Claim != ClaimPhase.Protected || nowMs < s.ProtectUntilMs) return OwnerFx.None;
            if (s.LastSeenActive != 0)
            {
                ToForeign(ref s, s.LastSeenActive);
                return OwnerFx.StopHost | OwnerFx.EmitBecameInactive | OwnerFx.ClaimRejected;
            }
            s.Claim = ClaimPhase.Unadopted;
            s.Fence = s.LastServerTs;
            return OwnerFx.None;
        }

        /// <summary>We give playback up. PAUSE NEVER RELEASES — ownership is not audibility.</summary>
        public static OwnerFx Release(ref OwnerState s, ReleaseCause c)
        {
            if (s.Kind != Owner.Us) return OwnerFx.None;
            ToNobody(ref s, NobodyCause.FromUs, 0);
            return c is ReleaseCause.TransferAway or ReleaseCause.Logout
                ? OwnerFx.StopHost | OwnerFx.EmitBecameInactive | OwnerFx.PublishInactive
                : OwnerFx.PublishInactive;
        }

        /// <summary>Local unless another device owns playback (then every transport verb forwards to it). THE routing
        /// authority — nothing anywhere may route off a raw cluster id.</summary>
        public static bool RoutesLocal(in OwnerState s) => s.Kind != Owner.Foreign;

        /// <summary>The wire's is_active — its ONE writer.</summary>
        public static bool IsActiveOnWire(in OwnerState s) => s.Kind == Owner.Us;

        /// <summary>May the host load media for <paramref name="origin"/>? Foreign: never. Nobody: only a PAUSED
        /// restore (launch recovery seeds without claiming). Us: always.</summary>
        public static bool AllowsLoad(in OwnerState s, LoadOrigin origin, bool paused) => s.Kind switch
        {
            Owner.Us => true,
            Owner.Nobody => origin == LoadOrigin.Restore && paused,
            _ => false,
        };

        /// <summary>Does now-playing show the LOCAL session (vs the cluster's mirrored row)? A departed foreign
        /// device's snapshot stays on screen (paused) until the user acts — no flip to a stale local session on a
        /// phone flap.</summary>
        public static bool ShowsLocalNowPlaying(in OwnerState s, bool hasLocalSession) => s.Kind switch
        {
            Owner.Us => true,
            Owner.Nobody => s.Cause != NobodyCause.FromForeign && hasLocalSession,
            _ => false,
        };

        static void ToForeign(ref OwnerState s, ulong device)
        {
            s.Kind = Owner.Foreign;
            s.Device = device;
            s.Claim = ClaimPhase.None;
            s.ClaimMsgId = 0;
            s.ClaimStartedAtMs = 0;
            s.ProtectUntilMs = 0;
            s.Fence = 0;
            ClearSeen(ref s);
        }

        static void ToNobody(ref OwnerState s, NobodyCause cause, ulong departed)
        {
            s.Kind = Owner.Nobody;
            s.Device = departed;
            s.Claim = ClaimPhase.None;
            s.Cause = cause;
            s.ClaimMsgId = 0;
            s.ClaimStartedAtMs = 0;
            s.ProtectUntilMs = 0;
            s.Fence = 0;
            ClearSeen(ref s);
        }

        static void ClearSeen(ref OwnerState s) { s.LastSeenActive = 0; s.LastSeenServerTs = 0; }
    }

    // ── 6. the state ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The two Connect video signals as bits: what a player state offers in <c>signals</c> (field 33) or lists in
    /// <c>disallow_signals</c> (field 29) with a non-empty reason.</summary>
    [Flags]
    public enum VideoSignals : byte { None = 0, SwitchToVideo = 1, SwitchToAudio = 2 }

    /// <summary>THE video facts of the row on the deck, one value for both sides of Connect. While the deck routes locally it
    /// is the catalogue's verdict (<see cref="DoVideoFacts"/>: the Video group's known bit, the has-video flag, the row's
    /// <c>Track.ManifestGidId</c>); while a foreign device owns playback it is that owner's offer as its cluster states it
    /// (<see cref="MirrorRemote"/>). Reset when another row goes on the deck (<see cref="PutOnDeck"/>), kept across a host
    /// switch of the same row.</summary>
    /// <param name="Known">Has anyone ruled on this row's video at all? Unknown is not "no video": a fold keeps what it has.</param>
    /// <param name="HasVideo">The row carries a music video (the catalogue's association or the user's own mp4).</param>
    /// <param name="ManifestId">The video's manifest id (32 hex, interned), or empty — what the offer's <c>associated_video_id</c> names.</param>
    /// <param name="Offered">The foreign owner's <c>signals</c> (None while local: the local offer is derived).</param>
    /// <param name="Disallowed">The foreign owner's <c>disallow_signals</c> (None while local).</param>
    public readonly record struct RowVideo(bool Known, bool HasVideo, StringId ManifestId, VideoSignals Offered, VideoSignals Disallowed);

    /// <summary>What the remote's cluster said is playing THERE — the mirror the bar paints while another device owns
    /// playback, decoded to typed fields by the host so the core never touches a <see cref="TextRef"/>.</summary>
    /// <param name="HasTrack">Did the cluster name a current track at all?</param>
    /// <param name="Track">Its identity (<c>default</c> when the uri is not one we can pack).</param>
    /// <param name="IsPlaying">The remote's own is_playing.</param>
    /// <param name="IsPaused">The remote's own is_paused.</param>
    /// <param name="IsBuffering">The remote's own is_buffering.</param>
    /// <param name="PositionAsOfMs">Its position at <paramref name="TimestampMs"/>.</param>
    /// <param name="TimestampMs">The server clock that position was true at.</param>
    /// <param name="DurationMs">The remote's duration for that row.</param>
    /// <param name="Shuffling">Its shuffle flag.</param>
    /// <param name="Repeat">Its repeat mode.</param>
    /// <param name="Volume">The ACTIVE device's volume, 0..65535 (-1 = the cluster stated none).</param>
    /// <param name="NoPrev">Restriction: previous is disallowed (a non-empty <c>disallow_skipping_prev</c>).</param>
    /// <param name="NoNext">Restriction: next is disallowed.</param>
    /// <param name="NoSeek">Restriction: seeking is disallowed.</param>
    /// <param name="Context">The remote's own context uri, <c>default</c> when the cluster carried none.
    /// <see cref="MirrorRemote"/> paints it into <see cref="State.Context"/> while <see cref="Owner.Foreign"/> owns
    /// playback (<see cref="Queue.MirrorContextFor"/>), so the header names what the OWNER plays; a takeover (A4) then
    /// simply adopts what is already there.</param>
    /// <param name="OnVideo">The owner plays the row as video (its <c>track_player</c> / <c>media.type</c>).</param>
    /// <param name="Offered">The video switches the owner offers a controller (<c>signals</c>).</param>
    /// <param name="Disallowed">The video switches it lists in <c>disallow_signals</c> with a reason.</param>
    /// <param name="ManifestId">The row's music-video manifest id as the owner offers it (<c>associated_video_id</c>), interned.</param>
    /// <param name="VolumeFixed">The ACTIVE device does not let a controller set its volume (its capabilities,
    /// <see cref="Spotify.Decode.ClusterDevice.VolumeFixed"/>).</param>
    /// <param name="Locks">AI DJ: the toggles the owner says may not be changed (its restrictions 8 / 9 / 10, a DJ's <c>dj-disallow</c>),
    /// and <paramref name="LockReason"/> why, in the reason words <see cref="ContextLocks.ReasonOf"/> reads for a local DJ.</param>
    /// <param name="LockReason">See <paramref name="Locks"/>.</param>
    /// <param name="NoTransfer">The owner refuses a transfer (restriction 13: a DJ while it talks, <c>narration</c>).</param>
    /// <param name="Narrating">The owner's current item is a DJ narration (<c>is_narration</c>).</param>
    public readonly record struct RemoteState(
        bool HasTrack,
        EntityId Track,
        bool IsPlaying,
        bool IsPaused,
        bool IsBuffering,
        long PositionAsOfMs,
        long TimestampMs,
        long DurationMs,
        bool Shuffling,
        RepeatMode Repeat,
        int Volume,
        bool NoPrev,
        bool NoNext,
        bool NoSeek,
        EntityId Context = default,
        bool OnVideo = false,
        VideoSignals Offered = VideoSignals.None,
        VideoSignals Disallowed = VideoSignals.None,
        StringId ManifestId = default,
        bool VolumeFixed = false,
        ToggleLock Locks = ToggleLock.None,
        LockReason LockReason = LockReason.None,
        bool NoTransfer = false,
        bool Narrating = false);

    /// <summary>THE playback state. One value, written on the UI thread only (C1), copied freely, and the single
    /// source every playback surface binds through the host's signals.
    ///
    /// <para><b>Why <see cref="Current"/> is an <see cref="EntityRef"/> and not the sketch's <c>Track</c></b> — a
    /// deliberate divergence from plan §4.7, recorded here rather than left to a reader: Wave 1 landed the queue
    /// CROSS-KIND, and <c>Queue.TryAdvance</c> hands back an <see cref="EntityRef"/> because track slot 5 and episode
    /// slot 5 are the same <c>int</c> (<c>Entities/Queue.cs</c>'s header box). A <c>Track</c>-typed current row would
    /// re-introduce exactly the aliasing that decision removed. <see cref="CurrentId"/> rides beside it so the bar,
    /// the SMTC card and the PUT body read an identity without a table lookup — and so a foreign device's row, which
    /// has no slot in any table yet, still paints.</para></summary>
    public struct State
    {
        // ── what is playing ──
        /// <summary>The current playable, cross-kind (track OR episode). <see cref="EntityRef.IsNone"/> when idle.</summary>
        public EntityRef Current;
        /// <summary>Its identity. Survives a row the catalog has not fetched yet (a foreign device's track).</summary>
        public EntityId CurrentId;
        /// <summary>Which host runs it (<see cref="MediaSwitch.KindOf"/>) — or, while a foreign device owns playback, which mode
        /// the OWNER plays it in (its cluster's <c>track_player</c>). Audio whenever no host holds the row.</summary>
        public PlayableKind Kind;
        /// <summary>The row's video facts (<see cref="RowVideo"/>): the one answer to has / manifest / offer, local or remote.</summary>
        public RowVideo Video;
        /// <summary>The context it is playing FROM — a playlist, an album, a station. The art tile's route. While
        /// <see cref="Owner.Foreign"/> owns playback it is the OWNER's context (<see cref="MirrorRemote"/>), so a takeover
        /// (A4: <c>DoResume</c>'s parked branch, <c>DoPlay</c> over the same row, <see cref="DoTakeOver"/>) adopts it
        /// as it stands, atomically with the queue reseed the host runs for <see cref="Effects.TakeoverSeed"/>.</summary>
        public EntityId Context;
        /// <summary>Where in <c>Edges.Queue</c> the session is (bucket, index). A VALUE, re-validated, never a row
        /// pointer: the same recording may legitimately sit in the queue twice.</summary>
        public QueueCursor Cursor;

        // ── the transport ──
        public Phase Phase;
        /// <summary>Refilling. NOT a phase: a buffering stream is the playing one.</summary>
        public bool Buffering;
        /// <summary>Why the current playable is not playing. <see cref="Fault.None"/> arms the transport.</summary>
        public Fault Error;
        /// <summary>A recoverable interruption in progress — ch 20 W10's "Reconnecting" band reads it.</summary>
        public RecoveryKind Recovery;
        /// <summary>The last AUTHORITATIVE position, in ms.</summary>
        public int PosMs;
        /// <summary>The frame-clock stamp, in ms, at which <see cref="PosMs"/> was true — so the bar can extrapolate
        /// between reports (<see cref="Position"/>).
        /// <para><b>Unit note.</b> Plan §4.7 spells this <c>PosQpc</c>; the NAME is kept, the UNIT is milliseconds of
        /// the host's frame clock. The core cannot divide raw QPC ticks by a frequency it is forbidden to read, and
        /// the host already converts once per drain. The memory rule stands either way: this is FRAME time, never
        /// <c>Environment.TickCount64</c>.</para></summary>
        public long PosQpc;
        /// <summary>The seek generation (U-1, V-PA2): bumps on every LOCAL seek (<see cref="EmitSeek"/>) and travels out on
        /// <see cref="Effects.SeekGen"/> (a seek) and on every load. The pump stamps it on the <see cref="AudioSignal.Position"/> and
        /// <see cref="AudioSignal.Seeked"/> it posts (<see cref="Input.Gen"/>), so a report from before the seek can never
        /// drag the playhead back over the user's drop point.</summary>
        public uint SeekGen;
        /// <summary>The <see cref="SeekGen"/> of the last <see cref="AudioSignal.Seeked"/> that landed — what the seek rail's
        /// drop-point hold waits for (V-PA12).</summary>
        public uint LastSeekLandedGen;
        /// <summary>The frame-clock stamp of the newest seek WE forwarded to a foreign owner (0 = none) and where it asked to
        /// land: while the stamp is fresh and the cluster still disagrees, <see cref="MirrorRemote"/> keeps the optimistic
        /// position the drag painted instead of snapping back to the owner's pre-seek report (U-3, V-PA10).</summary>
        public long RemoteSeekAtMs, RemoteSeekTargetMs;
        /// <summary>The current playable's duration in ms as the source stated it. 0 = unknown, and the seek bar is
        /// DISABLED rather than drawn as a full grey rail (ch 20 §7).</summary>
        public int DurationMs;
        /// <summary>THIS device's volume, 0..1, LINEAR — the sink's and the PUT body's. The cubic taper is the audio
        /// host's (<c>Playback.Audio.VolumeTaper</c>), and the wire scale is the snapshot's. Never a foreign owner's:
        /// that one is <see cref="MirrorVolume"/>, and the slider reads <see cref="SliderVolume"/>.</summary>
        public float Volume;
        /// <summary>The foreign owner's volume as the cluster stated it, 0..1; -1 = none stated.</summary>
        public float MirrorVolume;
        /// <summary>The active device, as the last cluster stated it, does not let a controller set its volume
        /// (<see cref="RemoteState.VolumeFixed"/>). Read through <see cref="VolumeFixed"/>, which asks a foreign owner too.</summary>
        public bool MirrorVolumeFixed;
        /// <summary>The level a mute took the volume away from (the owner's while Foreign, ours otherwise); 0 = none
        /// remembered. Only the VOLUME-0 mute uses it — a real sink mute keeps the volume where it was.</summary>
        public float MuteRestoreVolume;
        /// <summary>THIS device's output sink is muted (the last <see cref="Effects.Mute"/> the reducer emitted). The reducer's
        /// own copy of what the host used to keep in a static, so an unmute at volume 0 and a volume raise under a mute are
        /// DECISIONS here, not host side-effects (U-4, V-PA32).</summary>
        public bool SinkMuted;
        /// <summary>The frame-clock stamp of the first volume change not yet persisted (0 = none). <see cref="DoTick"/> turns it
        /// into one <see cref="Effects.PersistVolume"/> once <see cref="VolumePersistDebounceMs"/> have passed, so a drag
        /// writes the registry about once per tick instead of once per drain (V-1, V-PA11).</summary>
        public long VolumeDirtySinceMs;
        /// <summary>The seek bar's scrub gesture as a value (D4): Idle → Pressed → Scrubbing, back to Idle at once on release or
        /// cancel (<see cref="ScrubModel"/>, the CORE in <c>Playback.Scrub.cs</c>). <see cref="ScrubModel.Audible"/> is the reducer's
        /// verdict at the press — a LOCAL, PLAYING, non-video deck gets grains; everything else (paused, a foreign owner, video)
        /// scrubs visually and commits ONE ordinary seek (V-PA41).</summary>
        public ScrubModel Scrub;
        /// <summary>Where the drag stands in ms while <see cref="Scrub"/> is live — what <see cref="Playback.ScrubPositionMs"/>
        /// publishes for the time labels and the rail's readout (U-7). Meaningless while the model is Idle.</summary>
        public int ScrubPosMs;
        /// <summary>The <see cref="LoadEpoch"/> the gesture began under. A load that replaced the row mid-drag (an auto-advance, a
        /// device reload) orphans the gesture: its release must never seek a row it never scrubbed.</summary>
        public uint ScrubEpoch;
        public bool Shuffle;
        public RepeatMode Repeat;
        /// <summary>The playing context's OWN toggle restrictions (AI DJ: shuffle and both repeats <c>dj-disallow</c>, plan-dj §2.5),
        /// from its resolve, and the user's shuffle / repeat held while they apply (<see cref="ContextLocks"/>). A foreign owner's
        /// restrictions are not these: they stay the cluster mirror's.</summary>
        public ContextLocks Locks;
        /// <summary>Restrictions as the cluster stated them. The bar greys its buttons off
        /// <see cref="CanSkipNext"/> / <see cref="CanSkipPrev"/> / <see cref="CanSeek"/>, never off these directly.</summary>
        public bool NoNext, NoPrev, NoSeek;
        /// <summary>AI DJ, the foreign owner's side (<see cref="MirrorRemote"/>): the toggles its restrictions forbid and why, a refused
        /// transfer, and a narration on its deck. They restrict only while it owns playback, as the bits above do.</summary>
        public ToggleLock MirrorLocks;
        public LockReason MirrorLockReason;
        public bool NoTransfer, MirrorNarrating;
        /// <summary>AI DJ: the track the current narration talks over has started under it (<see cref="AudioSignal.TargetStarted"/>; an
        /// intro or a welcome stays current to its end). Cleared whenever another row goes on the deck.</summary>
        public bool TargetUnder;
        /// <summary>The stream's format badge ("OGG 320", "FLAC 44.1/16"), published by the audio host. CLEARED the
        /// moment a remote device owns playback — we cannot know a phone's format, and 0.2.9 left ours on screen
        /// (ch 21 G8).</summary>
        public StringId StreamFormat;

        // ── live (ch 20 §9) ──
        public LiveWindow Live;
        /// <summary>The DECIDED edge state. Every surface reads <c>Edge.IsBehind</c>; none may re-derive it.</summary>
        public LiveEdgeState Edge;
        /// <summary>UNIX ms at which this device tuned in to the current broadcast. <c>&lt;= 0</c> means "not known",
        /// and the label falls back to the reported position — never to 0 (ch 20 §9's trap).</summary>
        public long TunedInAtMs;

        // ── ownership (C5) ──
        public OwnerState Own;
        /// <summary>Our own device-id hash, seeded once by the host. The fold's <c>us</c>.</summary>
        public ulong Us;
        /// <summary>The active Connect device's row in the host's roster, or -1. Owner-DERIVED (there is no
        /// <c>is_active</c> fallback anywhere): the host resolves the hash below to a row.</summary>
        public int ActiveDeviceSlot;

        // ── epochs (C4) ──
        /// <summary>Bumps on every Step that changes what a shell is doing. Everything that leaves the core carries
        /// it, and a result older than the epoch it names is dropped.</summary>
        public uint Epoch;
        /// <summary>The epoch the current load was started for. An <see cref="AudioSignal"/> for any other is stale.</summary>
        public uint LoadEpoch;
        /// <summary>The epoch of the transfer in flight.</summary>
        public uint TransferEpoch;
        /// <summary>The newest <c>ack_id</c> (FNV hash) a cluster update echoed — the server's "your command was applied" for
        /// the HTTP command that carries it (capture 2026-10-01: the cluster's ack_id equals the POST's <c>{"ack_id"}</c>).
        /// 0 = none seen.</summary>
        public ulong ClusterAck;
        /// <summary><see cref="ClusterAck"/> as it stood when the transfer in flight was sent: an ack that differs came after it.</summary>
        public ulong TransferAckBase;
        /// <summary>How many claims/announces this session has minted. Diagnostics; the wire's message id is the
        /// host's, because the glue owns the debounce that decides how many PUTs actually go out.</summary>
        public float EpisodeRate;
        public readonly float ContentRate => SpeedApplies(CurrentId.Kind) && EpisodeRate > 0 ? EpisodeRate : 1f;
        /// <summary>#48 Mix: the playing row's own speed as the pump last published it (<see cref="AudioSignal.MixSpeed"/>), for the load
        /// <see cref="MixSpeedEpoch"/>; 0 = none.</summary>
        public double MixSpeed;
        public uint MixSpeedEpoch;
        /// <summary>The pace the content moves at: <see cref="ContentRate"/> (the session's, an episode's speed) × a beatmatched track's
        /// own speed while it plays by one (#48: B at its <c>speedB</c> and on its glide back to 1). The playhead extrapolates by it and
        /// the PUT states it as <c>playback_speed</c>; the session rate itself stays <see cref="ContentRate"/>.</summary>
        public readonly float PlayRate => MixSpeed > 0 && MixSpeedEpoch == LoadEpoch && CurrentId.Kind == EntityKind.Track
            ? (float)(ContentRate * MixSpeed) : ContentRate;
        public uint PublishSeq;

        // ── the connect bookkeeping the PUT body carries ──
        public long StartedPlayingAtMs;
        public long HasBeenPlayingForMs;
        /// <summary>The controller command the next PUT is attributed to (a <c>connect/volume</c> or a player command's
        /// message id), so the sender's own control does not fight an unattributed echo (G-073). 0 = none.</summary>
        public uint LastCommandMessageId;
        /// <summary>The frame-clock stamp that command arrived at: a PUT more than <see cref="CommandAttribution.WindowMs"/>
        /// later is not its answer (G-246).</summary>
        public long LastCommandAtMs;
        /// <summary>The sender's device-id hash (<c>last_command_sent_by_device_id</c>, resolved through the roster); 0 = none.</summary>
        public ulong LastCommandSender;

        // ── the next row, the hosts, the registration (gap batch B3, Playback.Transitions.cs) ──
        /// <summary>The row after the cursor the pump was last told about — prefetched, or prepared when
        /// <see cref="NextArmed"/> (G-112). Empty = nothing armed.</summary>
        public EntityId NextId;
        /// <summary><see cref="NextId"/> was PREPARED (a full open), not merely prefetched.</summary>
        public bool NextArmed;
        /// <summary>The pump said this load's endgame window opened; the next row is prepared from here on.</summary>
        public bool EndingSoon;
        /// <summary>The deck shows a row NO host holds — a launch restore, a stop, a lost ownership, the end of the queue.
        /// The next Resume loads it at <see cref="PosMs"/> instead of resuming a session that does not exist.</summary>
        public bool Parked;
        /// <summary>The end hold (<c>Playback.EndHold.cs</c>): a music video ended in full screen and the advance waits for the stage's
        /// countdown (Counting) or for Play once it was cancelled (Waiting). <see cref="EndHold.None"/> on every other deck.</summary>
        public EndHold Hold;
        /// <summary>The frame-clock stamp the hold's countdown started at (its release carries it back), and the load epoch it holds.</summary>
        public long HoldAtMs;
        public uint HoldLoadEpoch;
        /// <summary>The placement wants video: a row that has one loads on the video host (G-141).</summary>
        public bool VideoWanted;
        /// <summary>The wish is on only because a local video file landed on the deck (<see cref="LocalVideoWish"/>): it ends when the deck
        /// leaves local videos, so the rows after one play as they would have before it. Any change of the wish the deck did not make
        /// itself (the user's switch, a fault's demotion) makes it the user's again.</summary>
        public bool VideoByLocal;
        /// <summary>The screen the video is on cannot carry HDCP (<see cref="InputKind.VideoScreen"/>): a row whose video is protected loads
        /// on the audio host whatever <see cref="VideoWanted"/> says. <see cref="VideoWanted"/> is kept, so the row goes back to its video
        /// the moment the screen can show it.</summary>
        public bool VideoScreenBlocked;
        /// <summary>Re-resolves spent on the current video load (G-142).</summary>
        public byte VideoRetries;
        /// <summary>Where autoplay stands for <see cref="Context"/> (G-080) — and, while <see cref="MorePages"/>, where the
        /// next context page stands: one "more rows were asked for" phase for both answers.</summary>
        public AutoplayPhase Autoplay;
        /// <summary>The host holds a next page for <see cref="Context"/> (G-242): its run-out pages before autoplay is asked,
        /// and a station — which autoplay refuses — keeps paging.</summary>
        public bool MorePages;
        /// <summary>The host has said whether <see cref="Context"/> pages (<see cref="InputKind.ContextPages"/> landed for
        /// it). Until then no refill is decided: the answer may still name a page.</summary>
        public bool PagesKnown;
        /// <summary>The host holds a next page of the autoplay answer: a consumed autoplay run pages before it re-asks.</summary>
        public bool AutoplayPages;
        /// <summary>The row after <see cref="NextId"/> the pump was told to warm. Empty = none.</summary>
        public EntityId Next2Id;
        /// <summary>A play registration is open for the row on the deck (G-076): exactly one per row, however many
        /// reloads, host switches and pauses it lives through.</summary>
        public bool ReportOpen;
        /// <summary>Why the current load started — the registration's <c>reason_start</c> when its audio begins.</summary>
        public PlayReason StartReason;
        /// <summary>WHO asked for the current load — the deck's own move (<see cref="LoadOrigin.Advance"/>) or a row the
        /// listener chose (<see cref="LoadOrigin.Claim"/>). A failed load reads it to decide between stepping past a dead
        /// row and parking on it with Retry (<see cref="AutoSkip"/>).</summary>
        public LoadOrigin LoadWhy;
        /// <summary>Dead rows the deck has stepped past in a row without any audio playing between them — the
        /// <see cref="AutoSkip"/> guard. Reset by the first <see cref="AudioSignal.Started"/> and by a Play.</summary>
        public byte AutoSkips;

        // ── reads ──
        /// <summary>The ownership verdict, Us / Foreign / Nobody.</summary>
        public readonly Owner Owner => Own.Kind;
        /// <summary>The server-timestamp FENCE (C5): a push older than this cannot revoke.</summary>
        public readonly long Fence => Own.Fence;
        /// <summary>The device that owns playback: us, the foreign owner, or the one that just left. 0 = none.</summary>
        public readonly ulong ActiveDevice => Own.Kind == Owner.Us ? Us : Own.Device;
        /// <summary>Audible right now.</summary>
        public readonly bool IsPlaying => Phase == Phase.Playing;
        /// <summary>Anything at all on the deck.</summary>
        public readonly bool HasCurrent => !CurrentId.IsEmpty;
        /// <summary>Do transport verbs run locally, or forward to the owner?</summary>
        public readonly bool RoutesLocal => Ownership.RoutesLocal(in Own);
        /// <summary>Is the transport armed at all? Ch 20 §7's <c>canTransport</c>.</summary>
        public readonly bool CanTransport => HasCurrent && Error == Fault.None;
        /// <summary>An AI DJ narration clip is the current item (its playable identity is a <c>wavee:tts:</c> clip, plan-dj §2.2): no seek
        /// (a seek would land in the voice), Next and Previous land past it, and the surfaces suppress its progress (<c>suppress_progress</c>).</summary>
        public readonly bool ClipCurrent => CurrentId.Provider == EntityProvider.Tts;
        /// <summary>The DJ talks: a narration clip is current AND the track it talks over has not started under it (plan-dj §1.6, §1.9): no
        /// repeat-track, no transfer (the official restriction reason <c>narration</c>, f17 3 / 9 / 13). Once the target sounds under the
        /// voice the official player lifts them while the voice is still current.</summary>
        public readonly bool Narrating => ClipCurrent && !TargetUnder;
        /// <summary>May the seek bar be dragged? While LIVE this is exactly <see cref="LiveWindow.HasWindow"/> — a
        /// seekable span under 30 s is not a window, and the rail becomes the breathing line. Never while a narration clip is current.</summary>
        public readonly bool CanSeek => CanTransport && !SeekRestricted && !ClipCurrent && Phase != Phase.Loading
            && (Live.IsLive ? Live.HasWindow : DurationMs > 0);
        /// <summary>May Next fire? The FOLDED answer; the raw restriction bits are not the UI's business.</summary>
        public readonly bool CanSkipNext => CanTransport && !NextRestricted;
        /// <summary>May Previous fire? On the context's first row too: Previous there restarts the row (or wraps under
        /// repeat-context), exactly what <c>Advance</c> does.</summary>
        public readonly bool CanSkipPrev => CanTransport && !PrevRestricted;
        /// <summary>The restriction bits are the FOREIGN OWNER's (<see cref="MirrorRemote"/> mirrors its
        /// <c>disallow_skipping_*</c> / <c>disallow_seeking</c>), so they restrict only while one owns playback. A device
        /// that booted mirroring a phone paused on a one-track context ("no previous") and then took over must not keep
        /// Previous dead for the session: our own deck has no such rule (Previous restarts within its first 3 s window
        /// or steps back, <see cref="RestartWindowMs"/>).</summary>
        public readonly bool NextRestricted => NoNext && Own.Kind == Owner.Foreign;
        /// <inheritdoc cref="NextRestricted"/>
        public readonly bool PrevRestricted => NoPrev && Own.Kind == Owner.Foreign;
        /// <inheritdoc cref="NextRestricted"/>
        public readonly bool SeekRestricted => NoSeek && Own.Kind == Owner.Foreign;
        /// <summary>The context forbids toggling shuffle here (<see cref="Locks"/>; never while another device owns playback, whose own
        /// rules the verb is forwarded to).</summary>
        public readonly bool ShuffleLocked => (Locks.Bits & ToggleLock.Shuffle) != 0 && Own.Kind != Owner.Foreign;
        /// <summary>The context forbids repeat <paramref name="mode"/> here (Off is always allowed).</summary>
        public readonly bool RepeatLocked(RepeatMode mode) => Own.Kind != Owner.Foreign
            && (mode == RepeatMode.Context ? (Locks.Bits & ToggleLock.RepeatContext) != 0
                : mode == RepeatMode.Track && (Locks.Bits & ToggleLock.RepeatTrack) != 0);
        /// <summary>The locks a surface draws: the context's own while the deck is ours, the owner's (its DJ's) while another device owns playback.</summary>
        public readonly ToggleLock LiveLocks => Own.Kind == Owner.Foreign ? MirrorLocks : Locks.Bits;
        /// <summary>Why <see cref="LiveLocks"/> lock: the owner's reason while another device owns playback, the context's otherwise.</summary>
        public readonly LockReason LiveLockReason => Own.Kind == Owner.Foreign ? MirrorLockReason : Locks.Reason;
        /// <summary>The foreign owner refuses a transfer away from it (a DJ while it talks): the picker's "play here" and "play there"
        /// are refused rather than sent.</summary>
        public readonly bool TransferRestricted => NoTransfer && Own.Kind == Owner.Foreign;
        /// <summary>The foreign owner's deck is a DJ narration (the caption's text is the host's, <c>Playback.Dj.RemoteNarration</c>).</summary>
        public readonly bool RemoteNarrating => MirrorNarrating && Own.Kind == Owner.Foreign;
        /// <summary>Does the CONTEXT allow Next / Previous, error or not? The player bar reads these for its own fold:
        /// a failed load parks the deck row with <see cref="Error"/> set and <see cref="CanTransport"/> false, and the
        /// one way out that does not re-play the dead row is to skip past it (<c>Advance</c> heals the error through
        /// <c>PutOnDeck</c>). <see cref="CanSkipNext"/> / <see cref="CanSkipPrev"/> stay the reducer's folded verdict.</summary>
        public readonly bool NextAllowedByContext => HasCurrent && !NextRestricted;
        /// <inheritdoc cref="NextAllowedByContext"/>
        public readonly bool PrevAllowedByContext => HasCurrent && !PrevRestricted;
        /// <summary>What the volume slider shows: the foreign owner's volume while one owns playback (dragging it is a
        /// volume PUT to that device), ours otherwise.</summary>
        public readonly float SliderVolume => Own.Kind == Owner.Foreign && MirrorVolume >= 0f ? MirrorVolume : Volume;
        /// <summary>A foreign owner whose volume a controller cannot set (an iPhone sets <c>disable_volume</c> and answered 36
        /// volume PUTs of 36 with 400, gap analysis 2.1): no volume PUT goes to it (<see cref="Refusal.VolumeFixed"/>) and every
        /// volume rail shows it disabled. Our own volume is never fixed.</summary>
        public readonly bool VolumeFixed => Own.Kind == Owner.Foreign && MirrorVolumeFixed;

        /// <summary>The position to PAINT at <paramref name="nowMs"/> (frame clock): the last authoritative report
        /// extrapolated while playing, and the report itself otherwise — a refilling stream (<see cref="Buffering"/>) does
        /// not advance either, so the stall's length is never extrapolated and then snapped back when it ends (U-5). Clamped
        /// into the duration when one is known — a bar that runs past the end of its own rail is the tick-overrun defect
        /// 0.2.9 shipped.</summary>
        public readonly int Position(long nowMs)
        {
            if (Phase != Phase.Playing || Buffering) return PosMs;
            long p = PosMs + (long)((nowMs - PosQpc) * PlayRate);
            if (p < 0) p = 0;
            if (DurationMs > 0 && p > DurationMs) p = DurationMs;
            return (int)p;
        }

        public static State Initial => new()
        {
            Volume = 1f,
            MirrorVolume = -1f,
            Own = OwnerState.Initial,
            Cursor = QueueCursor.None,
            ActiveDeviceSlot = -1,
        };
    }

    // ── 7. the inputs (C2) ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Everything that can move playback. One flat enum, because the core is one switch and a hierarchy of
    /// command objects is the allocation this design exists to delete.</summary>
    public enum InputKind : byte
    {
        None = 0,
        /// <summary>Start a specific playable (a row click, a deep link, a restore).</summary>
        Play,
        Pause,
        Resume,
        /// <summary>A COMMITTED seek (<c>IntArg</c> = ms). A scrub preview never reaches the core.</summary>
        Seek,
        Next,
        Prev,
        /// <summary><c>IntArg</c> = 0..<see cref="MaxWireVolume"/>.</summary>
        SetVolume,
        SetShuffle,
        SetRepeat,
        /// <summary>Move playback to another device (<c>LongArg</c> = its hash, <c>IntArg</c> = its roster slot).</summary>
        Transfer,
        /// <summary>Pull playback HERE: claim it locally (no outbound transfer) and load the mirrored row at its projected
        /// position. The put-state verdict, not this input, says whether the owner let go.</summary>
        TakeOver,
        /// <summary>Mute (<c>IntArg</c> bit 0) or unmute; bit 1 = a local output exists to mute (see <see cref="Input.Mute"/>).</summary>
        SetMute,
        /// <summary>A cluster — a dealer push or a put-state response. Carries <see cref="Input.Frame"/> +
        /// <see cref="Input.Remote"/>.</summary>
        Cluster,
        /// <summary>A controller's verb addressed to us.</summary>
        RemoteCommand,
        SetSpeed,
        /// <summary>The pump reporting. <c>IntArg</c> = <see cref="AudioSignal"/>, <c>Epoch</c> = its load epoch.</summary>
        AudioSignal,
        /// <summary>The stream ran out (<c>Epoch</c> = its load epoch).</summary>
        Ended,
        /// <summary>A transfer we sent has completed (<c>Epoch</c> = its transfer epoch, <c>IntArg</c> != 0 = ok).</summary>
        TransferDone,
        /// <summary>A put-state was SENT (<c>IntArg</c> = message id, <c>LongArg</c> != 0 = it claimed is_active).</summary>
        PutStateSent,
        /// <summary>The put-state round trip ENDED: <c>IntArg</c> = message id, <c>LongArg</c> != 0 = accepted. The
        /// accepted case's cluster body arrives separately as a <see cref="Cluster"/> of origin <c>PutResponse</c>,
        /// because the fence lives on that cluster's server timestamp and nowhere else (C5); THIS input is the
        /// failure half, so a lost response still ends the wait.</summary>
        PutStateVerdict,
        /// <summary>The active device disappeared from the roster.</summary>
        DeviceLost,
        /// <summary>We are giving playback up (<c>IntArg</c> = <see cref="ReleaseCause"/>).</summary>
        Release,
        /// <summary>Stop the deck without releasing ownership (<c>IntArg</c> = <see cref="StopReason"/>).</summary>
        Stop,
        /// <summary>The machine is going to sleep.</summary>
        Suspend,
        /// <summary>…and waking again. (Plan §4.7 spells it <c>Resume_</c> because <see cref="Resume"/> is the
        /// transport verb; the spelling is kept so the two can never be confused at a call site.)</summary>
        Resume_,
        /// <summary>The 1 s position ticker (P10). <c>NowMs</c> is the frame-clock stamp.</summary>
        Tick,
        /// <summary>A live-window report from the media pipeline (<see cref="Input.Live"/>, <c>LongArg</c> = the unix
        /// ms to stamp <see cref="State.TunedInAtMs"/> with on the first live report).</summary>
        LiveReport,
        /// <summary>GO LIVE: a committed seek to the edge that ALSO resets the hysteresis machine outright.</summary>
        GoLive,
        /// <summary>The duration became known or changed (<c>IntArg</c> = ms, <c>Epoch</c> = its load epoch).</summary>
        Duration,
        /// <summary>The audio host published a format badge (<c>LongArg</c> = the <see cref="StringId"/> value).</summary>
        Format,
        /// <summary>A recoverable interruption started or ended (<c>IntArg</c> = <see cref="RecoveryKind"/>).</summary>
        Recovery,
        /// <summary>A controller set THIS device's volume (<c>IntArg</c> = 0..<see cref="MaxWireVolume"/>, <c>LongArg</c> =
        /// the sender's message id). Never forwarded.</summary>
        RemoteVolume,
        /// <summary>The queue changed under the deck: re-arm the next row.</summary>
        QueueChanged,
        /// <summary>The video placement turned on or off (<c>IntArg</c> bit 0 = on); bit 1 = the user's explicit switch of the deck's mode
        /// (the bar's video button), the one post that may forward a switch to a foreign owner.</summary>
        VideoPlacement,
        /// <summary>The catalogue's video facts for the row <see cref="Input.Id"/> (<see cref="Input.VideoFacts"/>): <c>IntArg</c> bit 0 =
        /// known, bit 1 = has video; <c>LongArg</c> = the manifest id's <see cref="StringId"/> value.</summary>
        VideoFacts,
        /// <summary>Put the last session back on the deck at launch (<c>IntArg</c> = position, <c>LongArg</c> = duration).</summary>
        Restore,
        /// <summary>The autoplay answer for <see cref="Input.Context"/> (<c>IntArg</c> = rows appended; <c>LongArg</c> bit 0 =
        /// a page follows, bit 1 = the ask should be retried once the session is online).</summary>
        Autoplayed,
        /// <summary>An autoplay page answered for <see cref="Input.Context"/> (<c>IntArg</c> = rows appended, <c>LongArg</c> != 0 =
        /// another page follows it).</summary>
        AutoplayPaged,
        /// <summary>The session came online: a deferred autoplay ask and a dropped prefetch are re-issued.</summary>
        SessionOnline,
        /// <summary>The host holds (<c>IntArg</c> != 0) or no longer holds a next page for <see cref="Input.Context"/> (G-242).</summary>
        ContextPages,
        /// <summary>The context about to play (<see cref="Input.Context"/>) states its own toggle restrictions (<c>IntArg</c> low byte =
        /// <see cref="ToggleLock"/>, next byte = <see cref="LockReason"/>; 0 = none): AI DJ, plan-dj §2.5.</summary>
        ContextLocks,
        /// <summary>A context page answered for <see cref="Input.Context"/> (<c>IntArg</c> = rows appended, <c>LongArg</c> != 0 =
        /// another page follows it).</summary>
        Paged,
        /// <summary>The user queued rows the host staged (<c>IntArg</c> = how many, <c>LongArg</c> != 0 = play them next):
        /// forwarded to a foreign owner as <c>add_to_queue</c> / <c>set_queue</c> (G-248).</summary>
        QueueToOwner,
        /// <summary>The deck's context becomes <see cref="Input.Context"/> WITHOUT a load — a radio parked behind the
        /// current row (G-251). <see cref="Input.Cursor"/> is the deck row's cursor in the rewritten queue.</summary>
        SwitchContext,
        /// <summary>The host re-laid the queue around the deck (a whole-context shuffle or unshuffle, #215): the deck row now sits
        /// at <see cref="Input.Cursor"/>. Nothing loads; the next row is re-armed off the new order.</summary>
        Recursor,
        /// <summary>The pump DROPPED the join it had scheduled for the prepared row (a seek moved the playhead out from
        /// under the planned join frame): the next row is no longer prepared. <c>Epoch</c> = the load epoch the join belonged
        /// to; the reducer re-arms the prepare (V-PA33).</summary>
        PrepareLost,
        /// <summary>The seek bar's PRESS (<c>IntArg</c> = the pointer's target ms): the scrub gesture begins (D4). A scrub PREVIEW still
        /// never reaches the position — only <see cref="ScrubEnd"/> commits one seek.</summary>
        ScrubBegin,
        /// <summary>The pointer MOVED under a live scrub (<c>IntArg</c> = the target ms). The model coalesces what the audio side sees to
        /// ≤ 20 per second; the labels follow every move.</summary>
        ScrubMove,
        /// <summary>The RELEASE (<c>IntArg</c> = the committed target ms): ONE seek, or — for an audible scrub — the pump's release IS the seek.</summary>
        ScrubEnd,
        /// <summary>The gesture was abandoned (a lost capture, an unmount): nothing is committed and the held voice resumes.</summary>
        ScrubCancel,
        /// <summary>The end hold's countdown (<c>Playback.EndHold.cs</c>): <c>IntArg</c> 0 = cancel it, 1 = release it (<c>LongArg</c> = the
        /// hold's stamp, <see cref="State.HoldAtMs"/>), the countdown elapsing or the card's Play now.</summary>
        EndHold,
        /// <summary>The screen the video is on can (<c>IntArg</c> 0) or cannot (1) carry the HDCP protected video needs (<c>Video.Hdcp</c>).
        /// While it cannot, a row whose video is protected plays its song instead; when it can again, the row goes back to its video.</summary>
        VideoScreen,
        /// <summary>"Let DJ pick" (AI DJ, plan-dj §1.8, §2.6): the rest of the playing segment is skipped and the next segment's first row
        /// (its <c>dj.jump_target</c>) plays. Refused while no later segment is loaded (<see cref="Refusal.NoJumpTarget"/>).</summary>
        DjJump,
    }

    /// <summary>One input — a VALUE (C2). A plain <c>readonly struct</c> and NOT a <c>record struct</c> on purpose:
    /// a record's synthesized <c>Equals</c> would reach <c>ValueType.Equals</c> for the embedded protocol structs and
    /// box them, which is precisely the hidden allocation P9 forbids. Nothing compares two inputs anyway.</summary>
    public readonly struct Input
    {
        public readonly InputKind Kind;
        /// <summary>The row to play (<see cref="InputKind.Play"/>).</summary>
        public readonly EntityRef Row;
        /// <summary>Its identity.</summary>
        public readonly EntityId Id;
        /// <summary>The context to play from.</summary>
        public readonly EntityId Context;
        public readonly QueueCursor Cursor;
        public readonly int IntArg;
        public readonly long LongArg;
        /// <summary>The epoch this result was started for (C4). 0 on a user input.</summary>
        public readonly uint Epoch;
        /// <summary>The frame-clock stamp, in ms. The core reads NO clock; every input that needs one carries it.</summary>
        public readonly long NowMs;
        public readonly ClusterFrame Frame;
        public readonly RemoteState Remote;
        public readonly RemoteCommand Command;
        public readonly LiveWindow Live;
        public readonly PlayableKind PlayKind;
        /// <summary>The seek generation the pump stamped on this report (<see cref="State.SeekGen"/>): an
        /// <see cref="AudioSignal.Position"/> or <see cref="AudioSignal.Seeked"/> from before the newest local seek carries an
        /// older one and is dropped. 0 on everything that is not a pump report.</summary>
        public readonly uint Gen;

        public Input(InputKind kind, EntityRef row = default, EntityId id = default, EntityId context = default,
            QueueCursor cursor = default, int intArg = 0, long longArg = 0, uint epoch = 0, long nowMs = 0,
            ClusterFrame frame = default, RemoteState remote = default, RemoteCommand command = default,
            LiveWindow live = default, PlayableKind playKind = PlayableKind.Audio, uint gen = 0)
        {
            Kind = kind; Row = row; Id = id; Context = context; Cursor = cursor;
            IntArg = intArg; LongArg = longArg; Epoch = epoch; NowMs = nowMs;
            Frame = frame; Remote = remote; Command = command; Live = live; PlayKind = playKind; Gen = gen;
        }

        // ── the named constructors every call site should use ───────────────────────────────────────────────────────

        public static Input Play(EntityRef row, EntityId id, EntityId context, QueueCursor cursor,
            PlayableKind kind = PlayableKind.Audio, int fromMs = 0, long nowMs = 0)
            => new(InputKind.Play, row, id, context, cursor, fromMs, nowMs: nowMs, playKind: kind);

        /// <summary>A play with its claim cause and its start state stated — what an inbound Connect load and a restored
        /// context post. <c>LongArg</c> packs the cause (low byte) and <see cref="PausedBit"/>; a plain
        /// <see cref="Play"/> is <see cref="ClaimCause.UserPlay"/>, playing.</summary>
        public static Input PlayFrom(EntityRef row, EntityId id, EntityId context, QueueCursor cursor, PlayableKind kind,
            int fromMs, long nowMs, ClaimCause cause, bool paused, bool explicitPosition = false, bool here = false)
            => new(InputKind.Play, row, id, context, cursor, fromMs,
                (long)cause | (paused ? PausedBit : 0L) | (explicitPosition ? ExplicitPositionBit : 0L) | (here ? HereBit : 0L),
                nowMs: nowMs, playKind: kind);

        /// <summary>The bit of a Play's <c>LongArg</c> that asks for a paused start.</summary>
        public const long PausedBit = 1L << 8;
        public const long ExplicitPositionBit = 1L << 9;
        /// <summary>The bit of a Play's <c>LongArg</c> that says the row plays only on THIS device (a file on this PC, #240): the play
        /// claims playback here even while another device owns it, as the official client plays a local file on the computer that
        /// has it. Without it such a play went to the owner, which cannot open the file, and nothing played.</summary>
        public const long HereBit = 1L << 10;

        /// <summary>The bit of a SetShuffle's <c>IntArg</c> that says the queue is ALREADY in the asked order (a load that
        /// built it shuffled), so no reorder effect follows.</summary>
        public const int ShuffleOrderedBit = 2;

        public static Input Next(long nowMs = 0) => new(InputKind.Next, nowMs: nowMs);
        /// <summary>"Let DJ pick" (<see cref="InputKind.DjJump"/>).</summary>
        public static Input DjJump(long nowMs = 0) => new(InputKind.DjJump, nowMs: nowMs);
        public static Input Prev(long nowMs = 0) => new(InputKind.Prev, nowMs: nowMs);
        public static Input Pause(long nowMs = 0) => new(InputKind.Pause, nowMs: nowMs);
        public static Input Resume(long nowMs = 0) => new(InputKind.Resume, nowMs: nowMs);
        public static Input Seek(int ms, long nowMs = 0) => new(InputKind.Seek, intArg: ms, nowMs: nowMs);
        /// <summary>Set THIS device's volume (or the foreign owner's). <c>nowMs</c> is the frame-clock stamp the reducer's
        /// volume-persist debounce counts from (V-1).</summary>
        public static Input Volume(float value, long nowMs = 0) => new(InputKind.SetVolume, intArg: WireVolume(value), nowMs: nowMs);
        public static Input Shuffle(bool on) => new(InputKind.SetShuffle, intArg: on ? 1 : 0);
        public static Input Repeat(RepeatMode mode) => new(InputKind.SetRepeat, intArg: (int)mode);
        public static Input Transfer(ulong device, int rosterSlot = -1, long nowMs = 0)
            => new(InputKind.Transfer, intArg: rosterSlot, longArg: (long)device, nowMs: nowMs);
        /// <summary>Pull playback to this device. Unlike <see cref="Transfer"/> it names no device: the claim IS the request.</summary>
        public static Input TakeOver(long nowMs = 0) => new(InputKind.TakeOver, nowMs: nowMs);
        /// <summary>Mute or unmute whoever is audible: this device's sink, else (a foreign owner: the wire carries no mute flag) volume 0
        /// with the previous level remembered.</summary>
        public static Input Mute(bool muted) => new(InputKind.SetMute, intArg: muted ? MuteBit : 0);
        /// <summary>The bit of a SetMute's <c>IntArg</c> that asks for mute (clear = unmute).</summary>
        public const int MuteBit = 1;
        public static Input Cluster(in ClusterFrame frame, in RemoteState remote, long nowMs = 0)
            => new(InputKind.Cluster, frame: frame, remote: remote, nowMs: nowMs);
        /// <summary>A controller's verb. (Named <c>Controller</c> and not <c>Remote</c> because
        /// <see cref="Input.Remote"/> is already the mirrored remote STATE field on this same value.)</summary>
        /// <param name="skipTo">The queue row a skip_next that named a track resolved to (<see cref="Queue.SkipTarget"/>,
        /// found by the host that owns the uid book), −1 for none; carried as <c>IntArg</c> + 1.</param>
        public static Input Controller(in RemoteCommand command, long nowMs = 0, int skipTo = -1)
            => new(InputKind.RemoteCommand, intArg: skipTo + 1, command: command, nowMs: nowMs);
        /// <summary>A pump report. <c>gen</c> is the seek generation it belongs to (<see cref="Input.Gen"/>); only Position
        /// and Seeked read it.</summary>
        public static Input Audio(AudioSignal signal, uint epoch, long nowMs = 0, long arg = 0, uint gen = 0)
            => new(InputKind.AudioSignal, intArg: (int)signal, epoch: epoch, nowMs: nowMs, longArg: arg, gen: gen);
        /// <summary>The pump dropped the join it had scheduled for the prepared row (<see cref="InputKind.PrepareLost"/>).</summary>
        public static Input PrepareLost(uint epoch) => new(InputKind.PrepareLost, epoch: epoch);
        /// <summary>The scrub gesture's four edges (D4). <c>ms</c> is the pointer's target, already clamped by the rail; the reducer
        /// clamps again at the commit (<see cref="SeekTarget.Clamp"/>).</summary>
        public static Input ScrubBegin(int ms, long nowMs = 0) => new(InputKind.ScrubBegin, intArg: ms, nowMs: nowMs);
        public static Input ScrubMove(int ms, long nowMs = 0) => new(InputKind.ScrubMove, intArg: ms, nowMs: nowMs);
        public static Input ScrubEnd(int ms, long nowMs = 0) => new(InputKind.ScrubEnd, intArg: ms, nowMs: nowMs);
        public static Input ScrubCancel() => new(InputKind.ScrubCancel);
        public static Input EndHoldCancel(long nowMs = 0) => new(InputKind.EndHold, intArg: 0, nowMs: nowMs);
        public static Input EndHoldRelease(long atMs, long nowMs = 0) => new(InputKind.EndHold, intArg: 1, longArg: atMs, nowMs: nowMs);
        public static Input Ended(uint epoch, long nowMs = 0) => new(InputKind.Ended, epoch: epoch, nowMs: nowMs);
        public static Input TransferDone(uint epoch, bool ok) => new(InputKind.TransferDone, intArg: ok ? 1 : 0, epoch: epoch);
        public static Input PutSent(uint messageId, bool isActive)
            => new(InputKind.PutStateSent, intArg: (int)messageId, longArg: isActive ? 1 : 0);
        public static Input PutVerdict(uint messageId, bool accepted)
            => new(InputKind.PutStateVerdict, intArg: (int)messageId, longArg: accepted ? 1 : 0);
        public static Input Tick(long nowMs) => new(InputKind.Tick, nowMs: nowMs);
        public static Input LiveReport(in LiveWindow window, long unixMs = 0)
            => new(InputKind.LiveReport, live: window, longArg: unixMs);
        public static Input GoLive(long nowMs = 0) => new(InputKind.GoLive, nowMs: nowMs);
        public static Input Duration(int ms, uint epoch) => new(InputKind.Duration, intArg: ms, epoch: epoch);
        public static Input Format(StringId badge, uint epoch) => new(InputKind.Format, longArg: badge.Value, epoch: epoch);
        public static Input Recovering(RecoveryKind kind, uint epoch) => new(InputKind.Recovery, intArg: (int)kind, epoch: epoch);
        public static Input Release(ReleaseCause cause) => new(InputKind.Release, intArg: (int)cause);
        public static Input Stop(StopReason why) => new(InputKind.Stop, intArg: (int)why);
        public static Input DeviceLost() => new(InputKind.DeviceLost);
        public static Input ShuffleOrdered(bool on) => new(InputKind.SetShuffle, intArg: (on ? 1 : 0) | ShuffleOrderedBit);
        /// <summary>The context about to play forbids these toggles, for this reason (none: it forbids nothing). The host posts it
        /// before the context's Play (<see cref="InputKind.ContextLocks"/>).</summary>
        public static Input ContextLocks(EntityId context, ToggleLock locks, LockReason reason, long nowMs = 0)
            => new(InputKind.ContextLocks, context: context, intArg: (int)locks | ((int)reason << 8), nowMs: nowMs);
        public static Input HandedOff(uint epoch, EntityId preparedId, int positionMs, long nowMs = 0)
            => new(InputKind.AudioSignal, id: preparedId, intArg: (int)AudioSignal.HandedOff, longArg: positionMs,
                epoch: epoch, nowMs: nowMs);
        public static Input RemoteVolume(int wire, uint messageId, long nowMs = 0)
            => new(InputKind.RemoteVolume, intArg: wire, longArg: messageId, nowMs: nowMs);
        public static Input QueueChanged(long nowMs = 0) => new(InputKind.QueueChanged, nowMs: nowMs);
        public static Input VideoPlacement(bool active, long nowMs = 0, bool explicitSwitch = false)
            => new(InputKind.VideoPlacement, intArg: (active ? 1 : 0) | (explicitSwitch ? 2 : 0), nowMs: nowMs);
        public static Input VideoScreen(bool blocked, long nowMs = 0)
            => new(InputKind.VideoScreen, intArg: blocked ? 1 : 0, nowMs: nowMs);
        public static Input VideoFacts(EntityId row, bool known, bool hasVideo, StringId manifestId, long nowMs = 0)
            => new(InputKind.VideoFacts, id: row, intArg: (known ? 1 : 0) | (hasVideo ? 2 : 0), longArg: manifestId.Value, nowMs: nowMs);
        public static Input Restore(EntityRef row, EntityId id, EntityId context, QueueCursor cursor, int positionMs,
            int durationMs, long nowMs = 0)
            => new(InputKind.Restore, row, id, context, cursor, positionMs, durationMs, nowMs: nowMs);
        public static Input Autoplayed(EntityId context, int appended, bool morePages = false, bool retry = false, long nowMs = 0)
            => new(InputKind.Autoplayed, context: context, intArg: appended,
                longArg: (morePages ? AutoplayMorePagesBit : 0L) | (retry ? AutoplayRetryBit : 0L), nowMs: nowMs);
        /// <summary>The bits of an Autoplayed's <c>LongArg</c>.</summary>
        public const long AutoplayMorePagesBit = 1L, AutoplayRetryBit = 2L;
        public static Input AutoplayPaged(EntityId context, int appended, bool morePages, long nowMs = 0)
            => new(InputKind.AutoplayPaged, context: context, intArg: appended, longArg: morePages ? 1 : 0, nowMs: nowMs);
        public static Input SessionOnline(long nowMs = 0) => new(InputKind.SessionOnline, nowMs: nowMs);
        public static Input ContextPages(EntityId context, bool morePages, long nowMs = 0)
            => new(InputKind.ContextPages, context: context, intArg: morePages ? 1 : 0, nowMs: nowMs);
        public static Input Paged(EntityId context, int appended, bool morePages, long nowMs = 0)
            => new(InputKind.Paged, context: context, intArg: appended, longArg: morePages ? 1 : 0, nowMs: nowMs);
        /// <summary><c>LongArg</c> packs the staged run's offset (above bit 0) and "play next" (bit 0).</summary>
        public static Input QueueToOwner(int count, bool next, int offset = 0, long nowMs = 0)
            => new(InputKind.QueueToOwner, intArg: count, longArg: ((long)Math.Max(0, offset) << 1) | (next ? 1L : 0L), nowMs: nowMs);
        /// <summary>The context under the deck row changes with no load (G-251): the host has already rewritten the queue
        /// around the row at <paramref name="cursor"/>.</summary>
        public static Input SwitchContext(EntityId context, QueueCursor cursor, long nowMs = 0)
            => new(InputKind.SwitchContext, context: context, cursor: cursor, nowMs: nowMs);
        public static Input Recursor(QueueCursor cursor, long nowMs = 0) => new(InputKind.Recursor, cursor: cursor, nowMs: nowMs);
        public static Input Suspend(long nowMs = 0) => new(InputKind.Suspend, nowMs: nowMs);
        public static Input Wake(long nowMs = 0) => new(InputKind.Resume_, nowMs: nowMs);

        /// <summary>0..1 → the Connect wire's 0..65535, rounded the way the cluster rounds it back.</summary>
        public static int WireVolume(float value) => (int)Math.Round(Math.Clamp(value, 0f, 1f) * MaxWireVolume);
    }

    // ── 8. the effects (C3) ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The toggles a context may forbid (its resolve's <c>restrictions</c>: <c>disallow_toggling_shuffle_reasons</c>,
    /// <c>disallow_toggling_repeat_context_reasons</c>, <c>disallow_toggling_repeat_track_reasons</c>; plan-dj §1.3).</summary>
    [Flags]
    public enum ToggleLock : byte { None = 0, Shuffle = 1, RepeatContext = 2, RepeatTrack = 4 }

    /// <summary>Why a context forbids its toggles (the restriction's reason word): <c>dj-disallow</c>, or another we do not name.</summary>
    public enum LockReason : byte { None = 0, Dj, Other }

    /// <summary>A context's own toggle restrictions (<see cref="State.Locks"/>) and the user's shuffle and repeat they hold back, given
    /// back when another context plays (the DJ forbids shuffle and repeat; the user's preference must survive it).</summary>
    public struct ContextLocks
    {
        /// <summary>The context the locks belong to.</summary>
        public EntityId Context;
        public ToggleLock Bits;
        public LockReason Reason;
        /// <summary>The user's own modes are held (they were in force when the first locked context began).</summary>
        public bool Holding;
        public bool HeldShuffle;
        public RepeatMode HeldRepeat;

        /// <summary>The reason word a resolve states → <see cref="LockReason"/>. PURE.</summary>
        public static LockReason ReasonOf(string word) => word.Length == 0 ? LockReason.None : word == "dj-disallow" ? LockReason.Dj : LockReason.Other;
    }

    /// <summary>A user-click intent the reducer declined (<see cref="Effects.Refused"/>): no behaviour changes, but a
    /// click that does nothing leaves one always-on log line so "nothing happened" is explainable from the log.</summary>
    public enum Refusal : byte
    {
        None = 0,
        /// <summary>A verb for the owner, but no owner device is known to send it to.</summary>
        NoRemoteDevice,
        /// <summary>Next, refused: the context disallows the skip.</summary>
        NoNext,
        /// <summary>Previous, refused: the context disallows the skip.</summary>
        NoPrev,
        /// <summary>An outbound transfer to this very device (the service answers 400): pulling playback here is
        /// <see cref="InputKind.TakeOver"/>, never a transfer.</summary>
        SelfTransfer,
        /// <summary>An outbound transfer that named no device.</summary>
        NoTransferTarget,
        /// <summary>A switch to video for a row that has none.</summary>
        NoVideo,
        /// <summary>A volume change for a foreign owner whose volume a controller cannot set (<see cref="State.VolumeFixed"/>).</summary>
        VolumeFixed,
        /// <summary>A shuffle or repeat toggle the playing context forbids (<see cref="State.Locks"/>: the DJ's <c>dj-disallow</c>).</summary>
        ContextLocked,
        /// <summary>A seek, a repeat-track or a transfer while an AI DJ narration is the current item (<see cref="State.Narrating"/>; the
        /// official player's restriction reason <c>narration</c>, plan-dj §1.8).</summary>
        Narration,
        /// <summary>A transfer (to another device, or pulling playback here) the foreign owner refuses (<see cref="State.TransferRestricted"/>:
        /// a DJ while it talks, restriction 13 <c>narration</c>).</summary>
        TransferRestricted,
        /// <summary>"Let DJ pick" with no DJ session on the deck, or with no later segment loaded yet (the page it needs is asked for).</summary>
        NoJumpTarget,
    }

    /// <summary>Fixed effect SLOTS — one per effect KIND, never a list. The last write inside a drain wins and the
    /// host's <c>Execute</c> reads them once, which is the whole of C3: ten <see cref="InputKind.Next"/> clicks
    /// produce ten <see cref="Step"/> calls and exactly ONE <see cref="Load"/>, carrying the LAST epoch. Every slot
    /// that leaves the process carries its epoch so the shell can cancel what it has superseded (C4).</summary>
    public struct Effects
    {
        // ── load ──
        public bool Load;
        public EntityRef LoadRow;
        public EntityId LoadId;
        public PlayableKind LoadKind;
        public uint LoadEpoch;
        public int LoadFromMs;
        public LoadOrigin LoadWhy;
        /// <summary>Open the load PAUSED at <see cref="LoadFromMs"/> — a paused transfer, a paused device reload or host
        /// switch. The host follows the load with the host's pause in the same execute pass.</summary>
        public bool LoadPaused;

        // ── transport ──
        public bool Start, Stop, PauseHost, ResumeHost;
        public StopReason StopWhy;
        public uint TransportEpoch;

        // ── seek ──
        public bool Seek;
        public int SeekMs;
        /// <summary>The LOAD epoch the seek is posted under (U-1): the pump's <see cref="AudioSignal.Seeked"/> must pass the
        /// reducer's <c>i.Epoch != s.LoadEpoch</c> drop test, which a transport epoch never would.</summary>
        public uint SeekEpoch;
        /// <summary>The seek generation (<see cref="State.SeekGen"/>) the pump stamps on its reports for this seek. Every load
        /// effect carries it too, so the pump's counter is seeded from the reducer's at each load (V-PA2).</summary>
        public uint SeekGen;

        // ── scrub (D4; wave 3) ──
        /// <summary>The press of an AUDIBLE scrub (<see cref="ScrubModel.Audible"/>): the pump holds the main voice and opens the grain
        /// voice at <see cref="ScrubMs"/>. Never set for a paused deck, a foreign owner or video — those scrub visually.</summary>
        public bool ScrubBegin;
        /// <summary>A coalesced (≤ 20 Hz) move: the grain voice retargets to <see cref="ScrubMs"/> at <see cref="ScrubVelocity"/>
        /// (audio-ms per wall-ms, dimensionless, passed through unchanged — V-PA9); on the video host it is a keyframe preview.</summary>
        public bool ScrubMove;
        /// <summary>The release of an audible scrub: the pump's release IS the seek (V-PA5), so this slot is set INSTEAD of
        /// <see cref="Seek"/> and reads its target, epoch and generation from <see cref="SeekMs"/>, <see cref="SeekEpoch"/> and
        /// <see cref="SeekGen"/>.</summary>
        public bool ScrubEnd;
        /// <summary>The gesture was abandoned (or ended as something other than the pump's release): release the held voice /
        /// the video preview and resume where it was.</summary>
        public bool ScrubCancel;
        /// <summary>The pointer's target for <see cref="ScrubBegin"/> / <see cref="ScrubMove"/>, in ms.</summary>
        public int ScrubMs;
        public double ScrubVelocity;

        // ── volume ──
        public bool Volume;
        public float VolumeValue;
        public uint VolumeEpoch;
        /// <summary>Write <see cref="VolumeValue"/> to <c>SavedVolume</c> NOW: the debounce in <see cref="DoTick"/> elapsed
        /// (V-1, V-PA11). The sink's own <see cref="Volume"/> effect no longer persists anything.</summary>
        public bool PersistVolume;

        // ── gapless (G-100, G-112) ──
        /// <summary>Fully open the next row for the hand-off (the endgame). A pump holding another id replaces it.</summary>
        public bool PrepareNext;
        public EntityRef NextRow;
        public EntityId NextId;
        /// <summary>The kind <see cref="NextRow"/> will play as (Spotify audio or a local file): the pump's splice gate reads it.</summary>
        public PlayableKind NextKind;
        /// <summary>WARM the next row only — head, mirrors, key; no ring, no decoder. What a load asks for.</summary>
        public bool Prefetch;
        public EntityRef PrefetchRow;
        public EntityId PrefetchId;
        /// <summary>Warm the row after the next one too; the host runs it before <see cref="Prefetch"/>.</summary>
        public bool Prefetch2;
        public EntityRef Prefetch2Row;
        public EntityId Prefetch2Id;
        /// <summary>The prepared row stopped being next: dispose the slot (and a join not yet live).</summary>
        public bool CancelPrepared;
        /// <summary>A hand-off advanced the deck without a Load: the pump adopts <see cref="AdoptTo"/> in place of
        /// <see cref="AdoptFrom"/> for the voice already playing.</summary>
        public bool Adopt;
        public uint AdoptFrom, AdoptTo;

        // ── queue writes the host applies (G-074, G-080) ──
        /// <summary>A controller's <c>add_to_queue</c>: enqueue <see cref="QueueAddId"/>.</summary>
        public bool QueueAdd;
        public EntityId QueueAddId;
        /// <summary>Reorder the rows ahead of the cursor: shuffle them (<see cref="ReorderShuffle"/>) or restore the
        /// context's own order.</summary>
        public bool Reorder;
        public bool ReorderShuffle;
        /// <summary>A repeat-context WRAP moved the cursor back to the context's first row: the rows after it become the next
        /// lap, the context alone (<see cref="Queue.Lap"/>). The host applies it before it follows the queue, inside the drain.</summary>
        public bool Lap;
        /// <summary>The context is running out: ask autoplay for <see cref="AutoplayContext"/> (the host declines when
        /// the setting is off) and answer with <see cref="Input.Autoplayed"/>.</summary>
        public bool Autoplay;
        public EntityId AutoplayContext;
        /// <summary>The context is running out and the host holds its next page: fetch it for <see cref="PageContext"/> and
        /// answer with <see cref="Input.Paged"/> (G-242).</summary>
        public bool Page;
        public EntityId PageContext;
        /// <summary>The autoplay run is nearly consumed and the host holds its next page: fetch it for
        /// <see cref="AutoplayPageContext"/> and answer with <see cref="Input.AutoplayPaged"/>.</summary>
        public bool AutoplayPage;
        public EntityId AutoplayPageContext;
        /// <summary>"Let DJ pick" moved the deck to the next segment's first row (<see cref="DjJumpTarget"/>, the row's item id). The
        /// host's seam for the jump narration (plan-dj §2.6: D3 plays <c>narration.jump</c> with its talk-over here); today a log line.</summary>
        public bool DjJump;
        public ulong DjJumpTarget;
        /// <summary>A controller sent "Let DJ pick" (the <c>jump</c> signal): the host runs <see cref="Playback.DjJump(string)"/>.</summary>
        public bool DjJumpAsked;

        // ── video (G-142) ──
        /// <summary>The reducer decided the video mode for the shell's surface: on (a controller's switch-to-video, a play that
        /// asked for video) or off (a controller's switch-to-audio, a load demoted after its retry). The shell opens the
        /// preferred placement or turns the surface off; <see cref="VideoIntentWhy"/> other than None also says why. The shell's
        /// placement post that answers it is a no-op echo here.</summary>
        public bool VideoIntent;
        public bool VideoIntentOn;
        public Fault VideoIntentWhy;

        // ── the auto-skip (a dead row the deck stepped past on its own) ──
        /// <summary>The deck advanced onto a row whose load failed for good and moved on to the next playable one in
        /// this same drain (<see cref="AutoSkip"/>): the shell says so — a toast naming <see cref="SkippedId"/> — because
        /// a track that silently vanishes from a listen is a bug report. Coalesces like every slot: three dead rows in
        /// one drain surface the LAST one.</summary>
        public bool SkippedUnavailable;
        public EntityId SkippedId;

        // ── the play report (G-076, G-079) — a SEQUENCE, drained by the host after every Step ──
        public PlayReport Play;

        // ── connect: announce ──
        public bool PublishState;
        public PublishReason PublishWhy;
        public bool PublishActive;
        public uint PublishEpoch;

        // ── connect: a verb for another device ──
        public bool SendRemote;
        public ulong RemoteDevice;
        public int RemoteDeviceSlot;
        public RemoteCmd RemoteCmd;
        /// <summary>True when the verb is the VOLUME route (its own PUT with a protobuf body), not a player command.</summary>
        public bool RemoteIsVolume;
        public long RemoteArg;
        public bool RemoteFlag;
        public uint RemoteEpoch;
        /// <summary><see cref="RemoteCmd.PlayContext"/>: what to play on the owner — the context and the row to start at.
        /// <see cref="RemoteCmd.NextTrack"/>: the row to advance to (<see cref="RemoteTrack"/>, its item id in
        /// <see cref="RemoteArg"/>).</summary>
        public EntityId RemoteContext, RemoteTrack;
        /// <summary><see cref="RemoteCmd.PlayContext"/>: ask the owner for the row's music video (<c>is_single_track_video_content</c>).</summary>
        public bool RemoteVideo;

        // ── connect: a transfer ──
        public bool Transfer;
        public ulong TransferTo;
        public int TransferSlot;
        public uint TransferEpoch;

        // ── catalog: the row we are about to play has no slot yet ──
        public bool Fetch;
        public EntityId FetchId;
        public uint FetchEpoch;

        // ── os: the SMTC / taskbar surfaces ──
        /// <summary>The whole card changed (track, phase, buttons) — a full push.</summary>
        public bool Smtc;
        /// <summary>Only the timeline moved — latch it into the two <see cref="SmtcTimelineCoalescer"/>s.</summary>
        public bool SmtcTimeline;
        public uint SmtcEpoch;

        // ── persistence ──
        public bool Snapshot;

        // ── takeover (A4) ──
        /// <summary>The user just claimed a MIRRORED row (<c>DoResume</c>'s parked branch, <c>DoPlay</c> over the
        /// same row): the host must re-seed the local queue from the cluster data it still holds, UNCONDITIONALLY —
        /// bypassing <c>Queue.DecideSeed</c>'s normal "never touch a queue that left <c>EdgeState.Unknown</c>" rule
        /// (its own <c>takeover</c> parameter is exactly this override). The 3-10 line hook
        /// <c>Playback.Host.cs</c>'s <c>Execute()</c> needs is <c>if (s_fx.TakeoverSeed) SeedQueueFromCluster(takeover: true);</c>
        /// — see <c>Playback.Host.Remote.cs</c>.</summary>
        public bool TakeoverSeed;

        /// <summary>A claim of ours was REJECTED — the server's verdict (or its expiry) named another device. The host
        /// logs <c>connect.claim.rejected</c> and raises <c>Playback.ClaimRejectedCount</c>.</summary>
        public bool ClaimRejected;
        /// <summary>A transfer we sent was refused: nothing moved, and the deck is parked where it was. The host logs it
        /// and raises <c>Playback.TransferFailedCount</c>.</summary>
        public bool TransferFailed;

        // ── mute ──
        /// <summary>Mute (<see cref="MuteOn"/>) or unmute the LOCAL output sink.</summary>
        public bool Mute;
        public bool MuteOn;

        /// <summary>The last user intent this Step declined, for the host to log. <see cref="Refusal.None"/> = none.</summary>
        public Refusal Refused;

        /// <summary>Back to empty. ONE assignment, so a new slot can never be forgotten here.</summary>
        public void Clear() => this = default;

        /// <summary>Is anything at all pending? The host skips its whole execute pass when nothing is.</summary>
        public readonly bool Any => Load || Start || Stop || PauseHost || ResumeHost || Seek || Volume || PersistVolume
            || ScrubBegin || ScrubMove || ScrubEnd || ScrubCancel
            || PrepareNext || PublishState || SendRemote || Transfer || Fetch || Smtc || SmtcTimeline || Snapshot
            || Prefetch || Prefetch2 || CancelPrepared || Adopt || QueueAdd || Reorder || Autoplay || Page || AutoplayPage || DjJump || DjJumpAsked
            || VideoIntent || SkippedUnavailable || TakeoverSeed || ClaimRejected || TransferFailed || Mute || Refused != Refusal.None;
    }

    // ── 9. Step — the reducer ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Fold one input. Synchronous, allocation-free, clock-free; the ONLY writer of
    /// <see cref="State"/>.</summary>
    /// <param name="s">The state, mutated in place.</param>
    /// <param name="i">The input, by reference (it is large and never modified).</param>
    /// <param name="fx">The effect slots for THIS drain; the last write to a slot wins.</param>
    public static void Step(ref State s, in Input i, ref Effects fx)
    {
        if (s.Hold != EndHold.None && HoldSwallows(ref s, in i)) return;   // the end hold's own filter; no hold: never taken
        QueueCursor walkedFrom = s.Cursor;
        EntityRef deckBefore = s.Current;
        FoldInput(ref s, in i, ref fx);
        if (WalksQueue(i.Kind) && s.Cursor.Index > walkedFrom.Index + 1) KeepWaiting(ref s, walkedFrom, deckBefore);
    }

    /// <summary>The inputs whose step may WALK the queue forward from the deck row (Next, the natural end, the pump's handoff,
    /// a resume that starts the next row, the end hold's release): the list under the cursor is the one the walk read. A play,
    /// a restore, a mirror or a re-cursor names a cursor in a list the host may just have rewritten, and is never one.</summary>
    static bool WalksQueue(InputKind kind)
        => kind is InputKind.Next or InputKind.Ended or InputKind.AudioSignal or InputKind.Resume or InputKind.EndHold or InputKind.Tick;

    /// <summary>Offline (offline-app-behaviour 8.3): "Rows queued earlier that cannot play now stay in the queue, and the deck takes
    /// the first playable queued row instead. They are next when the connection returns. Nothing the user queued is consumed by a
    /// skip." The walk (<see cref="Queue.NextPlayable"/> over <see cref="RowPlayable"/>) steps past them like any row that cannot
    /// play now, and the rows behind the cursor become history (<see cref="Queue.Follow(in QueueCursor)"/>); so the user-queued ones
    /// it passed move to straight behind the landed row (<see cref="Queue.KeepWaiting"/>), the cursor following the deck row. Only
    /// while local-only, and only when the list still names the old deck row where the walk started (a list the host rewrote
    /// under the step is left alone). The rows after the landed row keep their indices, so what the step armed next stays right.</summary>
    static void KeepWaiting(ref State s, QueueCursor from, EntityRef deckBefore)
    {
        if (!Playability.LocalOnly || from.IsNone || deckBefore.IsNone || Entities.Current is null) return;
        if ((uint)s.Cursor.Index >= (uint)Queue.Count || Queue.RefAt(from.Index) != deckBefore) return;
        int at = Queue.KeepWaiting(from.Index, s.Cursor.Index, default(WaitingRows));
        if (at == s.Cursor.Index) return;
        Log.Info("playback", "net.queue kept " + (s.Cursor.Index - at) + " waiting row(s) behind the deck");
        s.Cursor = Queue.CursorOf(at);
    }

    /// <summary>A user-queued row the walk passed WAITS when it cannot play now for a reason the connection mends (8.1: no local
    /// copy, a renewal, a repair). A row the catalogue withholds, or one the user banned, is dead in every state and is consumed
    /// as before. Stateless, so <c>default</c> is the instance.</summary>
    readonly struct WaitingRows : Queue.IWaitingRows
    {
        public bool Waits(int index)
        {
            EntityRef row = Queue.RefAt(index);
            if (row.IsNone || Spotify.Library.IsBanned(row.Id)) return false;
            return Playability.Of(row) is not (Playable.Yes or Playable.Withheld);
        }
    }

    /// <summary>The dispatch of <see cref="Step"/>: one input, folded.</summary>
    static void FoldInput(ref State s, in Input i, ref Effects fx)
    {
        switch (i.Kind)
        {
            case InputKind.Play: DoPlay(ref s, in i, ref fx); break;
            case InputKind.Next: Advance(ref s, in i, ref fx, forward: true, PlayReason.ForwardButton); break;
            case InputKind.Prev: Advance(ref s, in i, ref fx, forward: false, PlayReason.BackButton); break;
            case InputKind.Pause: DoPause(ref s, in i, ref fx); break;
            case InputKind.SetSpeed:
                s.PosMs = s.Position(i.NowMs);
                s.PosQpc = i.NowMs;
                s.EpisodeRate = ValidEpisodeSpeed(BitConverter.Int32BitsToSingle(i.IntArg));
                Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
                fx.SmtcTimeline = true;                      // the OS card follows the new rate now, not at the next position tick (U-10)
                break;
            case InputKind.Resume: DoResume(ref s, in i, ref fx); break;
            case InputKind.Seek: DoSeek(ref s, in i, ref fx); break;
            case InputKind.SetVolume: DoVolume(ref s, in i, ref fx); break;
            case InputKind.SetShuffle: DoShuffle(ref s, in i, ref fx); break;
            case InputKind.SetRepeat: DoRepeat(ref s, in i, ref fx); break;
            case InputKind.Transfer: DoTransfer(ref s, in i, ref fx); break;
            case InputKind.TakeOver: DoTakeOver(ref s, in i, ref fx); break;
            case InputKind.SetMute: DoMute(ref s, in i, ref fx); break;
            case InputKind.Cluster: DoCluster(ref s, in i, ref fx); break;
            case InputKind.RemoteCommand: DoRemote(ref s, in i, ref fx); break;
            case InputKind.AudioSignal: DoAudio(ref s, in i, ref fx); break;
            case InputKind.Ended: DoEnded(ref s, in i, ref fx); break;
            case InputKind.Duration: DoDuration(ref s, in i, ref fx); break;
            case InputKind.Format: DoFormat(ref s, in i); break;
            case InputKind.Recovery: DoRecovery(ref s, in i); break;
            case InputKind.TransferDone: DoTransferDone(ref s, in i, ref fx); break;
            case InputKind.PutStateSent: Ownership.PutSent(ref s.Own, (uint)i.IntArg, i.LongArg != 0); break;
            case InputKind.PutStateVerdict: DoVerdict(ref s, in i); break;
            case InputKind.DeviceLost: DoDeviceLost(ref s, ref fx); break;
            case InputKind.Release: DoRelease(ref s, in i, ref fx); break;
            case InputKind.Stop: DoStop(ref s, (StopReason)i.IntArg, ref fx); break;
            case InputKind.Suspend: DoSuspend(ref s, in i, ref fx); break;
            case InputKind.Resume_: DoWake(ref s, in i, ref fx); break;
            case InputKind.Tick: DoTick(ref s, in i, ref fx); break;
            case InputKind.LiveReport: DoLiveReport(ref s, in i, ref fx); break;
            case InputKind.GoLive: DoGoLive(ref s, in i, ref fx); break;
            case InputKind.RemoteVolume: DoRemoteVolume(ref s, in i, ref fx); break;
            case InputKind.QueueChanged: DoQueueChanged(ref s, ref fx); break;
            case InputKind.VideoPlacement: DoVideoPlacement(ref s, in i, ref fx); break;
            case InputKind.VideoScreen: DoVideoScreen(ref s, in i, ref fx); break;
            case InputKind.VideoFacts: DoVideoFacts(ref s, in i, ref fx); break;
            case InputKind.Restore: DoRestore(ref s, in i, ref fx); break;
            case InputKind.Autoplayed: DoAutoplayed(ref s, in i, ref fx); break;
            case InputKind.AutoplayPaged: DoAutoplayPaged(ref s, in i, ref fx); break;
            case InputKind.SessionOnline: DoSessionOnline(ref s, ref fx); break;
            case InputKind.ContextPages: DoContextPages(ref s, in i, ref fx); break;
            case InputKind.ContextLocks: DoContextLocks(ref s, in i, ref fx); break;
            case InputKind.Paged: DoPaged(ref s, in i, ref fx); break;
            case InputKind.QueueToOwner: DoQueueToOwner(ref s, in i, ref fx); break;
            case InputKind.SwitchContext: DoSwitchContext(ref s, in i, ref fx); break;
            case InputKind.Recursor: DoRecursor(ref s, in i, ref fx); break;
            case InputKind.PrepareLost: DoPrepareLost(ref s, in i, ref fx); break;
            case InputKind.ScrubBegin: DoScrubBegin(ref s, in i, ref fx); break;
            case InputKind.ScrubMove: DoScrubMove(ref s, in i, ref fx); break;
            case InputKind.ScrubEnd: DoScrubEnd(ref s, in i, ref fx); break;
            case InputKind.ScrubCancel: DoScrubCancel(ref s, ref fx); break;
            case InputKind.EndHold: DoEndHold(ref s, in i, ref fx); break;
            case InputKind.DjJump: DoDjJump(ref s, in i, ref fx); break;
            default: break;
        }
        if (s.Hold != EndHold.None) HoldInvariant(ref s);
        // The restriction bits die with the foreign owner's tenure, whichever path ended it (a cluster, a takeover, a
        // claim by a local play, a lost device): no stale bit survives in the state (CanSkipPrev & co gate on the owner too).
        if (s.Own.Kind != Owner.Foreign && (s.NoNext | s.NoPrev | s.NoSeek))
        {
            s.NoNext = s.NoPrev = s.NoSeek = false;
            LogRestrictions(false, false, false, s.Own.Kind);
        }
    }

    /// <summary>The mirrored restriction bits changed (on change only): "why is Previous grey?" is answerable from the log.</summary>
    static void LogRestrictions(bool noPrev, bool noNext, bool noSeek, Owner owner)
        => Log.Info("playback", "restrictions noPrev=" + (noPrev ? "1" : "0") + " noNext=" + (noNext ? "1" : "0")
            + " noSeek=" + (noSeek ? "1" : "0") + " owner=" + owner);

    /// <summary>A verb the owner's restriction refused: the verb, the bit and the owner.</summary>
    static void LogRestricted(string verb, string bit, in State s)
        => Log.Info("playback", "restricted " + verb + " refused: " + bit + " owner=" + s.Own.Kind);

    // ── 9.1 transport ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Does <paramref name="row"/> name <paramref name="id"/>? False for no row, a slot past the table, or a
    /// slot from a retired scope that now reads another identity — every case the host must re-resolve.
    /// <see cref="EntityRef.Id"/> already guards a slot past its table's end (returns <c>default</c>, never throws),
    /// so nothing here needs to re-check the table count.</summary>
    public static bool RowNamesId(EntityRef row, EntityId id) => !row.IsNone && !id.IsEmpty && row.Id.Equals(id);

    static void DoPlay(ref State s, in Input i, ref Effects fx)
    {
        var cause = (ClaimCause)(byte)(i.LongArg & 0xFF);
        bool paused = (i.LongArg & Input.PausedBit) != 0;
        bool inbound = cause >= ClaimCause.InboundPlay;
        bool here = !inbound && (i.LongArg & Input.HereBit) != 0;

        // Forwarding: while another device owns playback, a local Play is a PLAY COMMAND to that device, not a load
        // here. This is the routing rule, and it reads the ownership verdict — never a raw cluster id. An INBOUND load
        // that raced a takeover is simply stale: it is nobody's command to forward. A file on this PC (HereBit) is the
        // exception: no other device can open it, so the play claims playback here (the owner stops once the server
        // adopts the claim, as after a takeover).
        if (!s.RoutesLocal && !here)
        {
            // Not a bare `play` (a RESUME on the owner): the desktop `play` envelope naming the context and the row, so
            // the phone starts what was clicked here (0.2.9 parity; user report 2026-09-16 "it does not start playing").
            if (!inbound) ForwardPlay(ref s, in i, ref fx);
            return;
        }

        EntityRef row = i.Row;
        EntityId id = i.Id;
        QueueCursor cursor = i.Cursor;
        int fromMs = i.IntArg;
        // A clicked row the catalog has RULED dead starts the context at the next playable row instead: the greyed row
        // stays where it was clicked, and the listener hears the list rather than a parked "0:00". Only when the cursor
        // names that row in the live queue (a queue the reducer has not been handed yet is not walked), never for the
        // row already on the deck (a Retry re-issues exactly that row and must keep meaning "try it again"), and never
        // past the end: with nothing playable after it the dead row loads, fails and parks with Retry, as a lone one does.
        if (!cursor.IsNone && Entities.Current is not null && Queue.RefAt(in cursor) == row
            && !(row == s.Current && cursor == s.Cursor) && !RowPlayable(row))
        {
            int at = Queue.NextPlayable(Queue.Rows, default(LiveRows), cursor.Index, forward: true, wrap: false, AutoplayAllowed(in s));
            if (at >= 0) { cursor = Queue.CursorOf(at); row = Queue.RefAt(at); id = row.Id; fromMs = 0; }
        }

        // A4: claiming the row currently MIRRORED from a foreign device — it has no cursor of its own (nothing local
        // ever queued it) — is a TAKEOVER, not an ordinary click: the context is the owner's, already painted into
        // `s.Context` by the mirror, never the click's own (possibly stale) `i.Context`, and the host re-seeds
        // prev/next + cursor atomically (fx.TakeoverSeed) once this Step lands.
        bool takeover = s.Cursor.IsNone && !id.IsEmpty && id.Equals(s.CurrentId);
        EntityId context = takeover && !s.Context.IsEmpty ? s.Context : i.Context;

        long activeSince = s.Own.Kind == Owner.Us && s.StartedPlayingAtMs > 0 ? s.StartedPlayingAtMs : i.NowMs;
        Owner ownerBefore = s.Own.Kind;
        OwnerFx claimFx = Ownership.Claim(ref s.Own, cause, ++s.PublishSeq, activeSince, i.NowMs, acknowledged: true);
        Capture.Decision(CaptureKind.OwnershipTransition, inbound ? 0 : Capture.AmbientUiCauseId, claimFx,
            ownerBefore, s.Own.Kind, reason: Capture.Enabled ? cause.ToString() : null);
        ReportEnd(ref s, ref fx, inbound ? PlayReason.Remote : PlayReason.ClickRow, s.Position(i.NowMs));
        if (!context.Equals(s.Context)) ResetRefill(ref s);
        if (!context.Equals(s.Locks.Context)) ReleaseLocks(ref s);   // another context: the user's own shuffle and repeat come back
        s.Context = context;
        s.StartedPlayingAtMs = activeSince;
        s.HasBeenPlayingForMs = 0;
        s.AutoSkips = 0;                                  // a chosen row is a fresh intent: the guard starts over
        PlayableKind kind = i.PlayKind == PlayableKind.Audio ? DeckKind(in s, row) : i.PlayKind;
        // A play that ASKED for video (a controller's single-track video play, a "watch" click) is the video mode: the wish
        // sticks for the rows after it, and the shell opens the surface to show it.
        if (kind == PlayableKind.Video && i.PlayKind == PlayableKind.Video) VideoMode(ref s, ref fx, on: true);
        PutOnDeck(ref s, in i, row, id, cursor, kind, fromMs, paused);
        s.StartReason = inbound ? PlayReason.Remote : PlayReason.ClickRow;
        EmitLoad(ref s, ref fx, LoadOrigin.Claim, paused, (i.LongArg & Input.ExplicitPositionBit) != 0);
        if (!id.IsEmpty && !RowNamesId(row, id)) { fx.Fetch = true; fx.FetchId = id; fx.FetchEpoch = s.Epoch; }
        if (takeover) fx.TakeoverSeed = true;
        fx.Snapshot = true;
    }

    /// <summary>Next / Previous, and the natural end (<paramref name="why"/> = <see cref="PlayReason.TrackDone"/>).
    /// TEN CLICKS ARE TEN STEPS AND ONE LOAD (C3): each one moves the cursor synchronously — which is what answers the
    /// click inside the frame — and rewrites the same <see cref="Effects.Load"/> slot, so the shell opens exactly one
    /// stream, for the LAST epoch. <paramref name="jumpTo"/> is a controller's named row (a skip_next carrying a track,
    /// <see cref="Queue.SkipTarget"/>): the cursor lands THERE instead of one row on, the rows between staying behind it.</summary>
    static void Advance(ref State s, in Input i, ref Effects fx, bool forward, PlayReason why, int jumpTo = -1)
    {
        // the owner's restriction (the cluster said so) refuses the SKIP; a natural end is never a skip
        if (why != PlayReason.TrackDone && (forward ? s.NextRestricted : s.PrevRestricted))
        {
            fx.Refused = forward ? Refusal.NoNext : Refusal.NoPrev;
            LogRestricted(forward ? "next" : "prev", forward ? "noNext" : "noPrev", in s);
            return;
        }
        if (!s.RoutesLocal) { Forward(ref s, forward ? RemoteCmd.SkipNext : RemoteCmd.SkipPrev, ref fx, 0, false); return; }
        // the end hold: the row already ENDED, so Next (no row named) is the natural end's advance it deferred; Previous and a named row
        // end the hold and run as on any paused row
        if (s.Hold != EndHold.None)
        {
            s.Hold = EndHold.None;
            if (forward && jumpTo < 0) why = PlayReason.TrackDone;
        }
        bool natural = why == PlayReason.TrackDone;
        // An AI DJ narration current: Next goes to the track after it, or past it once it started under the voice (one skip ends both,
        // plan-dj §1.8); Previous restarts the track it belongs to (`skipping_*_past_track=resume`). A natural end is the plain walk.
        if (!natural && jumpTo < 0 && s.ClipCurrent
            && Dj.NarrationSkipTarget(Queue.Rows, s.Cursor.Index, forward, s.TargetUnder) is var spoken and >= 0)
        {
            LandPastNarration(ref s, in i, ref fx, spoken, why);
            return;
        }

        // Repeat-one re-plays the same row on its NATURAL end: the one place the cursor stands still under a transport
        // verb. A MANUAL Next moves on and turns repeat-one off, leaving repeat-context on (#215; librespot "when we skip in
        // repeat track, we don't repeat the current track anymore", connect/src/state/tracks.rs:106-109; ncspot drops to
        // repeat-playlist, src/queue.rs:374-378): the listener asked for another song. An explicit Previous past the first
        // three seconds restarts the row instead of stepping back (librespot spirc.rs:1747-1766, go-librespot
        // daemon/controls.go:1034-1037, librespot-java Player.java:646-662: 3 s).
        if (jumpTo >= 0 && !(forward && default(LiveRows).IsPlayable(jumpTo))) jumpTo = -1;   // a dead named row: the plain walk
        if (forward && s.Repeat == RepeatMode.Track && s.HasCurrent)
        {
            if (natural && jumpTo < 0)
            {
                ReportEnd(ref s, ref fx, why, s.DurationMs > 0 ? s.DurationMs : s.Position(i.NowMs));
                PutOnDeck(ref s, in i, s.Current, s.CurrentId, s.Cursor, s.Kind, 0, paused: false);
                s.StartReason = why;
                EmitLoad(ref s, ref fx, LoadOrigin.Advance, paused: false);
                return;
            }
            if (!natural) s.Repeat = RepeatMode.Context;   // announced by the load below (EmitLoad) or the end of the queue
        }
        if (!forward && s.Phase != Phase.Idle && s.Position(i.NowMs) > RestartWindowMs) { Restart(ref s, in i, ref fx, why); return; }

        // The walk steps past every row the catalog has ruled dead (`RowPlayable`): the deck never lands on a row whose
        // load can only fail, in either direction, and a context whose remaining rows are all dead has run out exactly
        // like one with none left. Under repeat-context (and no page still to fetch: a context with a page pages
        // first, or the rows past its first page would never play, G-242) the walk wraps to the first row the CONTEXT
        // provided (`Queue.WrapIndex`) and the rows after it become the next lap, the context alone (`Effects.Lap`): a
        // consumed queued or autoplay row must not replay. An autoplay row is landed on only while autoplay may continue
        // the context (`AutoplayAllowed`, #215).
        bool wrap = forward && s.Repeat == RepeatMode.Context && !s.MorePages;
        int from = s.Cursor.Index;
        int at = jumpTo >= 0 ? jumpTo : Queue.NextPlayable(Queue.Rows, default(LiveRows), from, forward, wrap, AutoplayAllowed(in s), Queue.ContextStart);
        if (at < 0 && !forward && s.HasCurrent)
        {
            // Previous on the context's first row: repeat-context goes round to its last row (librespot-java
            // StateWrapper.java:1312-1314, ncspot src/queue.rs:402-412); otherwise the row starts again (go-librespot
            // daemon/controls.go:1048-1067, librespot-java StateWrapper.java:1316, psst queue.rs:124-131).
            int last = s.Repeat == RepeatMode.Context && !s.MorePages ? Queue.LastContextRow(Queue.Rows, default(LiveRows), Queue.ContextStart) : -1;
            if (last <= from)
            {
                // A deck no host holds (Idle: stopped, released, lost; Ended: the queue ran out) has nothing live to rewind:
                // Restart would only re-park it at 0:00, which it already shows, and the press would do nothing while
                // CanSkipPrev offers it. "Start this row again" there is the row itself, played from its start: the same
                // load Previous makes on any other row of an idle deck (the walk below), only aimed at the current row.
                if (s.Phase is Phase.Idle or Phase.Ended) { ReplayFromStart(ref s, in i, ref fx, why); return; }
                Restart(ref s, in i, ref fx, why);
                return;
            }
            at = last;
        }
        if (at < 0)
        {
            if (!forward) return;                     // nothing on the deck to restart
            if (!wrap) { EndOfContext(ref s, in i, ref fx, why); return; }
            EndOfQueue(ref s, in i, ref fx, why);        // repeat-context with nothing playable anywhere in it
            return;
        }
        if (wrap && at <= from) fx.Lap = true;
        QueueCursor cursor = Queue.CursorOf(at);
        EntityRef row = Queue.RefAt(at);

        ReportEnd(ref s, ref fx, why, natural && s.DurationMs > 0 ? s.DurationMs : s.Position(i.NowMs));
        PutOnDeck(ref s, in i, row, row.Id, cursor, DeckKind(in s, row), 0, paused: false);
        s.StartReason = why;
        EmitLoad(ref s, ref fx, LoadOrigin.Advance, paused: false);
        fx.Snapshot = true;
    }

    /// <summary>May the end of the context continue into autoplay? Only with repeat OFF (repeat-context wraps and
    /// repeat-track replays, never a suggestion: librespot connect/src/state/tracks.rs:298-310; go-librespot
    /// daemon/controls.go:1164-1176; librespot-java StateWrapper.java:1283-1291) and with the Autoplay setting on
    /// (Spotify's "Autoplay", default on; librespot-java <c>player.autoplayEnabled</c> default true, go-librespot
    /// <c>disable_autoplay</c> default false). #215.</summary>
    public static bool AutoplayAllowed(in State s)
        => s.Repeat == RepeatMode.Off && Platform.Settings.Get(Platform.Keys.AutoplayEnabled) && !Dj.RefusesAutoplay(s.Context);

    /// <summary>How far into a row Previous still means "previous" rather than "start this one again".</summary>
    public const int RestartWindowMs = 3_000;

    /// <summary>Previous on the first row of a deck no host holds (<see cref="Phase.Idle"/> / <see cref="Phase.Ended"/>): load the
    /// current row and play it from 0:00 (an episode too: a restart is the start, not where it was left).</summary>
    static void ReplayFromStart(ref State s, in Input i, ref Effects fx, PlayReason why)
    {
        ReportEnd(ref s, ref fx, why, s.Position(i.NowMs));
        PutOnDeck(ref s, in i, s.Current, s.CurrentId, s.Cursor, DeckKind(in s, s.Current), 0, paused: false);
        s.StartReason = why;
        EmitLoad(ref s, ref fx, LoadOrigin.Advance, paused: false, explicitPosition: true);
        fx.Snapshot = true;
    }

    static void Restart(ref State s, in Input i, ref Effects fx, PlayReason why)
    {
        if (s.Parked) { s.PosMs = 0; s.PosQpc = i.NowMs; fx.SmtcTimeline = true; return; }   // nothing live to seek
        bool registered = s.ReportOpen;
        ReportEnd(ref s, ref fx, why, s.Position(i.NowMs));
        EmitSeek(ref s, ref fx, 0, i.NowMs);                 // the one seek emitter: bumps the generation, announces, arms the OS timeline
        if (registered) ReportStart(ref s, ref fx, why, 0);   // the same row, played again, is a new registration
    }

    /// <summary>THE one local-seek emitter (U-1, V-PA2): <see cref="DoSeek"/> and <see cref="Restart"/> both go through it, so
    /// EVERY local seek bumps the generation the pump stamps on its reports and is posted under the LOAD epoch — a transport
    /// epoch (what these used to carry) never matched <see cref="State.LoadEpoch"/>, and the pump's <c>Seeked</c> was dropped.</summary>
    /// <param name="scrubRelease">The seek IS an audible scrub's release (V-PA5): the pump holds the main voice, so the release replaces
    /// the plain seek — <see cref="Effects.ScrubEnd"/> is set INSTEAD of <see cref="Effects.Seek"/> (an earlier seek in this drain is
    /// superseded by the very generation this one mints), and both read the same target / epoch / generation slots.</param>
    static void EmitSeek(ref State s, ref Effects fx, int ms, long nowMs, bool scrubRelease = false)
    {
        s.Hold = EndHold.None;                           // a seek ends the end hold: the row plays on from where it landed, as any paused row
        s.PosMs = ms;
        s.PosQpc = nowMs;
        s.SeekGen++;
        Bump(ref s);
        if (scrubRelease) { fx.Seek = false; fx.ScrubEnd = true; }
        else fx.Seek = true;
        fx.SeekMs = ms;
        fx.SeekEpoch = s.LoadEpoch;
        fx.SeekGen = s.SeekGen;
        Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        fx.SmtcTimeline = true;
    }

    /// <summary>Nothing more to play: the phase ends, the host stops, and the deck parks at the row's start so a play
    /// press replays it rather than resuming a session that ended.</summary>
    static void EndOfQueue(ref State s, in Input i, ref Effects fx, PlayReason why)
    {
        ReportEnd(ref s, ref fx, why, why == PlayReason.TrackDone && s.DurationMs > 0 ? s.DurationMs : s.Position(i.NowMs));
        s.Phase = Phase.Ended;
        s.Buffering = false;
        s.PosMs = 0;
        s.PosQpc = i.NowMs;
        s.Parked = true;
        s.EndingSoon = false;
        s.NextId = default;
        s.NextArmed = false;
        Bump(ref s);
        s.LoadEpoch = s.Epoch;
        fx.Load = false;                                 // a load earlier in this drain was skipped past
        fx.PrepareNext = false;
        fx.Prefetch = false;
        fx.Stop = true;
        fx.StopWhy = StopReason.EndOfQueue;
        fx.TransportEpoch = s.Epoch;
        Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
        fx.Snapshot = true;
    }

    static void DoPause(ref State s, in Input i, ref Effects fx)
    {
        if (!s.RoutesLocal) { Forward(ref s, RemoteCmd.Pause, ref fx, 0, false); return; }
        if (s.Hold == EndHold.Counting) { s.Hold = EndHold.Waiting; return; }   // the end hold: already paused at the end; the countdown stops
        if (s.Phase is not (Phase.Playing or Phase.Loading)) return;
        s.PosMs = s.Position(i.NowMs);                   // freeze the extrapolation BEFORE the phase changes
        s.PosQpc = i.NowMs;
        s.Phase = Phase.Paused;
        Bump(ref s);
        // PAUSE NEVER RELEASES OWNERSHIP — ownership is not audibility (the 2026-09-11 rule).
        fx.PauseHost = true;
        fx.TransportEpoch = s.Epoch;
        ReportPaused(ref s, ref fx, s.PosMs);
        Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
        fx.Snapshot = true;
    }

    static void DoResume(ref State s, in Input i, ref Effects fx)
    {
        if (!s.RoutesLocal) { Forward(ref s, RemoteCmd.Resume, ref fx, 0, false); return; }
        if (!s.HasCurrent) return;
        if (s.Hold != EndHold.None) { ReleaseHold(ref s, in i, ref fx); return; }   // the end hold: play = the next row, now
        if (s.Parked || s.Phase == Phase.Ended || s.Error != Fault.None)
        {
            // Offline (8.6): a deck row that cannot play now (a restored catalogue row with no local copy) moves on to the next
            // playable row of the context; with none, nothing (the bar's primary is disabled then, PlayerBarOffline.PrimaryOf).
            bool movesOn = Playability.LocalOnly && !RowPlayable(s.Current);
            if (movesOn && NaturalNext(in s, out _).IsNone) return;
            // No host holds this row (a restore, a stop, a lost ownership, the end): resuming it is LOADING it — a
            // new playback as far as the newest-starter rule goes, so it restamps.
            //
            // A4: a MIRRORED row this session never queued (no cursor of its own) resumes as a TAKEOVER — the
            // context is the owner's, already painted into `s.Context` by the mirror, and the host re-seeds
            // prev/next + cursor atomically (fx.TakeoverSeed) once this Step lands.
            bool takeover = s.Cursor.IsNone;

            long activeSince = s.Own.Kind == Owner.Us && s.StartedPlayingAtMs > 0 ? s.StartedPlayingAtMs : i.NowMs;
            Owner resumeOwnerBefore = s.Own.Kind;
            OwnerFx resumeClaimFx = Ownership.Claim(ref s.Own, ClaimCause.UserPlay, ++s.PublishSeq, activeSince, i.NowMs, acknowledged: true);
            Capture.Decision(CaptureKind.OwnershipTransition, Capture.AmbientUiCauseId, resumeClaimFx,
                resumeOwnerBefore, s.Own.Kind, reason: nameof(ClaimCause.UserPlay));
            s.StartedPlayingAtMs = activeSince;
            s.HasBeenPlayingForMs = 0;

            // A3: a row parked within ResumeStart.ResumeEndEpsilonMs of its own end resumes into the NEXT row
            // instead of an inaudible instant at the tail (A2 stops DoTick from ratcheting a mirrored row's PosMs to
            // the duration, but a position that legitimately IS near the end must still not reload right at it).
            EntityRef row = s.Current;
            EntityId id = s.CurrentId;
            QueueCursor cursor = s.Cursor;
            int fromMs;
            ResumeStart verdict = ResumeStart.For(s.PosMs, s.DurationMs);
            if (verdict.Kind == ResumeStart.VerdictKind.StartNext)
            {
                EntityRef next = NaturalNext(in s, out QueueCursor nextCursor);
                if (!next.IsNone && s.Repeat == RepeatMode.Context && nextCursor.Index <= s.Cursor.Index) fx.Lap = true;   // a wrap: the next lap
                if (!next.IsNone) { row = next; id = next.Id; cursor = nextCursor; }
                fromMs = 0;
            }
            else fromMs = verdict.Ms;
            if (movesOn && row == s.Current)
            {
                // The next playable row of the context, from its top (the walk filters the rows that cannot play, 8.3).
                EntityRef playable = NaturalNext(in s, out QueueCursor playableCursor);
                if (s.Repeat == RepeatMode.Context && playableCursor.Index <= s.Cursor.Index) fx.Lap = true;   // a wrap: the next lap
                row = playable; id = playable.Id; cursor = playableCursor; fromMs = 0;
            }

            PutOnDeck(ref s, in i, row, id, cursor, DeckKind(in s, row), fromMs, paused: false);
            s.StartReason = PlayReason.PlayButton;
            EmitLoad(ref s, ref fx, LoadOrigin.Claim, paused: false);
            if (!id.IsEmpty && !RowNamesId(row, id)) { fx.Fetch = true; fx.FetchId = id; fx.FetchEpoch = s.Epoch; }
            if (takeover) fx.TakeoverSeed = true;
            return;
        }
        Owner resumeUserOwnerBefore = s.Own.Kind;
        StampForClaim(ref s, i.NowMs);
        OwnerFx resumeUserClaimFx = Ownership.Claim(ref s.Own, ClaimCause.UserResume, ++s.PublishSeq, s.StartedPlayingAtMs, i.NowMs, acknowledged: true);
        Capture.Decision(CaptureKind.OwnershipTransition, Capture.AmbientUiCauseId, resumeUserClaimFx,
            resumeUserOwnerBefore, s.Own.Kind, reason: nameof(ClaimCause.UserResume));
        s.PosQpc = i.NowMs;
        s.Phase = Phase.Playing;
        Bump(ref s);
        fx.ResumeHost = true;
        fx.TransportEpoch = s.Epoch;
        ReportResumed(ref s, ref fx, s.PosMs);
        Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
    }

    static void DoSeek(ref State s, in Input i, ref Effects fx)
    {
        if (!s.HasCurrent) return;
        if (s.ClipCurrent) { fx.Refused = Refusal.Narration; LogRestricted("seek", "narration", in s); return; }   // plan-dj §1.8: not in a voice
        if (s.SeekRestricted && !s.Parked && s.Error == Fault.None) { LogRestricted("seek", "noSeek", in s); return; }
        if (!s.RoutesLocal)
        {
            // U-3: the drag's drop point is painted at once and HELD against the owner's pre-seek reports (MirrorRemote),
            // stamped on the frame clock. Forward may refuse (no owner device known): nothing was sent, so nothing is held.
            int remote = SeekTarget.Clamp(i.IntArg, s.DurationMs);
            Forward(ref s, RemoteCmd.SeekTo, ref fx, remote, false);
            if (s.Own.Device != 0)
            {
                s.PosMs = remote;
                s.PosQpc = i.NowMs;
                s.RemoteSeekAtMs = Math.Max(1L, i.NowMs);
                s.RemoteSeekTargetMs = remote;
            }
            return;
        }
        int ms = SeekTarget.Clamp(i.IntArg, s.DurationMs);
        if (s.Parked || s.Error != Fault.None)
        {
            // Nothing live to seek: the parked deck just moves where its eventual load will start.
            s.PosMs = ms;
            s.PosQpc = i.NowMs;
            Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
            fx.SmtcTimeline = true;
            fx.Snapshot = true;
            return;
        }
        ReportSeeked(ref s, ref fx, s.Position(i.NowMs), ms);
        EmitSeek(ref s, ref fx, ms, i.NowMs);
    }

    // ── 9.1b the scrub gesture (D4, #167) ───────────────────────────────────────────────────────────────────────────

    /// <summary>The press. The model begins; the gesture is AUDIBLE (the pump holds the main voice and plays grains at the thumb)
    /// only for a local, playing, non-video, seekable deck — a paused deck (the device is stopped), a foreign owner (there is no
    /// local audio) and video scrub VISUALLY and commit one ordinary seek (V-PA41). The press is stamped with the load epoch so a
    /// load that replaces the row mid-drag orphans the gesture (<see cref="ScrubOrphaned"/>).</summary>
    static void DoScrubBegin(ref State s, in Input i, ref Effects fx)
    {
        var e = s.Scrub.Down(i.IntArg, i.NowMs);
        s.ScrubPosMs = i.IntArg;
        s.ScrubEpoch = s.LoadEpoch;
        bool audible = e.Begin && s.HasCurrent && s.RoutesLocal && s.Kind != PlayableKind.Video && s.Phase == Phase.Playing
                       && !s.Parked && s.Error == Fault.None && !s.SeekRestricted && !s.ClipCurrent;
        // ASSIGNED on every press, true or false: `ScrubModel.Up` leaves `Audible` set (the release arm reads it after Up) and `Down` does not
        // reset it, so a stale true would leak from the last gesture into this one. `fx.ScrubBegin` follows the same verdict, so a later
        // non-audible press in one drain also withdraws an earlier audible one's begin.
        s.Scrub.Audible = audible;
        fx.ScrubBegin = audible;
        if (audible) fx.ScrubMs = i.IntArg;
    }

    /// <summary>The pointer moved. The labels follow EVERY move (<see cref="State.ScrubPosMs"/>); the host sees at most one per
    /// <see cref="ScrubModel.CoalesceMs"/>. Only a gesture the host can act on emits: an audible one (grains) or video (keyframe
    /// previews) — a visual-only audio scrub sends nothing, and a foreign owner never hears of it (U-3: one forwarded
    /// <c>seek_to</c> at the release).</summary>
    static void DoScrubMove(ref State s, in Input i, ref Effects fx)
    {
        if (ScrubOrphaned(ref s)) return;
        var e = s.Scrub.Move(i.IntArg, i.NowMs);
        s.ScrubPosMs = i.IntArg;
        if (!e.Move || !s.RoutesLocal) return;
        if (!s.Scrub.Audible && s.Kind != PlayableKind.Video) return;
        fx.ScrubMove = true;
        fx.ScrubMs = i.IntArg;
        fx.ScrubVelocity = e.Velocity;
    }

    /// <summary>The release: ONE seek. An audible scrub's release IS the seek (V-PA5) — the pump holds the main voice, so it swaps /
    /// seeks it at the release point and <see cref="Effects.ScrubEnd"/> is set INSTEAD of <see cref="Effects.Seek"/>
    /// (<see cref="EmitSeek"/> with <c>scrubRelease</c>). Anything else — remote, video, paused, a deck that stopped being
    /// seekable mid-drag — is one ordinary <see cref="DoSeek"/>, preceded (when a voice was held) by the cancel that releases it.</summary>
    static void DoScrubEnd(ref State s, in Input i, ref Effects fx)
    {
        if (ScrubOrphaned(ref s)) return;
        bool audible = s.Scrub.Audible;
        var e = s.Scrub.Up(i.IntArg);
        s.Scrub.Audible = false;
        if (!e.Commit) return;
        if (audible && s.HasCurrent && s.RoutesLocal && s.Kind != PlayableKind.Video && !s.Parked && s.Error == Fault.None && !s.SeekRestricted)
        {
            int target = SeekTarget.Clamp(i.IntArg, s.DurationMs);
            ReportSeeked(ref s, ref fx, s.Position(i.NowMs), target);
            EmitSeek(ref s, ref fx, target, i.NowMs, scrubRelease: true);
            return;
        }
        if (audible) fx.ScrubCancel = true;               // the held voice must not outlive a release the pump will not run
        var seek = Input.Seek(i.IntArg, i.NowMs);
        DoSeek(ref s, in seek, ref fx);
    }

    /// <summary>Abandoned (a lost capture, an unmount): nothing is committed. Emitted for a gesture the host holds something for —
    /// the grain voice of an audible scrub, the muted preview of a video one. Idempotent: a cancel with no live gesture is nothing.</summary>
    static void DoScrubCancel(ref State s, ref Effects fx)
    {
        bool audible = s.Scrub.Audible;
        bool orphaned = s.ScrubEpoch != s.LoadEpoch;
        var e = s.Scrub.Cancel();
        if (e.Cancel && !orphaned && s.RoutesLocal && (audible || s.Kind == PlayableKind.Video)) fx.ScrubCancel = true;
    }

    /// <summary>A load replaced the deck row under a live gesture (an auto-advance mid-drag, a device reload): the gesture is dropped
    /// and the model returns to Idle, so its release can never seek a row it never scrubbed. The pump's session went with the load.</summary>
    static bool ScrubOrphaned(ref State s)
    {
        if (s.Scrub.Current == ScrubModel.State.Idle || s.ScrubEpoch == s.LoadEpoch) return false;
        s.Scrub.Cancel();
        return true;
    }

    static void DoVolume(ref State s, in Input i, ref Effects fx)
    {
        int wire = Math.Clamp(i.IntArg, 0, MaxWireVolume);
        if (!s.RoutesLocal)
        {
            // The slider follows the ACTIVE device: while a phone owns playback, dragging it is a volume PUT to the
            // phone (its own route, not a player command) and our own sink is untouched. The slider moves at once; the
            // phone's next cluster confirms it. An owner whose volume cannot be set gets no PUT at all (its rail is
            // disabled; a key, a wheel or a mute lands here and is refused, and the host says why).
            if (s.VolumeFixed) { fx.Refused = Refusal.VolumeFixed; return; }
            Forward(ref s, RemoteCmd.Unknown, ref fx, wire, false);
            if (fx.SendRemote) { fx.RemoteIsVolume = true; s.MirrorVolume = wire / (float)MaxWireVolume; }
            return;
        }
        float v = wire / (float)MaxWireVolume;
        UnmuteSinkForRaise(ref s, ref fx, wire);
        if (Math.Abs(v - s.Volume) * MaxWireVolume < 1f) return;
        s.Volume = v;
        MarkVolumeDirty(ref s, i.NowMs);
        Bump(ref s);
        fx.Volume = true;
        fx.VolumeValue = v;
        fx.VolumeEpoch = s.Epoch;
        Announce(ref s, ref fx, PublishReason.VolumeChanged);
        fx.Snapshot = true;
    }

    /// <summary>A volume raised above the mute floor while the sink is muted un-mutes the sink: the slider moving up is the
    /// listener asking to hear it (U-4). The mute glyph and the audio never disagree about who is silent.</summary>
    static void UnmuteSinkForRaise(ref State s, ref Effects fx, int wire)
    {
        if (!s.SinkMuted || wire <= Input.WireVolume(MuteFloor)) return;
        fx.Mute = true;
        fx.MuteOn = false;
        s.SinkMuted = false;
    }

    /// <summary>How long a changed volume waits before it is written to the registry (the first change starts the clock; the
    /// ticker closes it): a drag costs about one write per tick, not one per drain (V-1).</summary>
    public const int VolumePersistDebounceMs = 500;

    /// <summary>Mark the volume as changed-but-not-persisted. The FIRST change since the last write starts the debounce.
    /// <c>Math.Max(1, …)</c> because 0 means "clean" and a test clock may read 0.</summary>
    static void MarkVolumeDirty(ref State s, long nowMs)
    {
        if (s.VolumeDirtySinceMs == 0) s.VolumeDirtySinceMs = Math.Max(1L, nowMs);
    }

    /// <summary>Shuffle on/off. Locally it is not a flag but an ORDER (G-080): the rows ahead of the cursor are shuffled,
    /// or put back in the context's own order, by the host (<see cref="Effects.Reorder"/>) — unless the input says the
    /// queue was already built in that order (<see cref="Input.ShuffleOrdered"/>).</summary>
    static void DoShuffle(ref State s, in Input i, ref Effects fx)
    {
        bool on = (i.IntArg & 1) != 0;
        if (!s.RoutesLocal)
        {
            // A foreign DJ forbids the toggle (its dj-disallow): nothing is sent that it would refuse.
            if (s.Own.Kind == Owner.Foreign && (s.MirrorLocks & ToggleLock.Shuffle) != 0) { fx.Refused = Refusal.ContextLocked; return; }
            Forward(ref s, RemoteCmd.SetShufflingContext, ref fx, 0, on);
            return;
        }
        // The context forbids the toggle (the DJ): a click or a controller's set_shuffling_context changes nothing. The host's own
        // statement of the order it built (ShuffleOrderedBit) is a fact, not a toggle.
        if (s.ShuffleLocked && (i.IntArg & Input.ShuffleOrderedBit) == 0) { if (s.Shuffle != on) fx.Refused = Refusal.ContextLocked; return; }
        if (s.Shuffle == on) return;
        s.Shuffle = on;
        Bump(ref s);
        if ((i.IntArg & Input.ShuffleOrderedBit) == 0) { fx.Reorder = true; fx.ReorderShuffle = on; }
        Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        fx.Snapshot = true;
    }

    static void DoRepeat(ref State s, in Input i, ref Effects fx)
    {
        var mode = (RepeatMode)i.IntArg;
        if (!s.RoutesLocal)
        {
            // The wire carries TWO flags, not one mode: repeat-track and repeat-context, and the owner keeps whichever one a
            // verb does not name. One verb left it stuck (Track then Off sent only set_repeating_context false: the owner
            // kept repeating the track). So the COMPLETE mode is forwarded, both flags (docs/plans/wavee-playback-arbitration-
            // rules.md "Shuffle / Repeat"): RemoteArg = 1 + the mode, which the host spells as the two verbs (#215).
            // A foreign DJ forbids turning either repeat on (its dj-disallow): nothing is sent that it would refuse.
            if (s.Own.Kind == Owner.Foreign && mode != RepeatMode.Off
                && (s.MirrorLocks & (mode == RepeatMode.Track ? ToggleLock.RepeatTrack : ToggleLock.RepeatContext)) != 0)
            { fx.Refused = Refusal.ContextLocked; return; }
            Forward(ref s, RemoteCmd.SetRepeatingContext, ref fx, 1 + (long)mode, mode != RepeatMode.Off);
            return;
        }
        if (s.Repeat == mode) return;
        if (mode == RepeatMode.Track && s.Narrating) { fx.Refused = Refusal.Narration; return; }   // plan-dj §1.8: not while the DJ talks
        if (s.RepeatLocked(mode)) { fx.Refused = Refusal.ContextLocked; return; }   // the context forbids it (the DJ)
        s.Repeat = mode;
        Bump(ref s);
        ArmNext(ref s, ref fx);                          // repeat changes what a natural end continues into
        CheckRefill(ref s, ref fx);
        Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        fx.Snapshot = true;
    }

    // ── 9.2 the pump's reports (C4: everything older than the load epoch is dropped) ─────────────────────────────────

    /// <summary>How far behind the running extrapolation a <see cref="AudioSignal.Position"/> may land and still be held as clock
    /// jitter rather than adopted (a playing, unbuffered deck only). Small on purpose: every report carries the instant it was
    /// true, so anything further back is a real correction, and a clock drifting slower than the frame clock is re-anchored
    /// once it has drifted this far.</summary>
    public const int PositionJitterMs = 50;

    static void DoAudio(ref State s, in Input i, ref Effects fx)
    {
        if (i.Epoch != s.LoadEpoch) return;              // stale — the click that started this was superseded
        switch ((AudioSignal)i.IntArg)
        {
            case AudioSignal.Started:
                s.Phase = Phase.Playing;
                s.Buffering = false;
                s.Error = Fault.None;
                s.AutoSkips = 0;                          // audio is out: the dead-row run, if any, is over
                // A Started from an older seek generation while a newer seek is still in flight carries a pre-drop
                // position: adopting it would step the thumb back over the drop point (the Seeked will place it).
                if (i.Gen == s.SeekGen || s.LastSeekLandedGen == s.SeekGen)
                {
                    s.PosMs = (int)i.LongArg;
                    s.PosQpc = i.NowMs;
                }
                Bump(ref s);
                ReportStart(ref s, ref fx, s.StartReason, s.PosMs);   // once per row: a reload's Started finds it open
                Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
                fx.Smtc = true;
                fx.SmtcEpoch = s.Epoch;
                break;

            case AudioSignal.Position:
                // A report stamped with an older seek generation predates the user's last drop point: it would drag the
                // playhead back over it (U-1, V-PA2).
                if (i.Gen != s.SeekGen) break;
                // i.NowMs is the instant the position was TRUE (a video report carries its clock sample's), so the anchor below
                // corrects the playhead rather than restarting it from a stale value. A report a hair BEHIND the running
                // extrapolation is clock jitter, not news: adopting it would tick the thumb backwards.
                if (s.Phase == Phase.Playing && !s.Buffering && s.Position(i.NowMs) - i.LongArg is > 0 and <= PositionJitterMs) break;
                // NOT an epoch bump: a position report changes nothing a shell is doing (C4), and bumping here would
                // cancel the very load that is reporting. This is the ~5 Hz path — it must stay effect-light.
                s.PosMs = (int)i.LongArg;
                s.PosQpc = i.NowMs;
                fx.SmtcTimeline = true;
                if (s.CurrentId.Kind == EntityKind.Episode && s.DurationMs > 0
                    && (s.DurationMs - s.PosMs) / s.ContentRate <= 30_000)
                    DoEndingSoon(ref s, ref fx);
                break;

            case AudioSignal.Buffering:
                if (s.Buffering) break;
                s.PosMs = s.Position(i.NowMs);                // freeze the playhead on the edge: Position() holds it while refilling (U-5)
                s.PosQpc = i.NowMs;
                s.Buffering = true;
                break;

            case AudioSignal.Buffered:
                if (!s.Buffering) break;
                s.Buffering = false;
                s.Recovery = RecoveryKind.None;
                s.PosQpc = i.NowMs;
                break;

            case AudioSignal.Seeked:
                if (i.Gen != s.SeekGen) break;                // a newer seek is already in flight: its own Seeked is the one that lands
                s.PosMs = (int)i.LongArg;
                s.PosQpc = i.NowMs;
                s.LastSeekLandedGen = i.Gen;
                fx.SmtcTimeline = true;
                break;

            case AudioSignal.Paused:
                if (s.Phase == Phase.Playing)
                {
                    s.PosMs = s.Position(i.NowMs);
                    s.PosQpc = i.NowMs;
                    s.Phase = Phase.Paused;
                    ReportPaused(ref s, ref fx, s.PosMs);          // the host paused on its own (a device, a focus loss)
                }
                fx.Smtc = true;
                fx.SmtcEpoch = s.Epoch;
                break;

            case AudioSignal.Resumed:
                if (s.Phase == Phase.Paused) { s.PosQpc = i.NowMs; s.Phase = Phase.Playing; }
                fx.Smtc = true;
                fx.SmtcEpoch = s.Epoch;
                break;

            case AudioSignal.MixSpeed:
            {
                double speed = BitConverter.Int64BitsToDouble(i.LongArg);
                if (!double.IsFinite(speed) || speed <= 0) break;
                // Re-anchor the playhead at the old pace before the new one applies, then state the step on the wire (each one a PUT,
                // as the official player publishes every 0.005 step).
                s.PosMs = s.Position(i.NowMs);
                s.PosQpc = i.NowMs;
                s.MixSpeed = speed;
                s.MixSpeedEpoch = s.LoadEpoch;
                if (s.IsPlaying) Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
                fx.Smtc = true;
                fx.SmtcEpoch = s.Epoch;
                break;
            }

            case AudioSignal.Duration:
                s.DurationMs = (int)i.LongArg;
                fx.Smtc = true;
                fx.SmtcEpoch = s.Epoch;
                break;

            case AudioSignal.Failed:
            {
                var fault = (Fault)Math.Clamp(i.LongArg, 0, (long)Fault.Unsupported);
                // A video load gets its retry and then falls back to audio at the carried position (G-142).
                if (s.Kind == PlayableKind.Video && s.RoutesLocal) { DoVideoFault(ref s, in i, ref fx, retry: true, fault); break; }
                // A row the deck ADVANCED onto on its own — a natural end, a Next — whose fault is terminal for the row
                // is stepped past like a dead disc in a changer: the next playable row loads in this same drain (the
                // same Advance a natural end runs, so it too skips ruled-dead rows, pages, autoplays or ends), the
                // skipped identity is surfaced for a toast, and the bounded guard keeps a broken context from spinning.
                // A row the listener chose, a session-level fault, repeat-one and a tripped guard park below, with Retry.
                if (s.RoutesLocal && AutoSkip.Skips(fault, s.LoadWhy, s.Repeat == RepeatMode.Track, s.AutoSkips))
                {
                    s.AutoSkips++;
                    fx.SkippedUnavailable = true;
                    fx.SkippedId = s.CurrentId;
                    ReportEnd(ref s, ref fx, PlayReason.TrackError, s.Position(i.NowMs));
                    Advance(ref s, in i, ref fx, forward: true, PlayReason.TrackDone);
                    break;
                }
                // The load is dead. Keep the row on the deck so the bar can say WHAT failed, drop to Paused, and
                // release nothing: a failed load is not a transfer.
                ReportEnd(ref s, ref fx, PlayReason.TrackError, s.Position(i.NowMs));
                s.Phase = Phase.Paused;
                s.Buffering = false;
                s.Error = fault == Fault.None ? Fault.Unknown : fault;
                s.Parked = true;
                s.EndingSoon = false;
                s.NextId = default;
                s.NextArmed = false;
                Bump(ref s);
                fx.Stop = true;
                fx.StopWhy = StopReason.Failed;
                fx.TransportEpoch = s.Epoch;
                Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
                fx.Smtc = true;
                fx.SmtcEpoch = s.Epoch;
                break;
            }

            case AudioSignal.Stopped:
                if (s.Phase is Phase.Playing or Phase.Loading) { s.Phase = Phase.Paused; Bump(ref s); }
                break;

            case AudioSignal.HandedOff: DoHandedOff(ref s, in i, ref fx); break;
            case AudioSignal.EndingSoon: DoEndingSoon(ref s, ref fx); break;
            case AudioSignal.DeviceReload: DoDeviceReload(ref s, in i, ref fx); break;

            case AudioSignal.VideoUnavailable:
                if (s.Kind == PlayableKind.Video && s.RoutesLocal) DoVideoFault(ref s, in i, ref fx, retry: false, Fault.Unavailable);
                break;

            case AudioSignal.TargetStarted:
                // The talk-over's track sounds under the voice: the narration restrictions lift and the PUT says so (plan-dj §1.6:
                // one PutState moves the target out of next_tracks, the narration still current).
                if (!s.ClipCurrent || s.TargetUnder) break;
                s.TargetUnder = true;
                Bump(ref s);
                Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
                fx.Snapshot = true;
                break;
        }
    }

    /// <summary>The stream ran out with NOTHING prepared — the hard-cut fallback of D4 (a prepared row arrives as
    /// <see cref="AudioSignal.HandedOff"/> instead). Advancing INLINE (rather than posting a second input) still matters:
    /// the next Load lands in the SAME drain, so the pump is asked for it before the frame ends.</summary>
    static void DoEnded(ref State s, in Input i, ref Effects fx)
    {
        if (i.Epoch != s.LoadEpoch) return;
        s.HasBeenPlayingForMs += Math.Max(0, i.NowMs - s.PosQpc);
        // THE END HOLD'S ONE BRANCH (Playback.EndHold.cs): a music video's natural end in full screen waits for the card's countdown.
        // Every other end (audio, a video outside full screen, the last row, the setting off) is today's advance, unchanged.
        if (HoldsEnd(in s)) { TakeHold(ref s, in i, ref fx); return; }
        Advance(ref s, in i, ref fx, forward: true, PlayReason.TrackDone);
    }

    static void DoDuration(ref State s, in Input i, ref Effects fx)
    {
        if (i.Epoch != s.LoadEpoch || s.DurationMs == i.IntArg) return;
        s.DurationMs = i.IntArg;
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
    }

    static void DoFormat(ref State s, in Input i)
    {
        if (i.Epoch != s.LoadEpoch) return;
        s.StreamFormat = new StringId((int)i.LongArg);
    }

    static void DoRecovery(ref State s, in Input i)
    {
        if (i.Epoch != s.LoadEpoch) return;
        s.Recovery = (RecoveryKind)i.IntArg;
    }

    // ── 9.3 the connect fold (C5) ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>One cluster — a dealer push, or the RESPONSE to one of our put-states. The ownership fold decides
    /// first and its verdict gates everything after it: a frame it DROPS changes nothing at all (the fence rule), and
    /// a frame that takes playback away stops the host in the same Step.
    ///
    /// <para><b>ONE CLUSTER IS ONE TRANSITION, SO IT IS ONE EPOCH BUMP</b> (C4). This used to bump twice — once for
    /// the stop and once again for the owner change — which left <see cref="State.LoadEpoch"/>, and every effect
    /// slot stamped before the second bump, an epoch BEHIND the state that produced them. A shell then held work
    /// tagged with an epoch the core had already moved past: the stop carried epoch n while the state said n+1, and
    /// the drop test every pump report goes through compared against a number that no longer matched anything. The
    /// order below is therefore fixed: decide, bump ONCE, then stamp every slot with that one epoch.</para></summary>
    static void DoCluster(ref State s, in Input i, ref Effects fx)
    {
        Owner before = s.Own.Kind;
        OwnerFx owner = Ownership.Fold(ref s.Own, in i.Frame, s.Us);
        if (i.Frame.AckId != 0)
        {
            // U-3: the ack is recorded but does NOT end the optimistic remote-seek hold. A newer ack says the owner applied
            // SOME command of ours — a pause or a volume step acked before the seek lands would otherwise release the hold
            // onto a pre-seek echo and snap the thumb back. The hold ends on tolerance (the owner reached the target) or
            // on expiry (DoClusterApply), which covers a refused or clamped seek within RemoteSeekHoldMs.
            s.ClusterAck = i.Frame.AckId;
        }
        // §3.3's ownership-transition row: the ONE cluster-apply call site. Remote-originated (a dealer push or the
        // response to our own PUT) — causeId 0, per §2.2.
        Capture.Decision(CaptureKind.OwnershipTransition, causeId: 0L, owner, before, s.Own.Kind,
            reason: Capture.Enabled ? i.Frame.Origin.ToString() : null);
        if ((owner & OwnerFx.ClaimRejected) != 0) fx.ClaimRejected = true;
        bool dropped = (owner & OwnerFx.DropFrame) != 0;
        bool stop = (owner & OwnerFx.StopHost) != 0;
        bool changed = s.Own.Kind != before;

        if (dropped && !changed && !stop) return;         // older than the fence: it revokes nothing and mirrors nothing

        if (changed || stop) Bump(ref s);                 // the ONE bump — see the note above

        if (stop) LoseHost(ref s, in i, ref fx, StopReason.LostOwnership, PlayReason.Remote);
        // We cannot know a phone's format, and 0.2.9 left ours on screen (ch 21 G8).
        if (changed && s.Own.Kind != Owner.Us) s.StreamFormat = StringId.Empty;
        // Nobody holds the row any more: no mode survives (the departed owner's facts stay on screen with the snapshot).
        if (changed && s.Own.Kind == Owner.Nobody && before == Owner.Foreign) s.Kind = PlayableKind.Audio;
        if ((owner & OwnerFx.PublishInactive) != 0) Announce(ref s, ref fx, PublishReason.BecameInactive);

        // Mirror the remote's row so the bar paints what the OWNER is doing. Only while we do NOT own playback: a
        // cluster that names us is an echo of our own state, and folding it back would fight the local session (the
        // "PLAY glyph over audible playback" incident of 2026-09-11). A DROPPED frame is never mirrored either — its
        // payload is exactly as stale as its timestamp.
        //
        // Nobody/FromForeign deliberately KEEPS the departed device's snapshot on screen (paused) until the user acts
        // — `Ownership.ShowsLocalNowPlaying` is the same rule from the other side.
        if (!dropped && s.Own.Kind == Owner.Foreign) MirrorRemote(ref s, in i, ref fx);

        if (!changed) return;
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
        fx.Snapshot = true;
    }

    /// <summary>The local host stops holding the row, WITHOUT a bump of its own (the caller has bumped once for the
    /// whole transition, C4): the registration closes, the in-flight load is superseded, the deck parks and the next-row
    /// arm resets. What a lost ownership, a transfer away and a release share.</summary>
    static void LoseHost(ref State s, in Input i, ref Effects fx, StopReason why, PlayReason reason)
    {
        ReportEnd(ref s, ref fx, reason, s.Position(i.NowMs));
        s.Phase = Phase.Idle;
        s.Buffering = false;
        s.Parked = true;
        s.Kind = PlayableKind.Audio;                      // no host holds the row: no mode survives the loss (a mirror restates the owner's)
        s.EndingSoon = false;
        s.NextId = default;
        s.NextArmed = false;
        s.LoadEpoch = s.Epoch;                            // every in-flight load for the old epoch is now superseded
        s.StartedPlayingAtMs = 0;                         // the next claim stamps its own — a stale one loses the newest-starter rule
        s.HasBeenPlayingForMs = 0;
        fx.Load = false;
        fx.PrepareNext = false;
        fx.Prefetch = false;
        fx.Stop = true;
        fx.StopWhy = why;
        fx.TransportEpoch = s.Epoch;
    }

    /// <summary>Where a MIRRORED row's position comes from, A2: extrapolate ONCE, from the CLUSTER's own clock, and
    /// say when the report itself is too old to trust as "still playing".
    ///
    /// <para>The bug this replaces: <see cref="MirrorRemote"/> used to stamp the mirrored position with OUR frame
    /// clock (<c>s.PosQpc = i.NowMs</c>) and leave it to <see cref="DoTick"/>, which folded <see cref="State.Position"/>
    /// back into <c>PosMs</c> every second with NO owner test. A row a local pump never drives has nothing else
    /// moving it forward, so a "playing" mirror that stopped hearing from its owner simply ratcheted, one second at a
    /// time, straight into <see cref="State.Position"/>'s own duration clamp and sat there — the next Resume then
    /// loaded at exactly the end (<c>docs/plans/wavee/explain-why-palyback-is-indexed-cat.md</c>, "what happened"
    /// #1-4). <see cref="DoTick"/> now folds only for <see cref="Owner.Us"/>; a mirrored row's <c>PosMs</c> is
    /// written exactly once per cluster, here, and <see cref="State.Position"/>'s existing extrapolation off
    /// <c>PosQpc</c> keeps the bar moving between clusters with nothing re-folding it.</para></summary>
    public static class MirrorSnapshot
    {
        /// <summary>One projected mirror fact: the position to paint, whether the remote is still audibly playing,
        /// and whether the report was already too old to trust as "playing" at all.</summary>
        public readonly record struct Projected(int PosMs, bool Playing, bool Stale);

        /// <summary>Extrapolate a remote's reported position ONCE, from its OWN clock — never <c>nowMs</c>, a local
        /// receipt time a slow dealer round trip (or the seconds since the last heartbeat) can already have skewed
        /// well past what the report itself says. A playing report whose age (the server-clock gap between
        /// <paramref name="wireTimestampMs"/> and <paramref name="serverNowMs"/>) already exceeds what was left of
        /// the row is STALE — the track ended on the owner, whether that was noticed then or only now — and mirrors
        /// as PAUSED at the row's end, never ratcheted past it.</summary>
        /// <param name="positionAsOfMs">The remote's own position, true at <paramref name="wireTimestampMs"/>.</param>
        /// <param name="wireTimestampMs">The server clock <paramref name="positionAsOfMs"/> was true at
        /// (<see cref="RemoteState.TimestampMs"/>).</param>
        /// <param name="serverNowMs">The server clock this very push carries (<see cref="ClusterFrame.ServerTs"/>) —
        /// the best "now" available without reading one. 0 (not carried) means no extrapolation happens, which is
        /// honest: a push with no server time cannot be aged against anything.</param>
        /// <param name="playing">The remote's own intent, already folded with is_paused by the caller.</param>
        /// <param name="durationMs">The row's duration; ≤ 0 (unknown) can never be judged stale either.</param>
        public static Projected Project(long positionAsOfMs, long wireTimestampMs, long serverNowMs, bool playing, int durationMs)
        {
            long pos = positionAsOfMs < 0 ? 0 : positionAsOfMs;
            if (durationMs > 0 && pos > durationMs) pos = durationMs;
            if (!playing || durationMs <= 0) return new Projected((int)pos, playing, false);

            long elapsed = serverNowMs > wireTimestampMs ? serverNowMs - wireTimestampMs : 0;
            long remaining = durationMs - pos;
            if (elapsed >= remaining) return new Projected(durationMs, false, true);
            return new Projected((int)(pos + elapsed), true, false);
        }
    }

    /// <summary>How long a remote seek's optimistic position outranks the owner's reports, and how far a report may sit from the
    /// seek's target before it still counts as "the owner has not caught up" (U-3, V-PA10).</summary>
    public const int RemoteSeekHoldMs = 2_000, RemoteSeekToleranceMs = 1_500;

    static void MirrorRemote(ref State s, in Input i, ref Effects fx)
    {
        ref readonly RemoteState r = ref i.Remote;
        if (r.HasTrack && !r.Track.IsEmpty && !r.Track.Equals(s.CurrentId))
        {
            s.CurrentId = r.Track;
            s.Current = default;                         // the remote's row may have no slot here yet
            s.RemoteSeekAtMs = 0;                        // a seek held for the OLD row says nothing about this one
            fx.Fetch = true;
            fx.FetchId = r.Track;
            fx.FetchEpoch = s.Epoch;
        }
        int durMs = (int)Math.Clamp(r.DurationMs, 0, int.MaxValue);
        MirrorSnapshot.Projected proj = MirrorSnapshot.Project(r.PositionAsOfMs, r.TimestampMs, i.Frame.ServerTs,
            r.IsPlaying && !r.IsPaused, durMs);
        s.Phase = !r.HasTrack ? Phase.Idle : proj.Playing ? Phase.Playing : Phase.Paused;
        s.Buffering = r.IsBuffering;
        s.Error = Fault.None;
        // U-3 (V-PA10): the optimistic position a remote seek painted is HELD while it is fresh and the cluster still reports
        // the pre-seek one — a stale echo must not snap the thumb back. The hold ends on tolerance (the owner caught up) or on
        // expiry — never on a bare ack, which may be for another command (DoCluster) — and then the cluster is adopted as before.
        bool holdRemote = s.RemoteSeekAtMs > 0 && i.NowMs - s.RemoteSeekAtMs < RemoteSeekHoldMs
            && Math.Abs(proj.PosMs - s.RemoteSeekTargetMs) > RemoteSeekToleranceMs;
        if (!holdRemote)
        {
            s.PosMs = proj.PosMs;
            s.PosQpc = i.NowMs;
            s.RemoteSeekAtMs = 0;
        }
        s.DurationMs = durMs;
        // The header follows the OWNER: its context is painted the moment it arrives, so a takeover (A4) adopts what
        // is already on screen. A new context is a new refill story, as in DoPlay.
        EntityId context = Queue.MirrorContextFor(s.Own.Kind, r.HasTrack, r.Context, s.Context);
        if (!context.Equals(s.Context)) ResetRefill(ref s);
        if (!context.Equals(s.Locks.Context)) s.Locks = default;   // the owner's modes are the mirror's below: nothing is held back
        s.Context = context;
        s.Shuffle = r.Shuffling;
        s.Repeat = r.Repeat;
        if (s.NoNext != r.NoNext || s.NoPrev != r.NoPrev || s.NoSeek != r.NoSeek)
            LogRestrictions(r.NoPrev, r.NoNext, r.NoSeek, s.Own.Kind);
        s.NoNext = r.NoNext;
        s.NoPrev = r.NoPrev;
        s.NoSeek = r.NoSeek;
        // AI DJ: the owner's toggle locks (shuffle and repeat show disabled with the reason a local DJ gives), a transfer it refuses
        // and its narration (plan-dj §2.7)
        if (s.MirrorLocks != r.Locks || s.NoTransfer != r.NoTransfer || s.MirrorNarrating != r.Narrating)
            Log.Info("playback", "owner restrictions: locks=" + r.Locks + " reason=" + r.LockReason + " noTransfer=" + (r.NoTransfer ? 1 : 0)
                + " narrating=" + (r.Narrating ? 1 : 0));
        s.MirrorLocks = r.Locks;
        s.MirrorLockReason = r.LockReason;
        s.NoTransfer = r.NoTransfer;
        s.MirrorNarrating = r.Narrating;
        s.StreamFormat = StringId.Empty;
        // The slider follows the OWNER; our own volume (the sink's, the PUT body's) is untouched.
        if (r.Volume >= 0) s.MirrorVolume = Math.Clamp(r.Volume / (float)MaxWireVolume, 0f, 1f);
        s.MirrorVolumeFixed = r.VolumeFixed;
        MirrorVideo(ref s, in r);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
    }

    /// <summary>The owner's video facts and mode, mirrored: <see cref="State.Kind"/> is the mode it plays the row in, and
    /// <see cref="State.Video"/> its offer — what the bar's button (lit while the owner plays video), the menu and the fold read
    /// while it owns playback. FACTS ONLY: the owner's mode never touches <see cref="State.VideoWanted"/>, the user's own wish
    /// (the surface is open), so the surface opens only when the user asks for it (the owner's call, 2026-11-07), and a takeover
    /// loads video when the user's surface is on (<see cref="DoTakeOver"/> reads the wish).</summary>
    static void MirrorVideo(ref State s, in RemoteState r)
    {
        bool onVideo = r.HasTrack && r.OnVideo;
        s.Kind = onVideo ? PlayableKind.Video : PlayableKind.Audio;
        bool stated = onVideo || r.Offered != VideoSignals.None || r.Disallowed != VideoSignals.None;
        s.Video = new RowVideo(stated, onVideo || (r.Offered & VideoSignals.SwitchToVideo) != 0, r.ManifestId, r.Offered, r.Disallowed);
    }

    /// <summary>A controller's verb addressed to us. <see cref="RemoteCommand.Ok"/> and
    /// <see cref="RemoteCommand.Kind"/> answer two different questions: a garbled BODY on a KNOWN endpoint is still a
    /// command we RECEIVED (the ack is the glue's, already sent), but it must not be ACTED on.</summary>
    static void DoRemote(ref State s, in Input i, ref Effects fx)
    {
        ref readonly RemoteCommand c = ref i.Command;
        if (!c.Ok || c.Kind == RemoteCmd.Unknown) return;
        // The PUT this command causes is attributed to it, so the controller sees its own id come back (G-073) — for
        // CommandAttribution.WindowMs, and no longer (G-246): stamped here, aged when the snapshot is captured.
        if (c.MessageId != 0)
        {
            s.LastCommandMessageId = c.MessageId;
            s.LastCommandAtMs = i.NowMs;
            s.LastCommandSender = c.SenderHash;
        }

        // A command is owed a correlated state even if its requested value already holds.
        Announce(ref s, ref fx, PublishReason.PlayerStateChanged);

        // §3.3's "RemoteCmd switch in DoRemote" row: the case taken IS the decision — no separate verdict type. A
        // remote command is its own root (causeId 0, per §2.2: "a remote-originated Input stamps CauseId = 0" — this
        // plan does not thread a cause id through `RemoteCommand`, so this is deliberately not `Capture.AmbientUiCauseId`).
        Capture.Decision(CaptureKind.RemoteRequest, causeId: 0, c.Kind, reason: Capture.Enabled ? c.MessageId.ToString() : null);
        Owner ownerBeforeRemote = s.Own.Kind;
        switch (c.Kind)
        {
            case RemoteCmd.Play:
            case RemoteCmd.Transfer:
                // An inbound play/transfer IS a claim: the controller addressed US, so we own playback from this
                // Step, before any cluster confirms it. The host resolves what it asks for (`RemoteLoadArrived`) and
                // folds the real Play with the inbound cause.
                ClaimCause loadCause = c.Kind == RemoteCmd.Transfer ? ClaimCause.InboundTransfer : ClaimCause.InboundPlay;
                s.StartedPlayingAtMs = i.NowMs;          // the wire reads THIS: a claim with no stamp would put started_playing_at = 0
                OwnerFx loadClaimFx = Ownership.Claim(ref s.Own,
                    loadCause, ++s.PublishSeq, i.NowMs, i.NowMs, acknowledged: true);
                Capture.Decision(CaptureKind.OwnershipTransition, 0L, loadClaimFx, ownerBeforeRemote, s.Own.Kind, Capture.Enabled ? loadCause.ToString() : null);
                Bump(ref s);
                Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
                break;

            case RemoteCmd.Resume:
                StampForClaim(ref s, i.NowMs);
                OwnerFx resumeRemoteClaimFx = Ownership.Claim(ref s.Own, ClaimCause.InboundResume, ++s.PublishSeq, s.StartedPlayingAtMs, i.NowMs, true);
                Capture.Decision(CaptureKind.OwnershipTransition, 0L, resumeRemoteClaimFx,
                    ownerBeforeRemote, s.Own.Kind, nameof(ClaimCause.InboundResume));
                DoResume(ref s, in i, ref fx);
                break;

            case RemoteCmd.Pause:
                DoPause(ref s, in i, ref fx);
                break;

            case RemoteCmd.SkipNext:
                StampForClaim(ref s, i.NowMs);
                OwnerFx skipNextClaimFx = Ownership.Claim(ref s.Own, ClaimCause.InboundSkip, ++s.PublishSeq, s.StartedPlayingAtMs, i.NowMs, true);
                Capture.Decision(CaptureKind.OwnershipTransition, 0L, skipNextClaimFx,
                    ownerBeforeRemote, s.Own.Kind, nameof(ClaimCause.InboundSkip));
                // A skip that NAMES a row jumps to it (the host resolved the row, `i.IntArg - 1`); without one it is a step.
                Advance(ref s, in i, ref fx, forward: true, PlayReason.Remote, jumpTo: i.IntArg - 1);
                break;

            case RemoteCmd.SkipPrev:
                StampForClaim(ref s, i.NowMs);
                OwnerFx skipPrevClaimFx = Ownership.Claim(ref s.Own, ClaimCause.InboundSkip, ++s.PublishSeq, s.StartedPlayingAtMs, i.NowMs, true);
                Capture.Decision(CaptureKind.OwnershipTransition, 0L, skipPrevClaimFx,
                    ownerBeforeRemote, s.Own.Kind, nameof(ClaimCause.InboundSkip));
                Advance(ref s, in i, ref fx, forward: false, PlayReason.Remote);
                break;

            case RemoteCmd.SeekTo:
                {
                    var seek = new Input(InputKind.Seek, intArg: (int)Math.Clamp(c.SeekToMs, 0, int.MaxValue), nowMs: i.NowMs);
                    DoSeek(ref s, in seek, ref fx);
                    break;
                }

            // A controller's video switch (itsover.saz 772/793): the row's audio ⇄ its music video, at the carried position,
            // and the mode sticks for the rows after it. A switch to video for a row without one changes nothing (the PUT
            // above still answers it); an unknown signal id was acked by the glue and is dropped here.
            case RemoteCmd.Signal:
                {
                    // AI DJ (plan-dj §1.8): a controller's "Let DJ pick". The host runs the jump as the button does (it lays the queue
                    // first, Playback.DjJump), so the reducer only asks for it; a DJ that is not ours, or no DJ, refuses there.
                    if (c.Signal == PlayerSignal.Jump) { fx.DjJumpAsked = true; break; }
                    if (c.Signal == PlayerSignal.None) break;
                    bool on = c.Signal == PlayerSignal.ToVideo;
                    if (on && !s.Video.HasVideo) { fx.Refused = Refusal.NoVideo; break; }
                    VideoMode(ref s, ref fx, on);
                    PlayableKind kind = GatedKind(in s, s.Current, KindOfRow(s.Current, on));
                    if (kind == s.Kind) break;
                    if (!s.RoutesLocal || s.Parked || s.Phase is Phase.Idle or Phase.Ended) { s.Kind = kind; break; }
                    ReloadHost(ref s, in i, ref fx, kind, LoadOrigin.MediaKindRefresh);
                    break;
                }

            case RemoteCmd.SetPlaybackSpeed:
                s.PosMs = s.Position(i.NowMs);
                s.PosQpc = i.NowMs;
                s.EpisodeRate = ValidEpisodeSpeed(BitConverter.Int32BitsToSingle((int)c.SeekToMs));
                fx.SmtcTimeline = true;                      // U-10, as the local SetSpeed
                break;

            case RemoteCmd.SetShufflingContext:
                {
                    var set = new Input(InputKind.SetShuffle, intArg: c.BoolArg ? 1 : 0, nowMs: i.NowMs);
                    DoShuffle(ref s, in set, ref fx);
                    break;
                }

            case RemoteCmd.SetRepeatingTrack:
                {
                    var set = new Input(InputKind.SetRepeat,
                        intArg: (int)(c.BoolArg ? RepeatMode.Track : RepeatMode.Off), nowMs: i.NowMs);
                    DoRepeat(ref s, in set, ref fx);
                    break;
                }

            case RemoteCmd.SetRepeatingContext:
                {
                    var set = new Input(InputKind.SetRepeat,
                        intArg: (int)(c.BoolArg ? RepeatMode.Context : RepeatMode.Off), nowMs: i.NowMs);
                    DoRepeat(ref s, in set, ref fx);
                    break;
                }

            // A controller that queues onto us has addressed us: the claim is ours, and the write is the host's
            // (`Queue.Enqueue`, G-074) — whose version bump re-arms the next row on the following drain.
            case RemoteCmd.AddToQueue:
                StampForClaim(ref s, i.NowMs);
                OwnerFx addQueueClaimFx = Ownership.Claim(ref s.Own, ClaimCause.InboundQueueStart, ++s.PublishSeq, s.StartedPlayingAtMs, i.NowMs, true);
                Capture.Decision(CaptureKind.OwnershipTransition, 0L, addQueueClaimFx,
                    ownerBeforeRemote, s.Own.Kind, nameof(ClaimCause.InboundQueueStart));
                if (!c.Track.IsEmpty) { fx.QueueAdd = true; fx.QueueAddId = c.Track; }
                Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
                break;

            // set_queue / update_context: the claim and the PUT attributed to the sender are folded here; their ROWS are
            // decoded by `Decode.ConnectQueue` and spliced behind the deck by the host's intake (`RunQueue`,
            // Playback.Host.Remote.cs) in the same drain — before this announce is executed, so the PUT carries the new
            // queue. set_options never reaches here: the glue folds it to the shuffle / repeat verbs above.
            case RemoteCmd.SetQueue:
            case RemoteCmd.UpdateContext:
                StampForClaim(ref s, i.NowMs);
                OwnerFx setQueueClaimFx = Ownership.Claim(ref s.Own, ClaimCause.InboundQueueStart, ++s.PublishSeq, s.StartedPlayingAtMs, i.NowMs, true);
                Capture.Decision(CaptureKind.OwnershipTransition, 0L, setQueueClaimFx,
                    ownerBeforeRemote, s.Own.Kind, nameof(ClaimCause.InboundQueueStart));
                Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
                break;

            default: break;
        }
    }

    /// <summary>Move playback to another device. The local deck stops IMMEDIATELY — waiting for the cluster to
    /// confirm is what made 0.2.9 play here while the bar said "Playing on iPhone".</summary>
    static void DoTransfer(ref State s, in Input i, ref Effects fx)
    {
        ulong target = (ulong)i.LongArg;
        // Self-to-self is a 400 and the route from another device to us was never captured: the OUTBOUND transfer
        // refuses it, and pulling playback here is `TakeOver` (a local claim), never this.
        if (target == 0) { fx.Refused = Refusal.NoTransferTarget; return; }
        if (target == s.Us) { fx.Refused = Refusal.SelfTransfer; return; }
        if (s.Narrating) { fx.Refused = Refusal.Narration; return; }   // plan-dj §1.8: "DJ segment will end soon"
        if (s.TransferRestricted) { fx.Refused = Refusal.TransferRestricted; return; }   // a foreign DJ talking (13 narration)
        Owner transferOwnerBefore = s.Own.Kind;
        s.PosMs = s.Position(i.NowMs);                   // freeze the extrapolation: a refused transfer parks the deck HERE
        s.PosQpc = i.NowMs;
        OwnerFx transferReleaseFx = Ownership.Release(ref s.Own, ReleaseCause.TransferAway);
        Capture.Decision(CaptureKind.OwnershipTransition, Capture.AmbientUiCauseId, transferReleaseFx,
            transferOwnerBefore, s.Own.Kind, nameof(ReleaseCause.TransferAway));
        s.StreamFormat = StringId.Empty;
        Bump(ref s);
        LoseHost(ref s, in i, ref fx, StopReason.Released, PlayReason.Remote);
        s.TransferEpoch = s.Epoch;
        s.TransferAckBase = s.ClusterAck;
        fx.Transfer = true;
        fx.TransferTo = target;
        fx.TransferSlot = i.IntArg;
        fx.TransferEpoch = s.Epoch;
        Announce(ref s, ref fx, PublishReason.BecameInactive);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
    }

    static void DoTransferDone(ref State s, in Input i, ref Effects fx)
    {
        if (i.Epoch != s.TransferEpoch) return;          // a transfer we already superseded
        if (i.IntArg != 0) return;                       // accepted: the cluster will name the new owner
        // The POST's answer was lost (or refused) but the cluster already echoed a command ack and names another owner:
        // the transfer took effect, and a "transfer failed" toast over a moved session would be the lie.
        if (TransferTookEffect(s.Own.Kind, s.ClusterAck, s.TransferAckBase)) return;
        // Rejected: nothing moved, but the deck was already released and parked (waiting for the target to confirm is
        // what made 0.2.9 play here while the bar said "Playing on iPhone"). Keep the row and its position on the deck —
        // one Play press claims it back — and SAY so, rather than leaving a silent empty bar.
        Bump(ref s);
        fx.TransferFailed = true;
        Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
    }

    /// <summary>Did the transfer in flight take effect, whatever its POST said? The cluster echoed an <c>ack_id</c> newer
    /// than the one standing when the transfer was sent (<paramref name="ackBase"/>) AND now names another device as the
    /// owner. The ack is the server's confirmation, the owner is the inference; neither alone is enough. PURE.</summary>
    public static bool TransferTookEffect(Owner owner, ulong clusterAck, ulong ackBase)
        => owner == Owner.Foreign && clusterAck != 0 && clusterAck != ackBase;

    /// <summary>The start stamp a claim carries (what the newest-starter rule compares across devices): kept while we
    /// already own playback, otherwise now. Written to <see cref="State.StartedPlayingAtMs"/> — the ONE field the wire
    /// reads — BEFORE the claim's first is_active put, so that put never says started_playing_at = 0.</summary>
    static void StampForClaim(ref State s, long nowMs)
    {
        if (s.Own.Kind != Owner.Us || s.StartedPlayingAtMs <= 0) s.StartedPlayingAtMs = nowMs;
    }

    /// <summary>Pull playback HERE. A LOCAL claim plus a load of the mirrored row at its projected position: no outbound
    /// transfer (self-to-self is a 400). The phone stops only when the server adopts the claim and pushes the new
    /// cluster — the put-state verdict (<see cref="Ownership.Fold"/> P1/P3, <see cref="Ownership.Tick"/>) says which.
    /// Forced down the takeover path whatever the cursor or the parked flag say: the mirrored deck is Playing or
    /// Paused (never Parked) and the ongoing seed may already have given it a cursor.</summary>
    static void DoTakeOver(ref State s, in Input i, ref Effects fx)
    {
        if (s.Own.Kind == Owner.Us || !s.HasCurrent) return;    // already here, or nothing to bring
        if (s.TransferRestricted) { fx.Refused = Refusal.TransferRestricted; return; }   // a foreign DJ talking: "DJ segment will end soon"
        bool paused = s.Own.Kind == Owner.Foreign && s.Phase == Phase.Paused;
        int fromMs = s.Position(i.NowMs);                       // the mirror extrapolated to now; s.Context is the owner's already

        s.StartedPlayingAtMs = i.NowMs;                         // BEFORE the claim: its first put carries it
        s.HasBeenPlayingForMs = 0;
        Owner ownerBefore = s.Own.Kind;
        OwnerFx claimFx = Ownership.Claim(ref s.Own, ClaimCause.NobodyTransferToSelf, ++s.PublishSeq, s.StartedPlayingAtMs, i.NowMs, acknowledged: true);
        Capture.Decision(CaptureKind.OwnershipTransition, Capture.AmbientUiCauseId, claimFx,
            ownerBefore, s.Own.Kind, reason: nameof(ClaimCause.NobodyTransferToSelf));

        EntityRef row = s.Current;
        EntityId id = s.CurrentId;
        QueueCursor cursor = s.Cursor;
        ResumeStart verdict = ResumeStart.For(fromMs, s.DurationMs);
        if (verdict.Kind == ResumeStart.VerdictKind.StartNext)
        {
            EntityRef next = NaturalNext(in s, out QueueCursor nextCursor);
            if (!next.IsNone) { row = next; id = next.Id; cursor = nextCursor; }
            fromMs = 0;
        }
        else fromMs = verdict.Ms;

        PutOnDeck(ref s, in i, row, id, cursor, DeckKind(in s, row), fromMs, paused);
        s.StartReason = PlayReason.PlayButton;
        EmitLoad(ref s, ref fx, LoadOrigin.Claim, paused);
        if (!id.IsEmpty && !RowNamesId(row, id)) { fx.Fetch = true; fx.FetchId = id; fx.FetchEpoch = s.Epoch; }
        fx.TakeoverSeed = true;
        fx.Snapshot = true;
    }

    /// <summary>At or below this a volume reads as muted (the bar's glyph threshold, <c>PlayerBarRules.MuteThreshold</c>).</summary>
    public const float MuteFloor = 0.001f;
    /// <summary>The level an unmute returns to when no earlier level was remembered, and the first-launch volume's twin
    /// (<c>SavedVolume</c>'s default): through the cubic taper 0.794³ = 0.5005, which is −6.01 dB (D6).</summary>
    public const float UnmuteDefault = 0.794f;

    /// <summary>Mute whoever is audible, routed like <see cref="DoVolume"/>: this device is muted as a sink (the volume stays
    /// where it was, and is remembered with it), also before its audio has booted: the session applies the flag as it opens, so a
    /// mute pressed before the first play no longer set the volume itself to 0. A foreign owner — the wire has no mute flag — is
    /// muted as volume 0, and unmuted back to the level it left (<see cref="State.MuteRestoreVolume"/>).</summary>
    static void DoMute(ref State s, in Input i, ref Effects fx)
    {
        bool muted = (i.IntArg & Input.MuteBit) != 0;
        if (s.RoutesLocal)
        {
            fx.Mute = true;
            fx.MuteOn = muted;
            s.SinkMuted = muted;
            // U-4: an unmute at volume 0 would be a no-op — the glyph folds "volume at the floor" into muted, so the listener
            // could never un-mute. Bring the volume back to what the mute took away (or the default) through the one
            // volume arm, so the slider, the sink, the PUT and the persistence all see it.
            if (!muted && s.Volume <= MuteFloor)
            {
                float back = s.MuteRestoreVolume > MuteFloor ? s.MuteRestoreVolume : UnmuteDefault;
                var restore = new Input(InputKind.SetVolume, intArg: Input.WireVolume(back), nowMs: i.NowMs);
                DoVolume(ref s, in restore, ref fx);
            }
            return;
        }
        float current = s.MirrorVolume >= 0f ? s.MirrorVolume : 0f;
        float target;
        if (muted)
        {
            if (current > MuteFloor) s.MuteRestoreVolume = current;
            target = 0f;
        }
        else target = s.MuteRestoreVolume > MuteFloor ? s.MuteRestoreVolume : UnmuteDefault;
        var set = new Input(InputKind.SetVolume, intArg: Input.WireVolume(target), nowMs: i.NowMs);
        DoVolume(ref s, in set, ref fx);
    }

    /// <summary>The put-state round trip's FAILURE half and its send bookkeeping. The SUCCESS half is a cluster of
    /// origin <c>PutResponse</c> and goes through <see cref="DoCluster"/>, because the fence lives on that cluster's
    /// server timestamp and nowhere else (C5).</summary>
    static void DoVerdict(ref State s, in Input i)
    {
        if (i.LongArg != 0) return;                      // accepted: the response cluster is the judge
        Owner verdictOwnerBefore = s.Own.Kind;
        OwnerFx verdictFx = Ownership.PutFailed(ref s.Own, (uint)i.IntArg);
        Capture.Decision(CaptureKind.OwnershipTransition, causeId: 0L, verdictFx, verdictOwnerBefore, s.Own.Kind,
            reason: "PutFailed");
        if (verdictFx != OwnerFx.None) Bump(ref s);
    }

    static void DoDeviceLost(ref State s, ref Effects fx)
    {
        if (s.Own.Kind != Owner.Foreign) return;
        var frame = new ClusterFrame(ClusterOrigin.Push, 0, 0, s.Own.LastServerTs);
        Owner deviceLostOwnerBefore = s.Own.Kind;
        OwnerFx deviceLostFx = Ownership.Fold(ref s.Own, in frame, s.Us);       // F5: Foreign → Nobody(FromForeign), snapshot kept
        Capture.Decision(CaptureKind.OwnershipTransition, causeId: 0L, deviceLostFx,
            deviceLostOwnerBefore, s.Own.Kind, reason: "DeviceLost");
        s.ActiveDeviceSlot = -1;
        Bump(ref s);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
    }

    static void DoRelease(ref State s, in Input i, ref Effects fx)
    {
        var cause = (ReleaseCause)i.IntArg;
        bool wasUs = s.Own.Kind == Owner.Us;
        Owner releaseOwnerBefore = s.Own.Kind;
        OwnerFx owner = Ownership.Release(ref s.Own, cause);
        Capture.Decision(CaptureKind.OwnershipTransition, Capture.AmbientUiCauseId, owner,
            releaseOwnerBefore, s.Own.Kind, reason: Capture.Enabled ? cause.ToString() : null);
        if (cause == ReleaseCause.Logout) { SignOut(ref s, in i, ref fx, wasUs); return; }
        if (owner == OwnerFx.None) return;
        s.StartedPlayingAtMs = 0;                        // released: the next claim is a new start
        s.HasBeenPlayingForMs = 0;
        if ((owner & OwnerFx.StopHost) != 0)
        {
            s.StreamFormat = StringId.Empty;
            Bump(ref s);
            LoseHost(ref s, in i, ref fx, StopReason.Released, PlayReason.EndPlay);
        }
        if ((owner & OwnerFx.PublishInactive) != 0) Announce(ref s, ref fx, PublishReason.BecameInactive);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
    }

    /// <summary>The account signed out (G-036): whatever owned playback, the deck is the account's and it goes — the
    /// host stops, the registration closes, the mirrored foreign row is dropped, and the epochs move on so every result
    /// still in flight for the old session is stale. This device's identity, its volume and the placement wish stay.</summary>
    static void SignOut(ref State s, in Input i, ref Effects fx, bool wasUs)
    {
        ReportEnd(ref s, ref fx, PlayReason.Logout, s.Position(i.NowMs));
        ulong us = s.Us;
        float volume = s.Volume;
        bool sinkMuted = s.SinkMuted;                    // the sink stays muted (and the volume write pending) across a sign-out
        long volumeDirtySince = s.VolumeDirtySinceMs;
        bool video = s.VideoWanted;
        uint epoch = s.Epoch, seq = s.PublishSeq;
        s = State.Initial;
        s.Us = us;
        s.Volume = volume;
        s.SinkMuted = sinkMuted;
        s.VolumeDirtySinceMs = volumeDirtySince;
        s.VideoWanted = video;
        s.Epoch = epoch;
        s.PublishSeq = seq;
        s.Own.Cause = wasUs ? NobodyCause.FromUs : NobodyCause.Launch;
        Bump(ref s);
        s.LoadEpoch = s.Epoch;
        s.TransferEpoch = s.Epoch;
        fx.Load = false;
        fx.PrepareNext = false;
        fx.Prefetch = false;
        fx.Stop = true;
        fx.StopWhy = StopReason.Released;
        fx.TransportEpoch = s.Epoch;
        if (wasUs) Announce(ref s, ref fx, PublishReason.BecameInactive);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
        fx.Snapshot = true;
    }

    static void DoStop(ref State s, StopReason why, ref Effects fx)
    {
        if (s.Phase == Phase.Idle) return;
        s.Phase = Phase.Idle;
        s.Buffering = false;
        s.Parked = true;
        s.EndingSoon = false;
        s.NextId = default;
        s.NextArmed = false;
        s.ReportOpen = false;                            // a stop is not a play event the service is told about
        Bump(ref s);
        s.LoadEpoch = s.Epoch;
        fx.Stop = true;
        fx.StopWhy = why;
        fx.TransportEpoch = s.Epoch;
        Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
    }

    /// <summary>The machine is going to sleep (D13, G-081): pause LOCAL playback and nothing else. A foreign owner is
    /// never forwarded a pause — a sleeping laptop must not pause somebody's speaker — and a deck that is not playing is
    /// left exactly as it is.</summary>
    static void DoSuspend(ref State s, in Input i, ref Effects fx)
    {
        if (!s.RoutesLocal || s.Phase is not (Phase.Playing or Phase.Loading)) return;
        s.PosMs = s.Position(i.NowMs);
        s.PosQpc = i.NowMs;
        s.Phase = Phase.Paused;
        Bump(ref s);
        fx.PauseHost = true;
        fx.TransportEpoch = s.Epoch;
        ReportPaused(ref s, ref fx, s.PosMs);
        fx.Snapshot = true;
        Announce(ref s, ref fx, PublishReason.PlayerStateChanged);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
    }

    /// <summary>…and waking (D13, G-082). A suspended machine loses its server-side device registration even though
    /// the socket still looks alive, so the device RE-ANNOUNCES as a new connection (0.2.9's
    /// <c>AnnounceNewConnection</c> after <c>PBT_APMRESUMEAUTOMATIC</c>); the tick folds the lost time and expires a
    /// protection window that ran out while asleep. Playback does not resume by itself.</summary>
    static void DoWake(ref State s, in Input i, ref Effects fx)
    {
        DoTick(ref s, in i, ref fx);
        Announce(ref s, ref fx, PublishReason.NewConnection);
    }

    // ── 9.4 the ticker and the live window ──────────────────────────────────────────────────────────────────────────

    /// <summary>The 1 s ticker (P10, named). It folds the extrapolation into <see cref="State.PosMs"/> so every reader
    /// sees ONE number, arms the OS timeline latch, closes the volume-persist debounce and expires the ownership protection
    /// window. It must produce NO other effect: a tick that announced would be a PUT per second.</summary>
    static void DoTick(ref State s, in Input i, ref Effects fx)
    {
        // V-1 / V-PA11: the volume changed and the debounce elapsed — ONE persist effect, in the drain the tick runs in. A
        // dirty volume keeps the ticker alive (Host.Publish), so a paused or idle deck closes it too.
        if (s.VolumeDirtySinceMs != 0 && i.NowMs - s.VolumeDirtySinceMs >= VolumePersistDebounceMs)
        {
            fx.PersistVolume = true;
            fx.VolumeValue = s.Volume;
            s.VolumeDirtySinceMs = 0;
        }
        // A2: fold only OUR OWN pump's position. A mirrored (Foreign) or departed (Nobody) row has nothing here
        // driving it forward — folding it anyway is the exact ratchet-to-the-duration bug this gate exists to stop;
        // `State.Position` still extrapolates it for display, off the single snapshot `MirrorRemote` wrote.
        if (s.Phase == Phase.Playing && s.Own.Kind == Owner.Us)
        {
            int now = s.Position(i.NowMs);
            s.HasBeenPlayingForMs += Math.Max(0, now - s.PosMs);
            s.PosMs = now;
            s.PosQpc = i.NowMs;
            fx.SmtcTimeline = true;
        }
        Owner tickOwnerBefore = s.Own.Kind;
        OwnerFx owner = Ownership.Tick(ref s.Own, i.NowMs);
        if (owner != OwnerFx.None)
            Capture.Decision(CaptureKind.OwnershipTransition, causeId: 0L, owner, tickOwnerBefore, s.Own.Kind,
                reason: "ClaimExpiry");
        if ((owner & OwnerFx.ClaimRejected) != 0) fx.ClaimRejected = true;
        if ((owner & OwnerFx.StopHost) == 0) return;
        Bump(ref s);
        LoseHost(ref s, in i, ref fx, StopReason.LostOwnership, PlayReason.Remote);
        fx.Smtc = true;
        fx.SmtcEpoch = s.Epoch;
    }

    static void DoLiveReport(ref State s, in Input i, ref Effects fx)
    {
        s.Live = i.Live;
        s.Edge = LiveEdgeState.Next(s.Edge, i.Live.BehindMs, i.Live.HasWindow);
        // TunedInAtMs is UNIX ms (the label subtracts two dates), stamped ONCE when live-ness begins. `<= 0` is the
        // honest "not known", and the label then falls back to the reported position rather than showing 0:00.
        if (!i.Live.IsLive) s.TunedInAtMs = 0;
        else if (s.TunedInAtMs <= 0 && i.LongArg > 0) s.TunedInAtMs = i.LongArg;
        fx.SmtcTimeline = true;
    }

    /// <summary>GO LIVE: a committed seek to the edge that ALSO resets the hysteresis machine outright — the user
    /// asked to be at the edge, and the next window report must not be able to answer "still behind" from a position
    /// the seek has already left (ch 20 parity item 67: the button disappears IMMEDIATELY, not when the seek lands).
    /// </summary>
    static void DoGoLive(ref State s, in Input i, ref Effects fx)
    {
        if (!s.Live.IsLive) return;
        s.Edge = LiveEdgeState.AtEdge;
        var seek = new Input(InputKind.Seek,
            intArg: (int)Math.Clamp(s.Live.LiveEdgeMs, 0, int.MaxValue), nowMs: i.NowMs);
        DoSeek(ref s, in seek, ref fx);
    }

    // ── 9.5 the shared tails ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Every Step that changes what a SHELL is doing bumps the epoch (C4). Nothing else does — a position
    /// report that bumped would cancel the load reporting it.</summary>
    static void Bump(ref State s) => s.Epoch++;

    /// <summary>Fill the announce slot. Coalescing is the slot itself: ten state changes in one drain are ONE PUT
    /// carrying the LAST reason (C3), and the glue debounces 50 ms on top of that.</summary>
    static void Announce(ref State s, ref Effects fx, PublishReason why)
    {
        fx.PublishState = true;
        fx.PublishWhy = why;
        fx.PublishActive = Ownership.IsActiveOnWire(in s.Own);
        fx.PublishEpoch = s.Epoch;
    }

    /// <summary>The reducer decides the video mode (a controller's signal, a play that asked for video): the wish is recorded
    /// and the shell is told to open or close the surface (<see cref="Effects.VideoIntent"/>), whose placement post echoes back
    /// as a no-op.</summary>
    static void VideoMode(ref State s, ref Effects fx, bool on)
    {
        if (s.VideoWanted != on) { s.VideoWanted = on; s.VideoRetries = 0; }
        s.VideoByLocal = false;
        fx.VideoIntent = true;
        fx.VideoIntentOn = on;
        fx.VideoIntentWhy = Fault.None;
    }

    /// <summary>Forward a transport verb to the device that owns playback. THE routing rule: it reads the ownership
    /// verdict, never a raw cluster id (memory rule <c>connect-ownership-single-authority</c>).</summary>
    static void Forward(ref State s, RemoteCmd cmd, ref Effects fx, long arg, bool flag)
    {
        if (s.Own.Kind != Owner.Foreign) return;
        if (s.Own.Device == 0) { fx.Refused = Refusal.NoRemoteDevice; return; }
        Bump(ref s);
        fx.SendRemote = true;
        fx.RemoteDevice = s.Own.Device;
        fx.RemoteDeviceSlot = s.ActiveDeviceSlot;
        fx.RemoteCmd = cmd;
        fx.RemoteIsVolume = false;
        fx.RemoteArg = arg;
        fx.RemoteFlag = flag;
        fx.RemoteEpoch = s.Epoch;
    }

    /// <summary>A local Play while another device owns playback: forward "play this context from this row" to it
    /// (<see cref="RemoteCmd.PlayContext"/>). The context is the play's own; a row played on its own (no context) names
    /// the row as the context, which is how the desktop plays a single track. Our shuffle setting rides along as the
    /// player option override, as 0.2.9's envelope did.</summary>
    static void ForwardPlay(ref State s, in Input i, ref Effects fx)
    {
        if (i.Id.IsEmpty) return;
        // A click on a row of the OWNER's queue (the panel's cursor sits in its mirrored next_tracks) is "advance your
        // queue to this row" — `next_track` with the row's uri and uid, never a context play (a `play` naming the owner's
        // own single-track context and a different skip_to is unsatisfiable). The row's item id rides in RemoteArg; the
        // host spells the uid from it.
        if (Entities.Current is not null && !i.Cursor.IsNone
            && Queue.RemoteRowVerb(Queue.Rows, i.Cursor.Index, Queue.RefAt(in i.Cursor) == i.Row, out ulong itemId) == Queue.RowVerb.NextTrack)
        {
            Forward(ref s, RemoteCmd.NextTrack, ref fx, (long)itemId, false);
            fx.RemoteTrack = i.Id;
            fx.RemoteContext = default;
            return;
        }
        // The row's item id rides in RemoteArg when the click is on a row of the mirrored queue: the host spells its uid for
        // `skip_to.track_uid` (only a context uid is ever sent — Spotify.Connect.SkipUidOf).
        long rowItem = Entities.Current is not null && !i.Cursor.IsNone && (uint)i.Cursor.Index < (uint)Queue.Rows.Length
            && Queue.RefAt(in i.Cursor) == i.Row ? (long)Queue.Rows[i.Cursor.Index].ItemId : 0;
        Forward(ref s, RemoteCmd.PlayContext, ref fx, rowItem, s.Shuffle);
        fx.RemoteContext = ForwardPlayEnvelope.For(i.Context, i.Id);
        fx.RemoteTrack = i.Id;
        fx.RemoteVideo = i.PlayKind == PlayableKind.Video;   // a play that asked for video asks the owner for it too
    }

    // ── 10. the snapshot the PUT body encodes, and its parity half, live in Playback.Wire.cs ─────────────────────────

    // ── 11. identity hashing (the fold's device keys) ───────────────────────────────────────────────────────────────

    /// <summary>A device id as the ownership fold sees it: one 64-bit FNV-1a hash, never a string. 0 is "no device",
    /// which is what an empty id must answer — 0.2.9's <c>active.Length == 0</c> test, without the string.
    ///
    /// <para>Public and CORE so the host, the roster and the tests all fold the SAME bytes the same way; a second
    /// hasher anywhere would be a second authority on identity, which is exactly the defect the ownership fold exists
    /// to end.</para></summary>
    public static ulong DeviceHash(ReadOnlySpan<byte> utf8)
    {
        if (utf8.IsEmpty) return 0;
        ulong h = 14695981039346656037UL;
        for (int i = 0; i < utf8.Length; i++) { h ^= utf8[i]; h *= 1099511628211UL; }
        return h == 0 ? 1UL : h;                          // 0 is reserved for "none"
    }

    /// <inheritdoc cref="DeviceHash(ReadOnlySpan{byte})"/>
    public static ulong DeviceHash(string id)
    {
        if (id.Length == 0) return 0;
        ulong h = 14695981039346656037UL;
        for (int i = 0; i < id.Length; i++)
        {
            // Device ids are ASCII (hex / base62 from the service), so byte and char agree and this matches the span
            // overload exactly; a non-ASCII char still folds deterministically, which is all identity needs.
            char c = id[i];
            h ^= (byte)c; h *= 1099511628211UL;
            if (c > 0xFF) { h ^= (byte)(c >> 8); h *= 1099511628211UL; }
        }
        return h == 0 ? 1UL : h;
    }
}
