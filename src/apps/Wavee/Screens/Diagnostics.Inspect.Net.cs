// ── Screens/Diagnostics.Inspect.Net.cs ─────────────────────────────────────────────────────────────────────────────
// The connectivity doors (offline-app-behaviour-implementation.md 11.1):
//   `state kind=net value=online|connecting|offline|portal|service|mode [account=live|resumable|signin|none]` (the inspector)
//   `wavee://diag?cmd=net` and `wavee://diag?cmd=net&force=offline|portal|service|off` (a real window)
//
// Role: SHELL (UI thread; drives Connectivity.Stage / Connectivity.Force, reads the host's snapshot)
//
// THE PATH. The inspector's host is inert (its wire is refused for the process and its session is the in-process fake), so
// the published state is Online until this stages one. `Connectivity.Stage` replaces the fold's answer, and everything that
// reads the one host (the strip, the chip, the row dim, the vacancy voice, the Home feed) follows. Nothing is parked or gated;
// the next `mount` (or `reset`) puts the fold back. `value` absent reports without staging; `account` alone stages only the
// account. `value=mode` is not painted over the fold: Offline mode is the user's word, so it turns the REAL mode on through the
// toggles' one door (`Shell.RequestOfflineMode`), and the mode's "Go online" (strip, vacancy, sign-in) turns it off as a click would;
// any other `value`, and the next mount, turn it off again. In a real window `cmd=net` writes the snapshot (state, account, steady, the facts, the last 20 transitions with the
// fact that caused each) to logs\evidence\net-*.json, and `force=` stages a state that survives a restart (`force=offline` also
// arms the Wire gate and parks the session, so the run sends nothing).
//
// THE OUTBOX DOOR (offline plan 11.1, 7.6.1; runs V9, V10, V18). `outbox do=...` drives Outbox.Host.cs in its memory mode
// against the fixture IActionProvider (Entities/Outbox.Fixture.cs): rows live in memory, nothing is written, and the real
// outbox is never replaced (a window with offline.db attached refuses). `stage` puts made-up pending, failed and uncertain
// rows in; `enqueue` writes one action down as a user verb would (coalescing included); `replay` runs one delivery pass
// with the fixture answering as asked; `drop-response` makes the fixture apply and then drop the answer, so the run's rows
// become Uncertain; `restart` is a start's recovery (Sending becomes Uncertain); `retry` / `discard` are the Sync group's
// verbs; `reset` leaves memory mode. Every reply carries the rows and the fixture's server (lists, sets, the apply log).

using System.Globalization;
using System.Text.Json;

namespace Wavee;

public static partial class Diagnostics
{
    public sealed partial class InspectSession
    {
        /// <summary>`state kind=net [value=…] [account=…]`.</summary>
        string NetStateVerb(int id, string name, Inspect.Args a)
        {
            NetState? state = null;
            AccountStanding? account = null;
            if (a.Has("value"))
            {
                string v = a.Str("value").ToLowerInvariant();
                if (!ConnectivityRules.TryParseState(v, out NetState s))
                    return Inspect.Reply.Fail(id, name, "state kind=net wants value=online|connecting|offline|portal|service|mode, not '" + v + "'");
                state = s;
            }
            if (a.Has("account"))
            {
                string v = a.Str("account").ToLowerInvariant();
                if (!ConnectivityRules.TryParseAccount(v, out AccountStanding s))
                    return Inspect.Reply.Fail(id, name, "state kind=net wants account=live|resumable|signin|none, not '" + v + "'");
                account = s;
            }
            if (state == NetState.OfflineMode)
            {
                // The user's own mode, through the one door (the inert host folds it to OfflineMode); a staged account stays.
                Connectivity.Stage(null, account ?? Connectivity.StagedAccount);
                Shell.RequestOfflineMode(true, null);
            }
            else
            {
                if (state is not null && Connectivity.OfflineModeOn.Peek()) Shell.RequestOfflineMode(false, null);
                if (state is not null || account is not null) Connectivity.Stage(state, account);
            }
            if (!a.Has("trace") && a.Bool("settle", true)) RunFrames(30);
            return Settled(id, name, a, w =>
            {
                w.WriteString("kind", "net");
                NetDoors.Write(w);
            });
        }

        /// <summary>The next mount puts the fold back (a `state kind=net` staged a state).</summary>
        static void RestoreNet()
        {
            if (Connectivity.IsStaged && !Connectivity.IsLive) Connectivity.Stage(null, null);
            if (!Connectivity.IsLive && Connectivity.OfflineModeOn.Peek()) Shell.RequestOfflineMode(false, null);   // a `value=mode` turned the real mode on
        }

        // ══ outbox ═══════════════════════════════════════════════════════════════════════════════════════════════════

        /// <summary>The `outbox do=` verbs, in the order `help` lists them.</summary>
        internal static readonly string[] OutboxVerbs = ["list", "stage", "enqueue", "replay", "drop-response", "restart", "retry", "discard", "reset"];

        /// <summary>The `outbox do=replay outcome=` words: the fixture's answer to every action (apply: truthfully).</summary>
        internal static readonly string[] OutboxOutcomes = ["apply", "applied", "conflict", "forbidden", "gone", "invalid", "retry", "unreachable", "auth"];

        /// <summary>The `outbox do=replay resolve=` words: the fixture's answer to ResolveAsync (truth: from its state, 7.6.1).</summary>
        internal static readonly string[] OutboxResolves = ["truth", "applied", "notapplied", "ambiguous"];

        /// <summary>`outbox do=&lt;verb&gt; ...`.</summary>
        string OutboxVerb(int id, string name, Inspect.Args a)
        {
            string verb = a.Has("do") ? a.Str("do").ToLowerInvariant() : "list";
            if (Array.IndexOf(OutboxVerbs, verb) < 0)
                return Inspect.Reply.Fail(id, name, "outbox wants do=" + string.Join("|", OutboxVerbs) + ", not '" + verb + "'");
            if (verb == "list") return Inspect.Reply.Ok(id, name, w => { w.WriteString("do", verb); OutboxDoors.Write(w); });
            if (verb == "reset")
            {
                RestoreOutbox();
                RunFramesIfMounted(2);
                return Inspect.Reply.Ok(id, name, w => { w.WriteString("do", verb); OutboxDoors.Write(w); });
            }
            if (!OutboxDoors.EnsureMemory(out string why)) return Inspect.Reply.Fail(id, name, why);
            OutboxFixture fixture = OutboxFixture.Current!;
            switch (verb)
            {
                case "stage":
                {
                    int pending = a.Int("pending", 3), failed = a.Int("failed", 0), uncertain = a.Int("uncertain", 0);
                    string target = a.Has("target") ? a.Str("target") : OutboxFixture.ExistingList;
                    ActionKind kind = ActionKind.ListAdd;
                    if (a.Has("kind") && !OutboxRules.TryParseKind(a.Str("kind"), out kind))
                        return Inspect.Reply.Fail(id, name, "outbox do=stage wants kind=<ActionKind> (ListAdd, LibraryAdd, ...), not '" + a.Str("kind") + "'");
                    else if (!a.Has("kind") && target.StartsWith("fixture:set:", StringComparison.Ordinal)) kind = ActionKind.LibraryAdd;
                    // subjects=<uri,uri,...>: row n takes the n-th (so staged rows mark real rows); past the list, the fixture's.
                    string[] subjects = a.Has("subjects") ? a.Str("subjects").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
                    int n = 0;
                    for (int i = 0; i < pending; i++) OutboxDoors.Stage(kind, target, ++n, ActionState.Pending, ActionError.None, subjects);
                    for (int i = 0; i < failed; i++) OutboxDoors.Stage(kind, target, ++n, ActionState.Failed, ActionError.Invalid, subjects);
                    for (int i = 0; i < uncertain; i++) OutboxDoors.Stage(kind, target, ++n, ActionState.Uncertain, ActionError.None, subjects);
                    if (!a.Has("trace") && a.Bool("settle", true)) RunFramesIfMounted(30);
                    return Settled(id, name, a, w => { w.WriteString("do", verb); OutboxDoors.Write(w); });
                }
                case "enqueue":
                {
                    if (!OutboxRules.TryParseKind(a.Str("kind"), out ActionKind kind))
                        return Inspect.Reply.Fail(id, name, "outbox do=enqueue wants kind=<ActionKind> (ListCreate, ListAdd, LibraryAdd, ListRename, ...), not '" + a.Str("kind") + "'");
                    string target = a.Has("target") ? a.Str("target")
                        : OutboxRules.IsCreate(kind) ? OutboxRules.NewLocalUri(kind)
                        : OutboxRules.IsSetKind(kind) ? OutboxFixture.LibrarySet : OutboxFixture.ExistingList;
                    int count = Math.Max(1, a.Int("n", 1));
                    var results = new List<EnqueueResult>(count);
                    for (int i = 0; i < count; i++)
                    {
                        string? subject = a.Has("subject") ? a.Str("subject") : kind is ActionKind.ListAdd or ActionKind.ListRemove || OutboxRules.IsSetKind(kind)
                            ? "fixture:track:" + (20 + i).ToString(CultureInfo.InvariantCulture) : null;
                        if (count > 1 && a.Has("subject")) subject = a.Str("subject") + "#" + i.ToString(CultureInfo.InvariantCulture);
                        var payload = new ActionPayload
                        {
                            Name = a.Has("text") ? a.Str("text") : null,
                            Seen = a.Has("seen") ? a.Str("seen") : null,
                            ItemId = a.Has("item") ? a.Str("item") : kind == ActionKind.ListAdd ? "local-" + OutboxRules.NewKey()[..8] : null,
                            Anchor = a.Has("anchor") ? a.Str("anchor") : null,
                            To = a.Has("to") ? a.Int("to", 0) : null,
                        };
                        Task<EnqueueResult> t = Outbox.EnqueueAsync(new ActionDraft(kind, target, subject, payload));
                        results.Add(t.IsCompleted ? t.Result : new EnqueueResult(OutboxRefusal.Storage, 0));
                    }
                    if (!a.Has("trace") && a.Bool("settle", true)) RunFramesIfMounted(30);
                    return Settled(id, name, a, w =>
                    {
                        w.WriteString("do", verb);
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
                    if (_shell is null)
                        return Inspect.Reply.Fail(id, name, "outbox do=replay needs a mount: its answers publish through the UI poster (mount first)");
                    string outcome = a.Has("outcome") ? a.Str("outcome").ToLowerInvariant() : "apply";
                    string resolve = a.Has("resolve") ? a.Str("resolve").ToLowerInvariant() : "truth";
                    if (Array.IndexOf(OutboxOutcomes, outcome) < 0)
                        return Inspect.Reply.Fail(id, name, "outbox do=replay wants outcome=" + string.Join("|", OutboxOutcomes) + ", not '" + outcome + "'");
                    if (Array.IndexOf(OutboxResolves, resolve) < 0)
                        return Inspect.Reply.Fail(id, name, "outbox do=replay wants resolve=" + string.Join("|", OutboxResolves) + ", not '" + resolve + "'");
                    fixture.SetAnswer(OutboxDoors.OutcomeOf(outcome), a.Int("after", 0));
                    fixture.SetResolve(OutboxDoors.ResolvedOf(resolve));
                    Task<OutboxPass> run = Outbox.ReplayAsync(CancellationToken.None);
                    long until = Environment.TickCount64 + 5_000;
                    while (!run.IsCompleted && Environment.TickCount64 < until) { RunFrames(1); if (!run.IsCompleted) Thread.Sleep(2); }
                    if (!run.IsCompleted) return Inspect.Reply.Fail(id, name, "outbox do=replay did not finish within 5 s");
                    OutboxPass pass = run.Result;
                    if (!a.Has("trace") && a.Bool("settle", true)) RunFramesIfMounted(30);
                    return Settled(id, name, a, w =>
                    {
                        w.WriteString("do", verb);
                        w.WriteString("outcome", outcome);
                        w.WriteString("resolve", resolve);
                        w.WriteStartObject("pass");
                        w.WriteNumber("rounds", pass.Rounds);
                        w.WriteNumber("sent", pass.Sent);
                        w.WriteNumber("settled", pass.Settled);
                        w.WriteNumber("failed", pass.Failed);
                        w.WriteNumber("retried", pass.Retried);
                        w.WriteNumber("uncertain", pass.Uncertain);
                        w.WriteNumber("resolved", pass.Resolved);
                        w.WriteStartArray("lines");
                        foreach (string line in pass.Lines) w.WriteStringValue(line);
                        w.WriteEndArray();
                        w.WriteEndObject();
                        OutboxDoors.Write(w);
                    });
                }
                case "drop-response":
                {
                    var kinds = new List<ActionKind>();
                    foreach (string word in a.List("kinds"))
                    {
                        if (word.Equals("none", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!OutboxRules.TryParseKind(word, out ActionKind k))
                            return Inspect.Reply.Fail(id, name, "outbox do=drop-response wants kinds=<ActionKind>,... (ListCreate,ListAdd) or none, not '" + word + "'");
                        kinds.Add(k);
                    }
                    fixture.SetDrop(kinds);
                    return Inspect.Reply.Ok(id, name, w => { w.WriteString("do", verb); OutboxDoors.Write(w); });
                }
                case "restart":
                {
                    int moved = Outbox.Restart();
                    RunFramesIfMounted(2);
                    return Inspect.Reply.Ok(id, name, w => { w.WriteString("do", verb); w.WriteNumber("becameUncertain", moved); OutboxDoors.Write(w); });
                }
                default:   // retry, discard
                {
                    long rowId = a.Int("id", 0);
                    Task<bool> t = verb == "retry" ? Outbox.Retry(rowId) : Outbox.Discard(rowId);
                    long until = Environment.TickCount64 + 2_000;
                    while (!t.IsCompleted && Environment.TickCount64 < until) Thread.Sleep(1);
                    bool done = t.IsCompleted && t.Result;
                    RunFramesIfMounted(2);
                    return done
                        ? Inspect.Reply.Ok(id, name, w => { w.WriteString("do", verb); w.WriteNumber("id", rowId); OutboxDoors.Write(w); })
                        : Inspect.Reply.Fail(id, name, "outbox do=" + verb + ": no row " + rowId.ToString(CultureInfo.InvariantCulture) + " it applies to (retry: a failed row; discard: any row not Sending)");
                }
            }
        }

        /// <summary>The next mount (and `outbox do=reset`) leaves the memory outbox: its rows and the fixture's knobs go.</summary>
        static void RestoreOutbox()
        {
            if (!Outbox.InMemory) return;
            Outbox.ResetMemory();
            OutboxFixture.Current?.Reset();
        }
    }

    /// <summary>The outbox door's helpers and the JSON both the inspector and a later diag door write.</summary>
    internal static class OutboxDoors
    {
        /// <summary>Memory mode on the fixture, entered once; refused while offline.db is attached (the real outbox).</summary>
        public static bool EnsureMemory(out string why)
        {
            why = "";
            if (Outbox.InMemory && OutboxFixture.Current is not null) return true;
            if (Outbox.Attached)
            {
                why = "the real outbox is attached to offline.db: the outbox door runs on the fixture in memory only";
                return false;
            }
            OutboxFixture fixture;
            try { fixture = OutboxFixture.Create(null); }
            catch (InvalidOperationException ex) { why = ex.Message; return false; }
            if (!Outbox.UseMemory(fixture, OutboxFixture.AccountKey))
            {
                why = "the outbox's memory mode is developer mode only";
                return false;
            }
            return true;
        }

        /// <summary>One made-up row: a song added to (or liked in) <paramref name="target"/>; the song is
        /// <paramref name="subjects"/>[n-1] when the list names one, else a fixture song.</summary>
        public static void Stage(ActionKind kind, string target, int n, ActionState state, ActionError error, string[] subjects)
        {
            string song = n - 1 < subjects.Length ? subjects[n - 1] : "fixture:track:" + (10 + n).ToString(CultureInfo.InvariantCulture);
            var payload = new ActionPayload
            {
                ItemId = kind == ActionKind.ListAdd ? "staged-" + n.ToString(CultureInfo.InvariantCulture) : null,
                Name = kind is ActionKind.ListRename or ActionKind.ListDescribe ? "Staged name " + n.ToString(CultureInfo.InvariantCulture) : null,
            };
            Outbox.Seed(new ActionDraft(kind, target, OutboxRules.IsSetKind(kind) || kind is ActionKind.ListAdd or ActionKind.ListRemove ? song : null, payload), state, error);
        }

        public static ActionOutcome? OutcomeOf(string word) => word switch
        {
            "applied" => ActionOutcome.Applied,
            "conflict" => ActionOutcome.Conflict,
            "forbidden" => ActionOutcome.Forbidden,
            "gone" => ActionOutcome.Gone,
            "invalid" => ActionOutcome.Invalid,
            "retry" => ActionOutcome.RetryLater,
            "unreachable" => ActionOutcome.Unreachable,
            "auth" => ActionOutcome.AuthRequired,
            _ => null,
        };

        public static Resolved? ResolvedOf(string word) => word switch
        {
            "applied" => Resolved.Applied,
            "notapplied" => Resolved.NotApplied,
            "ambiguous" => Resolved.Ambiguous,
            _ => null,
        };

        /// <summary>The outbox (mode, account, counts, every row of the live account, the settled ring) and the fixture's
        /// server, as JSON properties.</summary>
        public static void Write(Utf8JsonWriter w)
        {
            w.WriteStartObject("outbox");
            w.WriteString("mode", Outbox.InMemory ? "memory" : Outbox.Attached ? "offline.db" : "detached");
            w.WriteString("account", Outbox.Account);
            w.WriteString("provider", Outbox.ProviderId);
            PendingAction[] rows = Outbox.Snapshot();
            int pending = 0, failed = 0, uncertain = 0;
            foreach (PendingAction r in rows)
            {
                if (r.State == ActionState.Failed) failed++;
                else { pending++; if (r.State == ActionState.Uncertain) uncertain++; }
            }
            w.WriteNumber("pending", pending);
            w.WriteNumber("failed", failed);
            w.WriteNumber("uncertain", uncertain);
            w.WriteNumber("pendingSignal", Outbox.PendingCount.Peek());
            w.WriteNumber("failedSignal", Outbox.FailedCount.Peek());
            w.WriteStartArray("rows");
            foreach (PendingAction r in rows)
            {
                ActionPayload p = r.Read();
                w.WriteStartObject();
                w.WriteNumber("id", r.Id);
                w.WriteString("key", r.Key);
                w.WriteString("kind", r.Kind.ToString());
                w.WriteString("lane", r.Lane);
                w.WriteString("target", r.Target);
                if (r.Subject is not null) w.WriteString("subject", r.Subject);
                if (p.Name is not null) w.WriteString("text", p.Name);
                if (p.ItemId is not null) w.WriteString("item", p.ItemId);
                w.WriteString("state", OutboxRules.Word(r.State));
                if (r.DependsOn != 0) w.WriteNumber("dependsOn", r.DependsOn);
                w.WriteNumber("attempts", r.Attempts);
                if (r.Error != ActionError.None) w.WriteString("error", r.Error.ToString());
                if (r.ErrorDetail is not null) w.WriteString("detail", r.ErrorDetail);
                if (r.NextAtUtcMs > 0) w.WriteNumber("nextInMs", Math.Max(0, r.NextAtUtcMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("settled");
            foreach (OutboxLogLine line in Outbox.RecentSettled())
                w.WriteStringValue(line.Kind + " " + line.Target + (line.Subject is null ? "" : " " + line.Subject) + " -> " + LogWord(line.Outcome));
            w.WriteEndArray();
            w.WriteEndObject();
            if (OutboxFixture.Current is { } fixture && Outbox.InMemory)
            {
                w.WriteStartObject("fixture");
                fixture.Write(w);
                w.WriteEndObject();
            }
        }

        static string LogWord(byte outcome) => outcome switch
        {
            OutboxRules.LogDiscarded => "discarded",
            OutboxRules.LogSatisfied => "satisfied",
            _ => ((ActionOutcome)outcome).ToString(),
        };
    }

    /// <summary>The snapshot both doors write, and the diag door's verb.</summary>
    public static class NetDoors
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>UI THREAD, <c>wavee://diag?cmd=net[&amp;force=…]</c>: apply the force (if any), then write the snapshot to
        /// logs\evidence\net-yyyyMMdd-HHmmss.json and reply <c>net ok &lt;path&gt;</c>.</summary>
        public static void Apply(string force)
        {
            if (force.Length > 0 && !Connectivity.Force(force.ToLowerInvariant()))
            {
                Evidence.Reply("net", "failed", "force= wants offline|portal|service|off, not '" + force + "'");
                return;
            }
            try
            {
                Directory.CreateDirectory(Evidence.Root);
                string path = Path.Combine(Evidence.Root, "net-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", Inv) + ".json");
                using (var stream = File.Create(path))
                using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                {
                    w.WriteStartObject();
                    Write(w);
                    w.WriteEndObject();
                }
                Log.Info("net", "net.diag snapshot -> " + path);
                Evidence.Reply("net", "ok", path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("net", "net.diag snapshot not written", ex);
                Evidence.Reply("net", "failed", ex.GetType().Name);
            }
        }

        /// <summary>The host's state as JSON properties: state, account, steady, the strip, the stage and force, the link, the
        /// flap guard, the facts (ages in ms, -1 = never) and the last 20 transitions, oldest first.</summary>
        public static void Write(Utf8JsonWriter w)
        {
            long now = Environment.TickCount64;
            NetSnapshot snap = Connectivity.Now;
            w.WriteString("state", ConnectivityRules.Word(snap.State));
            w.WriteString("account", ConnectivityRules.Word(snap.Account));
            w.WriteBoolean("steady", snap.Steady);
            w.WriteBoolean("showsStrip", Connectivity.ShowsStrip);
            w.WriteBoolean("staged", snap.Staged);
            w.WriteBoolean("live", Connectivity.IsLive);
            w.WriteBoolean("offlineMode", Connectivity.OfflineModeOn.Peek());
            w.WriteBoolean("trying", Connectivity.Trying.Peek());
            w.WriteString("force", Connectivity.ForceWord);
            w.WriteBoolean("wireGated", Wire.IsGated);
            w.WriteString("raw", ConnectivityRules.Word(Connectivity.Raw));
            w.WriteString("cause", Connectivity.LastCause.ToString());
            var (unsteady, holdMs) = Connectivity.Flapping;
            w.WriteBoolean("unsteady", unsteady);
            w.WriteNumber("unsteadyHoldMs", holdMs);

            LinkStanding link = Connectivity.LinkNow;
            w.WriteStartObject("link");
            w.WriteString("provider", Connectivity.ProviderName);
            w.WriteString("standing", link.Kind.ToString());
            w.WriteNumber("sinceAgoMs", Ago(now, link.SinceMs));
            w.WriteBoolean("keepsCredential", link.KeepsCredential);
            w.WriteBoolean("parkedByConnectivity", Connectivity.ParkedByUs);
            w.WriteEndObject();

            NetFacts f = Connectivity.CurrentFacts();
            w.WriteStartObject("facts");
            w.WriteBoolean("forced", f.Forced);
            w.WriteString("os", f.Os.ToString());
            w.WriteNumber("osChangedAgoMs", Ago(now, f.OsChangedMs));
            w.WriteNumber("providerOkAgoMs", Ago(now, f.ProviderOkMs));
            w.WriteNumber("providerFailAgoMs", Ago(now, f.ProviderFailMs));
            w.WriteNumber("providerFailsInARow", f.ProviderFailsInARow);
            w.WriteNumber("providerFirstFailAgoMs", Ago(now, f.ProviderFirstFailMs));
            w.WriteNumber("providerRefusalsInARow", f.ProviderRefusalsInARow);
            w.WriteNumber("otherOkAgoMs", Ago(now, f.OtherOkMs));
            w.WriteNumber("portalSeenAgoMs", Ago(now, f.PortalSeenMs));
            w.WriteNumber("linkWaitingAgoMs", Ago(now, f.LinkWaitingSinceMs));
            w.WriteNumber("graceLeftMs", Math.Max(0, f.GraceUntilMs - now));
            w.WriteEndObject();

            w.WriteStartArray("transitions");
            foreach (Connectivity.Transition t in Connectivity.Transitions())
            {
                w.WriteStartObject();
                w.WriteNumber("agoMs", now - t.AtMs);
                w.WriteString("from", ConnectivityRules.Word(t.From));
                w.WriteString("to", ConnectivityRules.Word(t.To));
                w.WriteString("account", ConnectivityRules.Word(t.Account));
                w.WriteString("cause", t.Cause.ToString());
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        static long Ago(long now, long at) => at == 0 ? -1 : now - at;
    }
}
