// ── Screens/Diagnostics.Probe.FrameBench.cs ────────────────────────────────────────────────────────────────────────
// the `--frame-bench` GUI arm: real paced frames through wall-clock scenarios, every frame on the engine's FrameLedger
//
// Role: SHELL
// Owner: S
//
// Offline (no account, no network):
//   Wavee.exe --fake --profile <scratch dir> --frame-bench[=a,b] [--bench-sec 10] [--bench-warmup-sec 2] --probe-out <dir>
// Real data (the profile's own account, CDN images and audio, real lyrics; takes over that account's playback):
//   Wavee.exe --profile <bench profile> --frame-bench --bench-real [--bench-uris k=uri,...] [--bench-label cold|warm] [--bench-queue] --probe-out <dir>
// Real data is never implied: without `--fake` the arm refuses unless `--bench-real` is on the line, and `--bench-real` refuses
// unless `--profile` is too (it plays on that profile's account and sets that profile's settings, restored at the end).
//
// The loop is FluentApp's own (RunFrame, TickDetachedHosts, WaitRequestWithDetached → WaitForWork → NoteLoopWait), with the
// wait's timeout capped only so a scenario's next action and its window end land on time — vsync, the latency waitable and
// the compositor tick pace every frame exactly as in a normal run. Each scenario: set up, a warm-up window, then a measured
// window (FrameLedger.Mark → Snapshot). The snapshots are kept until the run ends, then every window is read at ONE cycle rate
// (the run's effective rate, Δ process cycles / Δ GetProcessTimes over the whole run) — so windows and runs compare on one
// scale — and written as `<scenario>-{ui,render,gpu,memory,audio}.csv` + a binary `<scenario>.fgl`, with the summary
// (Diagnostics.FrameBench.cs, pure) in `frame-bench-summary.json` and the stdout table. Pass-granular GPU timing is opt-in
// (`--bench-gpu-passes`: it adds timestamp queries at every pass boundary) and then measures its own cost (gpu-pass-overhead).
// The window is placed by PlaceProbeWindow (Diagnostics.Probe.MemSoak.cs): off every monitor, or `--probe-monitor N|secondary`; never topmost.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using FluentGpu.Foundation;
using FluentGpu.Hosting;
using FluentGpu.Pal;
using FluentGpu.Pal.Windows;
using FluentGpu.Rhi;
using FluentGpu.Rhi.D3D12;
using FluentGpu.Scroll.Runtime;

namespace Wavee;

public static partial class Diagnostics
{
    public static partial class Probe
    {
        static FrameBenchOptions s_frameBench;

        /// <summary>A scenario's action clock: the step runs when the loop reaches <see cref="Next"/> (seconds since the scenario
        /// began, warm-up included) and returns when it wants to run again.</summary>
        sealed class Driver(Func<double, double> step)
        {
            public double Next;
            public readonly long T0 = Stopwatch.GetTimestamp();
            public double Now => (Stopwatch.GetTimestamp() - T0) / (double)Stopwatch.Frequency;
            public void Run() { if (Now >= Next) Next = step(Now); }
        }

        /// <summary>A scenario's outcome before the run's rate is known: a skip, a measured window (its snapshot), or an off/on A/B.</summary>
        sealed record Pending(string Name, string? Skipped = null, LedgerSnapshot? Snap = null, string? Note = null,
            List<KeyValuePair<string, double>>? Extra = null, OverheadArm Off = default, OverheadArm On = default, bool AB = false);

        static bool TryFrameBench(AppHost host, IPlatformWindow window, IGpuDevice device)
        {
            var o = s_frameBench;
            if (!o.Enabled) return false;
            ApplyInlineArg();
            if (window is not Win32Window w || device is not D3D12Device d3d) { Say("[frame-bench] unavailable: requires Win32Window + D3D12Device"); return true; }
            s_benchDevice = d3d;
            bool fake = Platform.Args.Fake;
            if (FrameBenchOptions.RealRefusal(fake, o.Real, Platform.ProfileRoot) is { } refusal) { Say("[frame-bench] refusing: " + refusal); return true; }
            foreach (string bad in FrameBenchOptions.UnknownNames(Platform.Args.Argv))
                Say("[frame-bench] unknown scenario '" + bad + "' (known: " + string.Join(",", FrameBenchScenarios.All) + ")");
            if (o.Scenarios.Length == 0) { Say("[frame-bench] no scenario selected"); return true; }

            // The window was placed by PlaceProbeWindow (off every monitor, or --probe-monitor N|secondary): never topmost, never focused.
            if (!PumpUntil(host, w, static () => NavigationFrameWatch.NavigationId > 0, 20)) { Say("[frame-bench] the shell never activated a route"); return true; }
            bool real = !fake;
            int quality = Platform.Settings.Get(Platform.Keys.PlaybackQuality);
            bool aiLyrics = Platform.Settings.Get(Platform.Keys.AiLyricsEnabled);
            if (real)
            {
                Say("[frame-bench] REAL data (profile " + Platform.ProfileRoot + "): waiting for its session to come online");
                if (!PumpUntil(host, w, static () => Spotify.Current.IsOnline, 60)) { Say("[frame-bench] the session never came online (is the profile signed in?)"); return true; }
                // A --profile run's settings live in the profile, not the owner's: set what the owner actually runs with (restored below).
                Platform.Settings.Set(Platform.Keys.PlaybackQuality, Platform.Network.QualityMax);   // lossless (FLAC)
                Prefs.AiLyrics.Set(Platform.Keys.AiLyricsEnabled, true);
            }
            var targets = real ? RealTargets(o) : FrameBenchTargets.Fake;
            Say("[frame-bench] " + (real ? "real" : "fake") + " targets: tracks=" + targets.Tracks.Length + " albums=" + targets.Albums.Length
                + " playlists=" + targets.Playlists.Length + " artists=" + targets.Artists.Length + " big=" + (targets.Big ?? "-"));

            bool passTiming = host.GpuPassTimingEnabled;
            host.GpuPassTimingEnabled = o.GpuPasses;
            // `--bench-gpu-work` (with --bench-gpu-passes): the pipeline-statistics work census — PS invocations per composite phase in
            // the GPU CSV and <scenario>-items.tsv (which item shades what). Off for timing runs: the queries cost GPU time of their own.
            bool gpuWork = o.GpuPasses && Array.IndexOf(Platform.Args.Argv, "--bench-gpu-work") >= 0;
            d3d.GpuWorkCensusEnabled = gpuWork;
            d3d.CompositeItemCensusEvery = gpuWork ? 30 : 0;
            FrameLedger.Enable();
            FrameLedger.Attach(host);
            var runMark = FrameLedger.Mark();
            var stage = (Picture: Prefs.Stage.Picture(), Panel: Prefs.Stage.Panel());
            var pending = new List<Pending>(o.Scenarios.Length);
            string dir = OutDir();
            try
            {
                Directory.CreateDirectory(dir);
                (string? word, string? line) = NeedsLyrics(o) ? PickLyricsTracks(host, w, o, targets) : (null, null);
                string? play = word ?? (targets.Tracks.Length > 0 ? targets.Tracks[0] : null);
                Say("[frame-bench] playing track=" + (play ?? "-") + " word-synced=" + (word ?? "-") + " line-synced=" + (line ?? "-"));
                foreach (string name in o.Scenarios)
                {
                    if (w.IsClosed) break;
                    Say("[frame-bench] " + name + " ...");
                    var p = RunScenario(name, host, w, o, targets, play, word, line);
                    pending.Add(p);
                    Say("[frame-bench] " + name + (p.Skipped is { } why ? " skipped: " + why : " done") + (p.Note is { } n ? " (" + n + ")" : ""));
                }
            }
            finally
            {
                // Leave the account and the app as the run found them: nothing playing, no stage, no rail, the profile's settings back.
                Playback.Stop();
                if (Shell.Ui.ImmersiveLyrics.Peek()) Stage.Close(null, "bench");
                Shell.Ui.RailOpen.Value = false;
                Prefs.Stage.SetPicture(stage.Picture);
                Prefs.Stage.SetPanel(stage.Panel, video: false);
                if (real)
                {
                    Platform.Settings.Set(Platform.Keys.PlaybackQuality, quality);
                    Prefs.AiLyrics.Set(Platform.Keys.AiLyricsEnabled, aiLyrics);
                }
                Pump(host, w, 1.0, null);
                host.GpuPassTimingEnabled = passTiming;
                d3d.CompositeItemCensusEvery = 0;
                d3d.GpuWorkCensusEnabled = false;
            }

            // ONE rate for the whole run (see the file header), then every window is read, written and summarized at it.
            var whole = FrameLedger.Snapshot(runMark);
            FrameLedger.Disable();
            double rate = FrameLedger.RateBetween(whole.Memory, 1000);
            if (!double.IsFinite(rate)) rate = whole.CyclesPerMs;
            var results = new List<FrameBenchScenarioSummary>(pending.Count);
            foreach (var p in pending)
            {
                if (p.Skipped is { } why) { results.Add(new FrameBenchScenarioSummary(p.Name, why, [])); continue; }
                if (p.AB) { results.Add(FrameBenchMath.Overhead(p.Name, p.Off, p.On, rate, Environment.ProcessorCount, p.Note)); continue; }
                var snap = p.Snap!.WithRate(rate);
                try
                {
                    snap.WriteCsv(dir, p.Name);
                    snap.WriteFile(Path.Combine(dir, p.Name + ".fgl"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn("probe", "[frame-bench] could not write " + p.Name + "'s ledger", ex);
                }
                results.Add(FrameBenchMath.Summarize(p.Name, snap, p.Note, p.Extra));
            }

            var size = w.ClientSizePx;
            string json = FrameBenchMath.Json(VersionLabel(), o.Label, real, Environment.ProcessorCount, w.CurrentRefreshHz(),
                ((int)size.Width).ToString(CultureInfo.InvariantCulture) + "x" + ((int)size.Height).ToString(CultureInfo.InvariantCulture),
                o.MeasureSec, o.WarmupSec, rate, DateTime.UtcNow, results, o.GpuPasses,
                new FrameBenchLook(Wavee.Theming.ThemeInspection.ActiveId, FluentGpu.Dsl.Tok.Theme == FluentGpu.Dsl.ThemeKind.Light ? "light" : "dark",
                    w.Scale, Prefs.Lyrics.BlurStrength(), Prefs.Stage.Picture() + "+" + Prefs.Stage.Panel()), StartupTimeline.Phases());
            WriteArtifact(dir, "frame-bench-summary.json", json);
            var report = new StringBuilder(4096).AppendLine()
                .AppendLine("=== WAVEE FRAME BENCH (" + (real ? "real data" : "--fake") + (o.Label.Length > 0 ? ", " + o.Label : "") + ") ===")
                .AppendLine("version=" + VersionLabel() + "  processors=" + Environment.ProcessorCount + "  panel=" + w.CurrentRefreshHz() + "Hz  window="
                    + (int)size.Width + "x" + (int)size.Height + "  theme=" + Wavee.Theming.ThemeInspection.ActiveId + "  blur=" + Prefs.Lyrics.BlurStrength() + "  measure=" + o.MeasureSec + "s warmup=" + o.WarmupSec + "s  gpuPasses=" + (o.GpuPasses ? "on" : "off")
                    + "  cyclesPerMs=" + rate.ToString("0", CultureInfo.InvariantCulture))
                .AppendLine("output=" + Path.GetFullPath(dir))
                .AppendLine("startup (ms since process creation): " + StartupTimeline.Line()).AppendLine()
                .Append(FrameBenchMath.Table(results)).ToString();
            WriteArtifact(dir, "frame-bench-summary.txt", report);
            Say(report);
            try { Console.Out.WriteLine(report); } catch (IOException) { }
            return true;
        }

        static bool NeedsLyrics(FrameBenchOptions o)
            => Array.IndexOf(o.Scenarios, FrameBenchScenarios.Lyrics) >= 0 || Array.IndexOf(o.Scenarios, FrameBenchScenarios.LyricsLine) >= 0
            || Array.IndexOf(o.Scenarios, FrameBenchScenarios.StageLyrics) >= 0
            || Array.IndexOf(o.Scenarios, FrameBenchScenarios.ArtistLyrics) >= 0;

        static FrameBenchTargets RealTargets(FrameBenchOptions o)
        {
            string root = Path.Combine(Platform.LocalFolder, "WaveeMusic");
            static string? Read(string p) { try { return File.Exists(p) ? File.ReadAllText(p) : null; } catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; } }
            return FrameBenchTargets.FromProfileText(Read(Path.Combine(root, "play-recency.json")), Read(Path.Combine(root, "history.json")), o.Uris);
        }

        /// <summary>Ask the lyrics store for the candidates (the explicit `lyrics` / `lyrics-line` uris first, then recent tracks)
        /// WITHOUT playing them, and take the first word-synced and the first line-synced document.</summary>
        static (string? Word, string? Line) PickLyricsTracks(AppHost host, Win32Window w, FrameBenchOptions o, FrameBenchTargets t)
        {
            var cands = new List<string>();
            if (o.Uris.TryGetValue("lyrics", out var lw)) cands.Add(lw);
            if (o.Uris.TryGetValue("lyrics-line", out var ll)) cands.Add(ll);
            foreach (string u in t.Tracks) if (cands.Count < 10 && !cands.Contains(u)) cands.Add(u);
            static string Id(string uri) => uri[(uri.LastIndexOf(':') + 1)..];
            foreach (string u in cands) Lyrics.Store.Ensure(Id(u));
            PumpUntil(host, w, () => cands.TrueForAll(u => Lyrics.Store.Answered(Id(u))), 10);
            string? word = null, line = null;
            foreach (string u in cands)
            {
                var d = Lyrics.Store.Doc(Id(u));
                if (d is null || d.Lines.Count < 3) continue;
                if (word is null && d.Sync == Lyrics.SyncKind.Syllable) word = u;
                else if (line is null && d.Sync == Lyrics.SyncKind.Line) line = u;
            }
            return (word, line);
        }

        /// <summary>stage-cinema: how long the bench waits after the stage publishes its chrome hidden before it measures the idle stage. In the
        /// first seconds after the hide two host-timer turns (about 2.3 and 4.3 s after it) re-record the root slice with no component or bind work,
        /// and the first presents once (2026-11-11, three runs; its owner is not named yet, see the stage-sweep report); with the window 5 s after
        /// the hide both land before it and the idle stage measures 0 presents.</summary>
        const double StageCinemaHiddenSettleSec = 5.0;

        static Pending RunScenario(string name, AppHost host, Win32Window w, FrameBenchOptions o, FrameBenchTargets t,
            string? play, string? word, string? line)
        {
            var home = new Shell.Route(Shell.RouteKind.Home);
            void Settle(double s) => Pump(host, w, s, null);
            // `--bench-queue`: every scenario's base keeps the rail open on the queue (the owner's daily layout: the queue panel docked
            // beside every page), so its re-renders are part of what each scenario measures. Without it the base closes the rail.
            bool queueRail = Array.IndexOf(Platform.Args.Argv, "--bench-queue") >= 0;
            void Base(bool playing, string? track = null)
            {
                if (Shell.Ui.ImmersiveLyrics.Peek()) Stage.Close(null, "bench");
                if (queueRail) Shell.Ui.Mode.Value = Shell.RailMode.Queue;
                Shell.Ui.RailOpen.Value = queueRail;
                Nav(home);
                track ??= play;
                if (!playing) { Playback.Stop(); Settle(1.0); return; }
                if (track is null) return;
                var snap = Playback.Snap();
                if (!snap.HasCurrent || !snap.IsPlaying || snap.CurrentId.Text != track) Playback.PlayContext(track);
                PumpUntil(host, w, static () => Playback.Snap().IsPlaying, 20);
                Settle(0.5);
            }
            Pending Skip(string why) => new(name, why);
            Pending Measure(Driver? d, string? note = null, ScrollState? scroll = null, List<KeyValuePair<string, double>>? extra = null)
                => MeasureWindow(name, host, w, o, d, note, scroll, extra);

            switch (name)
            {
                case FrameBenchScenarios.Idle:
                {
                    Base(playing: false);
                    // Idle means quiet: let image loads, model loads and the post-navigation settle finish (≤ 20 s) before the window.
                    double settled = SettleQuiet(host, w, 20);
                    return Measure(null, "settled after " + settled.ToString("0.0", CultureInfo.InvariantCulture) + " s", extra: [new("settleSec", settled)]);
                }
                case FrameBenchScenarios.IdlePlaying:
                    if (play is null) return Skip("no track to play");
                    Base(playing: true);
                    return Measure(null, "track=" + play);
                case FrameBenchScenarios.HomeScroll:
                {
                    Base(playing: play is not null);
                    var s = new ScrollState(depthViewports: 8);
                    if (!s.WaitReady(host, w, 20)) return Skip("no scrollable page on Home after 20 s (" + s.Describe(host) + ")");
                    return Measure(s.Driver(host), "viewport=" + s.Key, s);
                }
                case FrameBenchScenarios.NavBurst:
                {
                    Base(playing: play is not null);
                    var hops = new List<Shell.Route>();
                    for (int i = 0; i < 6; i++)
                    {
                        if (i < t.Albums.Length) hops.Add(Shell.For(EntityUri.Parse(t.Albums[i]), "Bench album"));
                        if (i < t.Artists.Length) hops.Add(Shell.For(EntityUri.Parse(t.Artists[i]), "Bench artist"));
                        if (i < t.Playlists.Length) hops.Add(Shell.For(EntityUri.Parse(t.Playlists[i]), "Bench playlist"));
                    }
                    if (hops.Count == 0) return Skip("no entities to visit");
                    int k = 0;
                    return Measure(new Driver(now => { Nav(++k % 4 == 0 ? home : hops[k % hops.Count]); return now + 0.7; }), "hops over " + hops.Count + " entities");
                }
                case FrameBenchScenarios.MotionFlow:
                {
                    // The owner's 2026-10-25 recording, as a loop (lane MOTION, audit PERF r3): page entrances with the queue rail
                    // docked, then a theme transaction to Zune and back. One step every 1.1 s, each marked in the frame trace.
                    if (t.Playlists.Length < 3 || t.Artists.Length < 3) return Skip("needs 3 playlists and 3 artists");
                    Base(playing: play is not null);
                    // The owner plays a CONTEXT, so the docked queue holds dozens of rows (their census: ~106 row surfaces): play the
                    // first playlist (pl0: 50 tracks under --fake) and let the queue fill before the window.
                    Playback.PlayContext(t.Playlists[0]);
                    PumpUntil(host, w, static () => Playback.Snap().IsPlaying, 20);
                    Settle(1.0);
                    string start = Wavee.Theming.ThemeInspection.ActiveId;
                    string other = start == "zune" ? "classic" : "zune";
                    Shell.Route Pl(int i) => Shell.For(EntityUri.Parse(t.Playlists[i]), "Bench playlist");
                    Shell.Route Ar(int i) => Shell.For(EntityUri.Parse(t.Artists[i]), "Bench artist");
                    var settings = new Shell.Route(Shell.RouteKind.Settings);
                    (string Name, Action Act)[] steps =
                    [
                        ("pl0", () => Nav(Pl(0))), ("ar0", () => Nav(Ar(0))), ("pl1", () => Nav(Pl(1))), ("ar1", () => Nav(Ar(1))),
                        ("settings", () => Nav(settings)), ("theme:" + other, () => _ = Wavee.Theming.ThemeHost.Switch(other)),
                        ("pl2", () => Nav(Pl(2))), ("ar2", () => Nav(Ar(2))), ("pl0", () => Nav(Pl(0))),
                        ("settings", () => Nav(settings)), ("theme:" + start, () => _ = Wavee.Theming.ThemeHost.Switch(start)), ("home", () => Nav(home)),
                    ];
                    // Real data lands after a navigation: the owner's log has ~5 fetch answers per navigation, each a table publication
                    // (Entities.Publish) while the page's entrance runs. Each step is followed by four track-table publications at
                    // +0.1375 s intervals — the publication alone (no row changes), which is what every component reading the track
                    // table tracked re-renders on.
                    int k = 0, phase = 0;
                    return Measure(new Driver(now =>
                    {
                        if (phase == 0)
                        {
                            var (stepName, act) = steps[k++ % steps.Length];
                            FluentGpu.Hosting.FrameTrace.Mark("step", stepName);
                            act();
                        }
                        else if (phase <= 4)
                        {
                            Entities.Current.Tracks.MarkDirty();
                            Entities.Publish();
                        }
                        phase = (phase + 1) % 8;
                        return now + 0.1375;
                    }), "steps=" + steps.Length + " start=" + start + " publications=4/step");
                }
                case FrameBenchScenarios.PlaylistOpen:
                {
                    if (t.Playlists.Length == 0) return Skip("no playlist");
                    Base(playing: play is not null);
                    var pl = Shell.For(EntityUri.Parse(t.Playlists[0]), "Bench playlist");
                    bool open = false;
                    return Measure(new Driver(now => { open = !open; Nav(open ? pl : home); return now + (open ? 1.2 : 0.6); }), "playlist=" + t.Playlists[0]);
                }
                case FrameBenchScenarios.PlaylistScroll:
                {
                    Base(playing: play is not null);
                    string big = t.Big ?? (t.Playlists.Length > 0 ? t.Playlists[0] : "liked");
                    // Wait for the route to actually change before looking for its list: right after the call, the page just left is
                    // still the one on screen.
                    long nav0 = NavigationFrameWatch.NavigationId;
                    Nav(big == "liked" ? new Shell.Route(Shell.RouteKind.Liked) : Shell.For(EntityUri.Parse(big), "Bench list"));
                    PumpUntil(host, w, () => NavigationFrameWatch.NavigationId != nav0, 10);
                    Settle(1.0);
                    var s = new ScrollState(depthViewports: 30);
                    if (!s.WaitReady(host, w, 30)) return Skip("list " + big + " never became scrollable in 30 s (" + s.Describe(host) + ")");
                    return Measure(s.Driver(host), "list=" + big + " viewport=" + s.Key, s);
                }
                case FrameBenchScenarios.Lyrics:
                case FrameBenchScenarios.LyricsLine:
                {
                    string? track = name == FrameBenchScenarios.Lyrics ? word : line;
                    if (track is null) return Skip(name == FrameBenchScenarios.Lyrics ? "no word-synced lyrics among the candidates" : "no line-synced lyrics among the candidates");
                    Base(playing: true, track);
                    Shell.Ui.Mode.Value = Shell.RailMode.Lyrics;
                    Shell.Ui.RailOpen.Value = true;
                    Settle(1.0);
                    var r = Measure(null, "track=" + track);
                    Shell.Ui.RailOpen.Value = false;
                    return r;
                }
                case FrameBenchScenarios.RailCanvas:
                case FrameBenchScenarios.RailCover:
                {
                    // The now-playing panel in the Canvas player style with a canvas playing (the edge-to-edge canvas over the panel): the
                    // real video through the compositor, which the headless inspector does not have. A shot of it lands in the output
                    // folder (`rail-canvas.png`; the video itself is a hole in the captured frame), and the canvas player's state in the note.
                    // `rail-cover` is the same panel, track and window in the Cover style: the panel's ground to compare the canvas's with.
                    if (!Platform.Args.Fake || Entities.FakeCanvasTracks.Length == 0) return Skip("needs --fake (the seeded canvases)");
                    bool canvas = name == FrameBenchScenarios.RailCanvas;
                    int saved = Rail.PlayerPrefs.Style();
                    Rail.PlayerPrefs.SetStyle(canvas ? Rail.PlayerCatalog.Canvas : Rail.PlayerCatalog.Cover, "bench");
                    string canvasTrack = "spotify:track:tr" + Entities.FakeCanvasTracks[0].ToString(CultureInfo.InvariantCulture);
                    Base(playing: true, canvasTrack);
                    Shell.Ui.Mode.Value = Shell.RailMode.NowPlaying;
                    Shell.Ui.RailOpen.Value = true;
                    Settle(4.0);
                    if (s_benchDevice is { } shotDevice) PlayDemoShot(host, w, shotDevice, Path.Combine(OutDir(), name + ".png"));
                    var r = Measure(null, "track=" + canvasTrack + " rail=now-playing style=" + (canvas ? "canvas" : "cover") + " player=" + CanvasVideo.PlayerState()
                        + " natural=" + CanvasVideo.PlayerNatural().Width.ToString(CultureInfo.InvariantCulture) + "x" + CanvasVideo.PlayerNatural().Height.ToString(CultureInfo.InvariantCulture)
                        + " running=" + CanvasVideo.Running);
                    Shell.Ui.RailOpen.Value = false;
                    Rail.PlayerPrefs.SetStyle(saved, "bench");
                    return r;
                }
                case FrameBenchScenarios.ArtistLyrics:
                {
                    // An artist page under the lyrics rail with a word-synced track playing: the owner's "listening while browsing an
                    // artist" state (the hero, the top tracks and the rail's lines all on screen while the words step).
                    if (t.Artists.Length == 0) return Skip("no artist");
                    string? track = word ?? line ?? play;
                    if (track is null) return Skip("no track to play");
                    Base(playing: true, track);
                    long nav0 = NavigationFrameWatch.NavigationId;
                    Nav(Shell.For(EntityUri.Parse(t.Artists[0]), "Bench artist"));
                    PumpUntil(host, w, () => NavigationFrameWatch.NavigationId != nav0, 10);
                    Shell.Ui.Mode.Value = Shell.RailMode.Lyrics;
                    Shell.Ui.RailOpen.Value = true;
                    Settle(2.0);
                    var r = Measure(null, "artist=" + t.Artists[0] + " track=" + track + " rail=lyrics");
                    Shell.Ui.RailOpen.Value = false;
                    return r;
                }
                case FrameBenchScenarios.PlaylistPlaying:
                case FrameBenchScenarios.PlaylistLyrics:
                case FrameBenchScenarios.PlaylistMinimized:
                {
                    // A track playing, the first bench playlist's page on screen: the playing row's equalizer (where the list holds
                    // the track) and the seek bar move.
                    if (t.Playlists.Length == 0) return Skip("no playlist");
                    if (play is null) return Skip("no track to play");
                    string pl = t.Playlists[0];
                    Base(playing: true);
                    long nav0 = NavigationFrameWatch.NavigationId;
                    Nav(Shell.For(EntityUri.Parse(pl), "Bench playlist"));
                    PumpUntil(host, w, () => NavigationFrameWatch.NavigationId != nav0, 10);
                    bool rail = name != FrameBenchScenarios.PlaylistPlaying;
                    bool minimized = name == FrameBenchScenarios.PlaylistMinimized;
                    if (rail) { Shell.Ui.Mode.Value = Shell.RailMode.Lyrics; Shell.Ui.RailOpen.Value = true; }
                    Settle(1.5);
                    // Minimized for the whole window (the warmup lets the park edge and its flush pass): nothing can present, so every
                    // UI wake and render turn the window measures is work for pixels nobody sees.
                    if (minimized) ShowWindow(w.Handle.Value, 6 /*SW_MINIMIZE*/);
                    var r = Measure(null, "playlist=" + pl + (rail ? " rail=lyrics" : "") + (minimized ? " minimized" : ""));
                    if (minimized)
                    {
                        if (!host.IsParked) r = r with { Note = r.Note + " NOT PARKED" };   // the window measured nothing hidden
                        ShowWindow(w.Handle.Value, 9 /*SW_RESTORE*/);
                        Settle(1.0);
                    }
                    if (rail) Shell.Ui.RailOpen.Value = false;
                    return r;
                }
                case FrameBenchScenarios.StageLyrics:
                case FrameBenchScenarios.StageVisualizer:
                {
                    if (play is null) return Skip("no track to play");
                    string[] av = Platform.Args.Argv;
                    // `--bench-play <uri>` plays that track instead of the picked one, and `--bench-canvas off` turns Show Canvas off: the
                    // A/B of a Spotify Canvas looping behind the stage (a fake canvas track, e.g. tr3, with the setting on vs off; --fake
                    // keeps the setting in memory).
                    int pAt = Array.IndexOf(av, "--bench-play"), cAt = Array.IndexOf(av, "--bench-canvas");
                    string? forced = pAt >= 0 && pAt + 1 < av.Length ? av[pAt + 1] : null;
                    if (cAt >= 0 && cAt + 1 < av.Length) CanvasVideo.SetEnabled(av[cAt + 1] != "off");
                    Base(playing: true, forced ?? (name == FrameBenchScenarios.StageLyrics ? word ?? line ?? play : play));
                    // `--bench-blur N` (0-100) and `--bench-layout card|large` (the visualizer alone, or the cover beside the lyrics: A/B of the
                    // lyrics' depth blur; --fake keeps both in memory).
                    int bAt = Array.IndexOf(av, "--bench-blur"), lAt = Array.IndexOf(av, "--bench-layout");
                    if (bAt >= 0 && bAt + 1 < av.Length && int.TryParse(av[bAt + 1], out int benchBlur)) Prefs.Lyrics.SetBlurStrength(benchBlur);
                    bool cover = lAt >= 0 && lAt + 1 < av.Length ? av[lAt + 1] == "large" : name == FrameBenchScenarios.StageLyrics;
                    Prefs.Stage.SetPicture(cover ? Stage.PictureKind.Cover : Stage.PictureKind.Visualizer);
                    Prefs.Stage.SetPanel(cover ? Stage.PaneKind.Lyrics : Stage.PaneKind.None, video: false);
                    Stage.Open(null, "bench");
                    Settle(1.5);
                    var r = Measure(null);
                    Stage.Close(null, "bench");
                    return r;
                }
                case FrameBenchScenarios.TrackChange:
                {
                    string? ctx = t.Albums.Length > 0 ? t.Albums[0] : t.Playlists.Length > 0 ? t.Playlists[0] : null;
                    if (ctx is null) return Skip("no album or playlist to play through");
                    Base(playing: false);
                    Playback.PlayContext(ctx);
                    PumpUntil(host, w, static () => Playback.Snap().IsPlaying, 20);
                    int changes = 0, step = 0;
                    string last = Playback.Snap().CurrentId.Text;
                    // Alternate a skip (Next) with a natural roll into the next track (seek 3.5 s before the end: the gapless join).
                    var d = new Driver(now =>
                    {
                        var s = Playback.Snap();
                        if (s.CurrentId.Text != last) { changes++; last = s.CurrentId.Text; }
                        if (++step % 2 == 1) Playback.Next("bench");
                        else if (s.DurationMs > 8000) Playback.SeekTo(s.DurationMs - 3500);
                        return now + 4.0;
                    });
                    var r = Measure(d, "context=" + ctx);
                    return r with { Note = r.Note + " trackChanges>=" + changes };
                }
                case FrameBenchScenarios.ContextSwitch:
                {
                    // The play click: the queue rail open on the queue, a playlist page on screen, and every 2 s a row click there plays a NEW
                    // context (two contexts alternate, so every click replaces the whole queue: new item ids, the panel's rows remount, the bar's
                    // face changes). What one click costs the UI thread is the window's slow turns.
                    // The rows play as a row click on a page plays them (Playback.PlayRows: the context's rows, from one of them), so no context
                    // resolve is needed (the fake wire refuses one). 48 rows per context: the owner's 2026-11-07 census had 48 queue rows.
                    string? a = t.Playlists.Length > 0 ? t.Playlists[0] : null;
                    string? b = t.Albums.Length > 0 ? t.Albums[0] : t.Playlists.Length > 1 ? t.Playlists[1] : null;
                    if (a is null || b is null) return Skip("needs a playlist and an album (or two playlists)");
                    EntityRef[] Rows(int first)
                    {
                        var rows = new List<EntityRef>(48);
                        for (int i = 0; i < 48; i++)
                            if (EntityId.TryParse(("spotify:track:tr" + (first + i).ToString(CultureInfo.InvariantCulture)).AsSpan(), out EntityId id) && Entities.Ref(id) is { IsNone: false } r)
                                rows.Add(r);
                        return rows.ToArray();
                    }
                    EntityRef[] rowsA = Rows(0), rowsB = Rows(60);
                    if (rowsA.Length == 0 || rowsB.Length == 0) return Skip("no track rows to play (tr0.., tr60..)");
                    EntityId ctxA = EntityId.Parse(a.AsSpan()), ctxB = EntityId.Parse(b.AsSpan());
                    Base(playing: false);
                    Shell.Ui.Mode.Value = Shell.RailMode.Queue;
                    Shell.Ui.RailOpen.Value = true;
                    long nav0 = NavigationFrameWatch.NavigationId;
                    Nav(Shell.For(EntityUri.Parse(a), "Bench playlist"));
                    PumpUntil(host, w, () => NavigationFrameWatch.NavigationId != nav0, 10);
                    Settle(1.5);
                    // A click waits for the last one to LAND (the context resolves on an api thread; a click before it lands supersedes it and
                    // nothing would ever re-render), then holds 1.5 s of the landed state before the next.
                    int clicks = 0;
                    EntityId? pending = null;
                    double landedAt = 0;
                    var d = new Driver(now =>
                    {
                        if (pending is not null)
                        {
                            if (Playback.ContextUri.Peek() != pending.Value || !Playback.Snap().IsPlaying) return now + 0.05;
                            pending = null;
                            landedAt = now;
                        }
                        if (now - landedAt < 1.5) return landedAt + 1.5;
                        bool first = clicks++ % 2 == 0;
                        pending = first ? ctxA : ctxB;
                        Playback.PlayRows(first ? rowsA : rowsB, 0, first ? ctxA : ctxB, 0);
                        return now + 0.05;
                    });
                    var r = Measure(d, "contexts=" + a + "," + b + " rail=queue");
                    Shell.Ui.RailOpen.Value = queueRail;
                    return r with { Note = r.Note + " clicks=" + clicks };
                }
                case FrameBenchScenarios.WhatsNewMotion:
                {
                    // A motion highlight playing on the What's new page (needs `--whatsnew <notes folder>` with one: ImageEl.Animate), then the
                    // page scrolled to its end so the card leaves the screen 20 s into the measured window: the engine's `[image.anim]` lines
                    // say how many frames showed on time and late while it played, and that it paused when the card left.
                    if (Platform.Args.WhatsNewPreview is null) return Skip("needs --fake --whatsnew <notes folder>");
                    Base(playing: false);
                    long nav0 = NavigationFrameWatch.NavigationId;
                    Nav(new Shell.Route(Shell.RouteKind.WhatsNew));
                    PumpUntil(host, w, () => NavigationFrameWatch.NavigationId != nav0, 10);
                    Settle(2.0);
                    var s = new ScrollState(depthViewports: 50);
                    if (!s.WaitReady(host, w, 20)) return Skip("the What's new page never became scrollable (" + s.Describe(host) + ")");
                    double awayAt = o.WarmupSec + 20;
                    bool away = false;
                    return Measure(new Driver(now =>
                    {
                        if (away || now < awayAt) return now + 0.25;
                        away = true;
                        FluentGpu.Hosting.FrameTrace.Mark("step", "scroll-away");
                        s.ScrollToEnd(host);
                        return now + 60;
                    }), "scroll away at " + awayAt.ToString("0", CultureInfo.InvariantCulture) + " s, viewport=" + s.Key, s);
                }
                case FrameBenchScenarios.Video:
                    if (Platform.Args.FakeVideo is null) return Skip("needs --fake --fake-video <path>");
                    Base(playing: true, "spotify:track:tr0");
                    Shell.Ui.Mode.Value = Shell.RailMode.Video;
                    Shell.Ui.RailOpen.Value = true;
                    Settle(2.0);
                    {
                        var r = Measure(null, "clip=" + Path.GetFileName(Platform.Args.FakeVideo));
                        Shell.Ui.RailOpen.Value = false;
                        return r;
                    }
                case FrameBenchScenarios.StageTheatre:
                case FrameBenchScenarios.StageCinema:
                {
                    // The full screen on the music video: a panel opening beside it and closing again every 1.5 s (the reservation's spring, the
                    // presenter following it, the panel coming and going), or the video alone at rest with the controls hidden (the window
                    // sits off every monitor: no pointer over it).
                    if (Platform.Args.FakeVideo is null) return Skip("needs --fake --fake-video <path>");
                    Base(playing: true, "spotify:track:tr0");
                    // the video docked in the main window (what the stage stages), the fake clip as its source
                    Video.State.FoldAvailability(true);
                    Video.State.OpenAt(Video.SurfacePlacement.Docked);
                    Settle(3.0);
                    var videoPanel = Prefs.Stage.VideoPanel();
                    Prefs.Stage.SetPanel(Stage.PaneKind.None, video: true);
                    // the window stays where the bench put it (off every monitor): the stage must not take a monitor over to go full screen
                    bool keptWindowed = ImmersiveService.Shared.KeepWindowed;
                    ImmersiveService.Shared.KeepWindowed = true;
                    Stage.Open(null, "bench");
                    Settle(2.0);
                    // `--bench-stage-audio`: an audio-only track plays while the video stays the wanted picture (a local track, which `--fake-video`
                    // does not light), so the bench measures the cover in its place
                    bool audioFace = Array.IndexOf(Platform.Args.Argv, "--bench-stage-audio") >= 0;
                    if (audioFace)
                    {
                        Playback.PlayContext("wavee:local:track:0");
                        PumpUntil(host, w, static () => Playback.Snap().IsPlaying, 20);
                        Settle(2.0);
                    }
                    Pending r;
                    if (!audioFace && !Stage.Picture.ShownPeek()) r = Skip("the stage did not open on the video (none offered)");
                    else if (name == FrameBenchScenarios.StageTheatre)
                    {
                        bool on = false;
                        int toggles = 0;
                        r = Measure(new Driver(now => { on = !on; toggles++; Prefs.Stage.SetPanel(on ? Stage.PaneKind.Queue : Stage.PaneKind.None, video: !audioFace); return now + 1.5; }), "picture=stage toggle=1.5s" + (audioFace ? " face=" + Stage.Picture.NowPeek() : ""));
                        r = r with { Note = r.Note + " toggles=" + toggles };
                    }
                    else
                    {
                        // the chrome idles out 3 s after the stage's holds let go (a load holds it): wait for the stage to publish it hidden, then
                        // name what it published at the window's start and end (the stage's own signal, what its views read: not the idle machine,
                        // whose last value only moves on its own tick)
                        Settle(1.0);
                        PumpUntil(host, w, static () => !Stage.Picture.ChromePeek(), 15);
                        Settle(StageCinemaHiddenSettleSec);   // the hide's own aftermath lands before the window (see the constant)
                        string atStart = Stage.Picture.ChromePeek() ? "shown" : "hidden";
                        r = Measure(null, "picture=stage");
                        string atEnd = Stage.Picture.ChromePeek() ? "shown" : "hidden";
                        r = r with { Note = r.Note + " chrome=" + (atStart == atEnd ? atStart : atStart + "->" + atEnd) };
                    }
                    Stage.Close(null, "bench");
                    Settle(1.0);
                    ImmersiveService.Shared.KeepWindowed = keptWindowed;
                    Prefs.Stage.SetPanel(videoPanel, video: true);
                    Video.State.TurnOff();
                    return r;
                }
                case FrameBenchScenarios.StageExit:
                {
                    // The full-screen stage (its lyrics mode) opened and closed every 2 s over Home with a track playing, with the window really going
                    // full screen and back: what the exit costs (the window restore, the page the stage uncovers laid out at the restored size).
                    Base(playing: true, play);
                    bool keptWindowed = ImmersiveService.Shared.KeepWindowed;
                    ImmersiveService.Shared.KeepWindowed = false;
                    bool open = false;
                    int exits = 0;
                    void Flip()
                    {
                        open = !open;
                        if (open) Stage.Open(null, "bench");
                        else { Stage.Close(null, "bench"); exits++; }
                    }
                    // `--bench-shots`: every presented frame of one entry and one exit, as PNGs (the exit's motion, frame by frame)
                    if (o.Shots) Shots(name, host, w, Flip);
                    exits = 0;
                    var r = Measure(new Driver(now => { Flip(); return now + 2.0; }), "stage open/close every 2 s, real full screen");
                    if (Shell.Ui.ImmersiveLyrics.Peek()) Stage.Close(null, "bench");
                    Settle(1.0);
                    ImmersiveService.Shared.KeepWindowed = keptWindowed;
                    return r with { Note = r.Note + " exits=" + exits };
                }
                case FrameBenchScenarios.NavGc:
                {
                    // `--bench-nav-play`: the first playlist plays, so its row's equalizer runs while the bench navigates.
                    bool playList = Array.IndexOf(Platform.Args.Argv, "--bench-nav-play") >= 0 && t.Playlists.Length > 0;
                    Base(playing: playList, playList ? t.Playlists[0] : null);
                    SettleQuiet(host, w, 10);
                    return NavGc(name, host, w, t);
                }
                case FrameBenchScenarios.HideRestore:
                    Base(playing: false);
                    SettleQuiet(host, w, 20);
                    return HideRestore(name, host, w, o);
                case FrameBenchScenarios.SidebarDisclosure:
                {
                    Base(playing: false);   // the motion is the point; a real-data run must not take the account's playback over for it
                    if (BenchHooks.ToggleSidebarSection is not { } toggle) return Skip("no sidebar pane mounted");
                    string section = SidebarCatalogue.IdOf(SidebarSectionKind.Playlists);
                    bool collapsed = false;
                    void Flip() { collapsed = !collapsed; toggle(section, collapsed); s_poseProbe?.Mark(host); }
                    if (o.Shots) Shots(name, host, w, Flip);
                    s_poseProbe = new PoseProbe("sidebar");
                    var r = Measure(new Driver(now => { Flip(); return now + 0.6; }), "section=" + section);
                    s_poseProbe.Write(Path.Combine(OutDir(), name + "-pose.csv"));
                    s_poseProbe = null;
                    if (collapsed) Flip();
                    Settle(1.0);
                    return r;
                }
                case FrameBenchScenarios.DrawerToggle:
                {
                    if (t.Playlists.Length == 0) return Skip("no playlist");
                    Base(playing: false);
                    long nav0 = NavigationFrameWatch.NavigationId;
                    Nav(Shell.For(EntityUri.Parse(t.Playlists[0]), "Bench playlist"));
                    PumpUntil(host, w, () => NavigationFrameWatch.NavigationId != nav0, 10);
                    Settle(2.0);
                    if (BenchHooks.ToggleTrackDrawer is not { } toggle) return Skip("no track table mounted");
                    bool open = false;
                    void Flip() { open = !open; toggle(2); s_poseProbe?.Mark(host); }
                    if (o.Shots) Shots(name, host, w, Flip);
                    s_poseProbe = new PoseProbe("drawer");
                    var r = Measure(new Driver(now => { Flip(); return now + 0.6; }), "playlist=" + t.Playlists[0] + " row=3");
                    s_poseProbe.Write(Path.Combine(OutDir(), name + "-pose.csv"));
                    s_poseProbe = null;
                    if (open) Flip();
                    Settle(1.0);
                    return r;
                }
                case FrameBenchScenarios.LedgerOverhead:
                    if (play is null) return Skip("no track to play");
                    return OffOn(name, host, w, o, play, "ledger off vs on, stage-visualizer", restore: true,
                        set: on => { if (on) { FrameLedger.Enable(); FrameLedger.Attach(host); } else FrameLedger.Disable(); });
                case FrameBenchScenarios.GpuPassOverhead:
                    if (!o.GpuPasses) return Skip("needs --bench-gpu-passes");
                    if (play is null) return Skip("no track to play");
                    return OffOn(name, host, w, o, play, "GPU pass timing off vs on, stage-visualizer", restore: true,
                        set: on => host.GpuPassTimingEnabled = on);
                default:
                    return Skip("unknown scenario");
            }
        }

        /// <summary>`--bench-shots`: two toggles (open and close, or the reverse) from rest, every presented frame of each captured
        /// for 0.6 s as `shots\<scenario>-<toggle>-<frame>-<ms>.png` (ms from the toggle to the captured turn). A capture stalls the GPU for its turn,
        /// so these frames are spaced wider than the display's; the motion is time-based, so each one is still the true pose at
        /// its moment. Not part of the measured window.</summary>
        static void Shots(string name, AppHost host, Win32Window w, Action toggle)
        {
            string dir = Path.Combine(OutDir(), "shots");
            Directory.CreateDirectory(dir);
            for (int k = 0; k < 2 && !w.IsClosed; k++)
            {
                Pump(host, w, 1.0, null);
                toggle();
                long t0 = Stopwatch.GetTimestamp();
                double Ms() => (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                for (int i = 0; i < 60 && !w.IsClosed && Ms() < 600; i++)
                {
                    host.RequestFrameCapture();
                    FrameCaptureResult? cap = null;
                    long until = Environment.TickCount64 + 1000;
                    while (!w.IsClosed && Environment.TickCount64 < until && !host.TryTakeFrameCapture(out cap)) Pump(host, w, 0.001, null);
                    if (cap?.Bgra is not { } px) continue;
                    double presentedMs = (cap.Qpc - t0) * 1000.0 / Stopwatch.Frequency;   // the turn's own stamp, not the readback's end
                    string file = name + "-" + k + "-" + i.ToString("00", CultureInfo.InvariantCulture) + "-"
                        + presentedMs.ToString("000", CultureInfo.InvariantCulture) + "ms.png";
                    try { PngWriter.WriteBgra(Path.Combine(dir, file), px, cap.WidthPx, cap.HeightPx); }
                    catch (IOException ex) { Log.Warn("probe", "[frame-bench] could not write " + file, ex); }
                }
            }
            Pump(host, w, 1.0, null);
        }

        static PoseProbe? s_poseProbe;

        /// <summary>What a reveal PRESENTS after every UI frame: the live band of the first vertical viewport whose scroll key
        /// contains <c>keyPart</c> (its presented extent), stamped with the UI frame's time and the host's presented count.
        /// Says whether the pose advances on every frame, which a screen capture or the present count cannot.</summary>
        sealed class PoseProbe(string keyPart)
        {
            readonly List<ViewportInfo> _vps = new();
            readonly List<(double Ms, float Presented, float Extent, ulong Presents)> _rows = new(4096);
            readonly long _t0 = Stopwatch.GetTimestamp();

            double Now() => (Stopwatch.GetTimestamp() - _t0) * 1000.0 / Stopwatch.Frequency;

            /// <summary>A toggle was issued (a row with presented = -1): the start latency is measured from it.</summary>
            public void Mark(AppHost host) => _rows.Add((Now(), -1f, 0f, host.PresentedSequence));

            public void Sample(AppHost host)
            {
                if (BenchHooks.TrackDrawerNode is { } drawer && keyPart == "drawer")
                {
                    // the drawer's clip box: its shown height (layout + the reveal's FlowDelta), 0 when it is not realized
                    var h = drawer();
                    float shown = !h.IsNull && host.Scene.IsLive(h) ? host.Scene.Bounds(h).H + host.Scene.Paint(h).FlowDelta : 0f;
                    _rows.Add((Now(), MathF.Max(0f, shown), 0f, host.PresentedSequence));
                    return;
                }
                _vps.Clear();
                host.CopyViewports(_vps);
                foreach (var v in _vps)
                {
                    if (v.Horizontal || v.ScrollKey is not { } key || !key.Contains(keyPart, StringComparison.Ordinal)) continue;
                    var content = host.Scene.FirstChild(host.Scene.HandleAt(v.NodeIndex));
                    if (!host.Scene.TryGetRevealBands(content, out var bands, out byte mask, out _, out _))
                    {
                        if (keyPart.Length == 0) continue;   // any viewport: keep looking for the one with bands
                        return;
                    }
                    for (int slot = 0; slot < FluentGpu.Scene.RevealBands.Capacity; slot++)
                    {
                        if ((mask & (1 << slot)) == 0) continue;
                        var b = bands.Get(slot);
                        _rows.Add((Now(), b.Presented, b.Extent, host.PresentedSequence));
                        return;
                    }
                    return;
                }
            }

            public void Write(string path)
            {
                var sb = new StringBuilder(64 * _rows.Count + 64).AppendLine("ms,presented,extent,presents");
                foreach (var r in _rows)
                    sb.Append(r.Ms.ToString("0.000", CultureInfo.InvariantCulture)).Append(',')
                      .Append(r.Presented.ToString("0.000", CultureInfo.InvariantCulture)).Append(',')
                      .Append(r.Extent.ToString("0.0", CultureInfo.InvariantCulture)).Append(',').Append(r.Presents).AppendLine();
                try { File.WriteAllText(path, sb.ToString()); }
                catch (IOException ex) { Log.Warn("probe", "[frame-bench] could not write " + path, ex); }
            }
        }

        /// <summary>Warm-up, then the measured window: its ledger snapshot (read at the run's rate when the run ends).</summary>
        static Pending MeasureWindow(string name, AppHost host, Win32Window w, FrameBenchOptions o, Driver? d, string? note, ScrollState? scroll,
            List<KeyValuePair<string, double>>? extra)
        {
            Pump(host, w, o.WarmupSec, d);
            scroll?.Restart();
            long walks0 = host.WalkLedger?.Count ?? 0, rasters0 = host.RasterLedger?.Count ?? 0;
            var energy0 = EnergyMeter.Read();
            var mark = FrameLedger.Mark();
            Pump(host, w, o.MeasureSec, d);
            var snap = FrameLedger.Snapshot(mark);
            var energy1 = EnergyMeter.Read();
            extra ??= [];
            EnergyMeter.AddMetrics(extra, energy0, energy1);
            WriteRecordLedgers(name, host, walks0, rasters0);
            WriteItemCensus(name, host);
            if (scroll is not null)
            {
                scroll.Observe();
                extra ??= [];
                extra.Add(new("scrollViewports", scroll.DistanceViewports));
                extra.Add(new("scrollSteps", scroll.Steps));
                note = (note is null ? "" : note + " ") + "scrolled " + scroll.DistanceViewports.ToString("0.0", CultureInfo.InvariantCulture) + " viewports in " + scroll.Steps + " steps";
            }
            return new Pending(name, Snap: snap, Note: note, Extra: extra);
        }

        /// <summary>The window's slice re-records and tile rasters (the evidence ledgers' tails, newest <see cref="FluentGpu.Render.Evidence.WalkLedger.WalkLedgerCapacity"/> /
        /// <see cref="FluentGpu.Render.Evidence.RasterLedger.RasterLedgerCapacity"/>) as <c>&lt;scenario&gt;-walks.tsv</c> / <c>-rasters.tsv</c>: which slice re-recorded
        /// and why, which tile rastered and why. Written after the window, so the formatting costs the measurement nothing.</summary>
        static void WriteRecordLedgers(string name, AppHost host, long walks0, long rasters0)
        {
            var names = new Dictionary<(int, uint), string>();
            string Name(int index, uint gen)
            {
                if (!names.TryGetValue((index, gen), out string? s)) names[(index, gen)] = s = host.DescribeNode(index, gen);
                return s;
            }
            if (host.WalkLedger is { } wl)
            {
                var walks = new FluentGpu.Render.Evidence.WalkEntry[FluentGpu.Render.Evidence.WalkLedger.WalkLedgerCapacity];
                int n = wl.Read(walks0, walks, out _);
                WriteArtifact(OutDir(), name + "-walks.tsv", EvidenceReport.WalksTsv(walks.AsSpan(0, n), Name));
            }
            if (host.RasterLedger is { } rl)
            {
                var rasters = new FluentGpu.Render.Evidence.RasterEntry[FluentGpu.Render.Evidence.RasterLedger.RasterLedgerCapacity];
                int n = rl.Read(rasters0, rasters, out _);
                WriteArtifact(OutDir(), name + "-rasters.tsv", EvidenceReport.LedgerTsv(rasters.AsSpan(0, n), Name));
            }
        }

        /// <summary>The latest per-item fragment census of the window (D3D12Device.CompositeItemCensusEvery, with the pass timeline) as
        /// <c>&lt;scenario&gt;-items.tsv</c>: every top-level composite item of one whole-route frame, its kind, node, footprint and the
        /// pixel-shader invocations its draws cost (the composite's overdraw, item by item).</summary>
        static void WriteItemCensus(string name, AppHost host)
        {
            if (s_benchDevice is not { } d || d.CompositeItemCensusEvery <= 0) return;
            var items = new D3D12Device.CompositeItemStat[D3D12Device.ItemCensusMax];
            int n = d.CopyCompositeItemCensus(items);
            if (n == 0) return;
            const char T = '\t';
            var sb = new StringBuilder("item\tkind\tslice\tnode\tfootPx\tps\tpsPerFoot\tdraws\tinline\topaque\tfoot\tclip\topaqueRect\n");
            static string R(float x, float y, float w, float h) => w <= 0f && h <= 0f ? "-" : string.Create(CultureInfo.InvariantCulture, $"{x:0},{y:0} {w:0}x{h:0}");
            foreach (var it in items.AsSpan(0, n))
                sb.Append(it.Item).Append(T).Append(it.Kind).Append(T).Append(it.SliceId).Append(T)
                  .Append(it.NodeIndex >= 0 ? host.DescribeNode(it.NodeIndex, it.Gen) : "-").Append(T).Append(it.FootPx).Append(T)
                  .Append(it.PsInvocations).Append(T).Append(it.FootPx > 0 ? (it.PsInvocations / (double)it.FootPx).ToString("0.00", CultureInfo.InvariantCulture) : "-")
                  .Append(T).Append(it.Draws).Append(T).Append(it.Inline ? 1 : 0).Append(T).Append(it.Opaque ? 1 : 0)
                  .Append(T).Append(R(it.Foot.Left, it.Foot.Top, it.Foot.Right - it.Foot.Left, it.Foot.Bottom - it.Foot.Top))
                  .Append(T).Append(R(it.Clip.X, it.Clip.Y, it.Clip.W, it.Clip.H)).Append(T).Append(R(it.OpaqueRect.X, it.OpaqueRect.Y, it.OpaqueRect.W, it.OpaqueRect.H)).Append('\n');
            WriteArtifact(OutDir(), name + "-items.tsv", sb.ToString());
            var ops = new D3D12Device.CompositeItemOp[D3D12Device.ItemOpsMax];
            int no = d.CopyCompositeItemOps(ops);
            var so = new StringBuilder("item\top\tx\ty\tw\th\tareaPx\talpha\tfillKind\tclipDepth\tclipDip\n");
            foreach (var op in ops.AsSpan(0, no))
                so.Append(op.Item).Append(T).Append(op.Op).Append(T).Append(op.X.ToString("0", CultureInfo.InvariantCulture)).Append(T)
                  .Append(op.Y.ToString("0", CultureInfo.InvariantCulture)).Append(T).Append(op.W.ToString("0", CultureInfo.InvariantCulture)).Append(T)
                  .Append(op.H.ToString("0", CultureInfo.InvariantCulture)).Append(T).Append(((long)(op.W * op.H)).ToString(CultureInfo.InvariantCulture))
                  .Append(T).Append(op.Alpha.ToString("0.###", CultureInfo.InvariantCulture)).Append(T).Append(op.FillKind).Append(T).Append(op.ClipDepth)
                  .Append(T).Append(R(op.Clip.X, op.Clip.Y, op.Clip.W, op.Clip.H)).Append('\n');
            WriteArtifact(OutDir(), name + "-itemops.tsv", so.ToString());
        }

        /// <summary>Pump until the loop has gone quiet — two consecutive seconds with at most 2 presents each — or <paramref name="maxSec"/>.
        /// Returns the seconds it took.</summary>
        static double SettleQuiet(AppHost host, Win32Window w, double maxSec)
        {
            var sw = Stopwatch.StartNew();
            int quiet = 0;
            while (!w.IsClosed && sw.Elapsed.TotalSeconds < maxSec && quiet < 2)
            {
                ulong p0 = host.PresentedSequence;
                Pump(host, w, 1.0, null);
                quiet = host.PresentedSequence - p0 <= 2 ? quiet + 1 : 0;
            }
            return sw.Elapsed.TotalSeconds;
        }

        /// <summary>The page scroller a scroll scenario drives: among the vertical viewports at least 30 % the area of the largest, the one
        /// with the longest content that is at least three viewports long, is SHOWN (not a parked tab's page) and has a handle (on a list
        /// page that is the list, never the sidebar). Once found it is held by its <see cref="ScrollHandle"/> (a re-created viewport node does not lose it). Glide steps
        /// of 85 % of a viewport every 0.55 s, down to <c>depthViewports</c> viewports deep (or the end) and back; the distance it
        /// actually covered is read off the handle's own offset (the app-facing content offset).</summary>
        sealed class ScrollState(int depthViewports)
        {
            readonly List<ViewportInfo> _vps = new();
            ScrollHandle? _handle;
            double _lastOffset, _viewport = 1;
            int _dir = 1;
            public string Key = "";
            public double Distance;
            public int Steps;
            public double DistanceViewports => _viewport > 0 ? Distance / _viewport : 0;

            /// <summary>A page scroller's key starts with its tab scope (<c>Shell.ScrollScopeOf</c>: "tab" + n + "/").</summary>
            internal static bool IsPageScrollKey(string? key)
                => key is { Length: > 4 } && key.StartsWith("tab", StringComparison.Ordinal) && char.IsAsciiDigit(key[3]) && key.Contains('/');

            bool Adopt(AppHost host, double minRatio)
            {
                _vps.Clear();
                host.CopyViewports(_vps);
                // The window's client area (DIP): a viewport parked OFF it (the closed lyrics rail sits at x = window width and still
                // passes IsShown) is not a candidate — 2026-10-06, the real-data home-scroll scrolled that list, not Home.
                RectF client = host.Scene.AbsoluteRect(host.Scene.Root);
                bool OnScreen(in ViewportInfo v)
                {
                    float iw = Math.Min(v.X + v.W, client.X + client.W) - Math.Max(v.X, client.X);
                    float ih = Math.Min(v.Y + v.H, client.Y + client.H) - Math.Max(v.Y, client.Y);
                    if (client.W <= 0f || client.H <= 0f) return true;   // no client rect yet: do not reject everything
                    return iw > 1f && ih > 1f && iw * ih >= 0.5f * v.W * v.H;
                }
                double maxArea = 0;
                foreach (var v in _vps) if (!v.Horizontal && OnScreen(v) && host.Scene.IsShown(host.Scene.HandleAt(v.NodeIndex))) maxArea = Math.Max(maxArea, v.W * v.H);
                ViewportInfo best = default;
                ScrollHandle? bestHandle = null;
                bool bestPage = false;
                foreach (var v in _vps)
                {
                    if (v.Horizontal || v.Viewport <= 0 || v.W * v.H < 0.3 * maxArea || v.Extent < v.Viewport * minRatio || !OnScreen(v)) continue;
                    var node = host.Scene.HandleAt(v.NodeIndex);
                    if (!host.Scene.IsShown(node)) continue;   // a parked tab's page (the one just left) is live but not on screen
                    if (host.TryGetScrollHandle(node) is not { } h) continue;
                    // The route's main page scroller (its key carries the tab scope, "tab2/home:…") outranks any other viewport.
                    bool page = IsPageScrollKey(v.ScrollKey);
                    if (bestHandle is null || (page && !bestPage) || (page == bestPage && v.Extent > best.Extent)) { best = v; bestHandle = h; bestPage = page; }
                }
                if (bestHandle is null) return false;
                if (!ReferenceEquals(bestHandle, _handle))
                {
                    _handle = bestHandle;
                    Key = (best.ScrollKey ?? "(no key)") + " rect=" + best.X.ToString("0", CultureInfo.InvariantCulture) + "," + best.Y.ToString("0", CultureInfo.InvariantCulture)
                        + " " + best.W.ToString("0", CultureInfo.InvariantCulture) + "x" + best.H.ToString("0", CultureInfo.InvariantCulture);
                    _lastOffset = bestHandle.Offset.Peek();
                }
                _viewport = best.Viewport;
                return true;
            }

            public bool WaitReady(AppHost host, Win32Window w, double maxSec)
                => PumpUntil(host, w, () => Adopt(host, 3.0), maxSec);

            public string Describe(AppHost host)
            {
                _vps.Clear();
                host.CopyViewports(_vps);
                var sb = new StringBuilder();
                foreach (var v in _vps)
                    if (!v.Horizontal) sb.Append(v.ScrollKey ?? "?").Append(' ').Append(v.Extent.ToString("0", CultureInfo.InvariantCulture)).Append('/')
                        .Append(v.Viewport.ToString("0", CultureInfo.InvariantCulture)).Append("; ");
                return sb.Length > 0 ? sb.ToString() : "no vertical viewport";
            }

            /// <summary>Glide the adopted page to its end (the What's new motion scenario's scroll away).</summary>
            public void ScrollToEnd(AppHost host)
            {
                if (!Adopt(host, 1.0) && _handle is null) return;
                _handle!.ScrollTo(_handle.MaxOffset, ScrollMove.Glide);
                Steps++;
            }

            /// <summary>The measured window starts: distance from here.</summary>
            public void Restart()
            {
                Distance = 0;
                Steps = 0;
                if (_handle is { } h) _lastOffset = h.Offset.Peek();
            }

            /// <summary>Fold the handle's movement since the last look into the distance.</summary>
            public void Observe()
            {
                if (_handle is not { } h) return;
                double off = h.Offset.Peek();
                Distance += Math.Abs(off - _lastOffset);
                _lastOffset = off;
            }

            public Driver Driver(AppHost host) => new(now =>
            {
                // Re-adopt every step: a page that re-created its scroller, or a route change, hands over to what is on screen now.
                if (!Adopt(host, 1.5) && _handle is null) return now + 0.25;
                var h = _handle!;
                Observe();
                double vp = h.Viewport > 0 ? h.Viewport : _viewport;
                if (vp > 0) _viewport = vp;
                double max = Math.Min(h.MaxOffset, vp * depthViewports);
                double to = h.Offset.Peek() + _dir * vp * 0.85;
                if (to >= max) { to = max; _dir = -1; }
                else if (to <= 0) { to = 0; _dir = 1; }
                h.ScrollTo(to, ScrollMove.Glide);
                Steps++;
                return now + 0.55;
            });
        }

        /// <summary>An off/on A/B over the steady fullscreen visualizer (a frame every vblank, the same work every frame): four
        /// alternating windows, measured around the loop itself — the UI thread's cycles and RunFrame wall per frame, the process's
        /// CPU (GetProcessTimes) and, while the ledger records, the GPU ms per frame. The switch ends at <paramref name="restore"/>, the ledger on.</summary>
        static Pending OffOn(string name, AppHost host, Win32Window w, FrameBenchOptions o, string play, string note, bool restore, Action<bool> set)
        {
            Shell.Ui.RailOpen.Value = false;
            Nav(new Shell.Route(Shell.RouteKind.Home));
            // The steady state the A/B needs: the bench track itself playing (a previous scenario may have left an album mid-change).
            var now = Playback.Snap();
            if (!now.IsPlaying || now.CurrentId.Text != play) { Playback.PlayContext(play); PumpUntil(host, w, () => Playback.Snap().IsPlaying && Playback.Snap().CurrentId.Text == play, 20); }
            Prefs.Stage.SetPicture(Stage.PictureKind.Visualizer);
            Prefs.Stage.SetPanel(Stage.PaneKind.None, video: false);
            Stage.Open(null, "bench");
            Pump(host, w, 2.0, null);
            double sec = Math.Max(3, o.MeasureSec / 2.0);
            OverheadArm off = default, on = default;
            using var proc = Process.GetCurrentProcess();
            for (int round = 0; round < 4; round++)
            {
                bool arm = (round & 1) == 1;
                set(arm);
                Pump(host, w, 0.5, null);
                var mark = FrameLedger.Enabled ? FrameLedger.Mark() : default;
                proc.Refresh();
                TimeSpan cpu0 = proc.TotalProcessorTime;
                ulong c0 = ThreadCycles.Read();
                long t0 = Stopwatch.GetTimestamp();
                int n = Pump(host, w, sec, null, out double frameWallUs);
                ulong c1 = ThreadCycles.Read();
                double wallMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                proc.Refresh();
                double gpu = double.NaN;
                if (FrameLedger.Enabled)
                {
                    var g = FrameLedger.Snapshot(mark).Gpu;
                    double s = 0;
                    foreach (var x in g) s += x.GpuMs;
                    if (g.Length > 0) gpu = s / g.Length;
                }
                var a = new OverheadArm(n, c1 > c0 ? c1 - c0 : 0, frameWallUs / 1000.0, wallMs, (proc.TotalProcessorTime - cpu0).TotalMilliseconds, gpu);
                if (arm) on = on.Frames == 0 ? a : on.Add(a); else off = off.Frames == 0 ? a : off.Add(a);
            }
            set(restore);
            if (!FrameLedger.Enabled) { FrameLedger.Enable(); FrameLedger.Attach(host); }
            Stage.Close(null, "bench");
            return new Pending(name, Note: note + ", 2 x " + sec.ToString("0.#", CultureInfo.InvariantCulture) + " s per arm", Off: off, On: on, AB: true);
        }

        /// <summary>FluentApp's loop for <paramref name="seconds"/> of wall time (the wait capped to the window's end and the driver's
        /// next action). Returns the frames run.</summary>
        static int Pump(AppHost host, Win32Window w, double seconds, Driver? d) => Pump(host, w, seconds, d, out _);

        static int Pump(AppHost host, Win32Window w, double seconds, Driver? d, out double runFrameWallUs)
        {
            long t0 = Stopwatch.GetTimestamp();
            double Elapsed() => (Stopwatch.GetTimestamp() - t0) / (double)Stopwatch.Frequency;
            int n = 0;
            long frameTicks = 0;
            while (!w.IsClosed && Elapsed() < seconds)
            {
                d?.Run();
                long f0 = Stopwatch.GetTimestamp();
                host.RunFrame();
                frameTicks += Stopwatch.GetTimestamp() - f0;
                s_poseProbe?.Sample(host);
                host.TickDetachedHosts();
                n++;
                var wait = host.WaitRequestWithDetached();
                int asked = wait.TimeoutMs;
                double untilSec = seconds - Elapsed();
                if (d is not null) untilSec = Math.Min(untilSec, d.Next - d.Now);
                int cap = Math.Max(0, (int)Math.Ceiling(untilSec * 1000.0));
                wait = wait with { TimeoutMs = asked < 0 ? cap : Math.Min(cap, asked) };
                long ws = Stopwatch.GetTimestamp();
                w.WaitForWork(in wait);
                host.NoteLoopWait(ws, Stopwatch.GetTimestamp(), asked);   // the loop's own request, not the bench's cap
            }
            runFrameWallUs = frameTicks * 1_000_000.0 / Stopwatch.Frequency;
            return n;
        }

        /// <summary>Paced frames until <paramref name="ready"/> (checked each frame) or <paramref name="maxSec"/>.</summary>
        static bool PumpUntil(AppHost host, Win32Window w, Func<bool> ready, double maxSec)
        {
            var sw = Stopwatch.StartNew();
            while (!w.IsClosed && sw.Elapsed.TotalSeconds < maxSec)
            {
                if (ready()) return true;
                Pump(host, w, 0.05, null);
            }
            return ready();
        }
    }
}
