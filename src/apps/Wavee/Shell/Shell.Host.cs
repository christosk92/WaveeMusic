// ── Shell/Shell.Host.cs ────────────────────────────────────────────────────────────────────────────────────────────
// window, activation, session snapshot, history.json / play-log.json / play-recency.json (ch 16), the file-drop
// hook
//
// Role: SHELL
// Owner: I
// Wave: 4
// Budget: 1000 lines
// Spec: plan 800 + ch 16 + ch 29
// Named partial: `Shell.Host.Deck.cs` (gap batch B3b) — the play log and the session document's deck meet playback
//
// THE COMPOSITION ROOT'S SECOND HALF. `Platform.Boot()` already opened the settings store, the log, the credential
// slot and the locale — everything that must exist BEFORE there is a window. This file owns everything from the window
// outwards: the crash net, the `wavee://` registration, the activation intake, the theme seed, the engine loop, and
// the three documents the shell persists. THE SINGLE-INSTANCE GATE ITSELF moved earlier (D1, 2026-09-19):
// `AcquireInstance` is called by `App.Main`, right after `InstallMarshallers` and BEFORE `RegisterShapes`/`Store.Use`/
// `Entities.Boot` — a second launch's own boot must never open (and, on a schema change, delete/recreate) the running
// instance's cache file. `Run` merely takes the gate `AcquireInstance` already holds.
//
// THE ROOT SEAM. `Shell.UI.cs` (stage 2) owns the frame component; this file must run the loop before that file
// exists. The seam is the FIELD `RootFactory`, not a `static partial Element Root()`: a partial method with a return
// value REQUIRES an implementing declaration, so the partial-method form does not compile until `Shell.UI.cs` is
// written — and stage 1 has to build. Stage 2 assigns `Shell.RootFactory = static () => Embed.Comp(() => new Frame());`
// from its own boot, before `Run` is called; until then the loop paints an empty content region, which is exactly what
// the Wave-4 gate's "`--fake` shows the shell frame with an empty content host" describes.

using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

using FluentGpu;
using FluentGpu.Controls;     // ToolTip.CloseOpen — a parked page's bubble must not outlive the route
using FluentGpu.Dsl;
using FluentGpu.Hooks;
using FluentGpu.Hosting;      // FrameStats — the one-shot `boot.firstframe` mark's FrameCompleted payload
using FluentGpu.Signals;
using FluentGpu.WindowsApi.Activation;
using FluentGpu.WindowsApi.Packaging;

namespace Wavee;

public static partial class Shell
{
    /// <summary>The engine host's starting scene size, the window's and the headless inspector's alike (<c>AppHost</c>'s
    /// <c>initialSceneCapacity</c>): the scene store and the render thread's snapshot slots start at the steady-state size, and the
    /// idle trim never shrinks below it. Growing from 64 by doubling ~45 column arrays put LOH allocations and gen2 collections inside
    /// the first scrolls and navigations (realize=6.8/13.9 ms frames with gc=…/1, 2026-09-23). The headless host once started at 64,
    /// so its first scrolls paid that growth (a snapshot slot and the recorder's span table doubling, ~4.6 MB on one Liked Songs scroll
    /// frame) and the inspector's GC counts described a host the app is not (2026-11-20).</summary>
    internal const int SceneCapacity = 8192;

    // ══ 1. THE SHELL'S LIVE CELLS ═══════════════════════════════════════════════════════════════════════════════════
    //
    // Created ONCE, for the process. `Shell.Root` is mounted once and never remounted for a theme or a route change,
    // so every value it shows reaches it through one of these or through a bound prop — nothing is a constructor
    // argument (the props-freeze contract).

    /// <summary>The current destination. Pages receive route VALUES, never this signal.</summary>
    public static readonly Signal<Route> Current = new(new Route(RouteKind.Home));

    /// <summary>Which direction the NEXT swap travels. Written BEFORE <see cref="Current"/> in the same flush, so the
    /// reconciler can Peek it and get the direction that belongs to the route it is about to activate.</summary>
    public static readonly Signal<NavTransitionKind> Motion = new(NavTransitionKind.Neutral);

    public static readonly Signal<bool> CanBack = new(false);
    public static readonly Signal<bool> CanForward = new(false);

    /// <summary>The merged chrome row's resolved allocation. Published ONLY when a stage flips, so a resize drag does
    /// not re-render the bar per pixel.</summary>
    public static readonly Signal<Chrome> ChromeLayout = new(Chrome.FromWidth(1180f, 1));

    /// <summary>Bumped whenever the tab list changes shape; the strip rebuilds its items on the bump.</summary>
    public static readonly Signal<int> TabsVersion = new(0);

    /// <summary>The strip's selection cell — a PROJECTION the shell re-asserts after every workspace op. Never read
    /// back to decide whether a tab changed; ask the workspace model.</summary>
    public static readonly Signal<int> SelectedTab = new(0);

    /// <summary>The omnibar's text. Synced to the route on NAVIGATION only, never on keystrokes.</summary>
    public static readonly Signal<string> SearchText = new("");

    /// <summary>A monotonic ticket the omnibar watches to take focus (Ctrl+F, the icon-mode flyout).</summary>
    public static readonly Signal<int> SearchFocusRequest = new(0);

    /// <summary>The command palette is open (Ctrl+K).</summary>
    public static readonly Signal<bool> PaletteOpen = new(false);

    /// <summary>The window's material: who owns the tint and whether its colour is settled.</summary>
    public static readonly Signal<TintOwner> Material = new(TintOwner.Neutral);

    /// <summary>The profile chip's one verb.</summary>
    public static readonly Signal<AuthState> Auth = new(AuthState.SignInRequired);

    /// <summary>The nav model. A mutable struct field, not a signal: its ARITHMETIC is pure and its OBSERVABLE half is
    /// the four signals above, so a reader never has to copy two lists to learn that Back is enabled.</summary>
    static Nav s_nav = new(new Route(RouteKind.Home));

    /// <summary>The tab workspace.</summary>
    public static TabWorkspace Tabs { get; } = new();

    static int s_savedPinnedRevision;

    /// <summary>Stage 2's frame component. See the file header for why this is a FIELD and not a partial method.</summary>
    internal static Func<Element>? RootFactory = null;

    /// <summary>Boot's last timing mark: <c>boot.firstframe</c>, the first frame the engine actually rendered — the
    /// number that answers "how long did the user stare at nothing". Subscribed once, right before <c>Run</c>; logs
    /// and unsubscribes on its own first invocation so it never fires again for the rest of the process.</summary>
    static Action<FrameStats>? s_firstFrameMark;

    static void OnFirstFrameRendered(FrameStats _)
    {
        if (!s_firstFrameLogged)
        {
            s_firstFrameLogged = true;
            Log.Event(WaveeLogLevel.Info, "app", "boot.firstframe", "", null, Log.SinceStartMs);
            Crash.Host.NoteFirstFrame();
            StartupTimeline.Mark("firstFrame");
        }
        // The rest of the startup timeline rides the following frames: the first present (the device's own stamp), the window
        // shown by its reveal gate, the first route restored. Then this unsubscribes and never runs again.
        if (!s_firstPresentMarked && FluentGpu.Rhi.D3D12.D3D12Device.FirstPresentQpc is var present and not 0)
        {
            s_firstPresentMarked = true;
            StartupTimeline.MarkAt("firstPresent", present);
        }
        if (!s_revealedMarked && FluentApp.WindowVisible) { s_revealedMarked = true; StartupTimeline.Mark("revealed"); }
        if (!s_restoredMarked && Diagnostics.NavigationFrameWatch.NavigationId > 0) { s_restoredMarked = true; StartupTimeline.Mark("restored"); }
        if (!(s_firstPresentMarked && s_revealedMarked && s_restoredMarked)) return;
        FluentApp.FrameCompleted -= s_firstFrameMark;
        s_firstFrameMark = null;
        Log.Event(WaveeLogLevel.Info, "app", "boot.timeline", StartupTimeline.Line(), null, Log.SinceStartMs);
    }

    static bool s_firstFrameLogged, s_firstPresentMarked, s_revealedMarked, s_restoredMarked;

    // ══ 2. THE GATE, THEN RUN — the window and the engine loop ══════════════════════════════════════════════════════

    /// <summary>Held between a successful <see cref="AcquireInstance"/> and <see cref="Run"/>'s exit tail — the SAME
    /// gate, never recreated in between. Null on the harness arms (`--frames` / `--screenshot`), which skip it
    /// entirely, same as before this was split out of <see cref="Run"/>.</summary>
    static SingleInstanceGate? s_gate;

    /// <summary>This process's own activation, computed once by <see cref="AcquireInstance"/>. <see cref="Run"/> reads
    /// it to finish what a successful acquire started (the first activation payload, the tray start-hidden decision).
    /// Meaningless while <see cref="s_gate"/> is null.</summary>
    static ActivationArgs s_activation;

    /// <summary>Set by <see cref="AcquireInstance"/>, whichever way it returned. <see cref="Run"/> asserts this before
    /// doing anything else: it must never run without the composition root having made the gate decision first, or a
    /// launch that skipped it could open the store — and, on a schema change, delete/recreate it — out from under a
    /// running instance (the 2026-09-18 corruption).</summary>
    static bool s_instanceAcquired;

    /// <summary>THE SINGLE-INSTANCE GATE (D1). Called ONCE by the composition root (<c>App.Main</c>), immediately
    /// after <c>Shell.InstallMarshallers()</c> and BEFORE <c>App.RegisterShapes</c> / <c>Store.Use</c> /
    /// <c>Entities.Boot</c> — a second launch's own boot must never touch the running instance's cache file. Reads the
    /// process's own command line through the SAME <see cref="ParseArgs"/> <see cref="Run"/> uses, so the harness arms
    /// (`--frames` / `--screenshot`) make exactly one gate decision, not two: they skip the gate here, and
    /// <see cref="Run"/> later finds <see cref="s_gate"/> null — unchanged from before this method existed.
    /// <para>Returns false when a running instance took the launch — it already has this process's activation payload
    /// through the gate, so the caller's whole job is to shut down at once: no <c>RegisterShapes</c>, no
    /// <c>Store.Use</c>, no <c>Entities.Boot</c>, no setting written.</para></summary>
    /// <summary>The launch switches that take a value: each value is the switch's (a profile folder, a theme id, a file for
    /// the screenshot), never a deep link or a file the shell handed over. Without this, `--profile C:\p` read as a file
    /// activation and every profile launch logged `deeplink.refused: C:\p`.</summary>
    internal static readonly string[] ValueOptions =
        ["--profile", "--fg", "--theme", "--fake-video", "--whatsnew", "--screenshot", "--frames", "--width", "--height", "--window-monitor", "--window-rect"];

    public static bool AcquireInstance()
    {
        var args = Platform.Args.Argv;
        ParseArgs(args, out int frames, out string? screenshot, out _, out _);
        s_instanceAcquired = true;
        if (screenshot is not null || frames >= 0) return true;   // the harness arms: no gate, same as always

        s_gate = new SingleInstanceGate();
        s_activation = ActivationArgs.FromCurrentProcess("wavee", ValueOptions);
        // A sign-in StartupTask carries its task id, not a deep link: to a running instance it is a bare relaunch.
        string payload = s_activation.Kind is ActivationKind.Launch or ActivationKind.StartupTask ? "" : s_activation.Argument;
        // The instance is PROFILE-scoped (InstanceIdRules): a --profile run is its own instance beside the user's Wavee
        // (evidence-diagnostics §A.7) — a second launch of the same profile still redirects to it, never across profiles.
        if (s_gate.TryAcquire(InstanceIdRules.For(Platform.ProfileRoot), "FluentGpuWindow", payload)) return true;

        // A second launch handed its payload to the running instance through the gate; leaving is the whole point —
        // nothing after this call may open a store or write a setting.
        s_gate.Dispose();
        s_gate = null;
        Log.Event(WaveeLogLevel.Info, "app", "boot.handoff", "a running instance took the launch", null, Log.SinceStartMs);
        return false;
    }

    /// <summary>Everything from the window outwards. NEVER RETURNS until exit. Requires <see cref="AcquireInstance"/>
    /// to have already run (the composition root's job, before the store opens) — throws otherwise.
    /// <para>ORDER IS THE CONTRACT, and every step names what breaks without it:</para>
    /// <list type="number">
    /// <item>the CLI/harness args, because the window size reads them (the gate decision was already made, by
    /// <see cref="AcquireInstance"/>, off the SAME parse);</item>
    /// <item>the crash net, BEFORE the window — a crash during device init must still leave a report;</item>
    /// <item>finishing what a successful <see cref="AcquireInstance"/> started — <c>wavee://</c> registration + the
    /// first activation payload — because a second launch must hand its deep link to the running instance and exit
    /// rather than opening a second window;</item>
    /// <item>the theme seed, BEFORE the window comes up, or the first frame flashes the wrong palette;</item>
    /// <item>the three documents, because the first render reads the restored route;</item>
    /// <item>the loop;</item>
    /// <item>the exit tail: the tray icon (it must never outlive the window), then flush the session document (the
    /// shell's unmount cleanup never runs on shutdown, so a pending debounced save would be lost), then the toast
    /// platform, then the instance gate.</item>
    /// </list></summary>
    public static void Run()
    {
        if (!s_instanceAcquired)
            throw new InvalidOperationException(
                "Shell.Run called without Shell.AcquireInstance — the composition root must acquire the single-instance gate before opening the store.");

        var args = Platform.Args.Argv;
        ParseArgs(args, out int frames, out string? screenshot, out int winW, out int winH);
        // A `--screenshot` run's review-capture flags (Diagnostics.CaptureOptions): the off-screen surface, a Manual zoom for
        // the run, and a wavee:// deep link. All of them are inert without `--screenshot`.
        var capture = Diagnostics.CaptureOptions.Parse(args);
        ZoomService.RunZoom = capture.RunZoom;
        // Where the user left the main window (Shell.Host.Placement.cs). The harness, capture and explicit-size launches keep
        // their own size and never read or write it. Restored, the first frame's size (and the zoom seeded from it) is the
        // restored client at the target monitor's DPI, so nothing re-lays out once the window is shown.
        bool followPlacement = frames < 0 && screenshot is null && !capture.Offscreen && !HasExplicitSize(args)
            && Array.IndexOf(args, "--window-monitor") < 0;   // a test run's window is placed by its own args (PlaceTestWindow)
        var restore = followPlacement ? WindowPlacementStore.ResolveForLaunch() : null;
        var zoomMonitor = ZoomService.PrimaryMonitor();
        if (restore is { Plan: var plan })
        {
            winW = (int)MathF.Round(plan.ClientSizeDip.Width);
            winH = (int)MathF.Round(plan.ClientSizeDip.Height);
            if (!plan.WorkAreaPx.IsInfinite)
                zoomMonitor = new ZoomMonitor(plan.WorkAreaPx.W / plan.DpiScale, plan.WorkAreaPx.H / plan.DpiScale);
        }
        if (followPlacement) WindowPlacementStore.Arm();

        InstallCrashNet();
        if (!Platform.Args.Headless && !Platform.Args.RelaunchBroker)
            Crash.Host.Install(Platform.LogFolder, Log.BasePath);   // the BASE path: the handler derives the day's file at bundle time
        InstallMarshallers();

        // The gate itself was already acquired by AcquireInstance, before RegisterShapes/Store.Use/Entities.Boot ran;
        // this just finishes what a successful acquire started. s_gate is null on the harness arms, which never held one.
        bool startHidden = false;
        if (s_gate is not null)
        {
            RegisterProtocols();
            if (s_activation.Kind is ActivationKind.Protocol or ActivationKind.File or ActivationKind.ToastActivated)
                s_pendingActivation = s_activation.Argument;
            FluentApp.ActivationRedirected += OnActivationRedirected;

            // The notification area (Platform/Tray.Host.cs). Start hidden ONLY for the launch the user did not click: the
            // packaged StartupTask, or the unpackaged Run value's --tray. Arming records intent; the icon itself is
            // created on the UI thread by the root's tracked effect (RootHost below).
            startHidden = Tray.StartHidden(
                Platform.Settings.Get(Platform.Keys.TrayStartHidden),
                Tray.ModeFrom(Platform.Settings.Get(Platform.Keys.TrayIconMode)),
                s_activation.Kind == ActivationKind.StartupTask,
                Tray.HasTrayArg(args));
            Tray.Host.Arm(startHidden);
            // The launch fact (hints #8, #9): a launch by hand, as opposed to Windows starting it at sign-in.
            HintFacts.Launched(atSignIn: s_activation.Kind == ActivationKind.StartupTask || Tray.HasTrayArg(args));
        }
        // The harness arms hold no gate, so the activation above never parks their deep link: a capture's own
        // `wavee://open?route=…&arg=…` goes through the same drain a cold protocol launch does (the shell's first effect).
        else if (capture.DeepLink.Length > 0) s_pendingActivation = capture.DeepLink;

        Wavee.Theming.Colours.ColourChoice.Seed(Platform.Settings);   // the colour sets first: the mode's seed installs the definition they shape (#184)
        Appearance.Seed(Appearance.ModeOf(Platform.Settings.Get(Platform.Keys.ThemeMode)));   // the persisted preference, else the live OS theme (a fresh install)
        LoadDocuments();

        Exception? loopFailure = null;
        try
        {
            Log.Event(WaveeLogLevel.Info, "app", "boot.window", "", null, Log.SinceStartMs);
            StartupTimeline.Mark("window");
            s_firstFrameMark = OnFirstFrameRendered;
            FluentApp.FrameCompleted += s_firstFrameMark;
            // `--crash-probe boot`: a deliberate boot-time throw, BEFORE the harness ever creates a window — the
            // report chrome (Crash.Host.ArmProbe) never mounts to dispatch it, so this is the boot arm's only wiring.
            if (Crash.Host.ProbeMode() == "boot") throw new InvalidOperationException("--crash-probe boot");
            FluentAppHarness.Run(
                // The factory runs after the engine created the window and before the first frame. The engine installed the OS accent as a
                // `Tok.SetAccent` override there, which would win over the active theme's accent: release it (Appearance, THE OS ACCENT).
                static () => { Appearance.OnWindowCreated(); Diagnostics.Probe.PlaceProbeWindow(); Diagnostics.Probe.PlaceTestWindow(); return new RootHost(); },
                new AppOptions
                {
                    // MinWidth 300 (DIP): the shell is verified sound below 360 — the detail surface is in vertical
                    // mode, the track table is at its narrowest tier and the hero artwork is at its 64-DIP floor — and
                    // 360 was a hard ~564 physical-px floor at 150 % DPI that stopped the window fitting a half-screen
                    // split. MinHeight 330 (DIP, tuned Classic F8, #197): before it the window could be dragged down to a
                    // title-bar strip; 330 keeps the title row, a 210-DIP page and the player bar on screen.
                    Title = "Wavee Music", Width = winW, Height = winH,
                    // The saved placement (null = the default size at the OS default position): the window is created AT it,
                    // maximized when it was, clamped into the nearest work area by the engine (Shell.Host.Placement.cs).
                    InitialBoundsPx = restore?.Saved ?? default,
                    InitialMaximized = restore?.Plan.Maximized ?? false,
                    MinWidth = 300, MinHeight = (int)Theming.TierPolicy.WindowMinHeight, CustomFrame = true,
                    // Always base Mica, never Mica Alt: Alt's stronger tint reads as an over-saturated navy chrome
                    // next to apps that default to base Mica on the same wallpaper. The material is visible through
                    // EVERY chrome band — title bar, sidebar band, player dock — because the root is transparent and
                    // each band is a deliberate paint-site OMISSION over live Mica, not a fill.
                    MicaAlt = false,
                    // Every frame over the panel's refresh interval is logged with WHICH components rendered and who
                    // allocated. ALWAYS ON: a slow frame that cannot be attributed is a slow frame that does not get
                    // fixed.
                    RenderCensus = true,
                    // `--d3d12-debug`: the D3D12 debug layer, for the memory soak's live-object census (FluentApp.RequestGpuLiveCensus).
                    // A diagnostics launch only: the layer validates every call and costs frame time and memory.
                    D3D12DebugLayer = Array.IndexOf(Platform.Args.Argv, "--d3d12-debug") >= 0,
                    InitialSceneCapacity = SceneCapacity,
                    // App-wide UI zoom, seeded BEFORE the first frame (the theme discipline: no startup jump). Not the
                    // persisted level as it stands: the Auto zoom the 500 ms loop would settle this window on, so the first
                    // frame is final and nothing re-zooms half a second later.
                    Zoom = ZoomService.InitialZoom(ZoomService.Mode, ZoomService.PersistedLevel, winW, winH, zoomMonitor),
                    // The engine's decoded-image disk cache lands under Wavee's own app data, next to logs/ and the
                    // library — ONE folder for "everything Wavee wrote", which is what the Storage tab measures and
                    // what factory reset wipes.
                    ImageCacheDirectory = Path.Combine(Platform.LocalFolder, "cache", "images"),
                    // Every cover-art request in the same `wire.call` log as the api's (no storm count: a grid IS a burst).
                    ImageHttpHandler = static inner => Wire.Handler("images", inner, storms: false),
                    // The sign-in launch into the tray: the window exists, the tree mounts, nothing paints until the icon
                    // (or a second launch) shows it.
                    StartHidden = startHidden,
                    // A real-window test run (`--window-monitor`, `--no-activate`; Diagnostics.Probe.TestWindow.cs) never takes the
                    // foreground: owner rule 2026-11-17, test runs go on the secondary screen and never interrupt the person's work.
                    NoActivate = Diagnostics.Probe.NoActivateArg(args),
                    // The first frame the user sees is final (Classic tuning F9): the window stays hidden until a frame has
                    // presented (no bare Mica first) with the setup plate already up when a first run or a re-auth is due, and
                    // every later show-from-hidden (the tray) repaints first the same way. Entrances seeded on the hidden
                    // frames start on the first shown one (EP20, F11). The gate's watchdog shows the window regardless.
                    RevealOnFirstPresent = true,
                    FirstFrameReady = Setup.Wizard.FirstFrameReady,
                },
                new HarnessOptions
                {
                    Frames = frames, Screenshot = screenshot,
                    // `--offscreen`: lay out and render at --width x --height DIP (x --scale px), not at what the monitor allows.
                    SurfaceSizeDip = capture.Offscreen ? new FluentGpu.Foundation.Size2(winW, winH) : default,
                    SurfaceScale = capture.Scale,
                });
        }
        catch (Exception ex)
        {
            loopFailure = ex;
            Log.Critical("app", "Fatal error in the app loop", ex);
            Log.Flush();
            throw;
        }
        finally
        {
            Crash.CleanupDiagnostics.Run(loopFailure, static () =>
            {
                Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.ShellCleanup);
                // The icon FIRST (tray plan §7.6). It normally left already, on the UI thread, with the close that ended the
                // loop; this is the belt for a loop that ended any other way.
                Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Tray);
                Tray.Host.Shutdown();
                // The deck's last word goes into the session document BEFORE its flush writes it (G-078).
                CaptureDeckForExit();
                // A main-window placement still inside its debounce (a drag just before the quit) is written now.
                WindowPlacementStore.Flush();
                // The shell's unmount cleanup never runs on shutdown (the host does not unmount the tree), so a pending
                // debounced save would be LOST. These three are the only documents that can be mid-debounce.
                Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.SessionFlush);
                Session.Flush();
                History.Store.Flush();
                PlayLog.Flush();
                Notify.HostShutdown();
                Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.OsPlayback);
                Playback.Os.Shutdown();
                Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Evidence);
                Diagnostics.Evidence.DrainForExit();   // a bundle mid-write finishes (bounded 1.5 s)
                Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.AiLyrics);
                AiLyrics.Shutdown();      // stops the model download (partials stay) and the NPU worker within 2 s
                s_fetchWake?.Dispose();
                s_audioWarm?.Dispose();
                s_memoryPoll?.Dispose();   // RECURRING (unlike the one-shots above): must stop, not just have already fired
                s_gate?.Dispose();
                s_gate = null;
                Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.ShellDone);
            }, static ex =>
            {
                Log.Error("app", "shutdown.cleanup.secondary", ex);
                Log.Flush();
            });
        }
    }

    /// <summary>The documents the first render reads (the session, history, play log, the restored route), then
    /// the play log and the deck document meet playback and the launch restore — before the first frame, after the session
    /// document is loaded (G-078, G-079; Shell.Host.Deck.cs). <see cref="Run"/>'s and the headless host's shared prelude,
    /// after the theme seed.</summary>
    static void LoadDocuments()
    {
        Session.Load();
        History.Store.Load();
        PlayLog.Load();
        RestoreNav();
        Log.Event(WaveeLogLevel.Info, "app", "boot.documents", "", null, Log.SinceStartMs);
        StartupTimeline.Mark("documents");
        AttachPlayback();
    }

    static void ParseArgs(string[] args, out int frames, out string? screenshot, out int winW, out int winH)
    {
        frames = -1;
        screenshot = null;
        // --width/--height override the startup client size. They exist for the screenshot loop: a responsive page's
        // breakpoints can only be verified by capturing AT each width, and the alternative is dragging by hand.
        winW = 1180;
        winH = 760;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--frames" && i + 1 < args.Length && int.TryParse(args[i + 1], out int f)) frames = f;
            else if (args[i] == "--screenshot" && i + 1 < args.Length) screenshot = args[i + 1];
            else if (args[i] == "--width" && i + 1 < args.Length && int.TryParse(args[i + 1], out int w) && w >= 300) winW = w;
            else if (args[i] == "--height" && i + 1 < args.Length && int.TryParse(args[i + 1], out int h) && h >= 300) winH = h;
        }
    }

    // ── 2.1 the UI-thread marshallers and the frame tick ────────────────────────────────────────────────────────────
    //
    // FOUR CORE seams default to running a callback INLINE, which is what keeps their unit suites single-threaded:
    // `Playback.ToUi`, `Spotify.Post`, `Store.Post` and `Palette.Post`. Left at that default in the GUI, a network or
    // audio thread folds Playback's state and writes the entity tables concurrently with the UI thread. ONLY this method
    // (and the future headless host, which owns its own loop) may assign them — no page, test double or feature file.
    //
    // The engine's poster only exists once the host does (inside `FluentAppHarness.Run`), so the seams are installed
    // HERE, before the first frame, with a poster that QUEUES until the root component hands over the real one on its
    // first render (`AttachUiPoster`). A callback posted between the two is delivered in order on the UI thread, never
    // inline on the thread that posted it.

    static readonly System.Collections.Concurrent.ConcurrentQueue<Action> s_earlyPosts = new();
    static volatile Action<Action>? s_uiPost;

    static int s_marshallersInstalled;
    static Action<Action>? s_marshal;

    /// <summary>The `--video-probe` driver's door to the UI thread (Diagnostics.Probe.Video.cs): the same poster every seam uses.</summary>
    internal static void PostUiForProbe(Action a) => s_marshal!(a);
    static System.Threading.Timer? s_fetchWake;
    static int s_fetchWakeAt = int.MaxValue;

    /// <summary>Installs the UI-thread poster into every cross-thread seam. Called FIRST in <c>App.Main</c> (after the
    /// headless arm), before any boot can post: posts queue until the root attaches the engine's poster, then drain in
    /// order (G-013). Idempotent: <see cref="Run"/> calls it too. Only this and the headless host assign these seams.</summary>
    public static void InstallMarshallers()
    {
        if (Interlocked.Exchange(ref s_marshallersInstalled, 1) != 0) return;
        AssignPosters(static action =>
        {
            // END OF THE DRAIN: a posted action commits into the tables, and a table's `Changed` signal fires only in
            // `Entities.Publish` — so every posted action is followed by it, early posts included, or a surface bound to
            // a table waits for an unrelated frame. The headless host publishes on its own tick and never runs this.
            Action a = PublishAfter.Wrap(action);
            if (s_uiPost is { } live) { live(a); return; }
            s_earlyPosts.Enqueue(a);
            // The root may have attached between the check and the enqueue: drain through it so nothing strands.
            if (s_uiPost is { } late) DrainEarlyPosts(late);
        });
        AiLyrics.Install(s_marshal!);     // on-device AI lyrics: the boot scan (NPU, installed files) runs off the UI thread
        Residency.Install();             // the memory governor's two arenas (Platform/Residency.Pins.cs) — idempotent, pre-boot safe
        Residency.HostQuiet = static () => FluentApp.IsSettledForPause(NavGcPolicy.InteractionQuietMs);   // the post-navigation gen-0 collection's quiet gate
        FluentApp.FrameCompleted += s_frameTick;
    }

    /// <summary>Point every cross-thread seam at <paramref name="post"/>: the four core seams, the lyrics store, the Store
    /// shot, the sidebar store, the planner's drain wake and this file's own timers (<see cref="s_marshal"/>). The GUI
    /// assigns them once (<see cref="InstallMarshallers"/>); the headless host assigns its host's poster per mount and
    /// puts the previous values back on dispose (<see cref="PosterSeams"/>).</summary>
    static void AssignPosters(Action<Action> post)
    {
        Playback.ToUi = post;
        Spotify.Post = post;
        Store.Post = post;
        Wavee.Palette.Post = post;
        Lyrics.Store.ToUi = post;         // the lyrics document store's UI-thread hop (G-008)
        Diagnostics.StoreShot.ToUi = post;   // the Store shot's settle timer lands back on the UI thread
        s_marshal = post;
        Sidebar.Activate(post);          // the sidebar store's write completions and the binder's publishes land on the UI thread

        // THE planner's wake for an owed drain (wave D4). `Fetch.Drain()` below sends what a tick's `Ensure`s bucketed —
        // but it rides the RENDERED frame, and an ask made outside one (a posted answer's re-plan, a session event, a
        // minimized window) would wait for an unrelated repaint. So the first owe of a tick posts one drain through the
        // UI poster: the engine drains posts before its idle and minimize gates, so the loop wakes for it, and it runs
        // after everything already queued — every ask of the pass is in its bucket by then. A tick whose frame renders
        // anyway drains at `FrameCompleted` first and the posted drain finds nothing owed (two bool compares). The
        // lambda is static and `s_drainWake` is one cached delegate; the post reuses the pooled `PublishAfter` wrapper.
        Fetch.WakeForDrain = static () => s_marshal?.Invoke(s_drainWake);
    }

    /// <summary>The values <see cref="AssignPosters"/> replaces, captured so the headless host can restore them when a
    /// mount ends: a seam left pointing at a disposed host would drop every later post.</summary>
    readonly record struct PosterSeams(Action<Action> PlaybackToUi, Action<Action> SpotifyPost, Action<Action> StorePost,
        Action<Action> PalettePost, Action<Action> LyricsToUi, Action<Action> StoreShotToUi, Action<Action>? Marshal,
        Action<Action> SidebarToUi, Action? WakeForDrain)
    {
        public static PosterSeams Capture() => new(Playback.ToUi, Spotify.Post, Store.Post, Wavee.Palette.Post, Lyrics.Store.ToUi,
            Diagnostics.StoreShot.ToUi, s_marshal, Sidebar.ToUi, Fetch.WakeForDrain);

        public void Restore()
        {
            Playback.ToUi = PlaybackToUi;
            Spotify.Post = SpotifyPost;
            Store.Post = StorePost;
            Wavee.Palette.Post = PalettePost;
            Lyrics.Store.ToUi = LyricsToUi;
            Diagnostics.StoreShot.ToUi = StoreShotToUi;
            s_marshal = Marshal;
            Sidebar.Activate(SidebarToUi);
            Fetch.WakeForDrain = WakeForDrain;
        }
    }

    static readonly Action<FrameStats> s_frameTick = FrameTick;

    // THE frame tick. `Fetch.Drain()` sends the tick's buckets — one request per shape, however many `Ensure`s
    // filled it — and re-tries a bucket the online gate is holding; `Palette.Tick()` is how the grading debounce
    // fires; both are two comparisons when idle. An expired fetch backoff re-sends through the idle wake below
    // (`ArmFetchWake`, re-armed at the end of every tick), rendering or not. It rides the host's per-RENDERED-frame
    // relay, so an idle window (no frames) ticks nothing — a palette deadline that lands while idle is served on the
    // next frame, which that layer documents as a delay, never a loss. The delegate is cached (`s_frameTick`): zero allocation per
    // frame. The payload is the engine's `FrameStats` (`Action<FrameStats>`), read here for ONE bit: `ScrollActive` —
    // was any viewport in user-driven motion this frame or the last (`AppHost.AnyUserScrollMoving`).
    /// <summary>THE frame tick: the planner's clock and drain, the scroll edge, the publish cadence, the palette pump.
    /// Raised at the end of every rendered frame — by <c>FluentApp.FrameCompleted</c> in the GUI, by the mounted host's
    /// <c>AppHost.FrameCompleted</c> under the headless shell host. UI THREAD.</summary>
    public static void FrameTick(FrameStats stats)
    {
        // The planner's clock (app seconds) FIRST: nothing else in the GUI moves `Entities.Now`, so without this a
        // fetch backoff never expires in the app (the headless host's tick does the same, Diagnostics.Probe.cs).
        Entities.Now = Store.ToApp(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        Fetch.Drain();
        // The scroll bit, and its FALLING edge: the palette pump does not re-arm itself while a scroll is live
        // (PublishCadence.PalettePumpAllowed), so the rows it left queued are picked up here, once, when the
        // scroll ends. Read before the publish so the edge frame publishes as a non-scroll frame.
        bool wasScrolling = ScrollActive;
        ScrollActive = stats.ScrollActive;
        if (wasScrolling && !stats.ScrollActive) Wavee.Palette.ResumeIfPending();
        // A write made by a UI event handler (not a posted action) is published here, on the frame it rendered —
        // on the cadence: every frame when no scroll is live, every 4th frame / 50 ms while one is (W2-A1). The
        // tables already hold the data; only the `Changed` fan-out waits.
        PublishOnCadence();
        Lyrics.Requests.AfterPublish();
        Wavee.Palette.Tick();
        Store.FlushPalette();
        Wavee.HomeUi.PreviewAudio.FrameTick();   // the shelf's song preview: its ownership check and fades (one bool when idle)
        ArmFetchWake();
    }

    // ── the publish cadence (W2-A1) ─────────────────────────────────────────────────────────────────────────────────
    //
    // Both publish sites — the frame tick above and the posted-answer wrapper below — go through `PublishOnCadence`,
    // so during a fling neither a rendered frame nor a landing answer fans the `Changed` counters out more often than
    // `PublishCadence` allows. The frame counter and the stamp measure from the last opportunity TAKEN (dirty or not;
    // `Entities.Publish` early-outs on an empty dirty set, so a no-op reset costs one compare), which keeps the beat
    // steady instead of bursting the moment something lands.

    /// <summary>Was any viewport in user-driven scroll motion on the most recent rendered frame (or the one before —
    /// <c>AppHost.AnyUserScrollMoving</c>)? Written only by the frame tick, on the UI thread; read by the palette pump's
    /// self re-arm gate and the lyrics glow deferral. False until the first frame.
    /// </summary>
    public static bool ScrollActive { get; private set; }

    static int s_framesSinceLast;
    static long s_lastPublishTicks;
    static System.Threading.Timer? s_publishWake;
    static bool s_publishWakeArmed;

    /// <summary>Publish now if the cadence allows, otherwise count the frame and let the dirty set wait. UI THREAD.
    /// <para>A deferral arms <see cref="s_publishWake"/> for <see cref="PublishCadence.ScrollMaxLagMs"/>: `ScrollActive`
    /// is true for the engine's 120 ms hold AFTER the last scroll frame, and if no further frame renders inside that
    /// hold (nothing else is dirty — the deferred set cannot wake the loop, because waking it is exactly what the publish
    /// does) the set would otherwise strand until the next unrelated frame. The wake posts through the UI poster, whose
    /// wrapper runs this same method with the lag bound now met.</para></summary>
    static void PublishOnCadence()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        float msSinceLast = (float)System.Diagnostics.Stopwatch.GetElapsedTime(s_lastPublishTicks, now).TotalMilliseconds;
        if (!PublishCadence.ShouldPublish(ScrollActive, s_framesSinceLast, msSinceLast))
        {
            s_framesSinceLast++;
            if (Entities.PendingPublications > 0) ArmPublishWake();
            return;
        }
        s_framesSinceLast = 0;
        s_lastPublishTicks = now;
        Entities.Publish();
    }

    static void ArmPublishWake()
    {
        if (s_publishWakeArmed) return;
        s_publishWakeArmed = true;
        s_publishWake ??= new System.Threading.Timer(static _ => s_marshal?.Invoke(OnPublishWake), null, Timeout.Infinite, Timeout.Infinite);
        s_publishWake.Change((int)PublishCadence.ScrollMaxLagMs, Timeout.Infinite);
    }

    /// <summary>The wake's UI-thread arm. Empty on purpose: it arrives through the poster, whose <see cref="PublishAfter"/>
    /// wrapper runs <see cref="PublishOnCadence"/> after it — at least <see cref="PublishCadence.ScrollMaxLagMs"/> after
    /// the deferral that armed it, so the lag bound is met and the set publishes even if `ScrollActive` is stale.</summary>
    static void OnPublishWake() => s_publishWakeArmed = false;

    /// <summary>Start the updater with the installed UI poster, so its snapshots reach <c>Notify.Update</c> on the UI
    /// thread. The composition root calls it AFTER <c>Diagnostics.Install</c>, which assigns the metered probe the updater
    /// reads at start — which is why it is not part of <see cref="InstallMarshallers"/>. Idempotent (the host's own latch);
    /// a no-op before the marshallers exist.</summary>
    public static void StartUpdater()
    {
        if (s_marshal is { } post) Update.Host.Start(post);
    }

    /// <summary>One posted action followed by a publish ON THE CADENCE (<see cref="PublishOnCadence"/>): immediate when no
    /// scroll is live, exactly as before; during a scroll the answer commits into the tables and the `Changed` fan-out
    /// waits for the frame tick's next allowed publish, so a fling does not fan out once per landing answer (W2-A1).
    /// POOLED: a wrapper and its bound delegate are made once and reused, so a post allocates nothing after warm-up; a
    /// burst deeper than the pool allocates its overflow and keeps up to <see cref="PoolCap"/> of it.</summary>
    sealed class PublishAfter
    {
        const int PoolCap = 64;
        static readonly Stack<PublishAfter> s_pool = new(PoolCap);

        Action? _inner;
        readonly Action _run;

        PublishAfter() => _run = Run;

        public static Action Wrap(Action inner)
        {
            PublishAfter? wrapper = null;
            lock (s_pool) { if (s_pool.Count > 0) wrapper = s_pool.Pop(); }
            wrapper ??= new PublishAfter();
            wrapper._inner = inner;
            return wrapper._run;
        }

        void Run()
        {
            Action? inner = _inner;
            _inner = null;
            lock (s_pool) { if (s_pool.Count < PoolCap) s_pool.Push(this); }
            inner?.Invoke();
            PublishOnCadence();
            Lyrics.Requests.AfterPublish();   // G-252: a parked lyrics resolve completes on the publication that names its row
        }
    }

    /// <summary>The one idle wake (decision D23): a one-shot timer armed to the earliest fetch backoff deadline — or to
    /// now, while a drain is owed (<see cref="Fetch.NextWakeAt"/>) — which posts the pump through the UI poster when no
    /// frame would. Re-armed only when the deadline moves, so a rendered frame costs one integer compare. UI THREAD.</summary>
    static void ArmFetchWake()
    {
        int at = Fetch.NextWakeAt();
        if (at == s_fetchWakeAt) return;
        s_fetchWakeAt = at;
        if (at == int.MaxValue) { s_fetchWake?.Change(Timeout.Infinite, Timeout.Infinite); return; }
        long dueMs = Math.Max(0L, (at - (long)Entities.Now) * 1000L);
        s_fetchWake ??= new System.Threading.Timer(static _ => s_marshal?.Invoke(OnFetchWake), null, Timeout.Infinite, Timeout.Infinite);
        s_fetchWake.Change(dueMs, Timeout.Infinite);
    }

    static void OnFetchWake()
    {
        s_fetchWakeAt = int.MaxValue;
        Entities.Now = Store.ToApp(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        Fetch.Pump(PumpVia.Wake);
        ArmFetchWake();
    }

    static readonly Action s_drainWake = OnDrainWake;

    /// <summary>The posted half of <see cref="Fetch.WakeForDrain"/>: the tick's drain for asks made outside a rendered
    /// frame (wave D4). The same three steps as the frame tick's fetch half — the planner's clock, the drain, the idle
    /// wake re-armed to whatever deadline is left — so a drain posted from an idle or minimized window leaves exactly as
    /// one from a rendered frame does. UI THREAD (it arrives through the poster).</summary>
    static void OnDrainWake()
    {
        Entities.Now = Store.ToApp(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        Fetch.Drain();
        ArmFetchWake();
    }

    /// <summary>The root's first render hands over the engine's UI-thread poster. Idempotent.</summary>
    static void AttachUiPoster(Action<Action> post)
    {
        if (s_uiPost is not null) return;
        s_uiPost = post;
        Platform.UiThreadId = Environment.CurrentManagedThreadId;   // the settings facade's DEBUG off-thread write check (G-077)
        DrainEarlyPosts(post);
        // The toast platform's UI half: activations and deep links from toasts arrive through the same intake as a second
        // launch (G-009). The window exists by the root's first render.
        Notify.HostInstall(post, static link => ApplyDeepLink(link));
        ArmAudioWarm();
        ArmMemoryGovernor();
    }

    /// <summary>How long after the root's first render the audio backend is built (<c>Playback.Audio.Warm</c>): past the
    /// startup burst (the first frames, the launch restore, the session's first replies), and early enough that the first
    /// play does not pay for the endpoint probe.</summary>
    public const int AudioWarmDelayMs = 3_000;

    static System.Threading.Timer? s_audioWarm;

    /// <summary>The one-shot warm (named, P10): a timer armed once at attach that posts <c>Playback.Audio.Warm</c> through
    /// the UI poster. Warm is idempotent, so a play that already built the backend makes it a no-op.</summary>
    static void ArmAudioWarm()
    {
        if (s_audioWarm is not null) return;
        s_audioWarm = new System.Threading.Timer(static _ => s_marshal?.Invoke(static () => Playback.Audio.Warm()),
            null, AudioWarmDelayMs, Timeout.Infinite);
    }

    /// <summary>The memory governor's poll interval (Platform/Residency.cs's <c>Residency.Poll</c>). 30s, matching
    /// 0.2.10's — frequent enough that a moderate-pressure spell sheds prefetched art within one listening session,
    /// rare enough that the private-bytes read (one <see cref="System.Diagnostics.Process"/> handle) never shows up
    /// in a profile. No environment-variable switch (house rule): the poll is always on.</summary>
    public const int MemoryPollIntervalMs = 30_000;

    static System.Threading.Timer? s_memoryPoll;

    /// <summary>The governor's SETTLE tick after a navigation lands (Platform/Residency.Heap.cs, <c>NavGcPolicy</c>): first
    /// check <see cref="NavGcPolicy.QuietMs"/> after the landing, then every <see cref="NavGcRetryMs"/> while the decision is
    /// open. A one-shot timer that posts through the UI marshaller, like the poll: an idle app paints no frames, so it cannot
    /// ride the frame tick.</summary>
    public const int NavGcRetryMs = 100;

    static System.Threading.Timer? s_navGc;
    static readonly Action s_navGcTick = static () => { if (Residency.NavGcTick()) s_navGc?.Change(NavGcRetryMs, Timeout.Infinite); };

    /// <summary>A navigation landed: note it with the governor and (re)arm its settle timer. UI thread.</summary>
    internal static void ArmNavGc()
    {
        Residency.NoteNavigationLanded();
        s_navGc ??= new System.Threading.Timer(static _ => s_marshal?.Invoke(s_navGcTick), null, Timeout.Infinite, Timeout.Infinite);
        s_navGc.Change((int)NavGcPolicy.QuietMs, Timeout.Infinite);
    }

    /// <summary>Arm the governor's RECURRING poll (unlike <see cref="ArmAudioWarm"/> / <see cref="ArmJumpList"/>,
    /// which fire once): every tick posts <c>Residency.Poll</c> through the UI marshaller, never runs inline on the
    /// timer's own thread pool thread — <c>Store.TrimMemory</c> asserts <c>ReferenceEquals(scope, Entities.Current)</c>,
    /// which only holds on the UI thread (C1), and <c>ShellPins.Refresh</c> reads UI-thread-affine state besides.</summary>
    static void ArmMemoryGovernor()
    {
        if (s_memoryPoll is not null) return;
        s_memoryPoll = new System.Threading.Timer(static _ => s_marshal?.Invoke(static () => Residency.Poll()),
            null, MemoryPollIntervalMs, MemoryPollIntervalMs);
    }

    /// <summary>The nav stack's route subjects — <see cref="Nav.Current"/>, every entry of <c>Back</c> and every entry
    /// of <c>Forward</c> — for the memory governor's entity-store pin set (<c>Platform/Residency.Pins.cs</c>'s
    /// <c>ShellPins.Refresh</c>). UI thread only, like every other read of <see cref="s_nav"/>; appends into
    /// <paramref name="into"/> rather than allocating, so a caller can reuse one buffer across polls.</summary>
    internal static void CollectNavSubjects(List<EntityId> into)
    {
        if (s_nav.Current.Subject.IsValid) into.Add(s_nav.Current.Subject.Id);
        for (int i = 0; i < s_nav.Back.Count; i++)
            if (s_nav.Back[i].Subject.IsValid) into.Add(s_nav.Back[i].Subject.Id);
        for (int i = 0; i < s_nav.Forward.Count; i++)
            if (s_nav.Forward[i].Subject.IsValid) into.Add(s_nav.Forward[i].Subject.Id);
    }

    static System.Threading.Timer? s_jumpList;

    /// <summary>The taskbar jump list's one-shot attach, armed once from <c>RestoreNav</c>. Same shape as
    /// <see cref="ArmAudioWarm"/>: a timer that POSTS through the UI marshaller, so the work leaves the launch thread
    /// (time-to-window is what the boot marks measure) but still lands on the UI thread the two document stores
    /// require. `Attach` earns exactly one rebuild; the rebuild builds its write here and hands the shell COM
    /// transaction to the jump list's own STA worker (#115), which catches and logs its own failures.</summary>
    static void ArmJumpList()
    {
        // The jump list is keyed by the app's AUMID — shared with the user's Wavee: a --profile instance leaves it alone.
        if (s_jumpList is not null || s_headless || !Playback.Os.JumpList.OwnsList(Platform.ProfileRoot)) return;
        s_jumpList = new System.Threading.Timer(static _ => s_marshal?.Invoke(static () => Playback.Os.JumpList.Attach(
                recentContexts: static max => PlayLog.RecentContexts(max),
                recentSurfaces: static max => History.RecentSurfaces(History.Store.Entries, max))),
            null, JumpListDelayMs, Timeout.Infinite);
    }

    /// <summary>How long the jump-list attach waits before posting. Longer than the audio warm: the taskbar menu is
    /// not reachable until the user has the window, and a COM transaction competing with the first frames is the one
    /// thing this deferral exists to avoid.</summary>
    const int JumpListDelayMs = 2_000;

    static void DrainEarlyPosts(Action<Action> post)
    {
        while (s_earlyPosts.TryDequeue(out var queued)) post(queued);
    }

    /// <summary>The two PROCESS-level handlers. The UI-thread one lives in the engine loop; these catch everything
    /// else, and everything here is best-effort because we are terminating — but a failure is LOGGED, never
    /// swallowed: a silent catch here is how a lost crash report went unnoticed.</summary>
    static void InstallCrashNet()
    {
        AppDomain.CurrentDomain.UnhandledException += static (_, e) =>
        {
            Log.Critical("crash", "Unhandled exception (terminating=" + e.IsTerminating + ")", e.ExceptionObject as Exception);
            try { Log.Flush(); } catch (Exception) { }
        };
        TaskScheduler.UnobservedTaskException += static (_, e) =>
        {
            Log.Error("crash", "Unobserved task exception", e.Exception);
            Log.Flush();
            e.SetObserved();
        };
        AppDomain.CurrentDomain.ProcessExit += static (_, _) =>
        {
            // Belt and braces: the normal path already flushes, but this is the one hook that ALSO fires when Windows
            // force-closes us during an otherwise-orderly shutdown before that line runs.
            try { Session.Flush(); } catch (Exception) { }
            try { Log.Flush(); } catch (Exception) { }
        };

        // WP-0 spike (crash-diagnostics-implementation.md §B.0): registers the filter/VEH candidates so a native AV in
        // foreign code (`--crash-probe native`) proves — or disproves — that either sees it under NativeAOT.
        Crash.NativeHook.Install();
    }

    /// <summary>UNPACKAGED ONLY. A packaged build declares its protocols AND its startup task in the manifest and the
    /// OS owns both: writing the same HKCU keys from here would fight the manifest registration and leave a stale
    /// association pointing at an install path that moves on every update.</summary>
    static void RegisterProtocols()
    {
        // Only the default profile owns the OS registrations: a --profile instance must never re-point the user's
        // wavee:// / spotify: handlers or their sign-in start at this exe (InstanceIdRules.OwnsOsIntegration).
        if (PackageIdentity.IsPackaged || !InstanceIdRules.OwnsOsIntegration(Platform.ProfileRoot)) return;
        try
        {
            if (Environment.ProcessPath is not { Length: > 0 } exe) return;
            ProtocolRegistrar.RegisterProtocol("wavee", exe, "Wavee");
            // The opt-in `spotify:` handler follows the setting in BOTH directions, so turning it off in a previous
            // session actually gives the scheme back rather than leaving a stale association behind.
            if (Platform.Settings.Get(Platform.Keys.HandleSpotifyLinks)) ProtocolRegistrar.RegisterProtocol("spotify", exe, "Wavee");
            else ProtocolRegistrar.UnregisterProtocol("spotify");
        }
        catch (Exception ex)
        {
            Log.Warn("app", "wavee:// protocol registration failed", ex);
        }
        SyncStartupRegistration();
    }

    /// <summary>UNPACKAGED ONLY (the manifest owns a packaged build's StartupTask). "Start Wavee when I sign in" follows
    /// the setting in BOTH directions, and the Run value carries <c>--tray</c> exactly when a sign-in launch may start
    /// hidden (<see cref="Tray.StartupArguments"/>). Called at startup and by <c>Tray.Host.OnSettingsChanged</c>, so a
    /// toggle reaches the NEXT sign-in rather than the one after the next launch. Fail-soft.</summary>
    public static void SyncStartupRegistration()
    {
        if (PackageIdentity.IsPackaged || !InstanceIdRules.OwnsOsIntegration(Platform.ProfileRoot)
            || Environment.ProcessPath is not { Length: > 0 } exe) return;
        try
        {
            if (Platform.Settings.Get(Platform.Keys.StartOnLogin))
                ProtocolRegistrar.RegisterStartup("Wavee", exe, Tray.StartupArguments(
                    Platform.Settings.Get(Platform.Keys.TrayStartHidden),
                    Tray.ModeFrom(Platform.Settings.Get(Platform.Keys.TrayIconMode))));
            else ProtocolRegistrar.UnregisterStartup("Wavee");
        }
        catch (Exception ex)
        {
            Log.Warn("app", "start-on-login registration failed", ex);
        }
    }

    // ══ 3. ACTIVATION → THE ONE DEEP-LINK INTAKE ════════════════════════════════════════════════════════════════════

    static string s_pendingActivation = "";

    /// <summary>A second launch's payload, redirected here by the single-instance gate. The engine delivers it on the UI
    /// thread, parked frames included, so a tray-hidden Wavee hears it. It PARKS the payload and posts the drain, which
    /// runs it through <see cref="ApplyDeepLink"/> — and that door decides whether the window comes up. A bare relaunch
    /// never reaches the door (there is nothing to drain), so it wakes here.
    /// <para>The drain is posted through the PROCESS-lifetime poster (<see cref="s_uiPost"/>, the GUI root's, above the theme's
    /// remount), never from inside the themed frame: a runtime theme switch unmounts that frame and mounts the next one only on
    /// the frame that commits the switch, which a minimized or parked window does not render, so a drain hooked to the frame was
    /// gone for as long as the window stayed down (2026-11-17: every wavee:// verb after a switch on a minimized window went
    /// unanswered for 90 s). Before the root exists the payload waits; the frame's first mount drains it.</para></summary>
    static void OnActivationRedirected(string raw)
    {
        raw ??= "";
        Volatile.Write(ref s_pendingActivation, raw);
        if (raw.Length == 0 && Tray.WakeFor(DeepLinkKind.None)) Tray.Host.ShowWindow();
        else if (raw.Length > 0 && s_uiPost is { } post) post(s_drainActivation);
    }

    /// <summary>The payload waiting to be applied, taken atomically. `Shell.UI.cs` polls this from a UI-thread effect;
    /// a toast activation reaches the same door through <c>Notify.HostInstall</c>'s hop.</summary>
    public static string TakePendingActivation() => Interlocked.Exchange(ref s_pendingActivation, "");

    /// <summary>THE deep-link door. Every intake — an OS protocol activation, a redirected second launch, a toast
    /// click, the play-a-link dialog — arrives here, so a toast can never reach a destination a link cannot. The door
    /// also decides whether the window comes up (<see cref="Tray.WakeFor"/>): an open, a play, a report or an unknown
    /// payload un-hides, restores and fronts it; a jump-list Pause / Resume and <c>wavee://quit</c> never do.</summary>
    public static void ApplyDeepLink(ReadOnlySpan<char> raw)
    {
        // A payload's trailing NUL (a WM_COPYDATA sender counting its terminator) is cut inside DeepLink() itself, so the
        // parser, this wake decision and the `deeplink.refused` line below all see the clean text; the refused log
        // trims it the same way for the raw echo.
        int nul = raw.IndexOf('\0');
        if (nul >= 0) raw = raw[..nul];
        // The diag verbs are developer-only; an offline `--fake` demo (no account, memory-only settings) takes them too, so the
        // feature recorder can be proven on a demo window before it films a real profile.
        var verb = DeepLink(raw, Platform.Settings.Get(Platform.Keys.DeveloperMode) || Platform.Args.Fake);
        if (Tray.WakeFor(verb.Kind)) Tray.Host.ShowWindow();
        switch (verb.Kind)
        {
            case DeepLinkKind.Open:
                GoToLinked(verb.Route);   // Shell.Links.cs: the settings-tab slug rule lives there, shared with a link click
                break;
            case DeepLinkKind.Play:
                if (verb.Context.Length > 0) OnPlayContext?.Invoke(EntityUri.Parse(verb.Context));
                else OnPlayLink?.Invoke(verb.Link);
                break;
            case DeepLinkKind.Resume:
                Playback.Resume("deeplink");
                break;
            case DeepLinkKind.Pause:
                Playback.Pause("deeplink");
                break;
            case DeepLinkKind.Report:
                OnReportRequested?.Invoke(verb.Arg);
                break;
            case DeepLinkKind.Quit:
                Tray.Host.Quit();   // the latch first: a quit is never turned into a hide by close-to-tray
                break;
            case DeepLinkKind.Mini:
                MiniPlayer.Toggle("jumplist");   // the mini player opens (or closes back to the full window); the main window is its business
                break;
            case DeepLinkKind.Diag:
                Diagnostics.Evidence.Apply(verb.Diag);   // the evidence harness (EvidenceBundle.cs); replies are files
                break;
            default:
                Log.Warn("nav", "deeplink.refused: " + raw.ToString());
                break;
        }
    }

    /// <summary>`wavee://play?ctx=&lt;uri&gt;` — play a CONTEXT. A seam rather than a direct `Playback` call: the
    /// transport verb needs a resolved row + cursor, and resolving a bare uri into one is the context resolver's job
    /// (Wave 5). The shell knows WHERE the intent came from; it does not know how to seed a queue.</summary>
    public static Action<EntityUri>? OnPlayContext;

    /// <summary>A pasted module url (`wavee://play?link=…`, the Play ▸ Link… dialog). Owner T's `Modules.cs` installs
    /// the router; a null hook means the app has no playback modules, which is a real build.</summary>
    public static Action<string>? OnPlayLink;

    /// <summary>`wavee://open?route=report&amp;arg=bug|crash|…` — a report is a DIALOG, never a tab and never a
    /// history entry. `+Shell.Overlays.UI.cs` installs it.</summary>
    public static Action<string>? OnReportRequested;

    /// <summary>`wavee://open?route=settings&amp;arg=&lt;link&gt;`: Settings opens on that category or dial (`Settings.Open`); set by
    /// Settings.InstallScreens.</summary>
    public static Action<string>? OnSettingsTabRequested;

    /// <summary>Settings was entered from another page with no link (a forward commit to the bare settings route): the registry's page opens on
    /// its home (settings rework phase 4, owner decision 1). Back and Forward never call it. Set by Settings.InstallScreens.</summary>
    public static Action? OnSettingsEntered;

    // ══ 4. THE NAV VERBS (the SHELL half — the reducer is Shell.cs) ═════════════════════════════════════════════════

    /// <summary>Commit a forward navigation and run the SIX side effects 0.2.9's 19-line `Go` carries beside the stack
    /// push. Each one names what it is for:</summary>
    public static void GoTo(in Route route, NavOrigin? origin = null, NavTransitionKind motion = NavTransitionKind.Forward)
    {
        // A theme transaction is building the new frame under a frozen one: the navigation waits for its thaw start (plan 4.2 f).
        if (Theming.ThemeHost.IsTransactionRunning && HoldGoTo(route, origin, motion)) return;
        // History always opens in its OWN tab (a global view — the browser convention).
        if (route.Kind == RouteKind.History && Current.Peek().Kind != RouteKind.History)
        {
            OpenTab(route);
            return;
        }
        Commit(route, origin, motion);
    }

    static bool HoldGoTo(Route route, NavOrigin? origin, NavTransitionKind motion)
        => Theming.ThemeHost.HoldNavigation(() => GoTo(route, origin, motion));

    /// <summary>The commit half of <see cref="GoTo"/>, without the own-tab rule — a fresh tab's FIRST route lands
    /// here, or opening History in a new tab would open another new tab, forever.</summary>
    static void Commit(in Route route, NavOrigin? origin, NavTransitionKind motion)
    {
        var normalized = Redirected(route) with { Tab = Tabs.ActiveId };
        Fetch.Resume(AskedBy(normalized));        // what Spotify refused there is asked for once more
        RouteKind before = s_nav.Current.Kind;
        if (!Go(ref s_nav, normalized))
        {
            LeavePanelSheet();                    // a link to the page already under the sheet
            return;
        }
        normalized = s_nav.Current;

        ArmForward(normalized);                   // the connected flight (Shell.Connected.cs): the card's cover into the page's hero, before the route
        Motion.Value = motion;                    // BEFORE the route, in the same flush
        Origins.Write(normalized, origin);        // every Go writes; null OVERWRITES — latest arrival wins
        Current.Value = normalized;
        RouteCommitted();
        LeavePanelSheet();
        if (normalized.Kind == RouteKind.Settings && before != RouteKind.Settings && normalized.Arg.IsEmpty) OnSettingsEntered?.Invoke();
        CanBack.Value = s_nav.CanBack;
        CanForward.Value = false;
        History.Store.Add(normalized);            // the navigation log
        SyncActiveTab(normalized);                // the tab follows the page
        SyncOmnibar(normalized);
        Session.CaptureNav();
    }

    /// <summary>The row a page's refused asks belong to: its subject, <see cref="User.Me"/> for the account's own lists, the feed for
    /// Home, whose board has no Retry. None for one of Home's filters, Browse and Search, which have one, nor for Concerts, which asks
    /// outside the planner.</summary>
    static EntityId AskedBy(in Route r)
        => r.Kind == RouteKind.Home && r.Arg.IsEmpty ? Entities.HomeFeed().Id : IsAccountPage(r.Kind) ? User.Me.Id : r.Subject.Id;

    /// <summary>What every route commit does besides moving the signals: close an open tooltip. Pages are KeepAlive
    /// destinations (<c>Flow.KeepAlive</c>, <see cref="KeepAliveSlots"/> parked pages), so the old page is PARKED, not
    /// unmounted — its ToolTip owner stays mounted and, under a still pointer, geometrically "hovered": no leave edge,
    /// the safe-zone poll keeps it, and the bubble outlives the page it described until the 5 s dwell (recording
    /// 2026-09-16: a discography drawer's "Go to album" tip parked over the album page it had just opened).</summary>
    static void RouteCommitted()
    {
        User.NoteLibraryRoute(Current.Peek());   // the library's word lands on the kind last shown (User.LibraryLanding)
        ToolTip.CloseOpen();
        HintFacts.PageCommitted();   // a page left a moment after its swap (hints #10)
    }

    /// <summary>A navigation the user makes (a link, Back, Forward, a tab they pick) while the panel is the Compact bottom SHEET closes it: the sheet
    /// covers the page, so an artist's name in Now playing left it up over the artist's page. A docked or floating panel leaves the page in view and
    /// stays (a queue kept open while browsing). A redirect swap or a closed tab is not such a move and leaves it.</summary>
    static void LeavePanelSheet()
    {
        if (Ui.RailOpen.Peek() && Ui.PanelPlacement.Peek() == Theming.Contracts.PanelPlacement.Sheet) PanelHost.Shared.Close();
    }

    /// <summary>A route that is really ANOTHER page (Spotify's listen-later playlist is the Podcasts library's Your
    /// Episodes view): returns the page to show instead, or null to keep the route. Consulted by every commit and every
    /// back/forward/tab step, so no path lands on the stand-in. Installed by <c>Playlist.InstallPages</c>.</summary>
    public static Func<Route, Route?>? Redirect;

    static Route Redirected(in Route route) => Redirect?.Invoke(route) is { } to ? to with { Tab = route.Tab } : route;

    /// <summary>A back/forward/tab step that landed on a redirected route swaps it in place (no extra history step).</summary>
    static void RedirectCurrent()
    {
        var to = Redirected(s_nav.Current);
        if (!SameSlot(to, s_nav.Current)) Restore(ref s_nav, to);
    }

    /// <summary>Swap the page showing for another WITHOUT a history step: a route that turned out to be another page
    /// only once its own data landed (a cold-opened Your Episodes playlist, <see cref="Redirect"/>'s late half). Neutral
    /// motion; Back still leaves to wherever it led before.</summary>
    public static void ReplaceCurrent(in Route route)
    {
        var normalized = route with { Tab = Tabs.ActiveId };
        if (SameSlot(normalized, s_nav.Current)) return;
        Restore(ref s_nav, normalized);
        ArmNone(normalized);
        Motion.Value = NavTransitionKind.Neutral;
        Current.Value = normalized;
        RouteCommitted();
        History.Store.Add(normalized);
        SyncActiveTab(normalized);
        SyncOmnibar(normalized);
        Session.CaptureNav();
    }

    /// <summary>The entry Back would show (the route below the current one in the history), or false when Back has none.</summary>
    public static bool TryPeekBack(out Route route)
    {
        if (s_nav.Back.Count == 0) { route = default; return false; }
        route = s_nav.Back[^1];
        return true;
    }

    public static void GoBack()
    {
        if (PageStepBack()) return;   // a step the page opened in place goes first (Shell.PageBack.cs)
        if (!BackStep(ref s_nav)) return;
        RedirectCurrent();
        ArmBack(Current.Peek(), s_nav.Current);   // the hero of the page being left flies back into its card (Shell.Connected.cs)
        Motion.Value = NavTransitionKind.Back;
        Current.Value = s_nav.Current;
        RouteCommitted();
        LeavePanelSheet();
        CanBack.Value = s_nav.CanBack;
        CanForward.Value = s_nav.CanForward;
        History.Store.Add(s_nav.Current);
        SyncActiveTab(s_nav.Current);
        SyncOmnibar(s_nav.Current);
        Session.CaptureNav();
    }

    public static void GoForward()
    {
        if (!ForwardStep(ref s_nav)) return;
        RedirectCurrent();
        ArmForwardStep(s_nav.Current);   // mouse Forward after a Back flies from the card it left (Shell.Connected.cs)
        Motion.Value = NavTransitionKind.Forward;
        Current.Value = s_nav.Current;
        RouteCommitted();
        LeavePanelSheet();
        CanBack.Value = s_nav.CanBack;
        CanForward.Value = s_nav.CanForward;
        History.Store.Add(s_nav.Current);
        SyncActiveTab(s_nav.Current);
        SyncOmnibar(s_nav.Current);
        Session.CaptureNav();
    }

    /// <summary>A tab SWITCH. Neutral motion, no stack push, no origin write, no history record.</summary>
    static void RestoreTo(in Route route)
    {
        var to = Redirected(route);
        Restore(ref s_nav, to);
        ArmNone(to);
        Motion.Value = NavTransitionKind.Neutral;
        Current.Value = to;
        if (!SameSlot(to, route)) SyncActiveTab(to);   // the tab's stored route follows the redirect
        SyncOmnibar(to);
        Session.CaptureNav();
    }

    /// <summary>The omnibar IS the search page's query. Leaving Search clears it back to the placeholder; arriving on
    /// Search restores the route arg. Live typing is untouched because this runs on NAVIGATION only, never on
    /// keystrokes.</summary>
    static void SyncOmnibar(in Route r)
    {
        string next = r.Kind == RouteKind.Search ? ArgOf(r) ?? "" : "";
        if (!string.Equals(SearchText.Peek(), next, StringComparison.Ordinal)) SearchText.Value = next;
    }

    static void SyncActiveTab(in Route r)
    {
        Tabs.SetActiveRoute(r);
        TabsVersion.Value++;
        PersistPinsIfChanged();
    }

    // ── 4.1 the workspace ops ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The ONE place a workspace op meets the shell: re-assert the strip's selection cell FROM THE MODEL (the
    /// strip may have pre-written it, the model may have moved the tab), persist pins if they changed, then follow the
    /// intent.</summary>
    static void Apply(in TabNavResult result)
    {
        if (SelectedTab.Peek() != result.ActiveIndex) SelectedTab.Value = result.ActiveIndex;
        TabsVersion.Value++;
        PersistPinsIfChanged();
        switch (result.Intent)
        {
            case TabNavIntent.Restore when result.Route is { } r:
                RestoreTo(r with { Tab = Tabs.ActiveId });
                break;
            case TabNavIntent.Push when result.Route is { } r:
                // A fresh tab's first route is a real navigation but NOT a direction: neutral motion.
                Commit(r, null, NavTransitionKind.Neutral);
                break;
        }
    }

    /// <summary>A tab the user picks (the strip, the tab list, a drag resting on it, Ctrl+Tab): its page shows, out from under the Compact sheet.</summary>
    static void Pick(in TabNavResult result)
    {
        Apply(result);
        LeavePanelSheet();
    }

    public static void ActivateTab(int index) => Pick(Tabs.Activate(index));
    public static void ActivateTabById(int id) => Pick(Tabs.ActivateById(id));
    public static void OpenTab(in Route route) => Apply(Tabs.Open(route));

    /// <summary>Open <paramref name="route"/> in a new tab BEHIND the active one (P6 WK: a structure that hides the strip,
    /// <c>ShellCapabilities.HiddenTabStrip</c>): the workspace grows, the page on screen stays.</summary>
    public static void OpenTabInBackground(in Route route) => Apply(Tabs.OpenInBackground(route));

    /// <summary>Ctrl+Tab (+1) / Ctrl+Shift+Tab (-1): activate the neighbouring tab, wrapping (P6 WK). False when nothing moved (one tab).</summary>
    public static bool CycleTab(int delta)
    {
        var result = Tabs.Cycle(delta);
        if (result.Intent == TabNavIntent.None) return false;
        Pick(result);
        return true;
    }
    public static void CloseTab(int index) => Apply(Tabs.Close(index));
    public static void CloseTabById(int id) => Apply(Tabs.CloseById(id));
    public static void SetTabPinned(int id, bool pinned) => Apply(Tabs.SetPinned(id, pinned));
    public static void CloseOtherTabs(int keepId) => Apply(Tabs.CloseWhere(tab => tab.Id != keepId && !tab.Pinned));
    public static void CloseAllUnpinnedTabs() => Apply(Tabs.CloseWhere(static tab => !tab.Pinned));

    public static void CloseTabsToRight(int tabId)
    {
        int index = Tabs.IndexOf(tabId);
        if (index < 0) return;
        var tabs = Tabs.Tabs;
        var rightIds = new HashSet<int>();
        for (int i = index + 1; i < tabs.Count; i++) if (!tabs[i].Pinned) rightIds.Add(tabs[i].Id);
        Apply(Tabs.CloseWhere(tab => rightIds.Contains(tab.Id)));
    }

    /// <summary>Every op that touches pins persists them; no op that does not pays for a settings write.</summary>
    static void PersistPinsIfChanged()
    {
        if (Tabs.PinnedRevision == s_savedPinnedRevision) return;
        s_savedPinnedRevision = Tabs.PinnedRevision;
        Platform.Settings.Set(Platform.Keys.WorkspacePinnedTabs, WorkspaceTabs.Encode(Tabs.PinnedSnapshot()));
    }

    /// <summary>Cold start: the pinned workspace first, then the session document on top of it. A session that names a
    /// tab id the pins no longer contain simply keeps the pinned default — fail-soft in both directions.</summary>
    static void RestoreNav()
    {
        var snapshot = WorkspaceTabs.Decode(Platform.Settings.Get(Platform.Keys.WorkspacePinnedTabs));
        var route = Tabs.RestorePinned(in snapshot);
        s_savedPinnedRevision = Tabs.PinnedRevision;

        if (Session.TryApplyNav(s_nav, out var active, out int pinnedIndex))
        {
            Tabs.TrySelectPinned(pinnedIndex);
            route = active;
        }
        route = route with { Tab = Tabs.ActiveId };
        Tabs.RestoreActiveRoute(route);   // G-258: the active tab shows the restored route, not its pinned default
        s_nav.Current = route;
        Current.Value = route;
        CanBack.Value = s_nav.CanBack;
        CanForward.Value = s_nav.CanForward;
        SelectedTab.Value = Tabs.ActiveIndex;
        TabsVersion.Value++;
        SyncOmnibar(route);

        // The taskbar's jump list attaches LATE by design, and nothing on screen depends on it — so it must not sit on
        // the launch thread ahead of the window. It is deferred through the SAME one-shot-timer-then-UI-post shape as
        // `ArmAudioWarm`, NOT onto a thread pool: the callbacks read `History.Store.Entries` and the play log, which the
        // UI thread owns, so a pool thread would race them. The COM transaction itself does not run here either way: it
        // needs an STA (a pool thread is MTA, and `EnsureSta` merely tolerates `RPC_E_CHANGED_MODE`), and it runs on the
        // jump list's dedicated STA worker (`Playback.Os.JumpListWorker`, #115). Off the boot path, on the right threads.
        ArmJumpList();
    }

    // ══ 5. THE ROOT ════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The engine's root component. Its ONE signal read is the theme epoch (<c>ThemeRoot.Wrap</c>), so it renders
    /// once for the process and again only on a theme switch (which remounts the frame); a route change never re-runs
    /// it — everything below reaches its own state through a signal or a bound prop. When stage 2 has not installed a
    /// frame it paints one empty full-bleed box, which is a running loop rather than a crash.</summary>
    sealed class RootHost : Component
    {
        public override Element Render()
        {
            RootServices();
            var input = UseContext(InputHooks.Current);
            UseSignalEffect(() => ApplyHitFloor(input));
            return RootFrame();
        }

        /// <summary>What the GUI root adds around the frame: the UI poster hand-over and the root's process-level effects.
        /// The headless shell host mounts <see cref="RootFrame"/> without these (its host owns the posters, and none of
        /// these services runs in a test process).</summary>
        void RootServices()
        {
            // The first render is the earliest point the engine's poster exists; the marshallers queued until now.
            AttachUiPoster(UsePost());
            // The notification-area icon. A SIGNAL effect, not a passive one: it runs NOW, inside the root mount on the
            // UI thread, so a start-hidden window (which never paints, and passive effects drain only in Paint) still
            // gets its icon. It re-runs on the auth fold, the culture epoch and a seam attach — reads that subscribe the
            // effect, never this render. A no-op unless Shell.Run armed the tray.
            UseSignalEffect(static () => Tray.Host.Watch());
            // The palette's filler (G-055): point at the real grader only while the session is actually ONLINE, and
            // never under `--fake` (whose Online phase is a seeded account with no network behind it — B0b). Reads
            // `Spotify.Status`, so a sign-out or a reconnect flips the filler back and forth with the session, not
            // once at boot.
            UseSignalEffect(static () =>
                Wavee.Palette.Filler = Spotify.Status.Value == Spotify.SessionPhase.Online && !Platform.Args.Fake
                    ? Spotify.Api.GradeCovers
                    : null);
            // The ambient power poll (G-086): component-hosted rather than a raw Timer, so it auto-pauses while the
            // window is parked/minimized/suspended instead of waking on a thread-pool clock nobody is watching.
            UseInterval(Platform.TickAmbientPower, Platform.AmbientPower.PollMs);
            // On-device AI lyrics: the playhead for just-in-time commits, the decision effect (track, lyrics, battery
            // saver, preferences, setup phase), and the idle unload of the NPU sessions. Signal effects, so they run on
            // the UI thread and only post work; nothing here waits.
            UseSignalEffect(AiLyrics.DriverPlayhead);
            UseSignalEffect(AiLyrics.DriverEvaluate);
        }
    }

    /// <summary>The window's content: <see cref="RootFactory"/>'s frame (<see cref="Frame"/> once <see cref="InstallUi"/>
    /// ran), or an empty box before it, inside the theme providers (view registry, option store, theme facts). Both roots
    /// (the window's and the headless host's) mount this.</summary>
    static Element RootFrame() => Theming.ThemeRoot.Wrap(RootContent);

    static Element RootContent() => RootFactory is { } factory ? factory() : new BoxEl { Grow = 1f };

    /// <summary>The window tier's touch floor (<see cref="Theming.TouchTargetPolicy"/>) for the host's hit test, re-written whenever the tier
    /// changes: both roots (the window's <see cref="RootHost"/> and the headless host's) run it in their render.</summary>
    internal static void ApplyHitFloor(InputHooks input)
        => input.SetMinHitSize?.Invoke(Theming.TouchTargetPolicy.FloorFor(Theming.ThemeHost.Facts.Value.Tiers.Window));

    // ══ 6. HISTORY.JSON — the navigation log's store (ch 16) ════════════════════════════════════════════════════════

    public static partial class History
    {
        /// <summary>The live navigation log. UI thread only; the pool task touches the snapshot array and the path
        /// string, never the live list.</summary>
        public static class Store
        {
            static readonly List<HistoryEntry> s_entries = new(MaxEntries);
            static readonly Signal<int> s_version = new(0);
            static string? s_path;
            static Timer? s_saveTimer;
            static int s_savePending;
            static int s_dirty;

            /// <summary>Debounce window. A burst of navigations (a drill down three levels) becomes one write.</summary>
            public const int SaveDebounceMs = 2000;

            /// <summary>Bumped on every mutation; the history page keys its rebuild on it.</summary>
            public static IReadSignal<int> Version => s_version;

            /// <summary>Oldest FIRST. Live view — do not mutate.</summary>
            public static IReadOnlyList<HistoryEntry> Entries => s_entries;

            public static string DefaultPath() => Path.Combine(Platform.LocalFolder, "WaveeMusic", "history.json");

            /// <summary>Point the store at a file. Injectable so a test writes to a temp path.</summary>
            public static void UsePath(string path) => s_path = path;

            public static void Load()
            {
                s_path ??= DefaultPath();
                s_entries.Clear();
                if (!File.Exists(s_path)) return;
                try
                {
                    using var file = File.OpenRead(s_path);   // streamed: no whole-file array (Platform/Bodies.cs)
                    var dtos = JsonSerializer.Deserialize(file, HistoryJson.Default.HistoryEntryDtoArray);
                    if (dtos is null) return;
                    for (int i = 0; i < dtos.Length; i++)
                    {
                        var d = dtos[i];
                        if (string.IsNullOrEmpty(d.Name)) continue;
                        s_entries.Add(new HistoryEntry(Parse(d.Name, d.Arg ?? ""),
                            new DateTime(d.TicksUtc, DateTimeKind.Utc).ToLocalTime()));
                    }
                    // No version bump: no listeners exist yet at startup.
                }
                catch (Exception ex)
                {
                    s_entries.Clear();
                    Log.Warn("nav", "history.json could not be read; this session starts with an empty log", ex);
                    return;
                }

                // ONE-TIME PURGE of the demo seed 0.2.9 wrote on a fresh install: those playlist uris address nothing,
                // so every such row is a dead destination the page would still offer. Rewriting the FILE — rather than
                // filtering at render time — means the log stops carrying them at all.
                int before = s_entries.Count;
                s_entries.RemoveAll(static e => NameOf(e.Route).StartsWith(DeadSeedPrefix, StringComparison.Ordinal));
                if (s_entries.Count != before) SaveNow();
            }

            public static void Add(in Route r)
            {
                if (r.Kind == RouteKind.NotFound) return;
                s_entries.Add(new HistoryEntry(r, DateTime.Now));
                if (s_entries.Count > MaxEntries) s_entries.RemoveAt(0);   // FIFO: evict the oldest
                s_version.Value++;
                ScheduleSave();
            }

            public static void Remove(in HistoryEntry e)
            {
                if (!s_entries.Remove(e)) return;
                s_version.Value++;
                ScheduleSave();
            }

            public static void Clear()
            {
                if (s_entries.Count == 0) return;
                s_entries.Clear();
                s_version.Value++;
                Interlocked.Exchange(ref s_savePending, 0);
                Interlocked.Exchange(ref s_dirty, 0);
                if (s_path is { } p) _ = Task.Run(() => { try { File.Delete(p); } catch (Exception) { } });
            }

            /// <summary>Issue any debounced write NOW (shutdown, a deliberate drain point).</summary>
            public static void Flush()
            {
                Interlocked.Exchange(ref s_savePending, 0);
                if (Interlocked.Exchange(ref s_dirty, 0) == 0) return;
                SaveNow();
            }

            static void ScheduleSave()
            {
                if (s_path is null) return;
                Interlocked.Exchange(ref s_savePending, 1);
                Interlocked.Exchange(ref s_dirty, 1);
                // The debounce fires on a pool thread; the save snapshots s_entries, which only the UI thread mutates, so
                // it runs THERE (this file's timer poster), never beside an Add.
                s_saveTimer ??= new Timer(static _ => s_marshal?.Invoke(OnSaveTimer), null, Timeout.Infinite, Timeout.Infinite);
                try { s_saveTimer.Change(SaveDebounceMs, Timeout.Infinite); } catch (ObjectDisposedException) { }
            }

            static void OnSaveTimer()
            {
                if (Interlocked.Exchange(ref s_savePending, 0) == 0) return;
                if (Interlocked.Exchange(ref s_dirty, 0) == 0) return;
                SaveNow();
            }

            /// <summary>Snapshot on the UI thread (the debounce posts here), write on the pool. The persisted shape is
            /// UTC TICKS, not a <c>DateTime</c>: the kind does not round-trip, and a local time written on one side of a
            /// DST boundary and read on the other moves an entry into the wrong day group.</summary>
            static void SaveNow()
            {
                if (s_path is not { } path) return;
                int count = Math.Min(s_entries.Count, MaxEntries);
                int start = s_entries.Count - count;
                var snapshot = new HistoryEntryDto[count];
                for (int i = 0; i < count; i++)
                {
                    var e = s_entries[start + i];
                    snapshot[i] = new HistoryEntryDto(NameOf(e.Route), ArgOf(e.Route), e.VisitedAt.ToUniversalTime().Ticks);
                }
                _ = Task.Run(() => WriteThenRename(path,
                    file => JsonSerializer.Serialize(file, snapshot, HistoryJson.Default.HistoryEntryDtoArray), "history"));
            }
        }
    }

    // ══ 7. SESSION.JSON — reopen where you left off ═════════════════════════════════════════════════════════════════

    /// <summary>v1 session document. Every section is ADDITIVE and optional, so an older v1 snapshot stays
    /// readable.</summary>
    public sealed class SessionDto
    {
        public int Version { get; set; } = Session.CurrentVersion;
        public SessionNavDto? Nav { get; set; }
        public SessionShellDto? Shell { get; set; }
        /// <summary>The deck to put back at launch (G-078). Absent = nothing to restore.</summary>
        public SessionDeckDto? Deck { get; set; }
    }

    /// <summary>Browser-style nav: the active route, both stacks (oldest first), and the active tab id.</summary>
    public sealed class SessionNavDto
    {
        public SessionRouteDto? Active { get; set; }
        public SessionRouteDto[]? Back { get; set; }
        public SessionRouteDto[]? Forward { get; set; }
        public int ActivePinnedIndex { get; set; } = -1;
    }

    /// <summary>Restorable shell chrome. The rail WIDTH is a durable preference; this is the session-only
    /// PRESENTATION that must reopen exactly as it was when the app closed.</summary>
    public sealed class SessionShellDto
    {
        public bool RailOpen { get; set; }
        public int RailMode { get; set; }
        /// <summary>The queue is open beside the panel (the second docked pane where the window tier docks two, TC2).</summary>
        public bool QueueBeside { get; set; }
    }

    /// <summary>The persisted deck (G-078, G-217): identities as uri TEXT and plain numbers, never a slot — slots do not
    /// survive a process. <see cref="SessionDeck"/> maps it to and from <c>Playback.RestorePoint</c> (Shell.Host.Deck.cs).</summary>
    public sealed class SessionDeckDto
    {
        public string? Track { get; set; }
        public string? Context { get; set; }
        public int CursorIndex { get; set; } = -1;
        public int PositionMs { get; set; }
        public int DurationMs { get; set; }
        public bool Shuffle { get; set; }
        /// <summary><c>Spotify.Decode.RepeatMode</c>'s ordinal.</summary>
        public int Repeat { get; set; }
        /// <summary>The queue's rows in reading order (history · now-playing · user queue · next up), capped
        /// (<see cref="SessionDeck.MaxRows"/>). ADDITIVE: a document without them restores through the context seed as
        /// before. When present, <see cref="CursorIndex"/> indexes THESE rows, not the live queue that produced them.</summary>
        public SessionQueueRowDto[]? Rows { get; set; }
        /// <summary>A DJ deck's lexicon url (AI DJ): the launch restore resolves its session from it. ADDITIVE: absent for every other
        /// context, and a reader that does not know it ignores it.</summary>
        public string? ContextUrl { get; set; }
    }

    /// <summary>One persisted queue row: the uri text plus <c>QueueEdge</c>'s three numbers — <c>QueueBucket</c>'s and
    /// <c>QueueProvider</c>'s ordinals and Spotify's 64-bit queue item id.</summary>
    public sealed class SessionQueueRowDto
    {
        public string? Uri { get; set; }
        public int Bucket { get; set; }
        public int Provider { get; set; }
        public ulong ItemId { get; set; }
    }

    /// <summary>The opaque route key + its display arg, plus the JOURNEY parent crumb. Old snapshots omit the origin
    /// fields and fail-soft to the IA trail.</summary>
    public readonly record struct SessionRouteDto(
        string Name, string? Arg,
        string? OriginLabel = null, string? OriginName = null, string? OriginArg = null);

    /// <summary>The session snapshot. UI thread for every update and for <see cref="Flush"/>; the pool task only ever
    /// touches a FROZEN dto and the path string.
    /// <para>FAIL-SOFT: a missing file is a first run. A corrupt or unreadable one is left IN PLACE and writes stay
    /// enabled, so the first successful save replaces it. A TOO-NEW version blocks writes entirely — a newer build
    /// owns the document, and a corrupt file must never be replaced by an empty one.</para></summary>
    public static class Session
    {
        public const int CurrentVersion = 1;
        /// <summary>Per stack. Deep enough to reopen a real journey, shallow enough that the document stays small.</summary>
        public const int MaxStack = 50;
        public const int SaveDebounceMs = 2000;

        static string? s_path;
        static readonly object s_gate = new();
        static SessionDto s_doc = new();
        static Timer? s_saveTimer;
        static int s_savePending, s_dirty;
        static bool s_writesBlocked;

        public static bool WritesBlocked => s_writesBlocked;

        public static string DefaultPath() => Path.Combine(Platform.LocalFolder, "WaveeMusic", "session.json");

        public static void UsePath(string path) => s_path = path;

        public static void Load()
        {
            s_path ??= DefaultPath();
            if (!File.Exists(s_path)) return;
            try
            {
                var bytes = File.ReadAllBytes(s_path);
                var dto = JsonSerializer.Deserialize(bytes, SessionJson.Default.SessionDto);
                if (dto is null) { Log.Warn("session", "session.json is unreadable; the pinned workspace stands"); return; }
                if (dto.Version > CurrentVersion)
                {
                    s_writesBlocked = true;
                    Log.Warn("session", "session.json was written by a newer build; writes are blocked this run");
                    return;
                }
                if (dto.Version < 1) return;
                lock (s_gate) s_doc = dto;
            }
            catch (Exception ex)
            {
                Log.Warn("session", "session.json could not be loaded; the pinned workspace stands", ex);
            }
        }

        /// <summary>Apply the persisted nav onto the live stacks. Returns false when there is no usable active route
        /// (the caller keeps the pinned-workspace default).</summary>
        internal static bool TryApplyNav(Nav nav, out Route active, out int pinnedIndex)
        {
            active = new Route(RouteKind.Home);
            pinnedIndex = -1;
            SessionNavDto? dtoNav;
            lock (s_gate) dtoNav = s_doc.Nav;
            if (dtoNav?.Active is not { } a || string.IsNullOrWhiteSpace(a.Name)) return false;

            nav.Back.Clear();
            nav.Forward.Clear();
            AppendCapped(dtoNav.Back, nav.Back);
            AppendCapped(dtoNav.Forward, nav.Forward);
            active = Parse(a.Name, a.Arg ?? "");
            RestoreOrigin(active, a);
            pinnedIndex = dtoNav.ActivePinnedIndex;
            return true;
        }

        static void AppendCapped(SessionRouteDto[]? src, List<Route> dest)
        {
            if (src is null || src.Length == 0) return;
            int start = src.Length > MaxStack ? src.Length - MaxStack : 0;
            for (int i = start; i < src.Length; i++)
            {
                var r = src[i];
                if (string.IsNullOrEmpty(r.Name)) continue;
                var route = Parse(r.Name, r.Arg ?? "");
                RestoreOrigin(route, r);
                dest.Add(route);
            }
        }

        static void RestoreOrigin(in Route route, in SessionRouteDto dto)
        {
            if (dto.OriginLabel is not { Length: > 0 } label || dto.OriginName is not { Length: > 0 } name) return;
            Origins.Restore(route, new NavOrigin(label, Parse(name, dto.OriginArg ?? "")));
        }

        /// <summary>Mark the nav section dirty and debounce a save. Called from every nav verb.</summary>
        internal static void CaptureNav()
        {
            if (s_writesBlocked) return;
            var nav = new SessionNavDto
            {
                Active = Dto(s_nav.Current),
                Back = Snapshot(s_nav.Back),
                Forward = Snapshot(s_nav.Forward),
                ActivePinnedIndex = Tabs.ActivePinnedIndex,
            };
            lock (s_gate) s_doc.Nav = nav;
            Interlocked.Exchange(ref s_dirty, 1);
            ScheduleSave();
        }

        /// <summary>Persist the session-only rail presentation. EQUALITY-GATED, because the shell's effect also runs
        /// once at mount after adopting the saved values.</summary>
        public static void CaptureShell(bool railOpen, int railMode, bool queueBeside = false)
        {
            if (s_writesBlocked) return;
            lock (s_gate)
            {
                if (s_doc.Shell is { } cur && cur.RailOpen == railOpen && cur.RailMode == railMode && cur.QueueBeside == queueBeside) return;
                s_doc.Shell = new SessionShellDto { RailOpen = railOpen, RailMode = railMode, QueueBeside = queueBeside };
            }
            Interlocked.Exchange(ref s_dirty, 1);
            ScheduleSave();
        }

        /// <summary>The shell section as last loaded/written — no second disk read.</summary>
        public static SessionShellDto? ShellSection { get { lock (s_gate) return s_doc.Shell; } }

        /// <summary>Persist the deck (G-078). Null CLEARS the section: an empty deck, a foreign owner's row and a signed-out
        /// account are not this device's session to restore. EQUALITY-GATED, so a snapshot that changed nothing costs no
        /// write; the document's own debounce coalesces the rest.</summary>
        public static void CaptureDeck(SessionDeckDto? deck)
        {
            if (s_writesBlocked) return;
            lock (s_gate)
            {
                if (SessionDeck.Same(s_doc.Deck, deck)) return;
                s_doc.Deck = deck;
            }
            Interlocked.Exchange(ref s_dirty, 1);
            ScheduleSave();
        }

        /// <summary>The deck section as last loaded/written — what the launch restore reads.</summary>
        public static SessionDeckDto? DeckSection { get { lock (s_gate) return s_doc.Deck; } }

        static SessionRouteDto Dto(in Route r)
        {
            var o = Origins.Peek(r);
            return o is { } x
                ? new SessionRouteDto(NameOf(r), ArgOf(r), x.Label, NameOf(x.Route), ArgOf(x.Route))
                : new SessionRouteDto(NameOf(r), ArgOf(r));
        }

        static SessionRouteDto[] Snapshot(List<Route> src)
        {
            int n = Math.Min(src.Count, MaxStack);
            int start = src.Count - n;
            var dest = new SessionRouteDto[n];
            for (int i = 0; i < n; i++) dest[i] = Dto(src[start + i]);
            return dest;
        }

        static void ScheduleSave()
        {
            if (s_path is null || s_writesBlocked) return;
            Interlocked.Exchange(ref s_savePending, 1);
            s_saveTimer ??= new Timer(static _ => OnSaveTimer(), null, Timeout.Infinite, Timeout.Infinite);
            try { s_saveTimer.Change(SaveDebounceMs, Timeout.Infinite); } catch (ObjectDisposedException) { }
        }

        static void OnSaveTimer()
        {
            if (Interlocked.Exchange(ref s_savePending, 0) == 0) return;
            if (Interlocked.Exchange(ref s_dirty, 0) == 0) return;
            SaveNow(async: true);
        }

        /// <summary>Synchronous best-effort write for shutdown. Cancels the debounce and writes on the caller's
        /// thread. A no-op when nothing is dirty or writes are blocked.</summary>
        public static void Flush()
        {
            Interlocked.Exchange(ref s_savePending, 0);
            if (Interlocked.Exchange(ref s_dirty, 0) == 0) return;
            SaveNow(async: false);
        }

        static void SaveNow(bool async)
        {
            if (s_path is not { } path || s_writesBlocked) return;
            byte[] bytes;
            lock (s_gate)
            {
                s_doc.Version = CurrentVersion;
                bytes = JsonSerializer.SerializeToUtf8Bytes(s_doc, SessionJson.Default.SessionDto);
            }
            if (async) _ = Task.Run(() => WriteThenRename(path, bytes, "session"));
            else WriteThenRename(path, bytes, "session");
        }
    }

    // ══ 8. PLAY-LOG.JSON + PLAY-RECENCY.JSON ═══════════════════════════════════════════════════════════════════════

    /// <summary>One playback start. <see cref="Context"/> is what the user pressed play ON; it is default for a bare
    /// track play, in which case a projection falls back to a Track row.</summary>
    public readonly record struct PlayEntry(EntityUri Track, EntityUri Context, long PlayedAtMs, string? ContextTitle);

    /// <summary>"Recently PLAYED" — things you listened to — as distinct from <see cref="History"/>'s "recently
    /// VISITED". A ring capped at 200, written BESIDE history.json, plus a recency sidecar.
    /// <para><b>Why the sidecar exists.</b> uri → last-played unix ms over EVERY uri a play touches: the track, the
    /// context, its album and each billed artist. That is the one "recently played" fact the library panes sort on,
    /// and it is derived HERE, at the writer, never joined at read time — a read-time join would need the entity
    /// resident and would silently answer wrong for a row nobody has fetched. MAX-MERGE: a stamp never moves
    /// backwards, so a server history older than a local play cannot demote an artist you just listened to.</para></summary>
    public static class PlayLog
    {
        /// <summary>The ring cap. 200 plays is far more than any projection needs and keeps the file a few KB.</summary>
        public const int MaxEntries = 200;

        /// <summary>Debounce. One album side is ~10 boundaries; at 2 s they become one write.</summary>
        public const int SaveDebounceMs = 2000;

        /// <summary>Hard cap on distinct recency uris. 4096 covers a few thousand artists/albums/tracks — far beyond
        /// any library pane — and keeps the sidecar a few tens of KB.</summary>
        public const int RecencyCap = 4096;

        /// <summary>Trim target once the cap is crossed: the oldest 256 stamps go in ONE pass, so a trim costs one
        /// sort per 256 NEW uris rather than one per append.</summary>
        public const int RecencyTrimTo = RecencyCap - 256;

        static readonly List<PlayEntry> s_entries = new(MaxEntries);
        static readonly Dictionary<string, long> s_recency = new(StringComparer.Ordinal);
        static readonly Signal<int> s_version = new(0);
        static string? s_path, s_recencyPath;
        static Timer? s_saveTimer;
        static int s_savePending;

        /// <summary>Bumped on every accepted append. A projection keys its rebuild on this.</summary>
        public static IReadSignal<int> Version => s_version;

        /// <summary>Newest LAST (the history convention). Live view — do not mutate.</summary>
        public static IReadOnlyList<PlayEntry> Entries => s_entries;

        /// <summary>uri → last-played unix ms.</summary>
        public static IReadOnlyDictionary<string, long> Recency => s_recency;

        public static string DefaultPath() => Path.Combine(Platform.LocalFolder, "WaveeMusic", "play-log.json");

        public static void UsePath(string path)
        {
            s_path = path;
            s_recencyPath = Path.Combine(Path.GetDirectoryName(path) ?? "", "play-recency.json");
        }

        public static void Load()
        {
            if (s_path is null) UsePath(DefaultPath());
            // The SIDECAR first, then fold the ring in: the ring is the fresher source for the last 200 plays, and
            // max-merge makes the fold idempotent either way.
            LoadRecency();
            if (s_path is { } path && File.Exists(path))
            {
                try
                {
                    using var file = File.OpenRead(path);   // streamed: no whole-file array (Platform/Bodies.cs)
                    var dtos = JsonSerializer.Deserialize(file, PlayLogJson.Default.PlayEntryDtoArray);
                    if (dtos is not null)
                        for (int i = 0; i < dtos.Length; i++)
                        {
                            var d = dtos[i];
                            if (string.IsNullOrEmpty(d.Track)) continue;   // a row with no track is unusable
                            s_entries.Add(new PlayEntry(EntityUri.Parse(d.Track),
                                string.IsNullOrEmpty(d.Context) ? default : EntityUri.Parse(d.Context), d.AtMs, d.Title));
                        }
                    TrimRing();
                }
                catch (Exception ex)
                {
                    s_entries.Clear();
                    PreserveCorrupt(path, ex);
                }
            }
            for (int i = 0; i < s_entries.Count; i++) StampAll(s_entries[i]);
        }

        /// <summary>Record one playback start. IDEMPOTENT at the boundary: a repeat of the SAME (track, context) pair
        /// within one second is the same play — a push storm at a track edge must not fill the ring.</summary>
        public static bool Append(EntityUri track, EntityUri context, long atMs = 0, string? contextTitle = null,
            EntityUri album = default, ReadOnlySpan<EntityUri> artists = default)
        {
            if (!track.IsValid) return false;
            if (atMs <= 0) atMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            if (s_entries.Count > 0)
            {
                var last = s_entries[^1];
                if (last.Track == track && last.Context == context && Math.Abs(atMs - last.PlayedAtMs) < 1000)
                    return false;
            }

            var entry = new PlayEntry(track, context, atMs, string.IsNullOrEmpty(contextTitle) ? null : contextTitle);
            s_entries.Add(entry);
            TrimRing();
            StampAll(entry);
            if (album.IsValid) Stamp(album.Text, atMs);
            for (int i = 0; i < artists.Length; i++) if (artists[i].IsValid) Stamp(artists[i].Text, atMs);
            s_version.Value++;
            ScheduleSave();
            return true;
        }

        /// <summary>The jump list's play-log half: the newest distinct CONTEXTS, newest first. Composes the SAME route
        /// key the history half does, so one <c>seen</c> set covers both.</summary>
        public static Playback.Os.JumpRow[] RecentContexts(int max)
        {
            if (max <= 0 || s_entries.Count == 0) return [];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var rows = new List<Playback.Os.JumpRow>(Math.Min(max, s_entries.Count));
            for (int i = s_entries.Count - 1; i >= 0 && rows.Count < max; i--)
            {
                var e = s_entries[i];
                var uri = e.Context.IsValid ? e.Context : e.Track;
                if (!uri.IsValid) continue;
                var route = For(uri);
                if (route.Kind == RouteKind.NotFound) continue;
                string key = NameOf(route);
                if (!seen.Add(key)) continue;
                rows.Add(new Playback.Os.JumpRow(key, e.ContextTitle ?? Dest(route).Title, (byte)uri.Kind));   // ENTITY kind, not route kind
            }
            return rows.ToArray();
        }

        /// <summary>Drop the ring AND the recency index and delete both files (a sign-out wipe, a clear-history). The
        /// two can DIVERGE — a merge can stamp uris the local ring never saw — so this checks both.</summary>
        public static void Clear()
        {
            if (s_entries.Count == 0 && s_recency.Count == 0) return;
            s_entries.Clear();
            s_recency.Clear();
            s_version.Value++;
            Interlocked.Exchange(ref s_savePending, 0);
            if (s_path is { } p) _ = Task.Run(() => { try { File.Delete(p); } catch (Exception) { } });
            if (s_recencyPath is { } rp) _ = Task.Run(() => { try { File.Delete(rp); } catch (Exception) { } });
        }

        public static void Flush()
        {
            if (Interlocked.Exchange(ref s_savePending, 0) == 0) return;
            SaveNow();
        }

        static void StampAll(in PlayEntry e)
        {
            if (e.Track.IsValid) Stamp(e.Track.Text, e.PlayedAtMs);
            if (e.Context.IsValid) Stamp(e.Context.Text, e.PlayedAtMs);
        }

        /// <summary>Stamp one uri. Returns true when the map CHANGED (a first sighting, or a NEWER play).</summary>
        static bool Stamp(string? uri, long atMs)
        {
            if (string.IsNullOrEmpty(uri) || atMs <= 0) return false;
            if (s_recency.TryGetValue(uri, out long cur) && cur >= atMs) return false;
            s_recency[uri] = atMs;
            if (s_recency.Count > RecencyCap) TrimRecency();
            return true;
        }

        static void TrimRing()
        {
            int overflow = s_entries.Count - MaxEntries;
            if (overflow > 0) s_entries.RemoveRange(0, overflow);   // FIFO — drop the oldest
        }

        static void TrimRecency()
        {
            // Oldest-first drop down to the trim target. Allocates once per trim, which is rare by construction.
            var all = new KeyValuePair<string, long>[s_recency.Count];
            int i = 0;
            foreach (var kv in s_recency) all[i++] = kv;
            Array.Sort(all, static (a, b) => a.Value.CompareTo(b.Value));
            int drop = all.Length - RecencyTrimTo;
            for (int k = 0; k < drop; k++) s_recency.Remove(all[k].Key);
        }

        static void LoadRecency()
        {
            if (s_recencyPath is not { } path || !File.Exists(path)) return;
            try
            {
                using var file = File.OpenRead(path);   // streamed: no whole-file array (Platform/Bodies.cs)
                var map = JsonSerializer.Deserialize(file, PlayLogJson.Default.DictionaryStringInt64);
                if (map is null) return;
                foreach (var kv in map) Stamp(kv.Key, kv.Value);
            }
            catch (Exception ex)
            {
                // An unreadable sidecar is moved aside and logged once; it never blocks startup, because the ring fold
                // right after this call rebuilds whatever it would have contributed.
                try { File.Move(path, path + ".corrupt", overwrite: true); } catch (Exception) { }
                Log.Warn("nav", "play-recency.json could not be read; it will be rebuilt from the play log", ex);
            }
        }

        /// <summary>play-recency.json, written pair by pair: the same <c>{"uri":ms,…}</c> object the
        /// <see cref="PlayLogJson"/> dictionary reads back, flushed to <paramref name="file"/> every 16 KB so no part of
        /// the document is ever one large buffer (Utf8JsonWriter over a stream otherwise holds it all until the end).</summary>
        public static void WriteRecency(Stream file, ReadOnlySpan<KeyValuePair<string, long>> recency)
        {
            using var writer = new Utf8JsonWriter(file);
            writer.WriteStartObject();
            foreach (KeyValuePair<string, long> pair in recency)
            {
                writer.WriteNumber(pair.Key, pair.Value);
                if (writer.BytesPending >= 16 * 1024) writer.Flush();
            }
            writer.WriteEndObject();
            writer.Flush();
        }

        static void PreserveCorrupt(string path, Exception ex)
        {
            try { File.Move(path, path + ".corrupt", overwrite: true); } catch (Exception) { }
            Log.Warn("nav", "play-log.json could not be read; the session starts with an empty log", ex);
        }

        static void ScheduleSave()
        {
            if (s_path is null) return;
            Interlocked.Exchange(ref s_savePending, 1);
            // The debounce fires on a pool thread, but the save snapshots s_entries and s_recency, which Append stamps on the
            // UI thread: copied beside a play that added a uri, the recency map outgrew its snapshot array mid-copy
            // (ArgumentException in Dictionary.CopyTo, 0.3.5 crash report). The save runs on the UI thread (this file's
            // timer poster), so no mutation can interleave with the snapshot.
            s_saveTimer ??= new Timer(static _ => s_marshal?.Invoke(OnSaveTimer), null, Timeout.Infinite, Timeout.Infinite);
            try { s_saveTimer.Change(SaveDebounceMs, Timeout.Infinite); } catch (ObjectDisposedException) { }
        }

        static void OnSaveTimer()
        {
            if (Interlocked.Exchange(ref s_savePending, 0) == 0) return;
            SaveNow();
        }

        /// <summary>Snapshot BOTH on the UI thread (the debounce posts here; Flush runs after the loop ended, when nothing
        /// mutates any more); the pool task then only touches the snapshots and the paths.
        /// Two write-then-rename moves, ONE pool task — a crash between them is healed by the load-time fold, so they
        /// need not be atomic together.</summary>
        static void SaveNow()
        {
            if (s_path is not { } path) return;
            int count = Math.Min(s_entries.Count, MaxEntries);
            int start = s_entries.Count - count;
            var ring = new PlayEntryDto[count];
            for (int i = 0; i < count; i++)
            {
                var e = s_entries[start + i];
                ring[i] = new PlayEntryDto(e.Track.Text, e.Context.IsValid ? e.Context.Text : null, e.PlayedAtMs, e.ContextTitle);
            }
            // The recency snapshot is the pairs, not a Dictionary copy: at the 4096-uri cap a copied Dictionary's entry
            // array is ~98 KB — a large-object-heap allocation on EVERY save, which is every play — and the pairs are 64 KB.
            KeyValuePair<string, long>[] recency = [.. s_recency];
            string? recencyPath = s_recencyPath;
            _ = Task.Run(() =>
            {
                // Both STREAMED into the file (Platform/Bodies.cs): play-recency.json is ~200 KB at the cap, and
                // `SerializeToUtf8Bytes` made it one fresh large-object-heap array per play.
                WriteThenRename(path, file => JsonSerializer.Serialize(file, ring, PlayLogJson.Default.PlayEntryDtoArray), "play-log");
                if (recencyPath is not null) WriteThenRename(recencyPath, file => WriteRecency(file, recency), "play-recency");
            });
        }
    }

    // ══ 10. ONE WRITE PRIMITIVE ════════════════════════════════════════════════════════════════════════════════════

    /// <summary>WRITE-THEN-RENAME, so a crash cannot leave a half-written document. Shared by all three stores; a
    /// failure is logged ONCE per document rather than per attempt, and the temp file is always cleaned up.</summary>
    static void WriteThenRename(string path, byte[] bytes, string what) => WriteThenRename(path, file => file.Write(bytes), what);

    /// <summary>The same write-then-rename with the document STREAMED into the temp file by <paramref name="write"/> —
    /// no whole-document array, so a large one never lands on the large-object heap (Platform/Bodies.cs).</summary>
    static void WriteThenRename(string path, Action<Stream> write, string what)
    {
        string tmp = path + ".tmp";
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                write(fs);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Warn("session", what + " could not be saved; the in-memory state remains available", ex);
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
        }
    }
}

// ── the three persisted documents' wire shapes ───────────────────────────────────────────────────────────────────────
//
// Namespace level, not nested inside `Shell`: a source-generated `JsonSerializerContext` cannot live inside a STATIC
// class, and the DTOs travel with their context.

/// <summary>UTC TICKS, not a <c>DateTime</c>: the kind does not round-trip, and a local time written on one side of a
/// DST boundary and read on the other moves an entry into the wrong day group.</summary>
internal readonly record struct HistoryEntryDto(string Name, string? Arg, long TicksUtc);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(HistoryEntryDto[]))]
internal sealed partial class HistoryJson : JsonSerializerContext;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Shell.SessionDto))]
internal sealed partial class SessionJson : JsonSerializerContext;

/// <summary>Short member names: the file is written at every listening session, and 200 rows of verbose keys is pure
/// waste.</summary>
internal readonly record struct PlayEntryDto(string Track, string? Context, long AtMs, string? Title = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(PlayEntryDto[]))]
[JsonSerializable(typeof(Dictionary<string, long>))]
internal sealed partial class PlayLogJson : JsonSerializerContext;
