// ── Screens/Diagnostics.Inspect.Downloads.cs ───────────────────────────────────────────────────────────────────────────
// The downloads doors (offline-transfer-engine-implementation.md §13):
//   `state kind=downloads value=<board>`        a fabricated board through Transfers.Stage (the pictures, §13.1)
//   `downloads do=<verb> ...`                   the engine on the fixture provider (the behaviour, §13.2)
//   `wavee://diag?cmd=downloads&mode=...`       the real window (§13.3)
//   `downloads do=standin id=<page> group=<collection>`  M5: a page's header saves (and links) another collection, the fixture's for a loaded list
//   `downloads do=finished n=12 [max=]`         M5: the indicator's "Downloaded · 12 songs" note, held (with max=: cleared after 4 s, as a collection
//                                               finishing posts it)
//   `downloads do=press id=<page>`              M5: the header control's press (Download, Retry; verb=cancel: the remove confirm's Remove; verb=pause|resume:
//                                               the Downloads page's collection Pause / Resume), the
//                                               verb a Compact More menu row runs
//   `downloads do=header id=<page> [max=ms]`    M5: the page's header state (max=: after watching it that long), words and mark, as the control and the status line read them
//
// Role: SHELL (UI thread; stages Transfers.Board through Transfers.Stage, writes the board's figure signals for `step`,
// reads the board for the snapshot)
//
// THE PATH. `state kind=downloads` publishes a whole made-up board, rows, totals, issues and the live figures, through
// `Transfers.Stage`, which makes every engine verb inert while it stands; the Downloads page draws it as it would draw the
// engine's. `downloads do=step n=` advances the staged figures n ticks of the engine's 4 Hz publish, writing only the figure
// signals. `value=none` (or the next `mount`, or `do=start`) puts the real board back. `downloads do=start` runs the REAL
// engine (Transfers.Engine.cs) in the scratch profile on the fixture provider only, with a staged environment; the other
// engine verbs drive it (DownloadsEngine, shared with the diag link's `mode=fixture` script) and `do=wait` lets wall time
// pass. The snapshot is the engine's JSON when it runs, the board's otherwise.

using System.Globalization;
using System.Text.Json;

namespace Wavee;

public static partial class Diagnostics
{
    public sealed partial class InspectSession
    {
        /// <summary>The boards `state kind=downloads value=` stages, in the order `help` lists them.</summary>
        internal static readonly string[] DownloadsCases =
            ["none", "empty", "waiting", "active", "blocked-storage", "blocked-metered", "blocked-offline", "paused", "error", "mixed", "many"];

        /// <summary>The `downloads do=` verbs, in the order `help` lists them.</summary>
        internal static readonly string[] DownloadsVerbs =
            ["snapshot", "step", "start", "add", "env", "policy", "verb", "wait", "suspend", "resume", "move", "sweep", "stop", "crash", "standin", "finished",
             "header", "press"];

        /// <summary>True while a `state kind=downloads` board stands: the next mount puts the real board back.</summary>
        bool _downloadsStaged;

        /// <summary>`state kind=downloads value=&lt;board&gt;`.</summary>
        string DownloadsState(int id, string name, Inspect.Args a)
        {
            string v = a.Has("value") ? a.Str("value").ToLowerInvariant() : "mixed";
            if (Array.IndexOf(DownloadsCases, v) < 0)
                return Inspect.Reply.Fail(id, name, "state kind=downloads wants value=" + string.Join("|", DownloadsCases) + ", not '" + v + "'");
            DownloadsDoors.Stage(v == "none" ? null : DownloadsBoards.Build(v, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            _downloadsStaged = v != "none";
            if (!a.Has("trace") && a.Bool("settle", true)) RunFramesIfMounted(30);
            return Settled(id, name, a, w =>
            {
                w.WriteString("kind", "downloads");
                w.WriteString("value", v);
                DownloadsDoors.WriteSummary(w);
            });
        }

        /// <summary>A mount puts the real board back after a staged one.</summary>
        void RestoreDownloads()
        {
            if (!_downloadsStaged) return;
            _downloadsStaged = false;
            DownloadsDoors.Stage(null);
        }

        /// <summary>`downloads do=&lt;verb&gt; ...` (plan §13.2).</summary>
        string DownloadsVerb(int id, string name, Inspect.Args a)
        {
            string verb = a.Has("do") ? a.Str("do").ToLowerInvariant() : "snapshot";
            switch (verb)
            {
                case "snapshot":
                    return Inspect.Reply.Ok(id, name, w =>
                    {
                        w.WriteString("do", verb);
                        DownloadsDoors.Write(w);
                    });
                case "step":
                {
                    if (!DownloadsDoors.CanStep)
                        return Inspect.Reply.Fail(id, name, "downloads do=step advances a staged board only (state kind=downloads value=active first)");
                    int n = a.Int("n", 1), per = a.Int("frames", 15);
                    int frames = 0;
                    for (int t = 0; t < n; t++)
                    {
                        DownloadsDoors.Tick();
                        if (_shell is not null && per > 0) { RunFrames(per); frames += per; }
                    }
                    return Inspect.Reply.Ok(id, name, w =>
                    {
                        w.WriteString("do", verb);
                        w.WriteNumber("ticks", n);
                        w.WriteNumber("frames", frames);
                        DownloadsDoors.WriteTotalFigures(w);
                    });
                }
                case "wait":
                    return DownloadsWait(id, name, a);
                case "standin":
                {
                    if (!a.Has("id") || !a.Has("group"))
                        return Inspect.Reply.Fail(id, name, "downloads do=standin wants id=<playlist or album uri> group=<fixture:playlist:12>");
                    var page = new EntityUri(EntityId.Parse(a.Str("id").AsSpan()));
                    if (!page.IsValid || !OfflineUi.Carries(page.Kind)) return Inspect.Reply.Fail(id, name, "downloads do=standin: '" + a.Str("id") + "' is no playlist or album");
                    OfflineUi.StandIn(page, new CollectionKey(a.Str("group")));
                    if (_shell is not null) RunFrames(20);
                    return Inspect.Reply.Ok(id, name, w =>
                    {
                        w.WriteString("do", verb);
                        w.WriteString("page", page.Text);
                        w.WriteString("collection", a.Str("group"));
                    });
                }
                case "finished":
                {
                    int n = a.Int("n", 12);
                    if (a.Has("max")) OfflineUi.StageFinished(n);
                    else OfflineUi.HoldFinished(n);
                    if (_shell is not null) RunFrames(20);
                    return Inspect.Reply.Ok(id, name, w =>
                    {
                        w.WriteString("do", verb);
                        w.WriteString("note", OfflineUi.Finished.Peek());
                    });
                }
                case "press":
                {
                    if (!a.Has("id")) return Inspect.Reply.Fail(id, name, "downloads do=press wants id=<page uri>");
                    var page = new EntityUri(EntityId.Parse(a.Str("id").AsSpan()));
                    string act = a.Has("verb") ? a.Str("verb") : "";
                    bool remove = act == "cancel", pause = act is "pause" or "resume";
                    bool whole = !remove && !pause && OfflineUi.Press(page);
                    if (remove) OfflineUi.Remove(page);
                    if (pause && OfflineUi.HeaderOf(page).Key is { IsValid: true } key) OfflineUi.SetPaused(key, act == "pause");
                    // The verbs commit on offline.db's thread: pace frames to the wall clock until the header shows it (at most 3 s).
                    OfflineHeaderPhase before = OfflineUi.HeaderOf(page).Phase;
                    for (long until = Environment.TickCount64 + 3_000; Environment.TickCount64 < until;)
                    {
                        PumpDownloads(1);
                        OfflineHeaderPhase now = OfflineUi.HeaderOf(page).Phase;
                        if (act == "pause" ? now == OfflineHeaderPhase.Paused : act == "resume" ? now != OfflineHeaderPhase.Paused : now != before) break;
                        Thread.Sleep(15);
                    }
                    if (_shell is not null) RunFrames(20);
                    return Inspect.Reply.Ok(id, name, w =>
                    {
                        w.WriteString("do", verb);
                        w.WriteString("phase", OfflineUi.HeaderOf(page).Phase.ToString());
                        w.WriteBoolean("verb", whole || remove || pause);
                    });
                }
                case "header":
                {
                    if (!a.Has("id")) return Inspect.Reply.Fail(id, name, "downloads do=header wants id=<page uri>");
                    var page = new EntityUri(EntityId.Parse(a.Str("id").AsSpan()));
                    // With max=: watch it that many ms on the wall clock first (the engine runs on real threads), as do=wait paces, never failing.
                    if (a.Has("max"))
                        for (long until = Environment.TickCount64 + a.Int("max", 0); Environment.TickCount64 < until;) { PumpDownloads(1); Thread.Sleep(15); }
                    OfflineHeader h = OfflineUi.HeaderOf(page);
                    return Inspect.Reply.Ok(id, name, w =>
                    {
                        w.WriteString("do", verb);
                        w.WriteString("page", page.Text);
                        w.WriteString("phase", h.Phase.ToString());
                        w.WriteString("collection", h.Key.Value ?? "");
                        w.WriteString("label", h.Label);
                        w.WriteString("caption", h.Caption);
                        w.WriteNumber("ready", h.Ready);
                        w.WriteNumber("total", h.Total);
                        w.WriteNumber("failed", h.Failed);
                        w.WriteNumber("links", Offline.LinkCount);
                    });
                }
                default:
                {
                    if (Array.IndexOf(DownloadsVerbs, verb) < 0)
                        return Inspect.Reply.Fail(id, name, "downloads wants do=" + string.Join("|", DownloadsVerbs) + ", not '" + verb + "'");
                    if (verb == "start" && _downloadsStaged) { _downloadsStaged = false; DownloadsDoors.Stage(null); }
                    if (verb == "start" && _shell is null) Transfers.Post = Playback.ToUi;   // between mounts: park for the UI thread, never inline
                    bool ok = DownloadsEngine.Run(verb, k => k == "gates" ? (a.Has(k) ? string.Join(",", a.List(k)) : null) : a.Has(k) ? a.Str(k) : null,
                        out string error, out Action<Utf8JsonWriter>? extra);
                    PumpDownloads(verb is "stop" or "crash" ? 0 : 4);
                    void Body(Utf8JsonWriter w)
                    {
                        w.WriteString("do", verb);
                        w.WriteBoolean("engine", Transfers.Running);
                        extra?.Invoke(w);
                        WriteStatus(w, Transfers.Status);
                    }
                    return ok ? Inspect.Reply.Ok(id, name, Body) : Inspect.Reply.Fail(id, name, error, Body);
                }
            }
        }

        /// <summary>`downloads do=wait until= max=`: frames paced to the wall clock (the engine runs on real threads) until the
        /// condition holds. Replies with the time it took; fails when <c>max</c> passes first.</summary>
        string DownloadsWait(int id, string name, Inspect.Args a)
        {
            string until = a.Str("until", "idle").ToLowerInvariant();
            int max = a.Int("max", 20_000);
            if (!Transfers.Running) return Inspect.Reply.Fail(id, name, "engine not running (downloads do=start first)");
            long start = Environment.TickCount64;
            DownloadsEngine.Barrier();
            long passes = Transfers.Status.Passes;
            bool met = false;
            while (Environment.TickCount64 - start < max)
            {
                TransferStatus st = Transfers.Status;
                if (!Transfers.Running) break;
                if (st.Passes > passes + 1 && DownloadsEngine.Holds(until, in st)) { met = true; break; }
                PumpDownloads(1);
                Thread.Sleep(15);
            }
            DownloadsEngine.Barrier();
            PumpDownloads(4);
            long ms = Environment.TickCount64 - start;
            void Body(Utf8JsonWriter w)
            {
                w.WriteString("do", "wait");
                w.WriteString("until", until);
                w.WriteBoolean("met", met);
                w.WriteNumber("ms", ms);
                WriteStatus(w, Transfers.Status);
            }
            return met ? Inspect.Reply.Ok(id, name, Body) : Inspect.Reply.Fail(id, name, "wait until=" + until + " did not hold within " + max + " ms", Body);
        }

        /// <summary>The engine's posts reach the board: frames when mounted, the parked posts when not.</summary>
        void PumpDownloads(int frames)
        {
            if (_shell is not null) { if (frames > 0) RunFrames(frames); }
            else Shell.Headless.RunParked(static a => a());
        }

        static void WriteStatus(Utf8JsonWriter w, in TransferStatus st)
        {
            w.WriteStartObject("status");
            w.WriteBoolean("loaded", st.Loaded);
            w.WriteBoolean("lockHeld", st.LockHeld);
            w.WriteNumber("pending", st.Pending);
            w.WriteNumber("active", st.Active);
            w.WriteNumber("queued", st.Queued);
            w.WriteNumber("blocked", st.Blocked);
            w.WriteNumber("failed", st.Failed);
            w.WriteNumber("done", st.Done);
            w.WriteEndObject();
        }
    }

    /// <summary>The engine verbs of both doors (plan §13.2, §13.3's script): the inspector's `downloads do=` and the diag link's
    /// `mode=fixture` lines. Arguments arrive by name as text. UI thread.</summary>
    internal static class DownloadsEngine
    {
        static TransferEnvironment s_env;
        static TransferPolicy s_policy;

        /// <summary>The fixture's own root: &lt;LocalFolder&gt;\Offline\fixture.</summary>
        internal static string FixtureRoot => Path.Combine(Platform.LocalFolder, "Offline", Transfers.Fixture.RootId);

        static int LocalMinute() { DateTime now = DateTime.Now; return now.Hour * 60 + now.Minute; }

        /// <summary>Every command queued so far has been applied (the snapshot is the scheduler's barrier).</summary>
        internal static void Barrier()
        {
            try { Transfers.SnapshotAsync()?.Wait(5_000); }
            catch (AggregateException) { }
            // ...and the pass after it published its counts (the snapshot is answered before that pass runs).
            long passes = Transfers.Status.Passes, until = Environment.TickCount64 + 1_000;
            while (Transfers.Running && Transfers.Status.Passes <= passes && Environment.TickCount64 < until) Thread.Sleep(2);
        }

        internal static bool Holds(string until, in TransferStatus st) => until switch
        {
            "done" => st.Loaded && st.Pending == 0,
            "failed" => st.Failed > 0,
            "blocked" => st.Loaded && st.Active == 0 && st.Blocked > 0 && st.Queued == st.Blocked,
            _ => st.Loaded && st.Active == 0 && st.Queued == st.Blocked,
        };

        static bool Flag(Func<string, string?> arg, string key, bool fallback)
            => arg(key) switch
            {
                null => fallback,
                "true" or "on" or "yes" or "1" => true,
                "false" or "off" or "no" or "0" => false,
                _ => fallback,
            };

        static int Number(Func<string, string?> arg, string key, int fallback)
            => arg(key) is { } t && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? (int)Math.Round(d) : fallback;

        static bool Size(Func<string, string?> arg, string key, out long bytes, out string error)
        {
            bytes = -1;
            error = "";
            if (arg(key) is not { } t) return true;
            if (t.StartsWith('-')) return true;                                           // negative: the real drive again
            if (Transfers.Fixture.TryParseBytes(t, out bytes)) return true;
            error = key + "= wants <n>[k|m|g], not '" + t + "'";
            return false;
        }

        /// <summary>One verb. False with <paramref name="error"/>: refused, nothing changed.</summary>
        internal static bool Run(string verb, Func<string, string?> arg, out string error, out Action<Utf8JsonWriter>? extra)
        {
            error = "";
            extra = null;
            if (verb != "start" && !Transfers.Running)
            {
                error = "engine not running (downloads do=start first)";
                return false;
            }
            // Another Wavee holds the offline folder (plan 13.5 run 24): this engine is read-only, so a verb that would write
            // offline.db is refused here, not answered ok and dropped by the engine.
            if (verb is "add" or "policy" or "verb" or "sweep" or "move" && Transfers.Status is { Loaded: true, LockHeld: false })
            {
                error = "refused: another Wavee holds this profile's offline folder (read-only)";
                return false;
            }
            switch (verb)
            {
                case "start":
                {
                    if (!Size(arg, "flush", out long flush, out error)) return false;
                    var options = new TransferOptions
                    {
                        DbFolder = Path.Combine(Platform.LocalFolder, "Offline"),
                        Roots = [new TransferRoot(Transfers.Fixture.RootId, FixtureRoot, Movable: true)],
                        Immediate = true,
                        OnCompleting = Offline.OnCompleting,   // the offline manager's guarded completion (offline plan §14, M2)
                    };
                    if (Number(arg, "idle", 0) is > 0 and var idle) options = options with { IdleTimeoutMs = idle };
                    if (Number(arg, "connect", 0) is > 0 and var connect) options = options with { ConnectTimeoutMs = connect };
                    if (flush > 0) options = options with { FlushBytes = flush };
                    Transfers.Fixture.AfterCrashCommit = static () => Transfers.CrashNow();
                    Transfers.Use(options);
                    Transfers.Register(Transfers.Fixture.Create(FixtureRoot));
                    s_env = new TransferEnvironment(Online: true, Portal: false, Metered: false, OnBattery: false, BatterySaver: false,
                        PlaybackDemand.Idle, LocalMinute());
                    Transfers.StageEnvironment(s_env);
                    s_policy = new TransferPolicy(PausedAll: false, AllowMetered: false, AllowOnBattery: true, WindowStart: 0, WindowEnd: 0, CapBytesPerSecond: 0);
                    Transfers.SetPolicy(in s_policy);
                    Barrier();
                    extra = static w =>
                    {
                        w.WriteString("root", FixtureRoot);
                        if (OfflineDb.Current is { } db)
                        {
                            w.WriteNumber("schema", db.Facts.Schema);
                            w.WriteString("journalMode", db.Facts.JournalMode);
                            w.WriteString("dbStatus", db.Facts.Status.ToString());
                        }
                    };
                    return true;
                }
                case "add":
                {
                    if (!Size(arg, "bytes", out long bytes, out error)) return false;
                    if (bytes < 0) bytes = 8L << 20;
                    string cls = arg("class") ?? "user";
                    TransferClass klass = cls switch
                    {
                        "interactive" => TransferClass.Interactive,
                        "prefetch" => TransferClass.Prefetch,
                        "repair" => TransferClass.Repair,
                        _ => TransferClass.User,
                    };
                    if (!Transfers.Fixture.TryAdd(Number(arg, "files", 1), bytes, arg("group") ?? Transfers.Fixture.DefaultGroup, klass,
                            Number(arg, "parts", 1), arg("fault") ?? "", out IReadOnlyList<TransferRequest> requests, out error))
                        return false;
                    Transfers.Enqueue(requests);
                    Barrier();
                    extra = w =>
                    {
                        w.WriteStartArray("ids");
                        foreach (TransferRequest r in requests) w.WriteStringValue(r.Id.Value);
                        w.WriteEndArray();
                    };
                    return true;
                }
                case "env":
                {
                    if (!Size(arg, "free", out long free, out error) || !Size(arg, "total", out long total, out error)) return false;
                    PlaybackDemand playback = arg("playback") switch
                    {
                        "streaming" => PlaybackDemand.Streaming,
                        "urgent" => PlaybackDemand.Urgent,
                        "idle" => PlaybackDemand.Idle,
                        _ => s_env.Playback,
                    };
                    s_env = new TransferEnvironment(Flag(arg, "online", s_env.Online), Flag(arg, "portal", s_env.Portal), Flag(arg, "metered", s_env.Metered),
                        Flag(arg, "battery", s_env.OnBattery), Flag(arg, "saver", s_env.BatterySaver), playback, Number(arg, "minute", s_env.LocalMinute));
                    Transfers.StageEnvironment(s_env);
                    if (arg("free") is not null || arg("total") is not null) Transfers.StageVolume(free, total);
                    Barrier();
                    return true;
                }
                case "policy":
                {
                    if (!Size(arg, "quota", out long quota, out error)) return false;
                    int ws = s_policy.WindowStart, we = s_policy.WindowEnd;
                    if (arg("window") is { } window)
                    {
                        string[] parts = window.Split('-');
                        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out ws)
                            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out we) || ws is < 0 or > 1_439 || we is < 0 or > 1_439)
                        {
                            error = "window= wants start-end in minutes after midnight (60-420), not '" + window + "'";
                            return false;
                        }
                    }
                    s_policy = new TransferPolicy(Flag(arg, "paused", s_policy.PausedAll), Flag(arg, "metered", s_policy.AllowMetered),
                        Flag(arg, "battery", s_policy.AllowOnBattery), ws, we,
                        arg("cap") is null ? s_policy.CapBytesPerSecond : Number(arg, "cap", 0) * 1024L,
                        arg("quota") is null ? s_policy.QuotaBytes : Math.Max(0, quota));
                    Transfers.SetPolicy(in s_policy);
                    Barrier();
                    return true;
                }
                case "verb":
                {
                    string group = arg("group") ?? Transfers.Fixture.DefaultGroup;
                    string? idText = arg("id");
                    var id = idText is { Length: > 0 } ? new TransferId(idText) : default;
                    GateOverride gates = GateOverride.None;
                    foreach (string g in (arg("gates") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        gates |= g switch { "metered" => GateOverride.Metered, "battery" => GateOverride.Battery, "schedule" => GateOverride.Schedule, "all" => GateOverride.All, _ => GateOverride.None };
                    switch (arg("verb"))
                    {
                        case "pause": Transfers.PauseGroup(group, true); break;
                        case "resume": Transfers.PauseGroup(group, false); break;
                        case "cancel": if (id.IsValid) Transfers.Cancel(id); else Transfers.CancelGroup(group); break;
                        case "retry": if (id.IsValid) Transfers.Retry(id); else Transfers.RetryGroup(group); break;
                        case "boost" when id.IsValid: Transfers.Boost(id, gates); break;
                        case "forget" when id.IsValid: Transfers.Forget(id); break;
                        default:
                            error = "do=verb wants verb=pause|resume|cancel|retry|boost|forget (boost and forget with id=)";
                            return false;
                    }
                    Barrier();
                    return true;
                }
                case "suspend":
                    Transfers.Suspend();
                    Barrier();
                    return true;
                case "resume":
                    Transfers.Resume();
                    Barrier();
                    return true;
                case "sweep":
                    Transfers.SweepNow();
                    Barrier();
                    return true;
                case "move":
                {
                    if (arg("to") is not { Length: > 0 } to) { error = "do=move wants to=<folder>"; return false; }
                    RootMoveMode mode = arg("mode") switch
                    {
                        "empty-delete" => RootMoveMode.StartEmptyDeleteOld,
                        "empty-keep" => RootMoveMode.StartEmptyKeepOld,
                        _ => RootMoveMode.Move,
                    };
                    Transfers.MoveRoot(Transfers.Fixture.RootId, Path.GetFullPath(to), mode);
                    Barrier();
                    return true;
                }
                case "stop":
                {
                    long t0 = Environment.TickCount64;
                    bool joined = Transfers.StopEngine(2_000);
                    long ms = Environment.TickCount64 - t0;
                    extra = w => { w.WriteNumber("ms", ms); w.WriteBoolean("joined", joined); };
                    return true;
                }
                case "crash":
                    Transfers.CrashNow();
                    return true;
            }
            error = "downloads do=" + verb + " is not an engine verb";
            return false;
        }

        /// <summary>The diag link's script (§13.3, `mode=fixture&amp;file=`): one `add` / `env` / `policy` / `verb` line each
        /// (`add files=3 bytes=8m fault=reset@4m`). Returns the lines run, or the first refusal.</summary>
        internal static bool RunScript(string path, out string result)
        {
            string[] lines;
            try { lines = File.ReadAllLines(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                result = "script not read: " + ex.GetType().Name;
                return false;
            }
            int ran = 0;
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                string[] tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                string verb = tokens[0].StartsWith("do=", StringComparison.Ordinal) ? tokens[0][3..] : tokens[0];
                if (verb is not ("add" or "env" or "policy" or "verb"))
                {
                    result = "line " + (ran + 1) + ": '" + verb + "' is not add|env|policy|verb";
                    return false;
                }
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 1; i < tokens.Length; i++)
                {
                    int eq = tokens[i].IndexOf('=');
                    if (eq > 0) map[tokens[i][..eq]] = tokens[i][(eq + 1)..];
                }
                if (!Run(verb, k => map.TryGetValue(k, out string? v) ? v : null, out string error, out _))
                {
                    result = "line " + (ran + 1) + ": " + error;
                    return false;
                }
                ran++;
            }
            result = ran.ToString(CultureInfo.InvariantCulture) + " lines";
            return true;
        }

        /// <summary>The real window's fixture (§13.3): the fixture's own root joins the running engine, the provider registers.</summary>
        internal static bool UseFixtureInWindow(out string error)
        {
            error = "";
            if (!Transfers.Running) { error = "engine not running"; return false; }
            Transfers.Fixture fixture;
            try { fixture = Transfers.Fixture.Current ?? Transfers.Fixture.Create(FixtureRoot); }
            catch (InvalidOperationException ex) { error = ex.Message; return false; }
            Transfers.AddRoot(fixture.Root);
            Transfers.Register(fixture);
            s_env = default;
            return true;
        }
    }

    /// <summary>The board the doors stage and the snapshot both doors write (plan §13.1, §13.3). UI thread.</summary>
    internal static class DownloadsDoors
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const int SnapshotRows = 200;
        /// <summary>One tick of the engine's figures (4 Hz).</summary>
        const double TickSeconds = 0.25;

        /// <summary>The staged board's figures (mutated in place by <see cref="Tick"/>); null when the real board stands.</summary>
        static LiveFigures[]? s_figures;

        /// <summary>The transfer engine runs (App.BootCore in a window, `downloads do=start` in the inspector).</summary>
        internal static bool EngineRunning => Transfers.Running;

        public static bool CanStep => Transfers.Staged && s_figures is not null;

        /// <summary>Publish <paramref name="board"/> through Transfers.Stage, or put the real board back (null).</summary>
        public static void Stage(TransferStaged? board)
        {
            s_figures = board?.Figures;
            Transfers.Stage(board);
        }

        /// <summary>One 4 Hz tick of the staged figures: every running slot gains a quarter second at its rate (it never
        /// finishes: a staged row stays running), and the totals follow. Writes the figure signals only; allocates nothing.</summary>
        public static void Tick()
        {
            LiveFigures[]? figures = s_figures;
            if (figures is null) return;
            long gained = 0;
            int total = -1;
            for (int i = 0; i < figures.Length; i++)
            {
                ref LiveFigures f = ref figures[i];
                if (f.Slot == TransferBoard.TotalSlot) { total = i; continue; }
                if (f.Total <= 0 || f.Rate <= 0) continue;
                long step = Math.Min((long)(f.Rate * TickSeconds), Math.Max(0, f.Total - 1 - f.Done));
                f.Done += step;
                gained += step;
                f.Eta = TransferRules.EtaSeconds(f.Total - f.Done, f.Rate, 20);
                Apply(in f);
            }
            if (total < 0) return;
            ref LiveFigures t = ref figures[total];
            t.Done = Math.Min(t.Total, t.Done + gained);
            t.Eta = TransferRules.EtaSeconds(t.Total - t.Done, t.Rate, 20);
            Apply(in t);
        }

        /// <summary>The figure signals of one slot, as the engine's 4 Hz apply writes them (Transfers.Host.cs, ApplyFigures).</summary>
        static void Apply(in LiveFigures f)
        {
            TransferBoard board = Transfers.Board;
            float fraction = f.Total > 0 ? (float)Math.Clamp((double)f.Done / f.Total, 0, 1) : 0f;
            if (f.Slot == TransferBoard.TotalSlot)
            {
                board.TotalFraction.SetIfChanged(fraction);
                board.TotalSpeedKey.Value = TransferRules.SpeedKey(f.Rate);
                board.TotalEtaKey.Value = f.Eta;
                board.TotalDoneKey.Value = TransferRules.BytesKey(f.Done);
                return;
            }
            if ((uint)f.Slot >= (uint)TransferBoard.Slots) return;
            LiveSlot slot = board.Live[f.Slot];
            slot.Fraction.SetIfChanged(fraction);
            slot.SpeedKey.Value = TransferRules.SpeedKey(f.Rate);
            slot.EtaKey.Value = f.Eta;
            slot.DoneKey.Value = TransferRules.BytesKey(f.Done);
        }

        // ── the replies ───────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The `state kind=downloads` reply: rows (items and group headers, as the list draws them), items, running,
        /// waiting, problems, banner.</summary>
        public static void WriteSummary(Utf8JsonWriter w)
        {
            IReadOnlyList<TransferRowFacts> rows = Transfers.Board.Rows.Peek();
            int running = 0, waiting = 0, problems = 0;
            var groups = new HashSet<string>(StringComparer.Ordinal);
            foreach (TransferRowFacts r in rows)
            {
                groups.Add(r.GroupId);
                switch (r.State)
                {
                    case TransferState.Active or TransferState.Committing: running++; break;
                    case TransferState.Queued: waiting++; break;
                    case TransferState.Failed: problems++; break;
                }
            }
            w.WriteNumber("rows", rows.Count + groups.Count);
            w.WriteNumber("items", rows.Count);
            w.WriteNumber("groups", groups.Count);
            w.WriteNumber("running", running);
            w.WriteNumber("waiting", waiting);
            w.WriteNumber("problems", problems);
            w.WriteNumber("issues", Transfers.Board.Issues.Peek().Count);
            w.WriteString("banner", BannerWord(Banner(rows)));
            w.WriteBoolean("staged", Transfers.Staged);
        }

        /// <summary>The totals' figures after a `step`.</summary>
        public static void WriteTotalFigures(Utf8JsonWriter w)
        {
            TransferBoard b = Transfers.Board;
            w.WriteNumber("fraction", Math.Round(b.TotalFraction.Peek(), 4));
            w.WriteString("speed", TransferText.Speed(b.TotalSpeedKey.Peek()));
            w.WriteString("done", TransferText.Bytes(b.TotalDoneKey.Peek()));
            w.WriteNumber("etaS", b.TotalEtaKey.Peek());
        }

        /// <summary>The snapshot (plan §13.3), the same object from `downloads do=snapshot` and the diag link. Rows capped at
        /// 200; `rowsTotal` says how many there are. The engine's own parts are null until the engine runs.</summary>
        public static void Write(Utf8JsonWriter w)
        {
            if (!Transfers.Staged && EngineSnapshot() is { } engine)
            {
                // The engine's own (§13.3), written on its thread; the board's banner and the fixture's counters beside it.
                using (JsonDocument doc = JsonDocument.Parse(engine))
                    foreach (JsonProperty p in doc.RootElement.EnumerateObject()) p.WriteTo(w);
                w.WriteBoolean("staged", false);
                w.WriteString("banner", BannerWord(Banner(Transfers.Board.Rows.Peek())));
                WriteFixture(w);
                return;
            }
            TransferBoard b = Transfers.Board;
            IReadOnlyList<TransferRowFacts> rows = b.Rows.Peek();
            TransferTotals totals = b.Totals.Peek();
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            w.WriteString("at", DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", Inv));
            w.WriteNumber("schema", 1);
            w.WriteString("lock", EngineRunning ? "held" : "none");
            w.WriteBoolean("engine", EngineRunning);
            w.WriteBoolean("staged", Transfers.Staged);
            w.WriteNull("env");
            w.WriteNull("policy");

            LiveFigures whole = Figures(TransferBoard.TotalSlot);
            w.WriteStartObject("totals");
            w.WriteNumber("running", totals.Running);
            w.WriteNumber("queued", totals.Queued);
            w.WriteNumber("failed", totals.Failed);
            w.WriteNumber("bps", (long)whole.Rate);
            w.WriteNumber("etaS", whole.Eta);
            w.WriteNumber("doneBytes", whole.Done);
            w.WriteNumber("totalBytes", totals.TotalBytes);
            w.WriteString("volume", totals.Volume);
            w.WriteNumber("freeBytes", totals.FreeBytes);
            w.WriteNumber("shortBy", totals.ShortBy);
            w.WriteBoolean("pausedAll", totals.PausedAll);
            w.WriteBoolean("readOnly", totals.ReadOnly);
            w.WriteString("banner", BannerWord(Banner(rows)));
            w.WriteEndObject();

            Span<int> reasons = stackalloc int[TransferRules.ReasonCount];
            foreach (TransferRowFacts r in rows) if (r.State == TransferState.Queued && (int)r.Reason < reasons.Length) reasons[(int)r.Reason]++;
            w.WriteStartObject("reasons");
            for (int i = 0; i < reasons.Length; i++) if (reasons[i] > 0) w.WriteNumber(((BlockReason)i).ToString(), reasons[i]);
            w.WriteEndObject();

            w.WriteStartArray("hosts");
            w.WriteEndArray();
            w.WriteStartArray("volumes");
            w.WriteEndArray();

            w.WriteNumber("rowsTotal", rows.Count);
            w.WriteStartArray("rows");
            for (int i = 0; i < rows.Count && i < SnapshotRows; i++)
            {
                TransferRowFacts r = rows[i];
                LiveFigures live = r.LiveSlot >= 0 ? Figures(r.LiveSlot) : default;
                w.WriteStartObject();
                w.WriteString("id", r.Id);
                w.WriteString("provider", r.ProviderId);
                w.WriteString("group", r.GroupId);
                w.WriteString("label", r.Label);
                w.WriteString("state", StateWord(r.State));
                w.WriteString("reason", r.Reason.ToString());
                if (r.ReasonDetail.Length > 0) w.WriteString("reasonDetail", r.ReasonDetail);
                w.WriteNumber("length", r.Length);
                w.WriteNumber("durable", r.DurableBytes);
                w.WriteNumber("received", r.LiveSlot >= 0 ? live.Done : r.DurableBytes);
                w.WriteNumber("bps", (long)live.Rate);
                w.WriteNumber("retryInMs", r.RetryAtUtcMs > now ? r.RetryAtUtcMs - now : 0);
                w.WriteString("lastFault", r.LastFault.ToString());
                w.WriteNumber("lastStatus", r.LastStatus);
                w.WriteString("override", r.Override.ToString());
                w.WriteBoolean("groupPaused", r.GroupPaused);
                w.WriteNumber("liveSlot", r.LiveSlot);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            IReadOnlyList<TransferIssue> issues = b.Issues.Peek();
            w.WriteStartArray("log");
            for (int i = 0; i < issues.Count; i++)
            {
                TransferIssue e = issues[i];
                w.WriteStartObject();
                w.WriteNumber("seq", issues.Count - i);
                w.WriteString("at", DateTimeOffset.FromUnixTimeMilliseconds(e.AtUtcMs).ToString("yyyy-MM-ddTHH:mm:ssZ", Inv));
                w.WriteString("id", e.Id);
                w.WriteString("label", e.Label);
                w.WriteString("event", EventWord(e.Event));
                w.WriteString("fault", e.Fault.ToString());
                w.WriteNumber("status", e.Status);
                w.WriteNumber("bytes", e.Bytes);
                w.WriteNumber("ms", e.Ms);
                w.WriteString("detail", "");
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteNull("sweep");
            w.WriteNull("move");

            WriteFixture(w);
        }

        /// <summary>The engine's snapshot bytes, or null when no engine runs (or it did not answer within 5 s).</summary>
        static byte[]? EngineSnapshot()
        {
            try
            {
                Task<byte[]>? ask = Transfers.SnapshotAsync();
                return ask is not null && ask.Wait(5_000) ? ask.Result : null;
            }
            catch (AggregateException) { return null; }
        }

        static void WriteFixture(Utf8JsonWriter w)
        {
            w.WriteStartObject("fixture");
            w.WriteNumber("files", Transfers.Fixture.FileCount);
            w.WriteNumber("requests", Transfers.Fixture.Requests);
            w.WriteNumber("faults", Transfers.Fixture.FaultsFired);
            w.WriteNumber("throttles", Transfers.Fixture.Throttles);
            w.WriteEndObject();
        }

        /// <summary>The figures of one slot: the staged ones, or the board's quantised keys read back (the real board).</summary>
        static LiveFigures Figures(int slot)
        {
            if (s_figures is { } staged)
            {
                foreach (LiveFigures f in staged) if (f.Slot == slot) return f;
                return new LiveFigures { Slot = slot, Eta = -1 };
            }
            TransferBoard b = Transfers.Board;
            if (slot == TransferBoard.TotalSlot)
                return new LiveFigures { Slot = slot, Done = BytesOf(b.TotalDoneKey.Peek()), Rate = b.TotalSpeedKey.Peek() * TransferRules.SpeedStep, Eta = b.TotalEtaKey.Peek() };
            if ((uint)slot >= (uint)TransferBoard.Slots) return new LiveFigures { Slot = slot, Eta = -1 };
            LiveSlot s = b.Live[slot];
            return new LiveFigures { Slot = slot, Done = BytesOf(s.DoneKey.Peek()), Rate = s.SpeedKey.Peek() * TransferRules.SpeedStep, Eta = s.EtaKey.Peek() };
        }

        static long BytesOf(long key)
            => TransferRules.BytesKeyIsGb(key) ? TransferRules.BytesKeyValue(key) * (1L << 30) / 10 : TransferRules.BytesKeyValue(key) << 20;

        static BlockReason Banner(IReadOnlyList<TransferRowFacts> rows)
        {
            Span<int> waiting = stackalloc int[TransferRules.ReasonCount];
            foreach (TransferRowFacts r in rows) if (r.State == TransferState.Queued && (int)r.Reason < waiting.Length) waiting[(int)r.Reason]++;
            return TransferRules.Banner(waiting, Connectivity.ShowsStrip);
        }

        static string BannerWord(BlockReason banner) => banner switch
        {
            BlockReason.None => "none",
            BlockReason.ReadOnly => "readonly",
            BlockReason.Storage => "storage",
            BlockReason.Auth => "signin",
            BlockReason.CaptivePortal => "portal",
            BlockReason.Offline => "offline",
            BlockReason.Metered => "metered",
            BlockReason.BatterySaver => "batterysaver",
            BlockReason.OnBattery => "onbattery",
            BlockReason.ScheduleWindow => "schedule",
            BlockReason.PausedAll => "paused",
            _ => banner.ToString().ToLowerInvariant(),
        };

        static string StateWord(byte state) => state switch
        {
            TransferState.Queued => "Queued",
            TransferState.Active => "Active",
            TransferState.Committing => "Committing",
            TransferState.Done => "Done",
            TransferState.Failed => "Failed",
            _ => state.ToString(Inv),
        };

        static string EventWord(byte e) => e switch
        {
            TransferEvent.Done => "done",
            TransferEvent.Retry => "retry",
            TransferEvent.Failed => "failed",
            TransferEvent.Blocked => "blocked",
            TransferEvent.Resumed => "resumed",
            TransferEvent.Cancelled => "cancelled",
            TransferEvent.Moved => "moved",
            _ => e.ToString(Inv),
        };

        // ── the diag link (plan §13.3) ─────────────────────────────────────────────────────────────────────────────────

        /// <summary>The fixture's own root in a real window: &lt;LocalFolder&gt;\Offline\fixture.</summary>
        static string FixtureRoot => Path.Combine(Platform.LocalFolder, "Offline", "fixture");

        /// <summary>UI THREAD, <c>wavee://diag?cmd=downloads&amp;mode=snapshot|fixture|fault|clear</c>. Replies `downloads
        /// &lt;result&gt; &lt;path or detail&gt;` in replies.tsv.</summary>
        public static void Apply(in DiagVerb v)
        {
            switch (v.Mode)
            {
                case "fault":
                {
                    string list = string.Join(",", v.Keys ?? []);
                    if (!Transfers.Fixture.TrySetFaults(list, out string error)) { Evidence.Reply("downloads", "failed", error); return; }
                    Log.Info("downloads", "downloads.diag faults -> " + list);
                    Evidence.Reply("downloads", "ok", list);
                    return;
                }
                case "clear":
                    try
                    {
                        Transfers.Fixture.Clear(FixtureRoot);
                        Evidence.Reply("downloads", "ok", FixtureRoot);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Log.Warn("downloads", "downloads.diag clear failed", ex);
                        Evidence.Reply("downloads", "failed", ex.GetType().Name);
                    }
                    return;
                case "fixture":
                {
                    // The fixture's own root joins the running engine, the provider registers, the script's lines run (§13.3).
                    if (!DownloadsEngine.UseFixtureInWindow(out string error)) { Evidence.Reply("downloads", "refused", error); return; }
                    if (v.File.Length == 0) { Evidence.Reply("downloads", "ok", FixtureRoot); return; }
                    bool ok = DownloadsEngine.RunScript(v.File, out string result);
                    Log.Info("downloads", "downloads.diag fixture " + v.File + " -> " + result);
                    Evidence.Reply("downloads", ok ? "ok" : "failed", result);
                    return;
                }
                default:
                    WriteSnapshotFile(v.Tag);
                    return;
            }
        }

        static void WriteSnapshotFile(string tag)
        {
            try
            {
                string dir = Path.Combine(Evidence.Root, "downloads");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, EvidenceReport.BundleFolderName(DateTime.Now, tag) + ".json");
                using (var stream = File.Create(path))
                using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                {
                    w.WriteStartObject();
                    Write(w);
                    w.WriteEndObject();
                }
                Log.Info("downloads", "downloads.diag snapshot -> " + path);
                Evidence.Reply("downloads", "ok", path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("downloads", "downloads.diag snapshot not written", ex);
                Evidence.Reply("downloads", "failed", ex.GetType().Name);
            }
        }
    }

    /// <summary>The fabricated boards of `state kind=downloads` (plan §13.1). Labels are proper nouns (the page's own words
    /// come from its strings); sizes in binary units, as the app shows them. Issue times are fixed (today 13:20 to 14:02
    /// local) so a picture's times repeat; a retry's wait is measured from now, as the page counts it.</summary>
    internal static class DownloadsBoards
    {
        const long MiB = 1L << 20, GiB = 1L << 30;

        sealed class Builder(long now)
        {
            public readonly long Now = now;
            public readonly List<TransferRowFacts> Rows = [];
            public readonly List<LiveFigures> Figures = [];
            public readonly List<TransferIssue> Issues = [];
            public long FreeBytes = 214 * GiB, ShortBy;
            public bool PausedAll;
            int _slot;

            /// <summary>A row. <paramref name="rate"/> &gt; 0 makes it running in the next live slot with <paramref name="done"/>
            /// received.</summary>
            public void Row(string groupId, string groupLabel, string provider, string label, long length, byte state,
                BlockReason reason, long done = 0, double rate = 0, TransferFault fault = TransferFault.None, int status = 0,
                long retryInMs = 0, GateOverride gates = GateOverride.None, bool groupPaused = false, string detail = "")
            {
                int slot = -1;
                if (rate > 0 && _slot < TransferBoard.Slots)
                {
                    slot = _slot++;
                    Figures.Add(new LiveFigures { Slot = slot, Done = done, Total = length, Rate = rate, Eta = TransferRules.EtaSeconds(length - done, rate, 20) });
                }
                string id = provider + ":" + Slug(label);
                Rows.Add(new TransferRowFacts(id, provider, groupId, groupLabel, label, length, slot >= 0 ? done - done % (8 * MiB) : done,
                    state, reason, detail, fault, status, retryInMs > 0 ? Now + retryInMs : 0, gates, groupPaused, slot, Rows.Count + 1));
            }

            public void Issue(int hour, int minute, string label, string provider, byte e, TransferFault fault, int status = 0, long bytes = 0, int ms = 0)
            {
                long at = new DateTimeOffset(DateTime.Today.AddHours(hour).AddMinutes(minute)).ToUnixTimeMilliseconds();
                Issues.Add(new TransferIssue(at, provider + ":" + Slug(label), label, e, fault, status, bytes, ms));
            }

            public TransferStaged Build()
            {
                int running = 0, queued = 0, failed = 0;
                long totalBytes = 0, doneBytes = 0;
                double rate = 0;
                bool readOnly = false;
                string auth = "";
                foreach (TransferRowFacts r in Rows)
                {
                    switch (r.State)
                    {
                        case TransferState.Active or TransferState.Committing: running++; break;
                        case TransferState.Queued: queued++; break;
                        case TransferState.Failed: failed++; break;
                    }
                    if (r.Reason == BlockReason.ReadOnly) readOnly = true;
                    if (r.Reason == BlockReason.Auth && auth.Length == 0) auth = r.ProviderId;
                    if (r.State == TransferState.Done) continue;
                    totalBytes += r.Length;
                    doneBytes += r.DurableBytes;
                }
                foreach (LiveFigures f in Figures)
                {
                    rate += f.Rate;
                    TransferRowFacts row = Rows.Find(r => r.LiveSlot == f.Slot);
                    doneBytes += f.Done - row.DurableBytes;
                }
                Figures.Add(new LiveFigures
                {
                    Slot = TransferBoard.TotalSlot, Done = doneBytes, Total = totalBytes, Rate = rate,
                    Eta = rate > 0 ? TransferRules.EtaSeconds(totalBytes - doneBytes, rate, 20) : -1,
                });
                Issues.Sort(static (a, b) => b.AtUtcMs.CompareTo(a.AtUtcMs));   // newest first
                var totals = new TransferTotals(running, queued, failed, totalBytes, "C:", FreeBytes, ShortBy, PausedAll, readOnly, auth, 60);
                return new TransferStaged(Rows.ToArray(), totals, Issues.ToArray(), Figures.ToArray());
            }

            static string Slug(string label) => label.ToLowerInvariant().Replace(' ', '-').Replace('·', '-');
        }

        // The two groups most boards draw: a language pack and a playlist.
        const string Ai = "ai-lyrics:en", AiLabel = "AI lyrics · English", AiProvider = "ai-lyrics";
        const string Pl = "playlist:late-night", PlLabel = "Late Night Drive", PlProvider = "offline";
        const string Show = "show:morning", ShowLabel = "The Morning Show";

        static readonly (string Label, long Length)[] s_pack = [("separator.onnx", 1_181_116_006), ("aligner-en.onnx", 325_058_560), ("runtime", 100_663_296)];
        static readonly (string Label, long Length)[] s_songs = [("Neon Rain", 9_856_614), ("Harbour Lights", 11_744_051), ("Slow Static", 9_122_611), ("Paper Moon", 10_800_332)];

        public static TransferStaged Build(string value, long now)
        {
            var b = new Builder(now);
            switch (value)
            {
                case "empty":
                    break;
                case "waiting":
                    foreach (var (label, length) in s_pack) b.Row(Ai, AiLabel, AiProvider, label, length, TransferState.Queued, BlockReason.Queued);
                    foreach (var (label, length) in s_songs) b.Row(Pl, PlLabel, PlProvider, label, length, TransferState.Queued, BlockReason.Queued);
                    break;
                case "active":
                    Active(b);
                    break;
                case "blocked-storage":
                    b.FreeBytes = 3_650_722_201;   // 3.4 GB, under the 5 % floor of the drive
                    b.ShortBy = 3_328_599_654;     // 3.1 GB
                    foreach (var (label, length) in s_pack) b.Row(Ai, AiLabel, AiProvider, label, length, TransferState.Queued, BlockReason.Storage);
                    for (int i = 0; i < 3; i++) b.Row(Pl, PlLabel, PlProvider, s_songs[i].Label, s_songs[i].Length, TransferState.Queued, BlockReason.Storage);
                    break;
                case "blocked-metered":
                    b.Row(Ai, AiLabel, AiProvider, s_pack[0].Label, s_pack[0].Length, TransferState.Active, BlockReason.None,
                        done: 432 * MiB, rate: 8.2 * MiB, gates: GateOverride.Metered);
                    b.Row(Ai, AiLabel, AiProvider, s_pack[1].Label, s_pack[1].Length, TransferState.Queued, BlockReason.Metered);
                    b.Row(Ai, AiLabel, AiProvider, s_pack[2].Label, s_pack[2].Length, TransferState.Queued, BlockReason.Metered);
                    for (int i = 0; i < 3; i++) b.Row(Pl, PlLabel, PlProvider, s_songs[i].Label, s_songs[i].Length, TransferState.Queued, BlockReason.Metered);
                    break;
                case "blocked-offline":
                    foreach (var (label, length) in s_pack) b.Row(Ai, AiLabel, AiProvider, label, length, TransferState.Queued, BlockReason.Offline);
                    foreach (var (label, length) in s_songs) b.Row(Pl, PlLabel, PlProvider, label, length, TransferState.Queued, BlockReason.Offline);
                    break;
                case "paused":
                    b.PausedAll = true;
                    b.Row(Ai, AiLabel, AiProvider, s_pack[0].Label, s_pack[0].Length, TransferState.Queued, BlockReason.PausedAll, done: 432 * MiB);
                    b.Row(Ai, AiLabel, AiProvider, s_pack[1].Label, s_pack[1].Length, TransferState.Queued, BlockReason.PausedAll);
                    b.Row(Ai, AiLabel, AiProvider, s_pack[2].Label, s_pack[2].Length, TransferState.Queued, BlockReason.PausedAll);
                    b.Row(Pl, PlLabel, PlProvider, s_songs[0].Label, s_songs[0].Length, TransferState.Queued, BlockReason.PausedAll, done: 4 * MiB);
                    for (int i = 1; i < s_songs.Length; i++) b.Row(Pl, PlLabel, PlProvider, s_songs[i].Label, s_songs[i].Length, TransferState.Queued, BlockReason.PausedAll);
                    break;
                case "error":
                    b.Row(Pl, PlLabel, PlProvider, "Harbour Lights", s_songs[1].Length, TransferState.Failed, BlockReason.None,
                        fault: TransferFault.HashMismatch, detail: "checksum");
                    b.Row(Pl, PlLabel, PlProvider, "Paper Moon", s_songs[3].Length, TransferState.Failed, BlockReason.None,
                        fault: TransferFault.Gone, status: 404, detail: "not found");
                    b.Row(Ai, AiLabel, AiProvider, "aligner-en.onnx", s_pack[1].Length, TransferState.Queued, BlockReason.RetryAt,
                        done: 96 * MiB, fault: TransferFault.ServerBusy, status: 503, retryInMs: 12_000);
                    Issues(b);
                    break;
                case "mixed":
                    Mixed(b);
                    Issues(b);
                    break;
                case "many":
                    Many(b);
                    break;
            }
            return b.Build();
        }

        /// <summary>2 groups, 3 running at fixed figures, 4 waiting.</summary>
        static void Active(Builder b)
        {
            b.Row(Ai, AiLabel, AiProvider, s_pack[0].Label, s_pack[0].Length, TransferState.Active, BlockReason.None, done: 412 * MiB, rate: 8.2 * MiB);
            b.Row(Ai, AiLabel, AiProvider, s_pack[1].Label, s_pack[1].Length, TransferState.Queued, BlockReason.Queued);
            b.Row(Ai, AiLabel, AiProvider, s_pack[2].Label, s_pack[2].Length, TransferState.Queued, BlockReason.Queued);
            b.Row(Pl, PlLabel, PlProvider, s_songs[0].Label, s_songs[0].Length, TransferState.Active, BlockReason.None, done: 5_347_737, rate: 2.1 * MiB);
            b.Row(Pl, PlLabel, PlProvider, s_songs[1].Label, s_songs[1].Length, TransferState.Active, BlockReason.None, done: 1 * MiB, rate: 2.1 * MiB);
            b.Row(Pl, PlLabel, PlProvider, s_songs[2].Label, s_songs[2].Length, TransferState.Queued, BlockReason.Queued);
            b.Row(Pl, PlLabel, PlProvider, s_songs[3].Label, s_songs[3].Length, TransferState.Queued, BlockReason.Queued);
        }

        /// <summary>One row of every reason and every state: the alignment picture.</summary>
        static void Mixed(Builder b)
        {
            // the playlist: running, running with an override, committing, done, failed, and the waits on the row's own terms
            b.Row(Pl, PlLabel, PlProvider, "Neon Rain", 9_856_614, TransferState.Active, BlockReason.None, done: 5_347_737, rate: 2.1 * MiB);
            b.Row(Pl, PlLabel, PlProvider, "Midnight Ferry", 12_582_912, TransferState.Active, BlockReason.None, done: 3 * MiB, rate: 1.4 * MiB, gates: GateOverride.Metered);
            b.Row(Pl, PlLabel, PlProvider, "Harbour Lights", 11_744_051, TransferState.Committing, BlockReason.None, done: 11_744_051);
            b.Row(Pl, PlLabel, PlProvider, "Satellite", 8_912_896, TransferState.Done, BlockReason.None, done: 8_912_896);
            b.Row(Pl, PlLabel, PlProvider, "Long Way Home", 10_485_760, TransferState.Failed, BlockReason.None, fault: TransferFault.HashMismatch, detail: "checksum");
            b.Row(Pl, PlLabel, PlProvider, "Slow Static", 9_122_611, TransferState.Queued, BlockReason.Queued);
            b.Row(Pl, PlLabel, PlProvider, "Paper Moon", 10_800_332, TransferState.Queued, BlockReason.Metered);
            b.Row(Pl, PlLabel, PlProvider, "Glass Harbour", 9_437_184, TransferState.Queued, BlockReason.BatterySaver);
            b.Row(Pl, PlLabel, PlProvider, "Low Tide", 8_388_608, TransferState.Queued, BlockReason.OnBattery);
            b.Row(Pl, PlLabel, PlProvider, "Night Bus", 7_340_032, TransferState.Queued, BlockReason.ScheduleWindow);
            b.Row(Pl, PlLabel, PlProvider, "After Hours", 10_066_329, TransferState.Queued, BlockReason.RetryAt, done: 2 * MiB, fault: TransferFault.ServerBusy, status: 503, retryInMs: 12_000);
            b.Row(Pl, PlLabel, PlProvider, "Cold Open", 9_961_472, TransferState.Queued, BlockReason.Playback);
            b.Row(Pl, PlLabel, PlProvider, "Afterglow", 8_808_038, TransferState.Queued, BlockReason.PausedAll);
            // the pack: the waits of the machine, the network and the account
            b.Row(Ai, AiLabel, AiProvider, "separator.onnx", 1_181_116_006, TransferState.Queued, BlockReason.Storage);
            b.Row(Ai, AiLabel, AiProvider, "aligner-en.onnx", 325_058_560, TransferState.Queued, BlockReason.Offline);
            b.Row(Ai, AiLabel, AiProvider, "runtime", 100_663_296, TransferState.Queued, BlockReason.CaptivePortal);
            b.Row(Ai, AiLabel, AiProvider, "tokenizer-en.json", 2_202_009, TransferState.Queued, BlockReason.HostDown);
            b.Row(Ai, AiLabel, AiProvider, "vocab-en.bin", 4_404_019, TransferState.Queued, BlockReason.Auth);
            b.Row(Ai, AiLabel, AiProvider, "align-en.conv1.onnx", 52_428_800, TransferState.Queued, BlockReason.ReadOnly);
            b.Row(Ai, AiLabel, AiProvider, "align-en.conv2.onnx", 52_428_800, TransferState.Queued, BlockReason.Moving);
            // a paused group
            b.Row(Show, ShowLabel, PlProvider, "Episode 41: The Long Night", 61_865_984, TransferState.Queued, BlockReason.PausedGroup, done: 16 * MiB, groupPaused: true);
            b.Row(Show, ShowLabel, PlProvider, "Episode 42: Early Light", 58_720_256, TransferState.Queued, BlockReason.PausedGroup, groupPaused: true);
        }

        /// <summary>Six recent issues, newest first after the sort.</summary>
        static void Issues(Builder b)
        {
            b.Issue(14, 2, "aligner-en.onnx", AiProvider, TransferEvent.Retry, TransferFault.ServerBusy, status: 503, bytes: 96 * MiB, ms: 8_000);
            b.Issue(13, 58, "Paper Moon", PlProvider, TransferEvent.Failed, TransferFault.Gone, status: 404);
            b.Issue(13, 51, "Harbour Lights", PlProvider, TransferEvent.Failed, TransferFault.HashMismatch, bytes: 11_744_051);
            b.Issue(13, 44, "Harbour Lights", PlProvider, TransferEvent.Retry, TransferFault.HashMismatch, bytes: 11_744_051);
            b.Issue(13, 31, "separator.onnx", AiProvider, TransferEvent.Retry, TransferFault.Reset, bytes: 4 * MiB, ms: 2_100);
            b.Issue(13, 20, "Neon Rain", PlProvider, TransferEvent.Retry, TransferFault.Throttled, status: 429, ms: 5_000);
        }

        /// <summary>2,000 rows in 40 groups: 3 running at the top, the rest waiting.</summary>
        static void Many(Builder b)
        {
            for (int g = 0; g < 40; g++)
            {
                string group = string.Create(CultureInfo.InvariantCulture, $"playlist:mix-{g + 1:00}");
                string groupLabel = string.Create(CultureInfo.InvariantCulture, $"Mix {g + 1:00}");
                for (int i = 0; i < 50; i++)
                {
                    int n = g * 50 + i + 1;
                    string label = string.Create(CultureInfo.InvariantCulture, $"Track {n:0000}");
                    long length = 7 * MiB + n * 37_123L % (5 * MiB);
                    if (n <= 3) b.Row(group, groupLabel, PlProvider, label, length, TransferState.Active, BlockReason.None, done: n * MiB, rate: (1.5 + n * 0.4) * MiB);
                    else b.Row(group, groupLabel, PlProvider, label, length, TransferState.Queued, BlockReason.Queued);
                }
            }
        }
    }
}
