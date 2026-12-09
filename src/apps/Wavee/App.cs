// ── App.cs ─────────────────────────────────────────────────────────────────────────────────────────────────────────
// Main, window, composition order, GC latency mode, Glyphs before FluentAppHarness.Run (ch 00 §9.5)
//
// Role: CORE
// Owner: —
// Wave: 0
// Budget: 400 lines
// Spec: plan

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime;
using System.Threading;

namespace Wavee;

public static class App
{
    static bool s_shapesRegistered;

    /// <summary>Teach the store every catalog kind's disk shape (G-007) — the "kind owners write their shapes" half
    /// of persistence. MUST run before <see cref="Store.Boot"/> (<c>Store.Register</c> throws once the store is
    /// open: the registered set generates the schema and its fingerprint) and is called unconditionally, before the
    /// <c>--fake</c> branch, so a fake session and a real one register the identical set — <c>Store.Use(null)</c>
    /// under <c>--fake</c> already makes every call here a no-op catalog with no file behind it.
    /// <para>Idempotent and safe to call more than once: <c>Entities.Switch</c> re-warms the store for a new scope
    /// without re-booting it, so nothing after startup calls this again, but a guard costs one bool and removes any
    /// question of what a second call would do.</para></summary>
    internal static void RegisterShapes()
    {
        if (s_shapesRegistered) return;
        s_shapesRegistered = true;
        Store.Register(new ShowShape());
        Store.Register(new UserShape());
        Store.Register(new EpisodeShape());
        Store.Register(new TrackShape());
        Store.Register(new AlbumShape());
        Store.Register(new ArtistShape());
        Store.Register(new ConcertShape());
        Store.Register(new PlaylistShape());
        // The five library relations whose payload is `LibraryEdge` (Liked, SavedAlbums, FollowedArtists,
        // SavedShows, Pins) — same rule as the shapes above: `Store.Warm` fires inside `Entities.Boot` below and
        // drops any page whose applier slot is still null, so this must run before it too.
        Store.RegisterLibraryEdges();
    }

    /// <summary>The one input of the engine's MATERIAL policy (<c>FluentGpu.Dsl.Materials</c>) the platform layer cannot
    /// set for itself. Two of the three — <c>AdvancedEffectsEnabled</c> (the Transparency-effects switch) and
    /// <c>EffectsAreFast</c> — are written by the Win32 backend from the OS. <c>EnergySaver</c> is not: it comes from
    /// <c>FluentGpu.WindowsApi.Power.PowerSession</c>, a pillar that sits BESIDE the PAL rather than under it, so the
    /// platform layer holds no reference to it and the COMPOSITION ROOT owns this write (stated as such in
    /// <c>Materials.EnergySaver</c>'s own doc). True ⇒ every acrylic surface resolves to its authored fallback fill and
    /// pays no blur — exactly what WinUI's AcrylicBrush does in battery-saver mode.
    /// <para>Read once at startup, then re-read on the suspend/resume edges the app already handles:
    /// <c>Playback.Os.PowerPolicy</c> holds the live <c>PowerSession.Subscribe()</c> and a handler attached here is
    /// raised alongside its own (the same shape <c>Home.Host</c> already uses for its re-arm). A plain bool store, so
    /// the OS-worker callback needs no UI hop — the value is read during recording and one frame of staleness is
    /// invisible.</para></summary>
    static void WireMaterialPolicy()
    {
        ApplyEnergySaver();
        try
        {
            FluentGpu.WindowsApi.Power.PowerSession.Suspending += ApplyEnergySaver;
            FluentGpu.WindowsApi.Power.PowerSession.Resumed += ApplyEnergySaver;
        }
        catch (Exception ex) { Log.Warn("app", "material power policy subscribe failed", ex); }
    }

    static void ApplyEnergySaver()
    {
        // An unreadable status never costs the user their materials (the same fail-open rule as Platform.ReadPlugged).
        try { FluentGpu.Dsl.Materials.EnergySaver = FluentGpu.WindowsApi.Power.PowerSession.ReadPower().EnergySaverOn; }
        catch { FluentGpu.Dsl.Materials.EnergySaver = false; }
    }

    // ── the download engine (transfer plan WP-6, §5.5, §8.4, §12.4) ───────────────────────────────────────────────────

    /// <summary>The composition root's half of the download engine: the media root (the setting's folder, else the default),
    /// the playback delegate, the stored policy, the root move's setting write; then the offline manager and the outbox on
    /// the same offline.db (offline plan §14, outbox 7.6.1). Developer mode also registers the fixture offline provider.</summary>
    static void UseTransfers()
    {
        string stored = Platform.Settings.Get(Platform.Keys.DownloadsBasePath);
        string mediaPath = stored.Length > 0 ? stored : Settings.DownloadsDefaultFolder();
        Transfers.RootMoved = static (rootId, path) =>
        {
            if (!string.Equals(rootId, Settings.DownloadsRootId, StringComparison.Ordinal)) return;
            Platform.Settings.Set(Platform.Keys.DownloadsBasePath, SameFolder(path, Settings.DownloadsDefaultFolder()) ? "" : path);
            Settings.Bump();             // the Storage caption (Settings.DownloadsFolder) reads the live path
        };
        Transfers.Use(new TransferOptions
        {
            DbFolder = Path.Combine(Platform.LocalFolder, "Offline"),
            Roots = [new TransferRoot(Settings.DownloadsRootId, mediaPath, Movable: true)],
            Playback = DownloadsDemand,
            OnCompleting = Offline.OnCompleting,   // the guarded completion: an offline asset turns Ready in the engine's own transaction (offline plan §14, M2)
        });
        Transfers.SetPolicy(SettingsVerbs.DownloadsPolicy());
        // The offline download manager (offline plan section 14, M1): once per profile, after settings and the account
        // binding. Its inventory loads from offline.db (the transfer engine's file, plan D4) without waiting for a login.
        // No provider binds until one is registered; the fixture provider (developer mode only) binds on `offline do=bind`.
        Offline.Use(new OfflineOptions { DbFolder = Path.Combine(Platform.LocalFolder, "Offline") });
        if (Platform.Developer.Enabled.Peek())
            Offline.Register(Offline.Fixture.Create(Path.Combine(Platform.LocalFolder, "Offline", Offline.Fixture.RootId)));
        // A provider bound in an earlier run binds again (locally first): what it downloaded is the inventory, the store's
        // downloads tier (Store.SetDiskPins, posted by the manager at every change) and Home's "Your downloads".
        _ = Offline.RestoreAsync(CancellationToken.None);
        if (OfflineDb.Current is { } offlineDb) Outbox.Attach(offlineDb);   // load the rows; Sending -> Uncertain (7.6.1); deliver
    }

    static bool SameFolder(string a, string b)
    {
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>The UI thread's mirror of <see cref="Playback.Buffering"/> (Shell.RootServices writes it): the engine reads
    /// it off the UI thread.</summary>
    internal static volatile bool PlaybackBuffering;
    static long s_starves = -1, s_starvedAtMs;

    /// <summary>Playback's demand on the link (transfer plan §5.5), any thread (the scheduler asks every pass): Urgent while
    /// the player buffers or a ring starved within 2 s, Streaming while the audio fetcher has ranges out, else Idle.</summary>
    internal static PlaybackDemand DownloadsDemand()
    {
        Spotify.Audio.Stream.Stats stats = Spotify.Audio.Stream.Stats.Read();
        long now = Environment.TickCount64;
        long seen = Interlocked.Exchange(ref s_starves, stats.RingStarves);
        if (seen >= 0 && stats.RingStarves > seen) Volatile.Write(ref s_starvedAtMs, now);
        if (PlaybackBuffering || (Volatile.Read(ref s_starvedAtMs) != 0 && now - Volatile.Read(ref s_starvedAtMs) < 2_000)) return PlaybackDemand.Urgent;
        return stats.Outstanding > 0 ? PlaybackDemand.Streaming : PlaybackDemand.Idle;
    }

    /// <summary>The composition between <c>Platform.Boot</c> and the window: shapes, store, entities, session, playback,
    /// modules, sidebar, the UI installs and the pages, in the ONE order both profiles share (the `boot.entities`,
    /// `boot.playback` and `boot.pages` marks fall in the same places). <see cref="BootProfile.Gui"/> is <c>Main</c>'s;
    /// <see cref="BootProfile.HeadlessFake"/> is the shell test host's (<c>Shell.Headless.Boot</c>), which skips the GUI
    /// process's own steps: the marshallers and the single-instance gate (the host owns its posters and holds no
    /// instance), the power-session subscription, the Modules idle timer, the diagnostics services, the updater and the
    /// crash uploader. Returns false only when the single-instance gate handed this launch to a running instance — the
    /// caller then leaves, having opened no store.</summary>
    public static bool BootCore(BootProfile profile)
    {
        bool gui = profile == BootProfile.Gui;
        if (gui)
        {
            Shell.InstallMarshallers();  // FIRST of the GUI boot: every seam posts to the UI thread; posts queue until the root attaches (G-013)
            // The single-instance gate (D1), BEFORE anything registers a shape, opens the store or writes a setting: the
            // 2026-09-18 corruption was exactly this ordering inverted — a second launch's own boot ran ahead of the gate
            // and could delete/recreate the running instance's cache file out from under it. A refused acquire means
            // another instance already has this launch's activation payload; leave now, having touched no store.
            if (!Shell.AcquireInstance()) return false;
        }
        RegisterShapes();                // the catalog's disk schema (G-007): before Store.Boot / Entities.Boot either way, so --fake and a real profile share one registration path
        // Fresh-install detection over the profile's disk witnesses (read-only probe), before any store opens (B5) AND before the themes install: a new
        // install's theme is the bootstrap's to store (ThemeCatalog.NewInstallId), and InstallThemes activates the stored id.
        if (!Platform.Args.Fake) Setup.BootstrapInstall();
        // The compositions, once and before any surface mounts: it resolves the stored theme id and publishes the active theme's registry, options and facts. FULLY QUALIFIED because
        // inside `namespace Wavee` the simple name `Themes` is the namespace `Wavee.Themes` (the theme packages), not the class.
        // A Developer-only theme (none today) resolves to Classic with Developer mode off, the stored id kept for when it is on again.
        // A `--screenshot` run's `--theme <id>` selects that theme for the run (a review capture in a --fake profile): Developer mode on and the id stored in the run's settings, which --fake keeps in memory. Ignored without --screenshot, so the
        // owner's launches never see it.
        string[] argv = Environment.GetCommandLineArgs();
        int themeAt = Array.IndexOf(argv, "--theme");
        // A `--fake --frame-bench` run takes it too (the bench's theme, e.g. the nav-gc scenario on Zune), and a `--fake --stage-demo` probe (the
        // full-screen stage on real hardware in a given theme): --fake keeps the setting in memory.
        bool fakeBench = Array.IndexOf(argv, "--fake") >= 0
            && Array.Exists(argv, static a => a == "--frame-bench" || a == "--stage-demo" || a.StartsWith("--frame-bench=", StringComparison.Ordinal));
        // Any other `--fake` demo takes it as well (a recorder rehearsal, Record-Feature.ps1 -Fake): its settings live in memory, so the
        // theme is the run's from its first frame and never switched at run time.
        bool fakeDemo = Array.IndexOf(argv, "--fake") >= 0;
        if (themeAt >= 0 && themeAt + 1 < argv.Length && (Array.IndexOf(argv, "--screenshot") >= 0 || fakeBench || fakeDemo))
        {
            Wavee.Theming.ThemeHost.SelectForRun(argv[themeAt + 1]);
        }
        InstallThemes();
        if (!Platform.Args.Fake)
        {
            StoreFiles.Reap(Platform.LocalFolder, Store.FileName);   // stale schemas, the legacy library.db set, .dead-* leftovers — after the gate, before the open
            Store.Use(Path.Combine(Platform.LocalFolder, Store.FileName));   // the persistent graph (G-007), one file per schema fingerprint; --fake stays memory-only
            // The persisted metadata-cache ceiling, applied at boot (until now only a Storage combo change set it); 0 disables the budget leg.
            Store.Policy = Store.Policy with { ByteBudget = Math.Max(0L, Platform.Settings.Get(Platform.Keys.MetadataCacheBudgetBytes)) };
            // Settings › Storage's metadata line, with its "kept offline" figure (offline plan §5.4).
            Settings.MetadataStats = Store.MetadataCensus;
            // The downloads tier of the sweep (Store.SetDiskPins) is the offline manager's to post: UseTransfers composes it,
            // and it posts its downloaded set at its first publish and again, with a higher generation, at every change.
            // The saved audio keys (G-123): records the path and the setting and opens NOTHING — the file opens off-thread at the AP welcome or on the first lookup. --fake stays detached.
            Spotify.Audio.KeyStore.Use(Spotify.Audio.KeyStore.DefaultPath(), OperatingSystem.IsWindows() ? new DpapiProtector() : new NoOpProtector(),
                static () => Platform.Settings.Get(Platform.Keys.AudioKeyCacheEnabled));
            // "On this PC" (ZC2): the persisted (track, quality) → file id map loads off-thread; the row fact reads the cache index and the key store above. Indicator only (NQ4).
            Playback.OnThisPc.Use(Playback.AudioFileMap.PathUnder(Platform.LocalFolder));
            // The music folders (#240): the local index loads off-thread beside audiofiles.tsv, then each folder is caught up and watched. No folder: nothing runs.
            LocalLibrary.Use(Platform.LocalFolder);
            if (gui) UseTransfers();     // the download engine (transfer plan WP-6): the lock, offline.db, the scheduler thread; then the offline manager and the outbox on its file
        }
        Settings.ClearMetadataCache = Store.DropCatalog;   // Settings ▸ Storage ▸ Clear metadata cache — dead until now (never assigned); no-ops under --fake (store never opened)
        Settings.LicenseKeyCount = Spotify.Audio.KeyStore.Count;   // Settings ▸ Storage ▸ Saved license keys: the count sub and the Clear button (G-123, G-272); both answer null / no-op while detached (--fake)
        Settings.ClearLicenseKeys = Spotify.Audio.KeyStore.Clear;
        // The boot scope held nothing and the store found the account's newest filled scope (offline plan §5.3 step 3): switch to it as a
        // welcome's switch does (the restored deck and the music folders follow), and remember it so the next launch boots there directly.
        Store.AdoptScope = static key =>
        {
            Entities.Switch(key);
            Playback.Rebind();
            LocalLibrary.Rebind();
            Spotify.RememberScope(Platform.Settings, in key);
        };
        Entities.Boot(Platform.Scope);   // table set for the last scope, Store thread, Fetch
        Log.Event(WaveeLogLevel.Info, "app", "boot.entities", "", null, Log.SinceStartMs);
        StartupTimeline.Mark("entities");
        if (Platform.Args.Fake) Playback.OnThisPc.UseFake(Entities.FakeOnThisPc);   // --fake: a stable spread of "on this PC" rows (ZC2's fact has no cache to read)
        if (Platform.Args.Fake) Playback.UseFakeAutoplay(Entities.FakeAutoplay);   // --fake: autoplay answers from the demo catalogue (#215 verification)
        if (Platform.Args.Fake) Playback.Dj.UseFake(Entities.FakeLexicon);         // --fake: the lexicon session provider answers the demo DJ list (AI DJ)
        if (Platform.Args.Fake) Entities.SeedFake(Platform.Clock.SeedEpoch);   // --fake: the offline seed (ch 31), after the tables exist and before any page reads them
        Spotify.Boot();                  // session static, signals created once; login later
        // The connectivity host (offline plan section 4): the session's provider link, the OS hint and the wake, before any request
        // can report. The poster is read at each call (the headless host assigns its own per mount); the headless host is inert
        // (Online until the inspector stages a state). `forced` is the stored Offline mode (offline plan §10.8; never under --fake).
        bool credentialStored = !Platform.Args.Fake && Platform.HasStoredCredential();
        Connectivity.Install(static a => Playback.ToUi(a), Spotify.Link(credentialStored), live: gui,
            forced: !Platform.Args.Fake && Platform.Settings.Get(Platform.Keys.OfflineMode));
        Spotify.Api.Boot();              // Fetch.Register(Transport): the planner's provider (G-003)
#if WAVEE_PLAYPLAY_LOCAL
        if (!Platform.Args.Fake) PlayPlayHost.Install();   // D3: the junctioned private package's one entry — the key deriver, the native body decryptor, the runtime host, the diagnostics source
#endif
        // A monotonic clock that never freezes (decision D22): the audio thread, the Connect snapshot and the SMTC throttles
        // stamp with it off the UI thread, and it keeps running while the window is idle, minimized or tray-hidden. Same QPC
        // domain as FrameTime, so render sites convert explicitly.
        Playback.FrameNowMs = static () => (long)(System.Diagnostics.Stopwatch.GetTimestamp() * (1000.0 / System.Diagnostics.Stopwatch.Frequency));
        // The outputs the picker offers: the OS's active render endpoints, each named by its device (never Windows' raw endpoint name),
        // iconed by what it is and with its hands-free twin hidden (Playback.AudioDeviceNaming).
        Playback.Audio.EnumerateEndpoints = static () => Playback.Audio.Outputs(FluentGpu.Windows.Wasapi.WasapiPcm.EnumerateEndpoints());
        Playback.Boot();                 // state, host loop, audio pump, os bridges
        Playback.InstallCardSeam();      // Controls.NowPlaying: every media surface's equalizer pill and pause-on-own-card (#160)
        // #48 Mix: the transition editor's Hear it plays through the preview engine, looped until Stop; the engine's state lights the button.
        MixHearIt.Install((s, f, t, r, raw) => Playback.MixPreview.Start(s, f, t, r, raw, loop: true), () => Playback.MixPreview.Stop(),
            () => Playback.MixPreview.State.Value != Playback.MixPreview.Phase.Idle);
        if (gui) WireMaterialPolicy();   // Materials.EnergySaver ← PowerSession: AFTER Playback.Boot, which holds the live PowerSession.Subscribe()
        if (Platform.Args.Fake) Playback.Audio.UseSilentEndpoint();              // --fake never opens a device
        if (Platform.Args.Fake) Playback.Audio.UseFake(Entities.FakeOutputs());  // --fake: a stable outputs roster and a format echo for the device picker (audit B5b)
        Modules.Boot(startIdleTimer: gui);   // the headless host sweeps nothing: its idle timer would outlive a test
        Video.Install();                 // the video host: resolver tiers (chained after the module tier), demotion, engine log sink, attachments, placement preference (B7)
        Video.LinkedVideoMirror.ApplyFakeClip();           // G-220: the roster's ONE subscriber — attachments mirrored onto Track.LinkedVideo/LocalVideo; after Install, which loads the roster
        Sidebar.Boot();                  // design, pane state, the layout document and pins; before its action seams and the UI (B6)
        HomeBoardStore.Boot();           // the pinned Home's per-account document (home.acct-<hash>.json); after Sidebar.Boot: its folder and pins
        Sidebar.InstallActionSeams();    // Actions.Services.IsPinned / SetPinned (J1)
        HomePinVerbs.InstallActionSeams();   // Actions.Services.IsHomePinned / SetHomePinned (pinned Home)
        Spotify.Books.Install();         // the audiobook-hours allowance's chapter-start PutConsumption (podcast pages data)
        Spotify.Library.Install();       // library writes + sync on Online + the pin bridge; after Sidebar.Boot, before the pane mounts (B2)
        Log.Event(WaveeLogLevel.Info, "app", "boot.playback", "", null, Log.SinceStartMs);
        StartupTimeline.Mark("playback");
        Shell.InstallUi();               // RootFactory + the Wave-4 pages; must precede Run (I1)
        Shell.InstallLinkSeams();        // every rich-text anchor through the link door (Controls.RouteForUri / LinkOpener)
        FrameModel.UnknownRouteSink = static key => Log.Warn("nav", "route.unknown: " + key);   // the frame decides when (first sighting), the host says it
        Modules.InstallUi();             // the module: page, ModuleOpen/LocalPath, PlayLinkRouter.Modules/Match (WP-6.T)
        Queue.InstallUi();               // rail/stage queue bodies, the queue verbs and Shell.OnPlayContext; after Actions.Registry.Build (WP-5.Q)
        Track.InstallActions();          // the track row verbs; AFTER Queue.InstallUi, whose Play/PlayNext/AddToQueue registrations win (WP-4.5)
        // EAGER, deliberately — this was made lazy and then REVERTED (2026-09-15). `Shell.PageFor` still carries the
        // install-on-miss seam (Shell.cs §1.3) as a safety net, and the ordering guard in `BootOrderingTests` is worth
        // keeping either way, but these three calls stay here.
        //
        // WHY: these installers do TWO jobs. They register page factories — which really is deferrable — and they also
        // install CROSS-CUTTING SEAMS that nothing navigational triggers. Deferring them silently disabled three
        // working features until the user happened to visit an unrelated page: "View credits" on a track row (needs
        // Album's group), the omnibar's suggestion source (Home's), and the whole-window drop-a-file-to-play target
        // (Playlist's). They fail closed rather than throwing, which makes it WORSE, not better — a feature that is
        // quietly absent reports as nothing at all.
        //
        // The measured prize was `boot.pages` ≈ 78 ms out of a 1,464 ms first frame (~5%), and the dominant cost is
        // the 735 ms the ENGINE spends between window creation and first present. Three silently-dead features is not
        // a trade worth 5%. If this is revisited: split the installers so the seams stay eager and only the factory
        // registration defers — do not defer a whole group again.
        Home.InstallPages();             // home, search, browse, recents + the omnibar's suggestion source (WP-5.P)
        Album.InstallPages();            // album, prerelease, show + the track row's "View credits" seam (WP-5.M)
        Playlist.InstallPages();         // playlist, liked, library + the window's file-drop play target (WP-5.O)
        Artist.InstallPages();           // artist + discography + concerts (hub, schedule, detail), ConcertHost (WP-5.N)
        Settings.InstallScreens();       // the Settings page, What's new, the report dialog and the setup wizard (WP-6.R)
        Diagnostics.InstallPages();      // the diagnostics pages and the screens' diagnostics seams (WP-6.S)
        Downloads.InstallPages();        // the downloads page (transfer plan WP-8)
        if (gui) Diagnostics.InstallServices();   // run marker, frame watch, network cost host, the GUI probe arms (WP-6.S)
        Log.Event(WaveeLogLevel.Info, "app", "boot.pages", "", null, Log.SinceStartMs);
        StartupTimeline.Mark("pages");
        if (gui)
        {
            Shell.StartUpdater();        // AFTER Diagnostics.InstallServices: the updater reads Update.Host.IsMetered at start (WP-6.R)
            RateNudge.Boot(Platform.Settings);   // AFTER StartUpdater (UpdatedFrom / PreviousRunVersion are known) and Crash.Host.BeginGuiRun, BEFORE the shell mounts; the headless inspect boot resets it itself
            Crash.Uploader.Install(Playback.ToUi);   // the outbox drains on connectivity edges; after the updater, same UI poster as Platform.Network (crash-diagnostics plan B.5)
            Usage.Install(Playback.ToUi);            // the anonymous daily count (docs/guide/usage-count.md): never in --fake, --inspect or a dev build; waits for the policy to be accepted
        }
        if (!Platform.Args.Fake)         // --fake stays providerless; its tracks answer from the word-synced fixture instead
            Lyrics.Boot(Lyrics.ResolveRequest, Spotify.Api.GetTextAsync, Spotify.SpclientBaseUrl);   // G-008: compose the lyrics stack once
        else Lyrics.Store.Fixture = Lyrics.Fixtures.For;
        if (Platform.Args.Fake) Spotify.BootFake();                        // --fake: the session presents Online over the seeded account, no network (G-065)
        // Resume the stored credential at launch (G-002); its posts wait for the root's poster. Not while Offline mode (or a diag
        // force) holds the run off the network: the provider link's unpark logs in when the state allows it.
        else if (credentialStored && !Connectivity.HoldsLogin) Spotify.Login();
        return true;
    }

    /// <summary>The seams that need the REAL overlay service, input hooks and UI poster, filled once from inside the overlay
    /// host (the 0.2.9 <c>ActionServicesOverlayBinder</c>); the overlay lane (<c>Shell.Overlays()</c>) calls this from its mount
    /// effect, where those values first exist. A confirm-required bound action refuses to run without them. The returned
    /// action unbinds the two that must not outlive the host. Everything else is idempotent (<c>??=</c>): the first host wins.</summary>
    public static Action? BindOverlayServices(FluentGpu.Controls.IOverlayService overlay, FluentGpu.Hooks.InputHooks hooks, Action<Action> post)
    {
        var s = Actions.Services;
        s.CanConfirm = static () => true;
        s.Confirm = request => Controls.Confirm(overlay, FluentGpu.Localization.Loc.Get(request.TitleLocKey),
            FluentGpu.Localization.Loc.Get(request.BodyLocKey), FluentGpu.Localization.Loc.Get(request.PrimaryLocKey), request.OnConfirm);
        s.Clipboard ??= text => hooks.Clipboard?.SetText(text);
        s.OpenExternal ??= url => hooks.OpenUri?.Invoke(url);
        s.Post ??= post;
        Shell.OnPlayLink ??= PlayLinkRouter.Direct;
        Track.DrawerOverlay = overlay;
        Shell.OnReportRequested ??= arg => Shell.ReportDialogOpener?.Invoke(overlay, arg);
        return () =>
        {
            s.CanConfirm = null;
            s.Confirm = null;
        };
    }

    /// <summary>The ids of the themes this app ships, in picker order (what the `--inspect` server's `mount theme=` accepts).</summary>
    public static readonly string[] ShippedThemeIds = [Wavee.Themes.Classic.ClassicTheme.Id, Wavee.Themes.Zune.ZuneTheme.Id, Wavee.Themes.WinUi.WinUiTheme.Id];

    /// <summary>Installs the shipped compositions and activates the stored one (<c>theme.id</c>): the boot's one call, and what
    /// the `--inspect` server repeats to switch theme between mounts (Screens/Diagnostics.Inspect.Kit.cs). App.cs is where
    /// WVTH001 lets core name the theme packages.</summary>
    public static void InstallThemes()
        => Wavee.Theming.ThemeHost.Install(Wavee.Themes.Classic.ClassicTheme.Create(), Wavee.Themes.Zune.ZuneTheme.Create(),
            Wavee.Themes.WinUi.WinUiTheme.Create());

    /// <summary>The manifests of the shipped compositions, in picker order (the theme picker still check reads their previews).</summary>
    static IReadOnlyList<Wavee.Theming.ThemeManifest> ShippedManifests()
        => [Wavee.Themes.Classic.ClassicTheme.Create().Manifest, Wavee.Themes.Zune.ZuneTheme.Create().Manifest, Wavee.Themes.WinUi.WinUiTheme.Create().Manifest];

    [STAThread]
    static int Main(string[] args)
    {
        StartupTimeline.Mark("main");
        // The Release build's explanation-clip check (Screens/SettingsExplain.cs, Wavee.csproj WaveeCheckExplainerClips): reads a table and a
        // folder, boots nothing.
        if (SettingsExplain.TryRunCheck(args, out int clipCode)) return clipCode;
        // The Release build's theme picker still check (Theming/Composition/ThemePreviews.cs, Wavee.csproj WaveeCheckThemePreviews): reads the
        // shipped manifests and a folder, boots nothing.
        if (Wavee.Theming.ThemePreviews.TryRunCheck(args, ShippedManifests, out int previewCode)) return previewCode;
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency; // P16a, once
        Glyphs.Register();               // wavee-icons.otf PUA + bundled SegoeFluentIcons.ttf, BEFORE the harness runs, or every Fluent-Icons glyph is tofu on Win10 (ch 00 §9.5)
        // The crash handler's whole life is here, before ANYTHING else — it never opens settings, the store or the
        // app log (crash-diagnostics-implementation.md §B.1, §I: "Child arm").
        if (Crash.Handler.TryRun(args, out int handlerCode)) return handlerCode;
        // `--fake` / `--inspect` read the fake catalog, which a Release build and every package leave out (Entities/FakeCatalog.cs): say so
        // and exit, before a demo boots over files that are not there.
        if (FakeCatalog.TryRefuse(args, out int fakeCode)) return fakeCode;
        // `--inspect` (docs/guide/agent-inspect.md): the agent server boots its own headless shell on a SCRATCH profile, so it
        // runs here, before `Platform.Boot` would open the user's profile, and never reaches the single-instance gate.
        if (Diagnostics.Probe.TryRunInspect(args, out int inspectCode)) return inspectCode;
        Platform.ProfileRoot = Diagnostics.Probe.ProfileArg(args);   // "" = the default profile folder; read by LocalFolder (headless plan §3.6)
        bool bootThrew = false;
        try
        {
            Platform.Boot(Environment.GetCommandLineArgs());   // log, credentials, settings, update policy (shell); parses --fake; migrates the zoom mode at settings load (ch 00 §9.5)
        }
        catch (Exception bootEx)
        {
            // Boot() failing is itself a boot-time crash (crash-diagnostics-implementation.md §B.8): no log, no
            // settings and possibly no console either yet, so stderr is the one channel guaranteed to still work.
            bootThrew = true;
            try { Console.Error.WriteLine(bootEx); } catch { }
        }
        if (!bootThrew)
        {
            Log.Event(WaveeLogLevel.Info, "app", "boot.platform", "", null, Log.SinceStartMs);
            StartupTimeline.Mark("platform");
            if (Diagnostics.Probe.TryRun(args, out int code))          // --headless (headless plan §3.2): no window, no Shell; installs its own marshallers
            {
                Platform.Shutdown();
                return code;
            }
        }

        // Recovery mode (§B.8): `--recovery`, Boot() throwing, or a boot-time crash loop (the logs\crash\bootfailures file, left by
        // the PREVIOUS launch's Crash.Host.BeginGuiRun — this launch's own BeginGuiRun has not run yet). Every
        // Platform access here is guarded: when Boot threw, neither settings nor the log folder are guaranteed.
        bool recoverySwitch = false;
        try { recoverySwitch = Platform.Args.Recovery; } catch { }
        string logFolder;
        try { logFolder = Platform.LogFolder; }
        catch { logFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Wavee", "logs"); }
        // `--fg frame-trace` without a path writes beside the app log (FrameTrace.cs): the folder the owner already sends.
        FluentGpu.Hosting.FrameTrace.DefaultDirectory = logFolder;
        int bootFailures = Crash.Host.BootFailures(logFolder);   // a file in the crash folder: readable even when Boot() threw
        if (recoverySwitch || bootThrew || Crash.RecoveryPolicy.Enter(false, bootFailures, false))
        {
            var reason = recoverySwitch ? Recovery.Reason.Switch : bootThrew ? Recovery.Reason.BootFailed : Recovery.Reason.BootLoop;
            Crash.BundleInfo? latest = null;
            try { var bundles = Crash.Host.Bundles(); latest = bundles.Count > 0 ? bundles[0] : null; } catch { }
            var outcome = Recovery.Run(reason, bootFailures, latest, logFolder);
            if (outcome == Recovery.Outcome.Quit)
            {
                try { Platform.Shutdown(); } catch { }
                return 0;
            }
            if (bootThrew)
            {
                // "Start Wavee" after a failed Boot(): the user may just have freed the disk or fixed the folder — try the
                // boot ONCE more instead of running headfirst into the same fault. A second failure ends the process with
                // a non-zero code (the handler is not up yet, so there is nothing to catch it either way).
                try { Platform.Boot(Environment.GetCommandLineArgs()); bootThrew = false; }
                catch (Exception bootEx)
                {
                    try { Console.Error.WriteLine(bootEx); } catch { }
                    return 1;
                }
                Log.Event(WaveeLogLevel.Info, "app", "boot.platform", "after recovery", null, Log.SinceStartMs);
            }
        }

        if (!BootCore(BootProfile.Gui)) { Platform.Shutdown(); return 0; }
        Shell.Run();                     // window + engine loop; never returns until exit
        // The loop is gone — no more beats reach the crash handler from here on, and the exit tail below can run for
        // up to 10 minutes (Update.Host.ApplyOnExit); without this the watchdog would eventually read that as a hang.
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.LoopReturned);
        Crash.Host.NoteExiting();
        Platform.UiThreadId = null;      // the loop and its SettingsChanged subscribers are gone: the exit tail writes settings from Main

        // The exit tail (G-012), after the loop and while the log is still alive: layout write, telemetry batch, audio,
        // video, the graph store, the stream caches, then the platform (whose log sink flushes last).
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Library);
        RateNudge.Flush();               // a session that ends mid-track still counts its listening; settings are still open here
        Spotify.Library.Shutdown();      // its watches and settle timers, and the pin store's hook, before the sidebar's layout write
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Sidebar);
        Sidebar.Shutdown();
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Telemetry);
        Spotify.Telemetry.Shutdown();
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Audio);
        Playback.Audio.Shutdown();
        Outbox.Shutdown();               // cancel the outbox's run in flight; before offline.db closes
        Offline.Shutdown();              // the offline manager: admission closed, its work cancelled (after the audio host released its sources, before the engine closes offline.db)
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Transfers);
        Transfers.Shutdown();            // the download engine: workers stopped, the last batch written, offline.db checkpointed and closed, the lock released (2 s)
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.AudioKeys);
        Spotify.Audio.KeyStore.Shutdown();   // after the pump stopped asking: drain the queued key writes, checkpoint, close
        Playback.OnThisPc.Shutdown();        // the (track, quality) → file id map's last debounced save
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Video);
        Playback.Video.Shutdown();
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Modules);
        Modules.Shutdown();              // the module processes and their channels, after playback stopped reading them
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Store);
        Store.Shutdown();
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.DiskCache);
        (Spotify.Audio.DiskCache.Shared as IDisposable)?.Dispose();
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Fetcher);
        Spotify.Audio.Fetcher.Shared.Dispose();
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.UpdateApply);
        Update.Host.ApplyOnExit();       // a staged update applies on the way out (the policy is Notify.ShutdownUpdatePolicy's), then the timers stop
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.UpdateStop);
        Update.Host.Shutdown();
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Diagnostics);
        Connectivity.Shutdown();         // the OS connectivity subscription, the wake handler and the fold tick
        Diagnostics.Shutdown();          // the last frame/memory lines, the clean run marker, the cost subscriptions
        Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Platform);
        Platform.Shutdown();             // the log's file sink writes on a pool thread: without this the exit tail never reaches wavee-yyyyMMdd.log
        return 0;
    }
}

/// <summary>The startup phases on the QPC clock, in ms since the OS created the process (PERF r3 UI). The <c>boot.*</c> log lines
/// carry Environment.TickCount64 (15.6 ms steps); these marks are exact, so a startup A/B can compare phases, not just totals.
/// One line, <c>boot.timeline</c>, is logged once the window is revealed and the first route restored; <c>--startup-bench</c> and
/// <c>--frame-bench</c> write the same phases into their summaries. Marks come from Main's thread and then the UI thread, in
/// sequence; the first mark anchors the process creation time (GetProcessTimes through <c>Process.StartTime</c>).</summary>
public static class StartupTimeline
{
    const int Capacity = 24;
    static readonly string[] s_names = new string[Capacity];
    static readonly long[] s_qpc = new long[Capacity];
    static int s_count;
    static long s_startQpc;

    /// <summary>Record phase <paramref name="name"/> now (ignored past the capacity, and for a name already marked).</summary>
    public static void Mark(string name) => MarkAt(name, System.Diagnostics.Stopwatch.GetTimestamp());

    /// <summary>Record phase <paramref name="name"/> at a QPC stamp taken elsewhere (the device's first present).</summary>
    public static void MarkAt(string name, long qpc)
    {
        if (s_startQpc == 0) s_startQpc = Anchor(System.Diagnostics.Stopwatch.GetTimestamp());
        int n = Volatile.Read(ref s_count);
        for (int i = 0; i < n; i++) if (s_names[i] == name) return;
        int at = Interlocked.Increment(ref s_count) - 1;
        if (at >= Capacity) return;
        s_qpc[at] = qpc;
        Volatile.Write(ref s_names[at], name);
    }

    static long Anchor(long nowQpc)
    {
        try
        {
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            double ms = (DateTime.Now - self.StartTime).TotalMilliseconds;
            return ms is >= 0 and < 24.0 * 3600 * 1000 ? nowQpc - (long)(ms * System.Diagnostics.Stopwatch.Frequency / 1000.0) : nowQpc;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception) { return nowQpc; }
    }

    /// <summary>The phases marked so far, in mark order: (name, ms since process creation).</summary>
    public static IReadOnlyList<KeyValuePair<string, double>> Phases()
    {
        int n = Math.Min(Volatile.Read(ref s_count), Capacity);
        var list = new List<KeyValuePair<string, double>>(n);
        for (int i = 0; i < n; i++)
            if (Volatile.Read(ref s_names[i]) is { } name)
                list.Add(new(name, (s_qpc[i] - s_startQpc) * 1000.0 / System.Diagnostics.Stopwatch.Frequency));
        return list;
    }

    /// <summary>"main=12.3 platform=… revealed=…" (ms since process creation, one decimal).</summary>
    public static string Line()
    {
        var sb = new System.Text.StringBuilder(256);
        foreach (var kv in Phases())
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(kv.Key).Append('=').Append(kv.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }
}
