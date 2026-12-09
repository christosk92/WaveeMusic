// ── Screens/Diagnostics.Live.cs — wavee://diag?cmd=run: the inspector's state doors, on a REAL window ──────────────────────
//
// The real-window acceptance runs (offline plan 11.2 V18 to V20, 14.3, 14.4; transfer plan 13.5) drive a scratch-profile
// window on the secondary monitor, never focused. Its pointer is the live driver (Diagnostics.Drive.cs: `cmd=drive`), its
// connectivity the `cmd=net` door; this is the third door: a script of state lines, run against the window's own hosts.
//
//   wavee://diag?cmd=run&file=<script>&tag=<t>     run the script; the reply (`run ok <folder>` or `run failed <line: why>`) lands
//                                                  in replies.tsv when it ends; every line's JSON reply is in <folder>\replies.jsonl
//
// THE LINES (one per line; blank lines and `#` comments are skipped; the first `ok:false` ends the run):
//   offline do=...              the inspector's `offline` verb, as is (Diagnostics.Inspect.Offline.cs, .Episodes.cs): bind, mark,
//                               wait, verdict, snapshot, clock, show ... on the window's own manager. `do=link` (and a `show` line
//                               that only links) runs on the UI thread, every other one on this runner's thread.
//   outbox do=fixture [resolve=truth|applied|notapplied|ambiguous] [outcome=apply|...] [kinds=ListCreate,ListAdd|none] [resolvedown=true]
//                               the fixture action provider joins the window's DURABLE outbox (offline.db) as the account
//                               `fixture:window`, its server kept in <profile>\Offline\outbox-fixture.json so it survives a restart
//                               (run V18); the knobs set its answers; `resolvedown=true` (also on do=knobs) makes every resolve
//                               throw as if the link dropped, so lost answers stay Uncertain for a kill. The inspector's own
//                               `outbox` verb is memory-only.
//   outbox do=enqueue kind= [target=|target=last] [text=] [subject=] [n=]   write an action down as a user verb would
//                               (`target=last`: the last create's local uri)
//   outbox do=replay | do=list | do=retry id= | do=discard id= | do=drop-response kinds=
//                               one delivery pass now (the gate's own pass needs a live account; this window has none) / read
//   downloads do=standin id= group= | do=snapshot      the downloads verb's stand-in and snapshot (UI thread)
//   downloads do=add|env|policy|verb|suspend|resume|sweep|move ...   the engine verbs on the window's running engine, the
//                               fixture joining it first (after a restart this registers it again); do=wait until= max= polls the
//                               engine's status; do=killcommit arms `crashcommit` to end the process after the commit's move
//   seed                        the demo catalogue into this profile's store (Entities.SeedFake): a scratch window with no
//                               sign-in then has playlists, albums and shows for the fixture collections to stand in for.
//                               Refused unless the profile is signed out (its scope is the demo catalogue's, `fake`)
//   transport do=next|prev|pause|resume|end|seek ms=<n>      the deck's own verbs; `seek` waits for the seek to land and the
//                               audio clock to move past it, and says how long that took (`landedMs`, `movingMs`)
//   restore                     the launch restore (Shell.AttachPlayback) again from session.json's deck, after `seed`: on a
//                               signed-out profile the boot restore finds no catalogue row and stands down. Fake scope only
//   deck                        the deck, its cursor, the queue as the reducer and the panel see it (the inspector's readout)
//   volume value=<0..1>         the deck's volume (a scratch run plays silently)
//   net                         the connectivity snapshot (the `cmd=net` door's JSON)
//   wait ms=<n>                 rest
//
// Developer mode only (the `diag` link is refused without it, EvidenceReport.TryParseDiag), like the fixtures it drives.
// Role: SHELL (a pool thread runs the script; anything that touches the entity store, the deck or a signal runs on the UI thread).

using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Wavee;

public static partial class Diagnostics
{
    public sealed partial class InspectSession
    {
        /// <summary>The live runner's session: no headless boot and nothing mounted, so the verbs it borrows run no frames.</summary>
        InspectSession(LiveMark _) => _realText = true;

        readonly struct LiveMark { }

        /// <summary>`wavee://diag?cmd=run`: the inspector's state doors on a real window (see the file header).</summary>
        internal static class Live
        {
            const string Category = "diag-run";
            /// <summary>The account the fixture action provider runs as in a real window.</summary>
            internal const string FixtureAccount = "fixture:window";
            static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
            static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

            static int s_busy;
            static string s_folder = "";
            static InspectSession? s_session;
            static string s_lastCreate = "";

            /// <summary>UI THREAD. Start the script on the pool; one script at a time.</summary>
            public static void Apply(in DiagVerb v)
            {
                if (Interlocked.CompareExchange(ref s_busy, 1, 0) != 0) { Evidence.Reply("run", "busy", s_folder); return; }
                s_session ??= new InspectSession(default(LiveMark));
                string file = v.File;
                string folder = Path.Combine(Evidence.Root, "run", EvidenceReport.BundleFolderName(DateTime.Now, v.Tag.Length > 0 ? v.Tag : "run"));
                s_folder = folder;
                Log.Info(Category, "[run] start " + file + " -> " + folder);
                _ = Task.Run(() => RunScript(file, folder));
            }

            static void RunScript(string file, string folder)
            {
                string result = "ok", why = "";
                try
                {
                    Directory.CreateDirectory(folder);
                    string replies = Path.Combine(folder, "replies.jsonl");
                    string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string line = lines[i].Trim();
                        if (line.Length == 0 || line[0] == '#') continue;
                        string reply;
                        try { reply = RunLine(line, i + 1); }
                        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or TimeoutException or IOException
                            or UnauthorizedAccessException or FormatException or AggregateException)
                        {
                            reply = Inspect.Reply.Fail(i + 1, FirstWord(line), ex.GetType().Name + ": " + ex.Message);
                        }
                        File.AppendAllText(replies, "> " + line + "\n" + reply + "\n", Utf8);
                        if (reply.Contains("\"ok\":false", StringComparison.Ordinal))
                        {
                            result = "failed";
                            why = "line " + (i + 1).ToString(Inv) + " (" + line + ")";
                            break;
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    result = "failed";
                    why = "script not run: " + ex.GetType().Name + " " + ex.Message;
                }
                Log.Info(Category, "[run] " + result + " " + why + " -> " + folder);
                Evidence.Reply("run", result, (why.Length > 0 ? Clean(why) + " | " : "") + folder);
                Volatile.Write(ref s_busy, 0);
            }

            static string FirstWord(string line)
            {
                int sp = line.IndexOf(' ');
                return sp < 0 ? line : line[..sp];
            }

            static string RunLine(string line, int id)
            {
                InspectSession s = s_session!;
                string verb = FirstWord(line).ToLowerInvariant();
                switch (verb)
                {
                    case "offline":
                    {
                        Inspect.Command cmd = Parse(line, validate: true);
                        Inspect.Args a = cmd.Args;
                        string what = a.Str("do", "snapshot").ToLowerInvariant();
                        bool onUi = what == "link" || what == "show" && a.Has("link") && !a.Has("keep") && !a.Has("publish") && !a.Has("played") && !a.Has("check");
                        return onUi ? OnUi(() => s.OfflineVerb(id, cmd.Name, a)) : s.OfflineVerb(id, cmd.Name, a);
                    }
                    case "outbox":
                        return Outbox(id, Parse(line, validate: false));
                    case "downloads":
                    {
                        Inspect.Command cmd = Parse(line, validate: false);
                        string what = cmd.Args.Str("do", "snapshot").ToLowerInvariant();
                        if (what is "standin" or "snapshot") return OnUi(() => s.DownloadsVerb(id, cmd.Name, cmd.Args));
                        return Downloads(id, cmd.Name, what, line);
                    }
                    case "seed":
                        // A signed-out profile's store is the demo catalogue's scope (`fake`), as `cmd=connect` reads it: never a signed-in account's.
                        if (!Platform.Args.Fake && Platform.Scope.Provider != "fake") return Inspect.Reply.Fail(id, "seed", "seed runs on a signed-out profile (the fake scope) only");
                        return OnUi(() =>
                        {
                            Entities.SeedFake(Platform.Clock.SeedEpoch);
                            return Inspect.Reply.Ok(id, "seed", w => w.WriteString("seeded", "demo catalogue"));
                        });
                    case "restore":
                        // The launch restore again, after `seed`: a signed-out profile's demo catalogue is laid in memory by `seed`, so at
                        // boot `Playback.Restore` found no row for the saved track and stood down. Same door as Shell.AttachPlayback.
                        if (!Platform.Args.Fake && Platform.Scope.Provider != "fake") return Inspect.Reply.Fail(id, "restore", "restore runs on a signed-out profile (the fake scope) only");
                        return OnUi(() =>
                        {
                            // the file as the last exit wrote it: this run's own empty deck may already have cleared the section in memory
                            string doc = Shell.Session.DefaultPath();
                            Shell.SessionDeckDto? saved = File.Exists(doc) ? JsonSerializer.Deserialize(File.ReadAllBytes(doc), SessionJson.Default.SessionDto)?.Deck : null;
                            Playback.RestorePoint point = Shell.SessionDeck.FromDto(saved);
                            // The demo catalogue's ids (spotify:track:tr143) are no gids, which FromDto refuses: take them as text here
                            if (point.IsEmpty && saved is not null) point = DemoPoint(saved);
                            if (point.IsEmpty) return Inspect.Reply.Fail(id, "restore", "session.json holds no deck");
                            Playback.Restore(in point);
                            return Inspect.Reply.Ok(id, "restore", w => { w.WriteNumber("savedMs", point.PositionMs); w.WriteNumber("savedCursor", point.CursorIndex); WriteDeck(w); });
                        });
                    case "deck":
                        return OnUi(() => Inspect.Reply.Ok(id, "deck", WriteDeck));
                    case "volume":
                    {
                        float v = float.Parse(Arg(line, "value", "0"), NumberStyles.Float, Inv);
                        return OnUi(() =>
                        {
                            Playback.SetVolume(Math.Clamp(v, 0f, 1f));
                            return Inspect.Reply.Ok(id, "volume", w => w.WriteNumber("value", v));
                        });
                    }
                    case "net":
                        return OnUi(() => Inspect.Reply.Ok(id, "net", NetDoors.Write));
                    case "wait":
                        Thread.Sleep(Math.Clamp(int.Parse(Arg(line, "ms", "0"), NumberStyles.Integer, Inv), 0, 600_000));
                        return Inspect.Reply.Ok(id, "wait");
                    case "transport":
                        return Transport(id, line);
                    default:
                        return Inspect.Reply.Fail(id, verb, "a live run takes offline, outbox, downloads, seed, transport, deck, volume, net, wait; not '" + verb + "'");
                }
            }

            // ── downloads: the window's own engine, with the fixture (transfer plan 13.5's lifecycle runs) ──────────────────

            /// <summary>`downloads do=add|env|policy|verb|suspend|resume|sweep|move ...` (the engine verbs of 13.2, on the window's
            /// RUNNING engine: the fixture provider and its root join it first, as `cmd=downloads&amp;mode=fixture` does; after a restart
            /// this is what registers the fixture again, so its recovered rows have their provider back); `do=wait until=idle|done|blocked|failed
            /// max=` (polls the engine's status: the window's own loop pumps); `do=killcommit` (arms the fixture's `crashcommit` fault to end
            /// this PROCESS right after the commit moved the file: no flush, no database write, as a crash would). `start`, `stop` and
            /// `crash` are the inspector's: a window's engine starts and stops with the process.</summary>
            static bool s_fixtureJoined;

            static string Downloads(int id, string name, string what, string line)
            {
                switch (what)
                {
                    case "wait":
                    {
                        string until = Arg(line, "until", "idle").ToLowerInvariant();
                        int max = int.Parse(Arg(line, "max", "20000"), NumberStyles.Integer, Inv);
                        long start = Environment.TickCount64;
                        if (!Transfers.Running) return Inspect.Reply.Fail(id, name, "the window's engine is not running");
                        long passes = Transfers.Status.Passes;
                        bool met = false;
                        while (Environment.TickCount64 - start < max)
                        {
                            TransferStatus st = Transfers.Status;
                            if (st.Passes > passes + 1 && DownloadsEngine.Holds(until, in st)) { met = true; break; }
                            Thread.Sleep(50);
                        }
                        long ms = Environment.TickCount64 - start;
                        TransferStatus end = Transfers.Status;
                        void Body(Utf8JsonWriter w)
                        {
                            w.WriteString("do", "wait");
                            w.WriteString("until", until);
                            w.WriteBoolean("met", met);
                            w.WriteNumber("ms", ms);
                            w.WriteNumber("pending", end.Pending);
                            w.WriteNumber("active", end.Active);
                            w.WriteNumber("queued", end.Queued);
                            w.WriteNumber("blocked", end.Blocked);
                            w.WriteNumber("failed", end.Failed);
                        }
                        return met ? Inspect.Reply.Ok(id, name, Body) : Inspect.Reply.Fail(id, name, "wait until=" + until + " did not hold within " + max + " ms", Body);
                    }
                    case "killcommit":
                        Transfers.Fixture.AfterCrashCommit = static () =>
                        {
                            Log.Info(Category, "[run] killcommit: the commit moved the file; ending the process now");
                            Log.Flush();
                            System.Diagnostics.Process.GetCurrentProcess().Kill();
                        };
                        return Inspect.Reply.Ok(id, name, w => w.WriteString("do", what));
                    case "add" or "env" or "policy" or "verb" or "suspend" or "resume" or "sweep" or "move":
                    {
                        var map = new Dictionary<string, string>(StringComparer.Ordinal);
                        foreach (string word in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        {
                            int eq = word.IndexOf('=');
                            if (eq > 0 && word[..eq] != "do") map[word[..eq]] = word[(eq + 1)..];
                        }
                        return OnUi(() =>
                        {
                            // once per process: the offline fixture may have made the provider already, but its root and registration
                            // with the engine are this door's (as `cmd=downloads&mode=fixture`)
                            if (!s_fixtureJoined)
                            {
                                if (!DownloadsEngine.UseFixtureInWindow(out string refused))
                                    return Inspect.Reply.Fail(id, name, "the fixture did not join the window's engine: " + refused);
                                s_fixtureJoined = true;
                            }
                            if (!DownloadsEngine.Run(what, k => map.TryGetValue(k, out string? v) ? v : null, out string error, out Action<Utf8JsonWriter>? extra))
                                return Inspect.Reply.Fail(id, name, error);
                            return Inspect.Reply.Ok(id, name, w => { w.WriteString("do", what); extra?.Invoke(w); });
                        });
                    }
                    default:
                        return Inspect.Reply.Fail(id, name, "a live run takes downloads do=standin|snapshot|add|env|policy|verb|suspend|resume|sweep|move|wait|killcommit, not '" + what + "'");
                }
            }

            static Inspect.Command Parse(string line, bool validate)
            {
                if (!Inspect.TryParse(line, out Inspect.Command cmd, out string error)) throw new ArgumentException(error);
                if (validate && !Inspect.Validate(in cmd, out string invalid)) throw new ArgumentException(invalid);
                return cmd;
            }

            /// <summary>`name=value` from a plain line (no quoting).</summary>
            static string Arg(string line, string name, string fallback)
            {
                foreach (string word in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    if (word.StartsWith(name + "=", StringComparison.Ordinal)) return word[(name.Length + 1)..];
                return fallback;
            }

            /// <summary>Run <paramref name="work"/> on the UI thread and wait for its reply (30 s).</summary>
            static string OnUi(Func<string> work)
            {
                var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                Playback.ToUi(() =>
                {
                    try { done.SetResult(work()); }
                    catch (Exception ex) { done.SetException(ex); }
                });
                if (!done.Task.Wait(30_000)) throw new TimeoutException("the UI thread did not run the line within 30 s");
                return done.Task.Result;
            }

            /// <summary>The saved deck read the way <c>Shell.SessionDeck.FromDto</c> reads it, but with the demo catalogue's text ids
    /// (not gids) taken by the interning parse. The rows keep their order; one that does not parse is dropped and the cursor follows.</summary>
    static Playback.RestorePoint DemoPoint(Shell.SessionDeckDto dto)
    {
        if (!EntityId.TryParse((dto.Track ?? "").AsSpan(), out EntityId track) || !track.IsPlayable) return default;
        EntityId context = EntityId.TryParse((dto.Context ?? "").AsSpan(), out EntityId c) ? c : default;
        var rows = new List<Playback.RestoreRow>();
        int cursor = -1;
        for (int i = 0; dto.Rows is not null && i < dto.Rows.Length; i++)
        {
            Shell.SessionQueueRowDto r = dto.Rows[i];
            if (!EntityId.TryParse((r.Uri ?? "").AsSpan(), out EntityId id) || !id.IsPlayable) continue;
            if (i == dto.CursorIndex) cursor = rows.Count;
            rows.Add(new Playback.RestoreRow(id, new QueueEdge(r.ItemId, (byte)r.Provider, (byte)r.Bucket)));
        }
        int duration = Math.Max(0, dto.DurationMs);
        int position = Math.Clamp(dto.PositionMs, 0, duration > 0 ? duration : int.MaxValue);
        return new Playback.RestorePoint(track, context, cursor, position, duration, dto.Shuffle, (Wavee.Spotify.Decode.RepeatMode)dto.Repeat,
            rows.Count > 0 ? rows.ToArray() : null, dto.ContextUrl);
    }

    static void WriteDeck(Utf8JsonWriter w)
            {
                Playback.State st = Playback.Snap();
                w.WriteString("phase", st.Phase.ToString());
                w.WriteString("error", st.Error.ToString());
                w.WriteString("context", st.Context.IsEmpty ? "" : st.Context.Text);
                w.WriteString("current", st.CurrentId.IsEmpty ? "" : st.CurrentId.Text);
                w.WriteString("item", st.CurrentId.IsEmpty ? "" : Offline.ItemOf(st.CurrentId).Value);
                w.WriteNumber("barMs", Playback.PositionMs.Peek());
                WriteTransport(w);
            }

            // ── transport ─────────────────────────────────────────────────────────────────────────────────────────────

            static string Transport(int id, string line)
            {
                string what = Arg(line, "do", "").ToLowerInvariant();
                if (what != "seek")
                {
                    return OnUi(() =>
                    {
                        switch (what)
                        {
                            case "next": Playback.Next("diag"); break;
                            case "prev": Playback.Previous("diag"); break;
                            case "pause": Playback.Pause("diag"); break;
                            case "resume": Playback.Resume("diag"); break;
                            case "end": Playback.EndNow(); break;
                            default: return Inspect.Reply.Fail(id, "transport", "a live run takes transport do=next|prev|pause|resume|end|seek, not '" + what + "'");
                        }
                        return Inspect.Reply.Ok(id, "transport", w => { w.WriteString("do", what); WriteDeck(w); });
                    });
                }
                // seek: the user's drop point, then how long until the seek landed and the position moved on past it
                int ms = Math.Max(0, int.Parse(Arg(line, "ms", "0"), NumberStyles.Integer, Inv));
                long t0 = Environment.TickCount64;
                uint gen = 0;
                OnUi(() => { Playback.SeekTo(ms); gen = Playback.Snap().SeekGen; return ""; });
                long landed = -1, moving = -1;
                while (Environment.TickCount64 - t0 < 5_000 && moving < 0)
                {
                    Thread.Sleep(5);
                    // the audio pump's own clock, the playhead itself: the snapshot's PosMs moves only on a state change
                    (uint landedGen, long pos, Playback.Phase phase) = OnUiValue(static () => { Playback.State st = Playback.Snap(); return (st.LastSeekLandedGen, Playback.Audio.ClockPositionMs(), st.Phase); });
                    long now = Environment.TickCount64 - t0;
                    if (landed < 0 && landedGen >= gen) landed = now;
                    if (landed >= 0 && pos > ms && phase == Playback.Phase.Playing) moving = now;
                }
                return OnUi(() => Inspect.Reply.Ok(id, "transport", w =>
                {
                    w.WriteString("do", "seek");
                    w.WriteNumber("ms", ms);
                    w.WriteNumber("landedMs", landed);
                    w.WriteNumber("movingMs", moving);
                    WriteDeck(w);
                }));
            }

            static T OnUiValue<T>(Func<T> read)
            {
                var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
                Playback.ToUi(() =>
                {
                    try { done.SetResult(read()); }
                    catch (Exception ex) { done.SetException(ex); }
                });
                if (!done.Task.Wait(30_000)) throw new TimeoutException("the UI thread did not answer within 30 s");
                return done.Task.Result;
            }

            // ── outbox (durable, the window's own offline.db) ───────────────────────────────────────────────────────

            /// <summary>`resolvedown=true`: the link went down right after the lost answer, so a resolve cannot reach the server and the
            /// rows stay Uncertain in offline.db for the kill-and-restart half of run V18. The fixture's own knobs are untouched.</summary>
            static volatile bool s_resolveDown;

            /// <summary>The fixture as the outbox's provider, with <see cref="s_resolveDown"/> in front of its ResolveAsync.</summary>
            sealed class ResolveGate(OutboxFixture inner) : IActionProvider
            {
                public string ProviderId => inner.ProviderId;
                public ActionSupport Supports(ActionKind kind, string target) => inner.Supports(kind, target);
                public ValueTask<ActionResult[]> ApplyAsync(ReadOnlyMemory<PendingAction> run, CancellationToken ct) => inner.ApplyAsync(run, ct);
                public ValueTask<ResolveResult[]> ResolveAsync(ReadOnlyMemory<PendingAction> uncertain, CancellationToken ct)
                    => s_resolveDown ? throw new IOException("live run: the link is down, the resolve cannot leave") : inner.ResolveAsync(uncertain, ct);
            }

            static string Outbox(int id, Inspect.Command cmd)
            {
                Inspect.Args a = cmd.Args;
                string name = cmd.Name;
                string what = a.Str("do", "list").ToLowerInvariant();
                if (what == "list") return Inspect.Reply.Ok(id, name, w => { w.WriteString("do", what); OutboxDoors.Write(w); });
                if (what == "fixture")
                {
                    if (!global::Wavee.Outbox.Attached || global::Wavee.Outbox.InMemory)
                        return Inspect.Reply.Fail(id, name, "outbox do=fixture wants the window's outbox attached to offline.db");
                    OutboxFixture fixture = OutboxFixture.Current ?? OutboxFixture.Create(Path.Combine(Platform.LocalFolder, "Offline", "outbox-fixture.json"));
                    if (!Knobs(fixture, a, out string bad)) return Inspect.Reply.Fail(id, name, bad);
                    s_resolveDown = a.Bool("resolvedown", false);
                    global::Wavee.Outbox.Use(new ResolveGate(fixture));
                    global::Wavee.Outbox.SetAccount(FixtureAccount);
                    return Inspect.Reply.Ok(id, name, w => { w.WriteString("do", what); OutboxDoors.Write(w); });
                }
                if (OutboxFixture.Current is not { } fx || global::Wavee.Outbox.ProviderId != OutboxFixture.Id)
                    return Inspect.Reply.Fail(id, name, "outbox do=" + what + " wants the fixture joined first (outbox do=fixture)");
                switch (what)
                {
                    case "drop-response":
                    case "knobs":
                        if (!Knobs(fx, a, out string bad)) return Inspect.Reply.Fail(id, name, bad);
                        if (a.Has("resolvedown")) s_resolveDown = a.Bool("resolvedown", false);
                        return Inspect.Reply.Ok(id, name, w => { w.WriteString("do", what); OutboxDoors.Write(w); });
                    case "enqueue":
                    {
                        if (!OutboxRules.TryParseKind(a.Str("kind"), out ActionKind kind))
                            return Inspect.Reply.Fail(id, name, "outbox do=enqueue wants kind=<ActionKind>, not '" + a.Str("kind") + "'");
                        string target = a.Has("target") ? a.Str("target")
                            : OutboxRules.IsCreate(kind) ? OutboxRules.NewLocalUri(kind)
                            : OutboxRules.IsSetKind(kind) ? OutboxFixture.LibrarySet : OutboxFixture.ExistingList;
                        if (target == "last") target = s_lastCreate;
                        if (target.Length == 0) return Inspect.Reply.Fail(id, name, "target=last: nothing was created in this run");
                        if (OutboxRules.IsCreate(kind)) s_lastCreate = target;
                        int count = Math.Max(1, a.Int("n", 1));
                        var results = new List<EnqueueResult>(count);
                        for (int i = 0; i < count; i++)
                        {
                            string? subject = a.Has("subject") ? a.Str("subject")
                                : kind is ActionKind.ListAdd or ActionKind.ListRemove || OutboxRules.IsSetKind(kind) ? "fixture:track:" + (20 + i).ToString(Inv) : null;
                            if (count > 1 && a.Has("subject")) subject = a.Str("subject") + "#" + i.ToString(Inv);
                            var payload = new ActionPayload
                            {
                                Name = a.Has("text") ? a.Str("text") : null,
                                ItemId = kind == ActionKind.ListAdd ? "local-" + OutboxRules.NewKey()[..8] : null,
                            };
                            Task<EnqueueResult> t = global::Wavee.Outbox.EnqueueAsync(new ActionDraft(kind, target, subject, payload));
                            results.Add(t.Wait(10_000) ? t.Result : new EnqueueResult(OutboxRefusal.Storage, 0));
                        }
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            w.WriteString("do", what);
                            w.WriteString("target", target);
                            w.WriteStartArray("enqueued");
                            foreach (EnqueueResult r in results)
                            {
                                w.WriteStartObject();
                                w.WriteString("refusal", r.Refusal.ToString());
                                w.WriteNumber("id", r.Id);
                                w.WriteBoolean("coalesced", r.Coalesced);
                                w.WriteEndObject();
                            }
                            w.WriteEndArray();
                            OutboxDoors.Write(w);
                        });
                    }
                    case "replay":
                    {
                        if (!Knobs(fx, a, out string badKnob)) return Inspect.Reply.Fail(id, name, badKnob);
                        Task<OutboxPass> run = global::Wavee.Outbox.ReplayAsync(CancellationToken.None);
                        if (!run.Wait(15_000)) return Inspect.Reply.Fail(id, name, "outbox do=replay did not finish within 15 s");
                        OutboxPass pass = run.Result;
                        Thread.Sleep(200);   // its settles publish through the UI poster
                        return Inspect.Reply.Ok(id, name, w =>
                        {
                            w.WriteString("do", what);
                            w.WriteStartObject("pass");
                            w.WriteNumber("rounds", pass.Rounds);
                            w.WriteNumber("sent", pass.Sent);
                            w.WriteNumber("settled", pass.Settled);
                            w.WriteNumber("failed", pass.Failed);
                            w.WriteNumber("retried", pass.Retried);
                            w.WriteNumber("uncertain", pass.Uncertain);
                            w.WriteNumber("resolved", pass.Resolved);
                            w.WriteStartArray("lines");
                            foreach (string l in pass.Lines) w.WriteStringValue(l);
                            w.WriteEndArray();
                            w.WriteEndObject();
                            OutboxDoors.Write(w);
                        });
                    }
                    case "retry":
                    case "discard":
                    {
                        long rowId = a.Int("id", 0);
                        Task<bool> t = what == "retry" ? global::Wavee.Outbox.Retry(rowId) : global::Wavee.Outbox.Discard(rowId);
                        bool done = t.Wait(5_000) && t.Result;
                        return done
                            ? Inspect.Reply.Ok(id, name, w => { w.WriteString("do", what); w.WriteNumber("id", rowId); OutboxDoors.Write(w); })
                            : Inspect.Reply.Fail(id, name, "outbox do=" + what + ": no row " + rowId.ToString(Inv) + " it applies to");
                    }
                    default:
                        return Inspect.Reply.Fail(id, name, "a live run takes outbox do=fixture|enqueue|replay|list|knobs|drop-response|retry|discard, not '" + what + "'");
                }
            }

            /// <summary>The fixture's answers: `outcome=` (apply: truthfully), `resolve=` (truth: from its state), `kinds=` (the
            /// kinds it applies and then drops the answer for; none clears).</summary>
            static bool Knobs(OutboxFixture fixture, Inspect.Args a, out string bad)
            {
                bad = "";
                if (a.Has("outcome"))
                {
                    string outcome = a.Str("outcome").ToLowerInvariant();
                    if (Array.IndexOf(OutboxOutcomes, outcome) < 0) { bad = "outcome=" + string.Join("|", OutboxOutcomes) + ", not '" + outcome + "'"; return false; }
                    fixture.SetAnswer(OutboxDoors.OutcomeOf(outcome), a.Int("after", 0));
                }
                if (a.Has("resolve"))
                {
                    string resolve = a.Str("resolve").ToLowerInvariant();
                    if (Array.IndexOf(OutboxResolves, resolve) < 0) { bad = "resolve=" + string.Join("|", OutboxResolves) + ", not '" + resolve + "'"; return false; }
                    fixture.SetResolve(OutboxDoors.ResolvedOf(resolve));
                }
                if (a.Has("kinds"))
                {
                    var kinds = new List<ActionKind>();
                    foreach (string word in a.List("kinds"))
                    {
                        if (word.Equals("none", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!OutboxRules.TryParseKind(word, out ActionKind k)) { bad = "kinds=<ActionKind>,... or none, not '" + word + "'"; return false; }
                        kinds.Add(k);
                    }
                    fixture.SetDrop(kinds);
                }
                return true;
            }

            static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
        }
    }
}
