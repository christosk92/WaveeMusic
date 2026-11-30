// ── Playback/Playback.Host.cs ──────────────────────────────────────────────────────────────────────────────────────
// Post loop, signals, Pending, ticker
//
// Role: SHELL
// Owner: G
// Wave: 3
// Budget: 800 lines
// Spec: plan
// Named partial: `Playback.Host.Context.cs` (gap batch B3) — playing a context, autoplay, the queue reorder, the launch
// restore and the play report
// Named partial: `Playback.Host.Remote.cs` (gap batch B3c) — the Connect intake: the mailbox and the inbound play,
// transfer and queue bodies in arrival order, and a controller's queue applied
// Named partial: `Playback.Host.Wire.cs` (gap batch R4-1) — the PutState's parity half captured, the foreign owner's
// queue, the queue forwards, the sign-out's inactive PUT
// Named partial: `Playback.Host.Autoplay.cs` (queue refill) — autoplay, its pages, the session watch
//
// THE LOOP. `Playback.cs` decides; this file is the only thing that touches the world. Three jobs and no fourth:
//
//   IN     `Post(in Input)` — thread-safe, allocation-free, bounded. It writes the VALUE into a ring and wakes the UI
//          thread with ONE cached delegate; it never runs `Step`. Every other thread in the app (dealer, api, audio
//          pump, OS bridges, module rpc) reaches playback through it and through nothing else (C1/C2).
//   DRAIN  `Drain()` — UI thread, at the top of a frame, inside the engine's own Batch: `Spotify.Connect`'s mailbox
//          and the host's own Connect intakes (a play/transfer body, a controller's queue) first and in ARRIVAL order
//          (`Playback.Host.Remote.cs`), then the queue watch, then the ring, then the queue follow (its buckets put back
//          under the cursor the ring moved). One `Step` per value, effects executed ONCE, signals written ONCE. Ten
//          `Next` clicks in one drain are ten `Step`s, one `Load` and one render (C3). The shell's poster runs
//          `Entities.Publish` after every posted drain, so a follow or a queue write made here reaches the bound
//          surfaces in the same frame.
//   OUT    `Execute()` — the effect slots become calls on owner H's audio/video/OS seams and on `Spotify.Connect`'s
//          glue, each stamped with the epoch it was decided for so the shell can cancel what it has superseded (C4).
//
// THE ONE CLOCK. `Now()` converts the engine's frame stamp to milliseconds ONCE per drain and every input made here
// carries it (memory rule `animations-sample-frame-time`). The core reads no clock at all, which is why a whole
// playback session replays deterministically in a unit test.
//
// THE SEAMS TO OWNER H (`Playback.Audio.cs` / `Playback.Video.cs` / `Playback.Os.cs` — parts of THIS partial class).
// Execute routes by the host that holds the row (`s_hostKind`): a Video row goes to `Video`, everything else to
// `Audio`. A load that changes hosts goes through `ParkAndCut.Load` (`Playback.ParkAndCut.cs`, F151): turning the video
// on under a PLAYING song keeps the song going until the video presents its first frame and then cuts to it; turning it
// off resumes the parked song. Every other host change still stops the outgoing host first (`MediaSwitch.HostChanges`).
//
//   static class Audio { Load(row, id, kind, epoch, fromMs, seekGen); Stop(); Pause(); Resume(); Seek(ms, epoch, gen);
//                        SetVolume(linear01); Prepare(row, id); }
//   static class Video { Load(source, epoch, fromMs, paused, seekGen, muted, rowDurMs); Stop(); Play(); Pause(); Seek(ms, accurate, gen);
//                        SetVolume(amplitude); }
//   static class Os    { Publish(in State s); }
//   partial void PumpAdopt(uint from, uint to);  PumpPrefetch(row, id);  PumpCancelPrepared();   ← owner H implements
//
// The three `Pump*` are PARTIAL METHODS on purpose: the reducer's hand-off/prefetch/cancel shapes land before the
// pump batch implements them, and an unimplemented partial compiles to nothing (a prefetch that never warms, a slot
// the next load disposes anyway) rather than to a broken build.
//
// Rules: bounded queues, never unbounded (C8); the UI thread never blocks (C9); one named timer (P10).

using FluentGpu.Foundation;
using FluentGpu.Signals;

using RepeatMode = Wavee.Spotify.Decode.RepeatMode;
using RemoteCmd = Wavee.Spotify.Decode.RemoteCmd;

namespace Wavee;

public static partial class Playback
{
    // ── 1. the UI-thread seam ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>THE marshaller onto the UI thread — the same contract as <c>Store.Post</c> and <c>Spotify.Post</c>:
    /// <c>App.cs</c> sets it to <c>AppHost.Post</c>, a test leaves it, and the default runs the action inline, which
    /// is what makes every fact in this file's suite single-threaded and deterministic.
    ///
    /// <para>It is a separate name from <see cref="Post(in Input)"/> because the two are different things: this is
    /// "run something on the UI thread", that is "an input happened".</para></summary>
    public static Action<Action> ToUi { get; set; } = static a => a();

    /// <summary>Milliseconds on the host's monotonic FRAME clock. Sampled once per drain and stamped onto every input
    /// made here; the core never reads a clock (the memory rule, and the reason `Step` is testable).</summary>
    public static Func<long> FrameNowMs { get; set; } = static () => Environment.TickCount64;

    /// <summary>Unix milliseconds — a DATE, for the places that genuinely need one: the PUT body's
    /// <c>client_side_timestamp</c>, <see cref="State.TunedInAtMs"/>, a transfer's extrapolation and the play log.
    /// Never used for motion or extrapolation on screen.</summary>
    public static Func<long> UnixNowMs { get; set; } = static () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // ── 2. the state, the effects, the bounded inbox (C8) ───────────────────────────────────────────────────────────

    static State s_state = State.Initial;
    static Effects s_fx;
    static DeviceIdentity s_identity;

    /// <summary>The name this PC shows in every other Spotify app's device picker (Settings › Devices &amp; Connect names it). Before <see cref="Boot"/> it is the name Boot would register.</summary>
    public static string DeviceName => s_identity.DeviceName is { Length: > 0 } name ? name : Environment.MachineName + " - Wavee";

    /// <summary>Which host holds the row the reducer last loaded: the audio pump, or the video host. Pause, resume and
    /// seek follow it; a load for the other kind stops it first (G-140).</summary>
    static PlayableKind s_hostKind = PlayableKind.Audio;

    /// <summary>`DeviceInfo.spirc_version` — the protocol version the Connect service checks, ported verbatim from
    /// 0.2.9's `SpotifyClientIdentity`. It is NOT the app version and does not move when the client pin moves.</summary>
    public const string SpircVersion = "3.2.6";

    /// <summary>How many posted inputs the ring holds before the OLDEST is dropped. A controller holding NEXT down, an
    /// audio pump ticking at 200 ms and a dealer push can all arrive between two frames; the only ones that matter
    /// then are the newest. The drop is counted and logged — bounded, never silent.</summary>
    public const int InboxDepth = 256;

    static readonly Input[] s_inbox = new Input[InboxDepth];
    static readonly Lock s_gate = new();
    static int s_head, s_count, s_dropped;
    static bool s_wakeQueued;
    static bool s_draining, s_redrain;
    static uint s_queueVersion;

    /// <summary>Cached so <see cref="Post(in Input)"/> allocates NOTHING, however hard a button is clicked.</summary>
    static readonly Action s_drain = Drain;

    /// <summary>How many posted inputs were dropped because the ring filled between two frames. Non-zero is a stalled
    /// UI thread, not a busy network; the diagnostics page shows it.</summary>
    public static int DroppedInputs => Volatile.Read(ref s_dropped);

    // ── 3. the signals (C1: written on the UI thread, in one Batch, once per drain) ──────────────────────────────────

    /// <summary>The current playable, cross-kind. <c>IsNone</c> when idle, and — while a remote device owns playback —
    /// a row this catalog has only just allocated for the identity the cluster named.</summary>
    public static readonly Signal<EntityRef> Current = new(default);
    /// <summary>Its identity. Non-empty before <see cref="Current"/> resolves to a row, so the bar can paint a
    /// transfer immediately.</summary>
    public static readonly Signal<EntityId> CurrentId = new(default);
    /// <summary>The context it is playing from — the art tile's "Playing from…" route.</summary>
    public static readonly Signal<EntityId> ContextUri = new(default);
    /// <summary>What the foreign owner's cluster called <see cref="ContextUri"/> (a <c>spotify:list:</c> context's only
    /// name) and the artist page it came from — <c>default</c> when nobody said.</summary>
    public static readonly Signal<Queue.ContextWire> ContextLabel = new(default);
    public static readonly Signal<Phase> PhaseSignal = new(Phase.Idle);
    /// <summary><see cref="Environment.TickCount64"/> when <see cref="PhaseSignal"/> last changed (0 = never). The memory
    /// governor reads it: a blocking collection waits until the transport has been settled for a while (Residency.Heap.cs).</summary>
    public static long PhaseChangedAtMs { get; private set; }
    /// <summary>The play/pause glyph. Derived once here rather than re-derived at each of its six readers.</summary>
    public static readonly Signal<bool> IsPlaying = new(false);
    /// <summary>Refilling — distinct from <see cref="Phase.Loading"/>, which is "opening".</summary>
    public static readonly Signal<bool> Buffering = new(false);
    public static readonly Signal<Fault> Error = new(Fault.None);
    /// <summary>Drives the "Reconnecting" band and the top-edge sweep.</summary>
    public static readonly Signal<RecoveryKind> Recovery = new(RecoveryKind.None);
    public static readonly Signal<int> PositionMs = new(0);
    /// <summary>0 = unknown, and the seek bar is DISABLED rather than drawn as a full grey rail.</summary>
    public static readonly Signal<int> DurationMs = new(0);
    /// <summary>The seek generation (<see cref="State.SeekGen"/>): bumps on every LOCAL seek the reducer emits. The seek bar
    /// samples it BEFORE it posts its commit and asks <see cref="SeekLandedAfter"/> of <see cref="LastSeekLandedGen"/> (V-PA12).</summary>
    public static readonly Signal<uint> SeekGen = new(0u) { DebugName = "playback.seekGen" };
    /// <summary>The <see cref="SeekGen"/> of the last <see cref="AudioSignal.Seeked"/> that landed
    /// (<see cref="State.LastSeekLandedGen"/>) — what releases the seek rail's drop-point hold.</summary>
    public static readonly Signal<uint> LastSeekLandedGen = new(0u) { DebugName = "playback.seekLanded" };
    /// <summary>Where a live scrub gesture stands in ms (U-7): the time labels and the rail's readout show it instead of the position
    /// while the pointer drags. −1 = no scrub live. <see cref="ScrubModel"/> runs in the reducer; this is its one published number.</summary>
    public static readonly Signal<int> ScrubPositionMs = new(-1);

    /// <summary>V-PA12: did a seek NEWER than <paramref name="gen"/> land? The seek bar samples <see cref="SeekGen"/> BEFORE it
    /// posts its commit — the drain that bumps it runs later (or inline under a synchronous marshaller, which is why the sample
    /// must come first) — and its drop-point hold ends on the first <see cref="LastSeekLandedGen"/> past that sample: the
    /// commit's own generation, or a newer seek's that superseded it (the reducer drops every <c>Seeked</c> but the newest's).
    /// It never has to predict the generation the commit will get, so another seek already queued ahead of it cannot skew it.
    /// A commit the reducer does not turn into a seek (a foreign owner, a parked deck) bumps nothing, so nothing lands past the
    /// sample and <c>SeekRail.CommitHoldMs</c> is what ends the hold. Wrap-safe. Pure.</summary>
    public static bool SeekLandedAfter(uint gen, uint landedGen) => unchecked((int)(landedGen - gen)) > 0;
    /// <summary>0..1, LINEAR — the SLIDER's value (<see cref="State.SliderVolume"/>): the foreign owner's volume while
    /// one owns playback, ours otherwise. The cubic taper is the audio host's.</summary>
    public static readonly Signal<float> Volume = new(1f);
    /// <summary>0..1, LINEAR — what is HEARD: 0 while <see cref="Muted"/>, else <see cref="Volume"/>. Every volume rail shows this (the bar,
    /// the on-media overlays, the full screen, the device picker), so a mute takes each of them to 0 and an unmute back; a rail's own writes
    /// still go to <see cref="SetVolume"/>, which unmutes a raise.</summary>
    public static readonly Signal<float> HeardVolume = new(1f);
    /// <summary>Is whoever is audible muted — the foreign owner at volume 0 while one owns playback, else our sink muted
    /// or our volume at 0? The ONE fact every mute glyph reads (<see cref="ToggleMute"/> flips it).</summary>
    public static readonly Signal<bool> Muted = new(false);
    /// <summary>The device that owns playback does not let a controller set its volume (<see cref="State.VolumeFixed"/>: an
    /// iPhone's <c>disable_volume</c>). Every volume rail reads it and draws disabled (<c>Theming.VolumeSlider</c>); a volume
    /// key or a mute meanwhile is refused and said (<see cref="RemoteVerb.VolumeFixed"/>).</summary>
    public static readonly Signal<bool> VolumeFixed = new(false) { DebugName = "playback.volumeFixed" };
    public static readonly Signal<bool> Shuffle = new(false);
    public static readonly Signal<RepeatMode> Repeat = new(RepeatMode.Off);
    /// <summary>The toggles the playing context forbids here and why (<see cref="State.LiveLocks"/>; the DJ forbids shuffle and repeat,
    /// plan-dj §2.5): every shuffle and repeat button reads it and draws disabled, its tooltip saying why.</summary>
    public static readonly Signal<LockFacts> LockedToggles = new(default) { DebugName = "playback.lockedToggles" };

    /// <summary>The DJ playing here, as the surfaces draw it (<see cref="Dj.Facts"/>: "Let DJ pick", the segment line); default while no DJ
    /// session is the deck's context on this device.</summary>
    public static readonly Signal<Dj.Facts> DjNow = new(default) { DebugName = "playback.djNow" };

    /// <summary>What <see cref="LockedToggles"/> states.</summary>
    public readonly record struct LockFacts(ToggleLock Bits, LockReason Reason)
    {
        /// <summary>Shuffle may not be toggled.</summary>
        public bool Shuffle => (Bits & ToggleLock.Shuffle) != 0;
        /// <summary>Repeat may not be turned on (either repeat is forbidden: the button cycles through both).</summary>
        public bool Repeat => (Bits & (ToggleLock.RepeatContext | ToggleLock.RepeatTrack)) != 0;
    }
    /// <summary>The FOLDED enablement — restrictions, phase, error and (while live) the DVR window, decided once.</summary>
    public static readonly Signal<bool> CanSeek = new(false);
    /// <summary>May playback move to another device (or here) right now? False while a foreign owner refuses a transfer (a DJ while it
    /// talks, <see cref="State.TransferRestricted"/>): the device picker reads it and says why instead of offering the move.</summary>
    public static readonly Signal<bool> CanTransfer = new(true) { DebugName = "playback.canTransfer" };
    public static readonly Signal<bool> CanSkipNext = new(false);
    public static readonly Signal<bool> CanSkipPrev = new(false);
    /// <summary>The context's own Next / Previous permission, NOT folded with the error state — what the player bar
    /// needs to keep skipping armed while a dead row sits on the deck (<c>State.NextAllowedByContext</c>).</summary>
    public static readonly Signal<bool> NextAllowedByContext = new(false);
    public static readonly Signal<bool> PrevAllowedByContext = new(false);
    /// <summary>Us / Foreign / Nobody — the ONE authority every router, badge and publisher reads.</summary>
    public static readonly Signal<Owner> OwnerSignal = new(Owner.Nobody);
    /// <summary>The active Connect device's row in <see cref="Devices"/>, or -1. Owner-DERIVED: there is no
    /// <c>is_active</c> fallback anywhere in the app.</summary>
    public static readonly Signal<int> ActiveDeviceSlot = new(-1);
    /// <summary>The whole live timeline as ONE value, so the bar can never render a half-updated mix.</summary>
    public static readonly Signal<LiveWindow> Live = new(LiveWindow.None);
    /// <summary>The DECIDED edge state (hysteresis). The UI may never re-derive it — it did once, and shipped a
    /// flicker bug.</summary>
    public static readonly Signal<bool> IsBehindLive = new(false);
    /// <summary>UNIX ms this device tuned in at; <c>&lt;= 0</c> means "not known" and the label falls back to the
    /// reported position, never to 0:00.</summary>
    public static readonly Signal<long> TunedInAtMs = new(0L);
    /// <summary>The stream's quality badge, cleared the moment a remote device owns playback.</summary>
    public static readonly Signal<StringId> StreamFormat = new(StringId.Empty);
    /// <summary>Is the LOCAL video host what is actually playing? The lyrics peek suppresses itself — and stops its clock —
    /// on this. Never true while a foreign device owns playback (<see cref="VideoFacts.Remote"/>).</summary>
    public static readonly Signal<bool> VideoActive = new(false);
    /// <summary>THE video facts of the row on the deck (<see cref="VideoFacts.Of"/>), local or a foreign owner's: the one
    /// answer every "has video / which mode / may it switch" reader binds — the player bar, the placement menu, the availability
    /// fold, the warm keeper, the now-playing face, the probe.</summary>
    public static readonly Signal<VideoFacts> DeckVideo = new(default) { DebugName = "playback.deckVideo" };

    /// <summary>The deck's video facts as every surface reads them, derived once per drain from <see cref="State.Video"/> and
    /// <see cref="State.Kind"/>.</summary>
    /// <param name="HasVideo">The row has a music video (locally: the catalogue's verdict; remotely: the owner offers the switch
    /// to video or already plays it).</param>
    /// <param name="Known">Someone has ruled on it — unknown is not "no video", and a fold keeps what it has.</param>
    /// <param name="OnVideo">The row plays as video (locally: the video host holds a live load; remotely: the owner's player is video).</param>
    /// <param name="CanSwitchToVideo">A switch to video may be asked now.</param>
    /// <param name="CanSwitchToAudio">A switch back to audio may be asked now.</param>
    /// <param name="Remote">A foreign device owns playback: a switch is a Connect signal to it, never a host swap here.</param>
    /// <param name="ManifestId">The video's manifest id (interned 32 hex), or empty.</param>
    public readonly record struct VideoFacts(bool HasVideo, bool Known, bool OnVideo, bool CanSwitchToVideo, bool CanSwitchToAudio,
        bool Remote, StringId ManifestId)
    {
        /// <summary>The facts of <paramref name="s"/>. PURE.</summary>
        public static VideoFacts Of(in State s)
        {
            RowVideo v = s.Video;
            if (s.Own.Kind == Owner.Foreign)
            {
                bool onVideo = s.HasCurrent && s.Kind == PlayableKind.Video;
                bool has = s.HasCurrent && ((v.Offered & VideoSignals.SwitchToVideo) != 0 || onVideo);
                return new VideoFacts(has, v.Known || onVideo, onVideo,
                    s.HasCurrent && (v.Offered & VideoSignals.SwitchToVideo) != 0,
                    s.HasCurrent && (v.Offered & VideoSignals.SwitchToAudio) != 0, Remote: true, v.ManifestId);
            }
            bool local = s.HasCurrent && s.Kind == PlayableKind.Video && !s.Parked
                && s.Phase is Phase.Loading or Phase.Playing or Phase.Paused;
            bool hasVideo = s.HasCurrent && v.HasVideo;
            return new VideoFacts(hasVideo, v.Known, local, hasVideo && !local, local, Remote: false, v.ManifestId);
        }
    }
    /// <summary>Bumped to ask the shell to open the device picker (a toast's action, a media-key fallback).</summary>
    public static readonly Signal<int> DevicePickerRequest = new(0);
    /// <summary>The identity of the last row the deck stepped past ON ITS OWN because its load failed for good
    /// (<see cref="AutoSkip"/>, <see cref="Effects.SkippedUnavailable"/>) — a natural end landing on a track the catalog
    /// no longer resolves. The shell's toast names it; <see cref="SkippedUnavailableCount"/> bumps with every skip, so a
    /// watcher fires per skip even when the same identity dies twice.</summary>
    public static readonly Signal<EntityId> LastSkippedUnavailable = new(default);
    /// <inheritdoc cref="LastSkippedUnavailable"/>
    public static readonly Signal<uint> SkippedUnavailableCount = new(0u);
    /// <summary>Bumps every time a claim of ours is REJECTED — the server's verdict (or its expiry) left another device
    /// the owner (<see cref="Effects.ClaimRejected"/>, logged <c>connect.claim.rejected</c>). The shell's "Couldn't take
    /// over playback" toast watches it; a counter so a second rejection fires a second toast.</summary>
    public static readonly Signal<uint> ClaimRejectedCount = new(0u);
    /// <summary>Bumps every time a transfer we sent is refused (<see cref="Effects.TransferFailed"/>): nothing moved, the
    /// deck is parked where it was. The shell's toast watches it.</summary>
    public static readonly Signal<uint> TransferFailedCount = new(0u);

    /// <summary>Per-effect in-flight bits (D21). A button that should feel instant IGNORES these (Next / Prev / Seek);
    /// a button that must not double-fire reads one and renders disabled + spinner (Transfer). The decision is a
    /// one-line bind in the UI; the mechanism underneath is identical for every button.</summary>
    public static class Pending
    {
        public static readonly Signal<bool> Load = new(false);
        public static readonly Signal<bool> Transfer = new(false);
    }

    // ── 4. the device roster (ch 20 §7 asks for its home; this is it) ───────────────────────────────────────────────

    /// <summary>The Connect roster, as the last cluster stated it — the rows the picker paints and the ONLY place a
    /// device-id STRING lives. The core folds identity as a <see cref="DeviceHash"/>; the outbound routes need the
    /// text, so the translation happens exactly here and nowhere else.</summary>
    public static class Devices
    {
        public struct Row
        {
            public ulong Hash;
            /// <summary>The device id as TEXT — the only place one exists outside the wire. Null on a slot the roster
            /// has grown into and not yet filled, which is why every reader goes through <see cref="IdOf"/>.</summary>
            public string? Id;
            public string? Name;
            public Spotify.Decode.DeviceKind Kind;
            /// <summary>0..65535, the wire scale.</summary>
            public int Volume;
            public bool IsActive;
            /// <summary>A controller cannot set its volume (<see cref="Spotify.Decode.ClusterDevice.VolumeFixed"/>): no volume PUT
            /// goes to it and every volume rail shows it disabled while it owns playback (<see cref="VolumeFixed"/>).</summary>
            public bool VolumeFixed;
            /// <summary>It takes shuffle and repeat as one <c>set_options</c> (capability 25,
            /// <see cref="Spotify.Decode.ClusterDevice.SupportsSetOptions"/>).</summary>
            public bool SupportsSetOptions;
            /// <summary>What the device says it plays (<c>player_state.playback_quality</c>) — set on the ACTIVE row only, the one
            /// the cluster's player state belongs to; not <c>Present</c> on every other row.</summary>
            public Spotify.Decode.PlaybackQuality Quality;
            /// <summary>Where the device itself plays (<c>audio_output_device_info</c>): the output's name ("AirPods Max"), null when
            /// it stated none, and its type (1 built-in speaker, 3 bluetooth, …).</summary>
            public string? OutputName;
            public byte OutputType;
            internal ulong OutputHash;
        }

        static Row[] s_rows = new Row[8];
        static int s_count;
        static uint s_version;

        /// <summary>Bumps whenever the roster changed — the number the picker's bound list compares.</summary>
        public static readonly Signal<uint> Changed = new(0u) { DebugName = "devices.roster" };

        public static ReadOnlySpan<Row> Rows => s_rows.AsSpan(0, s_count);
        public static int Count => s_count;

        public static int SlotOf(ulong hash)
        {
            if (hash == 0) return -1;
            for (int i = 0; i < s_count; i++) if (s_rows[i].Hash == hash) return i;
            return -1;
        }

        public static string IdOf(ulong hash)
        {
            int slot = SlotOf(hash);
            return slot < 0 ? "" : s_rows[slot].Id ?? "";
        }

        public static string NameOf(ulong hash)
        {
            int slot = SlotOf(hash);
            return slot < 0 ? "" : s_rows[slot].Name ?? "";
        }

        /// <summary>Does the device take shuffle and repeat as one <c>set_options</c> (<see cref="Row.SupportsSetOptions"/>)?
        /// False for a device the roster does not hold.</summary>
        public static bool SupportsSetOptions(ulong hash)
        {
            int slot = SlotOf(hash);
            return slot >= 0 && s_rows[slot].SupportsSetOptions;
        }

        /// <summary>Replace the roster from one cluster. Strings are only materialised for a hash the roster does not
        /// already hold, so a 1 Hz heartbeat over five devices allocates nothing after the first push.</summary>
        internal static void Update(Spotify.Decode.ClusterBuffer buffer, in Spotify.Decode.ClusterDelta delta, ulong active)
        {
            var devices = buffer.Devices(delta.DeviceStart, delta.DeviceCount);
            if (devices.Length > s_rows.Length) Array.Resize(ref s_rows, devices.Length);
            bool changed = devices.Length != s_count;
            for (int i = 0; i < devices.Length; i++)
            {
                ref readonly var d = ref devices[i];
                ulong hash = DeviceHash(buffer.Utf8(d.Id));
                ref var row = ref s_rows[i];
                if (row.Hash != hash || row.Id is null)
                {
                    row.Hash = hash;
                    row.Id = Text(buffer, d.Id);
                    row.Name = Text(buffer, d.Name);
                    changed = true;
                }
                else if (string.IsNullOrEmpty(row.Name)) row.Name = Text(buffer, d.Name);
                bool isActive = hash != 0 && hash == active;
                // The cluster's player state is the active device's: its quality goes on that row alone.
                Spotify.Decode.PlaybackQuality quality = isActive ? delta.Quality : default;
                ulong output = DeviceHash(buffer.Utf8(d.OutputName));   // a heartbeat with the same output allocates nothing
                if (row.OutputHash != output)
                {
                    row.OutputHash = output;
                    row.OutputName = d.OutputName.IsEmpty ? null : Text(buffer, d.OutputName);
                    changed = true;
                }
                if (row.Kind != d.Kind || row.Volume != d.Volume || row.IsActive != isActive || row.VolumeFixed != d.VolumeFixed
                    || row.SupportsSetOptions != d.SupportsSetOptions || row.Quality != quality || row.OutputType != d.OutputType) changed = true;
                row.Quality = quality;
                row.OutputType = d.OutputType;
                row.Kind = d.Kind;
                row.Volume = d.Volume;
                row.IsActive = isActive;
                row.VolumeFixed = d.VolumeFixed;
                row.SupportsSetOptions = d.SupportsSetOptions;
            }
            s_count = devices.Length;
            if (!changed) return;
            Changed.Value = ++s_version;
        }

        /// <summary>`--fake`'s roster (<see cref="UseFakeConnect"/>): the rows a cluster would put, every device inactive.</summary>
        internal static void Seed(ReadOnlySpan<FakeConnectDevice> devices)
        {
            if (devices.Length > s_rows.Length) Array.Resize(ref s_rows, devices.Length);
            for (int i = 0; i < devices.Length; i++)
                s_rows[i] = new Row
                {
                    Hash = DeviceHash(devices[i].Id), Id = devices[i].Id, Name = devices[i].Name, Kind = devices[i].Kind, Volume = devices[i].Volume,
                    VolumeFixed = devices[i].VolumeFixed, Quality = devices[i].Quality, OutputName = devices[i].OutputName,
                    OutputType = devices[i].OutputType,
                };
            for (int i = devices.Length; i < s_count; i++) s_rows[i] = default;
            s_count = devices.Length;
            Changed.Value = ++s_version;
        }

        /// <summary>`--fake`: the active device states another <c>playback_quality</c> (the inspector's `transport do=remotequality`), as a
        /// cluster push re-stating it would. False when no device is active.</summary>
        public static bool RestateActiveQualityForInspect(Spotify.Decode.PlaybackQuality quality)
        {
            for (int i = 0; i < s_count; i++)
            {
                if (!s_rows[i].IsActive) continue;
                if (s_rows[i].Quality == quality) return true;
                s_rows[i].Quality = quality;
                Changed.Value = ++s_version;
                return true;
            }
            return false;
        }

        /// <summary>`--fake`: the cluster's active flag moves to <paramref name="hash"/>.</summary>
        internal static void MarkActive(ulong hash)
        {
            for (int i = 0; i < s_count; i++) s_rows[i].IsActive = s_rows[i].Hash == hash;
            Changed.Value = ++s_version;
        }

        static string Text(Spotify.Decode.ClusterBuffer buffer, TextRef reference)
        {
            var utf8 = buffer.Utf8(reference);
            return utf8.IsEmpty ? "" : System.Text.Encoding.UTF8.GetString(utf8);
        }
    }

    // ── 5. boot ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Called once by <c>App.cs</c>, after <c>Platform.Boot</c> / <c>Entities.Boot</c> / <c>Spotify.Boot</c>.
    /// It creates nothing that can fail and opens nothing: the audio pump and the OS bridges arm themselves on their
    /// own first use, so a <c>--fake</c> run and a unit test both boot the reducer with no device anywhere.</summary>
    public static void Boot()
    {
        s_state = State.Initial;
        s_state.EpisodeRate = ValidEpisodeSpeed(Platform.Settings.Get(EpisodeSpeedKey));
        EpisodeSpeed.SetIfChanged(s_state.EpisodeRate);
        s_state.Us = DeviceHash(Platform.DeviceId);
        s_identity = new DeviceIdentity(
            Platform.DeviceId,
            Environment.MachineName + " - Wavee",                       // what every other client's picker shows for this box
            Spotify.Identity.ClientId,
            System.Runtime.InteropServices.RuntimeInformation.OSDescription, // actual operating system
            Spotify.Identity.ClientVersion,                // `DeviceInfo.device_software_version`
            SpircVersion, Spotify.Audio.CanDerive);

        if (Platform.Settings.Get(Platform.Keys.RememberVolume))
        {
            s_state.Volume = Math.Clamp(Platform.Settings.Get(Platform.Keys.SavedVolume), 0f, 1f);
            // A remembered mute is the sink's (the level stays for the unmute). The audio session applies `Muted` as it opens; the boot's
            // publish sets it.
            s_state.SinkMuted = Platform.Settings.Get(Platform.Keys.SavedMuted);
        }
        // The video host's level follows the reducer only through the volume EFFECT, which fires on a change - and setting
        // the level it already has is no change. Seeded here, or every video opened at Video.s_volume's 1.0 (full volume,
        // whatever the slider and the stored volume said - a stored 0 included) until the slider was moved (2026-11-07).
        // Its mute likewise, and the audio host's too: the mute effect fires on a change only, and an audio session opens with
        // `Audio.Muted` (not the reducer's), so a remembered mute left unseeded played the first song audibly.
        Video.SetVolume(Audio.VolumeTaper.Amplitude(s_state.Volume));
        Video.SetMuted(s_state.SinkMuted);
        Audio.SetMuted(s_state.SinkMuted);

        // The dealer's mailbox wakes us; the drain reads it. One closure, made once.
        Spotify.Connect.Wake = static () => ToUi(s_drain);
        // The session reaching Online asks for the hello; the snapshot is ours, so it is captured on the UI thread.
        s_hellos = 0;
        Spotify.Connect.Hello = static () => ToUi(s_hello);
        s_boundScope = Entities.Current;                    // the scope the deck's slots belong to (G-241, Rebind)
        WatchSession();                                    // every transition into Online → Input.SessionOnline
        InstallVideoFactsWatch();                          // a late association land → the offer's second PUT (G-143)

        Publish();
        StartTicker();
        Log.Info("playback", "boot device=" + Platform.Redact(Platform.DeviceId) + " volume=" + s_state.Volume.ToString("0.00"));
    }

    /// <summary>The live state, for a diagnostics row or a shell that needs the whole value at once. A COPY — nobody
    /// outside this file writes playback state (C1).</summary>
    public static State Snap() => s_state;

    /// <summary>The value a connect-state PUT encodes, captured NOW: this device's identity, our volume, and — while we
    /// own playback — the player half (<see cref="Snapshot.Of"/>). UI THREAD (it reads the reducer's state, C1). The
    /// session's hello and a headless host's <c>--connect</c> announce both send it through
    /// <c>Spotify.Connect.PublishNow</c>; the message id is minted by the glue.</summary>
    public static Snapshot SnapshotForConnect(PublishReason reason = PublishReason.NewDevice)
    {
        // The offer is the reducer's own facts (State.Video): the interned manifest id resolves without allocating.
        bool hasVideo = s_state.Video.HasVideo;
        StringId manifest = s_state.Video.ManifestId;
        long now = FrameNowMs();
        WireExtras wire = CaptureWire(now);                // the parity half (G-240), Playback.Host.Wire.cs
        Snapshot snap = Snapshot.Of(in s_state, in s_identity, reason, 0, UnixNowMs(), now, CurrentUid(), hasVideo,
            hasVideo && !manifest.IsEmpty ? Entities.Strings.Resolve(manifest) : "", in wire);
        return Mix.OnWire(in snap, in s_state, now);     // #48 M7: a mixed list as the official player states it (Playback.Mix.Wire.cs)
    }

    /// <summary>Which reason a hello carries: the first announce of this boot is <see cref="PublishReason.NewDevice"/>,
    /// every later one (a reconnect's fresh connection id) <see cref="PublishReason.NewConnection"/>. Both reach the
    /// glue as its NewDevice route (<see cref="WireReason"/>); the body's put_state_reason tells the service which. PURE.</summary>
    public static PublishReason HelloReason(int announcedBefore)
        => announcedBefore <= 0 ? PublishReason.NewDevice : PublishReason.NewConnection;

    static long s_pickerAtMs;

    /// <summary>A device picker just opened: tell the cluster, as the official client does — a put-state with reason
    /// PICKER_OPENED (device info; our player half only while we own playback) and, with it, an empty POST to
    /// <c>cluster/wake-devices</c> so the other devices re-announce themselves before the list is read. Rate-limited
    /// (<see cref="Spotify.Connect.PickerGapMs"/>) and silent without a connection (a held picker announce would be a stale
    /// hello). UI THREAD: the snapshot reads the reducer's state (C1).</summary>
    public static void PickerOpened()
    {
        long now = FrameNowMs();
        if (Spotify.Current.ConnectionId.IsEmpty || !Spotify.Connect.PickerDue(now, s_pickerAtMs)) return;
        s_pickerAtMs = now;
        Snapshot snapshot = SnapshotForConnect(PublishReason.PickerOpened);
        Spotify.Connect.PublishNow(in snapshot, Spotify.Connect.PutReason.PickerOpened);
        Spotify.Api.Run(() => Spotify.Connect.WakeDevices(CancellationToken.None));
    }

    /// <summary>A device fact the wire reads changed outside the reducer (the private-session switch, <c>SettingsVerbs.SetPrivateSession</c>):
    /// put this device's state again so the cluster sees it now, not at the next state change. Silent without a connection (the next
    /// hello carries it). UI THREAD: the snapshot reads the reducer's state (C1).</summary>
    public static void RepublishDeviceState()
    {
        if (Spotify.Current.ConnectionId.IsEmpty) return;
        Announce(PublishReason.PlayerStateChanged);
    }

    static int s_hellos;
    static readonly Action s_hello = static () =>
    {
        Rebind();                                          // the welcome that preceded Online may have switched scope (G-241)
        Announce(HelloReason(s_hellos++));
    };

    // ── 6. in: Post (any thread) ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Post one input. Thread-safe, allocation-free, and bounded. It does NOT run <see cref="Step"/> — the
    /// value goes into the ring and the UI thread folds it at the top of the next frame, inside one Batch (C1/C3).
    ///
    /// <para>Calling it from the UI thread is the same thing: the input still waits for the drain, so a reducer can
    /// never re-enter itself from an effect.</para></summary>
    public static void Post(in Input i)
    {
        if (i.Kind is InputKind.Next or InputKind.Prev) Crash.Trail.Note(Crash.AppTrail.TrackSkip, i.Kind == InputKind.Next ? 1 : -1);
        bool wake;
        lock (s_gate)
        {
            if (s_count == InboxDepth)
            {
                // Drop the OLDEST: the newest input is the one that matters when a burst outruns a frame.
                s_head = (s_head + 1) % InboxDepth;
                s_count--;
                s_dropped++;
            }
            s_inbox[(s_head + s_count) % InboxDepth] = i;
            s_count++;
            wake = !s_wakeQueued;
            s_wakeQueued = true;
        }
        if (wake) ToUi(s_drain);
    }

    /// <summary>Ask for a drain without an input — a queue write the next drain's watch must see.</summary>
    static void RequestDrain()
    {
        bool wake;
        lock (s_gate) { wake = !s_wakeQueued; s_wakeQueued = true; }
        if (wake) ToUi(s_drain);
    }

    // ── 7. the drain (UI thread) ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>ONE DRAIN = ONE BATCH = ONE RENDER (C3). Connect's mailbox first — those results are older than
    /// anything posted since — then an inbound load, the queue watch and the ring, then the effects once, then the
    /// signals once. RE-ENTRANT-SAFE: a marshaller that runs a posted drain inline (a test's, a headless loop's) marks
    /// the running drain to go round once more instead of nesting inside its Execute.</summary>
    static void Drain() => Drain(null);

    static void Drain(Action? localCommand)
    {
        if (s_draining) { s_redrain = true; return; }
        s_draining = true;
        try
        {
            do
            {
                s_redrain = false;
                lock (s_gate) s_wakeQueued = false;

                long now = FrameNowMs();
                Rebind();                                  // a scope switch re-slots the deck before anything reads it (G-241)
                DrainConnect(now);                         // the mailbox and the host's Connect intakes, in arrival order
                WatchQueue(now);

                while (true)
                {
                    Input i;
                    lock (s_gate)
                    {
                        if (s_count == 0) break;
                        i = s_inbox[s_head];
                        s_inbox[s_head] = default;         // release the references the value holds
                        s_head = (s_head + 1) % InboxDepth;
                        s_count--;
                    }
                    StepOne(in i);
                }

                FinishDrain(now);
                if (localCommand is not null)
                {
                    // Check a local API command after every older mailbox item and reducer input committed.
                    // Its own inputs step here before a later owner observation can change their routing.
                    s_localCommandThread = Environment.CurrentManagedThreadId;
                    try { localCommand(); }
                    finally { s_localCommandThread = 0; }
                    localCommand = null;
                    WatchQueue(now);
                    FinishDrain(now);
                }
            }
            while (s_redrain);
        }
        finally { s_draining = false; }
    }

    static void FinishDrain(long now)
    {
        // Queue rewrites precede the follow, including a repeat-context wrap's next lap (#215).
        if (s_fx.Reorder) { s_fx.Reorder = false; ReorderQueue(s_fx.ReorderShuffle, now); }
        if (s_fx.Lap)
        {
            s_fx.Lap = false;
            if (FollowsQueue(in s_state, Queue.RefAt(s_state.Cursor.Index)) && Queue.Lap(in s_state.Cursor)) WatchQueue(now);
        }
        PlanNarration(now);
        FollowQueue(now);
        ObserveVideoFacts(now);
        Execute();
        Mix.Follow(in s_state);
        s_forward.Clear();
        AbandonInvalidLocalContext();
        Publish();
    }

    /// <summary>One Step, and the play report it produced. The report is the one slot that is a SEQUENCE (a registration
    /// must close before the next opens), so it is drained here, per Step, and never coalesced (G-076).</summary>
    static void StepOne(in Input i)
    {
        Owner ownerBefore = s_state.Own.Kind;
        ulong deviceBefore = s_state.Own.Device;
        ClaimPhase claimBefore = s_state.Own.Claim;
        if (i.Kind == InputKind.Play && !i.Context.Equals(s_wireOriginContext)) s_wireOrigin = null;
        uint loadBefore = s_state.LoadEpoch;
        if (i.Kind == InputKind.Next) HintFacts.Skipped();   // a local Next, read before the step moves the position (hints #4)
        Step(ref s_state, in i, ref s_fx);
        if (ownerBefore != s_state.Owner || deviceBefore != s_state.Own.Device) s_localOwnershipGeneration++;
        if (ownerBefore == Owner.Us && s_state.Owner != Owner.Us)
            MaintainQueue.OwnershipLost(i.Kind == InputKind.Transfer || s_state.Owner == Owner.Foreign);
        if (i.Kind is InputKind.Release && (ReleaseCause)i.IntArg != ReleaseCause.TransferAway || i.Kind == InputKind.Stop)
            MaintainQueue.SessionReleased();
        if (i.Kind == InputKind.Release && (ReleaseCause)i.IntArg == ReleaseCause.Logout && Entities.Current is not null)
        {
            ++s_contextSeq;
            Queue.Clear();
        }
        if (s_state.LoadEpoch != loadBefore && (s_fx.Load || s_fx.Adopt))
            WireStarted(PlayerSession.CauseOf(i.Kind == InputKind.Play, (ClaimCause)(byte)(i.LongArg & 0xFF), s_fx.TakeoverSeed));
        if (i.Kind == InputKind.SetSpeed || (i.Kind == InputKind.RemoteCommand && i.Command.Kind == RemoteCmd.SetPlaybackSpeed))
        {
            EpisodeSpeed.SetIfChanged(s_state.EpisodeRate);
            if (s_registration.Open) Spotify.Telemetry.RateChanged(ref s_registration, s_state.PosMs, s_state.ContentRate);
            Audio.SetRate(s_state.ContentRate);
            Video.SetRate(s_state.ContentRate);
        }
        LogOwnerTransition(ownerBefore, deviceBefore, claimBefore);
        if (s_fx.Play.Events == PlayEvents.None) return;
        PlayReport report = s_fx.Play;
        s_fx.Play = default;
        RunPlayReport(in report);
    }

    /// <summary>B5: the ONE always-on line that answers "did we just gain, lose or hand off Connect ownership, and
    /// why" — the diagnostics page has the verdict; the log the user actually sends did not (2026-09-16/18's
    /// invisibility reports both traced back to state no log line carried). Compares <c>s_state.Own</c> before and
    /// after the Step that just ran — the pure fold (<c>Playback.Ownership.Fold</c>, owner D's file) stays free of
    /// logging, so this is the ONLY place a transition is noted. A Kind change or a Device change is exactly what the
    /// fold's own StopHost / ClaimRejected rows produce (`ToForeign` sets one or the other every time), so diffing the
    /// public state is a complete, precise proxy for those internal flags without threading them out of the fold.</summary>
    static void LogOwnerTransition(Owner ownerBefore, ulong deviceBefore, ClaimPhase claimBefore)
    {
        Owner ownerAfter = s_state.Own.Kind;
        ulong deviceAfter = s_state.Own.Device;
        if (ownerAfter == ownerBefore && deviceAfter == deviceBefore) return;

        string cause = claimBefore == ClaimPhase.Protected && ownerAfter == Owner.Foreign ? "claim-rejected"
            : ownerAfter == Owner.Foreign ? "takeover"
            : ownerAfter == Owner.Nobody ? s_state.Own.Cause.ToString()
            : ownerAfter == Owner.Us ? "claimed"
            : "cluster";
        Log.Info("playback", "connect.owner " + ownerBefore + " → " + ownerAfter + " (" + cause + ")"
            + " fx=" + (s_fx.Stop ? "Stop" : "-") + " claim=" + s_state.Own.Claim + " claimMsg=" + s_state.Own.ClaimMsgId);
    }

    /// <summary>Fold an input made on the UI thread: inline when a drain is running (so it lands in THIS drain's
    /// effects), posted otherwise.</summary>
    static void Apply(in Input i)
    {
        if (s_draining) StepOne(in i);
        else Post(in i);
    }

    /// <summary>One mailbox item → inputs, here and nowhere else. An item minted under a session that has since closed is
    /// dropped (G-036) — it describes a connection that no longer exists. The buffer a cluster item carries is handed back
    /// the moment its fold has read it — hold a <see cref="TextRef"/> past that and the pool starves. The ORDER the items
    /// and the host's own intakes are taken in is `Playback.Host.Remote.cs`'s `DrainConnect`.</summary>
    static void FoldItem(in Spotify.Connect.Item item, long now)
    {
        try
        {
            if (item.Epoch != Spotify.Current.Epoch) return;
            switch (item.Kind)
            {
                case Spotify.Connect.ItemKind.Cluster:
                    FoldCluster(in item, now);
                    break;
                case Spotify.Connect.ItemKind.RemoteCommand:
                    MixPreview.OnRemoteCommand(item.Command.Kind);   // #48 M5: the editor's pause / resume around its previews
                    StepOne(Input.Controller(in item.Command, now, SkipTargetOf(in item.Command)));
                    break;
                case Spotify.Connect.ItemKind.Volume:
                    // THIS device's volume, set by a controller: applied and announced, never forwarded (G-073).
                    StepOne(Input.RemoteVolume(item.Volume, item.VolumeMessageId, now));
                    break;
            }
        }
        finally { Spotify.Connect.Release(in item); }
    }

    /// <summary>The queue row an inbound skip_next that NAMES a track means (<see cref="Queue.SkipTarget"/>: uid first, then
    /// uri), or −1 — a plain skip, or a name we hold nowhere ahead of the cursor, which the reducer steps one row on. The
    /// capture of 2026-10-01 showed the official client naming rows 2 and 4-5 ahead; stepping one row played the wrong song.
    /// UI thread: the uid book is ours alone.</summary>
    static int SkipTargetOf(in Spotify.Decode.RemoteCommand c)
    {
        if (c.Kind != RemoteCmd.SkipNext || (c.Track.IsEmpty && c.TrackUidHash == 0)) return -1;
        ulong itemId = c.TrackUidItemId != 0 ? c.TrackUidItemId : s_uids.FindByHash(c.TrackUidHash);
        int at = Queue.SkipTarget(Queue.Rows, default(LiveRowIds), s_state.Cursor.Index, itemId, c.Track);
        Log.Info("playback", at >= 0 ? "skip_next names a row: jumping to queue index " + at
            : "skip_next names a track not ahead of the cursor: advancing one row");
        return at;
    }

    /// <summary>One cluster → the two PURE values the core folds: the ownership <see cref="ClusterFrame"/> and the
    /// mirrored <see cref="RemoteState"/>. Every id becomes a hash or an <see cref="EntityId"/> HERE, so the reducer
    /// never sees a <see cref="TextRef"/>, never resolves a string and never routes off a raw cluster id.</summary>
    static void FoldCluster(in Spotify.Connect.Item item, long now)
    {
        Spotify.Decode.ClusterBuffer? buffer = item.Buffer;
        if (buffer is null) return;
        FoldCluster(buffer, in item.Delta, now);
    }

    /// <summary><see cref="FoldCluster(in Spotify.Connect.Item, long)"/>'s body over a decoded cluster: the dealer's push, or the
    /// inspector's (`dj do=cluster`, folded at the top of a drain as a push is). The caller returns the buffer.</summary>
    static void FoldCluster(Spotify.Decode.ClusterBuffer buffer, in Spotify.Decode.ClusterDelta d, long now)
    {
        ulong active = DeviceHash(buffer.Utf8(d.ActiveDeviceId));
        Devices.Update(buffer, in d, active);
        Dj.NoteRemoteFace(buffer, in d);                    // AI DJ: an owner's narration item, staged as a row when the fold asks for it
        Spotify.Connect.NoteLikedCluster(buffer, in d);     // a cluster playing the account's Liked Songs playlist names it (1.2b)

        var frame = new ClusterFrame(d.Origin, d.PutMsgId, active, d.ServerTimestampMs, d.UpdateReason,
            d.ActiveStartedPlayingAt, d.AckId);
        var remote = new RemoteState(
            d.HasTrack,
            d.HasTrack ? Identify(buffer.Utf8(d.Track.Uri)) : default,
            d.IsPlaying, d.IsPaused, d.IsBuffering,
            d.PositionAsOfMs, d.TimestampMs, d.DurationMs,
            d.Shuffling, d.Repeat, d.ActiveVolume,
            d.NoPrev, d.NoNext, d.NoSeek,
            ContextOf(buffer.Utf8(d.ContextUri)),   // the owner's context: what a takeover adopts (A4); Liked folded (5.1)
            d.HasTrack && d.Track.IsVideo, (VideoSignals)d.VideoOffered, (VideoSignals)d.VideoDisallowed,
            d.HasTrack ? RemoteManifest(buffer.Utf8(d.Track.AssociatedVideoId), buffer.Utf8(d.Track.Uri)) : StringId.Empty,
            d.ActiveVolumeFixed,
            // AI DJ (plan-dj §2.7): the owner's toggle locks and their reason, a transfer it refuses, a narration on its deck
            Dj.LocksOf(buffer, in d, out LockReason lockReason), lockReason, d.NoTransfer, d.HasTrack && d.Track.Narration);

        StepOne(Input.Cluster(in frame, in remote, now));
        s_state.ActiveDeviceSlot = Devices.SlotOf(s_state.ActiveDevice);
        // The owner's own queue, kept for a forwarded set_queue to echo back (G-248). A cluster the fold dropped is not it.
        if (s_state.Own.Kind == Owner.Foreign && active == s_state.Own.Device)
        {
            s_foreign.Take(buffer, in d);
            s_contextWire = WireOf(buffer, in d, remote.Context);
            CaptureForeignOrigin(buffer, in d, remote.Context);   // what a takeover publishes on as the owner
            NoteRemoteListCluster(remote.Context, buffer.Utf8(d.SessionId));   // a list it plays in Wavee's order (5.3)
            Mix.NoteRemote(buffer, in d, remote.Track);    // #48 M7: the owner's published transition and preview signals
            Dj.NoteRemoteNarration(buffer, in d);                // AI DJ: its narration's caption, for the caption surfaces
            Dj.NoteRemoteDj(buffer, in d);                       // AI DJ: its segment and whether "Let DJ pick" may be sent, for the bar
        }
        else if (s_state.Own.Kind != Owner.Foreign)
        {
            Mix.ForgetRemote();
            s_foreign.Clear();
            Dj.NoteRemoteNarration(null, default);
            Dj.NoteRemoteDj(null, default);
            ForgetRemoteList();
            if (s_state.Own.Kind == Owner.Us) s_contextWire = default;   // Nobody keeps the departed owner's snapshot, label included
        }
    }

    static ulong s_remoteManifestHash;
    static StringId s_remoteManifest;

    /// <summary>The owner's <c>associated_video_id</c> → an interned manifest id. Interned (and remembered in the resolver's memo
    /// under the row's uri, so a takeover's resolve is a memo hit) only when the bytes moved: a heartbeat allocates nothing.
    /// UI thread.</summary>
    static StringId RemoteManifest(ReadOnlySpan<byte> hex, ReadOnlySpan<byte> uri)
    {
        if (hex.Length != 32) return StringId.Empty;
        ulong hash = DeviceHash(hex) * 31UL + DeviceHash(uri);
        if (hash == s_remoteManifestHash) return s_remoteManifest;
        s_remoteManifestHash = hash;
        string text = System.Text.Encoding.ASCII.GetString(hex);
        s_remoteManifest = Entities.Strings.Intern(text);
        Video.RememberManifestId(System.Text.Encoding.UTF8.GetString(uri), text);
        return s_remoteManifest;
    }

    /// <summary>What the last foreign cluster said about its context, published as <see cref="ContextLabel"/>.</summary>
    static Queue.ContextWire s_contextWire;
    static ulong s_contextWireHash;

    /// <summary>The owner's label for its context. The description string is made only when the cluster's bytes moved,
    /// so a heartbeat allocates nothing. The referrer is parsed pure (gid form only — <c>TryParseGid</c> never interns).</summary>
    static Queue.ContextWire WireOf(Spotify.Decode.ClusterBuffer buffer, in Spotify.Decode.ClusterDelta d, EntityId context)
    {
        ReadOnlySpan<byte> description = buffer.Utf8(d.ContextDescription), referrer = buffer.Utf8(d.ReferrerIdentifier);
        ulong hash = DeviceHash(description) * 31UL + DeviceHash(referrer);
        if (hash == s_contextWireHash && context.Equals(s_contextWire.Context)) return s_contextWire;
        s_contextWireHash = hash;
        EntityId.TryParseGid(referrer, out EntityId from);
        return new Queue.ContextWire(context, description.IsEmpty ? "" : System.Text.Encoding.UTF8.GetString(description), from);
    }

    /// <summary>A wire uri → a packed identity. UI thread, so the text form may intern (C1).</summary>
    static EntityId Identify(ReadOnlySpan<byte> utf8) => utf8.IsEmpty ? default : EntityId.Parse(utf8);

    /// <summary>A context uri a cluster or a controller names, as Wavee names it: the account's Liked Songs PLAYLIST
    /// (<c>Spotify.Connect.KnownLikedPlaylist</c>) is Wavee's own Liked Songs, everything else is itself (remote-play plan 5.1).
    /// The official client plays Liked Songs on another device as that playlist (bro.saz 352), and the phone then publishes
    /// it as its context (capture record #1702: context_uri the playlist, format_list_type liked-songs). Mirrored as a
    /// playlist, Wavee showed a second "Liked Songs" — the playlist page, 458 rows (log route pl:spotify:playlist:37i9…) — and
    /// its own Liked page neither toggled nor named the play (gap analysis 2.9). Folded, the now-playing line says Liked Songs,
    /// opening the context goes to Wavee's Liked page, and its ▶ pauses and resumes what plays. The playlist is learned from
    /// such a cluster before this fold reads it (<c>Spotify.Connect.NoteLikedCluster</c>, only when its
    /// liked_songs_collection_uri names THIS account, so a Jam host's Liked list stays a playlist). UI thread (the parse
    /// interns); a heartbeat of any other context costs one length compare.</summary>
    static EntityId ContextOf(ReadOnlySpan<byte> utf8)
        => Spotify.Connect.IsKnownLikedPlaylist(utf8) ? EntityId.Parse(EntityUri.LikedCollection.AsSpan()) : Identify(utf8);

    /// <summary>Anything that edits the queue — a page's "Add to queue", a controller, an autoplay append, a reorder —
    /// bumps its version; the reducer re-arms the next row on the change (G-112).</summary>
    static void WatchQueue(long now)
    {
        if (Entities.Current is null) return;
        uint version = Queue.Version;
        if (version == s_queueVersion) return;
        s_queueVersion = version;
        StepOne(Input.QueueChanged(now));
    }

    static Scope? s_followScope;
    static int s_followIndex = -1;
    static uint s_followVersion;

    /// <summary>Put the queue's buckets back under the deck once the ring has folded (<see cref="FollowsQueue"/> says
    /// when; <c>Queue.Follow</c> rewrites nothing when they already match). A follow that did rewrite bumps the queue's
    /// version, and the watch re-arms the next row inside THIS drain, so the pump is told the row that really follows —
    /// after a Previous into history that is the history row, not the one the stale buckets skipped to. Skipped outright
    /// while neither the cursor nor the queue has moved since the last follow, so a position tick copies nothing.</summary>
    static void FollowQueue(long now)
    {
        Scope? scope = Entities.Current;
        if (scope is null || s_state.Cursor.IsNone) return;
        int index = s_state.Cursor.Index;
        if (ReferenceEquals(scope, s_followScope) && index == s_followIndex && Queue.Version == s_followVersion) return;
        if (!FollowsQueue(in s_state, Queue.RefAt(index))) return;
        if (Queue.Follow(in s_state.Cursor)) WatchQueue(now);
        s_followScope = scope;
        s_followIndex = index;
        s_followVersion = Queue.Version;
    }

    // ── 8. out: Execute (the effect slots, read ONCE) ───────────────────────────────────────────────────────────────

    static void Execute()
    {
        if (!s_fx.Any) { s_fx.Clear(); return; }

        // Order matters exactly once: a host that must STOP before the next stream opens has to stop first, and an
        // adoption only means something when no load replaced the voice it names.
        // A takeover re-seeds the queue and the cursor from the owner's last cluster BEFORE the load it rides with: the
        // seed bumps the queue version, and the watch re-arms the next row inside this drain (A4).
        if (s_fx.TakeoverSeed)
        {
            SeedQueueFromCluster(takeover: true);
            s_uids.ReseedCounter(Queue.Rows);         // a fresh activation restarts the q<n> mint at q0, above every uid still booked
        }
        if (s_fx.Stop) StopHost();
        if (s_fx.Load) LoadHost(s_fx.LoadRow, s_fx.LoadId, s_fx.LoadKind, s_fx.LoadEpoch, s_fx.LoadFromMs, s_fx.LoadPaused, s_fx.SeekGen, s_fx.LoadWhy);
        else if (s_fx.Adopt)
        {
            ParkAndCut.OnAdopt();                     // a gapless join while a video attached: the song is the row now, the video is moot
            PumpAdopt(s_fx.AdoptFrom, s_fx.AdoptTo);
        }
        if (s_fx.CancelPrepared) PumpCancelPrepared();
        // The host that takes the transport: the video's, except while it is still ATTACHING under the song (F151).
        bool onVideo = MediaSwitch.VideoIsAudible(s_hostKind, ParkAndCut.Attaching);
        if (s_fx.PauseHost) { ParkAndCut.OnTransport(play: false); if (onVideo) Video.Pause(); else Audio.Pause(); }
        if (s_fx.ResumeHost) { ParkAndCut.OnTransport(play: true); if (onVideo) Video.Play(); else Audio.Resume(); }
        // The scrub gesture BEFORE the seek (V-PA5): an audible scrub's release IS the seek, set INSTEAD of `Seek`; a cancel that
        // rides with a plain seek (a release the pump will not run) must have let go of the held voice first.
        if (s_fx.ScrubBegin) Audio.ScrubBegin(s_fx.ScrubMs);
        if (s_fx.ScrubMove)
        {
            if (onVideo) Video.ScrubPreview(s_fx.ScrubMs);
            else Audio.ScrubMove(s_fx.ScrubMs, s_fx.ScrubVelocity);
        }
        if (s_fx.ScrubEnd) Audio.ScrubEnd(s_fx.SeekMs, s_fx.SeekEpoch, s_fx.SeekGen);
        if (s_fx.ScrubCancel)
        {
            if (onVideo) Video.ScrubPreviewEnd();
            else Audio.ScrubCancel();
        }
        if (s_fx.Seek)
        {
            if (onVideo) Video.Seek(s_fx.SeekMs, accurate: true, s_fx.SeekGen);
            else Audio.Seek(s_fx.SeekMs, s_fx.SeekEpoch, s_fx.SeekGen);
        }
        if (s_fx.Volume)
        {
            Audio.SetVolume(s_fx.VolumeValue);
            Video.SetVolume(Audio.VolumeTaper.Amplitude(s_fx.VolumeValue));
        }
        // The registry write is the reducer's DEBOUNCED decision (V-1, V-PA11), not a side effect of every volume drain: a drag
        // used to write the setting, bump SettingsEpoch (re-rendering every settings subscriber) per frame.
        if (s_fx.PersistVolume && Platform.Settings.Get(Platform.Keys.RememberVolume))
            Platform.Settings.Set(Platform.Keys.SavedVolume, s_fx.VolumeValue);
        if (s_fx.PrepareNext) Audio.Prepare(s_fx.NextRow, s_fx.NextId, s_fx.NextKind);
        if (s_fx.Prefetch2) PumpPrefetch(s_fx.Prefetch2Row, s_fx.Prefetch2Id);   // the farther row first: the nearer one's caches stay newest
        if (s_fx.Prefetch) PumpPrefetch(s_fx.PrefetchRow, s_fx.PrefetchId);
        if (s_fx.Fetch) EnsureRow(s_fx.FetchId);
        if (s_fx.QueueAdd) EnqueueRemote(s_fx.QueueAddId);
        if (s_fx.Autoplay) RequestAutoplay(s_fx.AutoplayContext);
        if (s_fx.AutoplayPage) RequestAutoplayPage(s_fx.AutoplayPageContext);
        if (s_fx.Page) RequestPage(s_fx.PageContext);
        if (s_fx.DjJump) Dj.Jumped(s_fx.DjJumpTarget);
        if (s_fx.DjJumpAsked) DjJump("connect.signal");   // a controller's "Let DJ pick": the same press as the button's (posts its input)
        if (s_fx.VideoIntent) OnVideoIntent?.Invoke(s_fx.VideoIntentOn, s_fx.VideoIntentWhy);
        if (s_fx.SkippedUnavailable)
        {
            LastSkippedUnavailable.Value = s_fx.SkippedId;
            SkippedUnavailableCount.Value = SkippedUnavailableCount.Peek() + 1;
            Log.Info("playback", $"auto-skip: dead row {s_fx.SkippedId} stepped past (run {s_state.AutoSkips}/{AutoSkip.MaxConsecutive})");
        }
        if (s_fx.ClaimRejected)
        {
            Log.Warn("playback", "connect.claim.rejected: another device kept playback (owner=" + s_state.Owner + " device=" + Platform.Redact(Devices.IdOf(s_state.Own.Device)) + ")");
            ClaimRejectedCount.Value = ClaimRejectedCount.Peek() + 1;
        }
        if (s_fx.TransferFailed)
        {
            Log.Warn("playback", "transfer failed: the target refused it; the deck stays parked at the last position");
            TransferFailedCount.Value = TransferFailedCount.Peek() + 1;
        }
        if (s_fx.Refused != Refusal.None) Log.Info("playback", "intent refused: " + s_fx.Refused);
        // A volume key, a wheel or a mute for an owner whose volume cannot be set: nothing was sent; the user is told why.
        if (s_fx.Refused == Refusal.VolumeFixed) NoteRemoteRefusal(RemoteVerb.VolumeFixed, s_state.Own.Device);
        if (s_fx.Mute)
        {
            Audio.SetMuted(s_fx.MuteOn);
            Video.SetMuted(s_fx.MuteOn);
            // Remembered with the volume (a mute is rare: written at once, no debounce). Only this device's sink mute reaches here: a foreign
            // owner's mute is its volume.
            if (Platform.Settings.Get(Platform.Keys.RememberVolume)) Platform.Settings.Set(Platform.Keys.SavedMuted, s_fx.MuteOn);
        }
        if (s_fx.PublishState) Announce(s_fx.PublishWhy);
        if (s_fx.SendRemote) SendRemote();
        if (s_fx.Transfer) SendTransfer();
        if (s_fx.Smtc || s_fx.SmtcTimeline) Os.Publish(in s_state);
        if (s_fx.Snapshot) PersistDeck?.Invoke(RestorePoint.Of(in s_state, FrameNowMs()));
        s_fx.Clear();
    }

    /// <summary>OWNER H, the pump (`Playback.Audio.cs`): a hand-off advanced the deck without a Load — if the pump's
    /// load epoch is still <paramref name="fromEpoch"/>, it becomes <paramref name="toEpoch"/>, and the joined row's
    /// Duration and Format are re-posted under it (G-100).</summary>
    static partial void PumpAdopt(uint fromEpoch, uint toEpoch);

    /// <summary>OWNER H: warm the next row only — head, mirrors, key; no ring, no decoder (G-112).</summary>
    static partial void PumpPrefetch(EntityRef row, EntityId id);

    /// <summary>OWNER H: the prepared row stopped being next — dispose the slot and any join not yet live (G-112).</summary>
    static partial void PumpCancelPrepared();

    /// <summary>Stop the host that holds the row, and with it whatever the hand-off kept alive for it: the song a video is
    /// still attaching under, the parked song, the parked video (F151, <see cref="ParkAndCut.Stop"/>).</summary>
    static void StopHost() => ParkAndCut.Stop(s_hostKind);

    /// <summary>Route a load to the host its kind names, through the hand-off (<see cref="ParkAndCut.Load"/>, F151): the
    /// song keeps playing while a video attaches under it, a parked song resumes when the video goes, and every other host
    /// change stops the outgoing host first (G-140). A paused load is followed by the host's own pause in the same pass.
    /// <paramref name="fromMs"/> is already the episode's resume point when a Claim or an Advance started one "from the top":
    /// the reducer's load tail resolves it on the deck (<c>EpisodeStartOf</c> in <c>EmitLoad</c>), so a paused load shows it
    /// from the first frame. <paramref name="origin"/> is the reducer's reason for the load (<see cref="Effects.LoadWhy"/>).</summary>
    static void LoadHost(EntityRef row, EntityId id, PlayableKind kind, uint epoch, int fromMs, bool paused, uint seekGen, LoadOrigin origin)
    {
        Pending.Load.Value = true;
        Video.NoteLoadEpoch(epoch);                        // F155: a video load still on the pump is superseded from here, not only once this one's resolve lands
        EnsureRow(id);                                     // an inbound row may have a slot and no identity yet
        ParkAndCut.Load(row, id, kind, epoch, fromMs, paused, seekGen, origin);
    }

    /// <summary>Where, and under which seek generation, a resolved video load actually starts (V-PA2). The reducer may have taken a
    /// seek while the manifest resolved — <c>Video.Seek</c> then found no player — so a generation that moved on since the load
    /// was emitted brings its drop point (<paramref name="reducerPosMs"/>) with it; an unmoved one keeps the position the load
    /// carried. Pure.</summary>
    public static (uint Gen, int StartMs) VideoLoadStart(uint reducerGen, int reducerPosMs, uint loadGen, int loadFromMs)
        => reducerGen != loadGen ? (reducerGen, reducerPosMs) : (loadGen, loadFromMs);

    /// <summary>The video resolver: a row's manifest id (32 hex) → a playable source, or null for "no video". Blocks —
    /// api threads only. The default is the row's own gid; owner H's resolver tiers (the counterpart's gid, a TrackV4
    /// read, a local override) replace it.</summary>
    public static Func<EntityId, string, CancellationToken, Video.VideoSource?> VideoResolver { get; set; }
        = static (_, gid, ct) => gid.Length == 0 ? null : Video.Manifest.Resolve(gid, ct);

    /// <summary>Resolve on an api thread, load on the UI thread — unless a newer load superseded this one meanwhile. A
    /// row with no source demotes to audio through the reducer (<see cref="AudioSignal.VideoUnavailable"/>).</summary>
    static void LoadVideo(EntityRef row, EntityId id, uint epoch, int fromMs, bool paused, uint seekGen, bool muted)
    {
        // The deck's own facts first: the row's manifest id (Track.ManifestGidId), or — on a takeover, before the counterpart's
        // TrackV4 landed here — the one the departed owner's cluster offered (a manifest memo hit, no metadata POST).
        string gid = id.Equals(s_state.CurrentId) && !s_state.Video.ManifestId.IsEmpty ? ManifestOf(s_state.Video.ManifestId)
            : row.Kind == EntityKind.Track && !row.IsNone && Entities.Current is not null
              && (uint)row.Slot < (uint)Entities.Current.Tracks.Count
            ? ManifestOf(new Track(row.Slot).ManifestGidId)
            : "";
        Func<EntityId, string, CancellationToken, Video.VideoSource?> resolver = VideoResolver;
        // F162: the load's resolve + manifest ride the api pool's PRIORITY lane — a switch must not queue behind the catalogue
        // batches the page the user clicked from started.
        long queuedTs = System.Diagnostics.Stopwatch.GetTimestamp();
        Video.Timeline.Mark("resolve.queued", id.Text + (gid.Length == 0 ? " nogid" : " gid"));
        bool queued = Spotify.Api.RunPriority(() =>
        {
            Video.Timeline.Span("resolve.lanewait", Video.Timeline.MsSince(queuedTs));
            long resolveTs = System.Diagnostics.Stopwatch.GetTimestamp();
            Video.VideoSource? source = null;
            try { source = resolver(id, gid, CancellationToken.None); }
            catch (Exception ex) { Log.Warn("playback", "video resolve failed", ex); }
            if (source is null)
            {
                ToUi(s_clearResolving);                    // no source: the join the resolve marked is over
                Post(Input.Audio(AudioSignal.VideoUnavailable, epoch, FrameNowMs()));
                return;
            }
            Video.Timeline.Span("resolve.run", Video.Timeline.MsSince(resolveTs));
            Video.VideoSource resolved = source;
            long hopTs = System.Diagnostics.Stopwatch.GetTimestamp();
            ToUi(() =>
            {
                Video.Timeline.Span("resolve.uihop", Video.Timeline.MsSince(hopTs));
                if (s_state.LoadEpoch != epoch || s_hostKind != PlayableKind.Video)
                {
                    // Superseded while resolving. The resolve marked the phase Resolving; a newer VIDEO load owns the phase from
                    // here, anything else leaves no join in the air — a stuck Resolving read as an endless "Loading…".
                    if (s_hostKind != PlayableKind.Video) Video.ClearResolving();
                    return;
                }
                // The load starts under the generation the reducer is on NOW, not the one it had when this resolve began (V-PA2): a
                // seek taken meanwhile found no player (Video.Seek stamps its generation and returns), and a load seeded with the
                // older value would stamp every Position it posts with it — all dropped for the rest of the load. The same seek's
                // drop point is where the open must land, so the position follows the generation (else the first report walks
                // the playhead back to where the load began).
                (uint gen, int startMs) = VideoLoadStart(s_state.SeekGen, s_state.PosMs, seekGen, fromMs);
                Video.Load(resolved, epoch, startMs, paused, gen, muted, RowDurationMs(row, id));
            });
        });
        if (!queued) Post(Input.Audio(AudioSignal.VideoUnavailable, epoch, FrameNowMs()));
    }

    /// <summary>The row's own duration, a video load's placeholder when its source carries no length (<see cref="Video.DeckTimeline"/>):
    /// the deck's for the row on deck when it has one (a reload onto the video carries the audio's), else the catalogue's (the
    /// track's, or the episode's). 0 = unknown, and the deck waits for the video session's own. UI thread.</summary>
    static int RowDurationMs(EntityRef row, EntityId id)
    {
        if (id.Equals(s_state.CurrentId) && s_state.DurationMs > 0) return s_state.DurationMs;
        if (Entities.Current is not { } scope) return 0;
        if (row.Kind == EntityKind.Track && !row.IsNone && (uint)row.Slot < (uint)scope.Tracks.Count) return Math.Max(0, new Track(row.Slot).DurationMs);
        if (id.Kind == EntityKind.Episode && scope.Episodes.TryGetSlot(id, out int slot)) return Math.Max(0, scope.Episodes.DurationMs[slot]);
        return 0;
    }

    static readonly Action s_clearResolving = Video.ClearResolving;

    /// <summary>An interned manifest id as text ("" for none) — the table's own string, so no allocation.</summary>
    static string ManifestOf(StringId id) => id.IsEmpty ? "" : Entities.Strings.Resolve(id);

    /// <summary>The reducer's video-mode decision for the surface (<see cref="Effects.VideoIntent"/>): on (a controller's
    /// switch-to-video, a play that asked for video, or — with a fault — "this row has none, the mode stays"), off (a
    /// controller's switch-to-audio, a load demoted after its retry). Owner K's `Video.Host.cs` installs it. UI thread.</summary>
    public static Action<bool, Fault>? OnVideoIntent { get; set; }

    // D4 (F2): Playback priority bypasses F1's per-tick drain (it pumps INLINE, immediately) — so unlike a Visible/
    // Prefetch ask, calling `Entities.Ensure` once per `EnsureRow` invocation is not coalesced for free downstream.
    // One drain (`Drain()`'s single `Execute()` → `Publish()` pass, C3) can call `EnsureRow` more than once for the
    // SAME or a different id — the Fetch effect, a Load's inbound-row correction, and Publish's own late-identity
    // fix-up can all fire in one pass — so the ask is collected here and flushed exactly once, by `Publish()`.
    static readonly List<int> s_ensureRowTrackSlots = new(4);
    static readonly List<int> s_ensureRowEpisodeSlots = new(4);

    /// <summary>Make sure the identity the core is about to paint HAS a row, and collect it for the catalog's hot
    /// group at playback priority — <see cref="FlushRowEnsures"/> issues the one span ask per kind this drain owes.
    /// Allocating the slot is what turns a foreign device's uri into a handle the bar can bind.</summary>
    static void EnsureRow(EntityId id)
    {
        if (id.IsEmpty || Entities.Current is null) return;
        Table? table = Entities.TableFor(id.Kind);
        if (table is null)
        {
            // An owner's AI DJ narration item (spotify:media:<id>) has no kind a table answers: its staged row (Playback.Dj.Surfaces.cs).
            if (id.Equals(s_state.CurrentId) && Dj.RemoteNarrationRow(id) is { IsNone: false } narration) s_state.Current = narration;
            return;
        }
        int slot = table.Slot(id);
        if (slot <= Table.None) return;
        // Re-point the deck slot whenever it does not yet name the identity that is on it — not only from IsNone: a
        // slot from a retired scope (a restore before the welcome switch, a page ref captured before Entities.Switch)
        // reads some OTHER row and must be corrected too, or the bar keeps painting that other row's title forever.
        if (id.Equals(s_state.CurrentId) && !RowNamesId(s_state.Current, id))
        {
            if (!s_state.Current.IsNone)
                Log.Info("playback", "deck row re-pointed to its identity (slot " + s_state.Current.Slot + " → " + slot + ")");
            s_state.Current = new EntityRef(id.Kind, slot);
        }
        if (id.Kind == EntityKind.Track) { if (!s_ensureRowTrackSlots.Contains(slot)) s_ensureRowTrackSlots.Add(slot); }
        else if (id.Kind == EntityKind.Episode) { if (!s_ensureRowEpisodeSlots.Contains(slot)) s_ensureRowEpisodeSlots.Add(slot); }
    }

    /// <summary>The one span ask per kind this drain's <see cref="EnsureRow"/> calls owe, at Playback priority — called
    /// once, at the end of <see cref="Publish"/>, after every `EnsureRow` this drain could reach (including Publish's
    /// own late-identity correction, above) has had its say.</summary>
    static void FlushRowEnsures()
    {
        if (Entities.Current is null) { s_ensureRowTrackSlots.Clear(); s_ensureRowEpisodeSlots.Clear(); return; }
        if (s_ensureRowTrackSlots.Count > 0)
        {
            Entities.Ensure(Entities.Current.Tracks,
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(s_ensureRowTrackSlots),
                (uint)(TrackFields.Identity | TrackFields.Video), FetchPriority.Playback);   // the Video group rides the same POST
            s_ensureRowTrackSlots.Clear();
        }
        if (s_ensureRowEpisodeSlots.Count > 0)
        {
            Entities.Ensure(Entities.Current.Episodes,
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(s_ensureRowEpisodeSlots),
                (uint)EpisodeFields.Identity, FetchPriority.Playback);
            s_ensureRowEpisodeSlots.Clear();
        }
    }

    /// <summary>Announce our state to the connect-state service. The SNAPSHOT is captured here, on the UI thread,
    /// inside the drain: the glue's debounce and its PUT both run on an api thread and may not read
    /// <see cref="State"/> (C1/C9).</summary>
    static void Announce(PublishReason why)
    {
        Snapshot snapshot = SnapshotForConnect(why);
        Spotify.Connect.PutReason reason = WireReason(why);
        if (why is PublishReason.NewDevice or PublishReason.NewConnection) Spotify.Connect.PublishNow(in snapshot, reason);
        else Spotify.Connect.PublishState(in snapshot, reason);
    }

    /// <summary>An explicit map BY NAME and never a cast. The two enums now agree numerically — `Spotify.Connect
    /// .PutReason` spelled <c>BecameInactive = 6</c> when this landed, 6 is <c>PICKER_OPENED</c>, and owner F has
    /// corrected it — but members of two enums in two files are free to drift again, and this map is what makes that
    /// drift a compile error instead of a wrong announce. The BODY's reason comes from
    /// <see cref="Snapshot.Reason"/>, which is the proto's own number; this one only picks the glue's log/422
    /// branch.</summary>
    static Spotify.Connect.PutReason WireReason(PublishReason why) => why switch
    {
        PublishReason.SpircHello => Spotify.Connect.PutReason.SpircHello,
        PublishReason.SpircNotify => Spotify.Connect.PutReason.SpircNotify,
        PublishReason.NewDevice or PublishReason.NewConnection => Spotify.Connect.PutReason.NewDevice,
        PublishReason.PlayerStateChanged => Spotify.Connect.PutReason.PlayerStateChanged,
        PublishReason.VolumeChanged => Spotify.Connect.PutReason.VolumeChanged,
        PublishReason.PickerOpened => Spotify.Connect.PutReason.PickerOpened,
        PublishReason.BecameInactive => Spotify.Connect.PutReason.BecameInactive,
        _ => Spotify.Connect.PutReason.Unknown,
    };

    static readonly char[] s_uidChars = new char[UidBook.MaxChars];
    static ulong s_uidItem;
    static string s_uid = "";

    /// <summary>Every queue row's server uid, whatever its shape (G-075): the item ids the context build, a transfer, an
    /// autoplay append and a controller's queue are stored under, and the text that echoes back.</summary>
    static readonly UidBook s_uids = new();

    /// <summary>The server-minted queue uid for the row on the deck, as text (G-075): the uid a context resolve, a
    /// transfer or a controller stamped on its queue edge — 16 hex, 20 hex or <c>q2</c>, exactly as sent (<see cref="UidBook"/>).
    /// "" when this session minted the queue itself, which is what the wire expects for a locally-started context. Cached
    /// per item, so an announce storm formats it once.</summary>
    static string CurrentUid()
    {
        if (s_state.Cursor.IsNone || s_state.Current.IsNone || Entities.Current is null) return "";
        int index = s_state.Cursor.Index;
        ReadOnlySpan<QueueEdge> rows = Queue.Rows;
        if ((uint)index >= (uint)rows.Length || Queue.RefAt(index) != s_state.Current) return "";
        ulong item = rows[index].ItemId;
        if (item == 0) return "";
        if (item != s_uidItem)
        {
            s_uidItem = item;
            s_uid = new string(s_uidChars, 0, s_uids.Format(item, s_uidChars));
        }
        return s_uid;
    }

    /// <summary>A transport verb for the device that owns playback. Three ROUTES, not one — a player command, and
    /// volume's own PUT — and the glue blocks, so both run on an api thread (C9).</summary>
    static void SendRemote()
    {
        string target = Devices.IdOf(s_fx.RemoteDevice);
        if (target.Length == 0) { Log.Warn("playback", "remote verb dropped: the owner is not in the roster"); return; }
        ulong device = s_fx.RemoteDevice;
        if (s_fx.RemoteIsVolume)
        {
            // Paced, about three PUTs a second with the last value always sent (Playback.Host.Forward.cs); no allocation per move.
            PaceVolume(target, device, (int)Math.Clamp(s_fx.RemoteArg, 0, MaxWireVolume));
            return;
        }
        if (s_fx.RemoteCmd is RemoteCmd.AddToQueue or RemoteCmd.SetQueue)
        {
            ForwardQueue(target, device, s_fx.RemoteCmd, s_fx.RemoteArg, s_fx.RemoteFlag);   // G-248, Playback.Host.Wire.cs
            return;
        }
        if (s_fx.RemoteCmd is RemoteCmd.NextTrack or RemoteCmd.SkipNext)
        {
            // A row of the owner's queue: its uri, and the uid the owner minted — spelled from the row's item id (UI thread:
            // the uid book and the interner are ours alone). The plain skip button names no row; the official client spells
            // it `next_track` too (7 of 7 captured), so both are the one envelope.
            bool named = s_fx.RemoteCmd == RemoteCmd.NextTrack;
            string trackUri = named ? s_fx.RemoteTrack.Text : "";
            Span<char> uidChars = stackalloc char[UidBook.MaxChars];
            string trackUid = named ? new(uidChars[..s_uids.Format((ulong)s_fx.RemoteArg, uidChars)]) : "";
            Log.Info("playback", "next_track forwarded to the owner: track=" + (named ? trackUri : "(plain skip)") + " uid=" + trackUid);
            RunForward(RemoteVerb.Skip, device, () => Answered(RemoteVerb.Skip, device,
                Spotify.Connect.NextTrack(target, trackUri, trackUid, CancellationToken.None)));
            return;
        }
        if (s_fx.RemoteCmd == RemoteCmd.PlayContext)
        {
            // The one play send (Playback.Host.Forward.cs): the Liked rule, then the envelope. The uid is read HERE (UI thread:
            // the uid book is ours alone), and only one the OWNER sent counts — a booked uid, its text exactly as the owner
            // spelled it (20 or 32 hex from its context, remote-play plan 4.1). A packed 16-hex id is never booked, so a row
            // id Wavee minted itself, which formats the same way, can never go out as a uid the owner does not know.
            string? skipUid = Spotify.Connect.SkipUidOf(s_uids.TextOf((ulong)s_fx.RemoteArg));
            SendPlay(target, device, s_fx.RemoteContext, s_fx.RemoteTrack, s_fx.RemoteFlag, -1, skipUid, s_fx.RemoteVideo);
            return;
        }
        if (s_fx.RemoteCmd == RemoteCmd.Signal)
        {
            // The owner's audio ⇄ video switch (itsover.saz 772), or "Let DJ pick" on its DJ (plan-dj §1.8): RemoteArg carries the
            // PlayerSignal. A failed jump reads as a skip that did not go through.
            var signal = (Spotify.Decode.PlayerSignal)s_fx.RemoteArg;
            RemoteVerb signalVerb = signal == Spotify.Decode.PlayerSignal.Jump ? RemoteVerb.Skip : RemoteVerb.Video;
            Log.Info("playback", "signal forwarded to the owner: " + Spotify.Decode.SignalId(signal));
            RunForward(signalVerb, device, () => Answered(signalVerb, device, Spotify.Connect.Signal(target, signal, CancellationToken.None)));
            return;
        }
        // Shuffle and repeat (remote-play plan 3.2): ONE `set_options` to an owner that advertises capability 25 (all.saz 2044,
        // 2164; the iPhone and desktop 1.3.10 both set it, device-capabilities.txt); the legacy verbs only for one that does not.
        bool setOptions = Devices.SupportsSetOptions(device);
        if (s_fx.RemoteCmd == RemoteCmd.SetRepeatingContext && s_fx.RemoteArg > 0)
        {
            // A complete repeat mode (DoRepeat): both flags at once. One set_options names both; the legacy pair turns the one
            // being switched off first, so the owner never passes through a mode nobody asked for (Track -> Context: track off,
            // then context on; Off: track off, then context off).
            var mode = (RepeatMode)(s_fx.RemoteArg - 1);
            bool context = mode != RepeatMode.Off, track = mode == RepeatMode.Track;
            RunForward(RemoteVerb.Repeat, device, () =>
            {
                bool ok;
                if (setOptions) ok = Spotify.Connect.SetRepeat(target, track, context, CancellationToken.None);
                else
                {
                    ok = true;
                    if (!track) ok &= Spotify.Connect.Command(target, "set_repeating_track", false, CancellationToken.None);
                    ok &= Spotify.Connect.Command(target, "set_repeating_context", context, CancellationToken.None);
                    if (track) ok &= Spotify.Connect.Command(target, "set_repeating_track", true, CancellationToken.None);
                }
                Answered(RemoteVerb.Repeat, device, ok);
            });
            return;
        }
        long arg = s_fx.RemoteArg;
        bool flag = s_fx.RemoteFlag;
        RemoteCmd cmd = s_fx.RemoteCmd;
        RemoteVerb verb = VerbOf(cmd);
        // Every other verb in the official client's spelling (remote-play plan 3.1, 3.3; Spotify.Connect.Outbound.cs §4b):
        // pause/resume with their options and origin, previous as prev_track with allow_seeking, seek without logging.
        Func<bool>? send = cmd switch
        {
            RemoteCmd.Pause => () => Spotify.Connect.Pause(target, CancellationToken.None),
            RemoteCmd.Resume => () => Spotify.Connect.Resume(target, CancellationToken.None),
            RemoteCmd.SkipPrev => () => Spotify.Connect.PrevTrack(target, CancellationToken.None),
            RemoteCmd.SeekTo => () => Spotify.Connect.SeekTo(target, arg, CancellationToken.None),
            RemoteCmd.SetShufflingContext when setOptions => () => Spotify.Connect.SetShuffle(target, flag, CancellationToken.None),
            RemoteCmd.SetShufflingContext or RemoteCmd.SetRepeatingContext or RemoteCmd.SetRepeatingTrack
                => () => Spotify.Connect.Command(target, LegacyOptionEndpoint(cmd), flag, CancellationToken.None),
            _ => null,
        };
        if (send is null) return;
        RunForward(verb, device, () => Answered(verb, device, send()));
    }

    /// <summary>The LEGACY wire spelling of an option verb, for an owner without capability 25 (<see cref="SendRemote"/>). Every
    /// other outbound verb has its own writer in <c>Spotify.Connect</c> (remote-play plan phase 3); only these and the legacy
    /// repeat pair in <see cref="SendRemote"/> still name an endpoint here.</summary>
    static string LegacyOptionEndpoint(RemoteCmd cmd) => cmd switch
    {
        RemoteCmd.SetShufflingContext => "set_shuffling_context",
        RemoteCmd.SetRepeatingTrack => "set_repeating_track",
        _ => "set_repeating_context",
    };

    /// <summary>Move playback to another device. The reply is posted back with the epoch it was started for, so a
    /// second transfer while this one is in flight discards the first answer (C4).</summary>
    static void SendTransfer()
    {
        if (FakeConnectActive) { AnswerFakeTransfer(s_fx.TransferTo, s_fx.TransferEpoch); return; }
        string target = Devices.IdOf(s_fx.TransferTo);
        if (target.Length == 0)
        {
            // The deck already let go: answer as a refusal so the user is told, not left with an empty bar.
            Log.Warn("playback", "transfer dropped: the target is not in the roster");
            Post(Input.TransferDone(s_fx.TransferEpoch, ok: false));
            return;
        }
        uint epoch = s_fx.TransferEpoch;
        Pending.Transfer.Value = true;
        Spotify.Api.Run(() =>
        {
            bool ok = Spotify.Connect.Transfer(target, CancellationToken.None, out string? ackId);
            Log.Info("playback", "transfer " + (ok ? "accepted ack=" + (ackId ?? "(none)") : "refused"));
            Post(Input.TransferDone(epoch, ok));
        });
    }

    // ── 9. publish (one write per signal, once per drain) ───────────────────────────────────────────────────────────

    static void Publish()
    {
        // The drain-time resolve: whatever path put an identity on deck without a matching row (a mirrored cluster, a
        // restore, a slot from a retired scope) gets one more chance here, once per drain, before the bar paints it.
        if (!s_state.CurrentId.IsEmpty && !RowNamesId(s_state.Current, s_state.CurrentId)) EnsureRow(s_state.CurrentId);
        long now = FrameNowMs();
        Current.Value = s_state.Current;
        CurrentId.Value = s_state.CurrentId;
        ContextUri.Value = s_state.Context;
        HasCardContext.Value = CardRelation.Active(s_state.Context, s_state.CurrentId);
        ContextLabel.Value = s_contextWire;
        if (PhaseSignal.Peek() != s_state.Phase) PhaseChangedAtMs = Environment.TickCount64;
        PhaseSignal.Value = s_state.Phase;
        IsPlaying.Value = s_state.IsPlaying;
        Buffering.Value = s_state.Buffering;
        Error.Value = s_state.Error;
        Recovery.Value = s_state.Recovery;
        // An AI DJ narration's progress is suppressed while its clip is current (plan-dj §1.8, `suppress_progress`): the surfaces show no
        // times and no fill, also while its talk-over's track already plays under the voice. So is the owner's narration while another
        // device's DJ talks (`suppress_progress` on its item; Dj.VoiceCurrent is the surfaces' read). `Narrating` is the narrower "the DJ
        // talks" (its talk-over's track has not started yet): the move and Connect locks.
        Narrating.Value = s_state.Narrating;
        ClipCurrent.Value = s_state.ClipCurrent;
        bool suppressed = s_state.ClipCurrent || s_state.RemoteNarrating;
        PositionMs.Value = suppressed ? 0 : s_state.Position(now);
        DurationMs.Value = suppressed ? 0 : s_state.DurationMs;
        Volume.Value = s_state.SliderVolume;
        Muted.Value = s_state.Own.Kind == Owner.Foreign ? s_state.SliderVolume <= MuteFloor : s_state.SinkMuted || s_state.Volume <= MuteFloor;
        HeardVolume.Value = Muted.Peek() ? 0f : s_state.SliderVolume;
        VolumeFixed.Value = s_state.VolumeFixed;
        SeekGen.Value = s_state.SeekGen;
        LastSeekLandedGen.Value = s_state.LastSeekLandedGen;
        ScrubPositionMs.Value = s_state.Scrub.Current != ScrubModel.State.Idle ? s_state.ScrubPosMs : -1;
        Shuffle.Value = s_state.Shuffle;
        Repeat.Value = s_state.Repeat;
        LockedToggles.Value = new LockFacts(s_state.LiveLocks, s_state.LiveLocks == ToggleLock.None ? LockReason.None : s_state.LiveLockReason);
        CanTransfer.Value = !s_state.TransferRestricted;
        DjNow.Value = Dj.FactsOf(in s_state);
        CanSeek.Value = s_state.CanSeek;
        CanSkipNext.Value = s_state.CanSkipNext;
        CanSkipPrev.Value = s_state.CanSkipPrev;
        NextAllowedByContext.Value = s_state.NextAllowedByContext;
        PrevAllowedByContext.Value = s_state.PrevAllowedByContext;
        OwnerSignal.Value = s_state.Owner;
        ActiveDeviceSlot.Value = s_state.ActiveDeviceSlot;
        Live.Value = s_state.Live;
        IsBehindLive.Value = s_state.Edge.IsBehind;
        TunedInAtMs.Value = s_state.TunedInAtMs;
        StreamFormat.Value = s_state.StreamFormat;
        VideoFacts facts = VideoFacts.Of(in s_state);
        DeckVideo.Value = facts;
        VideoActive.Value = facts.OnVideo && !facts.Remote && s_state.Phase is Phase.Playing or Phase.Paused;
        EndHoldNow.Value = new EndHoldFacts(s_state.Hold, s_state.Hold == EndHold.None ? 0L : s_state.HoldAtMs);

        // The in-flight bits retire on the state that ends the flight, not on a timer: the deck is audible, so the
        // load is over; someone else owns playback, so the transfer is over.
        if (s_state.Phase is Phase.Playing or Phase.Paused or Phase.Idle or Phase.Ended) Pending.Load.Value = false;
        if (s_state.Owner != Owner.Us) Pending.Transfer.Value = false;

        WatchRow();
        Ticker(s_state.Phase == Phase.Playing || s_state.Own.Claim == ClaimPhase.Protected || AwaitsIdentity()
            || s_state.VolumeDirtySinceMs != 0);     // a changed volume's debounce closes on a tick, whatever the deck is doing (V-1)
        FlushRowEnsures();       // D4: the one span ask per kind every EnsureRow call this drain made owes
        SleepTimer.ObserveOwner(in s_state);
        HostState.PlaybackPublished(in s_state);
        MaintainQueue.PlaybackCommitted(in s_state);
    }

    // ── 9a. the row on the deck, watched (G-084 late hydration, G-143 the video offer) ──────────────────────────────

    /// <summary>How many drains a row with no identity keeps the ticker alive for, so a late metadata commit reaches
    /// the OS card while the deck is paused. ~30 s at the ticker's 1 s; a fetch that never lands stops asking.</summary>
    public const int IdentityWaitTicks = 30;

    static EntityId s_watchId;
    static uint s_watchVersion;
    static int s_identityWaits;

    /// <summary>The row's version moved under the same identity: the catalog committed something for it. The OS card
    /// is pushed again (the bridge dedupes on id, identity and art, so only a real change costs a COM call). The video
    /// facts are not this watch's: <see cref="ObserveVideoFacts"/> folds them before the execute pass.</summary>
    static void WatchRow()
    {
        EntityRef row = s_state.Current;
        if (row.IsNone || Entities.Current is null) { s_watchId = default; s_identityWaits = 0; return; }
        Table? table = Entities.TableFor(row.Kind);
        if (table is null || (uint)row.Slot >= (uint)table.Count) return;
        uint version = table.Version[row.Slot];
        bool sameRow = s_state.CurrentId.Equals(s_watchId);
        if (sameRow && version == s_watchVersion) return;
        if (!sameRow) s_identityWaits = 0;
        s_watchId = s_state.CurrentId;
        s_watchVersion = version;
        if (sameRow) Os.Publish(in s_state);
    }

    // ── 9b. the deck row's video facts (G-143 the offer) ────────────────────────────────────────────────────────────

    static EntityId s_counterpartAskedFor;
    static EntityId s_episodeManifestFor;
    static int s_episodeManifestVersion = -1;
    static StringId s_episodeManifest;
    static ReactiveRuntime? s_factsRuntime;
    static Effect? s_factsWatch;
    static bool s_factsFlushPosted;
    static readonly Action s_factsFlush = static () => { s_factsFlushPosted = false; s_factsRuntime?.Flush(); };

    /// <summary>The catalogue's video facts for the row on the deck — the Video group's verdict, the has-video flag and the
    /// row's one manifest id (<see cref="Track.ManifestGidId"/>; an episode's from the resolver's memo). False when the deck
    /// names no resident row. A positive is always a ruling; a local file and a non-catalogue row have nothing to ask, so
    /// they are ruled too. UI thread; no allocation (an episode's manifest id is interned once per memo change).</summary>
    static bool CatalogueFacts(out bool known, out bool hasVideo, out StringId manifest)
    {
        known = false; hasVideo = false; manifest = StringId.Empty;
        EntityRef row = s_state.Current;
        EntityId id = s_state.CurrentId;
        if (row.IsNone || id.IsEmpty || Entities.Current is not { } scope || !RowNamesId(row, id)) return false;
        switch (row.Kind)
        {
            case EntityKind.Track:
                {
                    if ((uint)row.Slot >= (uint)scope.Tracks.Count) return false;
                    var t = new Track(row.Slot);
                    // A self-contained music video carries its OWN manifest id (TrackV4 field 38) and may have no association
                    // flag; "no video" is a verdict only once both answers are in: the Video group (kinds 99/182) AND this
                    // session's TrackV4 (Artists is the bit only a live answer sets — the gid is not persisted).
                    hasVideo = t.HasVideo || !t.VideoGidId.IsEmpty || Video.LocalVideos.IsLinked(id);   // a linked local video file too
                    known = hasVideo || (t.Knows(TrackFields.Video) && t.Knows(TrackFields.Artists))
                        || t.IsLocal || id.Provider != EntityProvider.Spotify;
                    manifest = hasVideo ? t.ManifestGidId : StringId.Empty;
                    return true;
                }
            case EntityKind.Episode:
                {
                    if ((uint)row.Slot >= (uint)scope.Episodes.Count) return false;
                    var e = new Episode(row.Slot);
                    hasVideo = (e.Flags & EpisodeFlags.Video) != 0;
                    known = hasVideo || e.Knows(EpisodeFields.Identity);
                    if (!hasVideo) return true;
                    int version = Video.KnownManifestVersion;
                    if (!id.Equals(s_episodeManifestFor) || version != s_episodeManifestVersion)
                    {
                        s_episodeManifestFor = id;
                        s_episodeManifestVersion = version;
                        string text = Video.KnownManifestId(id);
                        s_episodeManifest = text.Length == 0 ? StringId.Empty : Entities.Strings.Intern(text);
                    }
                    manifest = s_episodeManifest;
                    return true;
                }
            default:
                known = true;
                return true;
        }
    }

    /// <summary>Fold the deck row's catalogue facts into the reducer, INLINE, after the inputs and before the execute pass —
    /// so a track change whose association is already known announces it in its own PUT, and a late land announces it in
    /// the next one (the desktop's own two-step). A linked song's manifest id is its counterpart's TrackV4 gid: the
    /// counterpart's identity is asked for here, once per row, at playback priority (the resolver's wire tier, done up front
    /// and committed to the catalogue). UI thread, every drain; allocation-free when nothing changed.</summary>
    static void ObserveVideoFacts(long now)
    {
        if (!s_state.RoutesLocal || !CatalogueFacts(out bool known, out bool hasVideo, out StringId manifest)) return;
        EnsureAhead();
        if (CounterpartDue(hasVideo, manifest, out Track counterpart))
        {
            s_counterpartAskedFor = s_state.CurrentId;
            Entities.Ensure(counterpart, TrackFields.Identity, FetchPriority.Playback);
        }
        RowVideo v = s_state.Video;
        manifest = KeptManifest(in v, hasVideo, manifest);
        if (v.Known == known && v.HasVideo == hasVideo && v.ManifestId == manifest) return;
        StepOne(Input.VideoFacts(s_state.CurrentId, known, hasVideo, manifest, now));
    }

    /// <summary>A manifest id the deck already holds for THIS row (a departed owner's offer, kept across a takeover) survives a
    /// catalogue that has not learnt it yet: the offer never blinks out of the PUT while the counterpart's TrackV4 is in the air.
    /// <see cref="State.Video"/> is reset whenever another row goes on the deck, so it can only be this row's.</summary>
    static StringId KeptManifest(in RowVideo v, bool hasVideo, StringId manifest)
        => manifest.IsEmpty && hasVideo && v.HasVideo ? v.ManifestId : manifest;

    /// <summary>The catalogue landed something: when it moved the deck row's video facts away from the reducer's, ask for a
    /// drain (which folds them, <see cref="ObserveVideoFacts"/>). Tracked: re-runs on every tracks / episodes publication and
    /// scope switch; reads columns only, allocates nothing, and posts nothing while the facts agree.</summary>
    static void WatchVideoFacts()
    {
        _ = Entities.ScopeEpoch.Value;
        if (Entities.Current is not { } scope) return;
        _ = scope.Tracks.Changed.Value;
        _ = scope.Episodes.Changed.Value;
        if (!s_state.RoutesLocal || !CatalogueFacts(out bool known, out bool hasVideo, out StringId manifest)) return;
        RowVideo v = s_state.Video;
        manifest = KeptManifest(in v, hasVideo, manifest);
        if (v.Known != known || v.HasVideo != hasVideo || v.ManifestId != manifest || CounterpartDue(hasVideo, manifest, out _)) RequestDrain();
    }

    static EntityId s_aheadFor;

    /// <summary>The facts ahead: once per deck row, the next queued track's identity and Video group at prefetch priority, so a
    /// skip with video on lands on a row whose kind is already known and opens straight on the video host (no audio-first swap).
    /// A row that already knows both is not asked again (the planner drops it).</summary>
    static void EnsureAhead()
    {
        if (s_state.CurrentId.Equals(s_aheadFor) || Entities.Current is not { } scope || !Queue.UpNext(out int start, out int length)
            || length <= 0) return;
        s_aheadFor = s_state.CurrentId;
        EntityRef next = Queue.RefAt(start);
        if (next.Kind != EntityKind.Track || next.IsNone || (uint)next.Slot >= (uint)scope.Tracks.Count) return;
        var t = new Track(next.Slot);
        if (!t.Knows(TrackFields.Identity | TrackFields.Video)) Entities.Ensure(t, TrackFields.Identity | TrackFields.Video, FetchPriority.Prefetch);
    }

    /// <summary>Is the deck row a linked song whose counterpart's identity (the TrackV4 that carries the manifest id) has not
    /// been asked for yet? Once per row.</summary>
    static bool CounterpartDue(bool hasVideo, StringId manifest, out Track counterpart)
    {
        counterpart = default;
        if (!hasVideo || !manifest.IsEmpty || s_state.Current.Kind != EntityKind.Track || s_state.CurrentId.Equals(s_counterpartAskedFor))
            return false;
        counterpart = new Track(s_state.Current.Slot).VideoCounterpart;
        return counterpart.IsValid && !counterpart.Knows(TrackFields.Identity) && !counterpart.InFlight;
    }

    /// <summary>Install the permanent catalogue watch (<see cref="WatchVideoFacts"/>). Once, at <see cref="Boot"/>.</summary>
    static void InstallVideoFactsWatch()
    {
        if (s_factsRuntime is not null) return;
        s_factsRuntime = new ReactiveRuntime
        {
            FrameRequested = static () =>
            {
                if (s_factsFlushPosted) return;
                s_factsFlushPosted = true;
                ToUi(s_factsFlush);
            },
        };
        s_factsWatch = new Effect(s_factsRuntime, WatchVideoFacts);
    }

    static bool AwaitsIdentity()
    {
        EntityRef row = s_state.Current;
        if (row.IsNone || Entities.Current is null || s_identityWaits >= IdentityWaitTicks) return false;
        bool known = row.Kind switch
        {
            EntityKind.Track => (uint)row.Slot >= (uint)Entities.Current.Tracks.Count || new Track(row.Slot).Knows(TrackFields.Identity),
            EntityKind.Episode => (uint)row.Slot >= (uint)Entities.Current.Episodes.Count || new Episode(row.Slot).Knows(EpisodeFields.Identity),
            _ => true,
        };
        if (known) return false;
        s_identityWaits++;
        return true;
    }

    /// <summary>Ask the shell to open the device picker (a toast action, a media-key fallback).</summary>
    public static void RequestDevicePicker() => DevicePickerRequest.Value++;

    // ── 10. the position ticker (P10 — named, one second, only while it can do something) ───────────────────────────

    /// <summary>The transport's own cadence. One second: the labels read whole seconds, the OS timeline is gated to
    /// whole seconds by <see cref="SmtcTimelineCoalescer"/>, and the pump's 200 ms reports already carry the truth
    /// between ticks. Faster would buy nothing and wake the GPU for it (memory rule <c>gpu-load-read-wake-first</c>).
    /// </summary>
    public const int TickerPeriodMs = 1000;

    static Timer? s_ticker;
    static bool s_tickerRunning;

    static void StartTicker()
        => s_ticker ??= new Timer(static _ => Post(Input.Tick(FrameNowMs())), null, Timeout.Infinite, Timeout.Infinite);

    /// <summary>Run the ticker only while it has something to do: a playing deck to extrapolate, a protected claim
    /// whose 5 s window has to be able to expire, or a row whose identity has not landed yet. An idle Wavee posts
    /// nothing and renders nothing.</summary>
    static void Ticker(bool wanted)
    {
        if (wanted == s_tickerRunning) return;
        s_tickerRunning = wanted;
        StartTicker();
        s_ticker?.Change(wanted ? TickerPeriodMs : Timeout.Infinite, wanted ? TickerPeriodMs : Timeout.Infinite);
    }

    // ── 11. the transport verbs the UI binds to ─────────────────────────────────────────────────────────────────────
    //
    // Each is one `Post`. They exist so a button binds to a verb rather than composing an `Input` at the call site —
    // and so the frame stamp is put on in exactly one place.

    public static void PlayNow(EntityRef row, EntityId context, QueueCursor cursor, PlayableKind kind = PlayableKind.Audio, int fromMs = 0)
        => Post(Input.Play(row, row.Id, context, cursor, kind, fromMs, FrameNowMs()));

    public enum EpisodeStartKind : byte { Resume, Beginning, Position }
    public readonly record struct EpisodeStart(EpisodeStartKind Kind, int PositionMs = 0);

    /// <summary>Resolve episode intent before loading, including an explicit zero position.</summary>
    public static void PlayEpisode(EntityId id, EntityId context, EpisodeStart start)
    {
        if (id.Kind != EntityKind.Episode || Entities.Current is null) return;
        EntityRef row = Entities.Ref(id);
        if ((new Episode(row.Slot).Flags & EpisodeFlags.Unplayable) != 0) return;
        int ms = start.Kind == EpisodeStartKind.Resume ? EpisodeStartOf(id) : Math.Max(0, start.PositionMs);
        if (start.Kind == EpisodeStartKind.Beginning) ms = 0;
        if (!context.IsEmpty) { PlayContext(context, id, ms); return; }
        Post(new Input(InputKind.Play, row, id, context, QueueCursor.None, ms,
            Input.ExplicitPositionBit, nowMs: FrameNowMs()));
    }

    /// <summary>Next and Previous take a <c>cause</c> like play/pause (below): the UI entry that pressed it. ALWAYS-ON
    /// attribution, one line per press. A skip is the one transport change a log could not otherwise tell from a natural end or a
    /// fault: on 2026-11-17 two audiobook chapter changes right after a seek read as "a seek advanced the chapter", and only the
    /// reducer's end position (the playhead, where a natural end reports the duration) said a skip had run.</summary>
    public static void Next(string cause) { LogSkip(cause, "next"); PostTransport(Input.Next(FrameNowMs())); }
    /// <summary>"Let DJ pick" (<see cref="InputKind.DjJump"/>): the next DJ segment, from <paramref name="cause"/> (the UI entry).</summary>
    /// <para>The user's queued songs are kept: the queue is laid out first as a click on the target row lays it (<see cref="Queue.SkipTo"/>: the
    /// segment's rows skipped over become history, the queued run moves behind the target), the target's jump clip goes right before it, then
    /// the reducer moves the deck onto the clip. The skipped boundary's narration rows (an outro, an intro) are dropped by the planner.</para>
    public static void DjJump(string cause)
    {
        LogSkip(cause, "dj-jump");
        if (s_state.RoutesLocal && Dj.Of(s_state.Context) is not null && Entities.Current is not null
            && Dj.NextJumpTarget(Queue.Rows, s_state.Cursor.Index) is int target and >= 0
            && Queue.SkipTo(target, s_state.Cursor, out QueueCursor landed))
        {
            LayJumpClip(landed.Index);   // the target's jump clip before it: the deck lands on the clip, the target follows (Playback.Dj.Narration.cs)
            Entities.Publish();
        }
        Post(Input.DjJump(FrameNowMs()));
    }
    public static void Previous(string cause)
    {
        LogSkip(cause, "previous");
        s_previousPressedMs = Environment.TickCount64;
        PostTransport(Input.Prev(FrameNowMs()));
    }

    static void LogSkip(string cause, string action) => Log.Info("playback", "skip cause=" + cause + " action=" + action);

    static long s_previousPressedMs = long.MinValue / 2;

    /// <summary>The direction of the last track change as the user caused it, for motion only: -1 when Previous was pressed in the last
    /// <see cref="SkipSenseWindowMs"/> (the change it caused goes back), +1 otherwise (Next, a natural end, a row picked from the queue,
    /// autoplay all go forward). The full-screen stage's track swap drifts the incoming part in from this side (<c>Stage.TrackSwap</c>).</summary>
    public static int SkipSense => Environment.TickCount64 - s_previousPressedMs < SkipSenseWindowMs ? -1 : 1;

    /// <summary>How long a Previous press decides the direction of the change it causes.</summary>
    public const long SkipSenseWindowMs = 2000;
    /// <summary>Diagnostics (the inspector's <c>transport do=end</c>): the row on the deck ran out with nothing prepared, as the
    /// pump's Ended reports it, so a case can walk the natural-end path without waiting out a track.</summary>
    public static void EndNow() => Post(Input.Ended(s_state.LoadEpoch, FrameNowMs()));
    /// <summary>Diagnostics (the inspector's <c>play format=</c>): the deck's load reports this format badge and the open the format it names, as
    /// the audio host's open does (the open first, then the badge), so a case can stand a lossless (or any) stream on the fake catalogue, whose
    /// loads all report "OGG 320".</summary>
    public static void StageFormat(string label)
    {
        Audio.StageOpened(label);
        Post(Input.Format(label.Length == 0 ? StringId.Empty : Entities.Strings.Intern(label), s_state.LoadEpoch));
    }
    // The local play/pause verbs take a `cause`: the UI entry that pressed it ("space", "playerbar.button", "tray", …).
    // ALWAYS-ON attribution, one line per user action (the SMTC twin is "smtc transport button: …", inbound Connect is
    // "[connect] cmd endpoint=…"). Without it a resume that claims the parked restored row (`connect.owner Nobody → Us
    // (claimed)`) is unexplainable from a log.
    public static void Pause(string cause) { LogPlayPause(cause, resume: false); PostTransport(Input.Pause(FrameNowMs())); }
    public static void Resume(string cause) { LogPlayPause(cause, resume: true); PostTransport(Input.Resume(FrameNowMs())); }
    public static void TogglePlay(string cause)
    {
        HintFacts.PlayPauseAsked(cause);   // the bar button's clicks (hints #13)
        bool resume = !s_state.IsPlaying;
        LogPlayPause(cause, resume);
        Post(resume ? Input.Resume(FrameNowMs()) : Input.Pause(FrameNowMs()));
    }

    /// <summary>The one play/pause attribution line: <c>play/pause cause=&lt;entry&gt; action=resume|pause</c>.</summary>
    static void LogPlayPause(string cause, bool resume)
        => Log.Info("playback", "play/pause cause=" + cause + (resume ? " action=resume" : " action=pause"));

    public static void SeekTo(int ms) => PostTransport(Input.Seek(ms, FrameNowMs()));

    // The scrub gesture's four edges (D4): the seek bar posts them, the reducer's `ScrubModel` decides what the pump hears. `ms` is the
    // pointer's target (the rail already ran it through `SeekRail.CommitTargetMs`); the commit clamps once more.
    public static void ScrubBegin(int ms) => Post(Input.ScrubBegin(ms, FrameNowMs()));
    public static void ScrubMove(int ms) => Post(Input.ScrubMove(ms, FrameNowMs()));
    public static void ScrubEnd(int ms) => Post(Input.ScrubEnd(ms, FrameNowMs()));
    public static void ScrubCancel() => Post(Input.ScrubCancel());
    public static void GoLive() => Post(Input.GoLive(FrameNowMs()));
    public static void SetVolume(float linear01)
    {
        HintFacts.VolumeMoved();   // only user actions call this (hints #5)
        PostTransport(Input.Volume(linear01, FrameNowMs()));
    }

    /// <summary>THIS device's own volume, 0..1 linear (the slider's while we play; ours, not the foreign owner's, while another device
    /// does). The shelf's song preview plays at its taper. A read of the reducer's state: one float.</summary>
    public static float LocalVolume => s_state.Volume;

    /// <summary>The song preview's duck on THIS device's output (Home/SpineShelf/PreviewAudio.cs): a gain stage multiplied onto the local
    /// audio and video players' amplitude. It never goes through the reducer, so it is never persisted, published or sent to a Connect
    /// device, and the user's volume (the slider, <see cref="Volume"/>, the saved setting) never sees it. 1 = none.</summary>
    public static void SetPreviewDuck(float gain)
    {
        Audio.SetDuck(gain);
        Video.SetDuck(gain);
    }

    /// <summary>The exit tail's one call (V-PA11): write a volume change the reducer's 500 ms debounce has not persisted yet,
    /// so the last slider move before closing the window is never lost. A no-op when nothing is pending. After the loop
    /// stopped — the reducer will not run again — and before the settings sink closes.</summary>
    public static void FlushVolume()
    {
        if (s_state.VolumeDirtySinceMs == 0) return;      // read-only: the reducer is the one writer of s_state, and it has stopped
        if (Platform.Settings.Get(Platform.Keys.RememberVolume))
            Platform.Settings.Set(Platform.Keys.SavedVolume, s_state.Volume);
    }
    /// <summary>Mute or unmute whoever is audible: this device's sink, or — while another device owns playback, where the wire
    /// has no mute flag — that device's volume (0, remembering the level to come back to). Routed like <see cref="SetVolume"/>.</summary>
    public static void SetMuted(bool muted) => Post(Input.Mute(muted));
    /// <summary>Flip <see cref="Muted"/>.</summary>
    public static void ToggleMute() => SetMuted(!Muted.Peek());
    public static void SetShuffle(bool on) => PostTransport(Input.Shuffle(on));
    public static void SetRepeat(RepeatMode mode) => PostTransport(Input.Repeat(mode));
    public static void Stop(StopReason why = StopReason.None) => Post(Input.Stop(why));
    public static void Release(ReleaseCause cause) => Post(Input.Release(cause));

    // ── the per-track format override (ch 01 DATA GAP 14): a persisted `uri=formatId;…` map, newest last, capped
    // (`Track.DrawerRules.FormatOverrides`). Read on the audio open thread, written from the UI: one lock.
    static readonly SettingKey<string> s_formatOverridesKey = new("playback.formatOverrides", "");
    static readonly object s_formatOverridesGate = new();
    static List<KeyValuePair<string, byte>>? s_formatOverrides;

    /// <summary>The wire format pinned for <paramref name="track"/>, or null (the user's default quality).</summary>
    public static byte? FormatOverrideFor(EntityId track)
    {
        if (track.IsEmpty) return null;
        lock (s_formatOverridesGate)
            return Track.DrawerRules.FormatOverrides.Find(
                s_formatOverrides ??= Track.DrawerRules.FormatOverrides.Parse(Platform.Settings.Get(s_formatOverridesKey)), track.Text);
    }

    /// <summary>Pin a wire format for <paramref name="track"/> (null clears it); applies from the track's next open.</summary>
    public static void SetFormatOverride(EntityId track, byte? formatId)
    {
        if (track.IsEmpty) return;
        string text;
        lock (s_formatOverridesGate)
        {
            var map = s_formatOverrides ??= Track.DrawerRules.FormatOverrides.Parse(Platform.Settings.Get(s_formatOverridesKey));
            if (!Track.DrawerRules.FormatOverrides.Put(map, track.Text, formatId)) return;
            text = Track.DrawerRules.FormatOverrides.Serialize(map);
        }
        Platform.Settings.Set(s_formatOverridesKey, text);
    }

    /// <summary>The rung an open asks the ladder for: the pinned format's, else the preferred quality.</summary>
    public static Spotify.Audio.Quality QualityFor(EntityId track)
        => FormatOverrideFor(track) is { } formatId ? Track.DrawerRules.QualityOf(formatId) : Spotify.Audio.PreferredQuality();

    /// <summary>The video placement turned on or off. Owner K's `Video.Host.cs` posts it on the surface's
    /// <c>IsActive</c> edge; the reducer switches hosts at the carried position when the row has a video (G-141).</summary>
    public static void SetVideoPlacement(bool active) => Post(Input.VideoPlacement(active, FrameNowMs()));

    /// <summary>The screen the video is on can or cannot carry HDCP (<c>Video.Hdcp</c> posts it on the edge): while it cannot, a protected
    /// video plays as its song; when it can again, the row goes back to its video at the carried position.</summary>
    public static void SetVideoScreenBlocked(bool blocked) => Post(Input.VideoScreen(blocked, FrameNowMs()));

    /// <summary>The user's EXPLICIT switch of the deck's mode (the bar's lit video button): like <see cref="SetVideoPlacement"/>, and while a
    /// foreign device owns playback it is the one post forwarded to it as a Connect <c>signal</c>. Our own surface opening or closing never
    /// is — closing our panel must not switch the owner to audio.</summary>
    public static void SwitchVideo(bool toVideo) => Post(Input.VideoPlacement(toVideo, FrameNowMs(), explicitSwitch: true));

    /// <summary>Transfer to a roster row. The core refuses self-to-self (the service answers 400); this refuses an
    /// index that is not a row, so the two together mean the picker cannot send a request that cannot be honoured.</summary>
    public static void TransferTo(int rosterSlot)
    {
        var rows = Devices.Rows;
        if ((uint)rosterSlot >= (uint)rows.Length)
        {
            Log.Info("playback", "intent refused: transfer to roster slot " + rosterSlot + " (the roster has " + rows.Length + " rows)");
            return;
        }
        Post(Input.Transfer(rows[rosterSlot].Hash, rosterSlot, FrameNowMs()));
    }

    /// <summary>Pull playback to THIS device ("System default", "pull playback home"): a local claim that loads what the
    /// owner is playing at its projected position and puts is_active — no outbound transfer, so it needs no roster slot
    /// and never names ourselves. The owner stops only when the server adopts the claim; if it does not,
    /// <see cref="ClaimRejectedCount"/> bumps. A no-op while we already own playback or nothing is on the deck.</summary>
    public static void TakeOver()
    {
        Log.Info("playback", "take over requested owner=" + s_state.Owner);
        Video.WarmForClaim();   // the runtime starts coming up now, ahead of the claim's resolve and open
        Post(Input.TakeOver(FrameNowMs()));
    }

    // ── 12. the reports owner H's hosts post back ───────────────────────────────────────────────────────────────────
    //
    // Named so the audio/video hosts never compose an `Input` either, and so every one of them carries the load epoch
    // it was started for — the drop test in `Step` is the whole of C4 and it cannot work if a caller forgets.

    public static void ReportStarted(uint epoch, int positionMs) => Post(Input.Audio(AudioSignal.Started, epoch, FrameNowMs(), positionMs));
    public static void ReportPosition(uint epoch, int positionMs, uint gen = 0)
        => Post(Input.Audio(AudioSignal.Position, epoch, FrameNowMs(), positionMs, gen));
    public static void ReportBuffering(uint epoch, bool refilling)
        => Post(Input.Audio(refilling ? AudioSignal.Buffering : AudioSignal.Buffered, epoch, FrameNowMs()));
    public static void ReportSeeked(uint epoch, int positionMs, uint gen = 0)
        => Post(Input.Audio(AudioSignal.Seeked, epoch, FrameNowMs(), positionMs, gen));
    public static void ReportPaused(uint epoch) => Post(Input.Audio(AudioSignal.Paused, epoch, FrameNowMs()));
    public static void ReportResumed(uint epoch) => Post(Input.Audio(AudioSignal.Resumed, epoch, FrameNowMs()));
    public static void ReportStopped(uint epoch) => Post(Input.Audio(AudioSignal.Stopped, epoch, FrameNowMs()));
    public static void ReportFailed(uint epoch, Fault fault) => Post(Input.Audio(AudioSignal.Failed, epoch, FrameNowMs(), (long)fault));
    public static void ReportEnded(uint epoch) => Post(Input.Ended(epoch, FrameNowMs()));
    public static void ReportDuration(uint epoch, int ms) => Post(Input.Duration(ms, epoch));
    public static void ReportFormat(uint epoch, StringId badge) => Post(Input.Format(badge, epoch));
    public static void ReportRecovery(uint epoch, RecoveryKind kind) => Post(Input.Recovering(kind, epoch));
    public static void ReportLiveWindow(in LiveWindow window) => Post(Input.LiveReport(in window, UnixNowMs()));
    public static void ReportSuspend() => Post(Input.Suspend(FrameNowMs()));
    public static void ReportWake() => Post(Input.Wake(FrameNowMs()));
    public static void ReportDeviceLost() => Post(Input.DeviceLost());

    /// <summary>The pump JOINED the prepared row (<paramref name="epoch"/> = the outgoing load's): the reducer advances
    /// without a Load and answers with an adoption (G-100, D4). Replaces the join's <c>Started</c> post.</summary>
    public static void ReportHandedOff(uint epoch, EntityId preparedId, int positionMs)
        => Post(Input.HandedOff(epoch, preparedId, positionMs, FrameNowMs()));

    /// <summary>This load's endgame window opened (fade + 8 s), once per load: time to prepare the next row (G-112).</summary>
    public static void ReportEndingSoon(uint epoch) => Post(Input.Audio(AudioSignal.EndingSoon, epoch, FrameNowMs()));

    /// <summary>The output device changed format under a graph that cannot render on it: reload at the position (G-108).</summary>
    public static void ReportDeviceReload(uint epoch) => Post(Input.Audio(AudioSignal.DeviceReload, epoch, FrameNowMs()));

    /// <summary>The video host found no source for this load's row: demote to audio (G-141).</summary>
    public static void ReportVideoUnavailable(uint epoch) => Post(Input.Audio(AudioSignal.VideoUnavailable, epoch, FrameNowMs()));

    /// <summary>A put-state left the building. Binds the claim to its message id, so the RESPONSE to that put — and
    /// only that put — is the verdict the fence reads (C5).</summary>
    public static void ReportPutSent(uint messageId, bool isActive) => Post(Input.PutSent(messageId, isActive));

    /// <summary>A put-state round trip ended in FAILURE (the accepted case arrives as its response cluster). Without
    /// this a lost response would sit the claim Protected — and audible — until the 5 s window expired.</summary>
    public static void ReportPutFailed(uint messageId) => Post(Input.PutVerdict(messageId, accepted: false));

    // ── 13. test seam ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Put the loop back to a known, empty state. TESTS ONLY — it exists because the whole of this file is
    /// process statics by design (there is one playback session per process), and a fact that ran before must not be
    /// able to reach the one running now.</summary>
    public static void ResetForTests()
    {
        lock (s_gate) { s_head = 0; s_count = 0; s_dropped = 0; s_wakeQueued = false; Array.Clear(s_inbox); }
        s_state = State.Initial;
        s_fx.Clear();
        s_identity = default;
        s_hellos = 0;
        s_hostKind = PlayableKind.Audio;
        ParkAndCut.ResetForTests();
        s_draining = false;
        s_redrain = false;
        s_queueVersion = 0;
        s_followScope = null;
        s_followIndex = -1;
        s_followVersion = 0;
        s_uidItem = 0;
        s_uid = "";
        s_uids.Clear();
        s_watchId = default;
        s_watchVersion = 0;
        s_identityWaits = 0;
        s_counterpartAskedFor = default;
        s_aheadFor = default;
        s_remoteManifestHash = 0;
        s_remoteManifest = StringId.Empty;
        s_episodeManifestFor = default;
        s_episodeManifestVersion = -1;
        s_episodeManifest = StringId.Empty;
        s_ensureRowTrackSlots.Clear();
        s_ensureRowEpisodeSlots.Clear();
        ResetContextForTests();
        ResetRemoteForTests();
        ResetWireForTests();
        s_boundScope = Entities.Current;
        Ticker(false);
        Publish();
    }

    /// <summary>Put the DECK back to <paramref name="boot"/> (a <see cref="Snap"/> taken right after <see cref="Boot"/>) on a
    /// process that keeps running: the shell test host between facts (<c>Shell.Headless.ResetPlayback</c>). A stop keeps the
    /// stopped row on the deck on purpose (the bar holds the last track's face), so without this the next fact would mount
    /// over whatever row the previous fact played, and a row with a video adds the bar's video split. Everything
    /// <see cref="ResetForTests"/> clears is cleared, except what the boot set up once for the process: the device identity
    /// and the hello count. The epochs move FORWARD from the live ones (never back to the boot's), so a late signal from the
    /// previous fact's audio chain names an epoch the reset deck has already left and is dropped as stale. The host that holds
    /// the row (and whatever the hand-off parked) is stopped first, so no session of the previous fact keeps ticking under the
    /// next. UI THREAD, with nothing mounted.</summary>
    public static void ResetDeckForTests(in State boot)
    {
        ParkAndCut.Stop(s_hostKind);
        DeviceIdentity identity = s_identity;
        int hellos = s_hellos;
        uint epoch = Math.Max(s_state.Epoch, boot.Epoch) + 1;
        uint publishSeq = Math.Max(s_state.PublishSeq, boot.PublishSeq);
        ResetForTests();
        s_identity = identity;
        s_hellos = hellos;
        s_state = boot;
        s_state.Epoch = epoch;
        s_state.LoadEpoch = epoch;
        s_state.TransferEpoch = epoch;
        s_state.PublishSeq = publishSeq;
        Publish();
    }
}
