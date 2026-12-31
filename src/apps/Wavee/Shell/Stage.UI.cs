// ── Shell/Stage.UI.cs ──────────────────────────────────────────────────────────────────────────────────────────────
// SurfaceCore: the full-screen player's one owner (the window, the focus scope, the keys, the hiding of the controls, what is drawn, the colours);
// PaneHost (which panel, under KeepAlive); Open / Close; the first-time tip
//
// Role: UI
// Owner: K
//
// ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// THE FULL-SCREEN PLAYER. The frame mounts `Stage.Root` (`StageRootProps.Mount` → `Stage.Mount`) while `Shell.Ui.ImmersiveLyrics` is up, inside its
// stage layer's Flow.Show. Mount = enter: the window goes borderless full screen, the shell collapses its chrome and body
// (FrameModel.ChromeMounted), a focus scope takes the keys. Unmount = exit.
//
//   • ONE OWNER, TWO TREES. This component draws the BACK (the ground and the pictures that run under everything) through the structure's
//     `Stage.Root`; the FRONT (the words, the cover, the title, the panel, the controls) is the structure's `Stage.Foreground`, which
//     `Stage.Picture.ForegroundLayer` mounts in the video layer, after the video's presenter, so the video's hole never erases a part of it. Both
//     read `StageCtx`. The keys and the pointer are the front's: its root box carries this component's wiring (`StageForegroundProps`).
//   • ONE bag of SIGNALS (`StageCtx`) for the stage's life; a view re-renders on what it reads, never on this component's renders.
//   • WHAT IS DRAWN is three memos over the choices and what the song has (`PictureNow`, `Pane`, `Layout`): pure rules in `Stage.cs` and
//     `Stage.Layout.cs`.
//   • The controls hide through the engine's PlayerChromeVisibility on the host timer clock, one timer re-armed from NextWakeMs; the cursor hides
//     through SetCursorOverride. The progress line stays.
//   • ZStack placement: vertical = AlignSelf, horizontal = JustifySelf. Full-bleed wrappers over interactive content are HitTestPassThrough, never
//     HitTestVisible = false (which prunes the subtree). But ONLY on a DIRECT ZStack child: a Flow.Show boundary and a component are transparent
//     ANCHORS, default flex COLUMNS that mirror the child's AlignSelf/JustifySelf/size but never its Margin (Reconciler.MirrorParticipation). So
//     a Show's child and a layer component's root are a full-bleed `Layer`, and the placed box sits one level down.
//   • Preferences are read ONCE per epoch into the context's signals; no tick, bind thunk or child render touches Prefs.Stage.
//
// Mounted from other files: `Lyrics.StagePane` (the reading column), `Queue.StagePane` (up next), `Stage.NowPlayingMenu` (installed by
// `Actions.InstallUi`), the bar's own seek and time hosts (`Shell.SeekBar`, `Shell.TimeText`: never a fork), `Shell.PlayerKey` and
// `Shell.ScrubController.KeyStep` (the bar's key map and its keyboard seek ladder).

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Controls.Media;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;

using Wavee.Theming.Contracts;

using ViewSlots = FluentGpu.Theming.Slots;

namespace Wavee;

public static partial class Stage
{
    // ══ 0. MOUNT POINT + SEAMS ══════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The full-screen player's core surface, drawing its back with <paramref name="draw"/> (the structure's <c>Stage.Root</c> template passes
    /// its own static method). Mount it while <c>Shell.Ui.ImmersiveLyrics</c> is true; the frame does, through the key.</summary>
    public static Element Mount(Func<StageRootView, Element> draw) => Embed.Comp(new SurfaceArgs(draw), static () => new SurfaceCore());

    /// <summary>The props of <see cref="ViewKeys.StageRoot"/>, shared by the frame's props: one cached object.</summary>
    public static readonly StageRootProps RootProps = new() { Mount = Mount };

    /// <summary>What the surface is mounted with: the structure's drawing of the back.</summary>
    sealed record SurfaceArgs(Func<StageRootView, Element> Draw);

    public static EnterExit EnterTerminal => Design.Reduced
        ? new EnterExit(Opacity: 0f, Active: true) : new EnterExit(Sx: 1.03f, Sy: 1.03f, Opacity: 0f, Active: true);
    public static EnterExit ExitTerminal => Design.Reduced
        ? new EnterExit(Opacity: 0f, Active: true) : new EnterExit(Sx: 1.02f, Sy: 1.02f, Opacity: 0f, Active: true);

    /// <summary>The now-playing context menu (<c>Actions.InstallUi</c> installs it); asked at OPEN time.</summary>
    public static Func<ContextMenuModel?>? NowPlayingMenu { get; set; }

    /// <summary>The accent TARGET for the playing cover. The clock eases <c>Slab.Accent</c> toward it (Stage.Tone.CrossFadeMs).</summary>
    public static readonly Signal<ColorF> AccentSignal = new(ColorF.FromRgba(0xff, 0x9e, 0xc4));

    /// <summary>The stage shows the LYRICS panel: what the lyrics view's visibility gate reads (<c>Lyrics.s_stageVisible</c>). SurfaceCore writes it
    /// and clears it when the stage closes.</summary>
    public static readonly Signal<bool> LyricsPaneShown = new(false);

    /// <summary>Enter from any entry point. <paramref name="begin"/> is the caller's <c>UseContext(SharedTransition.Begin)</c> (null when headless):
    /// the bar art's flight is captured BEFORE the mount so the cover receives it. Nothing playing opens an EMPTY stage (V-U53). With a music
    /// video on, a structure that draws it opens on the video (<see cref="Picture"/>).</summary>
    public static void Open(Action<string>? begin, string cause)
    {
        if (Shell.Ui.ImmersiveLyrics.Peek()) return;
        // ONE full screen: a video-only full screen that is up gives way to the stage (the picture goes back to its home, which the stage then
        // takes over where the structure draws it)
        if (Video.State.Resolved == Video.SurfacePlacement.Fullscreen) Video.State.ExitFullscreen();
        begin?.Invoke(Entry.MorphKey);
        // the stage OPENS on the video whenever it is offered: say so in the same flush as the open, before the stage mounts, so the docked picture is
        // never hidden for the frames between (the "covered by the stage" rule) and its glide leaves from where it is on screen
        Picture.NoteVideo(Picture.OfferedNow());
        Shell.Ui.ImmersiveLyrics.Value = true;
        Diagnostics.NoteEnter(cause);
    }

    /// <summary>Exit. The explicit <c>Begin</c> is REQUIRED: reverse capture is not implemented (ConnectedAnimation.cs:238-241), so the cover is captured
    /// here and the re-mounted bar art receives the flight. With the video staged it leaves in two steps (<see cref="Choreo"/>): the content fades
    /// out first, then the picture flies home while the ground fades to reveal the page.</summary>
    public static void Close(Action<string>? begin, string cause)
    {
        if (!Shell.Ui.ImmersiveLyrics.Peek()) return;
        if (Choreo.TryLeave(begin, cause)) return;
        CloseNow(begin, cause);
    }

    /// <summary>The close itself: the window first, then the page back under the stage, then the stage down (its ground fades, the picture flies
    /// home).</summary>
    static void CloseNow(Action<string>? begin, string cause)
    {
        if (!Shell.Ui.ImmersiveLyrics.Peek()) return;
        begin?.Invoke(Entry.MorphKey);
        // the window first, outside the flush that unmounts the stage: the page under it then lays out once, at the size the window now has
        // (the teardown's ReleaseWindow used to restore it inside that flush, after the page had laid out at the full-screen size: two
        // page layouts and a 22-24 ms flush on every exit)
        ImmersiveService.Shared.ExitWindowNow(ImmersiveKind.Stage);
        Choreo.Closed();
        Shell.Ui.ImmersiveLyrics.Value = false;
        Diagnostics.NoteExit(cause);
    }

    /// <summary>A full-bleed, pass-through ZStack LAYER: every Flow.Show child and every layer component's ROOT is one (see the file header). Stretch
    /// fills the anchor's width, Grow + Basis 0 its height; the PLACED box is this layer's direct child, where vertical = AlignSelf, horizontal =
    /// JustifySelf and the Margin is the offset (FlexLayout.ArrangeZStack). Decorative layers turn hit-testing off.</summary>
    internal static readonly BoxEl Layer = new()
    {
        AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f,
        ZStack = true, HitTestPassThrough = true,
    };

    // ══ 1. THE SURFACE ══════════════════════════════════════════════════════════════════════════════════════════════

    internal sealed class SurfaceCore : Component
    {
        readonly StageCtx _ctx = new(video: Picture.OfferedNow());
        // the entrance's beats, the page's cover and the two-step exit (Stage.Motion.cs); its timers are hooks below
        readonly Choreo.Machine _choreo;
        readonly Action _onWake;
        // The window's own pointer edges (InputHooks): the pointer left the window (another monitor, the desktop, the OS leave's park) or the
        // window blurred. Both are THE leave (Leave), built once so a subscription allocates nothing per event.
        readonly Action _onWindowLeave, _onWindowBlur;
        readonly Action<bool> _onPointerHeld;
        // THE END CARD's one timer (Playback.EndHold.cs): armed from the hold's frame-clock stamp for the next whole second, so a re-render or a
        // remount re-arms it for what is left; it fires the release when the countdown is over
        readonly Action _onCountdown;
        TimerHandle _countdown;
        // The idle machine + the counted menu hold (the device flyout, the "…" menu, a panel's settings, the tip and a panel that is read and acted
        // in each count one) belong to the IMMERSIVE MODE, not to this component: a remount adopts the same object. The machine itself is
        // started in Render with the host timer clock (MediaPlayerElement.cs:729-730) — never with 0 (V-U10).
        readonly ChromeIdle _idle = ImmersiveService.Shared.IdleOf(ImmersiveKind.Stage);
        readonly IStageVerbs _verbs;
        // What the two trees are drawn from, built ONCE (the delegates close over this component's fields); a render only re-sizes the back's.
        readonly StageRootView _view;
        readonly StageForegroundProps _front;
        IImmersiveHost? _immersiveHost;
        TimerHandle _wake;
        double _armedDueMs = double.PositiveInfinity;
        InputHooks? _hooks;
        Action<string>? _begin;
        NodeHandle _root;
        bool _cursorHidden, _paletteSeeded, _presenceWatch;
        bool _held;             // the controls stay for the panel, or for good: one counted hold on the idle machine
        bool? _loggedVisible;   // the last chrome visibility the `[stage.chrome]` line reported
        Point2 _lastPointer = new(float.NaN, float.NaN);   // the window position the last move came from (a repeat is no move)
        ChromeHold _loggedHolds;   // the holds the last `[stage.chrome] hold` lines reported (edges only)
        string _playbackFact = "playing";   // the deck's phase and fault behind the Stopped hold, for its line
        OverlayHandle? _tip;

        /// <summary>The bag, and what the front is drawn from (<see cref="Picture"/>'s foreground host).</summary>
        internal StageCtx Bag => _ctx;
        internal StageForegroundProps Front => _front;

        public SurfaceCore()
        {
            _onWake = () => { _armedDueMs = double.PositiveInfinity; Sync(); };
            _onWindowLeave = () => Leave("window");
            // a blur leaves too when the pointer was already out (the engine's window edge fires only for a pointer that was in): the machine
            // hears one more window leave, which is idempotent, so the chrome is free to hide whatever came before
            _onWindowBlur = () => Leave("blur");
            // a held button holds the chrome until its release: a volume drag carried below the bar or out of the window must not idle the chrome
            // away under the hand (the window's leave waits for the release too)
            _onPointerHeld = held => { _idle.SetPressed(held, Now()); Sync(); };
            _onCountdown = () => Countdown(Playback.EndHoldNow.Peek());
            var ctx = _ctx;
            _choreo = new Choreo.Machine(ctx, static (begin, cause) => CloseNow(begin, cause));
            _verbs = new StageVerbs(StagePrefsPort.Shared, () => StageState.Of(ctx), new StageHost(this));
            ctx.SetPicture = _verbs.SetPicture;
            ctx.SetGroup = _verbs.SetGroup;
            ctx.TogglePanel = _verbs.TogglePanel;
            ctx.TogglePictures = _verbs.TogglePictures;
            ctx.Exit = _verbs.Exit;
            ctx.Activity = _verbs.Activity;
            ctx.OpenMini = static () =>
            {
                CloseNow(null, "mini");   // at once: the mini player hides this window, and a two-step exit would play under it
                if (!MiniPlayer.IsOpen.Peek()) MiniPlayer.Toggle("stage");
            };
            ctx.SwitchToAudio = () =>
            {
                ctx.WantVideo.Value = false;
                Video.State.TurnOff();
                _verbs.Activity();
            };
            ctx.ToggleSecondLine = static () => LyricsVerbs.Global.ToggleSecondLine();
            ctx.ResyncLyrics = static () => Lyrics.ViewCore.StageResync?.Invoke();
            ctx.HasSecondLine = static () => Lyrics.Prefs.Available.Value != 0;
            ctx.SecondLineOn = static () => Lyrics.Prefs.SecondaryLine() != 0;
            ctx.EndRemainingMs = static () => Playback.EndHoldNow.Peek().RemainingMs(Playback.FrameNowMs());
            // the card's buttons leave with the card: focus goes back to the stage's root first (its key map: Space, Esc, F11), never to nothing
            ctx.EndPlayNow = () =>
            {
                FocusRoot();
                var hold = Playback.EndHoldNow.Peek();
                if (hold.Phase == Playback.EndHold.Counting) Playback.ReleaseEndHold(hold.AtMs);
            };
            ctx.EndCancel = () => { FocusRoot(); Playback.CancelEndHold(); };
            ctx.OverControls = over => { _idle.SetPointerOverControls(over, Now()); Sync(); };
            ctx.MenuOpen = open => { _idle.MenuOpen(open, Now()); Sync(); };
            ctx.Scrubbing = on => { _idle.SetScrubbing(on, Now()); Sync(); };
            _view = new StageRootView { Stage = ctx, Width = 0f, Height = 0f, PictureRealized = Picture.Realized, Photo = HeroProps(ctx) };
            _front = new StageForegroundProps
            {
                Stage = ctx,
                OnRealized = h => _root = h,
                // a move ANYWHERE within the stage (the theme wires it as OnPointerMoveWithin, so a move over a lyric line counts too), in window DIP
                OnHoverMove = p => { PointerAt(_hooks?.GetPointerPosition?.Invoke() ?? p); Sync(); },
                // a hover taken by an overlay is not a leave: the pointer holds drop, nothing is scheduled. A hover exit never DETECTS a window leave: the
                // window's own edges do (_onWindowLeave, _onWindowBlur, which fire after this exit), so an exit whose pointer is not at a real point over
                // the stage does nothing here
                OnPointerExit = () =>
                {
                    if (!PointerHandedOver()) return;
                    if (_hooks?.IsPointerHeld?.Invoke() == true) return;   // a drag carried the hover across: its Pressed hold stands until the release
                    _idle.PointerCovered(Now());
                    Log.Info(Diagnostics.Category, $"[stage.chrome] exit as=covered src=exit ptr={PointerText()}");
                    Sync();
                },
                OnPointerWheel = _ => { _idle.Activity(ChromeActivity.Pointer, Now()); Sync(); },   // wheel = activity (V-U22)
                OnKeyDown = OnKey,
                // Never leave focus NULL while the stage is up: an unhandled Escape clears it and disarms the key map (the full-screen video layer guards the same way).
                OnFocusChanged = got =>
                {
                    if (got || _root.IsNull) return;
                    if ((_hooks?.GetFocus?.Invoke() ?? default).IsNull) _hooks?.FocusNode?.Invoke(_root, false);
                },
                Pane = static () => Embed.Comp(static () => new PaneHost()),
                Caption = static () => Embed.Comp(static () => new CaptionHost()),
                EndCard = static () => Queue.StageEndCard(),
                Transport = TransportProps(ctx),
                Title = TitleProps(ctx),
                Settings = StageSettingsVerbs.Options,
                Queue = Queue.StageSettings,
            };
        }

        /// <summary>The surface, as the stage's verbs reach it.</summary>
        sealed class StageHost(SurfaceCore owner) : IStageHost
        {
            public void Close(string cause) => Stage.Close(owner._begin, cause);
            public void Activity() { owner._idle.Activity(ChromeActivity.Pointer, owner.Now()); owner.Sync(); }
            public void GoTo(Shell.Route route) => Shell.GoTo(route);
            public void OpenPictures(bool open) => owner._ctx.PicturesOpen.SetIfChanged(open);
            public void NotePick(Visualizer.Kind face) => Diagnostics.NotePick(face);

            public void WantVideo(bool on)
            {
                var ctx = owner._ctx;
                ctx.WantVideo.SetIfChanged(on);
                // the word Video on a song whose video is off (or in its own window): it comes on here, at its home in this window
                if (on && !ctx.VideoOffered.Peek()) Video.State.BringHome("stage");
            }
        }

        /// <summary>The stage is still wanted (the shell mounts it while this is up): a teardown that finds it true is a REMOUNT.</summary>
        static bool StageWanted() => Shell.Ui.ImmersiveLyrics.Peek();

        public override Element Render()
        {
            var draw = UseProps<SurfaceArgs>().Draw;
            var hooks = UseContext(InputHooks.Current);
            _hooks = hooks;
            var overlay = UseContext(Overlay.Service);
            _begin = UseContext(SharedTransition.Begin);
            var vp = UseContextSignal(Viewport.Size);
            var ctx = _ctx;

            // ── EVERY preference, once per Prefs.Stage epoch, into the context's signals (O8) — the only Prefs.Stage reads on the stage ──
            UseSignalEffect(() =>
            {
                ctx.Picked.SetIfChanged(Prefs.Stage.Picture());
                ctx.CoverPicked.SetIfChanged(Prefs.Stage.CoverPicture());
                ctx.PanelPicked.SetIfChanged(Prefs.Stage.Panel());
                ctx.VideoPanelPicked.SetIfChanged(Prefs.Stage.VideoPanel());
                ctx.Kind.SetIfChanged((Visualizer.Kind)Prefs.Stage.Visualizer());
                ctx.SpectrumPref.SetIfChanged(Prefs.Stage.Spectrum());
                ctx.LyricsOverlay.SetIfChanged(Prefs.Stage.LyricsOverlay());
                ctx.LyricsSize.SetIfChanged(Prefs.Stage.LyricsSize());
                ctx.KeepControls.SetIfChanged(Prefs.Stage.KeepControls());
                ctx.Calm.SetIfChanged(Prefs.Stage.Calm());
                ctx.Moments.SetIfChanged(Prefs.Stage.Moments());
                ctx.Sensitivity.SetIfChanged(Prefs.Stage.Sensitivity());
                ctx.SyncOffsetMs.SetIfChanged(Prefs.Stage.SyncOffsetMs());
                ctx.HeroMotion.SetIfChanged(Prefs.Stage.HeroMotion());
                ctx.HeroDim.SetIfChanged(Prefs.Stage.HeroDim());
            });

            // ── WHAT THE PLAYING SONG HAS ──
            // the playing ROW, narrowed (§2 perf fix): ONE subscription to Tracks.Changed, ONE write when the slot or its Version moved; every
            // consumer reads ctx.TrackKey and re-renders only then (V-U12: no hook inside a factory)
            UseSignalEffect(() =>
            {
                _ = Entities.ScopeEpoch.Value;                    // FIRST (the rail's rule, Rail.UI.cs NowPlayingBody): a scope switch re-points the table read below
                var r = Playback.Current.Value;
                _ = Entities.Current.Tracks.Changed.Value;
                long key = 0L;
                if (r.Kind == EntityKind.Track && !r.IsNone)
                {
                    var t = Entities.Current.Tracks;
                    uint version = (uint)r.Slot < (uint)t.Count ? t.Version[r.Slot] : 0u;
                    key = ((long)r.Slot << 32) | version;
                }
                ctx.TrackKey.SetIfChanged(key);
            });
            UseSignalEffect(() => ctx.VideoOffered.SetIfChanged(Picture.Offered()));
            UseSignalEffect(() => ctx.HasVideo.SetIfChanged(ctx.VideoOffered.Value || Picture.Exists()));
            // the Up next panel's thumbnails: a song with a video plays as its video (the playing one, or the next one: the placement is sticky)
            UseSignalEffect(() => ctx.VideosPlay.SetIfChanged(ctx.VideoOffered.Value || Picture.VideoOn()));
            UseSignalEffect(() => ctx.HasCanvas.SetIfChanged(CanvasVideo.Expected()));
            UseSignalEffect(() => ctx.Words.SetIfChanged(WordsOf(ctx.RowValue())));

            // ── WHAT IS DRAWN: the picture, the panel beside it and where everything stands, three memos (equality-gated, pulled glitch-free by
            //    whoever reads them): a view that reads two of them reads two that belong together ──
            var picture = UseComputed<PictureKind>(() => PictureRules.Shown(PictureRules.Asked(ctx.Picked.Value, ctx.CoverPicked.Value, ctx.WantVideo.Value),
                ctx.WantVideo.Value, ctx.VideoOffered.Value, ctx.HasCanvas.Value, ctx.HeroFact.Value));
            var pane = UseComputed<PaneKind>(() => PaneRules.Shown(picture.Value == PictureKind.Video ? ctx.VideoPanelPicked.Value : ctx.PanelPicked.Value,
                ctx.PicturesOpen.Value, ctx.Words.Value));
            var layout = UseComputed<Layout>(() =>
            {
                var size = vp.Value;
                return Stage.Layout.Resolve(size.Width, size.Height, ShellPolicy.Tracked.Stage.Plan, picture.Value, pane.Value);
            });
            ctx.Bind(picture, pane, layout);

            // the picture's showing state goes to Stage.Picture (the presenter follows the stage's reservation while it holds), and to the log
            UseSignalEffect(() =>
            {
                var p = ctx.PictureNow.Value;
                Diagnostics.NotePicture(p);                       // gated: logs only on a real change
                Picture.NoteVideo(p == PictureKind.Video);
            });
            UseSignalEffect(() =>
            {
                var p = ctx.Pane.Value;
                Diagnostics.NotePane(p);
                LyricsPaneShown.SetIfChanged(p == PaneKind.Lyrics);
            });
            // The DJ's words take the line while it talks (plan-dj §2.8): a narration has no lyrics, but it has a line to show.
            UseSignalEffect(() => ctx.CaptionOn.SetIfChanged(PictureRules.ShowsCaption(ctx.PictureNow.Value, ctx.Pane.Value, ctx.LyricsOverlay.Value,
                ctx.Words.Value == LyricState.Timed || Playback.Dj.CaptionNow().Length > 0, ctx.Kind.Value)));

            // ── THE END CARD (Playback.EndHold.cs): the stage offers the hold while it shows the video; its one countdown timer follows the hold.
            //    Closing the stage withdraws the offer, which cancels a running countdown (the unmount below). ──
            _countdown = UseTimeout(_onCountdown, Playback.EndHoldMs, DepKey.Empty);   // armed once at mount: a fire with no hold counting does nothing
            UseSignalEffect(() => Playback.OfferEndHold(Picture.Supported && ctx.PictureNow.Value == PictureKind.Video));
            UseSignalEffect(() => Countdown(Playback.EndHoldNow.Value));
            // ── THE CHOREOGRAPHY (Stage.Motion.cs): the content's beats and the page's cover from the mount, the two-step exit; each timer armed by the
            //    machine, never by itself ──
            var choreo = _choreo;
            choreo.Bind(UseTimeout(choreo.OnBeat, 3_600_000f, DepKey.Empty), UseTimeout(choreo.OnLeave, 3_600_000f, DepKey.Empty));
            UseLayoutEffect(() =>
            {
                choreo.Mount();
                return choreo.Unmount;
            }, DepKey.Empty);
            // the front mounts in the video layer while a surface is published
            UseLayoutEffect(() =>
            {
                Picture.Publish(this);
                return () => Picture.Withdraw(this);
            }, DepKey.Empty);

            // ── THE COLOURS, derived EAGERLY (the effect body runs now, before any child mounts, so the clock's first read and every control's first
            //    render see the cover's accent and never a stale one); re-derived when the track, the cover's late grading, the switch or what has the
            //    screen moves. A theme flip (RethemeAll re-renders this component; Tok.Epoch is a plain int) re-derives through the keyed effect. ──
            UseSignalEffect(PublishColours);
            int themeEpoch = Tok.Epoch;
            UseEffect(PublishColours, DepKey.From(themeEpoch, 0, 0, 0));

            // ── REAL full screen with prior-state restore: the IMMERSIVE SERVICE's (ImmersiveService.cs), keyed by the mode — a remount of this view while
            //    the stage is still wanted leaves the window as it is. The focus scope is the front's (HoldFocus) ──
            var immersive = ImmersiveService.Shared;
            var immersiveHost = _immersiveHost ??= new HooksImmersiveHost(hooks);
            UseLayoutEffect(() =>
            {
                immersive.EnterWindow(ImmersiveKind.Stage, immersiveHost);
                return () => { immersive.ReleaseWindow(ImmersiveKind.Stage, immersiveHost, StageWanted); };
            }, DepKey.Empty);

            // ── unmount: release the cursor override and the hold, close the tip ──
            UseEffect(() => () =>
            {
                if (_cursorHidden) { hooks.SetCursorOverride?.Invoke(this, null); _cursorHidden = false; }
                if (_presenceWatch) { hooks.WatchPointerPresence(false); _presenceWatch = false; }
                Hold(false);                                      // the machine outlives this component on a remount: it must not keep our count
                _tip?.Close();
                _tip = null;
                LyricsPaneShown.Value = false;                    // the lyrics view's gate must not outlive the stage (it ticks only while shown)
                if (!StageWanted()) Playback.OfferEndHold(false); // the stage closed: a running countdown stops (a remount keeps it)
            }, DepKey.Empty);

            // ── the window's pointer edges: a leave of the window and a blur are THE leave (sources `window` and `blur`). A re-entry needs no
            //    handler: the leave forgot the pointer's point, so the next real move over the stage is the machine's ENTER (a reveal) ──
            UseEffect(() =>
            {
                hooks.PointerLeftWindowObserved += _onWindowLeave;
                hooks.WindowBlurObserved += _onWindowBlur;
                hooks.PointerHeldObserved += _onPointerHeld;
                return () =>
                {
                    hooks.PointerLeftWindowObserved -= _onWindowLeave;
                    hooks.WindowBlurObserved -= _onWindowBlur;
                    hooks.PointerHeldObserved -= _onPointerHeld;
                };
            }, DepKey.Empty);

            // ── idle: the engine machine on the HOST TIMER clock, one timer re-armed from NextWakeMs (MediaPlayerElement.cs:390-416, :726-730) ──
            _wake = UseTimeout(_onWake, 1_000f, DepKey.Empty);                           // arms once at mount — harmless (Sync re-arms)
            var idle = _idle;
            idle.Start(_wake.NowMs);
            // a pause, the end or a failure pins the chrome; a load (a video joining, a skip) does not (ChromeIdle.PlaybackOf)
            var chromePlayback = ChromeIdle.PlaybackOf(Playback.PhaseSignal.Value, Playback.Error.Value);
            string playbackFact = Playback.PhaseSignal.Peek() + (Playback.Error.Peek() != Playback.Fault.None ? "/" + Playback.Error.Peek() : "");
            UseEffect(() => { _playbackFact = playbackFact; idle.SetPlayback(chromePlayback, Now()); Sync(); }, DepKey.From((int)chromePlayback));
            // a panel to read and act in keeps the controls, and so does the user's own switch
            UseSignalEffect(() => Hold(ctx.KeepControls.Value || PaneRules.HoldsControls(ctx.Pane.Value)));

            // ── the first-time tip: anchored to the All pictures button's realized node (a SIGNAL, V-U16); it holds the chrome while open ──
            UseSignalEffect(() =>
            {
                var anchor = ctx.PicturesButton.Value;
                if (ctx.PictureNow.Value != PictureKind.Visualizer || anchor.IsNull || _tip is not null || Prefs.Stage.TipSeen()) return;
                ctx.MenuOpen(true);
                _tip = TeachingTip.Show(overlay, () => ctx.PicturesButton.Peek(), tip =>
                {
                    tip.Title = Loc.Get(Strings.Stage.Tip.Title);
                    tip.Body = Loc.Get(Strings.Stage.Tip.Body);
                    tip.ActionButtonContent = Loc.Get(Strings.Stage.Tip.GotIt);
                    tip.ActionButtonIsAccent = true;
                    tip.ActionButtonClick = () => _tip?.Close();
                    tip.PreferredPlacement = TeachingTip.PlacementMode.Bottom;   // nested enum (TeachingTip.cs:48, V-U5)
                    tip.Closed = _ => { Prefs.Stage.SetTipSeen(); _tip = null; ctx.MenuOpen(false); };
                });
            });

            // THE PICTURE IS THE STRUCTURE'S; the zero-size machinery is not its concern.
            var size = vp.Value;
            return Ctx.Provide(StageContext, ctx, new BoxEl
            {
                Width = size.Width, Height = size.Height, ZStack = true, ClipToBounds = true,   // explicit size (V-U49)
                Children = [draw(_view with { Width = size.Width, Height = size.Height }), Machinery(ctx)],
            });
        }

        /// <summary>The parts that draw nothing: the lyrics' demand, the artist's photo (looked up only while the photo is the picture asked for), the
        /// visualizers' clock.</summary>
        static Element Machinery(StageCtx ctx) => new BoxEl
        {
            Width = 0f, Height = 0f, HitTestVisible = false,
            Children =
            [
                Embed.Comp(static () => new LyricFacts()),
                Flow.Show(() => PictureRules.Asked(ctx.Picked.Value, ctx.CoverPicked.Value, ctx.WantVideo.Value) == PictureKind.Artist,
                    Embed.Comp(static () => new HeroFacts())),
                Embed.Comp(static () => new Visualizer.Clock()),
            ],
        };

        /// <summary>What is known of the playing song's lyrics. The DJ's words are never "none"; an answer that could not be had offline is still
        /// pending (the lyrics view says so and offers to retry).</summary>
        static LyricState WordsOf(Track track)
        {
            _ = Lyrics.Store.Changed.Value;
            if (Playback.Dj.CaptionNow().Length > 0) return LyricState.Timed;
            if (!track.IsValid) return LyricState.None;
            if (Lyrics.Store.Doc(track) is { Lines.Count: > 0 } doc) return Lyrics.IsTimed(doc) ? LyricState.Timed : LyricState.Plain;
            string id = Lyrics.Store.IdOf(track);
            return id.Length == 0 || Lyrics.Store.Answered(id) && !Lyrics.Store.AnsweredOffline(id) ? LyricState.None : LyricState.Pending;
        }

        /// <summary>The front is up: Tab stays inside <paramref name="scope"/> and the keys go to the stage's root box, until the returned action hands
        /// focus back to whoever opened the stage (a remount while the stage is still wanted keeps it).
        /// <para>The scope is the front's component node (the context provider's, above the root box); FOCUS goes to the root box, which carries the key
        /// map. Keys route from the focused node UP its ancestors: focus on the provider node never reached the box's handler, so Esc and F11 fell
        /// through as unhandled (Esc then cleared focus) and the stage stayed open.</para></summary>
        internal Action? HoldFocus(NodeHandle scope)
        {
            if (scope.IsNull || _immersiveHost is not { } host) return null;
            ImmersiveService.Shared.PushFocus(ImmersiveKind.Stage, host, scope, focusRoot: _root.IsNull);
            if (!_root.IsNull) host.FocusNode(_root, false);
            return () => ImmersiveService.Shared.ReleaseFocus(ImmersiveKind.Stage, host, StageWanted);
        }

        /// <summary>Focus the stage's root box (the key map's home), as the stage does when it opens.</summary>
        void FocusRoot()
        {
            if (!_root.IsNull) _hooks?.FocusNode?.Invoke(_root, false);
        }

        /// <summary>The controls stay (<paramref name="on"/>): one more menu to the idle machine, taken once.</summary>
        void Hold(bool on)
        {
            if (on == _held) return;
            _held = on;
            _idle.MenuOpen(on, Now());
            Sync();
        }

        /// <summary>The end card's countdown, from the hold as it stands (<paramref name="hold"/>): the card's signals, and the ONE timer armed for
        /// the next whole second; when nothing is left, the release (the card stays up until the advance lands). Reads no signal.</summary>
        void Countdown(Playback.EndHoldFacts hold)
        {
            var ctx = _ctx;
            if (hold.Phase != Playback.EndHold.Counting)
            {
                _countdown.Cancel();
                ctx.EndCard.SetIfChanged(false);
                ctx.EndSeconds.SetIfChanged(0);
                return;
            }
            int left = hold.RemainingMs(Playback.FrameNowMs());
            if (left <= 0) { Playback.ReleaseEndHold(hold.AtMs); return; }
            int seconds = (left + 999) / 1000;
            ctx.EndAtMs.SetIfChanged(hold.AtMs);
            ctx.EndSeconds.SetIfChanged(seconds);
            ctx.EndCard.SetIfChanged(true);
            _countdown.RestartIn(left - (seconds - 1) * 1000);
        }

        /// <summary>The song's colours (one definition, two triggers): the one set everything is drawn in, its accent as the controls take it and the
        /// visualizers' palette. Equality-gated, so the second trigger on the same inputs is a no-op.</summary>
        void PublishColours()
        {
            var ctx = _ctx;
            var track = ctx.RowValue();
            string url = track.IsValid ? Controls.ArtUrl(track.ImageId) ?? "" : "";
            // over a film or a photograph that has the screen the stage is dark whatever the theme: ink on it is read against the picture
            bool dark = !Theming.Roles.R.IsLight || PictureRules.DarkensStage(ctx.PictureNow.Value, ctx.Pane.Value);
            var colours = PlayerPalette.Of(url, dark);
            ctx.Colours.SetIfChanged(colours);
            ctx.Accent.SetIfChanged(AccentSet.From(colours.Accent));
            var palette = PlayerPalette.Visual(url, colours);
            ctx.BasePalette.SetIfChanged(palette);
            if (!_paletteSeeded)
            {
                // the FIRST derivation seeds what the visualizers read, before any child mounts; from here on the clock owns the live palette (it fades to
                // every later base and rotates it on the moments)
                _paletteSeeded = true;
                ctx.Palette.Value = palette;
                ctx.Slab.SetPalette(palette);
                ctx.PosterSlab.SetPalette(palette);
            }
            AccentSignal.SetIfChanged(colours.Accent);
        }

        /// <summary>The stage's keys: Esc, F11 and F leave; L, Q and A press the panels' words, G the list of all pictures; N next, S save, M the mini
        /// player; [ and ] step the visualizer. Everything else is the player bar's own key map (Shell.PlayerKey) so Space / ← → / ↑ ↓ work in full
        /// screen (O9). Media keys need nothing: they arrive through SMTC regardless of focus (Playback.Os.cs:309-323). Any key is activity.</summary>
        void OnKey(KeyEventArgs e)
        {
            _idle.Activity(ChromeActivity.Keyboard, Now());
            Sync();
            if (e.Handled) return;
            if (e.Mods == KeyModifiers.None && e.KeyCode is Keys.Escape or Keys.F11 or Keys.F)
            {
                e.Handled = true;
                Close(_begin, e.KeyCode == Keys.Escape ? "escape" : e.KeyCode == Keys.F11 ? "f11" : "f");
                return;
            }
            int step = e.Ctrl || e.Alt || _ctx.PictureNow.Peek() != PictureKind.Visualizer ? 0 : PictureRules.FaceStep(e.KeyCode);
            if (step != 0) { e.Handled = true; _verbs.StepFace(step, e.Shift); return; }
            if (e.Mods == KeyModifiers.None && !e.IsRepeat && Letter(e.KeyCode)) { e.Handled = true; return; }
            var intent = Shell.PlayerKey(e.KeyCode, true, e.Handled, e.Ctrl || e.Alt, e.Shift);
            if (intent == Shell.PlayerKeyIntent.None) return;
            e.Handled = true;
            switch (intent)
            {
                // The bar's keyboard scrub ladder (5 s → 15 s → 30 s while held, Shift = 1 s): the stage's own seek rail mounts its commit tick.
                case Shell.PlayerKeyIntent.SeekBack: Shell.ScrubController.KeyStep(-1, fine: false); break;
                case Shell.PlayerKeyIntent.SeekForward: Shell.ScrubController.KeyStep(1, fine: false); break;
                case Shell.PlayerKeyIntent.SeekBackFine: Shell.ScrubController.KeyStep(-1, fine: true); break;
                case Shell.PlayerKeyIntent.SeekForwardFine: Shell.ScrubController.KeyStep(1, fine: true); break;
                case Shell.PlayerKeyIntent.VolumeDown: Playback.SetVolume(Math.Clamp(Playback.Volume.Peek() - .05f, 0f, 1f)); break;
                case Shell.PlayerKeyIntent.VolumeUp: Playback.SetVolume(Math.Clamp(Playback.Volume.Peek() + .05f, 0f, 1f)); break;
                case Shell.PlayerKeyIntent.Toggle: if (!e.IsRepeat) PlayerVerbs.Default.TogglePlay("stage.space"); break;
            }
        }

        /// <summary>A letter's verb; false for a letter that has none.</summary>
        bool Letter(int key)
        {
            switch (key)
            {
                case Keys.L: _verbs.TogglePanel(PaneKind.Lyrics); return true;
                case Keys.Q: _verbs.TogglePanel(PaneKind.Queue); return true;
                case Keys.A: _verbs.TogglePanel(PaneKind.Artist); return true;
                case Keys.G: _verbs.TogglePictures(); return true;
                case Keys.N: PlayerVerbs.Default.Next(); return true;
                case Keys.S: PlayerVerbs.Default.ToggleLike(); return true;
                case Keys.M: _ctx.OpenMini(); return true;
                default: return false;
            }
        }

        /// <summary>MediaPlayerElement.Sync (:390-416), verbatim in shape: tick (the bool is IGNORED — V-U10), publish the chrome
        /// value-gated, apply the cursor, re-arm the one timer at NextWakeMs (+∞ = nothing pending, no timer — V-U48).</summary>
        void Sync()
        {
            var vis = _idle;
            if (!vis.Started) return;
            double now = _wake.NowMs;
            vis.Tick(now);
            _ctx.Chrome.SetIfChanged(vis.ChromeVisible);
            // one line per visibility edge, naming the cause and what holds it (a chrome that sticks says why in the owner's log)
            if (vis.ChromeVisible != _loggedVisible)
            {
                _loggedVisible = vis.ChromeVisible;
                Log.Info(Diagnostics.Category, $"[stage.chrome] {(vis.ChromeVisible ? "show" : "hide")} cause={vis.LastCause} holds={ChromeHoldsText(vis.Holds)} menus={vis.MenuHolds} ptr={PointerText()} inside={(PointerOnStage() ? "yes" : "no")}");
            }
            LogHoldEdges(vis);
            // while chrome a window leave must hide is up, the platform also catches the leave no message reports (a window shown over the resting pointer)
            bool watch = vis.ChromeVisible && (vis.Holds & (ChromeHold.Disabled | ChromeHold.Stopped)) == 0;
            if (watch != _presenceWatch && _hooks is { } watchHooks) { _presenceWatch = watch; watchHooks.WatchPointerPresence(watch); }
            if (vis.CursorHidden != _cursorHidden)
            {
                _cursorHidden = vis.CursorHidden;
                if (_cursorHidden) _hooks?.SetCursorOverride?.Invoke(this, CursorId.Hidden);
                else _hooks?.SetCursorOverride?.Invoke(this, null);
            }
            double due = vis.NextWakeMs;
            if (double.IsPositiveInfinity(due)) { _armedDueMs = double.PositiveInfinity; return; }
            if (due < _armedDueMs - 1.0)
            {
                _armedDueMs = due;
                _wake.RestartIn((float)Math.Max(0.0, due - now));
            }
        }

        double Now() => _wake.NowMs;

        /// <summary>A pointer move at <paramref name="w"/> (window DIP). A hover the engine replays with the pointer at rest (a part moved from under it) is
        /// no move.</summary>
        void PointerAt(Point2 w)
        {
            if (w.X == _lastPointer.X && w.Y == _lastPointer.Y) return;
            _lastPointer = w;
            _idle.PointerMoved(w.X, w.Y, Now());
        }

        /// <summary>THE one leave: the pointer is out of the window (<paramref name="source"/> <c>window</c>: onto another monitor, the OS leave's park, a
        /// release outside after a held drag) or the window lost activation (<c>blur</c>; on a blur with the pointer in, the <c>window</c> line comes
        /// first). The controls go at once (YouTube's rule) unless a menu, a panel, a scrub or a stop holds them; the last point is forgotten, so a
        /// move back at the same spot is a real enter.</summary>
        internal void Leave(string source)
        {
            _lastPointer = new(float.NaN, float.NaN);
            _idle.PointerLeftWindow(Now());
            Log.Info(Diagnostics.Category, $"[stage.chrome] exit as=left src={source} ptr={PointerText()}");
            Sync();
        }

        /// <summary>The pointer's window position for the `[stage.chrome]` lines ("x,y" or "none"). Edges only: it formats.</summary>
        string PointerText() => _hooks?.GetPointerPosition?.Invoke() is { } p ? $"{p.X:0},{p.Y:0}" : "none";

        /// <summary>One `[stage.chrome] hold` line per edge of the holds that can pin the chrome (OverControls, Pressed, Scrubbing, Menu, Stopped), so a chrome
        /// that sticks names what pins it. Called from <see cref="Sync"/>; it writes only when a hold flipped.</summary>
        void LogHoldEdges(ChromeIdle vis)
        {
            const ChromeHold watched = ChromeHold.OverControls | ChromeHold.Pressed | ChromeHold.Scrubbing | ChromeHold.Menu | ChromeHold.Stopped;
            var holds = vis.Holds;
            var changed = (holds ^ _loggedHolds) & watched;
            _loggedHolds = holds;
            if (changed == ChromeHold.None) return;
            foreach (var h in s_loggedHolds)
                if ((changed & h) != 0)
                    Log.Info(Diagnostics.Category, $"[stage.chrome] hold {h}={((holds & h) != 0 ? 1 : 0)}{(h == ChromeHold.Stopped ? " phase=" + _playbackFact : "")} ptr={PointerText()} holds={ChromeHoldsText(holds)} menus={vis.MenuHolds}");
        }

        static readonly ChromeHold[] s_loggedHolds = [ChromeHold.OverControls, ChromeHold.Pressed, ChromeHold.Scrubbing, ChromeHold.Menu, ChromeHold.Stopped];

        /// <summary>A hover exit is an in-window HANDOVER (an overlay took the hover): the engine still has the pointer in this window and its position is a
        /// real point over the stage. A missing position (a blur) or one outside (an off-window move, the OS leave's park) is never read as "still
        /// inside": the window's edges decide those.</summary>
        bool PointerHandedOver() => _hooks?.IsPointerInWindow?.Invoke() == true && PointerOnStage();

        /// <summary>The pointer's window position is a real point over the stage (window DIP; the stage fills the window). A missing position
        /// (a blur) or one outside (an off-window move, the OS leave's park at -10000) is not.</summary>
        bool PointerOnStage()
        {
            if (_hooks?.GetPointerPosition?.Invoke() is not { } p) return false;
            var L = _ctx.Layout.Peek();
            return p.X >= 0f && p.Y >= 0f && p.X < L.W && p.Y < L.H;
        }
    }

    /// <summary>The idle chrome's holds as "none" or "Stopped|OverControls": the `[stage.chrome]` line (an edge, never a frame) and the
    /// inspector's `status`.</summary>
    internal static string ChromeHoldsText(ChromeHold h) => h == ChromeHold.None ? "none" : h.ToString().Replace(", ", "|");

    // ══ 2. THE PANEL'S HOST ═════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The panel's core host: WHICH panel shows and the KeepAlive that keeps each one's state (the lyrics view's scroll, follow and measured
    /// rows) across switches. The region (its box, how it comes and goes) and the frame each panel enters in are the structure's
    /// (<c>Stage.Pane</c>).</summary>
    [CoreHost]
    sealed class PaneHost : Component
    {
        StageArtistPaneProps? _artist;   // built once: the facts hold the bio's length cache
        StageGalleryProps? _pictures;
        StagePaneProps? _props;          // built once per stage context: the template re-renders on the context's signals it reads
        PaneKind _last;                  // a closed panel keeps its body while the region fades out, and its state until the next opens

        public override Element Render()
        {
            var ctx = UseContext(StageContext)!;
            if (_props is null || !ReferenceEquals(_props.Stage, ctx))
                _props = new StagePaneProps { Stage = ctx, Panes = (frame, empty) => Panes(ctx, frame, empty) };
            return ViewSlots.View(ViewKeys.StagePane, _props);
        }

        PaneKind Held(PaneKind now) => now == PaneKind.None ? _last : _last = now;

        Element Panes(StageCtx ctx, Func<Element, Element> frame, Func<Element> empty)
            => Flow.KeepAlive(() => Held(ctx.Pane.Value), static p => "pane:" + (int)p, p => p switch
            {
                PaneKind.Lyrics => frame(Lyrics.StagePane(ctx.Slab.Accent)),
                PaneKind.Queue => frame(Queue.StagePane()),
                PaneKind.Artist => frame(ViewSlots.View(ViewKeys.StageArtistPane, _artist ??= ArtistPaneProps(ctx))),
                PaneKind.Pictures => frame(ViewSlots.View(ViewKeys.StageGallery, _pictures ??= new StageGalleryProps { Stage = ctx, Verbs = StageSettingsVerbs.Gallery, VideoMenu = s_videoMenu })),
                _ => empty(),
            });
    }

    /// <summary>Zero-size. Asks for the playing song's lyrics on its change (after the paint: the ask may read a cached file); what comes back is
    /// <c>ctx.Words</c>, the surface's.</summary>
    sealed class LyricFacts : Component
    {
        public override Element Render()
        {
            var ctx = UseContext(StageContext)!;
            var track = ctx.RowValue();
            UseEffect(() => { if (track.IsValid) Lyrics.Store.Ensure(track); }, DepKey.From(track.Slot));
            return new BoxEl { Width = 0f, Height = 0f, HitTestVisible = false };
        }
    }
}
