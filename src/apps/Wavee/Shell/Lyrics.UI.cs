// ── Shell/Lyrics.UI.cs ─────────────────────────────────────────────────────────────────────────────────────────────
// the view, the row, the frame driver, ticker/stepper, the NPV peek's hosts — and the lyrics pane inside the stage (A12);
// Lyrics.Stage.UI.cs is dropped
//
// Role: UI
// Owner: K
// Wave: 4
// Budget: 3500 lines
// Spec: ch 22 §9, restated under A12 (2,600 + the dropped Lyrics.Stage.UI.cs's 1,400, less the ~500 already inside Stage.UI.cs's 1,150)
//
// ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// T7b MOVED THE PICTURE TO THE STRUCTURE. The layer stack, the overlays (the breathing dots, the resync pill, the video note), the stage's
// reading column and the podcast peek's gate are `Lyrics.View` (`Themes\Classic\Structure\Views\Lyrics\ClassicLyrics.cs`); the state
// line, the loading bars, the unsynced block, the synced list and its rows are the `StyleKeys.LyricsLines` style
// (`Themes\Classic\Structure\Lists\ClassicLyricsLines.cs`). `ViewCore` below is the core host: it keeps the document slot, the clock, the
// follow and resync machine, the cascade, the depth-of-field ramp, the word wipe and the nodes they write, and is the `ILyricsHost`
// (`Lyrics.Host.UI.cs`) the template and the rows read. The blur strength (`Prefs.BlurStrength(OnStage, style)`: 0 on the stage unless the lines style asks for `StageDepthBlur`) is read here.
//
// THE READING SURFACE, and nothing that decides. One component (`ViewCore`) renders BOTH surfaces — the 340-DIP rail
// panel (`View()`) and the immersive stage's reading column (`StagePane()`); the only differences are `large` (type,
// gutter, band, σ ladder) and the INK (`Ink`: theme rungs on the rail, the stage's own ladder on media). Every number
// and every decision it draws with is `Lyrics.cs`'s — the ladders, the clocks, the emphasis word, the wipe, the
// cascade, the motion-demand gate, the upgrade authority and §12b's geometry — so this file lays out and drives nodes.
//
// THE FIVE THINGS THIS FILE IS SHAPED BY (ch 22 §0, §9):
//   1. Zero re-render per frame. The per-frame lane (`OnFrame`) writes SCENE COLUMNS (σ, transform, glyph wipe) and a
//      handful of value-gated signals; a row re-renders only when ITS OWN packed emphasis changes.
//   2. Lyrics wake only for the words (2026-09-12). The frame stepper is a frame-clock subscriber (one step per produced
//      frame, at the display rate: there is no rail / tier / focus cadence) — so it is mounted only while `MotionDemand`
//      says a lane is moving, and a quiescent surface (no media-clock lane live, a line-synced line on its glow plateau)
//      re-arms from a one-shot timeout at the next media instant instead.
//   3. Motion samples the frame clock. The media position is the playback host's (position, stamp) sample mapped onto
//      `FrameTime.NowQpc` through `MediaClock` + `SampleClock`; `Environment.TickCount64` appears nowhere.
//   4. Two indices. `_activeLine` (lead-shifted: emphasis + follow) and `_voiceLine` (true time: wipe + glow); neither
//      drives the other.
//   5. A line hand-off is N springs on the LINES: the viewport LATCHES and every line carries a compensating translate
//      that decays to 0 (`Cascade`), marked TransformDirty only.
//
// Props freeze at mount (component-props-contract.md): `ViewCore`'s (large, onMedia, visible, onStage) are genuine mount
// config — each call site mounts one instance per surface for the app's life — and `accent` is a mount-time signal
// INSTANCE (the stage's slab accent) whose VALUE is the only thing that changes. Every LIVE value a row reads is a signal.

using System.Diagnostics;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Reconciler;
using FluentGpu.Scene;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using FluentGpu.Text;
using LyricsContracts = Wavee.Theming.Contracts;
using ViewRegistry = FluentGpu.Theming.ViewRegistry;
using ViewSlots = FluentGpu.Theming.Slots;

namespace Wavee;

public static partial class Lyrics
{
    // ══ 0. MOUNT POINTS ══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The rail body ticks only while the rail is open ON LYRICS and the stage is not covering it — one ticker
    /// ever runs (ch 22 parity 58).</summary>
    static readonly Func<bool> s_railVisible = static () =>
        Shell.Ui.RailOpen.Value && Shell.Ui.Mode.Value == Shell.RailMode.Lyrics && !Shell.Ui.ImmersiveLyrics.Value;

    /// <summary>The stage column ticks only while the stage is up AND the pane region shows the lyrics (Lyrics mode, Large art, the
    /// Artist hero with lyrics — <see cref="Stage.LyricsPaneShown"/>; any other pane parks it, the pane host keeps it mounted).
    /// A render-time signal read (O8): nothing here touches the preference registry.</summary>
    static readonly Func<bool> s_stageVisible = static () => Shell.Ui.ImmersiveLyrics.Value && Stage.LyricsPaneShown.Value && Stage.Picture.PaneOnScreen();

    // MOUNT POINT (stage B contract)
    /// <summary>The rail's lyrics body (`RailMode.Lyrics`): the reading surface at rail metrics on theme ink. The header
    /// (title · 🌐 · ✦ · ⛶ · &lt;/&gt; · ✕) is the panel's `Panel.LyricsHeader` view; the AI disclosure under the reading layers is
    /// <see cref="AiLyrics.Footer"/>.</summary>
    public static Element View()
        => Embed.Comp(static () => new ViewCore(large: false, onMedia: false, visible: s_railVisible)) with { Key = "lyrics:rail" };

    // MOUNT POINT (stage B contract)
    /// <summary>The lyrics pane's BODY inside the stage's pane region (the frame, the KeepAlive and the entrance are
    /// `Stage.UI.cs`'s). The SAME view at stage metrics on the stage's ink, with the ART ACCENT for the active-line pill.
    /// <paramref name="accent"/> is a mount-time signal INSTANCE (the slab's <c>Accent</c>, stable for the stage's life —
    /// the contract the Slider/ToggleSwitch signal instances follow): props freeze at mount, so only the signal's
    /// VALUE ever changes. <paramref name="theatre"/>: Video mode's Theatre panel beside the picture, at the panel's type
    /// (<see cref="Stage.Layout.TheatreLyricsTypeScale"/>).</summary>
    public static Element StagePane(IReadSignal<ColorF> accent, bool theatre = false) => Embed.Comp(() => new StageColumn(accent, theatre, follow: false, s_stageVisible));

    // MOUNT POINT (video full screen, the audio face)
    /// <summary>The stage's reading column in the picture's place while Video mode holds over an audio-only track (<c>Stage.StageCtx.AudioFace</c>):
    /// the same view at the stage's type in Cinema and the Theatre panel's in Theatre (it follows <c>StageCtx.Theatre</c> in place), ticking only
    /// while <paramref name="visible"/> reads true (its own gate: the pane region's lyrics, parked in Theatre's KeepAlive, keep theirs).</summary>
    /// <remarks><paramref name="arm"/>: the stage arm the column's on-media inks resolve on (<c>StageLayers.PictureLyricsOn</c>: the arm the face's
    /// colour field resolved to); null = the theme's.</remarks>
    public static Element PictureLyrics(IReadSignal<ColorF> accent, Func<bool> visible, ThemeKind? arm = null)
        => Embed.Comp(() => new StageColumn(accent, false, follow: true, visible, arm));

    /// <summary>The stage's reading column. It reads the stage layout ITSELF (the pane KeepAlive may cache its builder)
    /// for <see cref="Stage.Layout.LyricsTypeScale"/>: the type grows with a big stage, and the column's cap with it (the cap and the
    /// gutter are the structure's, `Lyrics.View`). The scale reaches the view as a VALUE-GATED signal (tuned R1): a size step keeps the
    /// column MOUNTED — the rows re-render at the new type in place, the run lengths and extents are re-measured and the follow re-latches
    /// the active line at the band — instead of re-keying the view, which remounted it and made the text jump.</summary>
    sealed class StageColumn(IReadSignal<ColorF> accent, bool theatre, bool follow, Func<bool> visible, ThemeKind? arm = null) : Component
    {
        readonly Signal<float> _typeScale = new(1f);

        public override Element Render()
        {
            var stage = UseContext(Stage.StageContext);
            bool atTheatre = follow ? stage?.Theatre.Value ?? false : theatre;
            float scale = stage is null ? 1f : atTheatre ? stage.Layout.Value.TheatreLyricsTypeScale : stage.Layout.Value.LyricsTypeScale;
            _typeScale.SetIfChanged(scale > 0f && float.IsFinite(scale) ? scale : 1f);
            var typeScale = _typeScale;
            return Embed.Comp(() => new ViewCore(large: true, onMedia: true, visible: visible, accent: accent, onStage: true, typeScale: typeScale, darkArm: arm == ThemeKind.Dark, onPicture: follow, lightArm: arm == ThemeKind.Light))
                with { Key = "lyrics:stage" };
        }
    }

    // MOUNT POINT (stage B contract)
    /// <summary>The now-playing panel's two-row lyrics reel. Absent — a bare zero-size box, no spine, no gap — unless
    /// the playing track has a timed document.</summary>
    public static Element NpvPeek() => Embed.Comp(static () => new PeekHost());

    // MOUNT POINT (#197)
    /// <summary>The mini player's lyrics face: THE reading surface (the side pane's, the same rows, ink, wipe and follow) in a box of the
    /// mini window, its type at <paramref name="typeScale"/> of the pane's, the active line held at <paramref name="band"/> of the box,
    /// <paramref name="gutter"/> either side, on the stage's ink over imagery (<paramref name="onMedia"/>). It ticks while
    /// <paramref name="visible"/> reads true.</summary>
    public static Element MiniView(bool onMedia, float typeScale, float band, float gutter, ColorF accent, Func<bool> visible)
        => Embed.Comp(new MiniViewProps(onMedia, typeScale, band, gutter, accent, visible), static () => new MiniViewHost())
            with { Key = onMedia ? "lyrics:mini:media" : "lyrics:mini" };

    sealed record MiniViewProps(bool OnMedia, float TypeScale, float Band, float Gutter, ColorF Accent, Func<bool> Visible);

    /// <summary>Holds the type scale as a value-gated signal (the stage column's way: a size step re-renders the rows in place, never a
    /// remount) and mounts the view once per ink.</summary>
    sealed class MiniViewHost : Component
    {
        readonly Signal<float> _typeScale = new(1f);
        readonly Signal<ColorF> _accent = new(default);

        public override Element Render()
        {
            var p = UseProps<MiniViewProps>();
            _typeScale.SetIfChanged(p.TypeScale > 0f && float.IsFinite(p.TypeScale) ? p.TypeScale : 1f);
            _accent.SetIfChanged(p.Accent);
            var typeScale = _typeScale;
            var accent = p.OnMedia && p.Accent.A > 0f ? _accent : null;
            return Embed.Comp(() => new ViewCore(large: false, onMedia: p.OnMedia, visible: p.Visible, accent: accent, typeScale: typeScale,
                band: p.Band, gutter: p.Gutter, darkArm: p.OnMedia));
        }
    }

    // ══ 1. THE INK SEAM ══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>WHICH ink a view paints with — the one seam between the two surfaces that mount the same view. A MODE,
    /// not a captured colour: every rung resolves its token at the point of consumption, so a live theme flip re-reads
    /// correctly on either surface (a <c>ColorF</c> frozen into a component would not).</summary>
    public readonly record struct Ink(bool OnMedia, bool DarkArm = false, bool LightArm = false)
    {
        /// <summary>The stage arm the on-media rungs resolve on: the active theme's, or always the dark one (<see cref="DarkArm"/>: the mini player
        /// draws its lyrics over a darkened cover in either mode, #197), or always the light one (<see cref="LightArm"/>: a picture whose colour
        /// field resolved on the light arm, <c>StageLayers.PictureLyricsOn</c>).</summary>
        StageArmView Arm => StageInk.Arm(DarkArm ? ThemeKind.Dark : LightArm ? ThemeKind.Light : Tok.Theme);

        /// <summary>A sung glyph, the active line, a lit interlude dot.</summary>
        public ColorF Primary => OnMedia ? Arm.Ink : Tok.TextPrimary;
        /// <summary>An inactive line-synced line and the secondary layer.</summary>
        public ColorF Secondary => OnMedia ? Arm.InkSecondary : Tok.TextSecondary;
        /// <summary>Meta captions that are not lyric text.</summary>
        public ColorF Tertiary => OnMedia ? Arm.InkTertiary : Tok.TextTertiary;

        /// <summary>The one plate the reading surface owns (the resync pill, the video note).</summary>
        public ColorF Plate => OnMedia ? Arm.ScrimRest : Tok.FillSolidBase with { A = R.Lyrics.ThemePlateAlpha };
        public ColorF PlateHover => OnMedia ? Arm.ScrimHover : Tok.FillSubtleSecondary;
        public ColorF PlatePressed => OnMedia ? Arm.ScrimPressed : Tok.FillSubtleTertiary;
        public ColorF PlateStroke => OnMedia ? Arm.Stroke : Tok.StrokeCardDefault;

        /// <summary>The resync ring: the accent on a theme plate, plain ink on media.</summary>
        public ColorF RingFill => OnMedia ? Arm.Ink : Tok.AccentDefault;
        /// <summary>The active transcript line's SUNG glyph — the one place the wipe shows a highlight instead of
        /// plain ink (<see cref="TranscriptPresentation.InkRung.Accent"/>). Same rung as <see cref="RingFill"/>.</summary>
        public ColorF Accent => RingFill;
        public ColorF RingTrack => OnMedia ? Arm.Ink with { A = R.Lyrics.RingTrackOnMediaAlpha } : Tok.StrokeControlDefault with { A = R.Lyrics.RingTrackThemeAlpha };

        /// <summary>The loading bars.</summary>
        public ColorF Skeleton => OnMedia ? Arm.SkeletonBar : Tok.FillSubtleSecondary;

        /// <summary>The held-note BLOOM: on a dark stage the ink (a halo adds luminance), on a light stage the VEIL —
        /// blurred near-black under near-black subtracts and reads as a smudge.</summary>
        public ColorF Bloom => OnMedia ? R.Lyrics.BloomOnMedia : Tok.TextPrimary;
        /// <summary>…and how much of it survives: half on the light stage.</summary>
        public float BloomScale => OnMedia ? R.Lyrics.BloomScale : 1f;
    }

    // ══ 2. THE VIEW ══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The follow scroll's four modes.</summary>
    public enum FollowMode : byte { Following, DetachedActive, DetachedIdle, Resyncing }

    enum FollowArm : byte { Unavailable, AtTarget, Armed }

    /// <summary>Why the follow moves: a line hand-off (latch + cascade), the resync glide, or the box's own geometry changing under a
    /// landed follow (a resize re-wraps the rows): an instant latch with no cascade, in the frame whose layout moved it.</summary>
    enum FollowIntent : byte { Normal, Resync, Geometry }

    /// <summary>The lyrics reading surface.</summary>
    internal sealed partial class ViewCore : Component, ILyricsSceneSink
    {
        // ── advance-probe seam (`--lyrics-advance-probe`, Screens/Diagnostics.Probe.cs, Wave 6) ──────────────────────
        // `internal` accessors, not switches: the probe drives the media clock SYNCHRONOUSLY so a line advance and the
        // frame that records it are the same frame, and the autonomous stepper stays unmounted under it.
        /// <summary>The fullscreen stage's lyrics view registers its resync here while it is mounted, so the stage's bar word "resync" re-attaches the follow
        /// without a handle on the view (the pill's own action).</summary>
        internal static Action? StageResync;
        internal static bool ProbeSyncMode = false;   // set by the probe entry (Wave 6)
        static readonly RootState<ViewCore?> s_probeActive = new("Lyrics.ProbeActive");   // ROOT-LIFETIME (RootScope.cs): a component of the mounted tree
        internal static ViewCore? ProbeActive { get => s_probeActive.Value; set => s_probeActive.Value = value; }
        internal void ProbeStep(long nowMs) => OnFrame(forceVisual: true, probeNowMs: nowMs);
        internal void ProbeForceSnapped() => _scrollSnapped = true;
        internal NodeHandle ProbeViewport => _viewportNode;

        // The synced list's viewport has no ScrollKey; the auto evidence rules recognise it by (node, generation).
        static readonly List<(int Index, uint Gen)> s_viewports = new(2);
        void SetViewport(NodeHandle h)
        {
            if (!_viewportNode.IsNull) s_viewports.Remove(((int)_viewportNode.Raw.Index, _viewportNode.Raw.Gen));
            _viewportNode = h;
            if (!h.IsNull) s_viewports.Add(((int)h.Raw.Index, h.Raw.Gen));
        }
        /// <summary>UI THREAD. Is this scroll viewport node a lyrics list (rail or large view)?</summary>
        internal static bool IsLyricsViewport(int nodeIndex, uint gen) => s_viewports.Contains((nodeIndex, gen));
        internal ScrollHandle ProbeScroll => _scroll;
        internal int ProbeActiveLine => _activeLine.Peek();
        internal int ProbeLineCount => _doc?.Lines.Count ?? 0;
        internal long ProbeLineStartMs(int i) => _doc is { } d && (uint)i < (uint)d.Lines.Count ? d.Lines[i].StartMs : 0L;
        internal float ProbeCascadeComp(int i) => (uint)i < (uint)_casComp.Length ? _casComp[i] : 0f;
        internal bool ProbeCascadeActive => _cascadePending;

        // ── mount config (frozen at mount — correct: one instance per surface for the app's life) ────────────────────
        internal readonly bool Large;
        internal readonly Ink InkMode;
        /// <summary>The ART ACCENT the active-line pill fills with — the stage's slab signal INSTANCE (stable for the
        /// stage's life); null on the rail/reader, which draw no pill. Only its VALUE changes after mount.</summary>
        internal readonly IReadSignal<ColorF>? Accent;
        /// <summary>The fullscreen stage's view — an EXPLICIT flag (V-U51): <c>onMedia</c> is also true for the rail's
        /// on-media mode, which keeps its blur. The stage resolves blur strength 0 (<see cref="BlurPolicy.ResolveFor"/>).</summary>
        internal readonly bool OnStage;
        /// <summary>The stage's reading column in the picture's place (Video mode's audio face, <see cref="PictureLyrics"/>): mount config.</summary>
        internal readonly bool OnPicture;
        readonly Func<bool> _visible;
        // The rail/stage survives song-to-episode switches. Resolve type from the current subject rather than
        // freezing music metrics in the constructor; ClearDocument resets measured extents/run lengths on switch.
        internal RowMetrics Metrics => StageRows is { } rows ? rows.Metrics(TypeScale)
            : _gutter >= 0f ? Surface.Timed(Large, IsPodcast).Scaled(TypeScale) with { SidePad = _gutter }
            : Surface.Timed(Large, IsPodcast).Scaled(TypeScale);
        /// <summary>A mount's own focal band and side gutter (the mini player's), or -1 for the surface's.</summary>
        readonly float _bandOverride, _gutter;
        /// <summary>The structure's own stage rows (<c>LyricsLinesStyle.StageRows</c>): the stage's music rows only; null everywhere else and for a
        /// style that leaves it unset (the core's metrics, band and ladder).</summary>
        Wavee.Theming.Contracts.LyricsStageRows? StageRows => OnStage && !IsPodcast ? _linesStyle?.StageRows : null;
        /// <summary>The focal band the follow centres the active row on: the structure's stage band, else the surface's.</summary>
        internal float Band => StageRows?.FocalBand ?? _band;
        /// <summary>The σ line <paramref name="index"/> is driven to (<see cref="DofRamp.Target"/>, through the structure's stage ladder when it has one).</summary>
        float DofTarget(int index, int active, bool suppressed)
            => StageRows is { } rows
                ? suppressed || active < 0 ? 0f : rows.Sigma(Math.Min(Math.Abs(index - active), Emphasis.MaxBucket)) * _dofScale
                : DofRamp.Target(index, active, Large, _dofScale, suppressed);
        /// <summary>The stage's type scale over the authored stage metrics (<see cref="Stage.Layout.LyricsTypeScale"/>); 1 on the rail and
        /// the reader. LIVE (tuned R1): a read inside a render subscribes it, so a row reading <see cref="Metrics"/> re-renders at the new
        /// type on a stage step while the view stays mounted.</summary>
        internal float TypeScale => _typeScale?.Value ?? 1f;
        readonly IReadSignal<float>? _typeScale;
        float _band;   // the ctor's surface band; a rail under a style's `LyricsRailForm` takes the form's (Render)

        /// <summary>The side pane's mount: neither the stage nor the podcast reader (P6 fix, <c>ILyricsHost.OnRail</c>).</summary>
        internal bool OnRail => !Large && !OnStage && !_readerEpisode.IsValid;

        /// <summary>The surface's MODEL (C5): the document slot, the clock, the active / voice lines, the follow state machine,
        /// the interlude bookkeeping, the second line, the AI state and the verbs. This view draws and drives nodes from it.</summary>
        internal readonly LyricsModel M;

        readonly EntityId _readerEpisode;
        EntityId _subject { get => M.Subject; set => M.Subject = value; }
        uint _subjectEpoch { get => M.SubjectEpoch; set => M.SubjectEpoch = value; }
        internal bool IsPodcast => M.IsPodcast;
        internal bool OwnsPlayback => M.OwnsPlayback;

        internal bool ObservedPlaybackOwner => M.ObservedPlaybackOwner;

        // `accent` and `onStage` are APPENDED after `readerEpisode`: `Lyrics.Transcript.cs` calls this POSITIONALLY with four
        // arguments (`new ViewCore(false, false, static () => true, episode)`).
        internal ViewCore(bool large, bool onMedia, Func<bool> visible, EntityId readerEpisode = default,
            IReadSignal<ColorF>? accent = null, bool onStage = false, IReadSignal<float>? typeScale = null, float band = -1f, float gutter = -1f,
            bool darkArm = false, bool onPicture = false, bool lightArm = false)
        {
            OnPicture = onPicture;
            _bandOverride = band;
            _gutter = gutter;
            _readerEpisode = readerEpisode;
            Large = large;
            _typeScale = typeScale;
            InkMode = new Ink(onMedia, darkArm, lightArm);
            Accent = accent;
            OnStage = onStage;
            _visible = visible;
            _band = readerEpisode.IsValid ? 0.05f : Surface.FocalBand(large);
            _wakeTick = WakeTick;
            _reseedOwnership = ReseedForOwnership;
            M = new LyricsModel(new LyricsSurface(large, onMedia, onStage, typeScale?.Peek() ?? 1f), readerEpisode) { Sink = this };
            _activeLine = M.ActiveLine;
            _voiceLine = M.VoiceLine;
            NowMs = M.NowMs;
            Follow_ = M.Follow;
            _resyncProgress = M.ResyncProgress;
            Secondary = M.SecondLine;
            _dotsShown = M.DotsShown;
            _dotAlpha = M.DotAlpha;
        }

        // ── the media clock (the model's: the sample feed and its bookkeeping live there) ────────────────────────────
        MediaClock _clock => M.Clock;

        // ── emphasis, voice, now ─────────────────────────────────────────────────────────────────────────────────────
        readonly Signal<int> _activeLine;   // emphasis + follow target (lead-shifted) — the model's signal
        readonly Signal<int> _voiceLine;    // the line being sung on TRUE time (wipe + glow) — the model's signal
        // The render-thread wipe (AnimChannel.GlyphWipeSplit): the line whose rows are seeded, the nodes they ride, the
        // content rate they were timed at, and a re-seed owed by a clock jump. -1 = the UI writes the split itself.
        int _wipeRowLine = -1;
        NodeHandle _wipeRowMain, _wipeRowGlow;
        double _wipeRowRate;
        bool _wipeReseed;
        internal readonly FloatSignal NowMs;
        /// <summary>One VALUE-GATED signal per line: a row re-renders solely on ITS OWN bucket/past/reserve change. A
        /// shared memo would fan every boundary out to the whole realized document.</summary>
        Signal<int>[] _lineEmphasis = [];
        readonly Signal<int> _emphasisFallback = new(Emphasis.Fallback);   // a resize-gap guard, never a state

        // ── the follow ───────────────────────────────────────────────────────────────────────────────────────────────
        internal readonly Signal<FollowMode> Follow_;
        readonly FloatSignal _resyncProgress;
        bool _scrollSnapped;
        float? _followProgrammaticTargetY;   // the last POSTED resync destination (dedupes a re-post of the same target)
        /// <summary>The lyrics viewport's ONE scroll handle (one per surface for the view's life; the host binds it to
        /// whichever document's viewport is mounted). The follow moves it, and its <c>Motion</c> is the user-scroll edge.</summary>
        readonly ScrollHandle _scroll = new();
        bool _userScrollSeen;   // the last UserDriven value the edge watcher handed to OnScrollActivity

        // ── the halo cross-fade ──────────────────────────────────────────────────────────────────────────────────────
        FloatSignal[] _glowAlpha = [];
        int _glowInLine = -1;
        int _glowOutLine = -1; long _glowOutStartMs; float _glowOutFrom;

        // ── the wipe feather ─────────────────────────────────────────────────────────────────────────────────────────
        float[] _lineRunLen = [];         // per-line reading-order run length (NaN = unmeasured)
        float _runLenWrapW = float.NaN;   // the wrap width every cached entry was measured at
        /// <summary>Per line: each syllable's first glyph as a fraction of the run (<see cref="Wipe.GlyphBounds"/>), written by
        /// the same measurement as <see cref="_lineRunLen"/> (so it is re-measured exactly when that is); null = not measured,
        /// empty = keep the character weights.</summary>
        float[]?[] _lineWordBounds = [];
        /// <summary>Per line: the text style and wrap width its run length and word bounds were measured at (the row's own, once
        /// realized: <see cref="LineLayoutOf"/>).</summary>
        TextStyle[] _lineMeasStyle = [];
        float[] _lineMeasWrap = [];

        // ── scene handles (reported ONCE, at realization) ────────────────────────────────────────────────────────────
        NodeHandle _viewportNode = NodeHandle.Null;
        NodeHandle[] _lineNodes = [];
        NodeHandle[] _glowNodes = [];
        NodeHandle[] _dofNodes = [];

        // ── the geometry re-latch: the list's viewport changed size in a layout (a window resize re-wraps the rows); the active line
        //    goes back to the band after that layout, in the same frame (see RelatchGeometry) ──
        InputHooks? _hooks;
        bool _geometryRelatchQueued;
        Action? _geometryMoved, _geometryRelatch;

        // ── the directional σ model ──────────────────────────────────────────────────────────────────────────────────
        float[] _dofCurrent = [];        // the σ each line is being DRIVEN to (NaN = never driven ⇒ adopt)
        bool[] _dofHidden = [];          // the scene holds σ 0 for this line: no pixel of it can show (DofShownFor)
        Offscreen.Geometry _dofJudged;   // the viewport geometry the last σ pass judged the hidden rows under
        bool _geometrySubscribed;        // the geometry watcher's eager mount run only subscribes
        bool _dofRampPending = true;
        long _dofRampMs;                 // FrameTime.NowMs of the last ramp pass (0 = none)

        // ── the staggered hand-off cascade (Cascade.Arm/Step own the math; these are its caller-owned spans) ─────────
        float[] _casComp = [], _casVel = [], _casDelay = [], _casRate = [];
        byte[] _casWrite = [];
        /// <summary>Rows whose in-flight translate was DEFERRED because no pixel of them could show
        /// (<see cref="CascadeRowMayShow"/>): their scene transform lags the model until they could, or until they land.</summary>
        bool[] _casStale = [];
        byte[] _casOut = [];   // Offscreen.Flush's per-row verdict, reused
        /// <summary>Set by the cascade drivers before a flush: false on the step the cascade comes to rest, which must leave
        /// no row stale.</summary>
        bool _cascadePendingAfterFlush = true;
        bool _cascadePending;
        readonly Signal<bool> _cascadeRunning = new(false);   // the ticker-facing mirror, written twice per hand-off
        long _casQpc;                                          // FrameTime.NowQpc of the last cascade pass (0 = none)

        // ── preferences, republished for the rows ────────────────────────────────────────────────────────────────────
        /// <summary>The secondary-line mode. A SIGNAL the rows read: a ctor int would never reach a mounted row.</summary>
        internal readonly Signal<int> Secondary;
        int _strength = global::Wavee.Prefs.Lyrics.FromStored(global::Wavee.Platform.Settings.Get(global::Wavee.Platform.Keys.LyricsBlurStrength));   // the RESOLVED 0..100 blur strength
        float _dofScale = 1f;
        /// <summary>The ACTIVE line's halo / held-note bloom multiplier. Equal to the DoF scale everywhere except the stage,
        /// whose DoF is forced off (every non-active row a blur layer was its largest cost) while the one or two halo
        /// layers keep following the user's setting — dropping them too left an unblurred duplicate text layer.</summary>
        float _haloScale = 1f;
        /// <summary>The strength multiplier for the one RENDER-time consumer (the line-synced ACTIVE row's halo), which
        /// reads it only inside its isActive branch so a slider move re-renders exactly that row.</summary>
        internal readonly FloatSignal HaloScale = new(1f);

        // ── the document ─────────────────────────────────────────────────────────────────────────────────────────────
        Doc? _doc { get => M.Doc; set => M.Doc = value; }
        Doc? _pendingUpgrade { get => M.PendingUpgrade; set => M.PendingUpgrade = value; }
        Loadable<Doc?>? _docLoadable;
        string _trackId { get => M.TrackId; set => M.TrackId = value; }
        /// <summary>Bumped on every whole-document swap (another track, another line count, or no row surviving) and
        /// folded into each row's key, so a genuine document change remounts the rows (they froze the old line and
        /// signals at mount).</summary>
        int _docEpoch;
        /// <summary>Per line, bumped when a same-track, same-count swap changes THAT row only (plan §3.4: a progressive
        /// AI publish times a few upcoming lines), so only those rows re-key and remount; every other row keeps its
        /// mount, its handles and its measured extent. Reset to zeros with every <see cref="_docEpoch"/> bump.</summary>
        int[] _rowEpoch = [];
        MeasuredLayout? _layout;

        // ── the interlude ────────────────────────────────────────────────────────────────────────────────────────────
        int _interludeReserveLine { get => M.InterludeReserveLine; set => M.InterludeReserveLine = value; }
        int _reserveRelatchFrames { get => M.ReserveRelatchFrames; set => M.ReserveRelatchFrames = value; }
        readonly Signal<bool> _dotsShown;
        readonly FloatSignal[] _dotAlpha;
        NodeHandle _dotsRowNode = NodeHandle.Null;

        // ── motion demand ────────────────────────────────────────────────────────────────────────────────────────────
        readonly Signal<bool> _motionLive = new(true);   // starts live: the first step decides for itself
        readonly Signal<MotionWake> _motionWake = new(new MotionWake(0, -1f));
        readonly WakeArm _wakeArm = new();
        internal readonly Action _wakeTick;
        /// <summary>Hoisted so the per-render <c>UseEffect</c> hands the SAME delegate every time (no per-render alloc).</summary>
        readonly Action _reseedOwnership;

        // ── the developer surface (gated by `diag.developerMode`, never by an env var — plan §9.6 Q1) ─────────────────
        internal readonly Signal<bool> DebugOpen = new(false);

        string RowKey(int index)
            => "ll" + _docEpoch + ":" + ((uint)index < (uint)_rowEpoch.Length ? _rowEpoch[index] : 0) + ":" + index;

        internal FollowMode FollowModeValue => Follow_.Value;
        internal bool CascadeRunningValue => _cascadeRunning.Value;
        internal bool MotionLiveValue => _motionLive.Value;
        internal MotionWake MotionWakeValue => _motionWake.Value;
        internal string TrackId => _trackId;

        /// <summary>The Ticker's timeout fired: that wake is SPENT before the step runs, so a fire a hair early on the
        /// media clock re-arms the residual instead of finding "the same wake, still pending" and leaving no timer.</summary>
        void WakeTick()
        {
            _wakeArm.Fired();
            if (!ProbeSyncMode) OnFrame();
        }

        public override Element Render()
        {
            // The structure's lines style (T7b): resolved from the ambient registry, so a registry swap re-renders the host.
            BindStyle(UseContext(ViewRegistry.Context));
            _hooks = UseContext(InputHooks.Current);
            bool open = _visible();
            UseEffect(() => { if (!open) ResetFollowState(Context.Scene); }, DepKey.From(open));
            if (OnStage)   // mount config: the hook never comes and goes
                UseEffect(() =>
                {
                    Action resync = () => BeginResync(Context.Scene);
                    StageResync = resync;
                    return () => { if (ReferenceEquals(StageResync, resync)) StageResync = null; };
                }, DepKey.Empty);
            // The user-scroll EDGE: the handle's motion is republished every UI frame while it moves, so the watcher gates
            // on its own last value and hands OnScrollActivity only the flips (detach on grab, arm the resync on release).
            UseSignalEffect(() =>
            {
                bool user = _scroll.Motion.Value.UserDriven;
                if (user == _userScrollSeen) return;
                _userScrollSeen = user;
                OnScrollActivity(user, FrameTime.NowMs);
            });
            // The GEOMETRY watcher: a row hidden from the blur (Offscreen) is re-judged whenever the viewport geometry moves
            // with nothing else stepping — a window or rail resize, the rail-open height growth, a re-wrap or a secondary
            // line changing the extent. Its eager mount run only subscribes (the Ticker's lost-wakeup rule).
            UseSignalEffect(() =>
            {
                _ = _scroll.ViewportSignal.Value;
                _ = _scroll.ExtentSignal.Value;
                _ = _scroll.Offset.Value;
                _ = _scroll.Motion.Value;
                if (!_geometrySubscribed) { _geometrySubscribed = true; return; }
                RejudgeHiddenRows();
            });

            // ── preferences: ONE read per view under the lyrics epoch, republished to the rows ──────────────────────
            // Writing `Secondary`/`HaloScale` here is the 0.2.9 shape on purpose: this render does not READ either, and
            // the rows that do must re-render IN THIS flush so the re-arranged extents are what the next step latches on.
            int secondary = M.SyncSecondLine();
            // The structure's lines style may ask for the depth blur on the stage too (P6 WK, `LyricsLinesStyle.StageDepthBlur`; bound above).
            int strength = Prefs.BlurStrength(OnStage, _linesStyle?.StageDepthBlur == true);
            // The structure's rail form (P6 fix, `LyricsLinesStyle.Rail`): its band, and a crisp pane never depth-blurs.
            if (OnRail && _linesStyle?.Rail is { } railForm)
            {
                _band = Math.Clamp(railForm.Band, 0.05f, 0.95f);
                if (railForm.Crisp) strength = 0;
            }
            else if (OnRail) _band = Surface.FocalBand(Large);
            if (_bandOverride >= 0f) _band = Math.Clamp(_bandOverride, 0.05f, 0.95f);   // the layout's own clamp: a different band re-made it every read
            // A mini mount (#197) is a picture of the song (ILyricsHost.FlatRows): its other lines are one calm ink, never depth-blurred; the
            // active line's halo still follows the setting.
            float miniHalo = BlurPolicy.Scale(strength) * TypeScale;
            if (_gutter >= 0f) strength = 0;
            _strength = strength;
            float newScale = BlurPolicy.Scale(strength);
            if (_gutter >= 0f) newScale *= TypeScale;   // a mini mount (#197): the depth blur and the halo scale with its type, as its rows do
            if (newScale != _dofScale)
            {
                _dofScale = newScale;
                _dofRampPending = true;
                // A slider move is a user edit, not a hand-off: NaN makes the ramp ADOPT every target in one pass, so a
                // decrease never stops part-way on a paused, tickerless surface.
                Array.Fill(_dofCurrent, float.NaN);
            }
            _haloScale = OnStage ? BlurPolicy.Scale(Prefs.BlurStrength(onStage: false)) : _gutter >= 0f ? miniHalo : newScale;
            HaloScale.Value = _haloScale;
            // Re-arm the ramp IMMEDIATELY on a strength change — it does not ride the ticker, so it lands paused too.
            UseEffect(() => { if (Context.Scene is { } scene) DriveDofRamp(scene, FrameTime.NowMs); }, DepKey.From(strength));
            // A mode flip changes EVERY row's height: re-arrange, then hard re-latch from the fresh geometry.
            UseEffect(() =>
            {
                if (Context.Scene is { } sc && !_viewportNode.IsNull && sc.IsLive(_viewportNode))
                    sc.Mark(_viewportNode, NodeFlags.LayoutDirty | NodeFlags.VirtualRangeDirty);
                ResetScrollSnap();
            }, DepKey.From(secondary));
            // A stage TYPE step (tuned R1) is the same edge: the rows re-render at the new type in place (they read the live scale),
            // the wipe's run lengths were measured at the old size and are re-measured lazily, and the follow re-latches the active
            // line at the band from the re-arranged extents — the column never remounts, so the text does not jump.
            float typeScale = TypeScale;
            UseEffect(() =>
            {
                Array.Fill(_lineRunLen, float.NaN);
                _runLenWrapW = float.NaN;
                if (Context.Scene is { } sc && !_viewportNode.IsNull && sc.IsLive(_viewportNode))
                    sc.Mark(_viewportNode, NodeFlags.LayoutDirty | NodeFlags.VirtualRangeDirty);
                ResetScrollSnap();
            }, DepKey.From(BitConverter.SingleToInt32Bits(typeScale)));

            // ── what is playing ─────────────────────────────────────────────────────────────────────────────────────
            // A HIDDEN view (its gate down: the rail's lyrics under the full-screen stage, the stage's Lyrics pane parked under the picture, the
            // audio face's column over a video) holds what it drew last and follows no track: a track change behind the cover loads, mounts and
            // scrolls nothing. The gate's rise re-renders it on the frame it shows, on the playing track at once (no swap: see `_heldHidden`).
            // Not the podcast reader: its subject is its own episode.
            if (!open && _heldView is { } heldView && !_readerEpisode.IsValid) { _heldHidden = true; return heldView; }
            bool caughtUp = _heldHidden;
            _heldHidden = false;
            var current = Playback.Current.Value;
            _subject = _readerEpisode.IsValid ? _readerEpisode : Playback.CurrentId.Value;
            bool anything = _subject.IsValid;
            string trackId = IsPodcast ? _subject.Text
                : current.Kind == EntityKind.Track && !current.IsNone ? Store.IdOf(new Track(current.Slot)) : "";
            uint accountEpoch = Entities.ScopeEpoch.Value;
            // THE PEEK's one gate (podcast-episode-peek §2). Reading it here is also this component's SUBSCRIPTION to
            // playback identity — the reader's subject is frozen, so nothing else in this render reads CurrentId — and
            // a flip re-seeds the follow state over the document we already hold instead of clearing and re-fetching it
            // (PrepareDocument short-circuits on the same instance, so the re-seed is its own step).
            bool owns = !IsPodcast || ObservedPlaybackOwner;
            UseEffect(_reseedOwnership, DepKey.From(owns));

            if (!anything)
            {
                ClearDocument();
                _trackId = "";
                M.PublishState(LyricsState.Nothing);
                return MountView(message: Loc.Get(Strings.Player.NothingPlaying));
            }
            if (trackId.Length == 0)
            {
                ClearDocument();
                _trackId = "";
                M.PublishState(LyricsState.NoLyrics);
                return MountView(message: Loc.Get(Strings.Lyrics.NoLyrics));
            }
            // a skip from one document to the next swaps them as text (the stage's track swap): the old lines fade out where they stand, then
            // the next document fades in, in the layer stack the structure's view places the body in; a first mount is born as it was
            bool swapped = _trackId.Length > 0 && !string.Equals(_trackId, trackId, StringComparison.Ordinal) && !caughtUp;
            if (!string.Equals(_trackId, trackId, StringComparison.Ordinal) || accountEpoch != _subjectEpoch) ClearDocument();
            _subjectEpoch = accountEpoch;
            _trackId = trackId;

            // The document lives under a track-keyed boundary, so chrome re-renders reconcile it in place instead of
            // rebuilding the virtual list and remounting every line. A reader open on an episode that is NOT the one
            // playing still mounts (and still fetches) it: the transcript is what the peek shows behind its veil —
            // `TranscriptContent` chooses the peek over the following list, and everything downstream of here already
            // treats a non-owning podcast as neutral (no active line, no wipe, no follow, no σ ladder).
            Element body = IsPodcast
                ? Embed.Comp(() => new TranscriptHost(this, _subject)) with { Key = "transcript-doc:" + accountEpoch + ":" + trackId }
                : Embed.Comp(() => new DocHost(this, trackId)) with
                {
                    Key = "lyrics-doc:" + trackId,
                    Layout = Stage.TrackSwapText(swapped, drift: false),   // the old lines go first, then the next document fades in
                };
            // …and the frame stepper stays UNMOUNTED while the gate is up: OnFrame returns immediately for a
            // non-owning podcast, so a subscription to panel-rate frames would buy nothing but battery.
            Element? ticker = open && owns ? Embed.Comp(() => new Ticker(this)) with { Key = "lyrics-ticker:" + trackId } : null;
            // The developer pill never rides a mount whose lines are a picture (the mini player's): it is the main window's affordance.
            Element? debug = _gutter >= 0f ? null : Embed.Comp(() => new DebugLayer(this)) with { Key = "lyrics-debug:" + trackId };

            // The layers, the overlays and the AI disclosure are the structure's (`Lyrics.View`). The podcast reader never carries the
            // on-device AI disclosure (episodes are never timed): mount config, so the root's shape never flips for a mounted instance.
            // The disclosure sits BELOW the reading layers — never a virtual-list item, the follow geometry assumes ItemCount == Lines.Count.
            Element? footer = _readerEpisode.IsValid ? null : AiLyrics.Footer(InkMode, Surface.Timed(Large).SidePad);
            return MountView(body: body, ticker: ticker, debug: debug, footer: footer);
        }

        /// <summary>What the last render drew (what a hidden view holds), and whether the last render held it (the next shown render catches up
        /// without the track swap's fade: nobody saw the old document go).</summary>
        Element? _heldView;
        bool _heldHidden;

        /// <summary>Mount the structure's surface (<see cref="LyricsContracts.ViewKeys.LyricsView"/>) over what this render decided.</summary>
        Element MountView(string? message = null, Element? body = null, Element? ticker = null, Element? debug = null, Element? footer = null)
            => _heldView = ViewSlots.View(LyricsContracts.ViewKeys.LyricsView, new LyricsContracts.LyricsViewProps
            {
                Host = this, Message = message, Body = body, Ticker = ticker, Debug = debug, Footer = footer,
            });

        // ── 2.2 the document host ───────────────────────────────────────────────────────────────────────────────────

        /// <summary>The track-keyed document boundary. It demands the document ONCE (on its mount — a track change) and
        /// mirrors the store into a <see cref="Loadable{T}"/> the skeleton region reads, applying the UPGRADE rule on the
        /// way: a richer document that lands mid-line is HELD until the next hand-off.</summary>
        sealed class DocHost(ViewCore owner, string trackId) : Component
        {
            readonly Loadable<Doc?> _loadable = Loadable<Doc?>.Pending(null);

            public override Element Render()
            {
                owner.BindStyle(UseContext(ViewRegistry.Context));
                UseLayoutEffect(() => Store.Ensure(trackId), DepKey.Empty);
                UseSignalEffect(() =>
                {
                    _ = Store.Changed.Value;   // subscribe → every publication re-syncs
                    owner.SyncFromStore(trackId, _loadable);
                });
                // An offline miss asks again when the connection is back (the offline voice says the lyrics will appear): the read of
                // the store's online signal is this effect's subscription.
                UseSignalEffect(() => Store.RetryWhenOnline(trackId));

                return Skel.Region<Doc?>(
                    _loadable,
                    shimmerSource: () => owner.Shimmer(),
                    content: d => d is { Lines.Count: > 0 } ready ? owner.LyricsContent(ready) : owner.EmptyFace(trackId),
                    reveal: SkelReveal.FadeOnly,
                    onFailed: () => owner.EmptyFace(trackId),
                    isEmpty: static d => d is not { Lines.Count: > 0 },
                    onEmpty: () => owner.EmptyFace(trackId),
                    // The derived-shimmer style is INERT under a custom shimmerSource — the visible gap is Shimmer()'s own.
                    style: owner.SkeletonStyleOf(),
                    smoothResize: false);
            }
        }

        /// <summary>Mirror one store publication into the region's loadable. First arrival: prepare, then flip Ready. A
        /// replacement: the authority gate, then apply now or hold for the next hand-off.</summary>
        internal void SyncFromStore(string trackId, Loadable<Doc?> loadable)
        {
            if (!string.Equals(trackId, _trackId, StringComparison.Ordinal)) return;   // a stale host on its way out
            _docLoadable = loadable;
            bool answered = Store.Answered(trackId);
            var doc = Store.Doc(trackId);
            if (!answered)
            {
                // A re-fetch dropped the document: back to the shimmer, and nothing from the old one survives.
                if (loadable.State.Peek() != (byte)LoadState.Pending) { ClearDocumentState(); loadable.SetPending(null); }
                M.PublishState(LyricsState.Loading);
                return;
            }
            if (loadable.State.Peek() != (byte)LoadState.Ready)
            {
                if (doc is { Lines.Count: > 0 }) PrepareDocument(doc, Playback.PositionMs.Peek());
                else PublishSecondaryAvailability(null);
                loadable.SetReady(doc);
                M.PublishState(LyricsModel.ClassifyReady(doc, IsPodcast, Store.AnsweredOffline(trackId)));
                return;
            }
            if (doc is null || ReferenceEquals(doc, loadable.Value.Peek())) return;
            ReceiveUpgrade(doc);
        }

        void ReceiveUpgrade(Doc upgrade)
        {
            // The authority gate and the hold are the model's; the view applies (rebuilds its rows) when told to.
            if (M.OfferUpgrade(upgrade, _docLoadable?.Value.Peek() ?? _doc) == UpgradeVerdict.Apply)
                ApplyUpgrade(upgrade, Playback.PositionMs.Peek());
        }

        void ApplyUpgrade(Doc upgrade, long posMs)
        {
            _pendingUpgrade = null;
            PrepareDocument(upgrade, posMs);
            _docLoadable?.SetReady(upgrade);
            M.PublishState(LyricsModel.ClassifyReady(upgrade, IsPodcast));
        }

        // ── 2.3 preparing and clearing a document ───────────────────────────────────────────────────────────────────

        void PrepareDocument(Doc doc, long posMs)
        {
            if (ReferenceEquals(_doc, doc)) return;
            // The cascade and the dots retire BEFORE the arrays are replaced — a surviving row would otherwise keep a
            // stale compensation with no handle left to clear it through.
            ZeroCascade(Context.Scene);
            HideInterludeDots();

            var previous = _doc;
            // THE upgrade question, asked once: everything a row FREEZES must be identical for the rows to survive.
            // Every row identical ⇒ all survive (sameShape). Same track and line count with SOME rows changed (a
            // progressive AI publish) ⇒ the survivors keep everything and only the changed rows re-key (RekeyChangedRows).
            // Anything else ⇒ a whole-document swap: new epoch, new per-line state, every row remounts.
            bool sameShape = previous is not null && RowShape.SameRows(previous, doc);
            bool keepRows = sameShape || (previous is not null && RekeyChangedRows(previous, doc));
            if (!keepRows) { _layout = null; _docEpoch++; }
            _doc = doc;
            PublishSecondaryAvailability(doc);
            int n = doc.Lines.Count;
            if (!keepRows)
            {
                _rowEpoch = new int[n];
                _lineNodes = new NodeHandle[n];
                _glowNodes = new NodeHandle[n];
                _dofNodes = new NodeHandle[n];
                _glowAlpha = new FloatSignal[n];
                for (int i = 0; i < n; i++) _glowAlpha[i] = new FloatSignal(0f);
                _lineRunLen = new float[n];
                Array.Fill(_lineRunLen, float.NaN);
                _runLenWrapW = float.NaN;
                _dofCurrent = new float[n];
                Array.Fill(_dofCurrent, float.NaN);
                _dofHidden = new bool[n];
                _casComp = new float[n]; _casVel = new float[n]; _casDelay = new float[n]; _casRate = new float[n];
                _casWrite = new byte[n]; _casStale = new bool[n]; _casOut = new byte[n];
            }
            else
            {
                // KEEP by identity the handles, the row-held signals, the run lengths and σ continuity; reset the
                // per-document motion in place, and the halo VALUES (the signal objects survive).
                Array.Clear(_casComp); Array.Clear(_casVel); Array.Clear(_casDelay); Array.Clear(_casRate); Array.Clear(_casWrite);
                Array.Clear(_casStale);
                for (int i = 0; i < _glowAlpha.Length; i++) _glowAlpha[i].Value = 0f;
            }
            _dofRampPending = true;
            _dofRampMs = 0L;
            _cascadePending = false;
            _casQpc = 0L;

            // SEEDED at the document's TRUE opening state (through the same interlude advance the frame lane uses), so
            // the PushEmphasis below is a silent no-op instead of fanning the whole document out on every load.
            int seedActive = M.SeedActive(doc, posMs);
            if (!keepRows)
            {
                _interludeReserveLine = -1;
                _lineEmphasis = new Signal<int>[n];
                for (int i = 0; i < n; i++) _lineEmphasis[i] = new Signal<int>(Emphasis.Pack(i, seedActive, -1));
            }
            _glowInLine = -1; _glowOutLine = -1;
            M.PublishSeed(doc, seedActive);
            PushEmphasis();
            NowMs.Value = posMs;
            _scrollSnapped = false;
            RebaseClock(posMs);
            WakeMotion();
            M.PublishState(LyricsModel.ClassifyReady(doc, IsPodcast));
        }

        /// <summary>The per-row half of the upgrade question (plan §3.4). For an AI publish (<see cref="RowShape.PerRowSwap"/>:
        /// the SAME track with the SAME line count, either side generated) where at least one row survives, re-key exactly the rows <see cref="RowShape.ChangedRows"/> reports and
        /// return true: the virtual list then remounts only those rows (fresh line, fresh handles reported through
        /// <see cref="ReportLineNode"/>/<see cref="ReportGlowNode"/>/<see cref="ReportDofNode"/>), while every survivor
        /// keeps its mount, its handles, its run length and σ continuity, and the extent table keeps every measured row
        /// (no scroll jump). Returns false — touching nothing — for anything else, which the caller treats as a
        /// whole-document swap exactly as before. Runs once per document swap (never per frame); the scratch span is
        /// stack memory for any realistic document.</summary>
        bool RekeyChangedRows(Doc previous, Doc next)
        {
            if (!RowShape.PerRowSwap(previous, next)) return false;
            int n = next.Lines.Count;
            // The per-line state must be the previous document's (it always is while a document is held — defensive).
            if (_rowEpoch.Length != n || _lineNodes.Length != n || _glowNodes.Length != n || _dofNodes.Length != n
                || _lineRunLen.Length != n || _lineEmphasis.Length != n || _glowAlpha.Length != n)
                return false;
            Span<bool> changed = n <= 512 ? stackalloc bool[n] : new bool[n];
            RowShape.ChangedRows(previous, next, changed);
            bool anySurvivor = false;
            for (int i = 0; i < n && !anySurvivor; i++) anySurvivor = !changed[i];
            if (!anySurvivor) return false;   // nothing to keep: the whole-document path, as before
            for (int i = 0; i < n; i++)
            {
                if (!changed[i]) continue;
                _rowEpoch[i]++;
                _lineRunLen[i] = float.NaN;   // the remounted row's text may wrap differently: re-measure lazily
                _lineNodes[i] = NodeHandle.Null;
                _glowNodes[i] = NodeHandle.Null;
                _dofNodes[i] = NodeHandle.Null;
            }
            return true;
        }

        /// <summary>Playback identity moved onto — or off — the episode this reader is open on (the peek's gate
        /// lifting, or another episode taking over). <see cref="PrepareDocument"/> short-circuits on the same document
        /// instance, so the follow state is re-seeded HERE over the document we already hold: no clear, no re-fetch,
        /// no remount — the peek's blocks are replaced by the following list and the active line is already right.</summary>
        void ReseedForOwnership()
        {
            var doc = _doc;
            if (doc is null) return;
            long posMs = OwnsPlayback ? Playback.PositionMs.Peek() : 0L;
            M.PublishSeed(doc, M.SeedActive(doc, posMs));
            PushEmphasis();
            NowMs.Value = posMs;
            _scrollSnapped = false;
            _dofRampPending = true;
            RebaseClock(posMs);
            WakeMotion();
        }

        /// <summary>The header toggle's capability. Gated on a TIMED document: an unsynced block has no rows to render a
        /// second line in, so offering the toggle there would be a control that visibly does nothing (parity 69).</summary>
        void PublishSecondaryAvailability(Doc? doc) => M.PublishSecondaryAvailability(doc);

        void PushEmphasis()
        {
            var em = _lineEmphasis;
            int active = _activeLine.Peek();
            int reserve = _interludeReserveLine;
            for (int i = 0; i < em.Length; i++) em[i].Value = Emphasis.Pack(i, active, reserve);
        }

        void ClearDocument()
        {
            // The capability retires BEFORE the early-out, so the toggle never lingers over the next track (parity 70).
            PublishSecondaryAvailability(null);
            ClearDocumentState();
        }

        void ClearDocumentState()
        {
            ResetFollowState(Context.Scene);
            _layout = null;
            SetViewport(NodeHandle.Null);
            _pendingUpgrade = null;
            if (_doc is null && _lineNodes.Length == 0) return;
            _doc = null;
            _lineNodes = []; _glowNodes = []; _dofNodes = [];
            _rowEpoch = [];
            _glowAlpha = [];
            _lineEmphasis = [];
            _lineRunLen = [];
            _runLenWrapW = float.NaN;
            _dofCurrent = [];
            _dofHidden = [];
            _dofRampPending = true;
            _dofRampMs = 0L;
            _casComp = []; _casVel = []; _casDelay = []; _casRate = []; _casWrite = []; _casStale = []; _casOut = [];
            _cascadePending = false;
            _cascadeRunning.Value = false;
            _casQpc = 0L;
            _glowInLine = -1; _glowOutLine = -1;
            _activeLine.Value = -1;
            _voiceLine.Value = -1;
            HideInterludeDots();
            _interludeReserveLine = -1;
            _reserveRelatchFrames = 0;
            NowMs.Value = 0f;
            _scrollSnapped = false;
            // A clear resets the clock too: a port that keeps it across a track change re-treats the next document's
            // first sample as a >250 ms disagreement.
            M.ResetClock();
            WakeMotion();
        }

        /// <summary>Seed the media clock from an authoritative position, and absorb the host's CURRENT sample so the next
        /// step does not re-treat our own re-anchor as a disagreement.</summary>
        void RebaseClock(long positionMs) => M.RebaseClock(positionMs);

        // ── 2.4 the content ─────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>Is timed sync suppressed right now? Read with <c>.Value</c> so the CONTENT re-renders the moment a
        /// video starts or stops; the frame lane peeks the same state.</summary>
        bool SyncSuppressedNow() => SyncGate.SyncSuppressed(Playback.VideoActive.Value, IsPodcast);

        /// <summary>Which transcript the pane shows: the PEEK while the reader is browsing an episode that is not the
        /// one playing, the normal following transcript otherwise. Reading <see cref="ObservedPlaybackOwner"/> here is
        /// deliberate — this runs inside the skeleton region's own tracked effect, so the gate lifts (and a DIFFERENT
        /// episode's stays up) the moment playback identity changes, wherever in the app it changed from.</summary>
        internal Element TranscriptContent(Doc doc)
            => TranscriptPeek.Gated(IsPodcast, ObservedPlaybackOwner, doc.Lines.Count) ? PeekContent(doc) : LyricsContent(doc);

        internal Element LyricsContent(Doc doc)
        {
            // A suppressed timed document renders exactly like an untimed one — no active line to be far from.
            if (!IsTimed(doc) || SyncSuppressedNow()) return UnsyncedContent(doc);
            return _linesStyle?.Lines(this, doc) ?? NoLines();
        }

        /// <summary>The lyrics list's variable-height layout (one per document: it also feeds the follow, the dots and the cascade).
        /// A new one when the row estimate or the band moved.</summary>
        internal MeasuredLayout EnsureLayout()
        {
            float estimate = Metrics.Estimate;
            float band = Band;
            if (_layout is null || MathF.Abs(_layout.Band - band) > 0.001f || MathF.Abs(_layout.Estimate - estimate) > 0.5f)
                _layout = new MeasuredLayout(estimate, band) { ViewportMoved = _geometryMoved ??= QueueGeometryRelatch };
            return _layout;
        }

        /// <summary>The list's layout saw its viewport change size (called inside the layout solve): re-latch once that layout settles.</summary>
        void QueueGeometryRelatch()
        {
            if (_geometryRelatchQueued || _hooks?.QueueAfterLayout is not { } queue) return;
            _geometryRelatchQueued = true;
            queue(_geometryRelatch ??= RelatchGeometry);
        }

        /// <summary>A resize re-wraps the rows (the box's width, the mini player's type that follows it), so the rows above the active line
        /// change height and the follow's target moves. The step that latches it runs before layout and read the previous step's rows,
        /// so through a live drag the column lagged a step behind and caught up in jumps. Run after the layout that moved it, from the
        /// extents it measured, the latch lands in the frame that shows the new size: the active line holds the band 1:1.</summary>
        void RelatchGeometry()
        {
            _geometryRelatchQueued = false;
            if (Context.Scene is not { } scene || _doc is not { } doc) return;
            int active = _activeLine.Peek();
            if ((uint)active < (uint)doc.Lines.Count) ScrollActiveIntoView(scene, active, FollowIntent.Geometry);
        }

        /// <summary>The podcast peek (the structure's picture).</summary>
        Element PeekContent(Doc doc) => _linesStyle?.Peek(this, doc) ?? NoLines();

        /// <summary>An untimed (or suppressed) document (the structure's picture).</summary>
        internal Element UnsyncedContent(Doc doc) => _linesStyle?.Unsynced(this, doc) ?? NoLines();

        /// <summary>The loading bars (the structure's picture).</summary>
        internal Element Shimmer() => _linesStyle?.Shimmer(this) ?? NoLines();

        /// <summary>A centred one-line state ("No lyrics available", "Nothing playing"): the structure's picture.</summary>
        internal Element Message(string text) => _linesStyle?.Message(this, text) ?? NoLines();

        /// <summary>An answered track with nothing to read: the OFFLINE voice with its Retry when the answer was an offline miss
        /// (<see cref="Store.AnsweredOffline"/>, tuned R2), else "No lyrics available". A style without the offline picture (contract
        /// 1.0) says the offline sentence in its one-line state.</summary>
        internal Element EmptyFace(string trackId)
        {
            if (!Store.AnsweredOffline(trackId)) return Message(Loc.Get(Strings.Lyrics.NoLyrics));
            return _linesStyle?.Offline is { } offline
                ? offline(this, () => Store.Retry(trackId))
                : Message(Loc.Get(Strings.Lyrics.Offline.Title));
        }

        internal SkeletonStyle SkeletonStyleOf() => _linesStyle?.Skeleton(this) ?? SkeletonStyle.Default;

        // ── 2.5 node reports ────────────────────────────────────────────────────────────────────────────────────────

        internal void ReportLineNode(int index, NodeHandle h)
        {
            if ((uint)index < (uint)_lineNodes.Length) _lineNodes[index] = h;
        }

        internal void ReportGlowNode(int index, NodeHandle h)
        {
            if ((uint)index < (uint)_glowNodes.Length) _glowNodes[index] = h;
        }

        internal void ReportDofNode(int index, NodeHandle h)
        {
            if ((uint)index < (uint)_dofNodes.Length) _dofNodes[index] = h;
            _dofRampPending = true;   // a freshly realized row may still be NaN in the σ model
            // REALIZE-MID-CASCADE: seed the compensation at realization, never one tick later (a one-frame pop).
            float c = (uint)index < (uint)_casComp.Length ? _casComp[index] : 0f;
            if (c != 0f && Context.Scene is { } scene) WriteCascade(scene, index, c, landed: false);
            if ((uint)index < (uint)_casStale.Length) _casStale[index] = false;   // a fresh node starts at the model's translate
        }

        // ── 2.6 the wipe feather (DIP → the engine's reading-order fraction) ────────────────────────────────────────

        float CurrentWrapWidth()
        {
            var scene = Context.Scene;
            var viewport = _viewportNode;
            if (scene is null || viewport.IsNull || !scene.IsLive(viewport) || !scene.HasScroll(viewport)) return float.NaN;
            float w = scene.ScrollRef(viewport).ViewportW - 2f * Metrics.SidePad;
            return w > 1f ? w : float.NaN;
        }

        /// <summary>The per-line softness fraction (<see cref="Wipe.SoftnessOfLine"/> over the measured run length).</summary>
        internal float SoftnessOfLine(int index) => Wipe.SoftnessOfLine(RunLengthOf(index), Large);

        /// <summary>The text style and wrap width line <paramref name="index"/> is DRAWN with: its realized text node's own
        /// (<see cref="Wipe.DrawnLayout"/>: the face, size, weight, tracking and line width the structure's row lays it out at — Zune's
        /// stage rows set the display face, their tracking and the active scale, and lose the side pad), else, before the row is
        /// realized and laid out, the core metrics over the viewport. False while neither has geometry.</summary>
        bool LineLayoutOf(int index, out TextStyle style, out float wrapWidth)
        {
            var scene = Context.Scene;
            var node = (uint)index < (uint)_lineNodes.Length ? _lineNodes[index] : NodeHandle.Null;
            if (scene is not null && Wipe.DrawnLayout(scene, node, out style, out wrapWidth)) return true;
            wrapWidth = CurrentWrapWidth();
            if (float.IsNaN(wrapWidth)) { style = default; return false; }
            var m = Metrics;
            style = new TextStyle(default, m.FontSize, m.Weight, TextWrap.Wrap, TextTrim.None, 0, CharSpacing: 0f, LineHeight: m.LineHeight);
            return true;
        }

        /// <summary>Lazily measured reading-order run length, cached per line with the style and wrap width it was measured at
        /// (<see cref="EnsureMeasured"/>). Per-frame callers compare and read; nothing is measured or allocated unless the line's
        /// layout changed.</summary>
        float RunLengthOf(int index)
        {
            if (!LineLayoutOf(index, out var style, out float wrapWidth))
            {
                float last = _runLenWrapW;
                return last > 1f ? last : Metrics.FontSize * 12f;
            }
            if ((uint)index >= (uint)_lineRunLen.Length) return wrapWidth;
            EnsureMeasured(index, in style, wrapWidth);
            return _lineRunLen[index];
        }

        /// <summary>The syllables' glyph bounds of line <paramref name="index"/> on the wipe's reading-order axis
        /// (<see cref="Wipe.GlyphBounds"/>), measured with the run length in the style the row draws it with (one layout
        /// epoch: a text, wrap-width, face, size, weight or tracking change re-measures both); empty while the viewport has no
        /// geometry or the line cannot be measured (the wipe then keeps the character weights). Per-frame callers only read the
        /// cache.</summary>
        internal ReadOnlySpan<float> WordBoundsOf(int index)
        {
            if ((uint)index >= (uint)_lineRunLen.Length || !LineLayoutOf(index, out var style, out float wrapWidth)) return default;
            EnsureMeasured(index, in style, wrapWidth);
            return _lineWordBounds[index];
        }

        /// <summary>Measure line <paramref name="index"/> (run length and word bounds) unless its cache was measured at exactly
        /// this style and (within half a DIP) this wrap width. A NaN run length (a new document, a remounted row, a stage type
        /// step) also re-measures. A re-measure of the line the render thread is wiping re-seeds its keyframes.</summary>
        void EnsureMeasured(int index, in TextStyle style, float wrapWidth)
        {
            int n = _lineRunLen.Length;
            if (_lineWordBounds.Length != n || _lineMeasStyle.Length != n)
            {
                _lineWordBounds = new float[]?[n];
                _lineMeasStyle = new TextStyle[n];
                _lineMeasWrap = new float[n];
            }
            bool had = !float.IsNaN(_lineRunLen[index]) && _lineWordBounds[index] is not null;
            if (had && _lineMeasStyle[index] == style && MathF.Abs(_lineMeasWrap[index] - wrapWidth) < 0.5f) return;
            _runLenWrapW = wrapWidth;
            _lineMeasStyle[index] = style;
            _lineMeasWrap[index] = wrapWidth;
            _lineRunLen[index] = MeasureRunLength(index, in style, wrapWidth);
            if (had && index == _wipeRowLine) _wipeReseed = true;
        }

        /// <summary>One seam query per line per layout (plus one per syllable for <see cref="WordBoundsOf"/>), in the style
        /// <see cref="LineLayoutOf"/> resolved — the row's own, so the feather and the word bounds are fractions of the run the
        /// glyph wipe actually sweeps.</summary>
        float MeasureRunLength(int index, in TextStyle style, float wrapWidth)
        {
            if ((uint)index < (uint)_lineWordBounds.Length) _lineWordBounds[index] = [];
            var doc = _doc;
            if (doc is null || (uint)index >= (uint)doc.Lines.Count) return wrapWidth;
            string text = doc.Lines[index].Text;
            if (text.Length == 0 || TextSeam.Default is not { } fonts) return wrapWidth;
            if ((uint)index < (uint)_lineWordBounds.Length && doc.Lines[index] is { IsWordByWord: true, Syllables.Count: > 0 } wl)
                _lineWordBounds[index] = Wipe.GlyphBounds(fonts, wl, in style, wrapWidth) ?? [];
            Span<RectF> fragments = stackalloc RectF[8];
            int n = fonts.GetRangeRects(text, in style, wrapWidth, 0, text.Length, fragments);
            float sum = 0f;
            for (int i = 0; i < n; i++) sum += fragments[i].W;
            if (n == fragments.Length) sum = MathF.Max(sum, n * wrapWidth);
            return sum > 1f ? sum : wrapWidth;
        }

        // ── 2.7 the directional σ ramp ──────────────────────────────────────────────────────────────────────────────

        static bool SuppressesDof(FollowMode mode) => LyricsModel.SuppressesDof(mode);

        /// <summary>The σ the ELEMENT declares for line <paramref name="index"/>: the ramp's LIVE value, so a re-render
        /// mid-ramp re-asserts the in-flight σ instead of stomping the node back to the rest target.</summary>
        internal float DofDeclaredFor(int index)
        {
            if (TranscriptPresentation.Neutral(IsPodcast, OwnsPlayback)) return 0f;
            float cur = (uint)index < (uint)_dofCurrent.Length ? _dofCurrent[index] : float.NaN;
            if (!float.IsNaN(cur)) return cur;
            return DofTarget(index, _activeLine.Peek(), SuppressesDof(Follow_.Peek()));
        }

        /// <summary>The σ line <paramref name="index"/>'s node CARRIES: <see cref="DofDeclaredFor"/>, or 0 while no pixel of the
        /// line can show (<see cref="DofHidden"/>) — a blur nobody sees is exact dead work, and a blurred row is an offscreen
        /// pass, an effect slice spent from the window's budget, or an inline blur re-run with every raster of its tile.</summary>
        internal float DofShownFor(int index) => DofHidden(index) ? 0f : DofDeclaredFor(index);

        /// <summary>Can no pixel of line <paramref name="index"/> show while the viewport stays where the follow put it? Only
        /// in the FOLLOWING state with a still viewport (a user scroll suppresses the DoF anyway; a glide or fling writes every
        /// σ), from the line's rest rect, its cascade sweep and its blur reach (<see cref="CascadeRowMayShow"/>).</summary>
        bool DofHidden(int index)
        {
            if (SuppressesDof(Follow_.Peek()) || Context.Scene is not { } scene) return false;
            if (!CascadeDeferrable(scene, out ScrollState sc, out double offset)) return false;
            return !CascadeRowMayShow(scene, index, (uint)index < (uint)_casComp.Length ? _casComp[index] : 0f, in sc, offset);
        }

        /// <summary>The viewport geometry now (<see cref="Offscreen.Geometry"/>; default when there is no viewport).</summary>
        Offscreen.Geometry CurrentGeometry(SceneStore scene)
        {
            var viewport = _viewportNode;
            if (viewport.IsNull || !scene.IsLive(viewport) || !scene.HasScroll(viewport)) return default;
            ref readonly ScrollState sc = ref scene.ScrollRef(viewport);
            return new Offscreen.Geometry(sc.ViewportH, sc.ViewportW, sc.WindowOrigin, sc.ContentH, _scroll.Offset.Peek(), _scroll.Motion.Peek().IsMoving);
        }

        /// <summary>The viewport geometry moved since the last σ pass judged the hidden rows: run one pass NOW, so a row it
        /// brings into view carries its σ the frame it shows. Never holds the ramp pending by itself (the pass ends pending
        /// only while a σ still eases or a cascade runs).</summary>
        void RejudgeHiddenRows()
        {
            if (Context.Scene is not { } scene || _dofCurrent.Length == 0 || SuppressesDof(Follow_.Peek())) return;
            if (CurrentGeometry(scene) == _dofJudged) return;
            _dofRampPending = true;
            DriveDofRamp(scene, FrameTime.NowMs);
            if (_dofRampPending) WakeMotion();   // a σ still easing needs frames
        }

        void ApplyDofSuppression(SceneStore? scene)
        {
            _dofRampPending = true;
            WakeMotion();   // an integrator needs frames, and this edge can arrive from a scroll callback
            if (scene is not null) DriveDofRamp(scene, FrameTime.NowMs);
        }

        void DriveDofRamp(SceneStore scene, long nowMs)
        {
            var cur = _dofCurrent;
            float dt = _dofRampMs == 0L ? DofRamp.SeedDtMs : Math.Clamp(nowMs - _dofRampMs, 0f, DofRamp.DtMaxMs);
            _dofRampMs = nowMs;
            if (cur.Length == 0) return;
            var geometry = CurrentGeometry(scene);
            // the hidden rows were judged under another geometry (only while following: otherwise nothing is hidden)
            if (geometry != _dofJudged && !SuppressesDof(Follow_.Peek())) _dofRampPending = true;
            if (!_dofRampPending) return;
            _dofJudged = geometry;

            // Strength 0 ⇒ the effect is OFF: snap every σ to 0 in ONE pass and quiesce — not the 65 ms decrease.
            if (TranscriptPresentation.Neutral(IsPodcast, OwnsPlayback) || !BlurPolicy.Enabled(_strength))
            {
                for (int i = 0; i < cur.Length; i++)
                {
                    cur[i] = 0f;
                    var h0 = (uint)i < (uint)_dofNodes.Length ? _dofNodes[i] : NodeHandle.Null;
                    if (h0.IsNull || !scene.IsLive(h0)) continue;
                    ref NodePaint p0 = ref scene.Paint(h0);
                    if (p0.BlurSigma <= DofRamp.LandWriteEps) continue;
                    p0.BlurSigma = 0f;
                    scene.Mark(h0, NodeFlags.PaintDirty);
                }
                _dofRampPending = false;
                return;
            }

            bool suppress = SuppressesDof(Follow_.Peek());
            int active = _activeLine.Peek();
            bool moving = false;
            // The MODEL ramps every line; the SCENE carries σ 0 for a line no pixel of which can show (DofShownFor). A line
            // that could show again gets the model's σ written EXACTLY in the same step; while a hand-off cascade runs the
            // test re-runs every step (the cascade is what moves lines into view).
            bool gate = CascadeDeferrable(scene, out ScrollState sc, out double offset) && !suppress;
            var hidden = _dofHidden;
            for (int i = 0; i < cur.Length; i++)
            {
                float target = DofTarget(i, active, suppress);
                float c = DofRamp.Step(cur[i], target, dt, out bool landed);
                if (!landed) moving = true;
                cur[i] = c;
                var h = (uint)i < (uint)_dofNodes.Length ? _dofNodes[i] : NodeHandle.Null;
                if (h.IsNull || !scene.IsLive(h)) continue;
                bool wasHidden = i < hidden.Length && hidden[i];
                float shown = Offscreen.ShownSigma(c, gate, !gate || c <= 0f || CascadeRowMayShow(scene, i, i < _casComp.Length ? _casComp[i] : 0f, in sc, offset));
                bool hide = shown != c;
                if (i < hidden.Length) hidden[i] = hide;
                ref NodePaint p = ref scene.Paint(h);
                if (!DofRamp.ShouldWrite(p.BlurSigma, shown, Offscreen.ExactSigmaWrite(landed, hide, wasHidden))) continue;
                p.BlurSigma = shown;
                scene.Mark(h, NodeFlags.PaintDirty);
            }
            _dofRampPending = moving || _cascadePending;
        }

        // ── 2.8 the staggered hand-off cascade ──────────────────────────────────────────────────────────────────────

        void ArmCascade(SceneStore scene, float delta, int newActive)
        {
            if (_casComp.Length == 0 || delta == 0f) return;
            // Reduced motion read ONCE as a value: the cascade still runs (the lines must end where the latch put them),
            // with every stagger at 0 — one rigid, critically damped translate.
            bool pending = Cascade.Arm(_casComp, _casVel, _casDelay, _casRate, _casWrite, delta, newActive, Design.Reduced);
            _cascadePendingAfterFlush = pending;
            FlushCascadeWrites(scene);
            SetCascadePending(pending);
        }

        void DriveCascade(SceneStore scene)
        {
            long qpc = FrameTime.NowQpc;
            if (_casQpc == qpc) return;   // a second step inside one frame has nothing to integrate
            float dtMs = _casQpc == 0L
                ? DofRamp.SeedDtMs
                : Math.Clamp((float)((qpc - _casQpc) * 1000.0 / Stopwatch.Frequency), 0f, Cascade.DtMaxMs);
            _casQpc = qpc;
            if (!_cascadePending || _casComp.Length == 0) return;
            bool moving = Cascade.Step(_casComp, _casVel, _casDelay, _casRate, _casWrite, dtMs);
            _cascadePendingAfterFlush = moving;
            FlushCascadeWrites(scene);
            SetCascadePending(moving);
        }

        /// <summary>Push this step's writes to the scene. An in-flight write to a row that cannot show a pixel anywhere on its
        /// remaining flight is DEFERRED (the row is marked stale), never dropped: it is written exactly on the step it could
        /// show, every landing is written, and the step the cascade comes to rest writes every row still stale. Moving such a
        /// row is exact dead work — its re-record, the re-raster of the tiles holding it and their inline blurs, every frame
        /// of the hand-off, for pixels nobody sees.</summary>
        void FlushCascadeWrites(SceneStore scene)
        {
            var comp = _casComp;
            var outWrite = _casOut;
            bool mayDefer = CascadeDeferrable(scene, out ScrollState sc, out double offset) && _cascadePendingAfterFlush;
            var rows = new RowSweep(this, scene, sc, offset);
            if (Offscreen.Flush(_casWrite, comp, _casStale, mayDefer, ref rows, outWrite) == 0) return;
            for (int i = 0; i < outWrite.Length; i++)
                if (outWrite[i] != Offscreen.FlushNone) WriteCascade(scene, i, comp[i], outWrite[i] == Offscreen.FlushExact);
        }

        /// <summary><see cref="CascadeRowMayShow"/> as <see cref="Offscreen.Flush{T}"/> asks for it.</summary>
        readonly struct RowSweep(ViewCore owner, SceneStore scene, ScrollState sc, double offset) : Offscreen.IRowSweep
        {
            public bool MayShow(int index, float comp) => owner.CascadeRowMayShow(scene, index, comp, in sc, offset);
        }

        /// <summary>May an in-flight write be deferred this step? Only while the viewport is still: the visibility test reads
        /// the latched offset, and a viewport that a user drag, a fling or a programmatic glide moves could bring a deferred
        /// row into view before the next step writes it.</summary>
        bool CascadeDeferrable(SceneStore scene, out ScrollState sc, out double offset)
        {
            sc = default;
            offset = 0;
            var viewport = _viewportNode;
            if (viewport.IsNull || !scene.IsLive(viewport) || !scene.HasScroll(viewport)) return false;
            if (_scroll.Motion.Peek().IsMoving) return false;
            sc = scene.ScrollRef(viewport);
            if (sc.ViewportH <= 0.5f || sc.ContentNode.IsNull || !scene.IsLive(sc.ContentNode)) return false;
            offset = _scroll.Offset.Peek();
            return true;
        }

        /// <summary>Could any pixel of row <paramref name="index"/> show while its translate travels from
        /// <paramref name="comp"/> to rest (<see cref="Offscreen.RowMayShow"/>)? Unknown geometry answers true (write).</summary>
        bool CascadeRowMayShow(SceneStore scene, int index, float comp, in ScrollState sc, double offset)
        {
            var h = (uint)index < (uint)_dofNodes.Length ? _dofNodes[index] : NodeHandle.Null;
            if (h.IsNull || !scene.IsLive(h)) return true;
            // the row's REST top relative to the realized window: its layout offsets up to the content root, without its own
            // translate (a virtual list arranges its rows relative to WindowOrigin; the content translate is WindowOrigin − Offset)
            float y = 0f;
            var n = h;
            for (int guard = 0; n != sc.ContentNode; guard++)
            {
                if (n.IsNull || guard > 64) return true;
                y += scene.Bounds(n).Y + (n == h ? 0f : scene.Paint(n).LocalTransform.Dy);
                var parent = scene.Parent(n);
                if (!parent.IsNull) y += scene.Paint(parent).ChildShiftY;
                n = parent;
            }
            float reach = Offscreen.Reach(DofDeclaredFor(index), Wipe.GlowSigma(0f, 1f, Large, _haloScale));
            return Offscreen.RowMayShow(Offscreen.RestTop(y, sc.WindowOrigin, offset), scene.Bounds(h).H, comp, reach, sc.ViewportH);
        }

        /// <summary>The ONE place a line's compensating translate reaches the scene — on <c>dofContent</c>, which declares
        /// no transform and owns no animation channel, marked TransformDirty ONLY.</summary>
        void WriteCascade(SceneStore scene, int index, float comp, bool landed)
        {
            var h = (uint)index < (uint)_dofNodes.Length ? _dofNodes[index] : NodeHandle.Null;
            if (h.IsNull || !scene.IsLive(h)) return;
            ref NodePaint p = ref scene.Paint(h);
            float currentDy = p.LocalTransform.Dy;
            if (landed ? MathF.Abs(currentDy - comp) < 0.0005f : !Cascade.ShouldWrite(Cascade.WriteMoving, comp, currentDy)) return;
            p.LocalTransform = comp == 0f ? Affine2D.Identity : Affine2D.Translation(0f, comp);
            scene.Mark(h, NodeFlags.TransformDirty);
        }

        void SetCascadePending(bool pending)
        {
            _cascadePending = pending;
            _cascadeRunning.Value = pending;
        }

        void ZeroCascade(SceneStore? scene)
        {
            var comp = _casComp;
            SetCascadePending(false);
            var stale = _casStale;
            for (int i = 0; i < comp.Length; i++)
            {
                bool wasStale = i < stale.Length && stale[i];
                if ((comp[i] != 0f || wasStale) && scene is not null) WriteCascade(scene, i, 0f, landed: true);
                comp[i] = 0f; _casVel[i] = 0f; _casDelay[i] = 0f;
                if (wasStale) stale[i] = false;
            }
        }

        // ── 2.9 motion demand ───────────────────────────────────────────────────────────────────────────────────────

        /// <summary>Force the surface back to per-frame motion from OUTSIDE a step (a document landing, a snap reset, a
        /// tap-seek, a σ suppression edge) — work the demand test would only discover on a frame no longer produced.</summary>
        void WakeMotion()
        {
            ClearMotionWake();
            _motionLive.Value = true;
        }

        void ArmMotionWake(long wakeAtMs, long nowMs)
        {
            if (wakeAtMs >= MotionDemand.None) { ClearMotionWake(); return; }
            if (_wakeArm.Arm(wakeAtMs, nowMs, _clock.ContentRate) is { } wake) _motionWake.Value = wake;
        }

        void ClearMotionWake()
        {
            if (_wakeArm.Clear() is { } wake) _motionWake.Value = wake;
        }

        /// <summary>No document, an untimed one, or sync suppressed by a video: no media deadline to re-arm from. Nothing
        /// polls for the end of those states (a 4 Hz timer used to, for nothing but the video flag): a document landing,
        /// a clear or an ownership flip already <see cref="WakeMotion"/>, and the Ticker's edge effect re-steps on a
        /// transport, position or <see cref="Playback.VideoActive"/> edge.</summary>
        void QuiesceUnresolved()
        {
            _motionLive.Value = false;
            ClearMotionWake();
        }

        // ── 2.10 the follow ─────────────────────────────────────────────────────────────────────────────────────────

        void SetFollowMode(FollowMode next, SceneStore? scene)
        {
            var change = M.SetFollowMode(next);
            if (!change.Changed) return;
            // Leaving Following retires the cascade (it would fight the user's scroll / the resync glide), the dots and
            // their reserved band — at the detach EDGE, so the exits animate.
            if (change.LeftFollowing) { ZeroCascade(scene); HideInterludeDots(); SetInterludeReserve(-1); }
            if (change.SuppressionFlipped) ApplyDofSuppression(scene);
        }

        void ResetFollowState(SceneStore? scene)
        {
            M.ClearCountdown();
            ZeroCascade(scene);
            SetFollowMode(FollowMode.Following, scene);
        }

        void OnScrollActivity(bool userScrollActive, long nowMs)
        {
            switch (M.OnScrollActivity(userScrollActive, nowMs))
            {
                case ScrollEdge.Detach:
                    ZeroCascade(Context.Scene);
                    SetFollowMode(FollowMode.DetachedActive, Context.Scene);
                    break;
                case ScrollEdge.Idle:
                    SetFollowMode(FollowMode.DetachedIdle, Context.Scene);
                    break;
            }
        }

        void TickFollowState(SceneStore scene, long nowMs)
        {
            switch (M.TickFollow(nowMs))
            {
                case FollowTick.BeginResync: BeginResync(scene); break;
                case FollowTick.DriveResync: DriveResync(scene); break;
            }
        }

        void BeginResync(SceneStore? scene)
        {
            M.ClearCountdown();
            SetFollowMode(FollowMode.Resyncing, scene);
            if (scene is not null) DriveResync(scene);
        }

        void DriveResync(SceneStore scene)
        {
            int active = _activeLine.Peek();
            if (active < 0 || ScrollActiveIntoView(scene, active, FollowIntent.Resync) == FollowArm.AtTarget)
            {
                M.ClearCountdown();
                SetFollowMode(FollowMode.Following, scene);   // the ladder returns only once the glide has landed
            }
        }

        /// <summary>A lyric row was clicked: <see cref="LyricsModel.SeekToLine"/> (back to live, commit the seek, re-anchor
        /// the clock); the scene half — the hard latch, the retired cascade, the woken motion — is
        /// <see cref="ILyricsSceneSink.SeekLanded"/>.</summary>
        internal void SeekToLine(int index) => M.Verbs.SeekToLine(index);

        void ILyricsSceneSink.ResetFollow() => ResetFollowState(Context.Scene);

        void ILyricsSceneSink.SeekLanded()
        {
            _scrollSnapped = false;
            ZeroCascade(Context.Scene);
            WakeMotion();
        }

        void ILyricsSceneSink.ResyncRequested() => BeginResync(Context.Scene);

        internal void ResetScrollSnap()
        {
            _scrollSnapped = false;
            ZeroCascade(Context.Scene);
            WakeMotion();
            ProbeActive = this;
        }

        FollowArm ScrollActiveIntoView(SceneStore scene, int active, FollowIntent intent)
        {
            var viewport = _viewportNode;
            var layout = _layout;
            if (layout is null || viewport.IsNull || !scene.IsLive(viewport) || !scene.HasScroll(viewport))
                return FollowArm.Unavailable;
            ref ScrollState sc = ref scene.ScrollRef(viewport);
            if (sc.ViewportH <= 0.5f || sc.ContentH <= 0.5f) return FollowArm.Unavailable;
            var motion = _scroll.Motion.Peek();

            if (intent == FollowIntent.Normal)
            {
                if (Follow_.Peek() != FollowMode.Following) return FollowArm.Unavailable;
                if (motion.UserDriven) { OnScrollActivity(true, FrameTime.NowMs); return FollowArm.Unavailable; }
            }
            // A geometry re-latch moves only a follow that has landed and holds still: a first landing is the step's, a user's scroll or
            // the resync glide own the viewport while they run.
            else if (intent == FollowIntent.Geometry
                && (!_scrollSnapped || Follow_.Peek() != FollowMode.Following || motion.UserDriven
                    || (motion.Kind == FluentGpu.Scroll.Motion.MotionKind.Programmatic && motion.IsMoving)))
                return FollowArm.Unavailable;

            // This target runs outside layout: feed the newest published viewport first.
            layout.FeedViewport(sc.ViewportH);
            RectF item = layout.ItemRect(active, sc.ViewportW);
            float target = Follow.Target(item.Y, item.H, ReserveOf(active), sc.ViewportH, sc.ContentH, Band);

            if (!_scrollSnapped && intent == FollowIntent.Normal)
            {
                // FIRST LANDING for this document / seek: a hard jump with the cascade at rest (nothing was seen to
                // travel from).
                _scrollSnapped = true;
                LatchViewport(target);
                return FollowArm.AtTarget;
            }
            if (intent == FollowIntent.Resync) _scrollSnapped = true;

            if (intent != FollowIntent.Resync)
            {
                // The hand-off: ONE instant latch + the per-line compensating cascade. A geometry re-latch is the latch alone: the
                // rows did not change line, the box changed under them.
                float delta = target - (float)_scroll.Offset.Peek();
                if (MathF.Abs(delta) <= Follow.LatchEpsDip) return FollowArm.AtTarget;
                LatchHandOff(target);
                if (intent == FollowIntent.Normal) ArmCascade(scene, delta, active);
                return FollowArm.AtTarget;
            }

            // Resync: a Follow move flies the viewport back — the engine's velocity-continuous glide that yields to the
            // user (a grab mid-flight wins; the next resync re-posts). Wakes a frame, never re-renders.
            bool alreadyProgrammatic = motion.Kind == FluentGpu.Scroll.Motion.MotionKind.Programmatic && motion.IsMoving;
            if (!alreadyProgrammatic) _followProgrammaticTargetY = null;
            if (alreadyProgrammatic && _followProgrammaticTargetY is { } lastTarget && MathF.Abs(lastTarget - target) <= Follow.LatchEpsDip)
                return FollowArm.Armed;
            if (!alreadyProgrammatic && MathF.Abs((float)_scroll.Offset.Peek() - target) <= Follow.LatchEpsDip)
                return FollowArm.AtTarget;
            _followProgrammaticTargetY = target;
            _scroll.ScrollTo(target, ScrollMove.Follow);
            return FollowArm.Armed;
        }

        /// <summary>The INSTANT latch. Wakes a frame WITHOUT re-rendering — a re-render here rebuilds the virtual list and
        /// re-seeds every line's springs (the "all lines flash active" bug).</summary>
        void LatchViewport(float target)
        {
            _followProgrammaticTargetY = null;
            _scroll.ScrollTo(target, ScrollMove.Immediate);
        }

        /// <summary>The hand-off latch, FENCED to this frame's publication. The rows' compensating translates (ArmCascade) reach the
        /// render thread only with this frame's scene, but a plan write wakes the render poser at once: an Immediate ScrollTo was
        /// posed over the PREVIOUS picture (no compensation) whenever the poser ticked before this frame published, so the whole
        /// column showed one frame at its destination, then snapped back and eased (owner video 2026-10-26). ShiftFrame moves the
        /// resting plan to the same target, and the poser keeps posing a picture published before the shift in its own frame
        /// (ScrollPoser's frame rule): the jump and its compensation reach the glass on one present. A plan still in flight (a
        /// resync glide) or an unbound handle keeps the plain latch (a shift would carry the glide on); the extent step re-asserts
        /// the bounds the shift moved.</summary>
        void LatchHandOff(float target)
        {
            double at = _scroll.OffsetNow;
            if (!_scroll.IsBound || Math.Abs(_scroll.Plan.Dest - at) > Follow.LatchEpsDip) { LatchViewport(target); return; }
            _followProgrammaticTargetY = null;
            _scroll.ShiftFrame(target - at);
        }

        // ── 2.11 the interlude lane ─────────────────────────────────────────────────────────────────────────────────

        float ReserveOf(int index) => M.ReserveOf(index);

        /// <summary>Arm/release the anchor's reserved band through the SAME per-line emphasis signal (bit 3), so exactly
        /// the one or two affected rows re-render.</summary>
        void SetInterludeReserve(int line)
        {
            if (!M.SetReserve(line, out int prev)) return;
            var em = _lineEmphasis;
            int active = _activeLine.Peek();
            if ((uint)prev < (uint)em.Length) em[prev].Value = Emphasis.Pack(prev, active, line);
            if ((uint)line < (uint)em.Length) em[line].Value = Emphasis.Pack(line, active, line);
            // The height reaches the extent table on the NEXT arrange: re-arrange, and keep the follow live for a few
            // frames so an ordinary latch + cascade absorbs it as motion.
            if (Context.Scene is { } sc && !_viewportNode.IsNull && sc.IsLive(_viewportNode))
                sc.Mark(_viewportNode, NodeFlags.LayoutDirty | NodeFlags.VirtualRangeDirty);
        }

        void HideInterludeDots()
        {
            _dotsShown.Value = false;
            _dotsRowNode = NodeHandle.Null;
        }

        void DriveInterludeDots(SceneStore scene, long nowMs, long gapStart, long gapEnd)
        {
            float progress = Interlude.Progress(nowMs, gapStart, gapEnd);
            float pulse = Interlude.Pulse(nowMs, gapStart, Design.Reduced);
            var alpha = _dotAlpha;
            for (int k = 0; k < alpha.Length; k++)
            {
                float a = Interlude.DotAlpha(k, progress, pulse);
                if (MathF.Abs(alpha[k].Peek() - a) >= Wipe.DotAlphaEps) alpha[k].Value = a;
            }

            float extraLift = 0f;
            int anchor = _activeLine.Peek();
            if (_layout is { } lay && anchor >= 0 && !_viewportNode.IsNull && scene.IsLive(_viewportNode) && scene.HasScroll(_viewportNode))
            {
                ref ScrollState sc = ref scene.ScrollRef(_viewportNode);
                float rowH = lay.ItemRect(anchor, sc.ViewportW).H - ReserveOf(anchor);
                extraLift = Interlude.ExtraLift(rowH, Large);
            }

            var h = _dotsRowNode;
            if (h.IsNull || !scene.IsLive(h)) return;
            ref NodePaint paint = ref scene.Paint(h);
            float scale = Interlude.BreathScale(pulse);
            float dy = -extraLift;
            // Both channels live in ONE matrix, so the gate compares both.
            if (MathF.Abs(paint.LocalTransform.M11 - scale) < Interlude.ScaleEps && MathF.Abs(paint.LocalTransform.Dy - dy) < Interlude.LiftEps) return;
            paint.LocalTransform = scale >= 1f && dy == 0f ? Affine2D.Identity : new Affine2D(scale, 0f, 0f, scale, 0f, dy);
            scene.Mark(h, NodeFlags.TransformDirty | NodeFlags.PaintDirty);
        }

        // ── 2.12 THE FRAME DRIVER ───────────────────────────────────────────────────────────────────────────────────
        // clock → active/voice → interlude → follow → dots → emphasis → σ ramp → cascade → glow → demand → wipe

        internal void OnFrame(bool forceVisual = false, long probeNowMs = long.MinValue)
        {
            var doc = _doc;
            if (doc is null || doc.Lines.Count == 0 || !IsTimed(doc)) { QuiesceUnresolved(); return; }
            // A video is a different edit of the song: suppress sync at the ONE driver, so the whole timed apparatus
            // stops together. Peek — this is a frame callback; the content's own read subscribes.
            if (SyncGate.SyncSuppressed(Playback.VideoActive.Peek(), IsPodcast))
            {
                M.RetireLines();
                M.PublishState(LyricsState.Unsynced);
                ResetFollowState(Context.Scene);
                QuiesceUnresolved();
                return;
            }

            // RE-ARM SEED: after a quiescent gap the integrators take their first-step seed instead of spending the gap.
            if (!_motionLive.Peek() && !ProbeSyncMode) { _dofRampMs = 0L; _casQpc = 0L; }

            long wallMs = FrameTime.NowMs;
            if (!OwnsPlayback && probeNowMs == long.MinValue)
            {
                if (_activeLine.Peek() != -1) { _activeLine.Value = -1; PushEmphasis(); }
                _voiceLine.Value = -1;
                for (int i = 0; i < _glowAlpha.Length; i++) _glowAlpha[i].Value = 0f;
                _glowInLine = -1; _glowOutLine = -1;
                _dofRampPending = true;
                if (Context.Scene is { } browseScene) DriveDofRamp(browseScene, wallMs);
                HideInterludeDots();
                ResetFollowState(Context.Scene);
                _scrollSnapped = false;
                QuiesceUnresolved(); return;
            }
            // The media time of this frame (the host's sample fed to the clock, queried at the frame's present time).
            long nowMs = M.ReadMediaTime(probeNowMs, out bool playing, out bool clockJumped);
            if (clockJumped) OnClockJump();
            M.NoteClock(playing, wallMs);

            // Eye leads voice (emphasis + follow on the LEAD-shifted clock, wipe + glow on TRUE time): the model resolves the
            // frame — active, voice, the interlude gap — and writes the lines and the time.
            var frame = M.Step(doc, nowMs);
            int active = frame.Active, voiceLine = frame.Voice, prevVoiceLine = frame.PreviousVoice;
            long gapStart = frame.GapStart, gapEnd = frame.GapEnd;
            bool activeChanged = frame.ActiveChanged, voiceChanged = frame.VoiceChanged;
            M.PublishState(LyricsState.Synced);
            // The HELD upgrade lands inside the hand-off, and the step returns (the rows are about to be rebuilt).
            if (activeChanged && _pendingUpgrade is { } upgrade)
            {
                ApplyUpgrade(upgrade, nowMs);
                return;
            }

            // A user scroll defers the GLOW only; the readable wipe and the core lane are never deferred. The engine
            // exposes user-driven motion per handle and window-wide (FrameStats.ScrollActive = AppHost.AnyUserScrollMoving,
            // mirrored as Shell.ScrollActive) — there is no "main page viewport" identity, so any user scroll counts.
            bool deferHeavy = Shell.ScrollActive;
            bool runGlow = !deferHeavy || activeChanged || voiceChanged || forceVisual;

            var scene = Context.Scene;
            if (scene is null) { QuiesceUnresolved(); return; }
            TickFollowState(scene, wallMs);

            // ── core lane ──
            bool dotsUp = M.DotsUp(gapStart, gapEnd, nowMs);
            // The band's edges, release-then-arm, before the follow runs (an arm and its first latch share a frame).
            if (M.ShouldReleaseReserve(activeChanged, active)) SetInterludeReserve(-1);
            if (M.ShouldArmReserve(dotsUp, active)) SetInterludeReserve(active);
            bool reserveRelatch = M.TakeRelatchFrame();
            if (active >= 0 && (uint)active < (uint)doc.Lines.Count && (!_scrollSnapped || activeChanged || reserveRelatch || forceVisual))
                ScrollActiveIntoView(scene, active, FollowIntent.Normal);
            if (dotsUp)
            {
                _dotsShown.Value = true;
                DriveInterludeDots(scene, nowMs, gapStart, gapEnd);
            }
            else if (_dotsShown.Peek()) HideInterludeDots();
            if (activeChanged) { PushEmphasis(); _dofRampPending = true; }
            DriveDofRamp(scene, wallMs);   // after PushEmphasis: the re-rendering rows read a σ model at the new line
            DriveCascade(scene);           // after the follow: an arm and its first integration step share one frame

            // ── visual lane ──
            if (runGlow)
            {
                if (voiceChanged) BeginGlowFades(scene, prevVoiceLine, voiceLine, wallMs);
                DriveGlowFades(scene, wallMs);
                if ((uint)voiceLine < (uint)doc.Lines.Count)
                {
                    var line = doc.Lines[voiceLine];
                    SetGlowAlpha(voiceLine, Glow.VoiceAlpha(line, line.StartMs, SungOutMs(doc, voiceLine), nowMs));
                    if (_glowInLine == voiceLine) _glowInLine = -1;
                }
            }

            // ── the render-thread wipe: while playing, a word-synced voice line's split is posed by the render thread from
            //    keyframes seeded once (below), so the voice lane needs UI frames only while its HALO moves (a held
            //    syllable's ramp or melt). Sync-probe mode and a paused clock keep the UI-written split.
            var anim = Context.Anim;
            Line? voice = (uint)voiceLine < (uint)doc.Lines.Count ? doc.Lines[voiceLine] : null;
            bool renderWipe = playing && !ProbeSyncMode && anim is { RenderOwnsCompositor: true }
                && voice is { IsWordByWord: true, Syllables.Count: > 0 };
            long voiceEnd = voice is null ? 0 : SungOutMs(doc, voiceLine);

            // ── motion demand: this step's OUTCOME, published after every lane ran ──
            // Does the voice line have per-frame OUTPUT right now? Under the render-thread wipe only its HALO can (a held
            // syllable's ramp or melt: Wipe.GlowMoving). Otherwise MotionDemand.VoiceMoves (F237): a word-synced line always
            // does, a line-synced line only during its glow fade-in and melt-out — on its flat plateau it is the voice but
            // moves nothing, so the surface arms a wake at the melt-out instead of holding the stepper. While a user scroll
            // defers the glow (`!runGlow`) the alpha was NOT written this step, so the voice counts as moving until a step
            // writes it.
            bool voiceMoving = voiceLine >= 0 && (!runGlow
                || (renderWipe ? Wipe.GlowMoving(voice!, nowMs, voiceEnd) : MotionDemand.VoiceMoves(voice!, voiceEnd, nowMs)));
            long nextEvent = MotionDemand.NextEventMs(doc.Lines, active, nowMs, LeadMs);
            if (renderWipe) nextEvent = Math.Min(nextEvent, Wipe.NextGlowEdgeMs(voice!, nowMs, voiceEnd));
            if (voiceLine >= 0) nextEvent = Math.Min(nextEvent, MotionDemand.VoicePlateauEndMs(voice!, voiceEnd));
            var demand = MotionDemand.Evaluate(new MotionLanes(
                Playing: playing,
                VoiceActive: voiceMoving,
                DotsActive: dotsUp,
                GlowFadeActive: _glowOutLine >= 0,
                DofRampPending: _dofRampPending,
                CascadePending: _cascadePending,
                // An owed first landing counts only while there is a line to land on (an intro is not motion).
                FollowUnsettled: (!_scrollSnapped && active >= 0) || _reserveRelatchFrames > 0,
                Following: Follow_.Peek() == FollowMode.Following,
                NowMs: nowMs,
                NextEventMs: nextEvent));
            _motionLive.Value = demand.NeedsTicks;
            if (demand.NeedsTicks) ClearMotionWake();
            else ArmMotionWake(demand.WakeAtMs, nowMs);

            // ── the karaoke wipe on the VOICE line (line-synced rows carry no wipe, so this no-ops for them) ──
            if ((uint)voiceLine >= (uint)_lineNodes.Length) return;
            var mainNode = _lineNodes[voiceLine];
            var glowNode = (uint)voiceLine < (uint)_glowNodes.Length ? _glowNodes[voiceLine] : NodeHandle.Null;
            if (mainNode.IsNull || !scene.IsLive(mainNode) || !scene.TryGetGlyphWipe(mainNode, out var mw)) return;

            if (renderWipe)
            {
                double rate = _clock.ContentRate > 0 ? _clock.ContentRate : 1.0;
                RunLengthOf(voiceLine);   // a compare while the row's layout holds; a re-laid row (a tier's type, a wrap) re-measures and re-seeds
                if (voiceLine != _wipeRowLine || _wipeReseed || rate != _wipeRowRate || mainNode != _wipeRowMain)
                    SeedWipeRows(anim!, scene, voice!, voiceLine, nowMs, rate, mainNode, glowNode);
                MaintainGlowSigma(scene, voiceLine, glowNode, runGlow);
                return;
            }
            if (_wipeRowLine >= 0) CancelWipeRows(anim);   // the UI owns the split again (paused, probe)

            float split = Wipe.SplitWithLead(doc.Lines[voiceLine], nowMs, WordBoundsOf(voiceLine), lead: !IsPodcast);
            // Pixel-quantise the boundary (skip-submit elides sub-pixel ticks); the settled endpoints stay EXACT.
            float runW = scene.AbsoluteRect(mainNode).W;
            if (runW > 1f && split > 0f && split < 1f) split = MathF.Round(split * runW) / runW;
            // A seed resolved before the viewport had geometry self-heals into the same write.
            float softness = SoftnessOfLine(voiceLine);

            if (!Wipe.SplitSettled(split, mw.Split)
                && (MathF.Abs(split - mw.Split) > Wipe.SplitEps || MathF.Abs(softness - mw.Softness) > Wipe.SoftnessEps))
            {
                scene.SetGlyphWipe(mainNode, mw with { Split = split, Softness = softness });
                scene.Mark(mainNode, NodeFlags.PaintDirty);
            }

            if (runGlow && !glowNode.IsNull && scene.IsLive(glowNode) && scene.TryGetGlyphWipe(glowNode, out var gw))
            {
                // The halo tracks the main layer's geometry EXACTLY, with the same settled write-stop.
                bool glowDirty = !Wipe.SplitSettled(split, gw.Split)
                    && (MathF.Abs(split - gw.Split) > Wipe.SplitEps || MathF.Abs(softness - gw.Softness) > Wipe.SoftnessEps);
                if (glowDirty) scene.SetGlyphWipe(glowNode, gw with { Split = split, Softness = softness });
                // NEVER NEST: while the row's own DoF σ is up, the halo does not paint (a nested blur is a second offscreen blur pass).
                float sigma = Wipe.GlowSigma(DofDeclaredFor(voiceLine), GlowAlphaOf(voiceLine), Large, _haloScale);
                ref var gp = ref scene.Paint(glowNode);
                if (MathF.Abs(gp.BlurSigma - sigma) > 0.01f) { gp.BlurSigma = sigma; glowDirty = true; }
                if (glowDirty) scene.Mark(glowNode, NodeFlags.PaintDirty);
            }
        }

        /// <summary>Seed the render-thread wipe for the voice line: the exact split function from now to where it settles
        /// (Wipe.SplitKeyframes), timed at the content rate, on the main glyphs and their halo. Seeded once per line and
        /// again after a clock jump or a rate change; between, the UI writes nothing. A line already settled gets its final
        /// split written instead.</summary>
        void SeedWipeRows(AnimEngine anim, SceneStore scene, Line line, int voiceLine, long nowMs, double rate, NodeHandle main, NodeHandle glow)
        {
            if (_wipeRowLine >= 0 && (_wipeRowMain != main || _wipeRowLine != voiceLine)) CancelWipeRows(anim);
            _wipeReseed = false;
            var keys = Wipe.SplitKeyframes(line, nowMs, lead: !IsPodcast, WordBoundsOf(voiceLine), out long endMs);
            float softness = SoftnessOfLine(voiceLine);
            if (keys is null)
            {
                // settled: the split is 1 (or the line has no syllables) — write it once, as the UI path would
                if (scene.TryGetGlyphWipe(main, out var mw) && (mw.Split != 1f || MathF.Abs(softness - mw.Softness) > Wipe.SoftnessEps))
                {
                    scene.SetGlyphWipe(main, mw with { Split = 1f, Softness = softness });
                    scene.Mark(main, NodeFlags.PaintDirty);
                }
                return;
            }
            float durationMs = (float)((endMs - nowMs) / rate);
            // The rows start from the value at `now`: write it as the authored split too, so a row the render thread has
            // not posed yet (its first frame) shows the same pixels.
            if (scene.TryGetGlyphWipe(main, out var m0))
            {
                scene.SetGlyphWipe(main, m0 with { Split = keys[0].Value, Softness = softness });
                scene.Mark(main, NodeFlags.PaintDirty);
            }
            anim.Keyframes(main, AnimChannel.GlyphWipeSplit, keys, durationMs);
            bool halo = !glow.IsNull && scene.IsLive(glow) && scene.TryGetGlyphWipe(glow, out _);
            if (halo)
            {
                scene.TryGetGlyphWipe(glow, out var g0);
                scene.SetGlyphWipe(glow, g0 with { Split = keys[0].Value, Softness = softness });
                scene.Mark(glow, NodeFlags.PaintDirty);
                anim.Keyframes(glow, AnimChannel.GlyphWipeSplit, keys, durationMs);
            }
            _wipeRowLine = voiceLine;
            _wipeRowMain = main;
            _wipeRowGlow = halo ? glow : NodeHandle.Null;
            _wipeRowRate = rate;
        }

        /// <summary>Hand the split back to the UI (paused, sync-probe, a re-seed onto other nodes). The UI path rewrites it
        /// from the clock on this same step, so the cancelled row's last posed value is never what stays on screen.</summary>
        void CancelWipeRows(AnimEngine? anim)
        {
            if (anim is not null)
            {
                if (!_wipeRowMain.IsNull) anim.Cancel(_wipeRowMain, AnimChannel.GlyphWipeSplit);
                if (!_wipeRowGlow.IsNull) anim.Cancel(_wipeRowGlow, AnimChannel.GlyphWipeSplit);
            }
            _wipeRowLine = -1;
            _wipeRowMain = _wipeRowGlow = NodeHandle.Null;
        }

        /// <summary>The halo's σ under the never-nest rule — the part of the UI wipe write the render-thread wipe keeps.</summary>
        void MaintainGlowSigma(SceneStore scene, int voiceLine, NodeHandle glow, bool runGlow)
        {
            if (!runGlow || glow.IsNull || !scene.IsLive(glow)) return;
            float sigma = Wipe.GlowSigma(DofDeclaredFor(voiceLine), GlowAlphaOf(voiceLine), Large, _haloScale);
            ref var gp = ref scene.Paint(glow);
            if (MathF.Abs(gp.BlurSigma - sigma) > 0.01f)
            {
                gp.BlurSigma = sigma;
                scene.Mark(glow, NodeFlags.PaintDirty);
            }
        }

        /// <summary>A snap (first sample, a real seek / transfer / track change): the next follow is an instant latch,
        /// and any in-flight cascade was measured against geometry the jump invalidates.</summary>
        void OnClockJump()
        {
            _wipeReseed = true;   // the render-thread wipe was timed on the old clock
            _scrollSnapped = false;
            ZeroCascade(Context.Scene);
        }

        // ── 2.13 the halo cross-fade ────────────────────────────────────────────────────────────────────────────────

        /// <summary>Arm the voice hand-off. Each fade starts from the LIVE alpha; a THIRD in-flight out-fade is finished
        /// instantly — at most TWO halos ever animate (a general fade pool would put a blurred layer on
        /// every recently-sung row).</summary>
        void BeginGlowFades(SceneStore scene, int prev, int next, long nowMs)
        {
            if (_glowOutLine >= 0 && _glowOutLine != prev && _glowOutLine != next) FinishGlowOut(scene, _glowOutLine);
            _glowOutLine = prev;
            _glowOutStartMs = nowMs;
            _glowOutFrom = GlowAlphaOf(prev);
            _glowInLine = next;
        }

        void DriveGlowFades(SceneStore scene, long nowMs)
        {
            if (_glowOutLine < 0) return;
            float a = Glow.FadeOut(_glowOutFrom, nowMs - _glowOutStartMs);
            if (a <= 0f) { FinishGlowOut(scene, _glowOutLine); _glowOutLine = -1; }
            else SetGlowAlpha(_glowOutLine, a);
        }

        internal float GlowAlphaOf(int line) => (uint)line < (uint)_glowAlpha.Length ? _glowAlpha[line].Peek() : 0f;

        void SetGlowAlpha(int line, float a)
        {
            if ((uint)line < (uint)_glowAlpha.Length) _glowAlpha[line].Value = a;
        }

        void FinishGlowOut(SceneStore scene, int line)
        {
            SetGlowAlpha(line, 0f);
            // A word-by-word halo σ is paint-driven: return it to rest once invisible so the layer costs nothing.
            if (_doc is { } d && (uint)line < (uint)d.Lines.Count && d.Lines[line].IsWordByWord && (uint)line < (uint)_glowNodes.Length)
            {
                var g = _glowNodes[line];
                if (g.IsNull || !scene.IsLive(g)) return;
                ref var gp = ref scene.Paint(g);
                if (gp.BlurSigma != 0f) { gp.BlurSigma = 0f; scene.Mark(g, NodeFlags.PaintDirty); }
            }
        }
    }

    // ══ 3. THE MEASURED LAYOUT ═══════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The lyrics list's variable-height layout: every row is CONTENT-FIT (a one-line lyric short, a two-line
    /// lyric tall — no dead space, nothing clipped), over the engine's estimate-then-correct seam, plus a top/bottom
    /// focal pad so the FIRST and LAST lines can still reach the band. Stateful and allocation-free.</summary>
    internal sealed class MeasuredLayout : IMeasuredVirtualLayout, IViewportVirtualLayout
    {
        public readonly float Estimate;
        public readonly float Band;
        /// <summary>Called from the layout solve when the viewport this layout is arranged in changes size (the follow re-latches after it).</summary>
        public Action? ViewportMoved;
        float _viewport, _cross;
        ExtentTable? _table;

        public MeasuredLayout(float estimate, float band)
        {
            Estimate = MathF.Max(1f, estimate);
            Band = Math.Clamp(band, 0.05f, 0.95f);
        }

        ExtentTable Ensure(int n)
        {
            if (_table is null) _table = new ExtentTable(n, Estimate);
            else if (_table.Count != n) _table.Reset(n, Estimate);
            return _table;
        }

        // The band centres a row's MIDDLE; Estimate·0.5 is the half-height correction (the active row is always measured).
        float TopPad => _viewport <= 0f ? 0f : MathF.Max(0f, _viewport * Band - Estimate * 0.5f);
        float BottomPad => _viewport <= 0f ? 0f : MathF.Max(0f, _viewport * (1f - Band) - Estimate * 0.5f);

        public void SetViewport(float mainExtent, float crossSize)
        {
            float main = MathF.Max(0f, mainExtent);
            if (main == _viewport && crossSize == _cross) return;
            _viewport = main;
            _cross = crossSize;
            ViewportMoved?.Invoke();
        }

        /// <summary>The follow's own feed of the published viewport height (its target runs outside layout): no re-latch is asked.</summary>
        public void FeedViewport(float mainExtent) => _viewport = MathF.Max(0f, mainExtent);

        public float ContentExtent(int itemCount, float crossSize)
            => itemCount <= 0 ? 0f : TopPad + (float)Ensure(itemCount).Total + BottomPad;

        public void Window(int itemCount, float crossSize, float viewportExtent, float scrollOffset, int overscan, out int first, out int last)
        {
            if (itemCount <= 0) { first = last = 0; return; }
            var t = Ensure(itemCount);
            float o = scrollOffset - TopPad;
            first = Math.Max(0, t.IndexAt(MathF.Max(0f, o)) - overscan);
            last = Math.Min(itemCount, t.IndexAt(MathF.Max(0f, o + viewportExtent)) + 1 + overscan);
            if (last < first) last = first;
        }

        public RectF ItemRect(int index, float crossSize)
        {
            float pos = _table?.OffsetOf(index) ?? index * Estimate;
            float ext = _table?.ExtentAt(index) ?? Estimate;
            return new RectF(0f, TopPad + pos, crossSize, ext);
        }

        public void SetMeasured(int index, float mainExtent, float crossSize) => _table?.SetExtent(index, mainExtent);
        public float OffsetOf(int index, float crossSize) => TopPad + (_table?.OffsetOf(index) ?? index * Estimate);
        public int IndexAt(float offset, float crossSize) => _table?.IndexAt(MathF.Max(0f, offset - TopPad)) ?? 0;
    }

    // ══ 4. THE ROW'S RENDER SHAPE (the row itself is the structure's: `ClassicLyricsRow`) ═══════════════════════════

    /// <summary>The row's RENDER shape (W3-A4): the bits of a packed emphasis word that change the element TREE — the
    /// active branch (its halo blur, its Primary ink, its scale rest), the near glow glyphs and the reserve band's
    /// padding. Everything else the word carries — the ring distance's opacity rung and the past bit — reaches the row
    /// through its opacity SPRING (a signal effect retargets the slab; no render), so a hand-off re-renders the FOUR rows
    /// whose shape flips (the two active rows, the two near-edge rows), never the dozen whose rung moved.</summary>
    public static class RowRender
    {
        public const int ActiveBit = 1, NearBit = 2, ReserveBit = 4;

        /// <summary>The shape word of a packed emphasis word.</summary>
        public static int ShapeOf(int packed)
        {
            int dist = Emphasis.DistOf(packed);
            int s = 0;
            if (dist == 0) s |= ActiveBit;
            if (dist <= Surface.NearDistance) s |= NearBit;
            if (Emphasis.HasReserve(packed)) s |= ReserveBit;
            return s;
        }

        public static bool IsNear(int shape) => (shape & NearBit) != 0;
        public static bool HasReserve(int shape) => (shape & ReserveBit) != 0;
    }

    // ══ 5. THE TICKER AND THE STEPPER ════════════════════════════════════════════════════════════════════════════════

    /// <summary>The surface's clock host (keyed per track, mounted only while the surface is visible). It wakes the
    /// step on a transport or position edge, mounts the per-frame <see cref="Stepper"/> ONLY while a lane is moving, and
    /// otherwise re-arms from a one-shot timeout at the next media instant — "lyrics wake only for the words".
    /// <para>NO STEP RUNS INSIDE THIS RENDER (the G-259 lost wakeup, found here by R4-0). A signal effect's body runs
    /// EAGERLY when its hook is created, i.e. inside this render, which has already read <c>_motionLive</c>,
    /// <c>_cascadeRunning</c>, <c>Follow_</c> and the wake and is still running; a step writes those, and the
    /// engine drops a write into a running computation (<c>Computation.MarkDirty</c> returns early while Dirty, D42). The
    /// Ticker then kept a stale gate: a Stepper polling every frame after the step had quiesced, or none mounted when it
    /// asked for motion. So the edge effect's mount run only SUBSCRIBES — the mount's first step is owed by
    /// <see cref="ViewCore.ResetScrollSnap"/> (a passive effect, after paint: it wakes motion, which mounts the Stepper) —
    /// and the <see cref="Stepper"/>, which mounts inside this render, steps only from later frame ticks.</para></summary>
    sealed class Ticker(ViewCore owner) : Component
    {
        bool _edgeSubscribed;

        public override Element Render()
        {
            // Once per mount (a track change): the next step owes a first landing.
            UseEffect(() => owner.ResetScrollSnap(), DepKey.Empty);

            _ = Playback.IsPlaying.Value;                  // re-evaluate the gates on a transport edge
            var follow = owner.FollowModeValue;            // isolated subscriptions: never re-render the view or a row
            bool cascading = owner.CascadeRunningValue;
            bool motionLive = owner.MotionLiveValue;

            // The play-start edge is one immediate step, and a position publication in EITHER state carries a scrub or a
            // seek to a surface whose stepper is unmounted mid-gap. Every step runs from a later flush, never the eager
            // mount run (see the summary).
            UseSignalEffect(() =>
            {
                bool playing = Playback.IsPlaying.Value;
                _ = Playback.PositionMs.Value;
                _ = Playback.EpisodeSpeed.Value;
                _ = Playback.CurrentId.Value;
                _ = Playback.VideoActive.Value;   // a video starting or ending flips the sync suppression: step on the edge, no polling
                if (!_edgeSubscribed) { _edgeSubscribed = true; return; }
                if (ViewCore.ProbeSyncMode && playing) return;
                owner.OnFrame(forceVisual: !playing);
            });

            // Mounting CONDITIONALLY (not gating inside) is what lets the loop idle: an unmounted stepper has no interval
            // armed, so it contributes no wake reason at all. The two edges beside `motionLive` arm work
            // from OUTSIDE a step: a cascade that must finish across a pause, and the detached/resync countdown.
            bool needsTicks = motionLive || cascading || follow != FollowMode.Following;
            Element? stepper = needsTicks && !ViewCore.ProbeSyncMode ? Embed.Comp(() => new Stepper(owner)) : null;

            // The RE-ARM: one shot at the next event minus MotionDemand.ArmLeadMs. The Seq restarts it; a fire spends the
            // wake (WakeTick), so a fire a hair early on the media clock publishes a fresh Seq for the residual.
            var wake = owner.MotionWakeValue;
            var timer = UseTimeout(owner._wakeTick, MathF.Max(wake.DelayMs, 1f), DepKey.From(wake.Seq));
            if (needsTicks || wake.DelayMs < 0f) timer.Cancel();

            return new BoxEl { HitTestVisible = false, Width = 0f, Height = 0f, Children = stepper is null ? [] : [stepper.Value] };
        }
    }

    /// <summary>The per-frame step: a frame-clock subscriber running ONE step per produced frame. Its subscription is the
    /// request for those frames; unmounting it lets the loop idle (MotionDemand decides WHEN it is mounted — a quiescent
    /// surface arms a one-shot wake instead, F237 — so the words, not a fixed cadence, decide how often it steps; a
    /// word-synced line's wipe itself is posed by the render thread). It never re-renders its owner. It mounts INSIDE the
    /// <see cref="Ticker"/>'s render, so its eager mount run only subscribes and every step comes from a later tick's flush,
    /// where the Ticker is Clean and hears the gate writes in that same flush (the lost wakeup, see Ticker).</summary>
    sealed class Stepper(ViewCore owner) : Component
    {
        bool _subscribed;

        public override Element Render()
        {
            var tick = UseContextSignal(FrameClock.Tick);
            UseSignalEffect(() =>
            {
                _ = tick.Value;                                              // the subscription is the request for frames
                if (!_subscribed) { _subscribed = true; return; }            // the eager mount run: subscribe, never step
                owner.OnFrame();
            });
            return new BoxEl { HitTestVisible = false, Width = 0f, Height = 0f };
        }
    }

    // ══ 6. THE DEVELOPER SURFACE (the "lyrics debug" pill + overlay — KEPT, gated by Developer mode) ═══════════════════

    /// <summary>The lyrics-search debug pill and its overlay: a strict subset of the inspector (identity block + per-source
    /// rows), re-homed on the persisted <c>diag.developerMode</c> setting instead of the deleted env var (plan §9.6 Q1).
    /// It keeps THEME ink on purpose — it is a plate, not the reading surface.</summary>
    sealed class DebugLayer(ViewCore owner) : Component
    {
        public override Element Render()
        {
            // subscribes to the setting and to presentation mode → a flip of either mounts/unmounts it live
            bool dev = Diagnostics.StoreShot.DeveloperSurfaces();
            if (!dev) return new BoxEl { Width = 0f, Height = 0f, HitTestVisible = false };
            if (owner.DebugOpen.Value) return Overlay(owner.TrackId);
            // ink-scan: off (the developer plate keeps theme ink)
            return new BoxEl
            {
                // A full-bleed PASS-THROUGH positioner: only the pill is hittable, the lyrics stay scrollable under it.
                Grow = 1f, MinHeight = 0f, HitTestPassThrough = true,
                Direction = 1, Justify = FlexJustify.End, AlignItems = FlexAlign.End,
                Padding = new Edges4(0f, 0f, 12f, 12f),
                Children =
                [
                    new BoxEl
                    {
                        Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.XS,
                        Padding = new Edges4(Spacing.S, Spacing.XS, Spacing.S, Spacing.XS), Corners = Radii.ControlAll,
                        Fill = Tok.FillSolidBase with { A = 0.90f }, BorderWidth = 1f, BorderColor = Tok.StrokeCardDefault,
                        Cursor = CursorId.Hand, OnClick = () => owner.DebugOpen.Value = true,
                        Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false,
                        Children = [new TextEl(Loc.Get(Strings.Lyrics.Debug.Pill)) { Size = 12f, LineHeight = 16f, Weight = 600, Color = Tok.TextSecondary }],
                    },
                ],
            };
        }

        Element Overlay(string trackId)
        {
            var report = Diag.ForTrack(trackId);
            var rows = new List<Element>
            {
                new BoxEl
                {
                    Direction = 0, AlignItems = FlexAlign.Center, Gap = 8f,
                    Children =
                    [
                        new TextEl(Loc.Get(Strings.Lyrics.Debug.Title)) { Size = 18f, LineHeight = 24f, Weight = 600, Color = Tok.TextPrimary, Grow = 1f },
                        new BoxEl
                        {
                            Padding = new Edges4(Spacing.S, Spacing.XS, Spacing.S, Spacing.XS), Corners = Radii.ControlAll,
                            Fill = Tok.FillSubtleSecondary, Cursor = CursorId.Hand, OnClick = () => owner.DebugOpen.Value = false,
                            Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false,
                            Children = [new TextEl(Loc.Get(Strings.Lyrics.Debug.Close)) { Size = 12f, LineHeight = 16f, Weight = 600, Color = Tok.TextSecondary }],
                        },
                    ],
                },
            };

            if (report is null)
            {
                rows.Add(new TextEl(Loc.Get(Strings.Lyrics.Debug.NoReport))
                { Size = 12f, LineHeight = 16f, Color = Tok.TextSecondary, Wrap = TextWrap.Wrap });
            }
            else
            {
                rows.Add(new TextEl(report.Summary) { Size = 14f, LineHeight = 20f, Weight = 600, Color = Tok.AccentTextPrimary, Wrap = TextWrap.Wrap });
                if (global::Wavee.Diagnostics.LyricsInspector.ReferenceLabel(report.Summary) is { Length: > 0 } reference)
                    rows.Add(new TextEl(reference) { Size = 12f, LineHeight = 16f, Weight = 600, Color = Tok.TextSecondary, Wrap = TextWrap.Wrap });
                string artist = report.Artist.Length > 0 ? report.Artist : Loc.Get(Strings.Lyrics.Debug.NoArtist);
                rows.Add(new TextEl("“" + report.Title + "” — " + artist)
                { Size = 12f, LineHeight = 16f, Color = Tok.TextPrimary, Wrap = TextWrap.Wrap });
                rows.Add(new TextEl((report.Album.Length > 0 ? report.Album : "—") + "   ·   " + report.DurationMs / 1000 + "s   ·   ISRC " + (report.Isrc ?? "—"))
                { Size = 12f, LineHeight = 16f, Color = Tok.TextTertiary, Wrap = TextWrap.Wrap });
                rows.Add(new BoxEl { Height = 1f, Fill = Tok.StrokeCardDefault });
                foreach (var t in report.Sources) rows.Add(SourceRow(t));
                if (report.Sources.Count == 0)
                    rows.Add(new TextEl(Loc.Get(Strings.Lyrics.Debug.NoSources)) { Size = 12f, LineHeight = 16f, Color = Tok.TextSecondary });
            }

            return new BoxEl
            {
                Grow = 1f, MinHeight = 0f, Direction = 1, Fill = Tok.FillSolidBase with { A = 0.97f },
                Children =
                [
                    new ScrollEl
                    {
                        Grow = 1f, MinHeight = 0f,
                        Content = new BoxEl { Direction = 1, Gap = Spacing.S, Padding = Edges4.All(Spacing.L), Children = rows.ToArray() },
                    },
                ],
            };
        }

        static Element SourceRow(SourceTrace t)
        {
            ColorF dot = t.Outcome switch
            {
                Outcome.Hit => new ColorF(0.30f, 0.78f, 0.45f, 1f),
                Outcome.Timeout => new ColorF(0.92f, 0.70f, 0.25f, 1f),
                Outcome.Error => new ColorF(0.90f, 0.35f, 0.38f, 1f),
                Outcome.Skipped => new ColorF(0.40f, 0.42f, 0.50f, 1f),
                _ => new ColorF(0.55f, 0.57f, 0.62f, 1f),
            };
            string outcome = t.Outcome switch
            {
                Outcome.Hit => "HIT", Outcome.Miss => "MISS", Outcome.Timeout => "TIMEOUT",
                Outcome.Error => "ERROR", Outcome.Skipped => "SKIPPED", _ => "PENDING",
            };
            var lines = new List<Element>(3)
            {
                new BoxEl
                {
                    Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S,
                    Children =
                    [
                        new BoxEl { Width = 8f, Height = 8f, Corners = Radii.Circle(8f), Fill = dot },
                        new TextEl(t.SourceId) { Size = 14f, LineHeight = 20f, Weight = 600, Color = t.Winner ? Tok.AccentTextPrimary : Tok.TextPrimary },
                        new TextEl(outcome + " · " + t.ElapsedMs + "ms" + (t.Winner ? "  " + Loc.Get(Strings.Lyrics.Debug.Winner) : ""))
                        { Size = 12f, LineHeight = 16f, Weight = 600, Color = Tok.TextSecondary, Grow = 1f },
                    ],
                },
            };
            // v2: the same decided lines as the inspector's provider card (Diagnostics.LyricsReport) — a guarded skip in
            // prose, the stage-0 match of a search-matched source, and the rerank facts.
            string skip = global::Wavee.Diagnostics.LyricsReport.SkipPhrase(t);
            if (skip.Length > 0)
                lines.Add(new TextEl(skip) { Size = 12f, LineHeight = 16f, Weight = 600, Color = Tok.TextSecondary, Wrap = TextWrap.Wrap });
            if (t.Detail.Length > 0)
                lines.Add(new TextEl(t.Detail) { Size = 12f, LineHeight = 16f, Color = Tok.TextSecondary, Wrap = TextWrap.Wrap });
            string match = global::Wavee.Diagnostics.LyricsReport.MatchText(t);
            if (match.Length > 0)
                lines.Add(new TextEl(Strings.Diagnostics.Inspector.MatchLine(match)) { Size = 12f, LineHeight = 16f, Color = Tok.TextTertiary, Wrap = TextWrap.Wrap });
            string rerank = global::Wavee.Diagnostics.LyricsReport.RerankText(global::Wavee.Diagnostics.LyricsReport.FactsOf(t));
            if (rerank.Length > 0)
                lines.Add(new TextEl(Strings.Diagnostics.Inspector.RerankLine(rerank)) { Size = 12f, LineHeight = 16f, Color = Tok.TextTertiary, Wrap = TextWrap.Wrap });
            if (t.Outcome == Outcome.Hit && t.RerankReason.Length > 0)
                lines.Add(new TextEl("rerank " + t.Score.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "  ·  " + t.RerankReason)
                { Size = 12f, LineHeight = 16f, Color = Tok.TextTertiary, Wrap = TextWrap.Wrap });
            return new BoxEl { Direction = 1, Gap = Spacing.XS, Children = lines.ToArray() };
        }
        // ink-scan: on
    }

    // ══ 7. THE NPV LYRICS PEEK ═══════════════════════════════════════════════════════════════════════════════════════

    // The peek's PICTURE (the accent spine, the two clipped rows and their flip, the faded peek, the video note) is the `Player.LyricsPeek`
    // view (`Themes\Classic\Structure\Views\Panel\ClassicLyricsPeek.cs`). The hosts below keep the document, the clock and the pair.

    static readonly Action s_openLyrics = static () => Shell.Ui.Toggle(Shell.RailMode.Lyrics);

    /// <summary>Nothing to peek at (no track, an episode): the view's bare zero-size box.</summary>
    static readonly LyricsContracts.LyricsPeekProps s_peekNone = new() { Face = LyricsContracts.LyricsPeekFace.None, OpenLyrics = s_openLyrics };

    /// <summary>The peek's per-track key: the reel remounts per track (<c>"npv-lyrics:" + id</c>), so its pair and its
    /// seed never carry across a change.</summary>
    [LyricsContracts.CoreHost]
    sealed class PeekHost : Component
    {
        public override Element Render()
        {
            var current = Playback.Current.Value;
            string trackId = current.Kind == EntityKind.Track && !current.IsNone ? Store.IdOf(new Track(current.Slot)) : "";
            if (trackId.Length == 0) return ViewSlots.View(LyricsContracts.ViewKeys.LyricsPeek, s_peekNone);
            return Embed.Comp(() => new PeekReel(trackId)) with { Key = "npv-lyrics:" + trackId };
        }
    }

    /// <summary>The two-row reel's host: the sung line over a faded peek at the next. It plans NO fetch of its own — it reads the ONE
    /// store document — and ticks on its own 100 ms interval, which runs only while the reel shows: stopping the clock IS the
    /// suppression. It decides the face (nothing over an unsynced or absent document, the note while a video plays, else the reel) and
    /// the pair, and mounts `Player.LyricsPeek` with them.</summary>
    [LyricsContracts.CoreHost]
    sealed class PeekReel(string trackId) : Component
    {
        const float TickMs = 100f;

        readonly Signal<(int Active, int Peek)> _pair = new((int.MinValue, int.MinValue));
        Doc? _doc;
        Action? _tick;

        public override Element Render()
        {
            var tick = _tick ??= Tick;   // cached: the interval never re-arms on a re-render
            UseLayoutEffect(() => Store.Ensure(trackId), DepKey.Empty);
            _ = Store.Changed.Value;
            var doc = Store.Doc(trackId);
            // A video is a different edit: the peek becomes the note, and its clock stops.
            bool syncOff = SyncGate.SyncSuppressed(Playback.VideoActive.Value);
            bool show = PeekClock.ShouldShow(doc);
            _doc = show && !syncOff ? doc : null;
            // the reel is the page's (the rail's now-playing body): under the full-screen stage it holds its pair and its clock stops; the stage's
            // close ticks it once at once, so the pair is current on the close's first frame
            bool seen = Shell.PageShown.Value;
            UseInterval(tick, TickMs, enabled: show && !syncOff && seen);
            UseLayoutEffect(() => { if (_doc is not null && seen) Tick(); }, DepKey.From(show ? 1 : 0, seen ? 1 : 0));

            var pair = _pair.Value;
            // ORDER matters: the `!show` early-out runs BEFORE the video branch — over an unsynced or absent document a
            // video shows NOTHING (the note is a state of a synced document, never a stand-in for a missing one).
            if (!show) return ViewSlots.View(LyricsContracts.ViewKeys.LyricsPeek, s_peekNone);
            if (syncOff) return ViewSlots.View(LyricsContracts.ViewKeys.LyricsPeek, new LyricsContracts.LyricsPeekProps { Face = LyricsContracts.LyricsPeekFace.Note, OpenLyrics = s_openLyrics });
            if (pair.Active == int.MinValue)
            {
                // Seed synchronously, so the reel never shows an empty pair for a tick.
                var seed = PeekClock.ActiveAndPeek(doc, PositionNow());
                pair = (seed.Active, seed.Peek);
            }

            var lines = doc!.Lines;
            return ViewSlots.View(LyricsContracts.ViewKeys.LyricsPeek, new LyricsContracts.LyricsPeekProps
            {
                Face = LyricsContracts.LyricsPeekFace.Reel,
                Active = pair.Active,
                ActiveText = TextAt(pair.Active, lines),
                Peek = pair.Peek,
                PeekText = TextAt(pair.Peek, lines),
                OpenLyrics = s_openLyrics,
            });
        }

        /// <summary>A line's text, or null when the index names no line (the view's empty row).</summary>
        static string? TextAt(int index, IReadOnlyList<Line> lines) => (uint)index < (uint)lines.Count ? lines[index].Text : null;

        /// <summary>The playback position at the host's frame clock: the last authoritative sample extrapolated (the
        /// reducer's own <c>State.Position</c>), so the reel does not wait on the ~1 Hz position publication.</summary>
        static long PositionNow() => Playback.Snap().Position(Playback.FrameNowMs());

        void Tick()
        {
            var doc = _doc;
            if (doc is null) { _pair.SetIfChanged((-1, -1)); return; }
            var next = PeekClock.ActiveAndPeek(doc, PositionNow());
            _pair.SetIfChanged((next.Active, next.Peek));
        }
    }
}
