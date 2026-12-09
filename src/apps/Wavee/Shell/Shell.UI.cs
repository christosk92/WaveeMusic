// ── Shell/Shell.UI.cs ──────────────────────────────────────────────────────────────────────────────────────────────
// window frame (T4a: the host of `Shell.Frame`), the core side of the merged chrome row (T4b: the picture is `Shell.TitleBar`), drill trail,
// narrow drawer (host), not-found page, network chrome, file-drop target + cue (LocalFileActions), the notification panel's host and verbs (A9; its rows are `Overlay.Notifications`)
//
// Role: UI
// Owner: I
// Wave: 4
// Budget: 2600 lines
// Spec: ch 18 §9 (frame UI 3,250, less +Shell.Masthead.UI.cs's 950) + ch 19 §9.4 (300 of its Shell.UI.cs +2,000 share — the panel and its rows; the other 1,700 is +Shell.Overlays.UI.cs)
//
// THE FRAME, BOTTOM-UP (ch 18 §1-§6). Everything under `OverlayHost` is one ZStack:
//
//   tinted[ MaterialLayer · column ]  ·  Stage.Root  ·  Video.PipLayer  ·  Video.FullscreenLayer  ·  Overlays
//         ·  file-drop cue  ·  CommandPalette  ·  drag preview
//
//   The video layers sit BELOW the banner, toast and drop-cue layers: the video is a hole in the UI swapchain (a DestOut
//   erase over a DComp visual beneath it), so everything drawn BEFORE it is erased where it overlaps and everything
//   drawn AFTER it covers the picture. Those layers are pass-through, so the mini player still takes its drag.
//
//   column = 17 zero-size chord boxes · [chrome row] · content region · [player dock]
//            └ the bracketed bands and the content region COLLAPSE (bound Visible, still mounted) under full-screen video
//              OR the fullscreen stage (FrameModel.ChromeMounted): out of layout, paint and hit-test, subtree inactive
//   content region = ZStack[ row(sidebar column · content card · rail gap · rail reservation) · sidebar seam ·
//                            rail overlay(Shell.Panel) · rail seam · narrow drawer ]
//
// T4a (themes plan 6.1): the frame's PICTURE moved to the structure. `FrameRoot` below is the core host (hooks, effects, state
// machines; [CoreHost]) and mounts `Shell.Frame`; the column, the layers and the content region are
// `Themes\Classic\Structure\Views\Frame\ClassicFrame.cs`. The content region's four states (a page, an empty body, the not-found
// page, the offline lane) are decided here (`FrameRules.ContentBodyFor` / `ShowsStrip`) and drawn by `Shell.ContentState`
// (`ClassicContentState.cs`); the keep-alive boundary and its page transition stay in `ContentHost`.
//
// T4c: the frame's small views are the structure's too. The material, the file-drop cue, the command palette, the setup cover
// scrim, the drag chip and the frame-rate overlay are child views the frame mounts from their props (`ShellFrameProps`); the
// narrow drawer (`NarrowDrawer` below) is a [CoreHost] that keeps the Escape key-preview chain and mounts `Shell.NarrowDrawer`; the
// back/forward history menu is `Shell.HistoryMenu`, mounted by `NavHistoryButton`. The pictures are
// `Themes\Classic\Structure\Views\{Drawer,FrameBits,Material,Palette}`; the decisions (the file-drop target, `Setup.Covering`, the drag
// chip resolver, the FPS rule) are the props this file builds.
//
// THE RULE THIS FILE KEEPS: it lays out and binds, it never decides. Every geometry/precedence/gating answer below is a
// call into `Shell.FrameRules`, `Shell.Chrome`, `TabWorkspace`, `Notify` or an owner's rule table — each pinned by a
// test. The frame root renders ONCE for the process: every live value reaches it through a bound prop, a `Flow.Show`
// predicate or an effect, so a resize, a navigation or a theme flip never re-runs this render body.

using System.Globalization;
using FluentGpu;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Input;
using FluentGpu.Localization;
using FluentGpu.Scene;
using FluentGpu.Signals;
using Wavee.HomeUi;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;
using FgMotion = FluentGpu.Dsl.Motion;
using ViewSlots = FluentGpu.Theming.Slots;

namespace Wavee;

public static partial class Shell
{
    // ══ 1. THE MOUNT POINTS AND THE SEAMS ══════════════════════════════════════════════════════════════════════════

    /// <summary>Install the UI half: the frame as the root, the Wave-4 pages, the panel launcher. Called ONCE by the
    /// composition root before <see cref="Run"/>.</summary>
    // MOUNT POINT (stage B contract)
    public static void InstallUi()
    {
        RootFactory = static () => Frame();
        SetPage(RouteKind.History, static (in Route _) => HistoryPage());
        if (NotificationsLauncher is null) NotificationsLauncher = OpenNotificationPanel;
        // The Sync UI (offline plan 10.4-10.6, O12): the status line's sync readings, and "Review" opening the panel at its Sync group.
        SyncUi.Install();
        SyncUi.OpenPanel = ReviewNotifications;

        Actions.InstallUi();   // G-195: Stage.NowPlayingMenu

        // G-193: a rich-text anchor's entity uri → the app's route key, through the SAME table `GoTo` uses.
        Controls.RouteForUri = static uri =>
        {
            var route = For(EntityUri.Parse(uri));
            return route.Kind == RouteKind.NotFound ? null : NameOf(route);
        };

        // G-027: the shell's own three ActionServices verbs. Play/PlayNext/AddToQueue/StartRadio are the queue owner's;
        // IsSaved/SetSaved are User.cs's; every entity file's AppActions.Register call fills the context-menu table —
        // none of those seams live in this file, so they are left null here rather than guessed at.
        Actions.Services.Go = static route => GoTo(route);
        Actions.Services.CurrentRoute = static () => Current.Peek();
        Actions.Services.CurrentDestination = static () =>
        {
            var route = Current.Peek();
            return SidebarPinId.FromRoute(NameOf(route)) is not null ? route : null;   // a destination is what the sidebar can pin
        };
        // The extension registry itself — the customizer's action picker and every BOUND row resolve through it.
        // Idempotent: a second InstallUi (a login-gate re-run) replaces `Registry.Current` with a freshly-built table
        // rather than double-registering into a live one (`Registry.Build`'s own contract).
        Actions.Services.Extensions = Actions.Registry.Build(Actions.Services);
    }

    /// <summary>The window frame. Mounted once by <see cref="RootFactory"/>.</summary>
    // MOUNT POINT (stage B contract)
    public static Element Frame()
    {
        SeedFrameState();
        return Embed.Comp(static () => new FrameRoot());
    }

    /// <summary>The notification panel's body. Opened through <see cref="OpenNotificationPanel"/> (the bell, or the
    /// profile menu's row when the ladder folds the bell).</summary>
    // MOUNT POINT (stage B contract)
    public static Element NotificationPanel() => Embed.Comp(static () => new NotificationPanelView());

    /// <summary>Navigation-frame attribution (0.2.9 <c>NavigationFrameWatch.NoteRoute</c>, which has no 0.3 home yet):
    /// the content host reports every route it activates here. Null = nobody is attributing frames.</summary>
    public static Action<Route>? RouteNoted;

    // The frame's context captures and node handles are ROOT-LIFETIME state (RootScope.cs): each belongs to the tree that
    // mounted it, so a root remount starts them empty and nothing in the new tree can point at a node of the frozen one.
    static readonly RootState<InputHooks?> s_hooksState = new("Shell.Hooks");
    static readonly RootState<SceneStore?> s_sceneState = new("Shell.Scene");
    static readonly RootState<NodeHandle> s_contentRegionState = new("Shell.ContentRegion");
    static readonly RootState<NodeHandle> s_sidebarColumnState = new("Shell.SidebarColumn");

    /// <summary>The frame's context captures, read by the static key handlers and verbs (never a render input).</summary>
    static InputHooks? s_hooks { get => s_hooksState.Value; set => s_hooksState.Value = value; }
    static SceneStore? s_scene { get => s_sceneState.Value; set => s_sceneState.Value = value; }
    static NodeHandle s_contentRegion { get => s_contentRegionState.Value; set => s_contentRegionState.Value = value; }
    /// <summary>The sidebar column's node, read only by the pane-invariant probe (never a render input).</summary>
    static NodeHandle s_sidebarColumn { get => s_sidebarColumnState.Value; set => s_sidebarColumnState.Value = value; }

    /// <summary>The shell MATERIAL cell the page tints publish into (provided through <see cref="ShellMaterial.Slot"/>)
    /// and the neutral owner the content host claims it with for every route that has no colour of its own.</summary>
    internal static readonly Signal<ShellMaterialState> MaterialState = new(default);
    static readonly object s_neutralMaterialOwner = new();

    /// <summary>The material ON SCREEN: <see cref="MaterialState"/> as of the page that is shown (Classic tuning D15). A page swap
    /// decides the new page's claim on the route commit, but the material layer paints it when the swap lands
    /// (<see cref="FrameRules.SwapLanded"/>), so the old page's tint leaves with the old page and the new one cross-fades in with the
    /// new page's enter, never under the leaving body or the skeleton. Inside a page (a grading arriving, a theme flip, an option)
    /// it follows the channel at once.</summary>
    static readonly Signal<ShellMaterialState> PresentedMaterial = new(default);

    static bool s_frameSeeded;

    /// <summary>The persisted chrome state the frame's first layout must already have (no startup animation). Runs once,
    /// before the root component exists, so no subscriber sees the writes.</summary>
    static void SeedFrameState()
    {
        if (s_frameSeeded) return;
        s_frameSeeded = true;
        PanelHost.Shared.SeedSizes();
        if (Session.ShellSection is { } shell) PanelHost.Shared.RestoreSession(shell.RailOpen, shell.RailMode, shell.QueueBeside);
    }

    /// <summary>THE PANEL'S PLACEMENT (TC2, plan 3.2): the window tier's panel rule, published as the frame's facts. Docking follows the
    /// committed window tier (never a fit test of pane + panel + content), so a crossing docks, undocks or adds the second pane on the
    /// crossing frame, where the reservation's change FLIPs the content card and the panels. The floor moves the committed width only when
    /// it changes (a crossing into or out of Huge, a Huge window resized), and a crossing to a one-panel tier folds a lone second pane into
    /// the panel. The tier's pane ARRANGEMENT (contract 1.29) goes out with them: which bodies dock beside the primary and on which side,
    /// capped by the rule's MaxDocked (the structure clamps that by its own option, Zune's `maxDockedPanes`).</summary>
    static void PublishPanelTier(Theming.PanelTierRule rule, float viewportWidth)
    {
        // A tier with a dock line (P6 W4a, WinUI) docks only where the page keeps its floor beside the nav pane and the panel; below it the
        // panel floats at the same width (held on the way back while it is OPEN, so a resize never chatters at the line; a closed panel docks at the line itself). Read live: the nav pane's presented
        // width (a hamburger docks or undocks the panel) and the committed panel width (a seam drag commits on release, never mid-gesture).
        if (rule.Docks && rule.DockContentFloor > 0f)
        {
            var placed = rule.PlacementAt(viewportWidth, Sidebar.PresentedWidth.Value, Ui.RailWidth.Value,
                dockedNow: !Ui.RailOpen.Peek() || Ui.PanelPlacement.Peek() == Theming.Contracts.PanelPlacement.Dock);
            if (placed != rule.Placement) rule = rule with { Placement = placed };
        }
        float floor = rule.FloorFor(viewportWidth);
        var panes = rule.Arrangement;
        Ui.PanelPlacement.SetIfChanged(rule.Placement);
        Ui.RailFits.SetIfChanged(rule.Docks);
        if (panes.Count > 0) Ui.PanelPanes.SetIfChanged(panes);   // kept through a one-pane tier: nothing reads it there, and the next docking tier's lands with it
        Ui.SecondPaneAllowed.SetIfChanged(rule.DocksTwo);
        if (Ui.PanelFloor.Peek() != floor)
        {
            Ui.PanelFloor.Value = floor;
            PanelHost.Shared.FitWidthToFloor(floor);
        }
        PanelHost.Shared.FoldSecondIntoPrimary();
    }

    // ══ 2. THE FRAME ROOT ═════════════════════════════════════════════════════════════════════════════════════════

    // CLAMP-ONLY: no `collapsed` argument, so the engine detent is off and the raw cell reaches the rail floor. The mode,
    // the approach band and the fade are all SidebarResizeRules (read off Sidebar.Seam).
    static Splitter.SplitterOptions SidebarSeamOptionsFor(Theming.NavPanePolicy nav) => new()
    {
        Min = nav.RailWidth, Max = nav.MaxWidth, ShowIndicator = false,
    };

    // The indicator is the drag GUIDE (F243): the rail seam writes Ui.RailDragWidth, so nothing else moves until release;
    // BuildRailSeamParts shows the 2-DIP thumb only while a drag is in flight (never on hover).
    static Splitter.SplitterOptions RailSeamOptionsFor(Theming.PanelPolicy panel) => new()
    {
        Min = panel.MinWidth, Max = panel.MaxWidth, Polarity = SplitterPolarity.Leading, ShowIndicator = true, InvertCollapsed = true,
    };

    /// <summary>The window width the chrome row was last resolved at (the frame's allocation effect): a resolve at the same width is
    /// not a resize, so the promotion reserve does not apply.</summary>
    static float s_chromeResolvedW = float.NaN;

    // The shell chords. KeyPreview is modifier-blind, so every chord rides the dispatcher's accelerator seam (matched after
    // focused routing declines it). Zoom is spelled per VK: Ctrl+Shift+= types "+" on many layouts and the keypad keys are
    // distinct VKs — eight chords, three verbs.
    static readonly KeyAccelerator NewTabChord = new(Keys.T, KeyModifiers.Ctrl);
    static readonly KeyAccelerator PaletteChord = new(Keys.K, KeyModifiers.Ctrl);
    static readonly KeyAccelerator FindChord = new(Keys.F, KeyModifiers.Ctrl);
    // Ctrl+, opens Settings (tuned S1). VK_OEM_COMMA: the engine's key table names no comma key, and the comma sits on this VK on
    // every Windows layout that has one on the main row.
    const int OemCommaVk = 0xBC;
    static readonly KeyAccelerator SettingsChord = new(OemCommaVk, KeyModifiers.Ctrl);
    static readonly KeyAccelerator BackChord = new(Keys.Left, KeyModifiers.Alt);
    static readonly KeyAccelerator ForwardChord = new(Keys.Right, KeyModifiers.Alt);
    // Ctrl+Left / Ctrl+Right skip tracks (Spotify's chord). A focused text editor takes them first (word jump), since
    // accelerators only match after focused routing declines the key; the reducer folds the skip restrictions.
    static readonly KeyAccelerator PrevTrackChord = new(Keys.Left, KeyModifiers.Ctrl);
    static readonly KeyAccelerator NextTrackChord = new(Keys.Right, KeyModifiers.Ctrl);
    static readonly KeyAccelerator FullscreenChord = new(Keys.F11, KeyModifiers.None);
    static readonly KeyAccelerator ZoomInChord = new(Keys.OemPlus, KeyModifiers.Ctrl);
    static readonly KeyAccelerator ZoomInShiftChord = new(Keys.OemPlus, KeyModifiers.Ctrl | KeyModifiers.Shift);
    static readonly KeyAccelerator ZoomInPadChord = new(Keys.Add, KeyModifiers.Ctrl);
    static readonly KeyAccelerator ZoomOutChord = new(Keys.OemMinus, KeyModifiers.Ctrl);
    static readonly KeyAccelerator ZoomOutShiftChord = new(Keys.OemMinus, KeyModifiers.Ctrl | KeyModifiers.Shift);
    static readonly KeyAccelerator ZoomOutPadChord = new(Keys.Subtract, KeyModifiers.Ctrl);
    static readonly KeyAccelerator ZoomResetChord = new(Keys.D0, KeyModifiers.Ctrl);
    static readonly KeyAccelerator ZoomResetPadChord = new(Keys.NumPad0, KeyModifiers.Ctrl);

    static BoxEl Chord(KeyAccelerator chord, Action onFire)
        => new() { Width = 0f, Height = 0f, Shrink = 0f, HitTestVisible = false, Accelerator = chord, OnClick = onFire };

    /// <summary>The eighteen chord boxes the frame's column mounts first, in this order. Behaviour the shell owns (what a chord
    /// DOES is <see cref="FrameVerbs"/>), built once; the structure's frame places them (<c>ShellFrameProps.Chords</c>).</summary>
    static readonly IReadOnlyList<Element> s_chords =
    [
        Chord(NewTabChord, static () => FrameVerbs.Shared.NewTab()),
        Chord(PaletteChord, static () => FrameVerbs.Shared.TogglePalette()),
        Chord(PlaylistJumpChord, static () => FrameVerbs.Shared.TogglePlaylistJump()),
        Chord(FindChord, static () => FrameVerbs.Shared.FocusSearch()),
        Chord(SettingsChord, static () => FrameVerbs.Shared.OpenSettings()),
        Chord(BackChord, static () => FrameVerbs.Shared.GoBack()),
        Chord(ForwardChord, static () => FrameVerbs.Shared.GoForward()),
        Chord(PrevTrackChord, static () => Playback.Previous("ctrl-left")),
        Chord(NextTrackChord, static () => Playback.Next("ctrl-right")),
        Chord(FullscreenChord, static () => FrameVerbs.Shared.ToggleFullscreen()),
        Chord(ZoomInChord, static () => FrameVerbs.Shared.Zoom(+1)),
        Chord(ZoomInShiftChord, static () => FrameVerbs.Shared.Zoom(+1)),
        Chord(ZoomInPadChord, static () => FrameVerbs.Shared.Zoom(+1)),
        Chord(ZoomOutChord, static () => FrameVerbs.Shared.Zoom(-1)),
        Chord(ZoomOutShiftChord, static () => FrameVerbs.Shared.Zoom(-1)),
        Chord(ZoomOutPadChord, static () => FrameVerbs.Shared.Zoom(-1)),
        Chord(ZoomResetChord, static () => FrameVerbs.Shared.Zoom(0)),
        Chord(ZoomResetPadChord, static () => FrameVerbs.Shared.Zoom(0)),
    ];

    /// <summary>The window's core host (T4a): every hook, effect and state machine of the frame, and ONE props record for the
    /// structure's <c>Shell.Frame</c> view. It builds no element and reads no token: the picture is the theme's.</summary>
    [CoreHost]
    sealed class FrameRoot : Component
    {
        readonly Signal<float> _sidebarFade = new(1f);
        readonly Signal<float> _railFade = new(1f);
        readonly Signal<bool> _sidebarDragging = new(false);
        readonly Signal<bool> _railDragging = new(false);
        /// <summary>A module watch page's stage would host what is playing — split from the resize-rate effect so the
        /// playable-uri reads run at navigation/track rate, not per resize pixel.</summary>
        readonly Signal<bool> _pageStageHosts = new(false);

        bool _bandSeeded;
        /// <summary>The window and content tiers of this root (T3b): created with the first render on the ACTIVE structure's
        /// ladders, so a theme switch (a new root) re-resolves them with the new structure's.</summary>
        WindowTiers.Binding? _tiers;
        TemplateParts? _seamParts;
        TemplateParts? _railSeamParts;
        readonly ZoomService.AutoLoop _autoZoom = new();
        Video.PlacementState _videoWas = Video.State.Surface.Peek();
        bool _railWas = Ui.RailOpen.Peek();
        Video.DockedHost _hostWas = Video.DockedHost.Rail;

        /// <summary>This root's state scope (<see cref="RootScope"/>): adopted at the first render, ended by the unmount cleanup of
        /// the process-lifetime effect below. A theme switch unmounts this component and mounts a new one.</summary>
        RootScope? _scope;

        public override Element Render()
        {
            if (_scope is null)
            {
                _scope = RootScope.Begin();
                // The omnibar model is process state; the facts its mounted forms hold go with this root.
                _scope.OnDispose(static () => s_omnibar.ResetMountedFacts(SearchFocusRequest.Peek()));
                // The window's theme-transaction runner goes with this root (a remount binds it again in the new root's render).
                _scope.OnDispose(static () => Theming.ThemeHost.BindTransactions(null));
            }
            s_hooks = UseContext(InputHooks.Current);
            Theming.ThemeHost.BindTransactions(s_hooks);
            s_scene = Context.Scene;
            Appearance.BindTransition(UseContext(ThemeControl.Request));
            var post = UsePost();
            var overlay = UseContext(Overlay.Service);
            s_frameOverlay = overlay;   // where "Review" opens the panel before a bell has (the Sync UI)
            _seamParts ??= BuildSeamParts(overlay);
            _railSeamParts ??= BuildRailSeamParts(_railDragging);
            // The structure's policies, read tracked: a theme switch or a policy-moving option re-renders the frame with the new seams.
            var policies = ShellPolicy.Tracked;
            // The engine's toast lane floats above the docked player bar: the overlay lane docks it per band (`OverlayFit.Toasts`, TC9).
            var vp = UseContextSignal(Viewport.Size);
            var zoom = UseContextSignal(Viewport.Zoom);

            // THE WINDOW TIERS (T3b, plan 3.2-3.3): resolved here from the layout viewport through the active structure's
            // ladders. A first mount is final in its own frame; a crossing after mount is committed by the host on the first
            // frame that is not resized (the resized frame keeps the old tier), so the band below changes on that frame and
            // the pane, the content card and the player bar FLIP instead of snapping.
            var tiers = _tiers ??= WindowTiers.ForActiveStructure(vp);
            tiers.Begin(Context);

            // The window band's FIRST value is known only here; seed it before the column mounts so a small launch lays out as
            // a rail (or no pane) on frame one (no subscriber reads it yet).
            if (!_bandSeeded)
            {
                _bandSeeded = true;
                // The pane's resting width for the first tier (contract 1.21: Classic Huge 320 while never resized), before the seed lays it out.
                Sidebar.FollowTier(tiers.WindowNow, policies.NavPane);
                var size0 = vp.Peek();
                // A structure without a nav tree presents no pane from the first frame (P5 ZK).
                var pane0 = FrameModel.Gate(FrameModel.Seed(new WindowFacts(size0.Width, size0.Height), tiers.WindowNow,
                    Sidebar.UserCollapsed.Peek(), Sidebar.Editing.Peek(), Sidebar.Width.Peek(), policies.NavPane), ShellCaps.Now.NavTree);
                Sidebar.Band.SetIfChanged(pane0.Band);
                Sidebar.Mode.SetIfChanged(pane0.Mode);
                Sidebar.PresentedWidth.SetIfChanged(pane0.PresentedWidth);
                // The panel's placement is known before the first layout too, so a launch at any size lays the panel out where it belongs.
                PublishPanelTier(policies.Panel.For(tiers.WindowNow), size0.Width);
            }
            // The content tier is estimated from the sidebar the seed above just settled, then the facts are published.
            tiers.Complete(Context);

            // THE WINDOW BAND (design V.1): the window tier read as a band — the ONLY way the window width reaches the sidebar.
            UseSignalEffect(() =>
            {
                var current = Sidebar.Band.Peek();
                // The band is the window tier (another structure's ladder re-bands the window in place, with its hysteresis).
                var next = FrameModel.BandOf(tiers.Window);
                if (next != current) Sidebar.Band.Value = next;
                // Tracked, and also when the band did not move: a policy whose band stopped having an overlay closes it.
                if (FrameModel.ClosesOverlay(next, ShellPolicy.Tracked.NavPane)) Sidebar.OverlayOpen.SetIfChanged(false);
            });
            // THE SYNC UI (offline plan 10.4-10.6, O12): the 2 s rule's timer and the two outbox toasts follow the outbox and the connection.
            UseSignalEffect(static () => SyncUi.Watch());
            // THE SIDEBAR'S DESIGN (M7a): the layout and the density are the structure's options (published as the pane policy). A change that did
            // not come through a verb of the sidebar (the Settings options, the palette's option commands, a theme switch) reaches the sidebar here.
            UseSignalEffect(static () => Sidebar.FollowDesign(ShellPolicy.Tracked.NavPane));
            // THE SIDEBAR'S STATE (M7b): the pane's width and collapse and the Library's view are the active theme's state; another theme brings its own.
            UseSignalEffect(static () => { _ = Theming.ThemeState.Scope.Value; Sidebar.FollowThemeState(); });
            // THE PANE'S RESTING WIDTH PER TIER (contract 1.21): a pane the user never resized follows the window tier's width (Classic Huge 320).
            UseSignalEffect(() => Sidebar.FollowTier(tiers.Window, ShellPolicy.Tracked.NavPane));
            // The title bar's pane toggle is disabled while the sidebar is being edited (a plain signal mirrored here), and under a
            // structure without a nav tree (P5 ZK: there is no pane to toggle).
            UseSignalEffect(static () => s_paneToggleEnabled.SetIfChanged(ShellCaps.Tracked.NavTree
                && SidebarPaneModeRules.CanTogglePane(Sidebar.Band.Value, Sidebar.Editing.Value, ShellPolicy.Tracked.NavPane)));
            // THE TABS CAPABILITY (P5 ZK, owner Q4): a structure without tabs collapses the workspace to the active tab (the others parked
            // and persisted), one with tabs brings them back. Tracked, so it lands in the transaction that changed the capability.
            UseSignalEffect(static () => FollowTabsCapability(ShellCaps.Tracked.Tabs));
            // THE ONE PRESENTATION EFFECT: ① the mode, ② the presented width. A live drag presents Track(seam). It never
            // writes Sidebar.Width or UserCollapsed (those are the preference, persisted at commit).
            UseSignalEffect(() =>
            {
                var size = vp.Value;
                var band = Sidebar.Band.Value;
                bool editing = Sidebar.Editing.Value;
                bool collapsed = Sidebar.UserCollapsed.Value;
                float expandedWidth = Sidebar.Width.Value;
                // The seam is read only while a drag is being presented (a conditional subscription, as always).
                var nav = ShellPolicy.Tracked.NavPane;
                bool dragging = FrameModel.PresentsDrag(_sidebarDragging.Value, band, nav);
                float seam = dragging ? Sidebar.Seam.Value : 0f;
                // A structure without a nav tree presents no pane at all (P5 ZK); the stored width and collapse are left alone.
                var pane = FrameModel.Gate(FrameModel.Present(new WindowFacts(size.Width, size.Height), band, collapsed, editing, expandedWidth,
                    dragging, seam, nav), ShellCaps.Tracked.NavTree);
                if (dragging)
                {
                    Sidebar.Mode.SetIfChanged(pane.Mode);
                    Sidebar.PresentedWidth.SetIfChanged(pane.PresentedWidth);
                    _sidebarFade.SetIfChanged(pane.Fade);
                    return;
                }
                _sidebarFade.SetIfChanged(pane.Fade);
                Sidebar.Mode.SetIfChanged(pane.Mode);
                Sidebar.PresentedWidth.SetIfChanged(pane.PresentedWidth);
            });
            UseSignalEffect(() => FgMotion.SetLayoutTransitionsSuppressed(MotionSuppressionSource.AppResize, _sidebarDragging.Value));
            // F243: a rail drag ends (the splitter clears `dragging` AFTER its commit). A COMMITTED drag already made the
            // preview equal; a CANCELLED one never commits, so the preview falls back to the committed width here.
            // A drag that CLOSED the panel (past the minimum) leaves the preview at the width the panel closed at while it is closed, so a
            // frame that binds the live width slides it out at that width; the preview comes back to the committed width when it opens.
            UseSignalEffect(() =>
            {
                if (_railDragging.Value || !Ui.RailOpen.Value) return;
                float committed = Ui.RailWidth.Peek();
                if (Ui.RailDragWidth.Peek() != committed) Ui.RailDragWidth.Value = committed;
            });
            // A drag past the minimum closes the panel mid-gesture: the layout transitions the drag suppressed (the seam follows the pointer
            // with no motion) come back for the close, so the page and the panel ease out as a button's close does, not in one frame.
            UseSignalEffect(() =>
            {
                if (!Ui.RailOpen.Value && _railDragging.Peek()) FgMotion.SetLayoutTransitionsSuppressed(MotionSuppressionSource.AppResize, false);
            });
            // Session chrome, not a preference: reopening restores the rail exactly as it was.
            UseSignalEffect(static () => Session.CaptureShell(Ui.RailOpen.Value, (int)MixEditSession.Persisted(Ui.Mode.Value), Ui.QueueBeside.Value));

            // ── large-display auto-zoom (ch 18 W24; plan 3.2, C1b): the window's base extent → the pure control loop ──
            // A SETTLED size (a maximize, restore, Snap, a drag release, a DPI or monitor change) steps HERE, synchronously: this
            // effect runs in the layout phase of the resized frame that carries the size, so the new zoom is written there
            // (the zoom write gives one more resized frame) and the old zoom is never on screen for 500 ms. Inside the OS modal
            // size-move loop nothing is rescaled (the drag's end is the settled size). The base is the viewport times the zoom,
            // zoom-invariant, so our own write re-fires this effect with the same base: Unchanged. The zoom is Peeked (the host
            // writes the viewport and the zoom in the same paint, before any effect runs); a zoom someone else moved is the
            // trailing effect's business below.
            var modal = UseContextSignal(Viewport.InModalLoop);
            UseSignalEffect(() =>
            {
                var size = vp.Value;
                bool inModal = modal.Value;
                float z = zoom.Peek();
                float baseW = size.Width * z, baseH = size.Height * z;
                ZoomService.NoteWindow(baseW);
                if (_autoZoom.Arrive(Environment.TickCount64, baseW, baseH, inModal) == ZoomService.SizeArrival.Settled)
                    _autoZoom.Step(ZoomService.Mode, baseW, baseH, z, static run => run());
            });
            // A STREAM of sizes (a second one within DebounceMs of the previous, e.g. a scripted resize animation) waits here for
            // the quiet; an isolated size was already settled above and finds nothing left to do. The debounce is only the
            // quiet timer: the step uses the loop's LATEST base, never the debounced copy, which a settled step above may have
            // outrun (a stale base would undo the zoom just written). The zoom is tracked, as it always was: a Ctrl+-, the wheel
            // or the palette moving it in Auto re-runs this at once, and the loop pins Manual instead of undoing the pick.
            var quiet = UseDebouncedValue(() =>
            {
                var size = vp.Value;
                float z = zoom.Value;
                return new Size2(size.Width * z, size.Height * z);
            }, ZoomService.DebounceMs);
            UseSignalEffect(() =>
            {
                _ = quiet.Value;
                float z = zoom.Value;
                if (_autoZoom.TryGetLatest(out float baseW, out float baseH))
                    _autoZoom.Step(ZoomService.Mode, baseW, baseH, z, post);
            });
            // Zoom persistence: the settled value only, so a held chord or a wheel spin writes once.
            var zoomSettled = UseDebouncedValue(() => zoom.Value, ZoomService.DebounceMs);
            UseSignalEffect(() => ZoomService.PersistSettled(zoomSettled.Value));

            // ── the process-lifetime subscriptions (stage-2 wiring, owner-I report) ──
            var rootScope = _scope;
            UseEffect(() =>
            {
                var hooks = s_hooks;
                Action<int> onNav = static which => { if (which == 0) GoBack(); else GoForward(); };
                Func<float, bool> onWheel = static notch => { ZoomStep(notch > 0f ? +1 : -1); return true; };
                Action onColors = Appearance.OnSystemColorsChanged;
                FluentApp.AppNavigationCommand += onNav;
                FluentApp.SystemColorsChanged += onColors;
                if (hooks is not null) hooks.ZoomWheel = onWheel;
                Diagnostics.SidebarPaneFrame = s_paneFrame;
                // The toast activation → deep-link hop: a toast reaches exactly the destinations a link can.
                Notify.HostInstall(post, static raw => ApplyDeepLink(raw));
                DrainActivation();   // a payload parked before the window existed (later ones: Shell.Host.OnActivationRedirected posts the drain)
                // G-010: the window is guaranteed to exist by the time the frame's mount effect runs (this component
                // IS the window's content), so activation no longer waits on the FIRST reducer effect to happen to
                // land after it. `Activate` itself is idempotent (`s_active` gate) and self-heals a hwnd of 0.
                Playback.Os.Activate(FluentApp.WindowHandle, Playback.Snap());
                return () =>
                {
                    FluentApp.AppNavigationCommand -= onNav;
                    FluentApp.SystemColorsChanged -= onColors;
                    if (hooks is not null && ReferenceEquals(hooks.ZoomWheel, onWheel)) hooks.ZoomWheel = null;
                    if (ReferenceEquals(Diagnostics.SidebarPaneFrame, s_paneFrame)) Diagnostics.SidebarPaneFrame = null;
                    RootScope.End(rootScope);   // LAST: the root-lifetime state (handles, overlays, pivots) goes with this tree
                };
            }, DepKey.Empty);

            // ── the published derived facts ──
            UseSignalEffect(static () =>
                Auth.SetIfChanged(FoldAuth(Spotify.Status.Value, Spotify.Fault.Value, Platform.Args.Fake || Platform.HasStoredCredential())));   // --fake presents its seeded account as signed in (G-065)
            // The friends feed reloads on a push only while someone can see the panel: minimised, hidden or covered, it owes
            // one load for when the window is seen again (#277).
            UseSignalEffect(static () => Spotify.Friends.OnWindowHidden(s_hooks?.WindowOccluded?.Value ?? false));
            UseSignalEffect(() => _pageStageHosts.SetIfChanged(
                Video.DockedHosting.PageStageHosts(Ui.ActiveStagePlayable.Value, Playback.CurrentId.Value.Text)));
            UseSignalEffect(() => PublishPanelTier(ShellPolicy.Tracked.Panel.For(tiers.Window), vp.Value.Width));
            // A policy change (a theme switch) moves the panel's bounds: the committed width follows them. The stored preference is
            // left alone, so the next launch loads it again through the new bounds.
            UseSignalEffect(() => PanelHost.Shared.FitWidthTo(ShellPolicy.Tracked.Panel));
            // The video host-capability REPORT (an input to the availability intersection, never chrome state). Reads the
            // published fit, so it runs when a fact flips rather than per resize pixel.
            UseSignalEffect(() =>
            {
                bool fits = Ui.RailFits.Value;
                bool pageStage = _pageStageHosts.Value;
                var hooks = s_hooks;
                var cap = (Video.DockedHosting.DockedHostAvailable(fits, pageStage) ? Video.PlacementSet.Docked : Video.PlacementSet.None)
                        | Video.PlacementSet.Floating
                        | ((hooks?.CanOpenDetachedWindow?.Invoke() ?? true) ? Video.PlacementSet.Detached : Video.PlacementSet.None)
                        | (hooks?.WindowSetFullscreen is not null ? Video.PlacementSet.Fullscreen : Video.PlacementSet.None);
                Video.State.HostCapability.SetIfChanged(cap);
            });

            // ── the rail ↔ docked-video coupling (B1, B6, B7, B13): ONE effect over the two drivers, reacting to the RESULT
            //    of whatever wrote them. The writes are posted: both drivers are read here. ──
            UseSignalEffect(() =>
            {
                bool railOpen = Ui.RailOpen.Value;
                var state = Video.State.Surface.Value;
                var host = Video.DockedHosting.HostFor(Video.PlacementCore.Resolve(state), Ui.ActiveStagePlayable.Value,
                    Playback.CurrentId.Value.Text);
                bool wasOpen = _railWas;
                var prev = _videoWas;
                var hostBefore = _hostWas;
                _railWas = railOpen;
                _videoWas = state;
                _hostWas = host;

                RailMode? dockMode = state.Requested == Video.SurfacePlacement.Docked && prev.Requested != Video.SurfacePlacement.Docked
                    ? Rail.VideoCoupling.ModeOnDock(railOpen, host) : null;
                var demoteTo = !railOpen && wasOpen ? Rail.VideoCoupling.OnRailClosed(state, host) : Video.SurfacePlacement.None;
                bool reDock = railOpen && !wasOpen && Rail.VideoCoupling.ReDockOnRailOpen(state);
                bool leftDock = prev.Requested == Video.SurfacePlacement.Docked && state.Requested != Video.SurfacePlacement.Docked;
                bool closeRail = Rail.VideoCoupling.CloseRailOnVideoLeft(Ui.Mode.Peek(), leftDock, hostBefore);
                if (dockMode is not null || demoteTo != Video.SurfacePlacement.None || reDock || closeRail)
                    post(CouplingWrites(dockMode, demoteTo, reDock, closeRail));
            });

            // ── the merged chrome row's allocation: recomputed per pixel, published only when a stage flips ──
            UseSignalEffect(static () =>
            {
                _ = TabsVersion.Value;
                float seeded = Chrome.SeedTabExtent(s_tabExtent.Peek(), Tabs.Count, Tabs.PinnedCount, ShellPolicy.Tracked.Chrome.Budget);
                s_tabExtent.SetIfChanged(seeded);
            });
            UseSignalEffect(() =>
            {
                float w = vp.Value.Width;
                var old = ChromeLayout.Peek();
                // The identity chip's FORM is a budget input, not a decoration: "Connecting" and "Reconnect" are 58-68
                // DIP wider than the avatar, well past the 16-DIP gutter cushion (#88). Reading it here also subscribes
                // this effect to the auth fold, so a sign-in or a resume RE-ALLOCATES the row instead of overflowing it.
                // The BUDGET is the window tier's (tracked): Classic's Compact row folds the tab strip into a count button and its Huge row
                // seats a wider search and wider tabs. The tier commits on the first frame that is not resized, so the row re-allocates
                // once per crossing, on the frame the crossing animates.
                // THE CAPABILITIES (P5 ZK): no forward button drops Forward from the budget; no tabs drops the whole tab island.
                var caps = ShellCaps.Tracked;
                // THE NAME is priced at what it measures (PriceName also subscribes this effect to the identity: a name landing re-allocates).
                // The promotion reserve is for a resize drag only: at an unchanged width (sign-in settling the chip, the name landing,
                // a tab closing) a stage that fits enters at once.
                // The first resolve is not a resize either: the seed it would hold against was never on screen.
                bool resized = !float.IsNaN(s_chromeResolvedW) && w != s_chromeResolvedW;
                s_chromeResolvedW = w;
                var budget = ShellCaps.Budget(ShellPolicy.Tracked.Chrome.BudgetFor(tiers.Window), caps);
                float extent = budget.ReserveSearchSpace ? budget.TabMinW : s_tabExtent.Value;
                var next = Chrome.Resolve(w, extent, old, FrameRules.ChipFor(Auth.Value, Connectivity.State.Value, Connectivity.Account.Value),
                    PriceName(budget), caps.ShowsTabStrip, resized);
                if (FrameRules.ReissueSearchFocus(old.SearchMode, next.SearchMode, s_omnibar.SearchFocused.Peek(), s_omnibar.FlyoutOpen.Peek()))
                    s_omnibar.Focus();
                ChromeLayout.SetIfChanged(next);
            });

            // ── the material on screen: the page channel as of the shown page (D15) ──
            UseSignalEffect(static () =>
            {
                var m = MaterialState.Value;
                if (FrameRules.SwapLanded(Shown.Value, Current.Peek())) PresentedMaterial.Value = m;
            });

            // ── the material mirror: the material on screen → the model's TintOwner (the chrome's settled colour fact) ──
            UseSignalEffect(static () =>
            {
                var m = PresentedMaterial.Value;
                bool neutral = m.Owner is null || ReferenceEquals(m.Owner, s_neutralMaterialOwner) || (m.Tint is null && m.Wash is null);
                Material.SetIfChanged(neutral
                    ? TintOwner.Neutral
                    : new TintOwner(TintClaimantOf(Current.Peek()), m.Tint is { } t ? PackArgb(t) : 0u, true));
            });

            // ── the track-boundary announce (only when an AT client listens) ──
            UseSignalEffect(static () =>
            {
                var cur = Playback.Current.Value;
                if (cur.IsNone || cur.Kind != EntityKind.Track || !Announcer.IsAvailable) return;
                var track = new Track(cur.Slot);
                string title = track.Title;
                if (title.Length == 0) return;
                string artist = track.CreditLine;
                Announcer.SayThrottled(artist.Length == 0 ? title : title + ", " + artist);
            });

            // THE PICTURE IS THE STRUCTURE'S (T4a). Everything above wired the window's hooks, effects and state machines; the
            // column, the layers, the content region and its seams are the `Shell.Frame` template's. The root still renders ONCE
            // for the process: the props freeze at mount, and every live value reaches the template through a signal or a Func.
            var frame = ViewSlots.View(ViewKeys.ShellFrame, FrameProps(vp, policies));

            // HomeBoardStore (pinned Home): the per-account Home document, provided at the shell root beside the material cell.
            // The engine's toast lane reads its geometry (side margin, card widths, the action's size) from the band the window is in: a thunk over the
            // facts, so the lane follows a tier crossing although this root renders once (`OverlayFit.ToastLane`, the structure's `ToastDock.Lane`).
            return Ctx.Provide(HomeBoardStore.Slot, HomeBoardStore.Instance,
                Ctx.Provide(ShellMaterial.Slot, MaterialState,
                    Ctx.Provide(Toast.Lane, OverlayFit.ToastLane, OverlayHost.Create(frame))));
        }

        /// <summary>The props of the structure's frame: the live values as read-only signals and Funcs, the behaviour this host wired
        /// (chords, key handler, file-drop target, realized-node captures, the two seams' splitters) and the element builders of the
        /// surfaces that have no key of their own yet. Nothing here is presentation.</summary>
        ShellFrameProps FrameProps(IReadSignal<Size2> vp, Theming.ThemePolicies policies) => new()
        {
            Viewport = vp,
            SidebarFade = _sidebarFade,
            RailFade = _railFade,
            SidebarPresentedWidth = Sidebar.PresentedWidth,
            RailWidth = Ui.RailWidth,
            RailLiveWidth = Ui.RailDragWidth,
            ChromeMounted = s_chromeMounted,
            ImmersiveOpen = static () => Ui.ImmersiveLyrics.Value,
            SidebarPaneDocked = static () => Sidebar.Mode.Value != SidebarPaneMode.Minimal,
            RailFloats = static () => FrameRules.RailFloats(Ui.RailOpen.Value, Ui.RailFits.Value),
            // THE W12 TRAP lives in FrameRules.SidebarPaneWidth: a drag peek presents the pane expanded, so the clipped column widens with it.
            SidebarColumnWidth = static () => FrameRules.SidebarPaneWidth(Sidebar.DragPeek.Value, Sidebar.Width.Value, Sidebar.PresentedWidth.Value),
            // No seam under a structure without a nav tree (P5 ZK): there is no pane beside the content.
            SidebarSeamWidth = static () => FrameRules.SidebarSeamWidth(ShellCaps.Tracked.NavTree && SidebarPaneModeRules.SeamVisible(Sidebar.Band.Value)),
            RailGapWidth = static () => FrameRules.RailGapWidth(Ui.RailOpen.Value, Ui.RailFits.Value),
            RailReservedWidth = static () => FrameRules.RailReservedWidth(Ui.RailOpen.Value, Ui.RailFits.Value, Ui.RailWidth.Value),
            RailSeamWidth = static () => FrameRules.RailSeamWidth(Ui.RailOpen.Value, Ui.RailFits.Value),
            // At the content's edge: past every open docked pane with the gap the frame lays before it (WinUI's Huge pane docks flush, BEFORE the primary).
            RailSeamX = () => FrameRules.RailSeamX(vp.Value.Width, MathF.Max(Ui.RailDragWidth.Value, Ui.PanelFloor.Value),
                FrameRules.PanesWidth(PanelHost.Shared.PaneOpen(0), PanelHost.Shared.PaneOpen(1), PanelHost.Shared.PaneWidth(), policies.Panel.PaneGap)),
            PanelPlacement = static () => Ui.PanelPlacement.Value,
            SecondPanelOpen = static () => PanelHost.Shared.SecondOpen(),
            SecondPanelWidth = static () => PanelHost.Shared.SecondWidth(),
            SecondGapWidth = static () => FrameRules.SecondGapWidth(PanelHost.Shared.SecondOpen()),
            SecondReservedWidth = static () => FrameRules.SecondReservedWidth(PanelHost.Shared.SecondOpen(), PanelHost.Shared.SecondWidth()),
            SecondPanel = RailWiring.SecondPane,
            DockedPanes = RailWiring.DockedPanes,
            Chords = s_chords,
            OnKeyDown = OnShellKey,
            FileDrop = DropAnywhere.Window,   // drop anywhere (#240 §3.15): the catch-all under every precise target
            OnSidebarColumnRealized = static h => s_sidebarColumn = h,
            OnContentRegionRealized = static h => { s_contentRegion = h; PublishScrimClip(); },
            OnContentRegionBounds = static _ => PublishScrimClip(),
            TitleBar = TitleBarProps(),
            PlayerBar = PlayerBarHost.Props,
            Material = new MaterialProps { State = PresentedMaterial },
            ContentHost = static () => Embed.Comp(static () => new ContentHost()),
            NavPane = Sidebar.DockedPaneProps,
            SidebarSeam = () => Splitter.Create(Sidebar.Seam, () => Sidebar.CommitSeam(), SidebarSeamOptionsFor(policies.NavPane),
                fade: _sidebarFade, dragging: _sidebarDragging, parts: _seamParts),
            Panel = RailWiring.Panel,
            RailSeam = () => Splitter.Create(Ui.RailDragWidth, PanelHost.CommitWidth, RailSeamOptionsFor(policies.Panel), collapsed: Ui.RailOpen,
                fade: _railFade, dragging: _railDragging, parts: _railSeamParts),
            NarrowDrawer = static () => Embed.Comp(static () => new NarrowDrawer()),
            StageRoot = Stage.RootProps,
            VideoPipLayer = static () => Video.PipLayer(),
            VideoFullscreenLayer = static () => Video.FullscreenLayer(),
            Overlays = static () => Overlays(),
            FileDropCue = DropAnywhere.Props,
            CommandPalette = s_paletteProps,
            CoverScrim = s_coverScrimProps,
            DragChip = s_dragChipProps,
            Fps = s_fpsProps,
        };
    }

    static readonly Func<bool> s_chromeMounted = static () => FrameFacts.ChromeMounted();

    static readonly Action s_drainActivation = DrainActivation;

    static Action CouplingWrites(RailMode? dockMode, Video.SurfacePlacement demoteTo, bool reDock, bool closeRail) => () =>
    {
        if (dockMode is { } mode)
        {
            Ui.Mode.Value = mode;
            Ui.RailOpen.Value = true;
        }
        if (demoteTo != Video.SurfacePlacement.None) Video.State.Demote(demoteTo);
        if (reDock) Video.State.OpenAt(Video.SurfacePlacement.Docked);
        if (closeRail) Ui.RailOpen.Value = false;
    };

    static uint PackArgb(ColorF c)
    {
        static uint B(float v) => (uint)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
        return (B(c.A) << 24) | (B(c.R) << 16) | (B(c.G) << 8) | B(c.B);
    }

    // ── 2.1 the frame's verbs ───────────────────────────────────────────────────────────────────────────────────────

    static void DrainActivation()
    {
        string raw = TakePendingActivation();
        if (raw.Length > 0) ApplyDeepLink(raw);
    }

    // -- 2.2 the sidebar seam: keyboard, double-click, context menu ---------------------------------------------------

    /// <summary>Parts for the seam root: a focusable slider (left/right nudge, Shift x5, Home/End, Enter/Space toggles), a
    /// double-click that toggles the pane, and the layout context menu. Splitter re-asserts only its mechanics (size,
    /// cursor, drag handlers), so these survive.</summary>
    static TemplateParts BuildSeamParts(IOverlayService overlay)
    {
        var parts = new TemplateParts();
        parts[Splitter.PartRoot] = b => (b with
        {
            Focusable = true, TabStop = true, AllowFocusOnInteraction = false, Role = AutomationRole.Slider,
            OnKeyDown = OnSeamKey,
            OnPointerPressed = static e => { if (e.ClickCount == 2) Sidebar.TogglePane(); },
        }).WithContextMenu(overlay, () => SeamPaneMenu(overlay));
        return parts;
    }

    /// <summary>The seam's right-click is the sidebar's pane menu (§P4.6): the rows the footer ⋯ opens, on the same
    /// overlay host. Built here rather than through <c>PaneView.PaneMenu</c>, which is per-pane and not reachable from the
    /// seam's static parts.</summary>
    static ContextMenuModel? SeamPaneMenu(IOverlayService overlay)
    {
        Sidebar.SidebarMenus.Overlay = overlay;
        return new ContextMenuModel(Sidebar.SidebarMenus.Map(SidebarMenuModel.Pane(Sidebar.Layout.Peek(), Sidebar.State, Sidebar.Density.Peek(),
            Sidebar.Editing.Peek(), Sidebar.SidebarMenus.LockingNames(), Theming.ThemeHost.Declares(Theming.NavPaneOptionIds.Layout),
            Theming.ThemeHost.Declares(Theming.NavPaneOptionIds.Density), Sidebar.LibraryView.Peek())));
    }

    /// <summary>The rail seam's guide: the splitter's 2-DIP thumb, bound to the drag so it shows while the pointer is down
    /// and never on hover (the rail itself does not move until release).</summary>
    static TemplateParts BuildRailSeamParts(Signal<bool> dragging)
    {
        var parts = new TemplateParts();
        parts[Splitter.PartIndicator] = b => b with
        {
            HoverOpacity = float.NaN, PressedOpacity = float.NaN,
            Opacity = Prop.Of(() => dragging.Value ? 1f : 0f),
        };
        return parts;
    }

    static void OnSeamKey(KeyEventArgs e)
    {
        if (e.Handled) return;
        switch (e.KeyCode)
        {
            case Keys.Left: Sidebar.StepSeam(-1, e.Shift); break;
            case Keys.Right: Sidebar.StepSeam(+1, e.Shift); break;
            case Keys.Home: Sidebar.SetExpandedWidth(ShellPolicy.Now.NavPane.MinWidth); break;
            case Keys.End: Sidebar.SetExpandedWidth(ShellPolicy.Now.NavPane.MaxWidth); break;
            case Keys.Enter or Keys.Space: Sidebar.TogglePane(); break;
            default: return;
        }
        e.Handled = true;
        Announcer.Say(Sidebar.UserCollapsed.Peek()
            ? Loc.Get("sidebar.seam.announceCollapsed")
            : Loc.Format("sidebar.seam.announceWidth", ("width", (int)Sidebar.Width.Peek())));
    }

    /// <summary>F11 — closes the fullscreen stage if it is up; otherwise exits / enters video fullscreen; otherwise opens
    /// the stage (an empty stage is allowed; <c>Stage.Open</c> itself refuses over fullscreen video). With focus inside a
    /// player the element consumes F11 first (focused routing precedes accelerators), so exactly one of them fires.</summary>
    internal static void ToggleVideoFullscreen()
    {
        switch (FrameRules.F11(Video.State.IsFullscreen, Video.State.IsActive, Ui.ImmersiveLyrics.Peek()))
        {
            case FrameRules.FullscreenToggle.Enter: Video.State.EnterFullscreen(); break;
            case FrameRules.FullscreenToggle.Exit: Video.State.ExitFullscreen(); break;
            case FrameRules.FullscreenToggle.CloseStage: Stage.Close(null, "f11-shell"); break;   // the stage root normally takes F11 first; this is the unfocused fallback (no flight) — V-U43
            case FrameRules.FullscreenToggle.OpenStage: Stage.Open(null, "f11"); break;           // no shared-element flight from a key press; an empty stage is allowed
        }
    }

    /// <summary>Bare Escape and Space bubble here after every focused owner declined them, and with NOTHING focused (the usual
    /// state: at start-up, after a click on the page, after the focused node went away) they start here: every theme's frame
    /// column carries <c>TakesUnfocusedKeys</c> beside this handler. NOT accelerators (the dispatcher only matches Ctrl/Alt/F-keys)
    /// and NOT KeyPreview (a single slot the overlay host re-assigns). An open dialog or menu is its own focus scope, so it keeps
    /// its keys even with nothing focused in it.</summary>
    static void OnShellKey(KeyEventArgs e)
    {
        if (e.Handled) return;
        // Ctrl+Tab / Ctrl+Shift+Tab under a structure that cycles the workspace (P6 WK); a one-tab workspace lets the chord move focus.
        if (FrameRules.TabCycleDelta(e.KeyCode, e.Mods, ShellCaps.Now) is var step and not 0 && CycleTab(step))
        {
            e.Handled = true;
            return;
        }
        if (e.Mods != KeyModifiers.None) return;
        if (e.KeyCode == Keys.Escape)
        {
            switch (FrameRules.Escape(false, PaletteOpen.Peek() || PaletteLayerOpen.Peek(), Ui.ImmersiveLyrics.Peek(),
                        Video.State.IsFullscreen))
            {
                case FrameRules.EscapeAction.CloseImmersiveLyrics:
                    Stage.Close(null, "escape-shell");   // the stage root normally takes Esc first; this is the unfocused fallback
                    e.Handled = true;   // also stops the unhandled-Escape arm from clearing focus
                    break;
                case FrameRules.EscapeAction.ExitVideoFullscreen:
                    Video.State.ExitFullscreen();
                    e.Handled = true;
                    break;
            }
            // Nothing else took it: a step the page opened in place (a detail over its list) steps out (Shell.PageBack.cs).
            if (!e.Handled && PageStepBack()) e.Handled = true;
            return;
        }
        if (e.KeyCode == Keys.Space && FrameRules.SpaceTogglesPlayback(false, FocusedIsTextEditor()))
        {
            PlayerVerbs.Default.TogglePlay("space");
            e.Handled = true;
        }
    }

    /// <summary>Is a text editor focused? The sidebar's own Ctrl+Z/Ctrl+Y handler asks it (§P4.6); there is no frame chord.</summary>
    internal static bool FocusedIsTextEditor()
    {
        var focused = s_hooks?.GetFocus?.Invoke() ?? default;
        if (focused.IsNull || s_scene is not { } scene || !scene.IsLive(focused)) return false;
        ref var ix = ref scene.Interaction(focused);
        return ix.Role == AutomationRole.Text || (ix.HandlerMask & InteractionInfo.CharBit) != 0;
    }

    /// <summary>The pane-invariant probe's observation (<see cref="Diagnostics.SidebarPaneFrame"/>): the presentation facts
    /// as decided, plus the column's laid-out width. The band, the mode and the overlay are the sidebar's own signals.</summary>
    static readonly Func<SidebarPaneFrameSnapshot> s_paneFrame = SidebarPaneFrame;

    static SidebarPaneFrameSnapshot SidebarPaneFrame()
    {
        float rendered = s_scene is { } scene && !s_sidebarColumn.IsNull && scene.IsLive(s_sidebarColumn)
            ? scene.AbsoluteRect(s_sidebarColumn).W : Sidebar.PresentedWidth.Peek();
        return new SidebarPaneFrameSnapshot(Sidebar.Layout.Peek(), Sidebar.Mode.Peek(), Sidebar.Band.Peek(),
            Sidebar.UserCollapsed.Peek(), Sidebar.OverlayOpen.Peek(), Sidebar.Width.Peek(), Sidebar.PresentedWidth.Peek(), rendered);
    }

    /// <summary>Re-read the content region's rect now (a drag arming the drop panel: layout is settled then, while the bounds event can
    /// fire before the root has its size).</summary>
    internal static void RefreshContentRegion() => PublishScrimClip();

    static void PublishScrimClip()
    {
        if (s_scene is not { } scene || s_contentRegion.IsNull || !scene.IsLive(s_contentRegion)) return;
        RectF r = scene.AbsoluteRect(s_contentRegion);
        scene.SpotlightScrimClip = r.IsEmpty ? null : r;
        // The drop panel centres on the page, not the window (board 22): the content region less a docked sidebar on its left, as an
        // offset from the window's centre.
        RectF root = scene.AbsoluteRect(scene.Root);
        float left = r.X;
        if (!s_sidebarColumn.IsNull && scene.IsLive(s_sidebarColumn) && scene.AbsoluteRect(s_sidebarColumn) is { IsEmpty: false } side
            && side.X <= r.X + 1f && side.X + side.W < r.X + r.W)
            left = Math.Max(left, side.X + side.W);
        var centre = r.IsEmpty || root.IsEmpty ? default
            : new Point2((left + r.X + r.W) / 2f - (root.X + root.W / 2f), r.Y + r.H / 2f - (root.Y + root.H / 2f));
        if (DropAnywhere.CentreOffset.Peek() != centre) DropAnywhere.CentreOffset.Value = centre;
    }

    // ── the small frame views' props (T4c) ──────────────────────────────────────────────────────────────────────────────
    //
    // The drop panel (`Shell.FileDrop`, its state and targets `DropAnywhere.Props`), the setup wizard's cover scrim (`Shell.CoverScrim`), the drag
    // chip layer (`Shell.DragChip`) and the frame-rate overlay (`Shell.Fps`) are the structure's pictures
    // (`Themes\Classic\Structure\Views\FrameBits\ClassicFrameBits.cs`); these are the decisions they bind to. Cached statics, so
    // an equal record skips the template.

    /// <summary>Does the setup wizard dim the shell? (<see cref="Setup.Covering"/>'s doc comment: the plate opens with the engine's own
    /// overlay scrim OFF, a shell is always behind it in 0.3, so the cover scrim is the only dim.)</summary>
    static readonly CoverScrimProps s_coverScrimProps = new() { Dim = static () => Setup.Covering.Value == Setup.Cover.Dim };

    /// <summary>What the dragged payload is called and shows: the app's chip resolver (<c>Drag.Preview</c>).</summary>
    static readonly DragChipProps s_dragChipProps = new() { Preview = static state => Drag.Preview(state) };

    /// <summary>The FPS HUD's rule: developer mode AND the overlay toggle, never in presentation mode.</summary>
    static readonly FpsProps s_fpsProps = new() { Shown = static () => Diagnostics.FpsOverlayOn(), DriveCursor = static () => Diagnostics.DriveCursorLayer() };

    // ══ 3. THE CONTENT HOST ═══════════════════════════════════════════════════════════════════════════════════════

    static readonly KeepAliveOptions s_keepAlive = new(
        // The live page plus a two-deep back stack; parked pages release their image pins.
        MaxEntries: KeepAliveSlots,
        TransitionFor: PageTransition,
        SuppressLayoutTransitionsOnActivation: true,
        // The page's enter/exit slide and fade are composite parameters (the page root is a composited layer): a transition
        // re-records nothing below the page root instead of the whole page every frame of the fade (page-mount RCA #4).
        CompositeTransitions: true,
        // A structure with per-kind page motion staggers the incoming page's units in (PageMotionPolicy.Cascade).
        CascadeFor: PageCascade,
        // Reduced motion is the recipes' call (PageTransition): a structure's quick fade, or the cut the shell always made.
        RecipeOwnsReducedMotion: true);


    /// <summary>The route whose page is ON SCREEN, as opposed to <see cref="Current"/>, the route just committed: the two
    /// differ for the exit leg of a page swap (<see cref="Design.Nav.ExitDurationMs"/>), while the old page is still
    /// leaving. Written by <see cref="ContentHost"/> once that leg has run; the tab strip labels the active tab from it
    /// (<see cref="TabLabelStaging"/>) so the label lands WITH the page instead of a frame ahead of it.</summary>
    public static readonly Signal<Route> Shown = new(Route.None);

    static readonly object s_chromeLanding = new();

    static readonly Action s_landShown = static () => { Shown.Value = Current.Peek(); PageChromeChannel.ArmLanding(); ArmNavGc(); };

    /// <summary>The keep-alive page-swap boundary, the masthead band overlaid on it, and the offline lane. Pages receive
    /// route VALUES, never the route signal — the boundary is the only route subscriber.</summary>
    sealed class ContentHost : Component
    {
        public override Element Render()
        {
            // A floating surface at its default anchor reserves bottom space. The wrapper is UNCONDITIONAL: toggling it in
            // and out of the tree would remount the keep-alive boundary and cold-restart every cached page.
            float reserve = Video.FloatingSurfaceReserve.Value;

            // The staged label route (see Shown): armed ONCE from mount so boot's route lands, then RE-ARMED by the effect
            // below for every commit — the effect subscribes to the route, this render body never does. The lag is the
            // exit leg exactly; the instant cut and reduced motion run no exit leg, so there it lands on the next tick.
            var land = UseTimeout(s_landShown, TabLabelStaging.DelayMs(reducedMotion: false));
            s_beginNav = UseContext(SharedTransition.BeginNav);   // the connected flight's trigger (Shell.Connected.cs), read by the nav verbs
            s_navOrigin = UseContext(SharedTransition.NavOriginRect);   // where a growing page grows from (Shell.Connected.cs)
            // The band's chrome lands from the host's after-animations phase (PageChromeChannel.ArmLanding), so its height eases instead of snapping.
            UseContext(InputHooks.Current).SetAfterAnimations(s_chromeLanding, PageChromeChannel.LandIfDue);
            UseSignalEffect(() =>
            {
                _ = Current.Value;
                Residency.NoteNavigationStarted();   // the post-navigation gen-0 collection waits for this one to land
                land.RestartIn(TabLabelStaging.DelayMs(FgMotion.ReducedMotion));
            });

            // The NEUTRAL half of the material hand-over: claimed for exactly the routes no page tints (disjoint sets,
            // so the two effects need no order).
            UseSignalEffect(static () =>
            {
                var r = Current.Value;
                if (!ClaimsMaterial(r))
                    ShellMaterial.Publish(MaterialState, s_neutralMaterialOwner, isClaim: true, definite: true, tint: null, wash: null);
            });
            // THE PAGE-CHROME CHANNEL (P5 ZK): the current page's chrome (title, trail, row 2) and its scroll, for a band-style structure.
            // Classic reads neither; both follow the route and the pages' publications through the sink provided below (PageBody).
            UseSignalEffect(static () => PageChromeChannel.PublishCurrent());
            UseSignalEffect(static () => PageChromeChannel.FollowScroll());
            // Frame attribution + the CLEARING half of the stage-playable claim (value-gated: an idle nav writes nothing).
            UseSignalEffect(static () =>
            {
                var r = Current.Value;
                RouteNoted?.Invoke(r);
                if (FrameRules.ClearsStagePlayable(r, Ui.ActiveStagePlayable.Peek())) Ui.ActiveStagePlayable.Value = "";
            });

            // The offline lane stands IN THE FLOW above the page and its masthead (tuned Classic X1, offline plan 10.2): the page opens under
            // the strip instead of under a floating card. The lane slot is always the column's first child, so the keep-alive boundary below it
            // keeps its place (and its cached pages) when the connection drops or comes back. The lane reveals: its clip box eases its height
            // open and shut on a height-only Reflow (s_laneReflow), so the page below re-solves under it every tick both ways: its top rides
            // the lane's edge and its foot stays on the player bar (a FlowReveal would move it at paint time but hand the Grow page its new
            // height at once, its foot jumping up by the strip's height and closing as the spring lands).
            return new BoxEl
            {
                Grow = 1f, Shrink = 1f, MinWidth = 0f, MinHeight = 0f, Direction = 1,
                Children =
                [
                    Embed.Comp(static () => new OfflineLaneHost()),
                    new BoxEl
                    {
                        Key = "shell:content-stack",
                        Grow = 1f, Shrink = 1f, MinWidth = 0f, MinHeight = 0f, Direction = 1, ZStack = true,
                        Children =
                        [
                            // Clips exiting pages; FILLS the card (the masthead overlays it and never steals column height).
                            new BoxEl
                            {
                                Grow = 1f, Shrink = 1f, MinWidth = 0f, MinHeight = 0f, ClipToBounds = true,
                                OnRealized = static h => s_pageBox = h,   // the pages' box: a growing page's pivot is measured against it
                                Children = [Flow.KeepAlive(static () => Current.Value, static r => SlotKey(r), static r => PageBody(r), s_keepAlive)],
                            },
                            new BoxEl
                            {
                                Grow = 1f, Shrink = 1f, MinWidth = 0f, MinHeight = 0f, Direction = 1, HitTestPassThrough = true,
                                Children = [Masthead()],
                            },
                        ],
                    },
                    // The mini player's reservation at the page's foot: a spacer whose height eases (padding cannot), on the spring the picture
                    // glides on, so the page's foot rises while the picture glides down into the corner and comes back as it glides out, instead
                    // of the page cutting off (or reappearing) the frame the placement changes.
                    new BoxEl
                    {
                        Height = reserve, Shrink = 0f, HitTestVisible = false,
                        Animate = Design.Reduced ? null : s_reserveMotion,
                    },
                ],
            };
        }

        /// <summary>The reservation's ease: its height through real layout on the glide's dynamics (<c>TransitionDynamics.Default</c>).</summary>
        static readonly LayoutTransition s_reserveMotion = new(TransitionChannels.Size, TransitionDynamics.Default, SizeMode.Reflow, Axes: SizeAxes.Height);
    }

    /// <summary>Enter AND Exit (the two pages overlap for the swap). Direction by PEEK: the nav verbs write it before the
    /// route, and an untracked read keeps a motion-only write from re-running the boundary. A swap touching a module page
    /// takes the translate-only pair — an opacity recipe washes out (or erases) a composited video hole.</summary>
    static LayoutTransition? PageTransition(object oldToken, object newToken)
    {
        if (newToken is not Route next) return null;
        // Home→Home, same tab (remediation §3.10/W0): SlotKey already ignores Arg, so this is a facet switch inside
        // the SAME mounted HomeScreen, never a page swap — the facet content root's own keyed Exit/Enter (F13) plays
        // the swap. A page transition here would double up on top of it (and, worse, replay a page entrance every
        // time the facet pivot is clicked).
        if (oldToken is Route prevHome && prevHome.Kind == RouteKind.Home && next.Kind == RouteKind.Home && prevHome.Tab == next.Tab)
            return null;
        // Two library kinds in one family (ShellCapabilities.LibraryFamily): one slot, so this is a kind switch inside the mounted family, whose head
        // stays and whose body slides by the pivot's order (User.LibraryFamily). A page transition here would move the head with it.
        if (oldToken is Route prevKind && SameLibraryFamily(prevKind, next)) return null;
        var motion = Motion.Peek();
        bool videoSafe = oldToken is Route prev ? NeedsVideoSafe(prev, next) : next.Kind == RouteKind.Module;
        var pageMotion = Theming.ThemeHost.Facts.Peek().Policies.PageMotion;
        // Reduced motion: the structure's quick fade (no slide, no scale, no stagger), else the cut the shell always made. A fade
        // would wash out a composited video hole, so a video-safe swap cuts.
        bool sectionSwap = IsSectionSwap(oldToken, in next);
        if (FgMotion.ReducedMotion)
        {
            if (videoSafe) return null;
            return sectionSwap && pageMotion.ReducedFade is { } fade ? Design.Nav.NoOverlap(in fade) : pageMotion.ReducedFade;
        }
        if (videoSafe) return RecipeForVideoSafe(motion);
        // An artist from an artist grows out of its card without the overlap (Shell.Connected.cs, GrowTransition); Back keeps the plain fade.
        if (IsSameKindSwap(oldToken, next)) return GrowTransition(in next, Design.Nav.SameKindSwap, sameKind: true) ?? Design.Nav.SameKindSwap;
        // A structure with per-kind motion (WinUI's navigation transitions) answers by the kind of swap; null keeps the core's.
        LayoutTransition chosen = pageMotion.Recipe is { } recipe && recipe(SwapOf(oldToken is Route from ? from : Route.None, next, motion)) is { } own
            ? own : RecipeFor(motion);
        // A page that grows out of its item (the artist) scales from it, the other page keeping its fade (Shell.Connected.cs). Under a connected
        // flight the page keeps its recipe's fades and loses its travel: the cover is the only thing that moves.
        if (oldToken is Route && GrowTransition(in next, in chosen, sameKind: false) is { } grown) chosen = grown;
        else if (oldToken is Route && SwapsUnderFlight(in next)) chosen = Design.Nav.Quiet(in chosen);
        return sectionSwap || SwapsWithoutOverlap(oldToken) ? Design.Nav.NoOverlap(in chosen) : chosen;
    }

    /// <summary>Does this swap take <see cref="Design.Nav.NoOverlap(in LayoutTransition)"/>: only with Fast navigation on (Settings ▸ Appearance ▸
    /// Display, <see cref="Platform.Keys.FastNavigation"/>; off keeps the authored hand-over, the owner's default), a swap from one page to another
    /// (a first activation has no outgoing page), outside a structure that mounts its incoming page at the end of the exit leg (Zune's sequenced
    /// swap never overlapped). Read at the swap, untracked.</summary>
    static bool SwapsWithoutOverlap(object oldToken)
        => oldToken is Route && !ShellCaps.Now.DefersPageMount && Platform.Settings.Get(Platform.Keys.FastNavigation);

    // Section lists cover the same area as the shelf they drill from. Keep one readable grid on screen during the handoff.
    static bool IsSectionSwap(object oldToken, in Route next)
        => oldToken is Route previous && !ShellCaps.Now.DefersPageMount && (IsSectionDrill(in previous) || IsSectionDrill(in next));

    /// <summary>The incoming page's staggered entrance (<see cref="Theming.PageMotionPolicy.Cascade"/>), asked on the same edges as
    /// <see cref="PageTransition"/>: none for a facet switch inside Home, a video-safe swap, under reduced motion, or under a structure
    /// that declares none.</summary>
    static EntranceCascade? PageCascade(object oldToken, object newToken)
    {
        if (newToken is not Route next || FgMotion.ReducedMotion) return null;
        if (oldToken is Route prevHome && prevHome.Kind == RouteKind.Home && next.Kind == RouteKind.Home && prevHome.Tab == next.Tab)
            return null;
        if (oldToken is Route prevKind && SameLibraryFamily(prevKind, next)) return null;   // the family plays the switch (PageTransition)
        Route from = oldToken is Route r ? r : Route.None;
        if (oldToken is Route ? NeedsVideoSafe(from, next) : next.Kind == RouteKind.Module) return null;
        if (IsSameKindSwap(oldToken, next)) return null;   // the same-kind swap is one quick fade: no stagger
        if (IsSectionSwap(oldToken, in next)) return null;
        if (oldToken is Route && SwapsUnderFlight(in next)) return null;   // the quiet swap under a flight: no staggered rise
        if (oldToken is Route && GrowsAsOneBlock(in next)) return null;    // a section's drill grows as one block (Shell.Connected.cs)
        if (Theming.ThemeHost.Facts.Peek().Policies.PageMotion.Cascade is not { } cascade || cascade(SwapOf(from, next, Motion.Peek())) is not { } units)
            return null;
        return SwapsWithoutOverlap(oldToken) ? Design.Nav.NoOverlap(in units) : units;
    }

    /// <summary>A swap between two entity pages of the same kind (playlist to playlist, album to album, artist to artist), which takes
    /// <see cref="Design.Nav.SameKindSwap"/>: no overlap, no travel, a 100 ms fade in. A structure that mounts its incoming page at the end of the
    /// exit leg (<c>ShellCapabilities.DefersPageMount</c>: Zune) keeps its own sequenced swap, which never shows two pages at once and lands
    /// with its band's chrome.</summary>
    static bool IsSameKindSwap(object oldToken, in Route next)
        => oldToken is Route prev && prev.Kind == next.Kind && IsDetail(next.Kind) && !ShellCaps.Now.DefersPageMount;

    /// <summary>The body for a route: the content region's state (<see cref="FrameRules.ContentBodyFor"/>) as the props of the
    /// structure's <c>Shell.ContentState</c> view, which draws it (T4a). The core decides which state and builds the page; the
    /// body box, the not-found page and the lane are the theme's. The scroll scope is provided around the slot, so the page below
    /// reads it as it always did; so is the page's <see cref="PageChromeSink"/> (P5 ZK): what the page or its template publishes for
    /// row 2, and the scroller it names, land under its route.</summary>
    static Element PageBody(Route route) => Embed.Comp(new DeferredPageProps(route), static () => new DeferredPage());

    sealed record DeferredPageProps(Route Route);

    /// <summary>The page's COLD MOUNT, kept off the click frame. The keep-alive boundary switches at the commit, so the leaving page starts its exit on
    /// the click frame; building the incoming page there put 20-30 ms of reconcile and layout on the frame the pointer just clicked (the hitch). The
    /// incoming slot is an empty placeholder (it already carries the enter, seeded with its 90 ms delay) until <see cref="Shown"/> reaches its
    /// route, which is when the exit leg has run and the leaving page is gone: the page mounts then, under an opacity 0 enter, and fades in. A
    /// page mounted once stays mounted (a revisit, or a facet switch inside the slot, never waits). The first frame and a slot that is already
    /// the shown one are ready at once. Whenever it mounts, the page arrives whole (<c>Context.ArriveWhole</c>): the swap presents it, and no part
    /// inside fades in on its own under that.
    ///
    /// <para>It also owns the slot's <see cref="LoadingScope"/>: every <c>Skel.Region</c> of the page reports to it, and the theme's content
    /// state draws one thin loading bar while <see cref="UseDelayedPending"/> says the page has been pending for
    /// <see cref="Design.LoadingBarShowAfterMs"/> (then for at least <see cref="Design.LoadingBarMinVisibleMs"/>). While the mount itself is
    /// deferred the slot holds a claim of its own, so the delay counts from the click, not from the mount.</para></summary>
    sealed class DeferredPage : Component
    {
        bool _ready, _mounted;
        readonly LoadingScope _loading = new();   // one per keep-alive slot

        public override Element Render()
        {
            var route = UseProps<DeferredPageProps>().Route;
            var busy = UseDelayedPending(_loading.IsPending, Design.LoadingBarShowAfterMs, Design.LoadingBarMinVisibleMs);
            if (!_ready)
            {
                var shown = PageChromeChannel.Landed.Value;   // the page mounts with the band's chrome: both follow the same landing
                _ready = shown.IsNone || !ShellCaps.Now.DefersPageMount || string.Equals(SlotKey(in shown), SlotKey(in route), StringComparison.Ordinal);
                // The mount lands as a keep-alive activation does: the page's first layouts are placed, not animated in from zero.
                if (_ready && !shown.IsNone && ShellCaps.Now.DefersPageMount) Context.SuppressLayoutTransitions?.Invoke();
            }
            UsePendingClaim(!_ready, _loading);   // released after the paint of the mount frame, when the page's own regions hold theirs
            if (!_ready) return s_pendingPage;
            // The page's first mount arrives whole: the swap's entrance (or its cut) presents it, so no part inside fades in from 0 under it (a
            // detail frame's arm did, and the new page read as a near-empty card for two frames). Parts that come later still enter.
            if (!_mounted) { _mounted = true; Context.ArriveWhole?.Invoke(); }
            return PageBodyNow(route, _loading, busy);
        }
    }

    static readonly BoxEl s_pendingPage = new() { Key = "page-pending", Grow = 1f, Shrink = 1f, MinWidth = 0f, MinHeight = 0f };

    /// <summary>`--inspect state`: the vacancy kind the page region shows in place of the page ("" = the page). A developer's probe, never set by the app.</summary>
    static readonly Signal<string> s_inspectState = new("");

    /// <summary>The pending search `state kind=loading` opened, while it is still the page showing; null otherwise.</summary>
    static Route? s_inspectPending;

    /// <summary>Show <paramref name="kind"/> in the page region (empty, nomatch, error, offline), put the page back (none: also steps back off the
    /// pending search a `loading` opened, when it is still showing), or open the pending search (loading). False for another word.</summary>
    internal static bool SetInspectState(string kind)
    {
        switch (kind)
        {
            case "none": case "":
                s_inspectState.Value = "";
                HomeProjection.FeedOverride.Value = null;
                if (Connectivity.IsStaged && !Connectivity.IsLive) Connectivity.Stage(null, null);   // an `offline-rows` staged the network
                LeaveInspectPending();
                return true;
            // The page stays and the app reads as offline (offline plan 11.1: the name is kept, it is `state kind=net value=offline`): the
            // strip reveals, a row whose audio is not on this PC steps back with its reason, the chip wears its badge.
            case "offline-rows": Connectivity.Stage(NetState.NoNetwork, null); return true;
            // On Home, a failed or offline answer and a pending one are the board's own vacancy (the feed slot), not the page's: pins and
            // local widgets keep working beside it.
            case "error" or "offline" or "loading" when Current.Peek().Kind == RouteKind.Home:
                s_inspectState.Value = "";
                HomeProjection.FeedOverride.Value = kind switch { "error" => HomeFeedState.Error, "offline" => HomeFeedState.Offline, _ => HomeFeedState.Loading };
                return true;
            case "empty": case "nomatch": case "error": case "offline": s_inspectState.Value = kind; return true;
            case "loading":
                s_inspectState.Value = "";
                GoTo(new Route(RouteKind.Search, default, Intern("zzqx")));
                s_inspectPending = Current.Peek();
                return true;
            // The cold playlist (Entities.Fake.Cold.cs): stage a real list's load one step per command (`goto uri=` it after cold-list).
            case "cold-list": s_inspectState.Value = ""; Entities.StageColdList(); return true;
            case "cold-head": s_inspectState.Value = ""; Entities.StageColdHead(); return true;
            case "cold-rows": Entities.StageColdRows(); return true;
            case "cold-warm": Entities.StageColdWarm(); return true;
            case "cold-faces": Entities.StageColdFaces(); return true;
            // The cold book (Entities.Fake.Cold.cs): sh9 loads one answer per step (`goto uri=spotify:show:sh9` after cold-book).
            case "cold-book": s_inspectState.Value = ""; Entities.StageColdBook(); return true;
            case "cold-book-chapters": Entities.StageColdBookChapters(); return true;
            case "cold-book-facts": Entities.StageColdBookFacts(); return true;
            // A regenerated Mix's fresh answer over the copy the page holds (`goto` pl6 first): Entities.Fake.Cold.cs.
            case "regen": Entities.StageRegen(); return true;
            // A small remote edit over the membership the page shows (another device; `goto` pl6 first): Entities.Fake.Cold.cs.
            case "regen-edit": Entities.StageRegenEdit(); return true;
            // A login's scope switch under the page (Entities.Fake.Cold.cs): a new, empty table set, then the seed landing in it as from disk.
            case "rescope": Entities.StageRescope(); return true;
            case "rescope-land": Entities.StageRescopeLand(); return true;
            // The album's credits (Entities.Fake.Album.cs): al2's members' credits asked and unanswered, then answered (`goto` al2 first).
            case "cold-credits": Entities.StageColdCredits(); return true;
            case "credits-land": Entities.LandFakeCredits(); return true;
            // Home's next answer over the one the page shows (Entities.Fake.Home.cs): identity across answers.
            case "home-refresh": return Entities.StageHomeRefresh();
            // Home's next answer as a live re-fetch lands it (Entities.Fake.Home.cs): the document only; the app's own demand asks the lookup.
            case "home-reanswer": return Entities.StageHomeReanswer();
            // Home's live open, one answer per step (Entities.Fake.Home.cs): cold, then the All answer, the Following answer, the lookup.
            case "home-cold": HomeUi.HomeHost.StageLaunchWords(); return Entities.StageHomeCold();
            case "home-land": return Entities.StageHomeAnswer("");
            case "home-following": return Entities.StageHomeAnswer("music-following-chip");
            case "home-previews": return Entities.StageHomePreviews();
            // A daylist rollover as the live feed serves it (Entities.Fake.Home.cs): the generic pre-title card, then the header's edition.
            case "daylist-generic": return Entities.StageDaylistGeneric();
            case "daylist-land": return Entities.StageDaylistLand();
            default: return false;
        }
    }

    /// <summary>The pending search never lands (its skeleton loops, so every settle on it runs to its frame cap): `none` puts back the page it
    /// covered, Back when that is the step below it, else Home.</summary>
    static void LeaveInspectPending()
    {
        if (s_inspectPending is not { } pending) return;
        s_inspectPending = null;
        if (!SameSlot(Current.Peek(), pending)) return;   // already left: the page showing is the caller's
        if (TryPeekBack(out _)) GoBack();
        else GoTo(new Route(RouteKind.Home));
    }

    /// <summary>The probe's state on the page's gutter (<see cref="PageStateBody"/>).</summary>
    static Element InspectStateBody(string kind) => PageStateBody(InspectVacancy(kind));

    /// <summary>A state that stands in for a whole page (a vacancy: the probe's, a detail page whose head stopped coming) on the page's gutter
    /// (16 / 24 / 48 by the window's width: the frame's, which the pages themselves sit on), so a theme whose vacancy reads from the leading edge
    /// (Zune) starts where the page's own content does.</summary>
    internal static Element PageStateBody(Element state) => Responsive.Of(state, static (s, w) => new BoxEl
    {
        Direction = 1, Grow = 1f, MinWidth = 0f, AlignItems = FlexAlign.Stretch,
        Padding = new Edges4(w < 640f ? 16f : w < 1008f ? 24f : 48f, 0f, w < 640f ? 16f : w < 1008f ? 24f : 48f, 0f),
        Children = [s],
    }, fallback: 1440f, grow: 1f);

    static Element InspectVacancy(string kind) => kind switch
    {
        "nomatch" => Controls.Vacancy(Controls.VacancyVoice.NoMatch, title: "Nothing for \"nightcal kavinsky\"", subtitle: "Did you mean nightcall kavinsky? Or try fewer words."),
        "error" => Controls.Vacancy(Controls.VacancyVoice.Error, onAction: static () => { }),
        "offline" => Controls.Vacancy(Controls.VacancyVoice.Offline, onAction: static () => { }),
        _ => Controls.Vacancy(Controls.VacancyVoice.Empty, title: "No albums yet", subtitle: "Save an album with ♡ on its page and it lands here, sorted by artist.",
                              actionLabel: "New releases", onAction: static () => { }),
    };

    static Element PageBodyNow(Route route, LoadingScope loading, IReadSignal<bool> busy)
    {
        if (s_inspectState.Value is { Length: > 0 } probe) return InspectStateBody(probe);
        var factory = PageFor(route);
        switch (FrameRules.ContentBodyFor(route, factory is not null, FrameFacts.DeveloperNow))
        {
            case ContentStateKind.Page:
                return Ctx.Provide(LoadingScope.Current, loading,
                    Ctx.Provide(PageScrollScope, ScrollScopeOf(route.Tab),
                    Ctx.Provide(MeasureMemory.Scope, MeasureScopeOf(route),
                        Ctx.Provide(PageChromeSink.Context, PageChromeChannel.SinkFor(route),
                            // P5 Z2b: the content host names the page's main scroller to the page-scroll signal (Shell.PageScrollFollower.cs).
                            FollowPageScroll(route, ViewSlots.View(ViewKeys.ShellContentState,
                                ContentStateProps.ForPage(FrameRules.ContentKey(ContentStateKind.Page, SlotNameOf(route), null), factory!(route), busy)))))));
            case ContentStateKind.EmptyBody:
                return ViewSlots.View(ViewKeys.ShellContentState,
                    ContentStateProps.ForEmptyBody(FrameRules.ContentKey(ContentStateKind.EmptyBody, NameOf(route), null)));
            default:
                return NotFoundPage(route);
        }
    }

    static readonly Action s_goHome = static () => GoTo(new Route(RouteKind.Home));

    /// <summary>Nothing claims the route (a retired key, a stale restored tab, a developer route with developer mode off).
    /// NOT "coming soon": the theme says so, keeps the destination's own glyph and gives the one action that always works. The
    /// core notes the unknown route (once per key per process) and hands over the glyph and the action.</summary>
    static Element NotFoundPage(in Route route)
    {
        var (_, glyph) = Dest(route);
        string name = NameOf(route);
        string? arg = ArgOf(route);
        FrameModel.NoteUnknownRoute(name + "|" + (arg ?? ""));   // once per key per process; the host logs it
        return ViewSlots.View(ViewKeys.ShellContentState,
            ContentStateProps.ForNotFound(FrameRules.ContentKey(ContentStateKind.NotFound, name, arg), glyph, s_goHome));
    }

    /// <summary>The page-scale strip (offline plan 10.2) in the flow above the kept content while the app is not online for an account that can
    /// use its saved pages (<see cref="FrameRules.ShowsStrip"/>). ONE clip box, always mounted, whose height is the lane's (open) or zero (shut),
    /// eased by <see cref="s_laneReflow"/>: the lane grows from zero and the page below re-solves with it, the same in reverse. The lane mounts
    /// at the first open and stays (so it is still there to be clipped away while the box closes). The lane the theme draws inside it has a
    /// fixed height per tier, and the strip's words, fill and action are binds: a move between the four states swaps words and nothing else.</summary>
    sealed class OfflineLaneHost : Component
    {
        Element? _lane;

        public override Element Render()
        {
            bool open = FrameRules.ShowsStripNow();   // tracked: the host re-renders on the edge only
            var mounted = UseRef(open);
            if (open) mounted.Value = true;
            if (mounted.Value)
                _lane ??= ViewSlots.View(ViewKeys.ShellContentState, ContentStateProps.ForOfflineLane(s_offlineStrip with { ActionLabels = StripActionLabels() }));
            return new BoxEl
            {
                Key = "offline-lane-reveal",
                Direction = 1, MinWidth = 0f, Shrink = 0f, ClipToBounds = true, Animate = s_laneReflow,
                Height = open ? float.NaN : 0f, HitTestVisible = open,
                Children = _lane is { } lane ? [lane] : [],
            };
        }
    }

    /// <summary>The offline lane's open and close (V2): a height-only Reflow on the disclosure spring (<see cref="Design.Reveal.Drawer"/>'s own
    /// dynamics). The interpolated height runs through real layout every tick, so the page column below (a Grow viewport in a window-high
    /// column, which a FlowReveal moves but never resizes) re-solves with it: its top rides the lane's edge and its foot holds still. The page
    /// re-lays out for the length of the spring (about 300 ms) on a state change only, never on a steady frame. A window resize lands at once.</summary>
    static readonly LayoutTransition s_laneReflow = new(TransitionChannels.Size, Design.Reveal.Drawer.Dynamics,
        Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Height, SuppressDescendantTransitions: true);

    /// <summary>The strip's props: every member that follows the state is a static tracked read, so the record is built once; the labels the
    /// action's width is measured from are read where the lane is built (the culture of that render).</summary>
    static readonly OfflineStripProps s_offlineStrip = new()
    {
        Kind = static () => FrameRules.StripKindOf(Connectivity.State.Value),
        Line = static () => StripWord(StripPart.Line),
        Title = static () => StripWord(StripPart.Title),
        Body = static () => StripWord(StripPart.Body),
        Notice = static () => StripWord(StripPart.Notice),
        Short = static () => StripWord(StripPart.Short),
        ActionLabel = static () => Connectivity.Trying.Value ? Loc.Get(Strings.Net.Strip.Trying) : StripWord(StripPart.Action),
        OnAction = static () => StripAction(),
        Busy = static () => Connectivity.Trying.Value,
    };

    enum StripPart : byte { Line, Title, Body, Notice, Short, Action }

    /// <summary>The strip's words for the published state (offline plan 10.2), a tracked read. {provider} is the account provider's name.</summary>
    static string StripWord(StripPart part)
    {
        switch (FrameRules.StripKindOf(Connectivity.State.Value))
        {
            case OfflineStripKind.Portal:
                return part switch
                {
                    StripPart.Line => Loc.Get(Strings.Net.Strip.Portal),
                    StripPart.Body => Loc.Get(Strings.Net.Strip.PortalBody),
                    StripPart.Short => Loc.Get(Strings.Net.Strip.PortalShort),
                    StripPart.Action => Loc.Get(Strings.Net.Strip.PortalAction),
                    _ => Loc.Get(Strings.Net.Strip.PortalTitle),
                };
            case OfflineStripKind.Service:
            {
                string provider = Connectivity.ProviderName;
                return part switch
                {
                    StripPart.Line => Strings.Net.Strip.Service(provider),
                    StripPart.Body => Strings.Net.Strip.ServiceBody(provider),
                    StripPart.Short => Loc.Get(Strings.Net.Strip.ServiceShort),
                    StripPart.Action => Loc.Get(Strings.Common.Retry),
                    _ => Strings.Net.Strip.ServiceTitle(provider),
                };
            }
            case OfflineStripKind.Mode:
                return part switch
                {
                    StripPart.Line => Loc.Get(Strings.Net.Strip.Mode),
                    StripPart.Body => Loc.Get(Strings.Net.Strip.ModeBody),
                    StripPart.Short => Loc.Get(Strings.Net.Strip.ModeShort),
                    StripPart.Action => Loc.Get(Strings.Net.Strip.ModeAction),
                    _ => Loc.Get(Strings.Net.Strip.ModeTitle),
                };
            default:
                return part switch
                {
                    StripPart.Line => Loc.Get(Strings.Common.Offline),
                    StripPart.Body => Loc.Get(Strings.Net.Strip.OfflineBody),
                    StripPart.Notice => Loc.Get(Strings.Net.Strip.OfflineNotice),
                    StripPart.Short => Loc.Get(Strings.Net.Strip.OfflineShort),
                    StripPart.Action => Loc.Get(Strings.Common.Retry),
                    _ => Loc.Get(Strings.Common.OfflineTitle),
                };
        }
    }

    /// <summary>Every label the strip's action can show: the view sizes the action's slot to the widest (offline plan 10.2).</summary>
    static string[] StripActionLabels() =>
    [
        Loc.Get(Strings.Common.Retry), Loc.Get(Strings.Net.Strip.PortalAction), Loc.Get(Strings.Net.Strip.ModeAction), Loc.Get(Strings.Net.Strip.Trying),
    ];

    /// <summary>The network sign-in page: the system's network flyout, where Windows shows a hotspot's sign-in (offline plan 10.2, Q11).
    /// Wavee names no web address of its own.</summary>
    const string NetworkSignInUri = "ms-availablenetworks:";

    /// <summary>The strip's action for the state on screen: Retry (no network, the service), the network sign-in page (a portal), Offline mode
    /// off (through the one door both toggles use). Nothing while a Retry is in flight.</summary>
    static void StripAction()
    {
        if (Connectivity.Trying.Peek()) return;
        switch (FrameRules.StripKindOf(Connectivity.State.Peek()))
        {
            case OfflineStripKind.Portal: Actions.Services.OpenExternal?.Invoke(NetworkSignInUri); break;
            case OfflineStripKind.Mode: s_goOnline(); break;
            default: Connectivity.RetryNow(); break;
        }
    }

    static readonly Action s_goToLibrary = static () => GoTo(new Route(RouteKind.Liked));
    static readonly Action s_openLocalFiles = static () => GoTo(new Route(RouteKind.Local));

    /// <summary>The offline vacancy of the page on screen (offline plan 10.7): the title follows the state (a bind), the sentence and the way out
    /// are the route's. The strip owns Retry while it is up, so the vacancy offers navigation only (<paramref name="retry"/> is the page's
    /// own, run again by the fetch's resume when the connection returns). In Offline mode its first action is "Go online" (10.7), which turns the
    /// mode off as the strip's does.</summary>
    public static OfflineVacancyProps OfflineVacancyFor(Action? retry)
    {
        Route route = Current.Peek();
        string page = Dest(route).Title;
        var (body, localFiles) = FrameRules.OfflineBodyFor(route.Kind, page);
        return new()
        {
            Page = page, Title = s_vacancyTitle, Body = body,
            ActionLabel = localFiles ? Loc.Get(Strings.Net.Vacancy.OpenLocalFiles) : null,
            OnAction = localFiles ? s_openLocalFiles : null,
            GoToLibrary = localFiles ? null : s_goToLibrary,
            GoOnlineLabel = Loc.Get(Strings.Net.Strip.ModeAction), OnGoOnline = s_goOnline, GoOnlineShown = s_inOfflineMode,
        };
    }

    /// <summary>"Go online": Offline mode off, through the toggles' one door (it writes the setting, then <see cref="Connectivity.SetOfflineMode"/>).</summary>
    static readonly Action s_goOnline = static () => RequestOfflineMode(false, null);

    /// <summary>The published state is the user's Offline mode (a tracked read).</summary>
    static readonly Func<bool> s_inOfflineMode = static () => Connectivity.State.Value == NetState.OfflineMode;

    static readonly Func<string> s_vacancyTitle = static () => Connectivity.State.Value switch
    {
        NetState.Portal => Loc.Get(Strings.Net.Strip.PortalTitle),
        NetState.ServiceDown => Strings.Net.Strip.ServiceTitle(Connectivity.ProviderName),
        NetState.OfflineMode => Loc.Get(Strings.Net.Vacancy.ModeTitle),
        _ => Loc.Get(Strings.Common.OfflineTitle),
    };

    // ══ 4. THE MERGED CHROME ROW (the core side) ═════════════════════════════════════════════════════════════════
    //
    // T4b (themes plan 6.1): the row's PICTURE is the structure's `Shell.TitleBar` (`Themes\Classic\Structure\Views\TitleBar\
    // ClassicTitleBar.cs`): ONE 48-DIP TitleBar in merged mode, the tabs island (nav cluster + text-first strip) · the
    // window-centred omnibar (`Shell.Search`, `Views\Search\ClassicSearch.cs`) · the trailing identity island. What stays here is
    // what the picture reads, and `+Shell.TitleBar.cs` builds its props from it: the strip's measured extent, the pane toggle's
    // enabled cell and tooltip, the version stamps, and the tab items with their menus, drops and pin rows. The allocation is
    // `Shell.Chrome` (`Shell.Chrome.cs`). The island builders run INSIDE the bar's render — no hooks there; hook-owned
    // behaviour lives in child components. `ContentVersion` is the bar's memo key and folds every term an island reads.

    /// <summary>The strip's natural content extent (quantised), fed back into the chrome allocator.</summary>
    static readonly RootState<Signal<float>> s_tabExtentState = new("Shell.TabExtent", static () => new Signal<float>(Layout.ChromeTabMinW));
    /// <summary>The tab strip's measured content extent (root-lifetime: the new root's strip measures itself again).</summary>
    static Signal<float> s_tabExtent => s_tabExtentState.Value;

    /// <summary>The title bar's pane toggle reads this for its enabled state (see <see cref="PaneToggleTip"/>). A plain
    /// signal mirrored by the frame component, so the bar's live binding needs no runtime at construction.</summary>
    static readonly Signal<bool> s_paneToggleEnabled = new(true);

    static string PaneToggleTip()
        => Sidebar.Editing.Value ? Loc.Get("sidebar.pane.finishEditing")
         : Sidebar.Mode.Value == SidebarPaneMode.Expanded || Sidebar.OverlayOpen.Value ? Loc.Get("sidebar.pane.collapse")
         : Loc.Get("sidebar.pane.expand");

    static int ChromeContentVersion()
    {
        var l = ChromeLayout.Value;
        int flags = (l.ShowName ? 1 : 0) | (l.ShowActions ? 2 : 0) | (l.ShowForward ? 4 : 0)
                  | (l.SearchMode == MergedSearchMode.Icon ? 8 : 0) | (l.ShowBack ? 16 : 0)
                  | (l.ShowNewTab ? 32 : 0) | (l.ShowTrailing ? 64 : 0) | (l.TabCount ? 128 : 0) | (l.TabsHidden ? 256 : 0);
        var r = Current.Value;
        // The route and the pin store's version: the trailing Pin/Unpin follows a navigation and a pin change.
        // l.Chip is the form the trailing island actually BUILDS from (the view's AuthChip); Auth.Value alone is not enough:
        // the allocator effect publishes the new Chip after Auth flips, so the bar can render once with the stale chip
        // and the version must move again when ChromeLayout lands, or TitleBar's render memo returns the stale tree.
        // FieldSettled: the search field eases to its focused width and back (F6); the regions are pushed once it has SETTLED.
        return HashCode.Combine(flags, (int)l.SearchWidth, (int)l.LeadClusterW, TitleBarTabsVersion(), (int)Auth.Value,
            HashCode.Combine(r.Kind, r.Subject, r.Arg), Sidebar.PinsVersion.Value, HashCode.Combine((int)l.Chip, s_omnibar.FieldSettled.Value, (int)l.TabMaxW));
    }

    // Both fold Shown: the strip's labels come from the staged route, so it must rebuild when that route LANDS (the
    // exit leg after the commit), not only when the workspace or the selection changes.
    static int TitleBarTabsVersion() => HashCode.Combine(TabsVersion.Value, SelectedTab.Value, Shown.Value);

    static int TabStripItemsVersion() => HashCode.Combine(TabsVersion.Value, ChromeLayout.Value.ShowNewTab, Shown.Value, TabTitlesVersion());

    /// <summary>The names the labels read (each tab's page publishes its entity's name, <see cref="PageChromeChannel.PublishedTitle"/>), folded so a
    /// name landing after its page mounted relabels the tab ("Playlist" -> "Late Night"). Subscribes to the publications; moves only when a name does.</summary>
    static int TabTitlesVersion()
    {
        _ = PageChromeChannel.Version.Value;
        var tabs = Tabs.Tabs;
        var shown = Shown.Peek();
        var hash = new HashCode();
        for (int i = 0; i < tabs.Count; i++)
            hash.Add(PageChromeChannel.PublishedTitle(TabLabelStaging.LabelRoute(tabs[i].Route, shown)), StringComparer.Ordinal);
        return hash.ToHashCode();
    }

    static IReadOnlyList<TabViewItem> BuildTabItems()
    {
        var tabs = Tabs.Tabs;
        var shown = Shown.Peek();   // the version folds it; the items source itself is untracked
        var items = new TabViewItem[tabs.Count];
        for (int i = 0; i < items.Length; i++)
        {
            var tab = tabs[i];
            var route = tab.Route;
            // The header and icon name the page ON SCREEN (the staged route lags the commit by the exit leg); the pin
            // id, the drag payload's title and the drop target describe the tab's DESTINATION and keep its own route.
            // Both name the ENTITY once its page has published it (W-Shell-Top: "LoL Worlds Songs 201...", not "Playlist").
            var (destTitle, destGlyph) = Dest(route, PageChromeChannel.PublishedTitle(route));
            var staged = TabLabelStaging.LabelRoute(route, shown);
            var (label, glyph) = staged == route ? (destTitle, destGlyph) : Dest(staged, PageChromeChannel.PublishedTitle(staged));
            int id = tab.Id;
            string? pinId = FrameRules.PinIdFor(route);
            string pinTitle = route.Kind == RouteKind.Search ? Loc.Get(Strings.Nav.Search) : destTitle;
            items[i] = new TabViewItem
            {
                Key = "tab#" + id.ToString(CultureInfo.InvariantCulture),
                Header = label,
                Icon = glyph,
                IsClosable = TabWorkspace.IsClosable(tab, tabs.Count),
                IsPinned = tab.Pinned,
                ContextMenu = () => TabMenu(id),
                // CLICK-PRIMARY: switching tabs is the constant intent, so the mouse drag box is widened.
                Drag = pinId is { } p ? Drag.Source(() => WorkspaceVerbs.Shared.TabPayload(p, pinTitle), clickPrimary: true) : null,
                DropTarget = TabDropTarget(route, id, destTitle),
            };
        }
        return items;
    }

    /// <summary>Every tab is a spring-load waypoint (a dwell activates it); a tab standing for an EDITABLE playlist is
    /// also a deposit destination (the cross-tab append). SpringLoadOnly keeps a non-destination silent rather than a
    /// flashing refusal as a drag crosses the strip. What a tab accepts and what a drop does are
    /// <see cref="IChromeVerbs"/>'s; this only shapes the engine's drop spec.</summary>
    static DropTargetSpec TabDropTarget(in Route route, int tabId, string name)
    {
        var chrome = WorkspaceVerbs.Shared;
        if (chrome.DropSiteFor(route, tabId, name) is { } site)
        {
            return Drop.Target<DragPayload>(Drag.Resource,
                accepts: p => chrome.TabAccepts(p, site),
                onDrop: (p, _) => chrome.TabDrop(p, site),
                caption: _ => Drag.AddTo(name),
                settleOnDrop: false,   // the deposited feel: the lifted visual snaps home
                springLoadMs: Drag.SpringLoadMs,
                onSpringLoad: (_, _) => chrome.ActivateTabById(tabId));
        }
        return Drop.Target<DragPayload>(Drag.Resource,
            springLoadMs: Drag.SpringLoadMs,
            onSpringLoad: (_, _) => chrome.ActivateTabById(tabId),
            springLoadOnly: true);
    }

    /// <summary>The menu row "Open in new tab" for <paramref name="route"/> (one wording and one glyph wherever a menu offers it).</summary>
    internal static MenuFlyoutItem OpenInNewTabRow(Route route)
        => new(Loc.Get(Strings.Menu.OpenInNewTab), Icons.OpenInNewWindow, true, () => WorkspaceVerbs.Shared.OpenTab(route));

    /// <summary>THE TITLE BAR TAKES A DROP (owner, 2026-11-18): anything with a page of its own (a card, a row, a sidebar item) dropped on the bar
    /// opens in a new tab. A tab that takes a deposit (an editable playlist's) keeps its own target, which sits above this one. A lifted TAB is not
    /// taken (it would open a second copy of itself), nor a track (it has no page), nor a queue row.</summary>
    static readonly DropTargetSpec s_newTabDrop = Drop.Target<DragPayload>(Drag.Resource,
        accepts: static p => ShellCaps.Now.Tabs && !NewTabRouteOf(p).IsNone,
        onDrop: static (p, _) =>
        {
            var route = NewTabRouteOf(p);
            if (!route.IsNone) WorkspaceVerbs.Shared.OpenTab(route);
        },
        caption: static _ => Loc.Get(Strings.Menu.OpenInNewTab),
        settleOnDrop: false);

    /// <summary>The page a dropped payload opens, or none.</summary>
    static Route NewTabRouteOf(DragPayload p)
    {
        if (p.FromTab || p.FromQueue || p.Kind is DragKind.Track or DragKind.Folder) return new Route(RouteKind.NotFound);
        var uri = EntityUri.Parse(p.Uri);
        return uri.IsValid ? For(uri, p.Name) : new Route(RouteKind.NotFound);
    }

    static ContextMenuModel? TabMenu(int tabId)
    {
        int index = Tabs.IndexOf(tabId);
        if (index < 0) return null;
        var tab = Tabs.Tabs[index];
        bool pinned = tab.Pinned;
        var chrome = WorkspaceVerbs.Shared;
        var rows = new List<MenuFlyoutItem>(9)
        {
            new MenuFlyoutItem(Loc.Get(pinned ? Strings.Shell.UnpinTab : Strings.Shell.PinTab),
                ActionIcons.Resolve(pinned ? ActionIcons.Unpin : ActionIcons.Pin), true, () => chrome.SetTabPinned(tabId, !pinned)),
            MenuFlyoutItem.Separator,
            new MenuFlyoutItem(Loc.Get(Strings.Shell.CloseTab), Icons.Cancel, Tabs.Count > 1, () => chrome.CloseTabById(tabId)),
            new MenuFlyoutItem(Loc.Get(Strings.Shell.CloseOtherTabs), default, Tabs.HasOtherUnpinned(tabId), () => chrome.CloseOtherTabs(tabId)),
            new MenuFlyoutItem(Loc.Get(Strings.Shell.CloseTabsRight), default, Tabs.HasUnpinnedToRight(index), () => chrome.CloseTabsToRight(tabId)),
            new MenuFlyoutItem(Loc.Get(Strings.Shell.CloseAllUnpinned), default, Tabs.HasAnyUnpinned(), chrome.CloseAllUnpinnedTabs),
        };
        if (PinRow(tab.Route) is { } pinRow)
        {
            rows.Add(MenuFlyoutItem.Separator);
            rows.Add(pinRow);
        }
        return new ContextMenuModel(rows, new ContextMenuHeader(null, Dest(tab.Route).Title));
    }

    /// <summary>The absolute Pin/Unpin row for a destination, or null when it is not pinnable (<see cref="PinVerbs.TargetFor"/>).</summary>
    static MenuFlyoutItem? PinRow(in Route route)
    {
        if (PinVerbs.TargetFor(route) is not { } target) return null;
        return Actions.Menu.Pin(target.Kind == PinRowKind.Unpin, () => PinVerbs.Pin(target.PinId, target.Title), () => PinVerbs.Unpin(target.PinId));
    }

    // ══ 5. THE OVERLAY PANE ════════════════════════════════════════════════════════════════════════════════════════════
    //
    // In the Narrow and Tiny bands the sidebar is an OVERLAY over the page: `Sidebar.Band` decides whether there is one and
    // `Sidebar.OverlayOpen` is the session's open flag. The band's forced mode and the user's collapse never reach it, so
    // the saved desktop preference is never overwritten. Always mounted while the window is narrow; open/close is
    // compositor-only.

    /// <summary>The drawer's core host (T4c): the band's overlay and pinned answers, the single <c>KeyPreview</c> slot it chains while
    /// open (bare Escape closes the overlay; while editing, Escape belongs to the pane first), the leaf-navigation close and the mount
    /// decision. It builds no element: the scrim, the pane and their open/close motion are the structure's <c>Shell.NarrowDrawer</c>
    /// (<c>ClassicDrawer.cs</c>).</summary>
    [CoreHost]
    sealed class NarrowDrawer : Component
    {
        /// <summary>The live reads and verbs the scrim and the pane bind to: cached, equal across renders.</summary>
        static readonly NarrowDrawerParts s_drawerParts = new()
        {
            IsOpen = static () => Sidebar.OverlayOpen.Value || SidebarPaneModeRules.OverlayPinned(Sidebar.Band.Value, Sidebar.Editing.Value),
            IsPinned = static () => SidebarPaneModeRules.OverlayPinned(Sidebar.Band.Value, Sidebar.Editing.Value),
            Width = static viewportW => SidebarPaneModeRules.OverlayWidth(Sidebar.Width.Value, viewportW),
            WidthNow = static viewportW => SidebarPaneModeRules.OverlayWidth(Sidebar.Width.Peek(), viewportW),
            RestingOpacity = static open => Layout.DrawerRestingOpacity(open),
            RestingTranslateX = static (open, width) => Layout.DrawerRestingTranslateX(open, width),
            Close = static () => Sidebar.OverlayOpen.Value = false,
            PaneBody = static () => Sidebar.DrawerPane(),
        };

        /// <summary>The account row's reads and verbs (TC2): the drawer form of the account chip, the bell and the friends door.</summary>
        static readonly DrawerAccountProps s_drawerAccount = new()
        {
            Chip = static () => DrawerProfileChip(),
            SignedIn = static () => ChromeLayout.Value.Chip == FrameRules.ChipForm.Profile,
            SignIn = static () => Spotify.Login(),
            BellUnread = static () => Diagnostics.StoreShot.Presenting.Value ? 0 : SyncUi.BellCount(),
            ToggleNotifications = OpenNotificationPanel,
            ToggleFriends = static () => Ui.Toggle(RailMode.Friends),
        };

        Func<int, bool>? _savedPreview;
        Func<int, bool>? _escapePreview;
        bool _installed;

        public override Element Render()
        {
            var band = Sidebar.Band.Value;
            // A structure without a nav tree has no drawer either (P5 ZK): nothing mounts, nothing opens.
            bool overlay = ShellCaps.Tracked.NavTree && SidebarPaneModeRules.HasOverlay(band);
            bool pinned = SidebarPaneModeRules.OverlayPinned(band, Sidebar.Editing.Value);
            bool open = overlay && (Sidebar.OverlayOpen.Value || pinned);
            var hooks = UseContext(InputHooks.Current);
            var facts = Theming.TierContext.DrawnIn(UseContext(Theming.ThemeFactsContext.Signal));   // the tiers this frame is drawn in
            _escapePreview ??= key =>
            {
                // While editing, Esc belongs to the pane (it exits Edit first); a second Esc then closes the overlay.
                if ((key == Keys.Escape || key == Keys.GamepadB) && Sidebar.OverlayOpen.Peek() && !Sidebar.Editing.Peek())
                {
                    Sidebar.OverlayOpen.Value = false;
                    return true;
                }
                return _savedPreview?.Invoke(key) ?? false;
            };
            // Chain the single KeyPreview slot while open; restore it only if it is still ours.
            UseEffect(() =>
            {
                if (open && !_installed)
                {
                    _installed = true;
                    _savedPreview = hooks.KeyPreview;
                    hooks.KeyPreview = _escapePreview;
                }
                else if (!open && _installed)
                {
                    _installed = false;
                    if (ReferenceEquals(hooks.KeyPreview, _escapePreview)) hooks.KeyPreview = _savedPreview;
                    _savedPreview = null;
                }
            }, DepKey.From(open));
            // A leaf navigation closes the overlay (NavigationView.cpp:4840-4846) — never while editing.
            UseSignalEffect(static () =>
            {
                _ = Current.Value;
                if (SidebarPaneModeRules.LeafInvokeClosesOverlay(Sidebar.Editing.Peek())) Sidebar.OverlayOpen.SetIfChanged(false);
            });

            // BUG E1 (perf): the mount decision stays here (`NarrowDrawerMount.ShouldMount`, the band ALONE, never `Sidebar.OverlayOpen`); the theme
            // mounts nothing but a zero-size placeholder when it is false (no scrim, no second `Sidebar.DrawerPane()`, no overlay PaneHost) and
            // keeps the pane mounted, closed included, for the ENTIRE time the shell is narrow, so the first open has something to slide from.
            // `PaneHost`'s `UseSignalEffect(PumpBinder)` is a `SignalEffectCell` (`IDisposableCell`), so mounting/unmounting across the breakpoint
            // cleanly registers/unregisters the binder pump (verified in the engine's `RenderContext.RunAllCleanups`).
            // Peek, not Value: ShouldMount ignores the open flag entirely (see its own doc).
            return ViewSlots.View(ViewKeys.ShellNarrowDrawer, new NarrowDrawerProps
            {
                Mounted = NarrowDrawerMount.ShouldMount(overlay, Sidebar.OverlayOpen.Peek()),
                Open = open,
                Parts = s_drawerParts,
                // The tier whose title bar carries no identity chip carries the account here (TC2: Classic Compact).
                ShowAccount = ShellPolicy.Tracked.Chrome.BudgetFor(facts.Value.Tiers).TrailingInDrawer,
                Account = s_drawerAccount,
            });
        }
    }

    /// <summary>BUG E1's pure mount decision (`docs/plans/wavee/wavee-0.3-bug-handoff-2026-09-15.md` §7,
    /// `NarrowDrawer.Render`): whether the overlay's heavy subtree (the scrim plus a second full `Sidebar.DrawerPane()`)
    /// should be mounted at all. Deliberately takes <paramref name="overlayOpen"/> and ignores it — the decision is the
    /// band alone. A version of this that also required <paramref name="overlayOpen"/> would unmount the pane the instant
    /// it closes on a narrow window, which would then pop in with no animation the next time it opens (the reveal/close
    /// slide needs the pane already mounted). Engine-free and pure so it is unit-testable without mounting a component
    /// (<c>ShellNarrowDrawerTests</c>).</summary>
    public static class NarrowDrawerMount
    {
        public static bool ShouldMount(bool hasOverlay, bool overlayOpen) => hasOverlay;
    }

    // ══ 6. THE NOTIFICATION PANEL (ch 19 W14-W17, A9) ══════════════════════════════════════════════════════════════

    static INotificationVerbs PanelVerbs => NotificationVerbs.Shared;

    /// <summary>The panel's settings door: close the panel first (its focus restore must not land on a closing popup), then Settings at the
    /// Notifications category.</summary>
    static readonly Action s_openNotificationSettings = static () =>
    {
        NotificationVerbs.PanelCloser?.Invoke();
        SettingsLinks.Open("notifications");
    };

    /// <summary>THE one open path for the panel, shared by the bell and the profile menu's row (installed into
    /// <see cref="NotificationsLauncher"/>): same placement and chrome, and the open is the panel's DEMAND — it refetches
    /// the stale feeds and advances the watermarks every time. A second press closes it.</summary>
    public static void OpenNotificationPanel(IOverlayService overlay, Func<NodeHandle> anchor, Ref<OverlayHandle?> handle)
    {
        if (handle.Value is { IsOpen: true } open) { open.Close(); return; }
        s_lastBell = new BellAnchor(overlay, anchor, handle);
        OpenNotificationPanelAt(overlay, anchor, handle, FlyoutPlacement.BottomEdgeAlignedRight);
    }

    /// <summary>The bell the panel last opened from: "Review" (the status line's, the failure toast's) opens it there again.</summary>
    sealed record BellAnchor(IOverlayService Overlay, Func<NodeHandle> Anchor, Ref<OverlayHandle?> Handle);

    static readonly RootState<BellAnchor?> s_lastBellState = new("Shell.LastBell");   // ROOT-LIFETIME (RootScope.cs)
    static BellAnchor? s_lastBell { get => s_lastBellState.Value; set => s_lastBellState.Value = value; }
    static readonly RootState<IOverlayService?> s_frameOverlayState = new("Shell.FrameOverlay");   // ROOT-LIFETIME (RootScope.cs)
    static IOverlayService? s_frameOverlay { get => s_frameOverlayState.Value; set => s_frameOverlayState.Value = value; }
    static readonly Ref<OverlayHandle?> s_reviewHandle = new(null);

    /// <summary>"Review" (offline plan 10.4, 10.6): the notification panel, on the All filter (the caller set it), at the bell it last opened from;
    /// before any bell has opened it, centred over the window. A panel already open stays as it is.</summary>
    static void ReviewNotifications()
    {
        if (s_lastBell is { } bell && !Controls.IsNullOverlay(bell.Overlay))
        {
            if (bell.Handle.Value is { IsOpen: true }) return;
            OpenNotificationPanelAt(bell.Overlay, bell.Anchor, bell.Handle, FlyoutPlacement.BottomEdgeAlignedRight);
            return;
        }
        if (s_frameOverlay is not { } overlay || Controls.IsNullOverlay(overlay) || s_reviewHandle.Value is { IsOpen: true }) return;
        OpenNotificationPanelAt(overlay, static () => s_contentRegion, s_reviewHandle, FlyoutPlacement.Full);
    }

    static void OpenNotificationPanelAt(IOverlayService overlay, Func<NodeHandle> anchor, Ref<OverlayHandle?> handle, FlyoutPlacement placement)
    {
        var h = overlay.Open(anchor, static () => NotificationPanel(), placement,
            new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Popup)
            {
                ConstrainToRootBounds = false,
            });
        handle.Value = h;
        OverlayService.Track(h);
        Action close = h.Close;
        NotificationVerbs.PanelCloser = close;
        h.ClosedAction = () =>
        {
            handle.Value = null;
            if (ReferenceEquals(NotificationVerbs.PanelCloser, close)) NotificationVerbs.PanelCloser = null;
        };
        Notify.PanelOpened(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        HintFacts.BellOpened();   // hints #7
    }

    /// <summary>The panel's host: the feed's signals, the filter, the expanded row, the relative-time tick and the update-progress mirror.
    /// The picture is `Overlay.Notifications`; every click it makes is a verb on <see cref="NotificationsHost"/>.</summary>
    [CoreHost]
    sealed class NotificationPanelView : Component
    {
        NotificationsHost? _host;

        public override Element Render()
        {
            var expanded = UseSignal("");
            var tick = UseSignal(0);
            // The Sync group (offline plan 10.6): the core's model, its own memo, so the outbox draining re-renders the group and never the feed.
            var overlay = UseContext(Overlay.Service);
            var sync = UseComputed(() => SyncUi.ShowsGroup(Notify.Filter.Value) ? SyncUi.Group(overlay) : SyncGroup.Empty);
            // Relative times advance while open; a frame-clock interval that auto-pauses when parked.
            UseInterval(() => tick.Value = tick.Peek() + 1, Notify.RelativeTickMs);
            UseSignalEffect(static () =>
                Notify.UpdateProgress.Value = Math.Clamp(Notify.Update.Value.ProgressPercent / 100f, 0f, 1f));

            var feed = Notify.Items.Value;
            var filter = Notify.Filter.Value;
            var social = Notify.SocialState.Value;
            var releases = Notify.ReleasesState.Value;
            _ = tick.Value;
            string expandedId = expanded.Value;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var rows = new List<Notification>(feed.Items.Count);
            for (int i = 0; i < feed.Items.Count; i++)
            {
                var n = feed.Items[i];
                if (Notify.PassesFilter(n, filter)) rows.Add(n);
            }

            return ViewSlots.View(ViewKeys.OverlayNotifications, new NotificationsProps
            {
                Filter = filter,
                Rows = rows,
                Now = now,
                ExpandedId = expandedId,
                EmptyText = rows.Count == 0 ? Loc.Get(Notify.EmptyMessageKey(filter, social, releases)) : "",
                Loading = rows.Count == 0 && Notify.FeedLoading(filter, social, releases),
                Clear = Notify.ShowsClear(filter) ? Notify.ClearActivity : null,
                CanUndo = Notify.UndoActivity is not null,
                UpdateProgress = Notify.UpdateProgress,
                Sync = sync,
                Host = _host ??= new NotificationsHost(expanded),
                OpenSettings = s_openNotificationSettings,
            });
        }
    }

    /// <summary>What a click in the panel reaches: the model's state (filter, read marks, the activity journal's undo) and the verbs.</summary>
    sealed class NotificationsHost(Signal<string> expanded) : INotificationsHost
    {
        public INotificationVerbs Verbs => PanelVerbs;

        public void SetFilter(NotifyFilter filter) => Notify.Filter.Value = filter;

        public void ToggleActivity(in Notification n)
        {
            Notify.MarkRead(n.Id);
            expanded.Value = expanded.Peek() == n.Id ? "" : n.Id;
        }

        public void Undo(in Notification n)
        {
            if (Notify.UndoActivity is { } undo) _ = PanelVerbs.UndoActivityAsync(undo, n);
        }

        public NotificationActivityTarget? ActivityTarget(in Notification n)
        {
            var subject = n.Subject;
            if (!subject.IsValid) return null;
            var route = For(subject);
            string text = route.IsNone ? subject.Text : Dest(route).Title;
            if (text.Length == 0) return null;
            return new NotificationActivityTarget(text, route.IsNone ? null : () => PanelVerbs.OpenRoute(route));
        }

        /// <summary>An ALBUM release answers a right-click with the one album menu (the cards' own — Play next, Add to queue, Save, Go to
        /// artist…). An episode release has no container menu.</summary>
        public Func<ContextMenuModel?>? ReleaseMenu(in Notification n)
        {
            if (n.ReleaseKind != NewReleaseKind.Album || !n.Subject.IsValid) return null;
            var target = ActionTarget.ForAlbum(n.Subject, n.Title);
            string? art = n.ImageUrl, creator = n.Creator;
            return () => Menus.Container(in target, art, creator);
        }
    }
}
