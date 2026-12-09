// ── Entities/Outbox.Host.cs ──────────────────────────────────────────────────────────────────────────────────────────
// Outbox: Register, Use, Attach, SetAccount, EnqueueAsync, Retry, Discard, CancelLocal, Satisfy, the pending index the
// rows bind, the delivery worker, replay, resolution of lost answers, the inspector's memory mode
//
// Role: HOST (offline-app-behaviour-implementation.md §3, §7.4-§7.8, 7.6.1)
//
//   any thread         the verbs. Each is one Mutate: a decision against the rows and its SQL in ONE offline.db
//                      transaction, on the wavee-offline-db thread (Durable), or under the lock alone (Memory: the
//                      inspector and the fixture, nothing written). A refused write changes nothing: the caller reverts
//                      its control ("nothing is half-recorded").
//   thread pool        the delivery worker: one pass at a time, up to four lanes at once, while Connectivity is Steady,
//                      the account Live and Offline mode off. The rows of a run are marked Sending (and sent_at_utc
//                      written) in one transaction BEFORE the request leaves; the answer settles them in another.
//   UI thread          the signals and the pending index, published through Post after every change (one post in flight).
//
// The rows live in memory (s_rows, every account, id order) and in offline.db; memory is changed inside the transaction
// with an undo log, so a rolled-back job leaves both as they were, and a commit that throws reloads memory from the file.
// The host names no provider: the provider's IActionProvider arrives from the composition root (Use).

using FluentGpu.Signals;
using Microsoft.Data.Sqlite;

namespace Wavee;

/// <summary>What <see cref="Outbox.EnqueueAsync"/> did. <see cref="Id"/> is 0 when nothing was inserted (refused, or the
/// action cancelled or merged into an earlier one: <see cref="Coalesced"/>).</summary>
internal readonly record struct EnqueueResult(OutboxRefusal Refusal, long Id, bool Coalesced = false)
{
    public bool Recorded => Refusal == OutboxRefusal.None;
}

/// <summary>What one delivery pass did (the inspector's reply; logs).</summary>
internal sealed class OutboxPass
{
    public int Rounds, Sent, Settled, Failed, Retried, Uncertain, Resolved;
    public readonly List<string> Lines = [];
}

internal static partial class Outbox
{
    const string Category = "outbox";
    const int GatePollMs = 2_000, RingKeep = 64;

    // ══ composition ══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The UI poster. Defaults to the Store's seam, which Shell.AssignPosters points at the UI thread in the
    /// GUI and in the headless host.</summary>
    public static Action<Action> Post { get; set; } = static a => Store.Post(a);

    /// <summary>The reconnect sync (§7.6 step 1): the provider's library sync and list revalidation, so each lane has the
    /// server's current state before the rebase and before ResolveAsync. Awaited once each time the gate opens. Set by
    /// the provider's composition (O10, O11); null: nothing runs first.</summary>
    public static Func<CancellationToken, ValueTask>? SyncBeforeReplay { get; set; }

    /// <summary>UI thread: a create was applied; (local uri, assigned uri). The sidebar document, the navigation history
    /// and the open page's route swap it in one UI turn (§7.7, O11).</summary>
    public static event Action<string, string>? Assigned;

    /// <summary>The outbox's tables are migration 3 of offline.db, registered at module load; idempotent.</summary>
    public static void Register() => OutboxDb.Register();

    /// <summary>The account's provider joins. Idempotent per instance.</summary>
    public static void Use(IActionProvider provider)
    {
        s_provider = provider;
        Kick();
    }

    /// <summary>The live account ("&lt;provider id&gt;:&lt;account key&gt;"; never a display name), or null when signed out.
    /// Only its rows are sent, overlaid and listed; another account's rows wait in the file for it (§7.8).</summary>
    public static void SetAccount(string? account)
    {
        s_account = account ?? "";
        s_authHold = false;
        Reloaded();
        Kick();
    }

    /// <summary>offline.db is open (the transfer engine's <c>Transfers.Use</c>, or the composition root after it): load
    /// the rows, every one still Sending becomes Uncertain (7.6.1), then deliver. Without the outbox's tables (the file
    /// has not reached migration 3) the outbox stays detached and every enqueue is refused as Storage.</summary>
    public static void Attach(OfflineDb db) => _ = AttachAsync(db);

    static async Task AttachAsync(OfflineDb db)
    {
        try
        {
            await db.Opened.ConfigureAwait(false);
            int recovered = 0;
            bool ok = await db.WriteAsync((d, tx) =>
            {
                if (!OutboxDb.Present(d, tx)) return false;
                recovered = OutboxDb.RecoverSending(d, tx, NowMs());
                List<PendingAction> rows = OutboxDb.LoadAll(d, tx);
                long seq = d.Bind("SELECT ifnull((SELECT seq FROM sqlite_sequence WHERE name='outbox'), 0);", tx).ExecuteScalar() is long s ? s : 0;
                lock (s_lock)
                {
                    s_rows.Clear();
                    s_rows.AddRange(rows);
                    s_nextId = Math.Max(seq, rows.Count > 0 ? rows[^1].Id : 0) + 1;
                    s_db = d;
                    s_mode = Mode.Durable;
                }
                return true;
            }).ConfigureAwait(false);
            if (!ok)
            {
                Log.Warn(Category, $"not attached: offline.db is {db.Facts.Status} at schema {db.Facts.Schema} (the outbox is migration {OutboxDb.Schema})");
                return;
            }
            Log.Info(Category, $"attached: {s_rows.Count} rows, {recovered} Sending became Uncertain");
            Reloaded();
            Kick();
        }
        catch (Exception ex)
        {
            Log.Warn(Category, "attach failed", ex);
        }
    }

    /// <summary>Exit tail: cancel the run in flight. Its rows become Uncertain if the file still takes the write, and at
    /// the next start otherwise.</summary>
    public static void Shutdown()
    {
        s_timer.Change(Timeout.Infinite, Timeout.Infinite);
        try { s_cts.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>The provider asked for a sign-in and the account is live again: the held lanes go.</summary>
    public static void AuthRestored()
    {
        s_authHold = false;
        Kick();
    }

    // ══ state ════════════════════════════════════════════════════════════════════════════════════════════════════════

    enum Mode : byte { Detached, Durable, Memory }

    static readonly Lock s_lock = new();
    /// <summary>Every account's rows, in id order. Written under s_lock only (inside a Mutate).</summary>
    static readonly List<PendingAction> s_rows = [];
    static readonly Queue<OutboxLogLine> s_ring = new();
    static long s_nextId = 1;
    static volatile Mode s_mode;
    static OfflineDb? s_db;
    static volatile IActionProvider? s_provider;
    static volatile string s_account = "";
    static volatile bool s_authHold;
    static long s_authHoldUntil;
    static bool s_wasOpen;
    static readonly CancellationTokenSource s_cts = new();

    static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>True when rows are kept somewhere: offline.db (attached) or memory (the inspector).</summary>
    public static bool Attached => s_mode != Mode.Detached;

    public static bool InMemory => s_mode == Mode.Memory;

    public static string Account => s_account;

    public static string ProviderId => s_provider?.ProviderId ?? "";

    /// <summary>Any thread: a copy of the live account's rows, in id order.</summary>
    public static PendingAction[] Snapshot()
    {
        lock (s_lock) return [.. AccountRows(s_account)];
    }

    /// <summary>Any thread: a copy of one lane's rows of the live account (O10/O11 rebase and overlay against it).</summary>
    public static PendingAction[] LaneRows(string lane)
    {
        string account = s_account;
        lock (s_lock)
        {
            var list = new List<PendingAction>();
            foreach (PendingAction r in s_rows) if (r.Account == account && r.Lane == lane) list.Add(r);
            return [.. list];
        }
    }

    /// <summary>Any thread: the newest settled lines kept in memory, newest last.</summary>
    public static OutboxLogLine[] RecentSettled()
    {
        lock (s_lock) return [.. s_ring];
    }

    /// <summary>Under s_lock: the account's rows (a new list).</summary>
    static List<PendingAction> AccountRows(string account)
    {
        var list = new List<PendingAction>(s_rows.Count);
        foreach (PendingAction r in s_rows) if (r.Account == account) list.Add(r);
        return list;
    }

    // ══ the pending index (UI thread) ════════════════════════════════════════════════════════════════════════════════

    /// <summary>Rows of the live account that wait: Pending, Sending and Uncertain.</summary>
    public static readonly Signal<int> PendingCount = new(0);
    public static readonly Signal<int> FailedCount = new(0);
    public static readonly Signal<int> UncertainCount = new(0);
    /// <summary>Bumped after every published change: a surface that lists rows (the Sync group) re-reads <see cref="Rows"/>.</summary>
    public static readonly Signal<int> Version = new(0);

    /// <summary>Bumped by the publish after the rows were (re)loaded rather than changed by a verb: offline.db attached, the
    /// account changed, memory mode began. The overlay (§7.5) is applied "when either arrives": a list that landed
    /// before its waiting rows were read takes them here (<c>PlaylistOverlay</c>).</summary>
    public static readonly Signal<int> Loads = new(0);

    /// <summary>UI thread: the live account's rows as last published, in id order.</summary>
    public static PendingAction[] Rows { get; private set; } = [];

    static Dictionary<string, HashSet<string>> s_waitingByTarget = new(StringComparer.Ordinal);
    static Dictionary<string, int> s_waitingCount = new(StringComparer.Ordinal);
    static int s_publishQueued, s_reloadQueued;
    static readonly Action s_publish = PublishOnUi;

    /// <summary>UI thread: does an action on <paramref name="subject"/> in <paramref name="target"/> (a set, a playlist)
    /// wait? Null subject: any action on the target. No allocation.</summary>
    public static bool IsPending(string target, string? subject) =>
        s_waitingByTarget.TryGetValue(target, out HashSet<string>? subjects) && (subject is null || subjects.Contains(subject));

    /// <summary>UI thread: how many actions on <paramref name="target"/> wait (the page status line's count).</summary>
    public static int PendingIn(string target) => s_waitingCount.TryGetValue(target, out int n) ? n : 0;

    static void Changed()
    {
        if (Interlocked.Exchange(ref s_publishQueued, 1) == 0) Post(s_publish);
    }

    /// <summary>The rows were (re)loaded: publish, and bump <see cref="Loads"/> with it.</summary>
    static void Reloaded()
    {
        Volatile.Write(ref s_reloadQueued, 1);
        Changed();
    }

    static void PublishOnUi()
    {
        Volatile.Write(ref s_publishQueued, 0);
        PendingAction[] rows;
        lock (s_lock) rows = [.. AccountRows(s_account)];
        var byTarget = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        int waiting = 0, failed = 0, uncertain = 0;
        foreach (PendingAction r in rows)
        {
            if (r.State == ActionState.Failed) { failed++; continue; }
            waiting++;
            if (r.State == ActionState.Uncertain) uncertain++;
            if (!byTarget.TryGetValue(r.Target, out HashSet<string>? subjects)) byTarget[r.Target] = subjects = new(StringComparer.Ordinal);
            if (r.Subject is not null) subjects.Add(r.Subject);
            counts[r.Target] = counts.TryGetValue(r.Target, out int n) ? n + 1 : 1;
        }
        s_waitingByTarget = byTarget;
        s_waitingCount = counts;
        Rows = rows;
        PendingCount.Value = waiting;
        FailedCount.Value = failed;
        UncertainCount.Value = uncertain;
        Version.Value = Version.Peek() + 1;
        if (Interlocked.Exchange(ref s_reloadQueued, 0) == 1) Loads.Value = Loads.Peek() + 1;
    }

    // ══ the transaction: SQL first, memory with an undo log ══════════════════════════════════════════════════════════

    /// <summary>One mutation's writes. Every change goes to the file (when attached) and to memory at once, so the body
    /// reads its own writes; a body that returns false or throws is undone.</summary>
    sealed class Tx(OfflineDb? db, SqliteTransaction? sql)
    {
        readonly List<(long Id, PendingAction? Before)> _undo = [];
        readonly List<OutboxLogLine> _log = [];
        List<Action>? _after;

        public PendingAction? Get(long id)
        {
            int i = OutboxRules.IndexOf(s_rows, id);
            return i < 0 ? null : s_rows[i];
        }

        public void Insert(PendingAction a)
        {
            if (db is not null) OutboxDb.Insert(db, sql!, a);
            _undo.Add((a.Id, null));
            PutRow(a);
        }

        public void Put(PendingAction a)
        {
            PendingAction? before = Get(a.Id);
            if (before is null) return;
            if (db is not null) OutboxDb.Update(db, sql!, a);
            _undo.Add((a.Id, before));
            PutRow(a);
        }

        public void Delete(long id)
        {
            PendingAction? before = Get(id);
            if (before is null) return;
            if (db is not null) OutboxDb.Delete(db, sql!, id);
            _undo.Add((id, before));
            RemoveRow(id);
        }

        public void Log(PendingAction a, byte outcome, int attempts, long nowUtcMs)
        {
            if (db is not null) OutboxDb.Log(db, sql!, a, outcome, attempts, nowUtcMs);
            _log.Add(new OutboxLogLine(a.Kind, a.Target, a.Subject, outcome, attempts, a.CreatedAtUtcMs, nowUtcMs));
        }

        /// <summary>Run after the commit, off the lock (the UI event of an assigned uri).</summary>
        public void After(Action a) => (_after ??= []).Add(a);

        public void Undo()
        {
            for (int i = _undo.Count - 1; i >= 0; i--)
            {
                (long id, PendingAction? before) = _undo[i];
                if (before is null) RemoveRow(id); else PutRow(before);
            }
            _undo.Clear();
        }

        public void Done()
        {
            foreach (OutboxLogLine line in _log)
            {
                s_ring.Enqueue(line);
                if (s_ring.Count > RingKeep) s_ring.Dequeue();
            }
        }

        public void RunAfter()
        {
            if (_after is null) return;
            foreach (Action a in _after) a();
        }

        static void PutRow(PendingAction a)
        {
            int lo = 0, hi = s_rows.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >>> 1;
                long v = s_rows[mid].Id;
                if (v == a.Id) { s_rows[mid] = a; return; }
                if (v < a.Id) lo = mid + 1; else hi = mid - 1;
            }
            s_rows.Insert(lo, a);
        }

        static void RemoveRow(long id)
        {
            int i = OutboxRules.IndexOf(s_rows, id);
            if (i >= 0) s_rows.RemoveAt(i);
        }
    }

    /// <summary>Run <paramref name="body"/> as one transaction. True: committed (and published). False: refused, rolled
    /// back, or nothing is attached.</summary>
    static Task<bool> Mutate(Func<Tx, bool> body)
    {
        Mode mode = s_mode;
        if (mode == Mode.Memory)
        {
            var tx = new Tx(null, null);
            bool ok;
            lock (s_lock) ok = RunBody(tx, body);
            if (ok) { tx.RunAfter(); Changed(); }
            return Task.FromResult(ok);
        }
        if (mode == Mode.Durable && s_db is { } db)
        {
            Tx? ran = null;
            Task<bool> write = db.WriteAsync((d, sql) =>
            {
                var tx = new Tx(d, sql);
                ran = tx;
                lock (s_lock)
                {
                    try { if (body(tx)) { tx.Done(); return true; } }
                    catch { tx.Undo(); throw; }
                    tx.Undo();
                    return false;
                }
            });
            return Finish(write, () => ran);
        }
        return Task.FromResult(false);
    }

    static bool RunBody(Tx tx, Func<Tx, bool> body)
    {
        try
        {
            if (body(tx)) { tx.Done(); return true; }
        }
        catch (Exception ex)
        {
            Log.Warn(Category, "mutation failed", ex);
        }
        tx.Undo();
        return false;
    }

    static async Task<bool> Finish(Task<bool> write, Func<Tx?> ran)
    {
        try
        {
            bool ok = await write.ConfigureAwait(false);
            if (ok) { ran()?.RunAfter(); Changed(); }
            return ok;
        }
        catch (Exception ex)
        {
            // The body ran and the commit (or a statement) threw: memory may hold what the file does not. Read it back.
            Log.Warn(Category, "write failed; reloading the rows from offline.db", ex);
            Reload();
            return false;
        }
    }

    static void Reload()
    {
        if (s_db is not { } db) return;
        bool posted = db.Post(static (d, _) =>
        {
            try
            {
                List<PendingAction> rows = OutboxDb.LoadAll(d, null);
                lock (s_lock)
                {
                    s_rows.Clear();
                    s_rows.AddRange(rows);
                    if (rows.Count > 0) s_nextId = Math.Max(s_nextId, rows[^1].Id + 1);
                }
                Changed();
            }
            catch (Exception ex) { Log.Warn(Category, "reload failed", ex); }
        });
        if (!posted) Log.Warn(Category, "reload refused: offline.db is closed or full");
    }

    // ══ verbs ════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Write the action down (coalescing against the lane's Pending rows inside the insert transaction, §7.4),
    /// then deliver. A refusal records nothing: the caller reverts its control and says why (§7.3).</summary>
    public static async Task<EnqueueResult> EnqueueAsync(ActionDraft draft)
    {
        if (s_mode == Mode.Detached) return new(OutboxRefusal.Storage, 0);
        IActionProvider? provider = s_provider;
        string account = s_account;
        if (provider is null || account.Length == 0) return new(OutboxRefusal.SignIn, 0);
        ActionSupport support = provider.Supports(draft.Kind, draft.Target);
        bool offline = Connectivity.Now.Offline;
        OutboxRefusal refusal = OutboxRefusal.None;
        long id = 0;
        bool coalesced = false;
        bool ok = await Mutate(tx =>
        {
            long now = NowMs();
            List<PendingAction> mine = AccountRows(account);
            refusal = OutboxRules.Allowed(support, signedIn: true, offline, mine.Count);
            if (refusal != OutboxRefusal.None) return false;
            string lane = OutboxRules.LaneOf(draft.Kind, draft.Target);
            OutboxRules.Coalesced c = OutboxRules.Coalesce(mine, draft, lane, now);
            foreach (long d in c.Delete) tx.Delete(d);
            if (c.Update is { } update) tx.Put(update);
            if (!c.Append) { coalesced = true; return true; }
            var row = new PendingAction
            {
                Id = s_nextId,
                Key = OutboxRules.NewKey(),
                Account = account,
                Lane = lane,
                Kind = draft.Kind,
                Target = draft.Target,
                Subject = draft.Subject,
                Payload = draft.Payload.Encode(),
                BaseRevision = draft.BaseRevision,
                DependsOn = OutboxRules.DependencyOf(mine, draft),
                State = ActionState.Pending,
                CreatedAtUtcMs = now,
                UpdatedAtUtcMs = now,
            };
            tx.Insert(row);
            s_nextId++;
            id = row.Id;
            return true;
        }).ConfigureAwait(false);
        if (!ok) return new(refusal != OutboxRefusal.None ? refusal : OutboxRefusal.Storage, 0);
        Kick();
        return new(OutboxRefusal.None, id, coalesced);
    }

    /// <summary>"Try again" on a failed row: back to Pending with its counters cleared, and its failed dependants with
    /// it. An unconfirmed row ("Create it", "Add again", 7.6.1) is sent with a NEW key: Wavee never creates a duplicate
    /// without that click.</summary>
    public static Task<bool> Retry(long id) => Mutate(tx =>
    {
        PendingAction? row = tx.Get(id);
        if (row is null || row.State != ActionState.Failed) return false;
        long now = NowMs();
        tx.Put(row with
        {
            Key = row.Error == ActionError.Unconfirmed ? OutboxRules.NewKey() : row.Key,
            State = ActionState.Pending, Attempts = 0, NextAtUtcMs = 0, Error = ActionError.None, ErrorDetail = null, UpdatedAtUtcMs = now,
        });
        foreach (PendingAction r in s_rows.ToArray())
            if (r.DependsOn == id && r.State == ActionState.Failed && r.Error == ActionError.DependencyFailed)
                tx.Put(r with { State = ActionState.Pending, Error = ActionError.None, ErrorDetail = null, UpdatedAtUtcMs = now });
        return true;
    }).ContinueWith(static t => { if (t.Result) Kick(); return t.Result; }, TaskScheduler.Default);

    /// <summary>"Discard" ("Dismiss"): the row goes, logged as discarded; a discarded create fails its dependants (§7.7).
    /// A row whose request is out (Sending) cannot be discarded.</summary>
    public static Task<bool> Discard(long id) => Mutate(tx =>
    {
        PendingAction? row = tx.Get(id);
        if (row is null || row.State == ActionState.Sending) return false;
        long now = NowMs();
        tx.Delete(id);
        tx.Log(row, OutboxRules.LogDiscarded, row.Attempts, now);
        FailDependants(tx, id, now);
        return true;
    });

    /// <summary>A playlist or folder that exists only on this PC (its create is still Pending) is deleted: the create and
    /// every action that depends on it go, nothing is sent (§7.3, §7.4). False when the create is out or gone.</summary>
    public static Task<bool> CancelLocal(string localUri) => Mutate(tx =>
    {
        List<PendingAction> mine = AccountRows(s_account);
        PendingAction? create = OutboxRules.CreateOf(mine, localUri);
        if (create is null || create.State != ActionState.Pending) return false;
        foreach (long d in OutboxRules.CancelCreate(mine, create.Id)) tx.Delete(d);
        return true;
    });

    /// <summary>The rebase's answer (§7.6 step 2): Pending rows already true on the server settle without a send, logged
    /// as satisfied. Dropped moves (§7.7) settle the same way; the caller shows its one notice.</summary>
    public static Task<bool> Satisfy(IReadOnlyList<long> ids) => Mutate(tx =>
    {
        long now = NowMs();
        int n = 0;
        foreach (long id in ids)
        {
            PendingAction? row = tx.Get(id);
            if (row is null || row.State != ActionState.Pending) continue;
            tx.Delete(id);
            tx.Log(row, OutboxRules.LogSatisfied, row.Attempts, now);
            n++;
        }
        return n > 0;
    });

    // ══ delivery ═════════════════════════════════════════════════════════════════════════════════════════════════════

    static readonly SemaphoreSlim s_pass = new(1, 1);
    /// <summary>0 idle, 1 a pass runs, 2 a pass runs and another was asked for.</summary>
    static int s_kickState;
    static readonly Func<Task> s_loop = LoopAsync;
    static readonly Timer s_timer = new(static _ => Kick(), null, Timeout.Infinite, Timeout.Infinite);

    /// <summary>Any thread: deliver what can go. Cheap when nothing waits. Memory mode never delivers on its own: the
    /// inspector replays explicitly.</summary>
    public static void Kick()
    {
        if (s_mode != Mode.Durable) return;
        while (true)
        {
            int st = Volatile.Read(ref s_kickState);
            if (st == 0)
            {
                if (Interlocked.CompareExchange(ref s_kickState, 1, 0) == 0) { _ = Task.Run(s_loop); return; }
            }
            else if (st == 2 || Interlocked.CompareExchange(ref s_kickState, 2, 1) == 1) return;
        }
    }

    static async Task LoopAsync()
    {
        while (true)
        {
            Volatile.Write(ref s_kickState, 1);
            try { await PassAsync(gate: true, s_cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Warn(Category, "delivery pass failed", ex); }
            if (Interlocked.CompareExchange(ref s_kickState, 0, 1) == 1) break;
        }
        ScheduleWake();
    }

    /// <summary>After a pass: wake when the earliest timed row comes due, or poll the gate while rows wait behind it.</summary>
    static void ScheduleWake()
    {
        if (s_mode != Mode.Durable) return;
        long due;
        bool waiting = false;
        lock (s_lock)
        {
            List<PendingAction> mine = AccountRows(s_account);
            foreach (PendingAction r in mine) if (r.State is ActionState.Pending or ActionState.Uncertain) { waiting = true; break; }
            due = OutboxRules.NextDueInMs(mine, NowMs());
        }
        if (!waiting) return;
        long wait = !GateOpen() ? GatePollMs : due >= 0 ? due : -1;
        if (wait >= 0) s_timer.Change(Math.Clamp(wait, 50, int.MaxValue), Timeout.Infinite);
    }

    /// <summary>Delivery runs when Connectivity is Steady, the account Live, Offline mode off, a provider and an account
    /// are known, and no AuthRequired answer is holding the outbox.</summary>
    static bool GateOpen()
    {
        NetSnapshot n = Connectivity.Now;
        if (!n.Steady || n.Account != AccountStanding.Live || n.Offline || n.State != NetState.Online) return false;
        if (s_authHold)
        {
            if (NowMs() < Volatile.Read(ref s_authHoldUntil)) return false;
            s_authHold = false;
        }
        return s_provider is not null && s_account.Length > 0;
    }

    /// <summary>The inspector's replay (and V10/V18): one pass against the attached provider, without the gate and the
    /// reconnect sync.</summary>
    public static Task<OutboxPass> ReplayAsync(CancellationToken ct) => PassAsync(gate: false, ct);

    static async Task<OutboxPass> PassAsync(bool gate, CancellationToken ct)
    {
        var pass = new OutboxPass();
        await s_pass.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (gate)
            {
                if (!GateOpen()) { s_wasOpen = false; return pass; }
                if (!s_wasOpen)
                {
                    s_wasOpen = true;
                    if (SyncBeforeReplay is { } sync)
                    {
                        try { await sync(ct).ConfigureAwait(false); }
                        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn(Category, "reconnect sync failed; replaying anyway", ex); }
                    }
                }
            }
            for (int round = 0; round < 1_000; round++)
            {
                if (gate && !GateOpen()) break;
                IActionProvider? provider = s_provider;
                string account = s_account;
                if (provider is null || account.Length == 0) break;
                long now = NowMs();
                List<PendingAction> all;
                lock (s_lock) all = AccountRows(account);

                var lanes = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (PendingAction r in all)
                    if (r.State is ActionState.Pending or ActionState.Uncertain && seen.Add(r.Lane)) lanes.Add(r.Lane);

                var work = new List<Task>();
                foreach (string lane in lanes)
                {
                    if (work.Count >= OutboxRules.MaxLanesAtOnce) break;
                    List<PendingAction> unsure = OutboxRules.Resolvable(all, lane, now);
                    if (unsure.Count > 0) { work.Add(ResolveAsync(provider, unsure, pass, ct)); continue; }
                    List<PendingAction> run = OutboxRules.NextRun(all, lane, now);
                    if (run.Count > 0) work.Add(SendAsync(provider, run, pass, ct));
                }
                if (work.Count == 0) break;
                pass.Rounds++;
                await Task.WhenAll(work).ConfigureAwait(false);
            }
            return pass;
        }
        finally
        {
            s_pass.Release();
        }
    }

    /// <summary>One run: Sending and sent_at_utc in one transaction before the request leaves; then each answer settles
    /// its row. No answer (a throw, a cancel, a timeout): every row of the run is Uncertain.</summary>
    static async Task SendAsync(IActionProvider provider, List<PendingAction> run, OutboxPass pass, CancellationToken ct)
    {
        long sentAt = NowMs();
        var sending = new PendingAction[run.Count];
        bool marked = await Mutate(tx =>
        {
            for (int i = 0; i < run.Count; i++)
            {
                PendingAction? cur = tx.Get(run[i].Id);
                if (cur is null || cur.State != ActionState.Pending) return false;   // discarded or merged meanwhile: next round
                sending[i] = cur with { State = ActionState.Sending, SentAtUtcMs = sentAt, UpdatedAtUtcMs = sentAt };
                tx.Put(sending[i]);
            }
            pass.Sent += run.Count;
            return true;
        }).ConfigureAwait(false);
        if (!marked) return;

        ActionResult[]? results = null;
        try { results = await provider.ApplyAsync(sending, ct).ConfigureAwait(false); }
        catch (Exception ex) { Log.Info(Category, $"run of {sending.Length} {sending[0].Kind} on {sending[0].Lane}: no answer ({ex.GetType().Name}); Uncertain"); }

        long now = NowMs();
        await Mutate(tx =>
        {
            for (int i = 0; i < sending.Length; i++)
            {
                PendingAction? cur = tx.Get(sending[i].Id);
                if (cur is null || cur.State != ActionState.Sending) continue;
                if (results is null || i >= results.Length)
                {
                    tx.Put(cur with { State = ActionState.Uncertain, UpdatedAtUtcMs = now });
                    pass.Uncertain++;
                    pass.Lines.Add($"#{cur.Id} {cur.Kind} -> uncertain");
                    continue;
                }
                Verdict v = OutboxRules.Decide(cur, results[i], now);
                Apply(tx, cur, v, now, pass);
                pass.Lines.Add($"#{cur.Id} {cur.Kind} {results[i].Outcome} -> {v.Kind}");
            }
            return true;
        }).ConfigureAwait(false);
    }

    /// <summary>7.6.1: ask the provider whether each Uncertain row is already applied, and act on the answer.</summary>
    static async Task ResolveAsync(IActionProvider provider, List<PendingAction> rows, OutboxPass pass, CancellationToken ct)
    {
        ResolveResult[]? answers = null;
        try { answers = await provider.ResolveAsync(rows.ToArray(), ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Info(Category, $"resolve of {rows.Count} on {rows[0].Lane} failed ({ex.GetType().Name}); asked again later");
        }
        long now = NowMs();
        await Mutate(tx =>
        {
            for (int i = 0; i < rows.Count; i++)
            {
                PendingAction? cur = tx.Get(rows[i].Id);
                if (cur is null || cur.State != ActionState.Uncertain) continue;
                if (answers is null || i >= answers.Length)
                {
                    tx.Put(cur with { NextAtUtcMs = now + OutboxRules.ResolveRetryMs, UpdatedAtUtcMs = now });
                    continue;
                }
                Verdict v = OutboxRules.DecideResolved(cur, answers[i]);
                Apply(tx, cur, v, now, pass);
                pass.Resolved++;
                pass.Lines.Add($"#{cur.Id} {cur.Kind} resolved {answers[i].State} -> {v.Kind}");
            }
            return true;
        }).ConfigureAwait(false);
    }

    /// <summary>Inside a Mutate: what a verdict does to the row and to the rows that follow it.</summary>
    static void Apply(Tx tx, PendingAction row, in Verdict v, long now, OutboxPass pass)
    {
        switch (v.Kind)
        {
            case VerdictKind.Settle:
                tx.Delete(row.Id);
                tx.Log(row, (byte)v.Logged, v.Attempts, now);
                if (OutboxRules.IsCreate(row.Kind) && v.AssignedUri is { Length: > 0 } uri && uri != row.Target) MapAssigned(tx, row, uri, now);
                pass.Settled++;
                return;
            case VerdictKind.Fail:
                Fail(tx, row, v.Error, v.Detail, v.Attempts, now);
                pass.Failed++;
                return;
            case VerdictKind.FailLane:
                Fail(tx, row, v.Error, v.Detail, v.Attempts, now);
                pass.Failed++;
                foreach (PendingAction r in s_rows.ToArray())
                    if (r.Account == row.Account && r.Lane == row.Lane && r.Id > row.Id && r.State == ActionState.Pending)
                    {
                        Fail(tx, r, v.Error, v.Detail, r.Attempts, now);
                        pass.Failed++;
                    }
                return;
            case VerdictKind.Rebase:
                tx.Put(row with
                {
                    State = ActionState.Pending, Attempts = v.Attempts, Error = ActionError.Conflict, NextAtUtcMs = 0,
                    BaseRevision = v.Revision ?? row.BaseRevision, UpdatedAtUtcMs = now,
                });
                pass.Retried++;
                return;
            case VerdictKind.AuthWait:
                tx.Put(row with { State = ActionState.Pending, NextAtUtcMs = now + OutboxRules.UnreachableWaitMs, UpdatedAtUtcMs = now });
                Volatile.Write(ref s_authHoldUntil, now + 60_000);
                s_authHold = true;
                pass.Retried++;
                return;
            default:   // Retry
                tx.Put(row with
                {
                    State = ActionState.Pending, Attempts = v.Attempts, Error = v.Error, NextAtUtcMs = v.NextAtUtcMs,
                    BaseRevision = v.Revision ?? row.BaseRevision, UpdatedAtUtcMs = now,
                });
                pass.Retried++;
                return;
        }
    }

    static void Fail(Tx tx, PendingAction row, ActionError error, string? detail, int attempts, long now)
    {
        tx.Put(row with { State = ActionState.Failed, Error = error, ErrorDetail = detail, Attempts = attempts, UpdatedAtUtcMs = now });
        // An unconfirmed create keeps its dependants waiting for the user's choice; any other failure takes them with it.
        if (error != ActionError.Unconfirmed) FailDependants(tx, row.Id, now);
    }

    static void FailDependants(Tx tx, long id, long now)
    {
        foreach (PendingAction r in s_rows.ToArray())
            if (r.DependsOn == id && r.State is ActionState.Pending or ActionState.Failed && r.Error != ActionError.DependencyFailed)
            {
                tx.Put(r with { State = ActionState.Failed, Error = ActionError.DependencyFailed, ErrorDetail = null, UpdatedAtUtcMs = now });
                FailDependants(tx, r.Id, now);
            }
    }

    /// <summary>The create succeeded (§7.7): its assigned uri replaces the local id in every row of the account, in the
    /// same transaction, and the dependants stop waiting. The UI swaps the route after the commit.</summary>
    static void MapAssigned(Tx tx, PendingAction create, string assigned, long now)
    {
        string local = create.Target;
        foreach (PendingAction r in s_rows.ToArray())
        {
            if (r.Account != create.Account) continue;
            bool target = r.Target == local, subject = r.Subject == local, dep = r.DependsOn == create.Id;
            if (!target && !subject && !dep) continue;
            string newTarget = target ? assigned : r.Target;
            tx.Put(r with
            {
                Target = newTarget,
                Subject = subject ? assigned : r.Subject,
                Lane = OutboxRules.LaneOf(r.Kind, newTarget),
                DependsOn = dep ? 0 : r.DependsOn,
                UpdatedAtUtcMs = now,
            });
        }
        tx.After(() => Post(() => Assigned?.Invoke(local, assigned)));
    }

    // ══ the inspector's memory mode (developer mode / --inspect only) ════════════════════════════════════════════════

    /// <summary>Rows in memory, nothing written, against <paramref name="provider"/> (the fixture). Refused while
    /// offline.db is attached: the real outbox is never replaced.</summary>
    public static bool UseMemory(IActionProvider provider, string account)
    {
        if (!Platform.Args.Headless && !Platform.Developer.Enabled.Peek()) return false;
        if (s_mode == Mode.Durable) return false;
        lock (s_lock)
        {
            s_rows.Clear();
            s_ring.Clear();
            s_nextId = 1;
            s_db = null;
            s_mode = Mode.Memory;
        }
        s_provider = provider;
        s_account = account;
        s_authHold = false;
        Reloaded();
        return true;
    }

    /// <summary>Memory mode: put a made-up row in as it stands (`outbox do=stage`: pending, failed and uncertain marks).
    /// Returns its id; 0 outside memory mode.</summary>
    public static long Seed(ActionDraft draft, ActionState state, ActionError error = ActionError.None)
    {
        if (s_mode != Mode.Memory) return 0;
        long id = 0;
        _ = Mutate(tx =>
        {
            long now = NowMs();
            List<PendingAction> mine = AccountRows(s_account);
            var row = new PendingAction
            {
                Id = s_nextId++, Key = OutboxRules.NewKey(), Account = s_account, Lane = OutboxRules.LaneOf(draft.Kind, draft.Target),
                Kind = draft.Kind, Target = draft.Target, Subject = draft.Subject, Payload = draft.Payload.Encode(), BaseRevision = draft.BaseRevision,
                DependsOn = OutboxRules.DependencyOf(mine, draft), State = state, Error = error,
                SentAtUtcMs = state is ActionState.Sending or ActionState.Uncertain ? now : 0, CreatedAtUtcMs = now, UpdatedAtUtcMs = now,
            };
            tx.Insert(row);
            id = row.Id;
            return true;
        });
        return id;
    }

    /// <summary>Memory mode: what a start does (7.6.1): every row still Sending becomes Uncertain.</summary>
    public static int Restart()
    {
        if (s_mode != Mode.Memory) return 0;
        int n = 0;
        _ = Mutate(tx =>
        {
            long now = NowMs();
            foreach (PendingAction r in s_rows.ToArray())
                if (r.State == ActionState.Sending) { tx.Put(r with { State = ActionState.Uncertain, UpdatedAtUtcMs = now }); n++; }
            return true;
        });
        return n;
    }

    /// <summary>Leave memory mode: the rows go, the outbox is detached again. No-op otherwise.</summary>
    public static void ResetMemory()
    {
        if (s_mode != Mode.Memory) return;
        lock (s_lock)
        {
            s_rows.Clear();
            s_ring.Clear();
            s_mode = Mode.Detached;
        }
        s_provider = null;
        s_account = "";
        Changed();
    }
}
