// ── Screens/Diagnostics.Inspect.cs ─────────────────────────────────────────────────────────────────────────────────────
// `Wavee.exe --inspect`: the agent-facing server that drives the REAL app headless (no window), one JSON line in, one out
//
// Role: SHELL
// Spec: handoff/themes-2026-10-17/agent-inspect-plan.md lane A2; the reference is docs/guide/agent-inspect.md, the client
//       tools/inspect.py.
//
// THE PROCESS. `App.Main` hands `--inspect` here BEFORE `Platform.Boot`, so the launch never boots the owner's profile: the
// host boots `Shell.Headless.Boot` (BootProfile.HeadlessFake: `--fake` data, memory settings, no log file, no crash writers,
// no single-instance gate, `Wire.GoOffline`) against a SCRATCH profile on a dedicated STA thread it owns (the UI thread of
// every mount, `Platform.UiThreadId`). The main thread reads commands (stdin, or one client on `\\.\pipe\<name>`) and runs
// each on the UI thread, then writes its one reply line. Nothing runs between commands: frames advance only through
// `frames`, `settle` and the verbs that settle after themselves, so every answer is reproducible.
//
// THE SESSION (`InspectSession`) is the UI-thread half and owns no thread, so a shell test drives the very same verbs on its
// own booted host (Wavee.ShellTests/InspectSessionMountedTests.cs). The grammar and the reply writer are pure
// (Diagnostics.Inspect.Protocol.cs); the dump and the A1 seams are Diagnostics.Inspect.Dump.cs; the frame/theme/play helpers
// are Diagnostics.Inspect.Kit.cs. Lane A3 adds `lint` (the pure rules Diagnostics.Inspect.Lint.cs, the scene capture and report
// Diagnostics.Inspect.Lint.Scene.cs) and `crossing` (Diagnostics.Inspect.Crossing.cs); both are partial members of this class.
//
// DEVICES (per mount, `Shell.HeadlessDevices`). Unless `--text headless`, a mount runs over lane A1's `OffscreenSurface`: the
// real D3D12 device (`gpu=hardware` by default: the machine's hardware adapter, WARP when it has none; `gpu=warp` forces WARP) presenting
// into a hidden, never-activated off-monitor tool window, with a DirectWrite
// font system, so text metrics are true and `render` writes a PNG. When the surface cannot be created (no D3D12/WARP) the
// mount falls back to the recording `HeadlessGpuDevice` with DirectWrite: the dump stays truthful, `render` answers ok:false
// with the reason. `--text headless` mounts the shell tests' devices (the 0.55 x size font model). Trimming is the engine's
// `AppHost.QueryTextOverflow`.

using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Pal;
using FluentGpu.Scene;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Text;
using Wavee.Theming;

namespace Wavee;

public static partial class Diagnostics
{
    public static partial class Probe
    {
        /// <summary>`--inspect ...` (App.Main, before Platform.Boot): false when the flag is absent. Exit 0 after `quit` or
        /// the end of input, 64 on a usage error, 3 when the host could not boot.</summary>
        public static bool TryRunInspect(string[] args, out int code)
        {
            code = 0;
            if (Array.IndexOf(args, "--inspect") < 0) return false;
            AttachParentConsole();
            if (!Inspect.Options.TryParse(args, out Inspect.Options options, out string usage))
            {
                Console.Error.WriteLine(usage);
                code = Headless.ExitCode.Usage;
                return true;
            }
            code = InspectHost.Run(options);
            return true;
        }
    }

    /// <summary>The `--inspect` process: the UI thread, the boot, the line loop.</summary>
    public sealed class InspectHost : IDisposable
    {
        readonly BlockingCollection<Action> _work = new();
        readonly Thread _thread;
        readonly bool _ownsProfile;
        InspectSession? _session;

        /// <summary>The scratch profile the host booted against.</summary>
        public string ProfileDir { get; }

        /// <summary>The text backend mounts use (`dwrite` or `headless`), for the ready line.</summary>
        public string TextBackend { get; private set; } = "headless";

        InspectHost(string profileDir, bool ownsProfile)
        {
            ProfileDir = profileDir;
            _ownsProfile = ownsProfile;
            // The scene recorder recurses per scene depth: the windowed app's 32 MB stack, not the 1 MB default (on 1 MB it ran out at depth
            // 32 and painted only the chrome).
            _thread = new Thread(Loop, FluentGpu.Hosting.OffscreenSurface.UiThreadStackBytes) { Name = "wavee-inspect-ui", IsBackground = true };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        /// <summary>The scratch profile <paramref name="requested"/> names, or a new temp folder. Refuses the user's own
        /// profile (%LOCALAPPDATA%\Wavee and anything under it): an inspect run never reads or writes it.</summary>
        public static bool TryProfile(string requested, out string dir, out bool owned, out string why)
        {
            why = "";
            owned = requested.Length == 0;
            dir = owned ? Path.Combine(Path.GetTempPath(), "wavee-inspect", Guid.NewGuid().ToString("n")) : Path.GetFullPath(requested);
            string user = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Wavee"));
            string a = dir.TrimEnd('\\', '/'), b = user.TrimEnd('\\', '/');
            if (a.Equals(b, StringComparison.OrdinalIgnoreCase) || a.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                why = "--profile must be a scratch folder, not the user's profile (" + user + ")";
                return false;
            }
            return true;
        }

        /// <summary>Boot the shell on a new UI thread. Once per process (<c>Shell.Headless.Boot</c>'s rule).</summary>
        public static InspectHost Boot(string profileDir, bool ownsProfile, bool realText, string whatsNew = "")
        {
            var host = new InspectHost(profileDir, ownsProfile);
            host.Invoke(() =>
            {
                Shell.Headless.Boot(new Shell.ShellHostOptions(profileDir) { WhatsNew = whatsNew });
                InspectKit.InstallFixtureGrader();
                InspectKit.InstallVideoJoinHold();
                InspectKit.RememberBootQueue();   // what a mount after the first puts back (ClearLeaks)
                InspectKit.RememberBootVideo();
                InspectKit.RememberColdPlaylist();
                host._session = new InspectSession(realText);
                host.TextBackend = host._session.TextBackend;
            });
            return host;
        }

        void Loop()
        {
            foreach (var work in _work.GetConsumingEnumerable()) work();
        }

        /// <summary>Run <paramref name="body"/> on the UI thread and wait; its exception is rethrown here.</summary>
        public void Invoke(Action body)
        {
            ExceptionDispatchInfo? failure = null;
            using var done = new ManualResetEventSlim();
            _work.Add(() =>
            {
                try { body(); }
                catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
                finally { done.Set(); }
            });
            done.Wait();
            failure?.Throw();
        }

        /// <summary>One line in, one reply out (empty for a blank or comment line). <paramref name="quit"/> is set by `quit`.</summary>
        public string Execute(string line, out bool quit)
        {
            string reply = "";
            bool q = false;
            Invoke(() => reply = _session!.Execute(line, out q));
            quit = q;
            return reply;
        }

        public void Dispose()
        {
            try { Invoke(() => _session?.Dispose()); } catch (Exception ex) { Log.Warn("inspect", "the session did not close cleanly", ex); }
            _work.CompleteAdding();
            _thread.Join(TimeSpan.FromSeconds(10));
            if (_ownsProfile) { try { Directory.Delete(ProfileDir, recursive: true); } catch (Exception) { } }
        }

        /// <summary>The server: boot, the ready line, then one reply per command until `quit` or the end of input.</summary>
        public static int Run(in Inspect.Options o)
        {
            if (!TryProfile(o.Profile, out string profile, out bool owned, out string why))
            {
                Console.Error.WriteLine(why);
                return Headless.ExitCode.Usage;
            }
            InspectHost host;
            try { host = Boot(profile, owned, realText: !o.HeadlessText, o.WhatsNew); }
            catch (Exception ex)
            {
                Console.Out.WriteLine(Inspect.Reply.Event("fault", w => w.WriteString("reason", "boot failed: " + ex.GetType().Name + ": " + ex.Message)));
                return Headless.ExitCode.HostError;
            }
            int code = Headless.ExitCode.Ok;
            try
            {
                TextReader reader;
                TextWriter writer;
                NamedPipeServerStream? server = null;
                if (o.Pipe.Length == 0)
                {
                    reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
                    writer = Console.Out;
                }
                else
                {
                    const string prefix = @"\\.\pipe\";
                    string name = o.Pipe.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? o.Pipe[prefix.Length..] : o.Pipe;
                    // The pipe is announced on stdout before the wait, so a client knows when to connect.
                    Console.Out.WriteLine(Inspect.Reply.Event("listening", w => w.WriteString("pipe", prefix + name)));
                    // CurrentUserOnly: only a process of the user who started the server may connect (the pipe drives the app and reads its scene).
                    server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    server.WaitForConnection();
                    reader = new StreamReader(server, new UTF8Encoding(false), false, 4096, leaveOpen: true);
                    writer = new StreamWriter(server, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };
                }
                writer.WriteLine(Inspect.Reply.Event("ready", w =>
                {
                    w.WriteString("profile", host.ProfileDir);
                    w.WriteString("text", host.TextBackend);
                    w.WriteString("trim", host.TextBackend == "headless" ? "headless-model" : "dwrite");
                    w.WriteStartArray("verbs");
                    foreach (string v in Inspect.VerbNames) w.WriteStringValue(v);
                    w.WriteEndArray();
                }));
                string? line;
                while ((line = reader.ReadLine()) is not null)
                {
                    string reply;
                    bool quit;
                    try { reply = host.Execute(line, out quit); }
                    catch (Exception ex)
                    {
                        // The session catches per command; this is the UI thread itself failing. Report and keep serving.
                        reply = Inspect.Reply.Fail(-1, "", "host error: " + ex.GetType().Name + ": " + ex.Message);
                        quit = false;
                    }
                    if (reply.Length > 0) writer.WriteLine(reply);
                    if (quit) break;
                }
                writer.WriteLine(Inspect.Reply.Event("bye"));
                writer.Flush();
                server?.Dispose();
            }
            catch (IOException ex)
            {
                Log.Warn("inspect", "the command stream closed", ex);
                code = Headless.ExitCode.HostError;
            }
            finally
            {
                host.Dispose();
                Platform.Shutdown();
            }
            return code;
        }
    }

    /// <summary>The `--inspect` verbs over the process's booted headless shell. UI THREAD ONLY, no thread of its own: the
    /// server's host and a shell test construct it on the thread that ran <c>Shell.Headless.Boot</c>. Dispose unmounts
    /// (releasing the mount's devices).</summary>
    public sealed partial class InspectSession : IDisposable
    {
        readonly bool _realText;
        Shell.HeadlessShell? _shell;
        FluentGpu.Hosting.OffscreenSurface? _surface;
        string _devices = "";
        uint _ms = 1000;
        long _frames;
        int _mounts;
        bool _acts;                 // the running verb acts (the verb table's Acts): its reply carries `after`
        bool _quit;                 // `quit` ran (set by the verb itself, so a refused `quit x=1` does not end the server)
        string? _hit;               // the key the pointer resolved to on a pointer verb, for `after.hit`
        Point2? _pointer;           // where the pointer last went on this mount (pointer verbs), for `after.hit` of the others
        FluentGpu.Media.MediaPlayer? _fakePlayer;   // the idle player `mount video=... player=fake` bound, or the scripted one's (ClearLeaks unbinds and disposes it)
        ScriptedVideo? _scriptedVideo;              // `player=scripted`: the source that follows the deck (ClearLeaks ends it)
        bool _optionsForNext;       // `option` set a value with nothing mounted: it is for the next mount, which keeps the options

        /// <summary>`dwrite` (real DirectWrite metrics on every mount) or `headless` (the shell tests' 0.55 x size model).</summary>
        public string TextBackend => _realText ? "dwrite" : "headless";

        /// <summary>The mounted shell, or null.</summary>
        public Shell.HeadlessShell? Mounted => _shell;

        /// <summary>What the current mount runs on: `offscreen (D3D12 (WARP))`, `headless-gpu+dwrite (why the surface failed)`,
        /// or `headless`.</summary>
        public string Devices => _devices;

        public InspectSession(bool realText = true)
        {
            Wavee.Shell.Headless.RequireUiThread();
            _realText = realText;
        }

        public void Dispose()
        {
            Unmount();
            InspectKit.EndVideoJoins();   // no resolve stays parked past the session (the api threads it holds would outlive it)
        }

        void Unmount()
        {
            _pointer = null;   // the next mount's pointer has gone nowhere yet
            _hit = null;
            if (_shell is null) return;
            var shell = _shell;
            _shell = null;
            _surface = null;   // released by the shell's dispose (HeadlessDevices.Release), after its host
            shell.Dispose();
        }

        /// <summary>Mount the frame on the best devices this machine has (see the file header): the offscreen surface (real
        /// pixels and text), else the recording device with DirectWrite (true text, no pixels), else (`--text headless`) the
        /// shell tests' devices.</summary>
        Shell.HeadlessShell MountOn(float widthDip, float heightDip, float scale, string gpu, bool realImages = false, float dtMs = 16f,
            Func<Element>? content = null)
        {
            var frameTime = new FluentGpu.Hosting.FixedFrameTimeSource(dtMs);
            // Without `images=real` the engine's fake decoder paints every image: the palette's luminance maps measure what it paints.
            Palette.FakePixels = !realImages;
            if (!_realText)
            {
                _devices = "headless";
                return Wavee.Shell.Headless.Mount(content, widthDip, heightDip, scale, frameTime);
            }
            StringTable strings = Entities.Strings;
            string why = "gpu=none";
            if (gpu != "none")
            {
                var options = new FluentGpu.Hosting.OffscreenSurfaceOptions
                {
                    SizeDip = new Size2(widthDip, heightDip),
                    Scale = scale,
                    UseHardwareAdapter = gpu == "hardware",
                };
                if (FluentGpu.Hosting.OffscreenSurface.TryCreate(strings, options, out var created, out string? reason))
                {
                    FluentGpu.Hosting.OffscreenSurface surface = created;   // non-null from here on (the lambda below captures it)
                    var fonts = surface.CreateFontSystem();
                    // `images=real`: the app's own pipeline (WIC behind the disk-first fetcher) instead of the engine's fake decoder, so a photograph
                    // renders as itself: what `lint`'s contrast rule needs to judge text over a REAL bright or dark photograph.
                    FluentGpu.Media.DefaultImageFetcher? fetcher = realImages ? new FluentGpu.Media.DefaultImageFetcher() : null;
                    FluentGpu.Media.DecodeScheduler? decoder = fetcher is null ? null
                        : new FluentGpu.Media.DecodeScheduler(new FluentGpu.Media.Codecs.Wic.WicImageCodec(), fetcher, new FluentGpu.Media.DecodeOptions());
                    var devices = new Wavee.Shell.HeadlessDevices(surface.Window, surface.Input, surface.Device, fonts,
                        Attach: surface.Attach,
                        Release: () => { fonts.Dispose(); surface.Dispose(); decoder?.Dispose(); fetcher?.Dispose(); })
                    {
                        Images = decoder is null ? null : new FluentGpu.Scene.ImageCache(decoder),
                    };
                    _surface = surface;
                    _devices = "offscreen (" + surface.BackendName + ")";
                    return Wavee.Shell.Headless.Mount(devices, frameTime, content);
                }
                why = reason ?? "the offscreen surface could not be created";
            }
            var dwrite = new FluentGpu.Text.DirectWrite.DirectWriteFontSystem(strings);
            var window = new FluentGpu.Pal.Headless.HeadlessWindow(new WindowDesc("wavee-inspect", new Size2(widthDip * scale, heightDip * scale), scale));
            var fallback = new Wavee.Shell.HeadlessDevices(window, window, new FluentGpu.Rhi.Headless.HeadlessGpuDevice(), dwrite,
                Release: dwrite.Dispose);
            _devices = "headless-gpu+dwrite (" + why + ")";
            return Wavee.Shell.Headless.Mount(fallback, frameTime, content);
        }

        // ── the dispatcher ──────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>Parse and run one line; the reply line (empty for a blank or comment line).</summary>
        public string Execute(string line, out bool quit)
        {
            quit = false;
            if (!Inspect.TryParse(line, out Inspect.Command cmd, out string error))
                return Inspect.Reply.Fail(cmd.Id, cmd.Name.Length > 0 ? cmd.Name : line.Trim(), error);
            if (cmd.IsNone) return "";
            string reply = Execute(in cmd);
            quit = _quit;
            _quit = false;
            return reply;
        }

        /// <summary>Run one parsed command; never throws (a failure is an ok:false reply naming the exception). An arg the verb
        /// does not declare (Diagnostics.Inspect.Protocol.cs, the verb table) is refused before anything runs.</summary>
        public string Execute(in Inspect.Command cmd)
        {
            if (!Inspect.Validate(in cmd, out string invalid)) return Inspect.Reply.Fail(cmd.Id, cmd.Name, invalid);
            _acts = Inspect.SpecOf(cmd.Verb)?.Acts ?? false;
            _hit = null;
            CaptureAnnouncements();   // Diagnostics.Inspect.Home.cs: the said[] of this verb starts here
            PerfBegin(in cmd);        // Diagnostics.Inspect.Perf.cs: the frames this verb runs are recorded under its label
            try { return Dispatch(in cmd); }
            catch (Exception ex)
            {
                Log.Warn("inspect", "command '" + cmd.Name + "' failed", ex);
                return Inspect.Reply.Fail(cmd.Id, cmd.Name, ex.GetType().Name + ": " + ex.Message);
            }
            finally { _acts = false; PerfEnd(); }
        }

        string Dispatch(in Inspect.Command cmd)
        {
            Inspect.Args a = cmd.Args;
            int id = cmd.Id;
            string name = cmd.Name;
            if (cmd.Verb == Inspect.Verb.Lint && a.Has("replay")) return Lint(id, name, a, _shell);   // a saved snapshot needs no mount
            if (Inspect.SpecOf(cmd.Verb) is { NeedsMount: true } && _shell is null) return Inspect.Reply.Fail(id, name, "nothing is mounted (mount first)");
            switch (cmd.Verb)
            {
                case Inspect.Verb.Help:
                    return Help(id, name, a);
                case Inspect.Verb.Said:
                    return Said(id, name, a);
                case Inspect.Verb.Quit:
                    HomeBoardStore.Instance.Quiesce();   // the pinned Home's pending write lands before the process ends
                    Unmount();
                    _quit = true;
                    return Inspect.Reply.Ok(id, name);
                case Inspect.Verb.Status:
                    if (!a.Has("log")) return Inspect.Reply.Ok(id, name, WriteStatus);
                    string logText = a.Str("log");
                    return Inspect.Reply.Ok(id, name, w => { WriteStatus(w); WriteLogSince(w, logText); });
                case Inspect.Verb.Mount:
                    return Mount(id, name, a);
                case Inspect.Verb.Unmount:
                    Unmount();
                    return Inspect.Reply.Ok(id, name);
                case Inspect.Verb.Reset:
                    Unmount();
                    ClearLeaks(keepRoute: false, keepOptions: false);
                    StageHomeDoc("default");
                    Wavee.Shell.Headless.ResetNavigation();
                    InspectKit.ActivateTheme(InspectKit.DefaultThemeId, ThemeKind.Dark);
                    return Inspect.Reply.Ok(id, name, w => w.WriteString("theme", InspectKit.ActiveThemeId));
                case Inspect.Verb.Theme:
                    return Theme(id, name, a);
                case Inspect.Verb.Option:
                    return Option(id, name, a);
                case Inspect.Verb.Crossing:
                    return Crossing(id, name, a);   // mounts by itself when nothing is
                case Inspect.Verb.Views:
                    return Views(id, name, a);
                case Inspect.Verb.PodcastPages:
                    return PodcastPagesVerb(id, name, a);
                case Inspect.Verb.Mix:
                    return MixVerb(id, name, a);
                case Inspect.Verb.Dj:
                    return DjVerb(id, name, a);   // the list and the session need no mount; do=play settles on a mounted one
                case Inspect.Verb.Setting:
                    return Setting(id, name, a);   // the store needs no mount; a mounted one settles after the write
                case Inspect.Verb.Settings:
                    return SettingsSearchVerb(id, name, a);   // a query needs no mount; focus= navigates (it says so when nothing is mounted)
                case Inspect.Verb.Drop:
                    return Drop(id, name, a);      // the read needs no mount; the import settles on a mounted one
                case Inspect.Verb.Hint:
                    return Hint(id, name, a);      // the table and the blob need no mount; `show` settles on a mounted one
                case Inspect.Verb.Recent:
                    return Recent(id, name, a);
                case Inspect.Verb.Tiers:
                    return Tiers(id, name, a);   // the policy needs no mount; the facts do
                case Inspect.Verb.Crossings:
                    return Crossings(id, name, a);   // mounts a row at a time
                case Inspect.Verb.Perf:
                    return Perf(id, name, a);   // on needs a mount; report and off read what was recorded
                case Inspect.Verb.LocalScan:
                    return LocalScanVerb(id, name, a);   // a private index; needs no mount
                case Inspect.Verb.LocalIndex:
                    return LocalIndexVerb(id, name, a);   // reads the app's index; needs no mount
                case Inspect.Verb.Decode:
                    return DecodeVerb(id, name, a);   // a file through its decoder; needs no mount
                case Inspect.Verb.Nudge:
                    return Nudge(id, name, a);   // fixtures need no mount; fire, tick, refresh and expectCard say so when unmounted
                case Inspect.Verb.Friends:
                    return FriendsVerb(id, name, a);   // reads the run without a mount; with one the reply settles
                case Inspect.Verb.Timecode:
                    return Timecode(id, name, a);   // the tap is read off the playback statics: no mount
                case Inspect.Verb.MixStyles:
                    return MixStylesVerb(id, name, a);   // the style table and the reference check: no mount
                case Inspect.Verb.Lesson:
                    return LessonVerb(id, name, a);   // the lesson's statics and its takes: no mount
                case Inspect.Verb.Usage:
                    return UsageVerb(id, name, a);    // the usage count's statics and settings: no mount, no network
                case Inspect.Verb.DjTts:
                    return DjTtsVerb(id, name, a);  // the TTS client's statics: no mount
                case Inspect.Verb.Downloads:
                    return DownloadsVerb(id, name, a);   // the board and the engine's statics: no mount (step runs frames when mounted)
                case Inspect.Verb.Offline:
                    return OfflineVerb(id, name, a);   // the offline manager and the fixture provider: no mount
                case Inspect.Verb.Outbox:
                    return OutboxVerb(id, name, a);   // the memory outbox and the fixture action provider: no mount (replay needs one, and says so)
            }

            // Everything below needs a mount (the verb table says so: NeedsMount).
            Shell.HeadlessShell shell = _shell!;
            switch (cmd.Verb)
            {
                case Inspect.Verb.Transport:
                    return Transport(id, name, a);
                case Inspect.Verb.Skeleton:
                    return Skeleton(id, name, a, shell);
                case Inspect.Verb.GoTo:
                    {
                        if (!Navigate(a, out string error)) return Inspect.Reply.Fail(id, name, error);
                        return Settled(id, name, a);
                    }
                case Inspect.Verb.Resize:
                    {
                        float w0 = a.Float("w", 0f), h0 = a.Float("h", 0f);
                        if (!(w0 >= 1f && h0 >= 1f)) return Inspect.Reply.Fail(id, name, "resize wants w and h (DIP)");
                        int glideMs = a.Int("ms", 0);
                        if (a.Bool("loop", false)) ResizeThroughModalLoop(shell, w0, h0);
                        else if (glideMs > 0)
                        {
                            // `ms=`: one size per 16 ms frame, eased in-out, as a hand drags the edge (the live driver's resize)
                            RectF from = InspectKit.WindowRect(shell);
                            int frames = Math.Max(1, (glideMs + 15) / 16);
                            for (int i = 1; i <= frames; i++)
                            {
                                float t = (float)i / frames;
                                t = t < 0.5f ? 4f * t * t * t : 1f - MathF.Pow(-2f * t + 2f, 3f) / 2f;
                                shell.Resize(MathF.Round(from.W + (w0 - from.W) * t), MathF.Round(from.H + (h0 - from.H) * t));
                                if (i < frames) RunFrames(1);
                            }
                        }
                        else shell.Resize(w0, h0);
                        if (_pointer is { } p && !InspectKit.WindowRect(shell).Contains(p)) _pointer = null;   // the window shrank past it
                        return Settled(id, name, a);
                    }
                case Inspect.Verb.Frames:
                    {
                        int n = Math.Clamp(a.Int("n", 1), 0, 100_000);
                        _hotAlloc = 0; _paintedFrames = 0;
                        RunFrames(Math.Max(0, n - 1));
                        int epoch = Tok.Epoch;
                        RunFrames(Math.Min(n, 1));
                        bool epochMoved = n > 0 && Tok.Epoch != epoch;   // the last frame wrote a theme token (a FrameNeeded term)
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            w.WriteNumber("frames", n);
                            w.WriteNumber("painted", _paintedFrames);
                            w.WriteNumber("hotAllocBytes", _hotAlloc);
                            w.WriteBoolean("animating", shell.Host.Animation.HasActive);
                            w.WriteBoolean("scrolling", shell.Host.AnyUserScrollMoving);
                            FluentGpu.Hosting.WakeReasons wake = shell.Host.CurrentWakeReasons;
                            InspectKit.WriteWake(w, wake);   // every reason the loop would stay awake (settle ignores the ambient ones)
                            if ((wake & FluentGpu.Hosting.WakeReasons.FrameNeeded) != 0) InspectKit.WriteFrameNeeded(w, "frameNeeded", shell, epochMoved);
                        });
                    }
                case Inspect.Verb.Settle:
                    {
                        InspectKit.SettleResult r = Settle(a.Int("max", 600), InspectKit.LoopsArg(a));
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            w.WriteNumber("frames", r.Frames);
                            w.WriteBoolean("settled", r.Settled);
                            if (r.Frames == 0) w.WriteString("note", "no frame ran (max=0): nothing was waited for");
                            else if (!r.Settled) InspectKit.WriteBusy(w, shell, in r);
                            InspectKit.WriteAmbient(w, in r);
                        });
                    }
                case Inspect.Verb.Click:
                case Inspect.Verb.Hover:
                    {
                        if (!TryMods(a, out KeyModifiers mods)) return Inspect.Reply.Fail(id, name, "bad value '" + a.Str("mods") + "' for mods (ctrl, shift, alt or win, joined by +: ctrl+shift)");
                        if (!TryAim(id, name, a, wheel: false, out Aim aim, out string refusal)) return refusal;
                        Point2 p = aim.Point;
                        Move(p);
                        RunFrames(1);
                        _hit = HitKey(p);   // what the press lands on (a hover can raise a part over the target)
                        if (cmd.Verb == Inspect.Verb.Hover) RunFrames(Math.Max(0, DwellFrames(a.Int("dwell", 0)) - 1));   // the rest (Diagnostics.Inspect.Pointer.cs)
                        if (cmd.Verb == Inspect.Verb.Click)
                        {
                            int button = a.Str("button", "left") == "right" ? 1 : 0;
                            Queue(new InputEvent(InputKind.PointerDown, p, button, 0, mods, TimestampMs: _ms));
                            RunFrames(1);
                            Queue(new InputEvent(InputKind.PointerUp, p, button, 0, mods, TimestampMs: _ms + 50));
                            if (!Tracing(a)) RunFrames(1);   // `trace=N` starts at the frame the release lands on
                        }
                        return Settled(id, name, a, w => WriteAim(w, in aim));
                    }
                case Inspect.Verb.Key:
                    {
                        string spec = a.Str("key");
                        if (!Inspect.TryKey(spec, out int vk, out KeyModifiers mods)) return Inspect.Reply.Fail(id, name, "unknown key '" + spec + "'");
                        int repeat = Math.Clamp(a.Int("repeat", 1), 1, 100);
                        for (int i = 0; i < repeat; i++)
                        {
                            Queue(new InputEvent(InputKind.Key, default, 0, vk, mods, TimestampMs: _ms));
                            Queue(new InputEvent(InputKind.KeyUp, default, 0, vk, mods, TimestampMs: _ms));
                            RunFrames(1);
                        }
                        return Settled(id, name, a);
                    }
                case Inspect.Verb.Type:
                    {
                        string text = a.Str("text");
                        // `key=` (or x, y): press the box first, as a user puts the caret in it (the Settings page's `settings:search`).
                        bool aimed = a.Has("key") || a.Has("x");
                        Aim aim = default;
                        if (aimed)
                        {
                            if (!TryAim(id, name, a, wheel: false, out aim, out string refusal)) return refusal;
                            Point2 p = aim.Point;
                            Move(p);
                            RunFrames(1);
                            _hit = HitKey(p);
                            Queue(new InputEvent(InputKind.PointerDown, p, 0, 0, KeyModifiers.None, TimestampMs: _ms));
                            RunFrames(1);
                            Queue(new InputEvent(InputKind.PointerUp, p, 0, 0, KeyModifiers.None, TimestampMs: _ms + 50));
                            RunFrames(1);
                        }
                        foreach (char c in text) Queue(new InputEvent(InputKind.Char, default, 0, c, TimestampMs: _ms));
                        RunFrames(1);
                        return Settled(id, name, a, w =>
                        {
                            w.WriteNumber("chars", text.Length);
                            if (aimed) WriteAim(w, in aim);
                        });
                    }
                case Inspect.Verb.Scroll:
                    {
                        if (!TryAim(id, name, a, wheel: true, out Aim aim, out string refusal)) return refusal;
                        Point2 p = aim.Point;
                        float dy = a.Float("dy", 3f), dx = a.Float("dx", 0f);
                        Move(p);
                        RunFrames(1);
                        _hit = WheelKey(p, horizontal: dy == 0f && dx != 0f);   // what the wheel goes to: a scroller, not a click target
                        var wheel = new ScrollInputEvent(ScrollSource.MouseWheel, ScrollGesture.Notch, 0, p, dx, dy, 0, KeyModifiers.None);
                        Queue(InputEvent.ForScroll(in wheel, timestampMs: _ms));
                        if (!Tracing(a)) RunFrames(1);   // `trace=N` starts at the frame the notch lands on
                        return Settled(id, name, a, traceScroll: aim.Key ?? "main", body: w =>
                        {
                            WriteAim(w, in aim);
                            if (aim.Node.IsNull || !shell.Host.Scene.IsLive(aim.Node)) return;
                            NodeHandle viewport = ScrollUnder(shell.Host.Scene, aim.Node);
                            if (viewport.IsNull || !shell.Host.Scene.TryGetScroll(viewport, out ScrollState s)) return;
                            w.WriteStartObject("scroll");
                            Inspect.Reply.Num(w, "offset", (float)s.Offset);
                            Inspect.Reply.Num(w, "max", s.MaxOffset);
                            w.WriteEndObject();
                        });
                    }
                case Inspect.Verb.Play:
                    {
                        string uri = a.Str("uri");
                        // `remote=<name>|off`: the output turns remote (or local again) on the live mount, as a Connect transfer does while playing;
                        // without a uri only the output changes.
                        if (a.Has("remote"))
                        {
                            string remote = a.Str("remote");
                            Wavee.Theming.InspectSwitches.RemoteDevice = remote.Length == 0 || string.Equals(remote, "off", StringComparison.OrdinalIgnoreCase) ? null : remote;
                            if (uri.Length == 0)
                            {
                                if (a.Has("format")) Playback.StageFormat(a.Str("format"));
                                RunFrames(2);
                                return Settled(id, name, a, w => w.WriteString("remote", Wavee.Theming.InspectSwitches.RemoteDevice ?? "off"));
                            }
                        }
                        // `format=<badge>` without a uri: the playing load reports that badge now (a lossless stream on the live mount).
                        if (uri.Length == 0 && a.Has("format"))
                        {
                            Playback.StageFormat(a.Str("format"));
                            RunFrames(2);
                            return Settled(id, name, a, w => w.WriteString("format", a.Str("format")));
                        }
                        // `context=<uri>`: the rows play IN that context (a playlist, an album), as a row click on its page does, so what names the
                        // context (the stage's "playing from …" line) has one
                        EntityId contextId = default;
                        if (a.Has("context") && !EntityId.TryParse(a.Str("context").AsSpan(), out contextId)) return Inspect.Reply.Fail(id, name, "context wants a spotify: uri, not '" + a.Str("context") + "'");
                        if (!InspectKit.Play(uri, Math.Max(0, a.Int("fromMs", 0)), a.Int("next", 0), agoMin: a.Int("ago", 0), context: contextId, at: a.Int("at", 0), cold: a.Int("cold", 0))) return Inspect.Reply.Fail(id, name, "play wants a spotify:track|episode uri, not '" + uri + "'");
                        RunFrames(2);
                        // The load opens on the audio chain on the wall clock, which a frame-counted settle can outrun (the reply then read the bar and the
                        // rows before the track played: no playing row, no lyrics button). Wait for it to land first; `phase` says where it stands.
                        long before = _frames;
                        string phase = AwaitPlaybackLoad(PlayLoadBudgetMs);
                        long loadFrames = _frames - before;
                        // After the load landed, so the fake open's own "OGG 320" cannot overwrite it.
                        if (a.Has("format")) { Playback.StageFormat(a.Str("format")); RunFrames(2); }
                        return Settled(id, name, a, w => { w.WriteString("uri", uri); w.WriteString("phase", phase); w.WriteNumber("loadFrames", loadFrames); });
                    }
                case Inspect.Verb.Dialog:
                    {
                        // `dialog {kind}`: opens over the CURRENT page, never navigating: crash | hang (the crash prompt over a made-up bundle) and lightbox (the artist
                        // gallery's lightbox over bundled photographs) through the shell's own overlay host (the one App.BindOverlayServices hands Track.DrawerOverlay
                        // on every mount), report (Report a problem) through its own chrome. A developer's probe; `esc` closes it. The reply's `over` names the page
                        // underneath.
                        string kind = a.Str("kind").ToLowerInvariant();
                        if (kind is not ("crash" or "hang" or "report" or "lightbox" or "rename" or "signin")) return Inspect.Reply.Fail(id, name, "dialog wants kind=crash|hang|report|lightbox|rename|signin, not '" + kind + "'");
                        if (kind == "report") Feedback.Open(Feedback.ReportKind.Bug);
                        // signin: the sign-in door a signed-out profile opens (offline plan 10.10, run V17), which the --fake host never mounts. Stage the network
                        // first (`state kind=net value=offline account=signin`) to see its offline face. The host's wire is refused for the process, so a code it
                        // asks for once online fails in place; `code=staged` shows a made-up live pairing code instead (in memory, no thread, no request).
                        else if (kind == "signin")
                        {
                            var overlay = Track.DrawerOverlay;
                            if (Controls.IsNullOverlay(overlay)) return Inspect.Reply.Fail(id, name, "the shell's overlay host is not bound yet (run frames 30 and try again)");
                            string code = a.Str("code", "none").ToLowerInvariant();
                            if (code is not ("none" or "staged")) return Inspect.Reply.Fail(id, name, "dialog kind=signin wants code=none|staged, not '" + code + "'");
                            Setup.OpenSignInForInspect(overlay, code == "staged");
                        }
                        else
                        {
                            var overlay = Track.DrawerOverlay;
                            if (Controls.IsNullOverlay(overlay)) return Inspect.Reply.Fail(id, name, "the shell's overlay host is not bound yet (run frames 30 and try again)");
                            // lightbox: the artist gallery's lightbox over the bundled photographs, the bright one first (text and chrome over a photograph)
                            if (kind == "lightbox") Artist.GalleryOpen(overlay, LightboxPhotos(), 0);
                            // rename: "Your files and Spotify" phase 2's Rename dialog on the spotify-match versions fixture's copy (LocalLink.Fixture.cs)
                            else if (kind == "rename")
                            {
                                if (LocalLink.FixtureCopy == 0) return Inspect.Reply.Fail(id, name, "dialog kind=rename wants state kind=spotify-match value=versions first");
                                LocalLinkPage.OpenRename(LocalLink.FixtureCopy, overlay);
                            }
                            else Crash.OpenFakePrompt(overlay, kind == "hang" ? Crash.Kind.Hang : Crash.Kind.Managed);
                        }
                        RunFrames(40);
                        string over = RouteText();
                        return Settled(id, name, a, w =>
                        {
                            w.WriteString("kind", kind);
                            w.WriteString("over", over);
                        });
                    }
                case Inspect.Verb.State:
                    {
                        // `state {kind}`: the page region shows a state of its own in place of the page (empty, nomatch, error, offline; `none` puts the page back; `loading` opens a
                        // search for a query the fake catalogue never answers, so its skeleton stays). The states are the shared vacancy, so a theme's picture of it can be rendered.
                        string kind = a.Str("kind").ToLowerInvariant();
                        BeforeState(shell);
                        if (a.Has("page")) return PageState(id, name, a, kind, shell);
                        // The AI lyrics settings card in each of its states, staged without the module (Diagnostics.Inspect.AiLyrics.cs).
                        if (kind == "ai") return AiState(id, name, a);
                        // The Playback settings' runtime card in each of its shapes, staged without a runtime (Diagnostics.Inspect.Runtime.cs).
                        if (kind == "runtime") return RuntimeState(id, name, a);
                        // The video's screen cannot (or again can) carry HDCP: the guard's verdict without a real screen (Diagnostics.Inspect.Hdcp.cs).
                        if (kind == "hdcp") return HdcpState(id, name, a);
                        // The local library's music folders seeded in memory (#240 §5; Diagnostics.Inspect.LocalScan.cs).
                        if (kind == "music-folders") return MusicFoldersState(id, name, a);
                        if (kind == "local-peek") return LocalPeekState(id, name, a);
                        // "Your files and Spotify" (#240 phase 1): the index, the fake catalogue's albums as files, and the matcher run over them.
                        if (kind == "spotify-match") return SpotifyMatchState(id, name, a);
                        if (kind == "linked-video") return LinkedVideoState(id, name, a);
                        // The connectivity state staged in place of the fold (offline plan 11.1; Diagnostics.Inspect.Net.cs).
                        if (kind == "net") return NetStateVerb(id, name, a);
                        // How long ago the open page last answered, staged (offline plan 6.3, 10.4, run V8; Diagnostics.Inspect.Stale.cs).
                        if (kind == "stale") return StaleState(id, name, a);
                        // A made-up Downloads board through Transfers.Stage, no engine (transfer plan 13.1; Diagnostics.Inspect.Downloads.cs).
                        if (kind == "downloads") return DownloadsState(id, name, a);
                        // A detail page's header unknown in place (an artist's: its chart rows still in flight), then its landing (Entities.Fake.Cold.cs, audit B7 r2).
                        if (kind == "head")
                        {
                            string uri = a.Str("uri");
                            string keep = a.Str("keep");
                            if (keep.Length > 0 && keep != "card") return Inspect.Reply.Fail(id, name, "state kind=head keep= takes card (the title and the cover a card stages), not '" + keep + "'");
                            if (!Entities.StageHead(uri, artistOverview: a.Has("answer"), keepCard: keep == "card")) return Inspect.Reply.Fail(id, name, "state kind=head wants uri=<an album, playlist, show, episode or artist the fake holds>, not '" + uri + "'");
                            InspectKit.ColdStaged = true;   // the next mount puts the header back
                            // answer=hold: the page's own ask for its head goes through the real fetch layer and is held by a scripted transport
                            // (Entities.Fake.Answer.cs), for `head-land answer=` to settle.
                            if (a.Has("answer") && !Entities.BeginScripted(uri))
                                return Inspect.Reply.Fail(id, name, "state kind=head answer= wants an album, playlist, show, episode or artist the fake holds");
                            // go=false stages it where the listener is, so a card click opens the page the way a listener does (its cover's flight).
                            if (a.Bool("go", true)) Wavee.Shell.GoTo(Wavee.Shell.For(EntityUri.Parse(uri)));
                            if (!a.Has("trace") && a.Bool("settle", true)) RunFrames(30);
                            return Settled(id, name, a, w =>
                            {
                                w.WriteString("kind", kind);
                                w.WriteString("uri", uri);
                                if (a.Has("answer")) w.WriteNumber("held", Entities.ScriptedHeld);
                                AfterState(w, shell, kind);
                            }, loops: InspectKit.LoopMode.Skeletons);
                        }
                        if (kind == "head-land")
                        {
                            string word = a.Has("answer") ? a.Str("answer").ToLowerInvariant() : "fill";
                            if (Entities.ScriptedAnswerOf(word) is not { } answer)
                                return Inspect.Reply.Fail(id, name, "state kind=head-land answer= wants fill|omit|unfilled|fail|cancel, not '" + word + "'");
                            string partWord = a.Has("part") ? a.Str("part").ToLowerInvariant() : "";
                            if (Entities.HeadPartOf(partWord) is not { } part)
                                return Inspect.Reply.Fail(id, name, "state kind=head-land part= wants all|overview|cards, not '" + partWord + "'");
                            // cards=N (with part=overview): the release cards land N frames after the overview, inside this verb's trace (or before its settle).
                            int cardsAfter = part == Entities.HeadPart.Overview && a.Has("cards") ? a.Int("cards", 3) : -1;
                            int settled = Entities.LandScripted(answer, part);
                            if (cardsAfter >= 0 && !a.Has("trace"))
                            {
                                RunFrames(cardsAfter);
                                Entities.LandScripted(answer, Entities.HeadPart.Cards);
                                cardsAfter = -1;
                            }
                            if (!a.Has("trace") && a.Bool("settle", true)) RunFrames(30);
                            if (cardsAfter >= 0) _traceFrameHook = f => { if (f == cardsAfter) Entities.LandScripted(answer, Entities.HeadPart.Cards); };
                            try
                            {
                                return Settled(id, name, a, w =>
                                {
                                    w.WriteString("kind", kind);
                                    w.WriteString("answer", word);
                                    if (partWord.Length > 0) w.WriteString("part", partWord);
                                    w.WriteNumber("settled", settled);
                                    w.WriteNumber("held", Entities.ScriptedHeld);
                                    AfterState(w, shell, kind);
                                });
                            }
                            finally { _traceFrameHook = null; }
                        }
                        if (!Shell.SetInspectState(kind)) return Inspect.Reply.Fail(id, name, "state wants kind=" + string.Join("|", Inspect.StateKinds) + ", not '" + kind + "'");
                        if (kind.StartsWith("cold-", StringComparison.Ordinal)) InspectKit.ColdStaged = true;   // the next mount puts the cold playlist back
                        // A traced (or unsettled) state shows its own frames from the first: 30 frames run first hid a staged landing from its trace (audit B7 r2).
                        if (!a.Has("trace") && a.Bool("settle", true)) RunFrames(30);
                        // A loading or cold state's skeleton IS the picture: its settle stops on the shimmer unless `loops` says otherwise.
                        bool skeleton = kind == "loading" || kind.StartsWith("cold-", StringComparison.Ordinal);
                        return Settled(id, name, a, w => { w.WriteString("kind", kind); AfterState(w, shell, kind); },
                            loops: skeleton ? InspectKit.LoopMode.Skeletons : InspectKit.LoopMode.Ignore);
                    }
                case Inspect.Verb.Find:
                    {
                        // `find <key>` is exact; a prefix says so (`find prefix=zune-band-`).
                        string key = a.Str("key"), prefix = a.Str("prefix");
                        if (key.Length == 0 && !a.Has("prefix")) return Inspect.Reply.Fail(id, name, "find wants a key (exact) or prefix=");
                        bool visibleOnly = a.Bool("visibleOnly", false);
                        int depth = a.Int("depth", int.MaxValue);
                        return Inspect.Reply.Ok(id, name, w => InspectDump.WriteFind(w, shell, key, prefix, visibleOnly, depth));
                    }
                case Inspect.Verb.Dump:
                    return Dump(id, name, a, shell);
                case Inspect.Verb.Render:
                    return Render(id, name, a, shell);
                case Inspect.Verb.Lint:
                    return Lint(id, name, a, shell);
                case Inspect.Verb.Trace:
                    return Trace(id, name, a, shell);
                case Inspect.Verb.Drag:
                    return Drag(id, name, a);
                case Inspect.Verb.Home:
                    return Home(id, name, a);
                case Inspect.Verb.Hold:
                    return Hold(id, name, a);
                case Inspect.Verb.Focus:
                    return Focus(id, name, a);
                case Inspect.Verb.Window:
                    return Window(id, name, a, shell);
                case Inspect.Verb.Film:
                    return Film(id, name, a, shell);
                case Inspect.Verb.Pointer:
                    return Pointer(id, name, a);
            }
            return Inspect.Reply.Fail(id, name, "verb not handled");
        }

        /// <summary>`state kind=loading|empty page=<p>`: a page's OWN loading or empty state, not the shared vacancy. A library tab (`library` is
        /// albums) or Liked Songs (`liked`) stages the account's relations behind it (Entities.Fake.Shelves.cs: Unknown, or Complete with no rows) and opens the tab; `show`
        /// and `episode` open a fixture in that state: the pending show and episode (`shzzqx`, `epzzqx`: the fake never answers them) and the show
        /// with no episodes (`sh8`); `podcast-pane` lists that show first in Library > Podcasts, for its episode list's state. The next mount puts the shelves back.</summary>
        string PageState(int id, string name, Inspect.Args a, string kind, Shell.HeadlessShell shell)
        {
            if (kind is not ("loading" or "empty")) return Inspect.Reply.Fail(id, name, "page= takes kind=loading or kind=empty, not '" + kind + "'");
            bool loading = kind == "loading";
            string page = a.Str("page").ToLowerInvariant();
            if (page == "library") page = "albums";
            Shell.SetInspectState("none");   // the shared vacancy off: the page draws its own state
            Shell.Route route;
            switch (page)
            {
                case "albums" or "artists" or "podcasts" or "audiobooks" or "liked":
                    if (!Entities.StageLibraryShelf(page, loading)) return Inspect.Reply.Fail(id, name, "the account has no library rows to stage");
                    route = Wavee.Shell.Parse(page);
                    break;
                case "show":
                    route = Wavee.Shell.For(EntityUri.Parse(loading ? "spotify:show:shzzqx" : "spotify:show:sh8"));
                    break;
                case "podcast-pane":
                    // Library > Podcasts with the pending show (loading) or the show with no episodes (empty) listed first: click it to see its episode list's state.
                    if (Entities.StageShowPick(loading).Length == 0) return Inspect.Reply.Fail(id, name, "the account has no library rows to stage");
                    route = Wavee.Shell.Parse("podcasts");
                    break;
                case "episode":
                    if (!loading) return Inspect.Reply.Fail(id, name, "an episode page has no empty state (kind=loading, or the shared kind=error)");
                    route = Wavee.Shell.For(EntityUri.Parse("spotify:episode:epzzqx"));
                    break;
                default:
                    return Inspect.Reply.Fail(id, name, "page is library|albums|artists|podcasts|audiobooks|liked|show|episode|podcast-pane, not '" + page + "'");
            }
            Wavee.Shell.GoTo(route);
            RunFrames(30);
            return Settled(id, name, a, w => { w.WriteString("kind", kind); w.WriteString("page", page); AfterState(w, shell, kind); },
                loops: loading ? InspectKit.LoopMode.Skeletons : InspectKit.LoopMode.Ignore);
        }

        /// <summary>`help` (the verbs and their summaries), `help verb=<name>` (one verb's args, defaults, choices and example) or
        /// `help schema=json` (the whole verb table): all from the table in Diagnostics.Inspect.Protocol.cs.</summary>
        static string Help(int id, string name, Inspect.Args a)
        {
            if (a.Has("schema"))
            {
                string schema = a.Str("schema");
                if (schema != "json") return Inspect.Reply.Fail(id, name, "schema is json, not '" + schema + "'");
                return Inspect.Reply.Ok(id, name, Inspect.WriteSchema);
            }
            if (!a.Has("verb")) return Inspect.Reply.Ok(id, name, Inspect.WriteHelpIndex);
            string verb = a.Str("verb");
            if (Inspect.SpecNamed(verb) is not { } spec)
            {
                string? near = null;
                int best = 3;
                foreach (string v in Inspect.VerbNames)
                {
                    int d = Inspect.EditDistance(verb.ToLowerInvariant(), v);
                    if (d < best) { best = d; near = v; }
                }
                return Inspect.Reply.Fail(id, name, "unknown verb '" + verb + "'" + (near is null ? " (help lists them)" : " (did you mean '" + near + "'?)"));
            }
            return Inspect.Reply.Ok(id, name, w => Inspect.WriteVerb(w, spec));
        }

        /// <summary>`render {path, scale?, alpha?}`: the offscreen surface's frame as a PNG (flattened over the window background
        /// unless `alpha=true`). A `scale` other than the mount's re-renders at it and puts the mount's back after.</summary>
        string Render(int id, string name, Inspect.Args a, Shell.HeadlessShell shell)
        {
            string path = a.Str("path");
            if (path.Length == 0) return Inspect.Reply.Fail(id, name, "render wants a path (.png)");
            if (_surface is not { } surface)
            {
                string why = "offscreen capture unavailable on this mount: " + _devices;
                return Inspect.Reply.Fail(id, name, why, w => w.WriteString("why", why));
            }
            string full = Path.GetFullPath(path);
            string? dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            float zoom = Math.Max(0.01f, shell.Window.Zoom);
            float mountScale = shell.Window.Scale / zoom;
            float scale = a.Float("scale", mountScale);
            if (!(scale > 0f && scale <= 4f)) return Inspect.Reply.Fail(id, name, "0 < scale <= 4");
            var sizeDip = new Size2(shell.Window.ClientSizePx.Width / mountScale, shell.Window.ClientSizePx.Height / mountScale);
            bool rescaled = MathF.Abs(scale - mountScale) > 0.001f;
            if (rescaled) { surface.Resize(sizeDip, scale); Settle(a.Int("max", 600)); }
            Size2 px = surface.SizePx;
            try
            {
                RunFrames(1);   // a frame presented at rest: the capture reads the last presented frame
                if (a.Bool("alpha", false)) surface.WritePng(full);
                else surface.WritePng(full, Tok.T.WindowBackground);
            }
            finally
            {
                if (rescaled) { surface.Resize(sizeDip, mountScale); Settle(a.Int("max", 600)); }
            }
            return Inspect.Reply.Ok(id, name, w =>
            {
                w.WriteString("path", full);
                w.WriteNumber("widthPx", (int)px.Width);
                w.WriteNumber("heightPx", (int)px.Height);
                Inspect.Reply.Num(w, "scale", scale);
                w.WriteString("devices", _devices);
            });
        }

        // ── mount, navigation, theme, options ───────────────────────────────────────────────────────────────────────

        string Mount(int id, string name, Inspect.Args a)
        {
            float w0 = a.Float("w", 1180f), h0 = a.Float("h", 760f);
            if (!MountShell(a, w0, h0, out string error, out bool mounted)) return Inspect.Reply.Fail(id, name, error, mounted ? WriteMountFacts : null);
            LandHomeDoc(a);   // Diagnostics.Inspect.Home.cs: a homedoc whose state needs the mounted board (gonepin)
            return Settled(id, name, a, WriteMountFacts);
        }

        /// <summary>The body of `mount` (and of a `crossing` that has nothing mounted): validate the args, replace the mount, navigate. False with
        /// <paramref name="error"/> on a bad arg or an unknown route; <paramref name="mounted"/> says whether a mount is up after the failure.</summary>
        bool MountShell(Inspect.Args a, float w0, float h0, out string error, out bool mounted)
        {
            error = "";
            mounted = false;
            float scale = a.Float("scale", 1f);
            if (!(w0 >= 1f && h0 >= 1f && scale > 0f && scale <= 4f)) { error = "mount wants w, h (DIP) and 0 < scale <= 4"; return false; }
            ThemeKind? kind = null;
            if (a.Has("kind"))
            {
                string k = a.Str("kind").ToLowerInvariant();
                if (k is not ("dark" or "light")) { error = "kind is dark or light"; return false; }
                kind = k == "light" ? ThemeKind.Light : ThemeKind.Dark;
            }
            string theme = a.Str("theme", InspectKit.ActiveThemeId).ToLowerInvariant();
            if (!InspectKit.IsShipped(theme)) { error = "unknown theme '" + theme + "' (" + string.Join("|", InspectKit.ThemeIds) + ")"; return false; }

            Unmount();
            ClearLeaks(a.Bool("keepRoute", false));
            if (!a.Bool("keepRoute", false)) Wavee.Shell.Headless.ResetNavigation();
            // `setup=true` mounts a first run: the pending marker is armed in the (in-memory, `--fake`) store and the wizard's boot decision is taken again, so its plate opens on the mount.
            // `setup=update` mounts an EXISTING install on the first launch after the update that brought the usage count: setup completed, the terms
            // accepted, signed in, the count's policy not accepted yet. The wizard opens on its Terms page with "What changed" (a terms re-arm).
            if (a.Str("setup") == "update")
            {
                Platform.Settings.Set(Platform.Keys.SetupCompleted, true);
                Platform.Settings.Set(Platform.Keys.TermsAcceptedVersion, Setup.Gating.TermsVersion);
                Platform.Settings.Set(Platform.Keys.UsageAcceptedVersion, 0);
                Platform.Settings.Set(Platform.Keys.SetupPending, true);
                Setup.Wizard.ResetForTests();
                Setup.Wizard.Boot(Platform.Settings, true);
            }
            else if (a.Bool("setup", false) || a.Str("setup") is "signin" or "theme")
            {
                Platform.Settings.Set(Platform.Keys.SetupPending, true);
                Platform.Settings.Set(Platform.Keys.SetupCompleted, false);
                Platform.Settings.Set(Platform.Keys.TermsAcceptedVersion, 0);
                Platform.Settings.Set(Platform.Keys.UsageAcceptedVersion, 0);
                Setup.Wizard.ResetForTests();
                Setup.Wizard.Boot(Platform.Settings, false);
                // `setup=signin` starts on the sign-in page (step 2) instead of the terms, `setup=theme` on the theme page (step 3: the picker and the active
                // theme's options; a headless run cannot sign in to pass step 2).
                if (Setup.Wizard.Due is { } due && a.Str("setup") is "signin" or "theme")
                    due.Page.Value = a.Str("setup") == "theme" ? Setup.WizardPage.Theme : Setup.WizardPage.SignIn;
            }
            InspectKit.ActivateTheme(theme, kind ?? Tok.Theme);
            // `home=<fixture>`: the Home subjects re-seeded from that fixture; every mount names one (default mock), so a previous mount's never leaks.
            if (!Entities.StageHomeFixture(a.Str("home", "mock"))) { error = "home fixture '" + a.Str("home", "mock") + "' is not bundled"; return false; }
            // `rootlist=<fixture>`: the account's playlists (base: the seed's seven; long: 52, the playlists pivot's "many"); every mount names one (default base).
            if (!Entities.StageRootlistFixture(a.Str("rootlist", "base"))) { error = "rootlist fixture '" + a.Str("rootlist", "base") + "' is not staged"; return false; }
            // `recents=<fixture>`: the account's recents (mock: the seed; history / fortnight: dated off the wall clock; empty); every mount names one (default mock).
            if (!Entities.StageRecentsFixture(a.Str("recents", "mock"))) { error = "recents fixture '" + a.Str("recents", "mock") + "' is not staged"; return false; }
            if (!StageHome(a, out error)) return false;   // Diagnostics.Inspect.Home.cs: homedoc= (over the fixture's answer)
            string gpu = a.Str("gpu", "hardware").ToLowerInvariant();   // hardware falls back to WARP on a machine without an adapter (D3D12Device.InitDevice)
            if (gpu is not ("warp" or "hardware" or "none")) { error = "gpu is warp, hardware or none"; return false; }
            if (!StagePrefs(a, out error)) return false;
            if (!BarPrefs(a, out error)) return false;
            // `grade=hue`: every cover grades to a hue taken from its uri (the fake catalogue's covers are local files the provider cannot grade), so a surface that tints
            // from the playing cover renders in colour offline
            // `grade=grey`: every cover grades to a hueless grey (a black-and-white cover), so the surfaces that tint from it show their no-hue arm
            Palette.SchemeSeam = a.Str("grade").ToLowerInvariant() switch
            {
                "hue" => static (uri, light) => { var g = InspectKit.GradeOf(uri); return light ? g.Light : g.Dark; },
                "grey" or "gray" => static (_, light) => light ? InspectKit.GreyScheme.Light : InspectKit.GreyScheme.Dark,
                // `grade=greynow`: the playing track's cover is grey, every other cover takes its hue (a tinted page beside a black-and-white cover)
                "greynow" => static (uri, light) =>
                {
                    var g = string.Equals(uri, Wavee.Rail.NowArtUrl(), StringComparison.Ordinal) ? InspectKit.GreyScheme : InspectKit.GradeOf(uri);
                    return light ? g.Light : g.Dark;
                },
                // `grade=dark|teal|white|yellow`: every cover is that one colour (InspectKit.NamedCover): the cover-tinted grounds at their extremes
                "dark" or "teal" or "white" or "yellow" when InspectKit.NamedCover(a.Str("grade").ToLowerInvariant()) is { } named
                    => (_, light) => light ? named.Light : named.Dark,
                _ => null,
            };
            string images = a.Str("images", "fake").ToLowerInvariant();
            if (images is not ("fake" or "real")) { error = "images is fake or real"; return false; }
            string motion = a.Str("motion", "full").ToLowerInvariant();
            if (motion is not ("full" or "reduced")) { error = "motion is full or reduced"; return false; }
            FluentGpu.Dsl.Motion.ReducedMotion = motion == "reduced";   // the OS setting a headless server never reads; every mount sets it
            string materials = a.Str("materials", "on").ToLowerInvariant();
            if (materials is not ("on" or "off")) { error = "materials is on or off"; return false; }
            // The one switch the engine reads for "no acrylic" besides the OS's two (Materials.AcrylicEnabled); every mount sets it.
            FluentGpu.Dsl.Materials.EnergySaver = materials == "off";
            float dt = a.Float("dt", 16f);
            if (!(dt >= 1f && dt <= 100f)) { error = "dt is 1..100 ms"; return false; }
            _dtMs = dt;   // `perf`'s default budget (Diagnostics.Inspect.Perf.cs)
            // `mini=1` (#197): the mini player window's content ALONE at w x h (its shape follows the size), `face=<0..7>` its face. The
            // mini player reads as open, so its animated faces run as they do in the window.
            // `deskW`/`deskH`: the window sits at the bottom-right corner of a screen that size, so its menus (which escape the window into
            // popups over the screen) render where they open.
            bool mini = a.Has("mini") && a.Str("mini") != "false";
            MiniPlayer.InspectMount(mini, a.Has("face") ? (int)a.Float("face", 0f) : -1);
            float deskW = a.Float("deskW", 0f), deskH = a.Float("deskH", 0f);
            bool desk = mini && deskW >= w0 && deskH >= h0 && deskW > 0f;
            _shell = MountOn(desk ? deskW : w0, desk ? deskH : h0, scale, gpu, images == "real", dt,
                mini ? (desk ? MiniPlayer.InspectDesk(new Size2(w0, h0)) : MiniPlayer.InspectContent) : null);
            _frames++;
            _mounts++;
            mounted = true;
            Wavee.HomeUi.ShelfPreview.RealInTestHost = a.Str("media") == "real";   // the shelf's real Media Foundation players (the gpulock lane only)
            if (a.Str("media") == "fake")   // Diagnostics.Inspect.Media.cs: the fake video and audio source, before anything opens a player
                _fakeMedia = new FakeMedia(_shell.Host, a.Int("mediaOpenMs", 120), a.Float("mediaStartCostMs", 0f), a.Float("mediaFrameCostMs", 0f),
                    a.Int("mediaFailMs", 0));
            Wavee.HomeUi.PreviewAudio.ResetForMount();   // the profile's preview sound, no claim, no duck, fresh counters
            if (a.Has("route") || a.Has("uri") || a.Has("deeplink"))
            {
                if (!Navigate(a, out error)) return false;
            }
            // `video=fullscreen|docked|floating` puts the video SURFACE up with a fake track playing: the placement is committed as if the track had a video (no frames are decoded offline: the
            // chrome, the controls and the placement menu are what draw, over the empty picture).
            Wavee.Theming.InspectSwitches.HoverChromeAtRest = string.Equals(a.Str("chrome"), "shown", StringComparison.OrdinalIgnoreCase);
            if (a.Has("video"))
            {
                // The rich album's first row (tr26) has a music video (`TrackFlags.HasVideo`), so the play bar offers its video split and placement menu.
                string seekPreview = a.Str("seekPreview").ToLowerInvariant();
                // `seekPreview=episode` plays an episode with chapters instead: the rail's tip then carries the picture AND the chapter.
                InspectKit.Play(seekPreview == "episode" ? InspectKit.ChapterEpisodeUri : InspectKit.VideoTrackUri, a.Int("fromMs", 74_000));
                RunFrames(30);
                Wavee.Video.State.FoldAvailability(true);
                Wavee.Video.State.OpenAt(a.Str("video").ToLowerInvariant() switch
                {
                    "docked" => Wavee.Video.SurfacePlacement.Docked,
                    "floating" or "pip" => Wavee.Video.SurfacePlacement.Floating,
                    _ => Wavee.Video.SurfacePlacement.Fullscreen,
                });
                // `player=fake` binds an idle engine player (no source, no frames) so the presenter and its transport mount as they do while a video plays.
                string join = a.Str("join").ToLowerInvariant();
                if (string.Equals(a.Str("player"), "scripted", StringComparison.OrdinalIgnoreCase))
                {
                    // `player=scripted`: a real MediaPlayer over a scripted session that follows the deck: every video track the deck
                    // lands on is a fresh open on the SAME player (an in-place switch), with metadata, a first frame and a play intent.
                    _scriptedVideo = new ScriptedVideo(_shell!.Host, a.Int("videoOpenMs", ScriptedVideo.DefaultOpenMs));
                    _fakePlayer = _scriptedVideo.Player;
                    Playback.Video.Player.Value = new Playback.Video.Binding(_fakePlayer, 1);
                    _scriptedVideo.Follow();
                }
                else if (string.Equals(a.Str("player"), "fake", StringComparison.OrdinalIgnoreCase) || join == "poster")
                {
                    _fakePlayer = FluentGpu.Media.MediaPlayer.Create();
                    Playback.Video.Player.Value = new Playback.Video.Binding(_fakePlayer, 1);
                }
                // `seekPreview=on`: publish a source that carries seek sheets (the fixture's, read from files beside the exe), so the rails' tip
                // shows the picture under the pointer as it does over a real video.
                if (seekPreview is "on" or "episode")
                    Playback.Video.Source.Value = InspectKit.SeekPreviewSource();
                // `seekManifest=<file>`: the sheets a captured manifest names, fetched for real (the one thing a mount lets through the wire).
                if (a.Has("seekManifest") && InspectKit.SeekManifestSource(a.Str("seekManifest")) is { } captured)
                    Playback.Video.Source.Value = captured;
                // `join=`: the host's switch phase as its events would leave it (`Video.JoinNow` folds it): poster = a player bound and no join in
                // flight (the artwork alone), working = a join still in flight past the budget (the ring), failed = the join failed (the fault line).
                if (join.Length > 0)
                    Playback.Video.Phase.Value = join switch
                    {
                        "failed" => Playback.Video.SwitchPhase.Failed,
                        "working" => Playback.Video.SwitchPhase.Resolving,
                        _ => Playback.Video.SwitchPhase.Idle,
                    };
            }
            // `stage=video` opens the stage at the mount (on the picture when a video is up and the theme draws Video mode).
            if (IsStageVideo(a))
            {
                Stage.Open(null, "inspect.mount");
                RunFrames(30);
            }
            // `feedback=bug|feature` opens the report form over the page (the surface the settings' About links open).
            if (a.Has("feedback"))
                Feedback.Open(string.Equals(a.Str("feedback"), "feature", StringComparison.OrdinalIgnoreCase) ? Feedback.ReportKind.Feature : Feedback.ReportKind.Bug);
            NudgeResetForMount();   // Diagnostics.Inspect.Nudge.cs: the rate/star nudge back to the `fresh` fixture on the inspector seams
            return true;
        }

        /// <summary>What one mount must not inherit from the last (`mount` and `reset`, once a mount has run: before that the boot's own
        /// state is the fresh one): the `state` vacancy (a static probe signal, Shell.UI.cs), the cold playlist a `state kind=cold-*`
        /// staged, the fullscreen stage (a static signal too: left up, its looping art kept the next mount from ever settling), the video
        /// surface a `video=` mount opened and the fake player it bound (`InspectKit.ResetVideo`), the tab workspace (unless <paramref name="keepRoute"/>), playback as the boot left it (`InspectKit.ResetPlayback`: the boot's deck and
        /// queue, the play log emptied), and every theme's option values (unless `option` set one with nothing mounted, for this mount;
        /// <paramref name="keepOptions"/> false forgets them anyway: `reset`). Not every static: a fresh process is the only full reset,
        /// and `status` counts `mounts` so a reused server shows.</summary>
        void ClearLeaks(bool keepRoute, bool keepOptions = true)
        {
            bool optionsForNext = _optionsForNext && keepOptions;
            _optionsForNext = false;
            RestoreSettings();   // the app settings `setting` wrote on the last mount (kept when written for this one)
            RestoreHints();      // a `hint show` forced its hint for one mount
            if (_mounts == 0) return;
            Wavee.Shell.SetInspectState("none");
            InspectKit.RestoreColdPlaylist();
            RestoreAiLyrics();   // a `state kind=ai` staged the AI lyrics card
            RestoreRuntime();    // a `state kind=runtime` staged the Playback runtime card
            Wavee.Video.Hdcp.InspectReset();   // a `state kind=hdcp` blocked the video's screen
            RestoreNet();        // a `state kind=net` staged a connectivity state
            RestoreStale();      // a `state kind=stale` staged a page's age
            RestoreDownloads();  // a `state kind=downloads` staged a Downloads board
            RestoreOutbox();     // an `outbox do=` put the outbox in memory mode on the fixture
            Entities.RestoreStagedShelves();   // a `state page=<library tab>` staged the account's relations
            Stage.Close(null, "inspect-mount");
            if (!keepRoute) InspectKit.ResetTabs();
            _scriptedVideo?.Dispose();
            _scriptedVideo = null;
            _fakeMedia?.Dispose();
            _fakeMedia = null;
            Wavee.HomeUi.ShelfPreview.RealInTestHost = false;
            InspectKit.ResetVideo(_fakePlayer);
            _fakePlayer = null;
            InspectKit.ResetPlayback();
            InspectKit.EndVideoJoins();   // after the reset: the parked resolves answer a reducer that plays no video any more
            if (!optionsForNext) InspectKit.ForgetThemeOptions();   // the mount's ActivateTheme then reads the defaults
        }

        /// <summary>`mount marquee=on|off remote=<name> panelW=<dip> lyrics=word|line`, set before the mount: the app's marquee setting (Settings > Appearance), a remote output
        /// the play bar says it is playing on (`--fake` has no Connect cluster; without `remote` the real roster decides again), the side panel's stored
        /// width (clamped to the theme's drag range when the panel opens), and the shape the fake lyrics answer in (word: word-synced, the default;
        /// line: line-synced, no word timing; every mount sets it, and a change empties the lyrics store so each track is answered again).</summary>
        static bool BarPrefs(Inspect.Args a, out string error)
        {
            error = "";
            string lyrics = a.Str("lyrics", "word").ToLowerInvariant();
            if (lyrics is not ("word" or "line")) { error = "lyrics is word or line"; return false; }
            if (Lyrics.Fixtures.LineSynced != (lyrics == "line"))
            {
                Lyrics.Fixtures.LineSynced = lyrics == "line";
                Lyrics.Store.Clear();
            }
            if (a.Has("marquee"))
            {
                string m = a.Str("marquee").ToLowerInvariant();
                if (m is not ("on" or "off" or "true" or "false")) { error = "marquee is on or off"; return false; }
                Platform.Settings.Set(Platform.Keys.MarqueeEnabled, m is "on" or "true");
                Prefs.Appearance.Bump();
            }
            Wavee.Theming.InspectSwitches.RemoteDevice = a.Has("remote") ? a.Str("remote") : null;
            // The Spotify Connect stand-in (Playback.UseFakeConnect): no device nearby, or the demo's TV, speaker and phone, which the device
            // picker transfers to and comes back from through the reducer's own inputs.
            string connect = a.Str("connect", "none").ToLowerInvariant();
            if (connect is not ("none" or "nearby")) { error = "connect is none or nearby"; return false; }
            Playback.UseFakeConnect(connect == "nearby" ? Entities.FakeConnect() : []);
            // An output that did not open (the picker marks it "Not responding"): a fake output id, or its short name (display, usb, ...);
            // `gone`: the chosen output left the roster (unplugged) and the Windows default plays, as `Playback.Audio.OpenOutput` decides.
            string stuck = a.Str("stuck", "");
            string? stuckId = stuck.Length == 0 ? null : stuck.StartsWith("fake:", StringComparison.Ordinal) ? stuck : "fake:out:" + stuck;
            if (stuck == "gone")
            {
                Platform.Settings.Set(Platform.Keys.OutputDeviceId, stuckId!);
                Platform.Settings.Set(Platform.Keys.OutputDeviceName, "Desk DAC");
                Playback.Audio.SelectedOutputId.Value = stuckId;
            }
            Playback.Audio.Unresponsive.Value = stuckId;
            if (a.Has("panelW"))
            {
                float w = a.Float("panelW", 0f);
                if (!(w > 0f)) { error = "panelW wants a width in DIP"; return false; }
                Shell.PanelSizes.Shared.SaveWidth(w);
            }
            return true;
        }

        /// <summary>`mount stage=lyrics|visualizer|queue|artist layout=card|large|centered|artist gallery=on|off heroLyrics=on|off`: the fullscreen stage's
        /// preferences (heroLyrics: the Artist layout's "lyrics over the photo"), set before the mount (the stage reads them as it opens: `key f11` then opens it on that mode, layout and gallery, with the first-run tip already seen).</summary>
        static bool StagePrefs(Inspect.Args a, out string error)
        {
            error = "";
            if (!(a.Has("stage") || a.Has("layout") || a.Has("gallery") || a.Has("heroLyrics"))) return true;
            if (a.Has("stage") && !IsStageVideo(a))
            {
                int mode = a.Str("stage").ToLowerInvariant() switch { "lyrics" => 0, "visualizer" => 1, "queue" => 2, "artist" => 3, _ => -1 };
                if (mode < 0) { error = "stage is lyrics, visualizer, queue, artist or video"; return false; }
                Prefs.Stage.SetMode(mode);
            }
            if (a.Has("layout"))
            {
                int layout = a.Str("layout").ToLowerInvariant() switch { "card" => 0, "large" => 1, "centered" => 2, "artist" => 3, _ => -1 };
                if (layout < 0) { error = "layout is card, large, centered or artist"; return false; }
                Prefs.Stage.SetLayout(layout);
            }
            if (a.Has("gallery")) Prefs.Stage.SetGalleryOpen(a.Str("gallery").ToLowerInvariant() is "on" or "true" or "1");
            if (a.Has("heroLyrics")) Prefs.Stage.SetHeroLyrics(a.Str("heroLyrics").ToLowerInvariant() is "on" or "true" or "1");
            Prefs.Stage.SetTipSeen();
            return true;
        }

        /// <summary>`stage=video`: the mount opens the stage itself (Video mode is never a stored preference: the stage opens on the picture
        /// whenever a video is up in the main window and the theme draws it).</summary>
        static bool IsStageVideo(Inspect.Args a) => string.Equals(a.Str("stage"), "video", StringComparison.OrdinalIgnoreCase);

        /// <summary>`stage{open, mode, offered, picture, face?, theatre, panel?, follows, hold{phase, remainingMs, card}, chrome{visible, cause, holds, menus, cursorHidden, region, pointerOutside}?}`: the fullscreen stage (open, the mode it shows, whether it offers
        /// its Video mode), the picture (the stage shows it: Video mode; its face, the video or the audio face over an audio-only track; in Theatre with which panel beside it) and what the one video presenter
        /// follows right now (glide: the box it glides on; stage: the stage's reservation; docked: the docked card's; none: its own geometry).</summary>
        static void WriteStageFacts(Utf8JsonWriter w)
        {
            w.WriteStartObject("stage");
            bool open = Shell.Ui.ImmersiveLyrics.Peek();
            w.WriteBoolean("open", open);
            if (open) w.WriteString("mode", Stage.Diagnostics.LastMode.ToString());
            w.WriteBoolean("offered", Stage.Picture.OfferedNow());
            w.WriteBoolean("picture", Stage.Picture.ShownPeek());
            // Video mode over an audio-only track: the frame stays, the picture's place shows the cover and the lyrics
            if (Stage.Picture.ShownPeek()) w.WriteString("face", Stage.Picture.AudioFacePeek() ? "audio" : "video");
            // the first tab (none / video / overview) and whether the Up next lists show the videos' stills (contract 1.105)
            if (open) w.WriteString("tab", Stage.Picture.TabPeek().ToString().ToLowerInvariant());
            if (open) w.WriteBoolean("videosPlay", Stage.Picture.VideosPlayPeek());
            bool theatre = Stage.Picture.TheatrePeek();
            w.WriteBoolean("theatre", theatre);
            if (theatre) w.WriteString("panel", Stage.Picture.TheatrePanePeek().ToString());
            w.WriteString("follows", Video.PresenterFollows());
            // the end hold (Playback.EndHold.cs): none / counting (the card is up, what is left of the countdown) / waiting (cancelled, at the end)
            var hold = Playback.EndHoldNow.Peek();
            w.WriteStartObject("hold");
            w.WriteString("phase", hold.Phase.ToString().ToLowerInvariant());
            w.WriteNumber("remainingMs", hold.RemainingMs(Playback.FrameNowMs()));
            w.WriteBoolean("card", Stage.Picture.EndCardPeek());
            w.WriteEndObject();
            // the idle chrome: shown or hidden, why it last changed, and what holds it up (the `[stage.chrome]` log line's facts)
            if (open)
            {
                var idle = ImmersiveService.Shared.IdleOf(ImmersiveKind.Stage);
                w.WriteStartObject("chrome");
                w.WriteBoolean("visible", idle.ChromeVisible);
                w.WriteString("cause", idle.LastCause);
                w.WriteString("holds", Stage.ChromeHoldsText(idle.Holds));
                w.WriteNumber("menus", idle.MenuHolds);
                w.WriteBoolean("cursorHidden", idle.CursorHidden);
                // what counts for the pointer (Theatre: the picture alone) and whether the pointer was last seen outside it
                w.WriteString("region", idle.Region);
                w.WriteBoolean("pointerOutside", idle.PointerOutsideRegion);
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }

        /// <summary>`video{resolved, requested, preferred, transport, player}`: the one video surface's placement (process statics a
        /// `mount video=` writes and a mount puts back, ClearLeaks) and whether a player is bound, so a reused server can be compared
        /// with a fresh one.</summary>
        static void WriteVideoFacts(Utf8JsonWriter w)
        {
            Video.PlacementState s = Video.State.Surface.Peek();
            w.WriteStartObject("video");
            w.WriteString("resolved", Video.State.Resolved.ToString());
            w.WriteString("requested", s.Requested.ToString());
            w.WriteString("preferred", s.Preferred.ToString());
            w.WriteString("transport", Video.State.Transport.Peek().ToString());
            w.WriteBoolean("player", Playback.Video.Player.Peek().Player is not null);
            var deck = Playback.Snap();
            w.WriteString("deck", deck.Kind.ToString());            // the reducer's host for the row on deck (Audio / Video)
            w.WriteBoolean("wanted", deck.VideoWanted);             // the sticky video wish (a video-first play, the bar's button)
            w.WriteEndObject();
        }

        /// <summary>`canvas{shows, track, file, owner, bound, inView, run, state, natural}`: the Spotify Canvas host (Shell/Canvas.cs) — what the
        /// surfaces draw for the playing track, which surface presents the one player, and where that player is. `state` and `natural`
        /// are the engine player's own (a headless render cannot show the composited frame: these say whether it decodes).</summary>
        static void WriteCanvasFacts(Utf8JsonWriter w)
        {
            var now = CanvasVideo.Current.Peek();
            w.WriteStartObject("canvas");
            w.WriteBoolean("shows", now.Shows);
            w.WriteString("track", now.Uri ?? "");
            w.WriteBoolean("file", now.File is { Length: > 0 });
            w.WriteString("owner", CanvasVideo.Owner.Peek().ToString());
            w.WriteString("bound", CanvasVideo.Bound.Peek().ToString());
            w.WriteBoolean("inView", CanvasVideo.InView.Peek());
            w.WriteBoolean("run", CanvasVideo.Running);
            w.WriteString("state", CanvasVideo.PlayerState());
            var natural = CanvasVideo.PlayerNatural();
            w.WriteString("natural", natural.Width + "x" + natural.Height);
            if (CanvasVideo.PlayerError() is { Length: > 0 } error) w.WriteString("error", error);
            w.WriteEndObject();
        }

        void WriteMountFacts(Utf8JsonWriter w)
        {
            if (_shell is not { } shell) return;
            w.WriteStartObject("size");
            Inspect.Reply.Num(w, "w", shell.Window.ClientSizePx.Width / Math.Max(0.01f, shell.Window.Scale));
            Inspect.Reply.Num(w, "h", shell.Window.ClientSizePx.Height / Math.Max(0.01f, shell.Window.Scale));
            Inspect.Reply.Num(w, "scale", shell.Window.Scale);
            w.WriteEndObject();
            w.WriteString("route", RouteText());
            w.WriteString("text", TextBackend);
            w.WriteString("devices", _devices);
            w.WriteBoolean("render", _surface is not null);
            InspectDump.WriteTiers(w);
            int leaks = NetworkLeaks();
            if (leaks > 0) w.WriteNumber("networkLeaks", leaks);
        }

        /// <summary>`route` (+`arg`), `uri` (an entity uri: its page) or `deeplink` (a wavee:// payload, the OS door).</summary>
        bool Navigate(Inspect.Args a, out string error)
        {
            error = "";
            if (a.Has("deeplink"))
            {
                Wavee.Shell.ApplyDeepLink(a.Str("deeplink"));
                return true;
            }
            Shell.Route route;
            if (a.Has("uri"))
            {
                string uri = a.Str("uri");
                route = Wavee.Shell.For(EntityUri.Parse(uri));
                if (route.Kind == Wavee.Shell.RouteKind.NotFound) { error = "no page for uri '" + uri + "'"; return false; }
            }
            else
            {
                string key = a.Str("route");
                route = Wavee.Shell.Parse(key, a.Str("arg"));
                if (route.Kind == Wavee.Shell.RouteKind.NotFound) { error = "unknown route '" + key + "'"; return false; }
            }
            Wavee.Shell.GoTo(route);
            return true;
        }

        static string RouteText()
        {
            var r = Wavee.Shell.Current.Peek();
            string name = Wavee.Shell.NameOf(r);
            string? arg = Wavee.Shell.ArgOf(r);
            // A prefix route whose arg rides its key (`disco:0:spotify:artist:ar3`, `people:...`) names it once.
            if (arg is not null && name.EndsWith(arg, StringComparison.Ordinal)) arg = null;
            return name + (arg is null ? "" : " " + arg);
        }

        string Theme(int id, string name, Inspect.Args a)
        {
            string theme = a.Str("id").ToLowerInvariant();
            if (!InspectKit.IsShipped(theme)) return Inspect.Reply.Fail(id, name, "unknown theme '" + theme + "' (" + string.Join("|", InspectKit.ThemeIds) + ")");
            if (_shell is null)
            {
                InspectKit.ActivateTheme(theme);
                return Inspect.Reply.Ok(id, name, w => w.WriteString("theme", InspectKit.ActiveThemeId));
            }
            // Mounted: the user's path, a live theme transaction (prewarm, freeze, swap, remount, thaw).
            if (ThemeInspection.IsDeveloperOnly(theme)) Platform.Developer.Enabled.Value = true;
            Task<FluentGpu.Hosting.ThemeTransactionResult> t = ThemeHost.Switch(theme);
            int max = a.Int("max", 900), ran = 0;
            if (Tracing(a))
            {
                // `trace=N` measures the switch itself: the traced frames are the ones that run the transaction (prewarm, freeze, swap,
                // remount, thaw), from the frame after the request. `transactionFrames` counts to the frame it completed on.
                long start = _frames, doneAt = -1;
                _ = t.ContinueWith(_ => doneAt = _frames, TaskContinuationOptions.ExecuteSynchronously);
                return Settled(id, name, a, w =>
                {
                    w.WriteString("theme", InspectKit.ActiveThemeId);
                    w.WriteString("outcome", !t.IsCompleted ? "incomplete" : t.IsFaulted ? "faulted" : t.Result.Outcome.ToString());
                    w.WriteNumber("transactionFrames", doneAt < 0 ? -1 : doneAt - start + 1);
                }, afterTrace: () => { while (!t.IsCompleted && ran < max) { RunFrames(1); ran++; } }, themeSwitch: true);
            }
            while (!t.IsCompleted && ran < max) { RunFrames(1); ran++; }
            if (!t.IsCompleted) return Inspect.Reply.Fail(id, name, "the theme transaction did not complete within " + max + " frames", WriteAfter);
            string outcome = t.IsFaulted ? "faulted" : t.Result.Outcome.ToString();
            return Settled(id, name, a, w =>
            {
                w.WriteString("theme", InspectKit.ActiveThemeId);
                w.WriteString("outcome", outcome);
                w.WriteNumber("transactionFrames", ran);
            });
        }

        /// <summary>`option` alone lists the theme's user options with their values; `option id=… value=…` sets one through
        /// <c>ThemeHost.Apply</c> (the Settings path). A select takes its choice name (or index), a toggle a bool, a slider a
        /// number, a colour `#RRGGBB[AA]`.</summary>
        string Option(int id, string name, Inspect.Args a)
        {
            string themeId = a.Str("themeId", InspectKit.ActiveThemeId);
            if (ThemeInspection.Find(themeId) is not { } theme) return Inspect.Reply.Fail(id, name, "no theme '" + themeId + "' is installed");
            bool active = string.Equals(themeId, InspectKit.ActiveThemeId, StringComparison.OrdinalIgnoreCase);
            if (!a.Has("id"))
            {
                return Inspect.Reply.Ok(id, name, w =>
                {
                    w.WriteString("theme", ThemeInspection.IdOf(theme));
                    w.WriteStartArray("options");
                    foreach (LayerOption lo in theme.AllOptions)
                    {
                        if (!theme.IsUserOption(lo)) continue;
                        w.WriteStartObject();
                        w.WriteString("id", lo.QualifiedId);
                        w.WriteString("kind", lo.Option.GetType().Name);
                        if (active) WriteBoxed(w, "value", lo.Option.Peek(ThemeHost.Options));
                        IReadOnlyList<string> choices = lo.Option.ChoiceTitleKeys;
                        if (choices.Count > 0)
                        {
                            w.WriteStartArray("choices");
                            for (int i = 0; i < choices.Count; i++) WriteBoxedValue(w, lo.Option.ChoiceAt(i));
                            w.WriteEndArray();
                        }
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    WriteAfter(w);   // an acting verb's reply ends with `after`, the listing too (nothing changed: it reads what is)
                });
            }
            string optionId = a.Str("id");
            LayerOption? found = theme.FindQualified(optionId) ?? theme.Find(optionId);
            if (found is not { } option) return Inspect.Reply.Fail(id, name, "theme '" + ThemeInspection.IdOf(theme) + "' has no option '" + optionId + "'");
            if (!a.TryGet("value", out Inspect.Value raw)) return Inspect.Reply.Fail(id, name, "option wants a value");
            if (!TryCoerce(option.Option, raw, out object? value)) return Inspect.Reply.Fail(id, name, "'" + raw + "' is not a value of " + option.QualifiedId);
            Task applied = ThemeHost.Apply(new OptionChange(ThemeInspection.IdOf(theme), option.QualifiedId, value!));
            if (_shell is null)
            {
                _optionsForNext = true;   // for the next mount: its ClearLeaks keeps the options
                return Inspect.Reply.Ok(id, name, w => w.WriteString("id", option.QualifiedId));
            }
            int max = a.Int("max", 900), ran = 0;
            while (!applied.IsCompleted && ran < max) { RunFrames(1); ran++; }
            return Settled(id, name, a, w =>
            {
                w.WriteString("id", option.QualifiedId);
                if (active) WriteBoxed(w, "value", option.Option.Peek(ThemeHost.Options));
            });
        }

        static bool TryCoerce(ThemeOption option, Inspect.Value raw, out object? value)
        {
            value = null;
            switch (option)
            {
                case ToggleOption:
                    if (raw.Kind == Inspect.ValueKind.Bool) value = raw.Bool;
                    else if (raw.Kind == Inspect.ValueKind.String && raw.Str is "true" or "false" or "on" or "off")
                        value = raw.Str is "true" or "on";
                    break;
                case SliderOption:
                    if (raw.Kind == Inspect.ValueKind.Number) value = (float)raw.Num;
                    else if (raw.Kind == Inspect.ValueKind.String && float.TryParse(raw.Str, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)) value = f;
                    break;
                case ColorOption:
                    if (raw.Kind == Inspect.ValueKind.String && TryHex(raw.Str, out ColorF c)) value = c;
                    break;
                default:
                    {
                        int count = option.ChoiceTitleKeys.Count;
                        if (count == 0) break;
                        if (raw.Kind == Inspect.ValueKind.Number && raw.Num == Math.Floor(raw.Num)) { value = option.ChoiceAt((int)raw.Num); break; }
                        string want = raw.ToString();
                        for (int i = 0; i < count; i++)
                        {
                            object? choice = option.ChoiceAt(i);
                            if (choice is not null && string.Equals(choice.ToString(), want, StringComparison.OrdinalIgnoreCase)) { value = choice; break; }
                        }
                        break;
                    }
            }
            return value is not null;
        }

        static bool TryHex(string s, out ColorF c)
        {
            c = default;
            ReadOnlySpan<char> h = s.AsSpan().TrimStart('#');
            if (h.Length is not (6 or 8) || !uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return false;
            if (h.Length == 6) v = (v << 8) | 0xFFu;
            c = ColorF.FromRgba((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return true;
        }

        static void WriteBoxed(Utf8JsonWriter w, string name, object? value)
        {
            w.WritePropertyName(name);
            WriteBoxedValue(w, value);
        }

        static void WriteBoxedValue(Utf8JsonWriter w, object? value)
        {
            switch (value)
            {
                case null: w.WriteNullValue(); break;
                case bool b: w.WriteBooleanValue(b); break;
                case float f: w.WriteNumberValue(float.IsFinite(f) ? Math.Round(f, 3) : 0d); break;
                case ColorF c: w.WriteStringValue(Inspect.Reply.Hex(c)); break;
                default: w.WriteStringValue(value.ToString()); break;
            }
        }

        // ── dump ────────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The refusal for a key no mounted node carries. A finding's PATH key (<c>zune-search-pill/0/1</c>: a keyless node under its
        /// nearest key) is no key: the hint names the key before the first <c>/</c> (and the finding's rects for x and y); any other key gets
        /// the <c>find prefix=</c> hint.</summary>
        static string NoNodeKeyed(string key)
        {
            int slash = key.IndexOf('/');
            return slash > 0
                ? "no mounted node keyed '" + key + "': a finding's path key names a keyless node under '" + key[..slash] + "'; use the key before the first '/' (" + key[..slash] + "), or x and y from the finding's rects"
                : "no mounted node keyed '" + key + "' (find prefix=" + Inspect.Quote(key) + " lists near keys)";
        }

        /// <summary>The nodes a `dump` or `lint` covers: `root` (every node keyed so; `nth` picks one), else the whole tree plus the overlays that do
        /// not hang under the root (flyouts, dialogs), dumped after it.</summary>
        bool TryRoots(Inspect.Args a, Shell.HeadlessShell shell, out List<NodeHandle> roots, out string error)
        {
            error = "";
            SceneStore scene = shell.Host.Scene;
            roots = [];
            if (a.Has("root"))
            {
                string key = a.Str("root");
                foreach (var (node, k) in shell.FindPrefix(key))
                    if (string.Equals(k, key, StringComparison.Ordinal)) roots.Add(node);
                if (roots.Count == 0) { error = NoNodeKeyed(key); return false; }
                int nth = a.Int("nth", -1);
                if (nth >= 0)
                {
                    if (nth >= roots.Count) { error = "only " + roots.Count + " nodes keyed '" + key + "'"; return false; }
                    var one = roots[nth];
                    roots.Clear();
                    roots.Add(one);
                }
                return true;
            }
            roots.Add(scene.Root);
            for (int i = 0; i < scene.OverlayCount; i++)
            {
                NodeHandle overlay = scene.OverlayAt(i);
                if (!overlay.IsNull && !InspectKit.IsUnder(scene, overlay, scene.Root)) roots.Add(overlay);
            }
            return true;
        }

        string Dump(int id, string name, Inspect.Args a, Shell.HeadlessShell shell)
        {
            if (!TryRoots(a, shell, out List<NodeHandle> roots, out string error)) return Inspect.Reply.Fail(id, name, error);
            var request = new InspectDump.Request(
                MaxDepth: a.Int("depth", int.MaxValue),
                KeysOnly: a.Bool("keysOnly", false),
                VisibleOnly: a.Bool("visibleOnly", true),
                MaxNodes: Math.Clamp(a.Int("max", 4000), 1, 200_000),
                Text: a.Bool("text", true),
                MaxKeyDepth: a.Int("keyDepth", int.MaxValue));
            return Inspect.Reply.Ok(id, name, w => InspectDump.Write(w, shell, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(roots), in request));
        }

        // ── input and frames ────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>Where a pointer verb aims and at what: <see cref="Node"/> and <see cref="Key"/> for a `key` target (null for
        /// a point), its index among the counted matches and how many there were.</summary>
        readonly record struct Aim(Point2 Point, NodeHandle Node, string? Key, int Nth, int Counted, int Matches, bool Forced, float Fraction, string Note)
        {
            /// <summary>How the target's rect was found still (click and hover; default for a point, a forced target and the wheel).</summary>
            public Stability Stable { get; init; }
        }

        /// <summary>The stable check of a pointer target: <see cref="Held"/> when its presented rect was the same on two consecutive frames,
        /// after <see cref="Frames"/> frames of waiting (0: the host was idle, so nothing could move it, or <see cref="How"/> is `skipped`);
        /// otherwise the rect before the last frame and after it.</summary>
        readonly record struct Stability(bool Held, int Frames, string How, RectF Before, RectF Last);

        /// <summary>Wait, at most <paramref name="max"/> frames, until <paramref name="node"/>'s presented rect is the same on two consecutive
        /// frames. An idle host (no animation track, no scroller in motion, no wake reason but the caret's and the warm cadence's) owes no
        /// frame that could move it: held at once, with no frame run, so a target after a settled verb costs nothing. <paramref name="max"/>
        /// 0 skips the check.</summary>
        Stability WaitStable(NodeHandle node, int max)
        {
            Shell.HeadlessShell shell = _shell!;
            SceneStore scene = shell.Host.Scene;
            RectF before = scene.PresentedAbsoluteRect(node);
            if (max <= 0) return new Stability(true, 0, "skipped", before, before);
            const FluentGpu.Hosting.WakeReasons still = FluentGpu.Hosting.WakeReasons.Caret | FluentGpu.Hosting.WakeReasons.WarmCadence;
            if (!shell.Host.Animation.HasActive && !shell.Host.AnyUserScrollMoving && (shell.Host.CurrentWakeReasons & ~still) == 0)
                return new Stability(true, 0, "idle", before, before);
            for (int i = 1; i <= max; i++)
            {
                RunFrames(1);
                if (!scene.IsLive(node)) return new Stability(false, i, "gone", before, default);
                RectF now = scene.PresentedAbsoluteRect(node);
                if (Same(before, now)) return new Stability(true, i, "held", before, now);
                if (i == max) return new Stability(false, i, "moving", before, now);
                before = now;
            }
            return new Stability(false, max, "moving", before, before);

            static bool Same(in RectF a, in RectF b)
                => MathF.Abs(a.X - b.X) < 0.01f && MathF.Abs(a.Y - b.Y) < 0.01f && MathF.Abs(a.W - b.W) < 0.01f && MathF.Abs(a.H - b.H) < 0.01f;
        }

        /// <summary>The point a pointer verb aims at: `key` (the visible centre of an ACTIONABLE node keyed so: shown, at least half
        /// visible, enabled, and hit at that centre by itself or a part of it; `nth` counts the actionable matches in reading order) or
        /// `x`,`y` (window DIP, no checks). `force=true` skips the checks and counts every match. <paramref name="wheel"/>: the
        /// `scroll` verb (no handler needed at the centre). On a refusal <paramref name="refusal"/> is the ok:false reply: the reason,
        /// and every match with its own.</summary>
        bool TryAim(int id, string name, Inspect.Args a, bool wheel, out Aim aim, out string refusal)
        {
            aim = default;
            refusal = "";
            Shell.HeadlessShell shell = _shell!;
            SceneStore scene = shell.Host.Scene;
            if (!a.Has("key"))
            {
                if (a.TryNum("x", out double x) && a.TryNum("y", out double y))
                {
                    aim = new Aim(new Point2((float)x, (float)y), NodeHandle.Null, null, 0, 0, 0, false, 1f, "");
                    return true;
                }
                refusal = Inspect.Reply.Fail(id, name, "give key (a node key) or x and y (window DIP)");
                return false;
            }
            string key = a.Str("key");
            List<(NodeHandle Node, string Key)> found = InspectDump.Exact(shell, key);
            if (found.Count == 0)
            {
                refusal = Inspect.Reply.Fail(id, name, NoNodeKeyed(key));
                return false;
            }
            bool force = a.Bool("force", false);
            int nth = a.Int("nth", 0);
            RectF window = InspectKit.WindowRect(shell);
            Actionability.Verdict[] verdicts = [];
            int counted = 0, pick = -1;
            void Resolve()
            {
                InspectDump.InReadingOrder(scene, found);
                verdicts = new Actionability.Verdict[found.Count];
                counted = 0;
                pick = -1;
                for (int i = 0; i < found.Count; i++)
                {
                    verdicts[i] = InspectKit.Assess(shell, found[i].Node, window, wheel);
                    if (!force && !verdicts[i].Ok) continue;
                    if (counted == nth) pick = i;
                    counted++;
                }
            }
            Resolve();
            // Stable (click and hover; Playwright's check): the picked target's presented rect is the same on two consecutive frames. A
            // target still moving (an entrance, a FLIP, a scroll glide carrying it) is waited for, at most `stableMax` frames, and refused
            // as `unstable` when it never holds; the frames the wait ran can change what is actionable, so the matches are judged again.
            Stability stable = default;
            if (pick >= 0 && !force && !wheel)
            {
                NodeHandle target = found[pick].Node;
                stable = WaitStable(target, a.Int("stableMax", 30));
                if (!stable.Held)
                {
                    string why = stable.How == "gone"
                        ? "'" + key + "' unmounted while its rect was waited for (" + stable.Frames + " frames)"
                        : "'" + key + "' is not stable: its rect moved on every one of the " + stable.Frames + " frames waited; settle first, raise stableMax, or force=true aims at it anyway";
                    refusal = Inspect.Reply.Fail(id, name, why, w =>
                    {
                        w.WriteString("reason", "unstable");
                        w.WriteNumber("frames", stable.Frames);
                        Inspect.Reply.Rect(w, "rect", stable.Before);
                        if (stable.How != "gone") Inspect.Reply.Rect(w, "now", stable.Last);
                    });
                    return false;
                }
                if (stable.Frames > 0)
                {
                    found = InspectDump.Exact(shell, key);
                    if (found.Count == 0)
                    {
                        refusal = Inspect.Reply.Fail(id, name, "no mounted node keyed '" + key + "' after the " + stable.Frames + " frames its rect was waited for");
                        return false;
                    }
                    Resolve();
                }
            }
            if (pick >= 0)
            {
                Actionability.Verdict v = verdicts[pick];
                // Forced onto a node with nothing visible: its presented centre, as before the checks existed.
                Point2 at = force && v.Visible.IsEmpty ? InspectKit.CentreOf(scene.PresentedAbsoluteRect(found[pick].Node)) : v.Aim;
                aim = new Aim(at, found[pick].Node, key, nth, counted, found.Count, force, v.Fraction, force ? "" : v.Note) { Stable = stable };
                return true;
            }
            string error = counted == 0
                ? "'" + key + "' is not actionable: " + verdicts[0].Why
                    + (found.Count > 1 ? " (and " + (found.Count - 1) + " more matches, none actionable)" : "") + "; force=true aims at it anyway"
                : "only " + counted + (force ? " nodes keyed '" : " actionable nodes keyed '") + key + "' (nth counts from 0, in reading order)";
            string reason = counted == 0 ? verdicts[0].Reason : "nth";
            refusal = Inspect.Reply.Fail(id, name, error, w =>
            {
                w.WriteString("reason", reason);
                w.WriteStartArray("matches");
                for (int i = 0; i < found.Count; i++)
                {
                    Actionability.Verdict v = verdicts[i];
                    w.WriteStartObject();
                    Inspect.Reply.Rect(w, "rect", scene.PresentedAbsoluteRect(found[i].Node));
                    Inspect.Reply.Num(w, "onScreen", v.Fraction);
                    w.WriteBoolean("actionable", v.Ok);
                    if (!v.Ok)
                    {
                        w.WriteString("reason", v.Reason);
                        w.WriteString("why", v.Why);
                    }
                    if (v.HitKey is not null) w.WriteString("hit", v.HitKey);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            });
            return false;
        }

        /// <summary>A pointer verb's reply: `at` and, for a key target, `key` and `target {nth, of, matches, onScreen, order, forced?, note?, stable?}`.</summary>
        static void WriteAim(Utf8JsonWriter w, in Aim aim)
        {
            w.WriteStartObject("at");
            Inspect.Reply.Num(w, "x", aim.Point.X);
            Inspect.Reply.Num(w, "y", aim.Point.Y);
            w.WriteEndObject();
            if (aim.Key is null) return;
            w.WriteString("key", aim.Key);
            w.WriteStartObject("target");
            w.WriteNumber("nth", aim.Nth);
            w.WriteNumber("of", aim.Counted);
            w.WriteNumber("matches", aim.Matches);
            Inspect.Reply.Num(w, "onScreen", aim.Fraction);
            w.WriteString("order", aim.Forced ? "reading order (top, then left), every match (force=true: no checks)" : "reading order (top, then left), actionable matches only");
            if (aim.Forced) w.WriteBoolean("forced", true);
            if (aim.Note.Length > 0) w.WriteString("note", aim.Note);
            if (aim.Stable.How is { Length: > 0 })   // default (a point, force=true, the wheel): no check ran, no field
            {
                w.WriteStartObject("stable");
                w.WriteString("how", aim.Stable.How);
                w.WriteNumber("frames", aim.Stable.Frames);
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }

        /// <summary>The key of the node a pointer at <paramref name="p"/> resolves to (the dispatcher's hit test, named by its nearest
        /// keyed ancestor), or null over nothing that takes input. Remembers <paramref name="p"/> as where the pointer is.</summary>
        string? HitKey(Point2 p)
        {
            _pointer = p;
            NodeHandle hit = _shell!.Host.Input.HitTest(p);
            return hit.IsNull ? null : InspectKit.KeyOf(_shell.Host.Scene, hit);
        }

        /// <summary>The key of the scroll viewport a wheel at <paramref name="p"/> drives (the engine's resolution: the nearest scroller
        /// of the wheel's axis with room to move, else of the other axis, else the nearest scroller), or null over none. Remembers
        /// <paramref name="p"/> as where the pointer is.</summary>
        string? WheelKey(Point2 p, bool horizontal)
        {
            _pointer = p;
            var input = _shell!.Host.Input;
            NodeHandle vp = input.ScrollableUnderForAxis(p, horizontal);
            if (vp.IsNull) vp = input.ScrollableUnderForAxis(p, !horizontal);
            if (vp.IsNull) vp = input.ScrollableUnder(p);
            return vp.IsNull ? null : InspectKit.KeyOf(_shell.Host.Scene, vp);
        }

        /// <summary>`after {route, focused, overlays, hit}`: where an acting verb left the app. `focused` and `hit` are keys (the
        /// nearest keyed ancestor); `overlays` the open overlay layers (`overlay:<id>`, with `first`, the first key inside each);
        /// `hit` is what a pointer verb's press landed on (`scroll`: the scroller its wheel drives), else what lies under the pointer now
        /// (null before any pointer verb).</summary>
        void WriteAfter(Utf8JsonWriter w)
        {
            if (_shell is not { } shell) return;
            SceneStore scene = shell.Host.Scene;
            w.WriteStartObject("after");
            w.WriteString("route", RouteText());
            NodeHandle focused = shell.Host.Input.Focused;
            if (!focused.IsNull && scene.IsLive(focused)) w.WriteString("focused", InspectKit.KeyOf(scene, focused));
            else w.WriteNull("focused");
            WriteOverlays(w, shell);   // Diagnostics.Inspect.Picture.cs
            string? hit = _hit ?? (_pointer is { } p ? HitKey(p) : null);
            if (hit is not null) w.WriteString("hit", hit);
            else w.WriteNull("hit");
            WriteSaid(w, "said", Math.Min(_saidVerbMark, _said.Count));   // what the verb announced
            w.WriteEndObject();
        }

        /// <summary>The number in an overlay layer's key (`overlay:12` is 12), -1 when there is none.</summary>
        static int LayerId(string key)
            => int.TryParse(key.AsSpan("overlay:".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : -1;

        /// <summary>`mods=ctrl+shift`: the modifiers a click holds (None when absent). False for a word that is not one (`crtl`), so a
        /// typo is refused instead of clicking with nothing held.</summary>
        static bool TryMods(Inspect.Args a, out KeyModifiers mods)
        {
            mods = KeyModifiers.None;
            string m = a.Str("mods");
            return m.Length == 0 || Inspect.TryKey(m + "+a", out _, out mods);
        }

        void Move(Point2 p) => Queue(new InputEvent(InputKind.PointerMove, p, 0, 0, TimestampMs: _ms));

        void Queue(in InputEvent e) => _shell!.Window.QueueInput(in e);

        /// <summary>`dialog lightbox`'s photographs: the bright header, then three bundled covers.</summary>
        static string[] LightboxPhotos()
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "assets", "covers");
            return [Path.Combine(dir, "header-bright.jpg"), Path.Combine(dir, "cover01.jpg"), Path.Combine(dir, "cover05.jpg"), Path.Combine(dir, "cover09.jpg")];
        }

        /// <summary>How long `play` waits, on the wall clock, for its load to land.</summary>
        const int PlayLoadBudgetMs = 5_000;

        /// <summary>Step frames until the playback phase leaves Loading (the load landed, or failed) or <paramref name="budgetMs"/> of wall
        /// clock runs out; the phase, lower case ("loading" when it ran out).</summary>
        string AwaitPlaybackLoad(int budgetMs)
        {
            long until = Environment.TickCount64 + budgetMs;
            while (Playback.PhaseSignal.Peek() == Playback.Phase.Loading && Environment.TickCount64 < until)
            {
                RunFrames(1);
                if (Playback.PhaseSignal.Peek() == Playback.Phase.Loading) Thread.Sleep(2);
            }
            return Playback.PhaseSignal.Peek().ToString().ToLowerInvariant();
        }

        void RunFrames(int n)
        {
            for (int i = 0; i < n; i++)
            {
                _shell!.Host.RunFrame();
                _ms += 16;
                _frames++;
                var stats = _shell.Host.LastStats;
                _hotAlloc += stats.HotPhaseAllocBytes;
                if (stats.Rendered) _paintedFrames++;
            }
        }

        // The `frames` verb's allocation census: the engine's hot-phase bytes (frame phases 6-13, FrameStats.HotPhaseAllocBytes) summed over
        // the frames it ran, and how many of them painted (a steady animation must read 0 bytes over many painted frames).
        long _hotAlloc;
        int _paintedFrames;

        InspectKit.SettleResult Settle(int max, InspectKit.LoopMode loops = InspectKit.LoopMode.Ignore)
        {
            InspectKit.SettleResult r = InspectKit.Settle(_shell!, Math.Clamp(max, 0, 100_000), loops);
            _ms += (uint)(16 * r.Frames);
            _frames += r.Frames;
            return r;
        }

        /// <summary>The reply of a verb that settles after itself (unless `settle=false`): its frames and whether it settled (with
        /// `busy` when the cap stopped it), the verb's own <paramref name="body"/>, and `after` when the verb acts.</summary>
        string Settled(int id, string name, Inspect.Args a, Action<Utf8JsonWriter>? body = null, string traceScroll = "",
            InspectKit.LoopMode loops = InspectKit.LoopMode.Ignore, Action? afterTrace = null, bool themeSwitch = false)
        {
            InspectKit.SettleResult settle = default;
            InspectTrace.Result? trace = null;
            if (Tracing(a) && _shell is { } shell)
            {
                // `trace=N` on any settling verb: no settle, N traced frames from the frame after the action (docs: agent-inspect.md)
                if (!InspectTrace.TryParse(a, a.Int("trace", 0), traceScroll, out InspectTrace.Options o, out string error)) return Inspect.Reply.Fail(id, name, error);
                o.ThemeSwitch = themeSwitch;   // `theme`: the frames its transaction freezes are the switch's own (not gated)
                // `state`: its trace starts on the frame the state lands, so f0 is judged against the nodes as they stood before it (audit FU2c)
                o.Baseline = a.Bool("baseline", name == "state");
                trace = RunTrace(shell, o);
                afterTrace?.Invoke();   // what the verb still owes once the traced frames ran (`theme`: the transaction's end)
            }
            else if (a.Bool("settle", true)) settle = Settle(a.Int("max", 600), InspectKit.LoopsArg(a, loops));
            bool acts = _acts;
            return Inspect.Reply.Ok(id, name, w =>
            {
                w.WriteNumber("frames", settle.Frames);
                w.WriteBoolean("settled", settle.Settled);
                if (settle.Frames > 0 && !settle.Settled && _shell is { } mounted) InspectKit.WriteBusy(w, mounted, in settle);
                InspectKit.WriteAmbient(w, in settle);
                body?.Invoke(w);
                if (trace is not null)
                {
                    w.WriteStartObject("trace");
                    InspectTrace.Write(w, trace);
                    w.WriteEndObject();
                }
                if (acts) WriteAfter(w);
            });
        }

        static NodeHandle ScrollUnder(SceneStore scene, NodeHandle root)
        {
            if (root.IsNull) return NodeHandle.Null;
            foreach (var n in InspectKit.Subtree(scene, root))
                if (scene.HasScroll(n)) return n;
            return NodeHandle.Null;
        }

        long _logSeen;   // the last log sequence a `status log=` listed

        /// <summary>`log:[...]`: the app log lines (Log.Snapshot, the in-memory ring) that contain <paramref name="text"/>, written since the
        /// last `status log=` (the newest 64), so a verb's `[stage.chrome]` lines can be read back after it. A structured event without a
        /// message is matched and listed in its one-line form (<see cref="WaveeLogEntry.Format"/>).</summary>
        void WriteLogSince(Utf8JsonWriter w, string text)
        {
            var lines = new List<string>();
            long seen = _logSeen;
            foreach (var entry in Log.Snapshot())
            {
                if (entry.Sequence <= seen) continue;
                _logSeen = Math.Max(_logSeen, entry.Sequence);
                // A structured event with no message (`list.open`, `list.meta`, `list.settle`) is read as its one-line form: its name and fields.
                string line = entry.Message.Length == 0 && entry.EventId.Length > 0 ? entry.Format() : entry.Message;
                if (line.Contains(text, StringComparison.Ordinal)) lines.Add(line);
            }
            w.WriteStartArray("log");
            for (int i = Math.Max(0, lines.Count - 64); i < lines.Count; i++) w.WriteStringValue(lines[i]);
            w.WriteEndArray();
        }

        void WriteStatus(Utf8JsonWriter w)
        {
            w.WriteBoolean("mounted", _shell is not null);
            w.WriteNumber("frames", _frames);
            w.WriteNumber("mounts", _mounts);   // above 1: a reused server, so state a mount does not clear may carry over
            WriteHealth(w);   // overlays, memory and GC (Diagnostics.Inspect.Picture.cs)
            WriteVideoFacts(w);
            WriteStageFacts(w);
            WriteCanvasFacts(w);
            if (_shell is { } shell)
            {
                WriteMountFacts(w);   // size, route, text, devices, render, tiers, theme, kind (and networkLeaks when any)
                w.WriteBoolean("animating", shell.Host.Animation.HasActive);
                WriteConnectedFacts(w, shell);   // the connected navigation flights (Diagnostics.Inspect.Trace.cs)
                w.WriteString("trimSource", InspectDump.TrimSource(shell));
                return;
            }
            w.WriteString("theme", InspectKit.ActiveThemeId);
            w.WriteString("kind", Tok.Theme == ThemeKind.Light ? "light" : "dark");
            w.WriteString("route", RouteText());
            w.WriteString("text", TextBackend);
            w.WriteNumber("networkLeaks", NetworkLeaks());
        }

        /// <summary>Requests that left the process: the host refuses every request (`Wire.GoOffline`), so the `wire` log holds
        /// refusals only and any other line is a request that was sent (the shell tests' AssertNoNetwork rule).</summary>
        static int NetworkLeaks()
        {
            int n = 0;
            foreach (var entry in Log.Snapshot())
                if (entry.Category == "wire" && !entry.Message.StartsWith("wire.refused ", StringComparison.Ordinal)) n++;
            return n;
        }
    }

    public sealed partial class InspectSession
    {
        /// <summary>`mount video=... player=scripted`: a video source that behaves like a real one, for the headless inspector (no
        /// decoder, no network). A real <see cref="FluentGpu.Media.MediaPlayer"/> (so its open-time reset of the surface, the natural
        /// size and the duration is the production one) over a scripted backend whose session publishes, on the inspector's 16 ms
        /// frame clock, Opening and the declared size, then metadata (Buffering, a duration) at half of <c>videoOpenMs</c>, then the
        /// first frame (the natural size: 1920x1080 for tr26, 1440x1080 for every other video track, so a held frame's geometry can
        /// be told from its successor's; a VideoSurface; Playing) at <c>videoOpenMs</c>. It follows the deck: a deck that lands on a video track (the deck's
        /// VideoFacts) opens that track on the SAME player, an in-place switch as the host's Switch plan does; one that leaves video
        /// stops it. It keeps the host's resolved Source and an Attaching phase while it opens; the host's own
        /// observer of the bound player does the FirstFrame bump and the later phases. Its geometry half binds, sizes and places the slot like the clear session, deferring a slot that shows
        /// another picture until its own first frame. `[inspect.video]` lines say what it did.</summary>
        sealed class ScriptedVideo : IDisposable
        {
            public const int DefaultOpenMs = 240;
            const int FrameMs = 16;

            readonly FluentGpu.Hosting.AppHost _host;
            readonly Action<FluentGpu.Hosting.FrameStats> _onFrame;
            readonly Backend _backend;
            readonly int _openMs;
            readonly Action<string>? _priorSink;
            long _nowMs;
            string _followed = "";
            Session? _live;
            Playback.Video.VideoSource? _liveSource;
            int _opens;

            public FluentGpu.Media.MediaPlayer Player { get; }

            public ScriptedVideo(FluentGpu.Hosting.AppHost host, int openMs)
            {
                _host = host;
                _openMs = Math.Clamp(openMs, FrameMs, 60_000);
                _backend = new Backend(this);
                Player = FluentGpu.Media.MediaPlayer.Build().WithBackend(FluentGpu.Media.MediaKind.MfVideoOrFile, _backend).Build();
                _onFrame = OnFrame;
                host.FrameCompleted += _onFrame;
                // The engine's media evidence lines (the element's `[media.chrome]` show/hide edges, its settled `[video] pump`
                // placement, `[video.surface]`) go to stderr in the headless host, out of `status log=`'s reach: while this source
                // lives they are copied into the app log as well, so the chrome machine and the held geometry can be read back.
                _priorSink = FluentGpu.Foundation.Diag.Sink;
                Action<string>? prior = _priorSink;
                FluentGpu.Foundation.Diag.Sink = line =>
                {
                    if (prior is not null) prior(line); else Console.Error.WriteLine(line);
                    if (line.StartsWith("[media.chrome]", StringComparison.Ordinal) || line.StartsWith("[video]", StringComparison.Ordinal)
                        || line.StartsWith("[video.surface]", StringComparison.Ordinal))
                        Log.Info("engine", line);
                };
            }

            public void Dispose()
            {
                _host.FrameCompleted -= _onFrame;
                FluentGpu.Foundation.Diag.Sink = _priorSink;
                _live = null;
                if (Playback.Video.Source.Peek()?.Key.StartsWith("inspect:video:", StringComparison.Ordinal) == true) Playback.Video.Source.Value = null;
            }

            void OnFrame(FluentGpu.Hosting.FrameStats _)
            {
                _nowMs += FrameMs;
                Follow();
                // The host's load pipeline clears the resolved source when the deck moves and its resolver (parked by the inspector)
                // never answers: the scripted source IS the resolution, so it stays published while it is live, and a join it is
                // still opening reads as Attaching, as the load pipeline's own attach does.
                if (_liveSource is { } src && !ReferenceEquals(Playback.Video.Source.Peek(), src)) Playback.Video.Source.Value = src;
                if (_live is { IsFramed: false } && Playback.Video.Phase.Peek() == Playback.Video.SwitchPhase.Idle)
                    Playback.Video.Phase.Value = Playback.Video.SwitchPhase.Attaching;
                _live?.Tick(_nowMs);
            }

            /// <summary>Open the deck's track when the deck lands on a video, stop when it leaves video. UI thread.</summary>
            public void Follow()
            {
                Playback.State st = Playback.Snap();
                var facts = Playback.DeckVideo.Peek();
                bool video = facts.OnVideo && !facts.Remote;
                string id = st.CurrentId.IsEmpty ? "" : st.CurrentId.Text;
                string followed = video ? id : "";
                if (string.Equals(followed, _followed, StringComparison.Ordinal)) return;
                _followed = followed;
                if (!video || id.Length == 0)
                {
                    Log.Info("video", "[inspect.video] stop deck=" + (id.Length == 0 ? "-" : id) + " (not on video)");
                    _live = null;
                    _liveSource = null;
                    Player.Stop();
                    Playback.Video.Source.Value = null;
                    Playback.Video.Phase.Value = Playback.Video.SwitchPhase.Idle;
                    return;
                }
                FluentGpu.Media.SizeI natural = id.EndsWith(":tr26", StringComparison.Ordinal) ? new FluentGpu.Media.SizeI(1920, 1080) : new FluentGpu.Media.SizeI(1440, 1080);
                _opens++;
                _backend.Next = (natural, id);
                _liveSource = new Playback.Video.VideoSource("inspect:video:" + id, NaturalWidth: natural.Width,
                    NaturalHeight: natural.Height, PlayableUri: id);
                Playback.Video.Source.Value = _liveSource;
                Playback.Video.Phase.Value = Playback.Video.SwitchPhase.Attaching;
                Log.Info("video", "[inspect.video] open #" + _opens + " deck=" + id + " natural=" + natural.Width + "x" + natural.Height +
                    " openMs=" + _openMs + " plan=" + (_opens == 1 ? "first" : "switch"));
                _ = Player.OpenAsync(FluentGpu.Media.MediaSource.FromUri("inspect://video/" + _opens + ".mp4"),
                    new FluentGpu.Media.MediaOpenOptions { StartPaused = false });
                _ = Player.PlayAsync();
            }

            void Framed(Session s)
            {
                // The host's own observer of the bound player bumps Playback.Video.FirstFrame and moves the phase (a non-MF clear session
                // counts a known natural size as framed, so the natural size is published with the first frame).
                if (!ReferenceEquals(s, _live)) return;
                Log.Info("video", "[inspect.video] first.frame deck=" + s.Deck + " natural=" + s.Natural.Width + "x" + s.Natural.Height +
                    " afterMs=" + (_nowMs - s.StartMs));
            }

            sealed class Backend(ScriptedVideo owner) : FluentGpu.Media.IMediaBackend
            {
                public (FluentGpu.Media.SizeI Natural, string Deck) Next;
                public FluentGpu.Media.MediaCapabilities Capabilities { get; } = new(true, false, false);
                public ValueTask<FluentGpu.Media.IMediaSession> OpenAsync(FluentGpu.Media.MediaSource source, FluentGpu.Media.MediaOpenOptions opts,
                    CancellationToken ct)
                {
                    var session = new Session(owner, Next.Natural, Next.Deck, (nuint)(0x5C00 + owner._opens));
                    owner._live = session;
                    return ValueTask.FromResult<FluentGpu.Media.IMediaSession>(session);
                }
            }

            sealed class Session(ScriptedVideo owner, FluentGpu.Media.SizeI natural, string deck, nuint handle)
                : FluentGpu.Media.IMediaSession, FluentGpu.Media.IVideoSurfaceSession, FluentGpu.Media.IVideoPumpSource
            {
                FluentGpu.Media.MediaSignalSink? _sink;
                bool _meta, _framed, _deferredLogged, _tookOver, _paused;
                public long StartMs = -1;
                public FluentGpu.Media.SizeI Natural => natural;
                public bool IsFramed => _framed;
                public string Deck => deck;
                public event Action? PumpRequested;

                public void ConnectSignals(FluentGpu.Media.MediaSignalSink sink)
                {
                    _sink = sink;
                    sink.State(FluentGpu.Media.PlaybackState.Opening);
                    sink.ExpectedNaturalSize(natural);
                }

                public void Tick(long nowMs)
                {
                    if (_sink is not { } sink) return;
                    if (StartMs < 0) StartMs = nowMs;
                    long t = nowMs - StartMs;
                    if (!_meta && t >= owner._openMs / 2)
                    {
                        _meta = true;
                        sink.Duration(TimeSpan.FromMinutes(4));
                        sink.State(FluentGpu.Media.PlaybackState.Buffering);
                        PumpRequested?.Invoke();
                    }
                    if (!_framed && t >= owner._openMs)
                    {
                        _framed = true;
                        sink.NaturalSize(natural);
                        sink.VideoSurface(new FluentGpu.Pal.VideoSurfaceId(1));
                        sink.State(_paused ? FluentGpu.Media.PlaybackState.Paused : FluentGpu.Media.PlaybackState.Playing);
                        owner.Framed(this);
                        PumpRequested?.Invoke();
                    }
                }

                public void PumpVideo(FluentGpu.Media.VideoBinding binding, RectF videoRect, float scale) => PumpGeometry(binding, videoRect, scale);
                public void PumpState() { }
                public void PumpGeometry(FluentGpu.Media.VideoBinding binding, RectF videoRect, float scale)
                {
                    if (!binding.IsValid || !_meta || videoRect.W <= 0f || videoRect.H <= 0f) return;
                    // As the clear session does: a slot that shows another picture is not taken over before this source's first frame.
                    if (!_framed && binding.ShowsOtherPicture(handle))
                    {
                        if (!_deferredLogged)
                        {
                            _deferredLogged = true;
                            Log.Info("video", "[inspect.video] defer deck=" + deck + " token=" + binding.Token + " (the slot shows another picture)");
                        }
                        return;
                    }
                    binding.Bind(handle);
                    binding.SetStreamSize(natural, pinned: true);   // as the protected session: the stream is the natural size, whatever the rect
                    binding.Place(videoRect);
                    if (!_tookOver)
                    {
                        _tookOver = true;
                        Log.Info("video", "[inspect.video] take.over deck=" + deck + " token=" + binding.Token + " framed=" + _framed +
                            " rect=" + (int)videoRect.W + "x" + (int)videoRect.H + " natural=" + natural.Width + "x" + natural.Height);
                    }
                }

                public ValueTask PlayAsync() { _paused = false; if (_framed) _sink?.State(FluentGpu.Media.PlaybackState.Playing); return ValueTask.CompletedTask; }
                public ValueTask PauseAsync() { _paused = true; if (_framed) _sink?.State(FluentGpu.Media.PlaybackState.Paused); return ValueTask.CompletedTask; }
                public ValueTask SeekAsync(TimeSpan to, FluentGpu.Media.SeekMode mode) => ValueTask.CompletedTask;
                public void SetRate(double rate) { }
                public void SetVolume(double volume) { }
                public void SetMuted(bool muted) { }
                public FluentGpu.Media.VideoDelivery Video => _meta
                    ? new FluentGpu.Media.VideoDelivery.CompositedSurface(new FluentGpu.Pal.VideoSurfaceId(1), natural, IsHdr: false)
                    : FluentGpu.Media.VideoDelivery.None;
                public ValueTask DisposeAsync() { _sink = null; return ValueTask.CompletedTask; }
            }
        }
    }
}
