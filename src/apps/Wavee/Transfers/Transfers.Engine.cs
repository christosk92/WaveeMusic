// ── Transfers/Transfers.Engine.cs ────────────────────────────────────────────────────────────────────────────────────
// Transfers.Engine (the scheduler), TransferStatus
//
// Role: ENGINE, the scheduler (plan offline-transfer-engine-implementation.md §4, §5.1, §5.5, §8.2-8.5, §9, §10's batch,
// §11's figures, §13.3's snapshot)
//
//   caller (UI)        Start: the lock file and offline.db's open (so OfflineDb.Current exists when Use returns: the offline
//                      manager and the outbox attach to it next), then the thread. Stop / Crash from Transfers.Host.
//   wavee-transfers    the ONLY owner of every row, group, host window, reservation and figure. Its loop: drain the inbox
//                      (verbs, worker events), sample the environment, settle ended runs, admit (gates → pick → plan →
//                      reserve → host → start), tick (meters, AIMD, gates that close on running rows, the 4 Hz figures),
//                      publish the board, and every 2 s write the batch (resume points, reasons, host stats).
//   workers (pool)     TransferWorker's three doors; they report through the run object and the inbox, never here.
//   move job (pool)    RootMoveJob: persistence through this class as its IRootMoveSink.
//
// Writes: "at once" for state, plan facts, attempts, boosts, cancels and validators (one Write each, FIFO with the worker's
// own two commit statements); the resume points and reasons in the 2 s batch. Nothing here reads a signal or names a
// provider: providers, the playback delegate and the poster arrive from the composition root.

using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using FluentGpu.Controls;
using FluentGpu.WindowsApi.Power;

namespace Wavee;

/// <summary>What the scheduler counted at the end of its last pass (the inspector's `downloads do=wait`). Any thread.</summary>
/// <param name="Loaded">offline.db was opened, recovered and loaded.</param>
/// <param name="Pending">Rows not Done and not Failed.</param>
/// <param name="Active">Rows with a run (plan, transfer or recovery).</param>
/// <param name="Blocked">Waiting rows whose reason is a gate (not Queued, not None).</param>
internal readonly record struct TransferStatus(
    bool Running, bool Loaded, bool LockHeld, int Pending, int Active, int Queued, int Blocked, int Failed, int Done, long Passes);

internal static partial class Transfers
{
    static long s_runIds;

    /// <summary>One engine: one profile's scheduler thread and everything it owns.</summary>
    sealed class Engine : IRootMoveSink
    {
        const int TickMs = 250, BatchMs = 2_000, IdleWaitMs = 1_000, EmptyWaitMs = 30_000, AdmitDelayMs = 3_000;
        const int UrgentParkMs = 10_000, UrgentTailMs = 2_000, WakeQuietMs = 10_000, ResumeOnlineMs = 2_000;
        const int PlanLifeMs = 10 * 60_000, IssuesKept = 50, RecentKept = 100, SweepFirstMs = 60_000;
        const long SweepEveryMs = 24L * 3_600_000;
        const int DrainMs = 1_500;

        readonly TransferOptions _o;
        readonly Thread _thread;
        readonly TransferPacer _pacer = new();
        readonly TransferClients _clients = new();
        readonly HashShelf _shelf = new();
        readonly TransferHosts _hosts = new();
        readonly TransferAmbient _ambient = new();
        readonly DiskBook _book;
        TransferRunKit _kit = null!;
        OfflineDb? _db;
        bool _ownsDb;
        TransferLock? _lock;
        bool _lockHeld, _loaded;

        volatile bool _stopping, _crashed;
        readonly ConcurrentDictionary<long, TransferRun> _live = new();      // every run in flight (Crash stops them off-thread)

        // ── rows (scheduler thread) ──────────────────────────────────────────────────────────────────────────────────

        sealed class Group(string id, string providerId, string label, bool paused, long seq)
        {
            public readonly string Id = id, ProviderId = providerId;
            public string Label = label;
            public bool Paused = paused;
            public readonly long Seq = seq;
            public long Deficit;
            public int CommittedThisSession;
        }

        enum Step : byte { None, Plan, Transfer, Recover }

        sealed class Row(StoredTransfer stored, TransferRequest request, bool loaded)
        {
            public StoredTransfer S = stored;
            public TransferRequest Request = request;
            public readonly bool Loaded = loaded;
            public List<StoredSource> Sources = [];
            public TransferRun? Run;
            public Task? RunTask;
            public Step Step;
            public DiskClaim Claim;
            public TransferHost? Host;
            public bool HostStarted;
            public string HostKey = "";
            public TransferPlan? Plan;
            public long PlanAtMs;
            public Meter Meter;
            public int Slot = -1;
            public BlockReason Reason = BlockReason.Queued;
            public string Detail = "";
            public BlockReason PendingStop;
            public bool ProgressDirty, Cancelled, NeedsRecovery, StorageShort;
            public string StorageDetail = "";
            public long RetryAtMs;                    // monotonic deadline; 0: none
            public TransferFault LastRunFault;
            public long StartedMs;
            public long Charged;                      // the deficit this pick took from its group; given back when it does not start
        }

        readonly Dictionary<string, Row> _rows = new(StringComparer.Ordinal);
        readonly List<Row> _order = [];                                     // enqueue order (seq)
        readonly Dictionary<string, Group> _groups = new(StringComparer.Ordinal);
        readonly List<Row> _active = [];
        readonly Dictionary<string, ITransferProvider> _providers = new(StringComparer.Ordinal);
        readonly HashSet<string> _authNeeded = new(StringComparer.Ordinal);
        readonly bool[] _slots = new bool[TransferBoard.Slots];
        long _seq, _groupSeq, _boostSeq, _logSeq, _passes;

        // ── environment and policy ───────────────────────────────────────────────────────────────────────────────────

        TransferPolicy _policy = new(PausedAll: false, AllowMetered: false, AllowOnBattery: true, WindowStart: 0, WindowEnd: 0, CapBytesPerSecond: 0);
        TransferEnvironment _env;
        TransferEnvironment? _stagedEnv;
        PlaybackDemand _demand;
        long _urgentSinceMs, _urgentClearedMs = long.MinValue / 2;
        bool _suspended;
        long _admitAfterMs, _wokeAtMs = long.MinValue / 2, _resumeWaitMs = -1, _suspendFlushAtMs;
        long _lastTickMs, _lastBatchMs, _lastClassParkMs = long.MinValue / 2, _sweepAtMs;

        // ── figures, issues, the log ─────────────────────────────────────────────────────────────────────────────────

        readonly LiveFigures[] _frame = new LiveFigures[TransferBoard.Slots + 1];
        int _frameCount;
        Meter _totalMeter;
        long _receivedBase;
        // True at birth: a new engine publishes one frame of its loaded rows' durable figures (a restart's totals), then idles.
        bool _figuresLive = true;
        readonly List<TransferIssue> _issues = [];
        readonly Queue<StoredLogEntry> _recent = new();
        bool _structureDirty = true, _issuesDirty = true;
        TransferTotals _lastTotals;

        // ── the root move (§8.4) ─────────────────────────────────────────────────────────────────────────────────────

        RootMoveJob? _moveJob;
        (RootMoveRecord Record, List<RootMoveFile> Files)? _movePending;
        /// <summary>Unfinished moves found at load whose root was not registered yet (a provider's root that joins later).</summary>
        readonly List<StoredRootMove> _movesAwaitingRoot = [];
        string _moveRefused = "";

        // scratch, reused every pass
        readonly List<Row> _eligible = [];
        readonly List<Group> _rank = [];
        readonly List<HostStatsRow> _hostRows = [];
        readonly List<StoredSource> _validators = [];
        readonly Random _random = new();

        public Engine(TransferOptions options)
        {
            _o = options;
            _book = new DiskBook(options.Roots);
            _thread = new Thread(Loop) { IsBackground = true, Name = "wavee-transfers", Priority = ThreadPriority.BelowNormal };
        }

        volatile object _status = new TransferStatus();
        public TransferStatus Status => (TransferStatus)_status;

        static long NowMs => TransferNet.NowMs;
        static long NowUtcMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // ══ start, stop, crash (caller threads) ══════════════════════════════════════════════════════════════════════

        /// <summary>Caller thread: the lock and the open (plan §9.1 steps 1-2), then the scheduler thread.</summary>
        public void Start()
        {
            try { Directory.CreateDirectory(_o.DbFolder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn(TransferDisk.LogCategory, "the offline folder cannot be made", ex); }
            if (OfflineDb.Current is { } open)
            {
                // Opened already in this process (the inspector's offline manager took the lock with it): share it.
                _db = open;
                _ownsDb = false;
                open.Opened.Wait(5_000);
                _lockHeld = open.Facts.Writable;
            }
            else
            {
                _lock = TransferLock.TryTake(_o.DbFolder);
                _lockHeld = _lock is not null;
                _db = OfflineDb.Open(_o.DbFolder, writable: _lockHeld);
                _ownsDb = true;
            }
            _clients.ConnectTimeoutMs = _o.ConnectTimeoutMs;
            _kit = new TransferRunKit { Options = _o, Pacer = _pacer, Clients = _clients, Shelf = _shelf, Db = _lockHeld ? _db : null };
            try
            {
                PowerSession.Suspending += OnSuspending;
                PowerSession.Resumed += OnResumed;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Log.Warn(TransferDisk.LogCategory, "power subscribe failed", ex); }
            Log.Info(TransferDisk.LogCategory, "use folder=" + _o.DbFolder + " lock=" + (_lockHeld ? "held" : "refused") + " roots=" + _o.Roots.Count
                + (_o.Immediate ? " immediate" : ""));
            _thread.Start();
        }

        static void OnSuspending() => Suspend();
        static void OnResumed() => Resume();

        void Unsubscribe()
        {
            try
            {
                PowerSession.Suspending -= OnSuspending;
                PowerSession.Resumed -= OnResumed;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }

        /// <summary>Caller thread: the shutdown of §9.4 within <paramref name="deadlineMs"/>. True: the thread ended.</summary>
        public bool Stop(int deadlineMs)
        {
            _stopping = true;
            TryAddInbox(new Cmd(CmdKind.Shutdown, default, "", 0, 0, null));
            bool joined = Environment.CurrentManagedThreadId == _thread.ManagedThreadId || !_thread.IsAlive || _thread.Join(Math.Max(0, deadlineMs));
            if (!joined) Log.Warn(TransferDisk.LogCategory, "shutdown: the scheduler did not end within " + deadlineMs + " ms");
            Unsubscribe();
            return joined;
        }

        /// <summary>Any thread: drop the engine with no flush and no batch (the inspector's `do=crash`, `crashcommit`).</summary>
        public void Crash()
        {
            _crashed = true;
            foreach (TransferRun run in _live.Values) run.Stop(BlockReason.Queued, TransferRunStop.Hold);
            if (_ownsDb) _db?.Close(0);
            _lock?.Dispose();
            _lock = null;
            Unsubscribe();
            TryAddInbox(new Cmd(CmdKind.Shutdown, default, "", 0, 0, null));
            if (Environment.CurrentManagedThreadId != _thread.ManagedThreadId && _thread.IsAlive) _thread.Join(1_000);
            Log.Info(TransferDisk.LogCategory, "crash: the engine was dropped without a flush");
        }

        // ══ the loop (§4.1) ══════════════════════════════════════════════════════════════════════════════════════════

        void Loop()
        {
            try
            {
                Load();
                long now = NowMs;
                _admitAfterMs = _o.Immediate ? now : now + AdmitDelayMs;
                _sweepAtMs = _o.Immediate ? long.MaxValue : now + SweepFirstMs;
                while (!_stopping && !_crashed)
                {
                    if (s_inbox.TryTake(out Cmd c, NextWaitMs()))
                    {
                        if (_stopping || _crashed) break;
                        Apply(in c);
                        for (int n = 0; n < 1_024 && !_crashed && s_inbox.TryTake(out c); n++) Apply(in c);
                    }
                    if (_crashed) break;
                    Pass();
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Log.Error(TransferDisk.LogCategory, "the scheduler stopped", ex);
            }
            if (_crashed) { Publish(false); return; }
            Drain();
        }

        void Pass()
        {
            long now = NowMs;
            _passes++;
            Sample(now);
            SettleEnded();
            if (_loaded && !_suspended && now >= _admitAfterMs && ResumeReady(now)) Admit(now);
            else ReasonsOnly(now);
            if (now - _lastTickMs >= TickMs) Tick(now);
            if (_movePending is not null) TryStartMove();
            if (now >= _sweepAtMs && _active.Count == 0) { SweepNow(); _sweepAtMs = now + SweepEveryMs; }
            Publish(true);
            if (now - _lastBatchMs >= BatchMs) FlushBatch(now);
            if (_suspendFlushAtMs != 0 && (_active.Count == 0 || now >= _suspendFlushAtMs))
            {
                _suspendFlushAtMs = 0;
                FlushBatch(now);                                                          // §9.2: the resume points before the machine sleeps
                _db?.Flush(500);
            }
        }

        int NextWaitMs()
        {
            if (_active.Count > 0 || _movePending is not null || _figuresLive) return TickMs;
            return _order.Count > 0 ? IdleWaitMs : EmptyWaitMs;
        }

        /// <summary>§9.2: after a wake, admission waits for Online plus 2 s.</summary>
        bool ResumeReady(long now)
        {
            if (_resumeWaitMs < 0) return true;
            if (!_env.Online) return false;
            if (_ambient.OnlineForMs(now) < ResumeOnlineMs && _stagedEnv is null) return false;
            _resumeWaitMs = -1;
            return true;
        }

        // ══ start: open, recover, load (§9.1) ════════════════════════════════════════════════════════════════════════

        void Load()
        {
            OfflineDb? db = _db;
            if (db is null) return;
            db.Opened.Wait(15_000);
            long nowUtc = NowUtcMs;
            if (_lockHeld && db.Facts.Writable)
            {
                TransferRoot[] roots = [.. _o.Roots];
                db.Write(static (d, tx, s) =>
                {
                    var (roots, now) = ((TransferRoot[], long))s!;
                    int requeued = d.Recover(tx, now);
                    foreach (TransferRoot r in roots) d.EnsureRoot(tx, new StoredRoot(r.Id, r.Path, r.Movable, 0));
                    if (requeued > 0) Log.Info(TransferDisk.LogCategory, "recover: " + requeued + " Active rows back to Queued");
                    return true;
                }, (roots, nowUtc));
            }
            StoredState state;
            try
            {
                Task<StoredState> ask = db.AskAsync(static d => d.LoadAll());
                state = ask.Wait(15_000) ? ask.Result : StoredState.Empty;
            }
            catch (Exception ex) when (ex is AggregateException or InvalidOperationException)
            {
                Log.Warn(TransferDisk.LogCategory, "load failed", ex);
                state = StoredState.Empty;
            }

            long nowMs = NowMs;
            foreach (StoredRoot r in state.Roots)
            {
                if (_book.Root(r.RootId) is not { } account) continue;
                if (!SamePath(account.Path, r.Path))
                {
                    // The database is the truth after a move's swap (the setting key may lag a crash): the live path follows it.
                    _book.SetRootPath(r.RootId, r.Path);
                    string id = r.RootId, path = r.Path;
                    Post(() => ApplyRootPath(id, path));
                }
            }
            foreach (StoredGroup g in state.Groups)
            {
                _groups[g.GroupId] = new Group(g.GroupId, g.ProviderId, g.Label, g.Paused, g.Seq);
                _groupSeq = Math.Max(_groupSeq, g.Seq);
            }
            foreach (StoredTransfer t in state.Transfers)
            {
                string label = _groups.TryGetValue(t.GroupId, out Group? g) ? g.Label : t.GroupId;
                var row = new Row(t, t.ToRequest(label), loaded: true);
                _seq = Math.Max(_seq, t.Seq);
                _boostSeq = Math.Max(_boostSeq, t.Boost);
                if (t.RetryAtUtcMs > nowUtc) row.RetryAtMs = nowMs + (t.RetryAtUtcMs - nowUtc);
                row.Reason = t.BlockReason;
                row.Detail = t.BlockDetail;
                row.LastRunFault = t.LastFault;
                row.HostKey = t.Host;                                                 // the host of its last start, until it is planned again
                if (t.State == TransferState.Committing) row.NeedsRecovery = true;
                if (t.State == TransferState.Done && _book.Root(t.RootId) is { } root) root.StoredBytes += Math.Max(0, t.StoredBytes);
                if (t.State == TransferState.Queued && t.DurableBytes <= 0 && _book.Root(t.RootId) is { } rq)
                {
                    string staged = TransferDisk.StagedPath(rq.Path, new TransferId(t.TransferId));
                    if (File.Exists(staged)) TransferDisk.TryDelete(staged);              // §9.1: nothing recorded, nothing kept
                }
                _rows[t.TransferId] = row;
                _order.Add(row);
            }
            foreach (StoredSource s in state.Sources)
                if (_rows.TryGetValue(s.TransferId, out Row? row)) row.Sources.Add(s);
            foreach (StoredLogEntry e in state.Log)
            {
                Remember(e with { Seq = ++_logSeq });
                if (IsIssue(e.Event)) _issues.Insert(0, e.ToIssue());
            }
            if (_issues.Count > IssuesKept) _issues.RemoveRange(IssuesKept, _issues.Count - IssuesKept);
            foreach (StoredHostStats h in state.Hosts)
                _hosts.Seed(new HostStatsRow(h.Host, h.UpdatedUtcMs, h.RateBps, h.WindowLimit, h.RttMs, h.Requests, h.Faults, h.Throttles, (sbyte)h.RangesOk), nowMs);
            foreach (StoredRootMove m in state.Moves)
            {
                if (m.Finished) continue;
                if (_book.Root(m.RootId) is { } root) ResumeMove(m, root);
                else _movesAwaitingRoot.Add(m);                                           // its root registers later (AddRoot)
            }
            _loaded = true;
            _structureDirty = _issuesDirty = true;
            Log.Info(TransferDisk.LogCategory, string.Create(CultureInfo.InvariantCulture,
                $"load rows={_order.Count} groups={_groups.Count} hosts={_hosts.Count} schema={db.Facts.Schema} status={db.Facts.Status}"));
        }

        static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        }

        // ══ the inbox (§4.1) ═════════════════════════════════════════════════════════════════════════════════════════

        void Apply(in Cmd c)
        {
            switch (c.Kind)
            {
                // ── worker events: the run object is the truth; an event is a wake-up ─────────────────────────────────
                case CmdKind.Durable:
                    if (RowOfRun(c.Id, c.B) is { } rd && c.A >= 0 && c.A != rd.S.DurableBytes)
                    {
                        rd.S = rd.S with { DurableBytes = c.A };
                        rd.ProgressDirty = true;
                    }
                    return;
                case CmdKind.Phase:
                    if (RowOfRun(c.Id, c.B) is not null) _structureDirty = true;
                    return;
                case CmdKind.Validators:
                    if (RowOfRun(c.Id, c.B) is { } rv && c.Ref is StoredSource src) KeepSource(rv, src);
                    return;
                case CmdKind.RunEnded:
                    if (RowOfRun(c.Id, c.B) is { Run: { } run } re && run.Outcome is { } outcome) Settle(re, run, outcome);
                    return;

                // ── the engine's own ─────────────────────────────────────────────────────────────────────────────────
                case CmdKind.Snapshot:
                    if (c.Ref is TaskCompletionSource<byte[]> done) done.TrySetResult(SnapshotBytes());
                    return;
                case CmdKind.Shutdown:
                    return;                                                              // the loop's flags carry it
                case CmdKind.Register:
                    if (c.Ref is ITransferProvider p) OnRegister(p);
                    return;
                case CmdKind.AddRoot:
                    if (c.Ref is TransferRoot root) OnAddRoot(root);
                    return;
                case CmdKind.Environment:
                    _stagedEnv = c.Ref as TransferEnvironment?;
                    _structureDirty = true;
                    return;
                case CmdKind.Volume:
                    _book.Stage(c.A, c.B);
                    _structureDirty = true;
                    return;
                case CmdKind.Suspend:
                    OnSuspend();
                    return;
                case CmdKind.Resume:
                    OnResume();
                    return;
                case CmdKind.Sweep:
                    SweepNow();
                    return;
                case CmdKind.RootSwapped:
                    if (c.Ref is string newPath) _book.SetRootPath(c.Group, newPath);
                    _structureDirty = true;
                    return;
                case CmdKind.MoveEnded:
                    if (c.Ref is RootMoveRecord ended) OnMoveEnded(ended);
                    return;
                case CmdKind.Resize:
                    if (c.Ref is ResizeAsk ask) ask.Done.TrySetResult(ResizeOnThread(ask.Run, ask.Total));
                    return;
                case CmdKind.SetPolicy:
                    ApplyPolicy(c.AsPolicy());
                    return;
            }

            // ── verbs: refused read-only (the lock is another process's) ────────────────────────────────────────────
            if (!_lockHeld)
            {
                Log.Info(TransferDisk.LogCategory, "verb " + c.Kind + " refused: read-only (the lock is held elsewhere)");
                return;
            }
            switch (c.Kind)
            {
                case CmdKind.Enqueue:
                    if (c.Ref is TransferRequest request) OnEnqueue(request);
                    break;
                case CmdKind.EnqueueMany:
                    if (c.Ref is IReadOnlyList<TransferRequest> many) foreach (TransferRequest r in many) OnEnqueue(r);
                    break;
                case CmdKind.PauseAll:
                    ApplyPolicy(_policy with { PausedAll = c.A != 0 });
                    break;
                case CmdKind.PauseGroup:
                    OnPauseGroup(c.Group, c.A != 0);
                    break;
                case CmdKind.Cancel:
                    if (_rows.TryGetValue(c.Id.Value, out Row? rc)) OnCancel(rc);
                    break;
                case CmdKind.CancelGroup:
                    foreach (Row r in RowsOf(c.Group)) OnCancel(r);
                    break;
                case CmdKind.Retry:
                    if (_rows.TryGetValue(c.Id.Value, out Row? rr)) OnRetry(rr);
                    break;
                case CmdKind.RetryGroup:
                    foreach (Row r in RowsOf(c.Group)) OnRetry(r);
                    break;
                case CmdKind.Boost:
                    if (_rows.TryGetValue(c.Id.Value, out Row? rb)) OnBoost(rb, (GateOverride)c.A);
                    break;
                case CmdKind.Forget:
                    if (_rows.TryGetValue(c.Id.Value, out Row? rf)) OnForget(rf);
                    break;
                case CmdKind.MoveRoot:
                    if (c.Ref is string to) OnMoveRoot(c.Group, to, (RootMoveMode)c.A);
                    break;
                case CmdKind.ClearIssues:
                    _issues.Clear();
                    _issuesDirty = true;
                    _db?.Write(static (d, tx, _) => { d.ClearLog(tx); return true; });
                    break;
                case CmdKind.AuthRestored:
                    if (_authNeeded.Remove(c.Group)) _structureDirty = true;
                    break;
            }
        }

        Row? RowOfRun(TransferId id, long runId)
            => id.IsValid && _rows.TryGetValue(id.Value, out Row? r) && r.Run is { } run && run.RunId == runId ? r : null;

        List<Row> RowsOf(string groupId)
        {
            var list = new List<Row>();
            foreach (Row r in _order) if (string.Equals(r.S.GroupId, groupId, StringComparison.Ordinal)) list.Add(r);
            return list;
        }

        // ── verbs ────────────────────────────────────────────────────────────────────────────────────────────────────

        void OnRegister(ITransferProvider provider)
        {
            bool first = !_providers.ContainsKey(provider.Id);
            _providers[provider.Id] = provider;
            _clients.Forget(provider.Id);                                                 // its facts may have changed
            if (first && !provider.Facts.ResumesAfterRestart)
            {
                foreach (Row r in _order)
                    if (r.Loaded && r.S.State is TransferState.Queued && string.Equals(r.S.ProviderId, provider.Id, StringComparison.Ordinal)
                        && _groups.TryGetValue(r.S.GroupId, out Group? g) && !g.Paused)
                        OnPauseGroup(g.Id, true);
            }
            foreach (Row r in _order)
                if (r.NeedsRecovery && r.Run is null && string.Equals(r.S.ProviderId, provider.Id, StringComparison.Ordinal)) StartRecovery(r, provider);
            _structureDirty = true;
            Log.Info(TransferDisk.LogCategory, "provider registered: " + provider.Id);
        }

        void OnAddRoot(TransferRoot root)
        {
            if (_book.Root(root.Id) is null) _book.AddRoot(root);
            _db?.Write(static (d, tx, s) => { var r = (TransferRoot)s!; d.EnsureRoot(tx, new StoredRoot(r.Id, r.Path, r.Movable, 0)); return true; }, root);
            // A move this root had not finished when the process ended was found at load before the root was known: it resumes now.
            for (int i = 0; i < _movesAwaitingRoot.Count; i++)
            {
                if (!string.Equals(_movesAwaitingRoot[i].RootId, root.Id, StringComparison.Ordinal) || _book.Root(root.Id) is not { } account) continue;
                StoredRootMove m = _movesAwaitingRoot[i];
                _movesAwaitingRoot.RemoveAt(i);
                if (_moveJob is null && _movePending is null) ResumeMove(m, account);
                break;
            }
        }

        /// <summary>An unfinished root move found at load, its root registered: park the root and continue from the record's phase and cursor.</summary>
        void ResumeMove(StoredRootMove m, RootAccount root)
        {
            var record = new RootMoveRecord(m.MoveId, m.RootId, m.FromPath, m.ToPath, m.Mode, (RootMovePhase)m.State, m.Cursor,
                (int)Math.Min(int.MaxValue, m.FilesDone), m.BytesDone, m.BytesTotal, m.Error);
            root.Moving = true;
            _movePending = (record, FilesOf(m.RootId));
            _structureDirty = true;
            Log.Info(TransferDisk.LogCategory, "recover: the move of root " + m.RootId + " resumes at " + record.Phase);
        }

        void OnEnqueue(TransferRequest request)
        {
            if (_rows.ContainsKey(request.Id.Value)) return;                              // idempotent by id
            if (_book.Root(request.RootId) is null)
            {
                Log.Warn(TransferDisk.LogCategory, "enqueue " + request.Id + " refused: root '" + request.RootId + "' is not registered");
                return;
            }
            long nowUtc = NowUtcMs;
            string groupLabel = request.GroupLabel.Length > 0 ? request.GroupLabel : request.GroupId;
            if (!_groups.TryGetValue(request.GroupId, out Group? group))
                _groups[request.GroupId] = group = new Group(request.GroupId, request.ProviderId, groupLabel, false, ++_groupSeq);
            StoredTransfer stored = StoredTransfer.From(request, ++_seq, nowUtc);
            var row = new Row(stored, request with { GroupLabel = group.Label }, loaded: false);
            _rows[stored.TransferId] = row;
            _order.Add(row);
            _db?.Write(static (d, tx, s) =>
            {
                var (row, label, seq) = ((StoredTransfer, string, long))s!;
                d.InsertTransfer(tx, row, label, seq);
                return true;
            }, (stored, group.Label, group.Seq));
            _structureDirty = true;
        }

        void OnPauseGroup(string groupId, bool paused)
        {
            if (!_groups.TryGetValue(groupId, out Group? g) || g.Paused == paused) return;
            g.Paused = paused;
            var stored = new StoredGroup(g.Id, g.ProviderId, g.Label, g.Paused, g.Seq);
            _db?.Write(static (d, tx, s) => { d.SaveGroup(tx, (StoredGroup)s!); return true; }, stored);
            _structureDirty = true;
        }

        void OnCancel(Row r)
        {
            if (r.Cancelled) return;
            r.Cancelled = true;
            _db?.Write(static (d, tx, s) => { d.DeleteTransfer(tx, (string)s!); return true; }, r.S.TransferId);
            AppendLog(r, TransferEvent.Cancelled, TransferFault.Cancelled, 0, r.S.DurableBytes, 0, "");
            NotifyEnd(r, new TransferEnd(TransferEndKind.Cancelled, TransferFault.Cancelled, 0, ""));
            if (r.Run is { } run) run.Stop(BlockReason.Queued, TransferRunStop.Discard);   // the worker deletes the staged file
            else
            {
                if (_book.Root(r.S.RootId) is { } root) TransferDisk.TryDelete(TransferDisk.StagedPath(root.Path, r.Request.Id));
                _shelf.Drop(r.Request.Id);
                if (r.S.State == TransferState.Done && _book.Root(r.S.RootId) is { } rs) _book.RemoveStored(rs.Id, r.S.StoredBytes);
                Remove(r);
            }
            _structureDirty = true;
        }

        void OnRetry(Row r)
        {
            if (r.Cancelled || r.Run is not null || r.S.State is TransferState.Done or TransferState.Committing) return;
            r.S = r.S with
            {
                State = TransferState.Queued, AttemptsServer = 0, AttemptsLocal = 0, HashFailures = 0, RetryAtUtcMs = 0, RetryDelayMs = 0,
                LastFault = TransferFault.None, LastStatus = 0, BlockReason = BlockReason.Queued, BlockDetail = "",
            };
            r.RetryAtMs = 0;
            r.LastRunFault = TransferFault.None;
            r.Plan = null;
            SaveRow(r);
            _structureDirty = true;
        }

        void OnBoost(Row r, GateOverride gates)
        {
            if (r.Cancelled) return;
            r.S = r.S with { Boost = ++_boostSeq, Override = r.S.Override | gates };
            r.Request = r.Request with { Override = r.S.Override };
            if (r.Run is null) SaveRow(r);
            else _db?.Write(static (d, tx, s) =>
            {
                var (id, boost, gates) = ((string, long, long))s!;
                d.Bind("UPDATE transfers SET boost=$b, gate_override=$g WHERE transfer_id=$id;", tx)
                    .WithValue("$b", boost).WithValue("$g", gates).WithValue("$id", id).ExecuteNonQuery();
                return true;
            }, (r.S.TransferId, r.S.Boost, (long)r.S.Override));
            _structureDirty = true;
        }

        void OnForget(Row r)
        {
            if (r.S.State != TransferState.Done) { OnCancel(r); return; }
            _book.RemoveStored(r.S.RootId, r.S.StoredBytes);
            _db?.Write(static (d, tx, s) => { d.DeleteTransfer(tx, (string)s!); return true; }, r.S.TransferId);
            Remove(r);
            _structureDirty = true;
        }

        void Remove(Row r)
        {
            _rows.Remove(r.S.TransferId);
            _order.Remove(r);
            string group = r.S.GroupId;
            foreach (Row o in _order) if (string.Equals(o.S.GroupId, group, StringComparison.Ordinal)) return;
            if (_groups.Remove(group))
                _db?.Write(static (d, tx, s) => { d.DeleteGroupIfEmpty(tx, (string)s!); return true; }, group);
        }

        void ApplyPolicy(TransferPolicy policy)
        {
            _policy = policy;
            _pacer.SetCap(policy.CapBytesPerSecond);
            _book.SetQuota(policy.QuotaBytes);
            _structureDirty = true;
        }

        // ── sleep and resume (§9.2) ──────────────────────────────────────────────────────────────────────────────────

        void OnSuspend()
        {
            if (_suspended) return;
            _suspended = true;
            _suspendFlushAtMs = NowMs + DrainMs;                                          // the batch once the runs stopped, or at 1.5 s
            foreach (Row r in _active) r.Run?.Stop(BlockReason.Queued, TransferRunStop.Suspend);
            _structureDirty = true;
            Log.Info(TransferDisk.LogCategory, "suspend: " + _active.Count + " runs stopping");
        }

        void OnResume()
        {
            long now = NowMs;
            _clients.ReplaceAll();
            _hosts.ResetAfterWake(now);
            _ambient.AfterWake();
            _totalMeter.Reset();
            foreach (Row r in _order) r.Meter.Reset();
            _wokeAtMs = now;
            _resumeWaitMs = now;
            _suspended = false;
            _suspendFlushAtMs = 0;
            _structureDirty = true;
            Log.Info(TransferDisk.LogCategory, "resume: windows reset, admission after online + 2 s");
        }

        // ══ the environment (§4.1 SampleEnvironment, §5.5) ═══════════════════════════════════════════════════════════

        void Sample(long now)
        {
            PlaybackDemand demand;
            if (_stagedEnv is { } staged)
            {
                demand = staged.Playback;
                _env = staged;
            }
            else
            {
                try { demand = _o.Playback(); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { demand = PlaybackDemand.Idle; }
                _env = _ambient.Sample(now, demand);
            }
            if (demand == PlaybackDemand.Urgent)
            {
                if (_demand != PlaybackDemand.Urgent) _urgentSinceMs = now;
            }
            else if (_demand == PlaybackDemand.Urgent) _urgentClearedMs = now;
            if (demand != _demand) _structureDirty = true;
            _demand = demand;
            _pacer.Halt(demand == PlaybackDemand.Urgent);                                // reads stop at once (§5.5)
        }

        /// <summary>The environment the gates read: playback stays Urgent for 2 s after it clears (admission resumes then).</summary>
        TransferEnvironment GateEnv(long now)
            => _demand != PlaybackDemand.Urgent && now - _urgentClearedMs < UrgentTailMs ? _env with { Playback = PlaybackDemand.Urgent } : _env;

        // ══ gates (§4.2) ═════════════════════════════════════════════════════════════════════════════════════════════

        BlockReason GateOf(Row r, in TransferEnvironment env, long now, long nowUtc, bool running, out string detail)
        {
            detail = "";
            RootAccount? root = _book.Root(r.S.RootId);
            if (!running && r.StorageShort) RecheckStorage(r);
            bool storage = root is null || _book.Blocks(r.S.RootId) || (!running && r.StorageShort);
            bool paused = _groups.TryGetValue(r.S.GroupId, out Group? g) && g.Paused;
            long retryAt = running || r.RetryAtMs <= now ? 0 : Math.Max(r.S.RetryAtUtcMs, nowUtc + 1);
            var facts = new ItemFacts(r.S.Class, r.S.Override, !_lockHeld, paused, root?.Moving ?? false, storage,
                _authNeeded.Contains(r.S.ProviderId), HostOpen(r, now), retryAt);
            BlockReason reason = TransferRules.Gate(in facts, in env, in _policy, nowUtc);
            switch (reason)
            {
                case BlockReason.Storage:
                    detail = root is null || root.Missing ? "missing" : r.StorageShort ? r.StorageDetail : root.Ledger.Full ? "full" : "floor";
                    break;
                case BlockReason.Offline:
                    detail = _stagedEnv is null ? _ambient.OfflineDetail : "";
                    break;
                case BlockReason.RetryAt:
                    detail = r.S.LastFault.ToString();
                    break;
            }
            return reason;
        }

        bool HostOpen(Row r, long now)
        {
            TransferHost? h = r.Host ?? (r.HostKey.Length > 0 ? _hosts.Find(r.HostKey) : null);
            return h is { Open: true } && now < h.OpenUntilMs;
        }

        void RecheckStorage(Row r)
        {
            long length = r.Plan?.Length ?? r.S.Length;
            long extra = r.Plan?.CommitExtraBytes ?? 0;
            DiskAdmit verdict = _book.Check(r.S.RootId, length, StagedSized(r, length), extra, CountsQuota(r), out long shortBy);
            if (verdict == DiskAdmit.Fits) { r.StorageShort = false; r.StorageDetail = ""; }
            else r.StorageDetail = DiskBook.Detail(verdict, shortBy);
        }

        /// <summary>A pick that did not start gives its group's deficit back (DRR charges what is served, §4.3).</summary>
        void Refund(Row r)
        {
            if (r.Charged != 0 && _groups.TryGetValue(r.S.GroupId, out Group? g)) g.Deficit += r.Charged;
            r.Charged = 0;
        }

        bool StagedSized(Row r, long length)
        {
            if (length < 0 || _book.Root(r.S.RootId) is not { } root) return false;
            try
            {
                var info = new FileInfo(TransferDisk.StagedPath(root.Path, r.Request.Id));
                return info.Exists && info.Length == length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }

        bool CountsQuota(Row r) => !_providers.TryGetValue(r.S.ProviderId, out ITransferProvider? p) || p.Facts.CountsAgainstQuota;

        void SetReason(Row r, BlockReason reason, string detail)
        {
            if (r.Reason == reason && string.Equals(r.Detail, detail, StringComparison.Ordinal)) return;
            r.Reason = reason;
            r.Detail = detail;
            r.ProgressDirty = true;                                                       // the reason is written in the batch
            _structureDirty = true;
        }

        // ══ admission (§4.3, §8.2) ═══════════════════════════════════════════════════════════════════════════════════

        void ReasonsOnly(long now)
        {
            if (!_loaded) return;
            TransferEnvironment env = GateEnv(now);
            long nowUtc = NowUtcMs;
            foreach (Row r in _order)
            {
                if (r.Run is not null || r.Cancelled || r.S.State != TransferState.Queued || r.NeedsRecovery) continue;
                BlockReason reason = _providers.ContainsKey(r.S.ProviderId) ? GateOf(r, in env, now, nowUtc, false, out string detail) : BlockReason.Queued;
                if (reason == BlockReason.None) { reason = BlockReason.Queued; detail = ""; }
                else if (!_providers.ContainsKey(r.S.ProviderId)) detail = "";
                else detail = DetailOrEmpty(r, reason, in env, now, nowUtc);
                SetReason(r, reason, detail);
            }
        }

        string DetailOrEmpty(Row r, BlockReason reason, in TransferEnvironment env, long now, long nowUtc)
        {
            GateOf(r, in env, now, nowUtc, false, out string detail);
            return reason == BlockReason.Queued ? "" : detail;
        }

        void Admit(long now)
        {
            TransferEnvironment env = GateEnv(now);
            long nowUtc = NowUtcMs;
            _eligible.Clear();
            foreach (Row r in _order)
            {
                if (r.Run is not null || r.Cancelled || r.S.State != TransferState.Queued || r.NeedsRecovery) continue;
                if (!_providers.ContainsKey(r.S.ProviderId)) { SetReason(r, BlockReason.Queued, ""); continue; }
                BlockReason reason = GateOf(r, in env, now, nowUtc, false, out string detail);
                if (reason == BlockReason.None) _eligible.Add(r);
                else SetReason(r, reason, detail);
            }
            if (_eligible.Count == 0) return;

            int busy = Busy();
            if (busy >= TransferRules.GlobalLimit) ParkForClass(now);
            PickKey[] keys = ArrayPool<PickKey>.Shared.Rent(_eligible.Count);
            try
            {
                while (_eligible.Count > 0 && Busy() < TransferRules.GlobalLimit)
                {
                    RankGroups();
                    for (int i = 0; i < _eligible.Count; i++)
                    {
                        Row e = _eligible[i];
                        Group g = _groups[e.S.GroupId];
                        keys[i] = new PickKey(e.S.Class, e.S.Boost, _rank.IndexOf(g), e.S.Seq);
                    }
                    int pick = TransferRules.Pick(keys.AsSpan(0, _eligible.Count));
                    if (pick < 0) break;
                    Row row = _eligible[pick];
                    _eligible.RemoveAt(pick);
                    row.Charged = TransferRules.DeficitCharge(row.Plan?.Length ?? row.S.Length);
                    _groups[row.S.GroupId].Deficit -= row.Charged;
                    Launch(row, now);
                }
            }
            finally { ArrayPool<PickKey>.Shared.Return(keys); }
            foreach (Row r in _eligible) SetReason(r, BlockReason.Queued, "");
        }

        int Busy()
        {
            int n = 0;
            foreach (Row r in _active) if (r.Step != Step.Recover) n++;
            return n;
        }

        /// <summary>Deficit round robin (§4.3): the groups with eligible rows by deficit, largest first; when every one is
        /// negative, each is topped up by the quantum.</summary>
        void RankGroups()
        {
            _rank.Clear();
            foreach (Row e in _eligible)
            {
                Group g = _groups[e.S.GroupId];
                if (!_rank.Contains(g)) _rank.Add(g);
            }
            bool allNegative = true;
            foreach (Group g in _rank) if (g.Deficit >= 0) { allNegative = false; break; }
            if (allNegative) foreach (Group g in _rank) g.Deficit += TransferRules.Quantum;
            _rank.Sort(static (a, b) => b.Deficit != a.Deficit ? b.Deficit.CompareTo(a.Deficit) : a.Seq.CompareTo(b.Seq));
        }

        /// <summary>§4.3: a lower class never waits for a higher one's slot. The newest running row of the highest class above
        /// the best waiting one is parked, at most once every 5 s.</summary>
        void ParkForClass(long now)
        {
            if (now - _lastClassParkMs < TransferRules.ParkIntervalMs) return;
            TransferClass best = TransferClass.Repair;
            foreach (Row e in _eligible) if (e.S.Class < best) best = e.S.Class;
            Row? victim = null;
            foreach (Row r in _active)
            {
                if (r.Step != Step.Transfer || r.S.Class <= best || r.Run!.Phase == TransferPhase.Committing) continue;
                if (victim is null || r.S.Class > victim.S.Class || (r.S.Class == victim.S.Class && r.StartedMs > victim.StartedMs)) victim = r;
            }
            if (victim is null) return;
            _lastClassParkMs = now;
            victim.PendingStop = BlockReason.Queued;
            victim.Run!.Stop(BlockReason.Queued, TransferRunStop.Hold);
        }

        void Launch(Row r, long now)
        {
            if (r.Plan is { } plan && PlanFresh(plan, r.PlanAtMs, now)) TryStart(r, plan, now);
            else StartPlan(r);
        }

        static bool PlanFresh(TransferPlan plan, long plannedAtMs, long now)
        {
            if (now - plannedAtMs > PlanLifeMs) return false;
            DateTimeOffset soon = DateTimeOffset.UtcNow.AddSeconds(60);
            foreach (SourceUrl s in plan.Sources) if (s.ExpiresUtc is { } at && at < soon) return false;
            return true;
        }

        TransferRun NewRun(Row r, ITransferProvider provider, TransferPlan? plan, TransferHost? host, VolumeLedger? volume)
        {
            RootAccount root = _book.Root(r.S.RootId)!;
            // §6.1: a movable root is Wavee's folder and says so before the first byte is staged in it (its first move then
            // deletes the old folder instead of keeping it as unknown). A missing root never gets here: Storage gates its rows.
            if (root.Movable && !string.Equals(root.MarkedPath, root.Path, StringComparison.Ordinal) && TransferDisk.EnsureMarker(root.Path))
                root.MarkedPath = root.Path;
            var run = new TransferRun
            {
                RunId = Interlocked.Increment(ref s_runIds),
                Request = r.Request,
                Provider = provider,
                Row = r.S,
                RootPath = root.Path,
                Kit = _kit,
                Plan = plan,
                Sources = r.Sources.ToArray(),
                Host = host,
                Volume = volume,
                Resize = plan is { Kind: TransferPlanKind.ProviderManaged } ? ResizeFromWorker : null,
            };
            _live[run.RunId] = run;
            return run;
        }

        void Attach(Row r, TransferRun run, Step step)
        {
            r.Run = run;
            r.Step = step;
            r.StartedMs = NowMs;
            r.PendingStop = BlockReason.None;
            if (!_active.Contains(r)) _active.Add(r);
            if (r.Slot < 0)
            {
                for (int i = 0; i < _slots.Length; i++) if (!_slots[i]) { _slots[i] = true; r.Slot = i; break; }
            }
            SetReason(r, BlockReason.None, "");
            _structureDirty = true;
        }

        void Detach(Row r)
        {
            if (r.Run is { } run) _live.TryRemove(run.RunId, out _);
            r.Run = null;
            r.RunTask = null;
            r.Step = Step.None;
            _active.Remove(r);
            if (r.Slot >= 0) { _slots[r.Slot] = false; r.Slot = -1; }
            if (r.HostStarted && r.Host is { } h) TransferHosts.Ended(h, NowMs);
            r.HostStarted = false;
            _structureDirty = true;
        }

        void StartPlan(Row r)
        {
            ITransferProvider provider = _providers[r.S.ProviderId];
            TransferRun run = NewRun(r, provider, null, null, null);
            Attach(r, run, Step.Plan);
            r.RunTask = TransferWorker.StartPlan(run);
        }

        void StartRecovery(Row r, ITransferProvider provider)
        {
            if (_book.Root(r.S.RootId) is null) return;
            TransferRun run = NewRun(r, provider, null, null, null);
            Attach(r, run, Step.Recover);
            r.NeedsRecovery = false;
            r.RunTask = TransferWorker.StartRecovery(run);
        }

        /// <summary>Steps 2 and onward with a checked plan: reserve (§8.2), admit the host (§5.1), write the row Active with
        /// its run id at once, start the worker. False: the row waits with the reason set.</summary>
        bool TryStart(Row r, TransferPlan plan, long now)
        {
            ITransferProvider provider = _providers[r.S.ProviderId];
            TransferHost? host = null;
            if (plan.Sources.Count > 0)
            {
                host = _hosts.Get(plan.Sources[0].Url, provider.Facts.MaxConnectionsPerHost, plan.MaxConnectionsPerHost, now);
                r.HostKey = host.Key;
                HostAdmit admit = TransferHosts.Admit(host, now);
                if (admit is not (HostAdmit.Ok or HostAdmit.Probe))
                {
                    SetReason(r, TransferHosts.ReasonOf(admit), admit == HostAdmit.Quiet ? "quiet" : "");
                    Refund(r);
                    return false;
                }
            }
            bool counts = provider.Facts.CountsAgainstQuota;
            DiskAdmit verdict = _book.TryReserve(r.S.RootId, plan.Length, StagedSized(r, plan.Length), plan.CommitExtraBytes, counts,
                ref r.Claim, out long shortBy);
            if (verdict != DiskAdmit.Fits)
            {
                r.StorageShort = true;
                r.StorageDetail = DiskBook.Detail(verdict, shortBy);
                SetReason(r, BlockReason.Storage, r.StorageDetail);
                Refund(r);
                return false;
            }
            r.StorageShort = false;
            r.Host = host;
            if (host is not null) { TransferHosts.Started(host, now); r.HostStarted = true; }
            TransferRun run = NewRun(r, provider, plan, host, r.Claim.Volume);
            r.S = r.S with { State = TransferState.Active, RunId = run.RunKey, BlockReason = BlockReason.None, BlockDetail = "", Host = r.HostKey };
            SaveRow(r);                                                                   // "at once", before the worker can mark
            Attach(r, run, Step.Transfer);
            r.Meter.Reset();
            r.RunTask = TransferWorker.StartRun(run);
            return true;
        }

        // ══ ends (§4.4, §7) ══════════════════════════════════════════════════════════════════════════════════════════

        /// <summary>Runs whose RunEnded event a full inbox dropped: the run object is the truth.</summary>
        void SettleEnded()
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                if (i >= _active.Count) continue;
                Row r = _active[i];
                if (r.Run is { Outcome: { } outcome } run) Settle(r, run, outcome);
            }
        }

        void Settle(Row r, TransferRun run, TransferRunOutcome o)
        {
            long now = NowMs, nowUtc = NowUtcMs;
            Step step = r.Step;
            _receivedBase += o.Received;
            _validators.Clear();
            run.TakeValidators(_validators);
            foreach (StoredSource s in _validators) KeepSource(r, s);
            if (run.TakeSized()) _book.OnSized(ref r.Claim);
            foreach (TransferRunNote note in o.Notes) OnNote(r, note, now);
            if (o.Durable != r.S.DurableBytes && o.Kind != TransferRunEnd.Planned) { r.S = r.S with { DurableBytes = o.Durable }; r.ProgressDirty = true; }
            TransferHost? host = HostOf(r, o.HostKey);
            if (o.Answered && host is not null) TransferHosts.Answered(host, nowUtc);
            BlockReason pending = r.PendingStop;
            Detach(r);

            if (r.Cancelled)
            {
                _book.Release(ref r.Claim);
                if (o.Kind == TransferRunEnd.Committed && o.Completed) { }                // the provider holds it; the row is gone
                Remove(r);
                return;
            }

            switch (o.Kind)
            {
                case TransferRunEnd.Planned:
                    OnPlanned(r, o.Plan!, o.PlanChanged, now);
                    return;
                case TransferRunEnd.PlanChanged:
                    _book.Release(ref r.Claim);
                    OnPlanned(r, o.Plan!, changed: true, now);
                    return;
                case TransferRunEnd.Committed:
                    OnCommitted(r, o, nowUtc);
                    return;
                case TransferRunEnd.Stopped:
                    _book.Release(ref r.Claim);
                    if (o.StopKind is TransferRunStop.Shutdown or TransferRunStop.Suspend)
                    {
                        // §9.2: the row stays Active in the database on purpose; the batch carries its resume point.
                        r.S = r.S with { State = TransferState.Queued };
                        r.ProgressDirty = true;
                        return;
                    }
                    r.S = r.S with { State = TransferState.Queued, RunId = null };
                    SetReason(r, pending != BlockReason.None ? pending : o.StopReason, "");
                    SaveRow(r);
                    return;
                case TransferRunEnd.Requeued:
                    _book.Release(ref r.Claim);
                    r.S = r.S with { State = TransferState.Queued, RunId = null, DurableBytes = 0 };
                    SaveRow(r);
                    AppendLog(r, TransferEvent.Retry, TransferFault.None, 0, 0, o.Ms, o.Detail);
                    return;
                case TransferRunEnd.Superseded:
                    _book.Release(ref r.Claim);
                    r.S = r.S with { State = TransferState.Queued, RunId = null };
                    SaveRow(r);
                    return;
                default:
                    _book.Release(ref r.Claim);
                    OnFaulted(r, o, step, host, now, nowUtc);
                    return;
            }
        }

        TransferHost? HostOf(Row r, string key)
        {
            if (key.Length == 0) return r.Host;
            if (r.Host is { } h && string.Equals(h.Key, key, StringComparison.Ordinal)) return h;
            return _hosts.Find(key);
        }

        void OnNote(Row r, TransferRunNote note, long now)
        {
            if (_hosts.Find(note.Host) is { } h)
            {
                int before = h.Window.Limit;
                TransferHosts.Faulted(h, note.Fault, note.TimedOut, note.Status, 0, now);
                if (h.Window.Limit < before) ParkOverLimit(h);
            }
            AppendLog(r, TransferEvent.Retry, note.Fault, note.Status, note.Offset, 0, note.Detail);
        }

        void KeepSource(Row r, StoredSource s)
        {
            int at = -1;
            for (int i = 0; i < r.Sources.Count; i++) if (r.Sources[i].Ordinal == s.Ordinal) { at = i; break; }
            if (at >= 0) r.Sources[at] = s;
            else r.Sources.Add(s);
            _db?.Write(static (d, tx, o) => { d.SaveSource(tx, (StoredSource)o!); return true; }, s);
        }

        void OnPlanned(Row r, TransferPlan plan, bool changed, long now)
        {
            // The host the plan names: the snapshot shows it from here on, and the row keeps it, so a row recovered after a
            // restart and not planned again (a paused pack row: ResumesAfterRestart = false) still names its host.
            if (plan.Sources.Count > 0) r.HostKey = TransferHttp.HostKey(plan.Sources[0].Url);
            if (changed)
            {
                r.S = r.S with
                {
                    DurableBytes = 0, Length = plan.Length, HashKind = plan.Integrity.Kind, HashHex = plan.Integrity.Hex ?? "",
                    PlanStamp = plan.Stamp, Host = r.HostKey,
                };
                r.Sources.Clear();
                _shelf.Drop(r.Request.Id);
                _db?.Write(static (d, tx, s) => { var t = (StoredTransfer)s!; d.DeleteSources(tx, t.TransferId); d.SaveTransfer(tx, t); return true; }, r.S);
                AppendLog(r, TransferEvent.Retry, TransferFault.PlanChanged, 0, 0, 0, "the plan describes another file");
            }
            else if (r.S.Length != plan.Length || r.S.HashKind != plan.Integrity.Kind || !string.Equals(r.S.PlanStamp, plan.Stamp, StringComparison.Ordinal)
                     || !string.Equals(r.S.Host, r.HostKey, StringComparison.Ordinal))
            {
                r.S = r.S with { Length = plan.Length, HashKind = plan.Integrity.Kind, HashHex = plan.Integrity.Hex ?? "", PlanStamp = plan.Stamp, Host = r.HostKey };
                SaveRow(r);
            }
            r.Plan = plan;
            r.PlanAtMs = now;
            // Start again at once (no attempt): the gates may have closed while the plan was asked.
            BlockReason reason = GateOf(r, GateEnv(now), now, NowUtcMs, false, out string detail);
            if (reason != BlockReason.None) { SetReason(r, reason, detail); Refund(r); return; }
            TryStart(r, plan, now);
        }

        void OnCommitted(Row r, TransferRunOutcome o, long nowUtc)
        {
            bool counts = CountsQuota(r);
            _book.Commit(ref r.Claim, o.Commit.StoredBytes, counts);
            _shelf.Drop(r.Request.Id);
            r.Plan = null;
            string detail = o.Unverified ? "unverified" : o.Weak ? "weak" : o.Detail;
            if (!o.Completed)
            {
                // The provider holds the file but the completion rolled back (the offline manager refused it).
                Fail(r, TransferFault.CommitRejected, 0, "the completion rolled back", nowUtc);
                return;
            }
            AppendLog(r, TransferEvent.Done, TransferFault.None, 0, Math.Max(0, o.Commit.StoredBytes), o.Ms, detail);
            if (_groups.TryGetValue(r.S.GroupId, out Group? g)) g.CommittedThisSession++;
            NotifyEnd(r, new TransferEnd(TransferEndKind.Committed, TransferFault.None, 0, detail));
            if (!counts) { Remove(r); return; }                                           // packs leave no Done row (the worker deleted it)
            r.S = r.S with
            {
                State = TransferState.Done, RunId = null, StoredBytes = o.Commit.StoredBytes, FinalPath = o.Commit.FinalPath,
                DurableBytes = Math.Max(r.S.DurableBytes, r.S.Length), ReservedBytes = 0, AttemptsServer = 0, AttemptsLocal = 0,
                RetryAtUtcMs = 0, RetryDelayMs = 0, BlockReason = BlockReason.None, BlockDetail = "", EndedUtcMs = nowUtc,
            };
            r.Reason = BlockReason.None;
            r.ProgressDirty = false;
            SaveRow(r);
        }

        void OnFaulted(Row r, TransferRunOutcome o, Step step, TransferHost? host, long now, long nowUtc)
        {
            TransferFault fault = o.Fault;
            StoredTransfer s = r.S;
            if (o.Progressed) s = s with { AttemptsServer = 0, AttemptsLocal = 0 };
            bool quiet = now - _wokeAtMs < WakeQuietMs;                                   // §9.2: faults just after a wake do not count
            if (!quiet)
                s = o.Counter switch
                {
                    FaultCounter.Server => s with { AttemptsServer = s.AttemptsServer + 1 },
                    FaultCounter.Local => s with { AttemptsLocal = s.AttemptsLocal + 1 },
                    FaultCounter.Hash => s with { HashFailures = s.HashFailures + 1 },
                    _ => s,
                };
            r.S = s with { LastFault = fault, LastStatus = o.Status, RunId = null, State = TransferState.Queued };
            if (host is not null)
            {
                int before = host.Window.Limit;
                TransferHosts.Faulted(host, fault, o.TimedOut, o.Status, o.RetryAfterSeconds, now);
                if (host.Window.Limit < before) ParkOverLimit(host);
            }

            bool final = o.Final
                || TransferRules.GivesUp(r.S.AttemptsServer, r.S.AttemptsLocal, r.S.HashFailures)
                || (fault == TransferFault.Tls && host is not null && TransferHosts.TlsGivesUp(host, nowUtc))
                || (fault == TransferFault.PlanFailed && r.S.AttemptsLocal >= TransferRules.MaxPlanFailures);
            if (final)
            {
                Fail(r, fault, o.Status, o.Detail, nowUtc);
                r.LastRunFault = fault;
                return;
            }

            int delayMs = 0;
            BlockReason reason = BlockReason.Queued;
            string detail = "";
            switch (fault)
            {
                case TransferFault.DiskFull:
                    if (r.Claim.Volume is { } v) _book.OnDiskFull(v);
                    else if (_book.Root(r.S.RootId) is { } root) _book.OnDiskFull(root.Ledger);
                    reason = BlockReason.Storage; detail = "full";
                    break;
                case TransferFault.VolumeGone:
                    _book.OnVolumeGone(r.S.RootId);
                    reason = BlockReason.Storage; detail = "missing";
                    break;
                case TransferFault.Auth:
                    _authNeeded.Add(r.S.ProviderId);
                    reason = BlockReason.Auth;
                    break;
                case TransferFault.CaptivePortal:
                    reason = BlockReason.CaptivePortal;
                    break;
                case TransferFault.Dns when !_env.Online:
                    reason = BlockReason.Offline;
                    break;
                case TransferFault.Reset or TransferFault.EarlyEnd when r.LastRunFault != fault:
                case TransferFault.PartHashMismatch or TransferFault.HashMismatch or TransferFault.CommitCorrupt:
                case TransferFault.RangeNotSatisfiable or TransferFault.RangeIgnored or TransferFault.ValidatorChanged or TransferFault.PlanChanged:
                case TransferFault.Cancelled:
                    break;                                                                // again at once: no backoff
                default:
                    int inARow = Math.Max(r.S.AttemptsServer, r.S.AttemptsLocal);
                    delayMs = TransferRules.BackoffMs(inARow, o.RetryAfterSeconds, (uint)_random.Next(), TransferRules.BackoffBaseMs(fault));
                    break;
            }
            if (fault is TransferFault.HashMismatch or TransferFault.CommitCorrupt) r.Plan = null;    // ask again: the digest may be news
            if (TransferRules.ReplansOnce(fault)) r.Plan = null;
            if (step == Step.Plan) r.Plan = null;
            if (delayMs > 0)
            {
                r.S = r.S with { RetryAtUtcMs = nowUtc + delayMs, RetryDelayMs = delayMs };
                r.RetryAtMs = now + delayMs;
                reason = BlockReason.RetryAt;
                detail = fault.ToString();
            }
            else
            {
                r.S = r.S with { RetryAtUtcMs = 0, RetryDelayMs = 0 };
                r.RetryAtMs = 0;
            }
            r.LastRunFault = fault;
            SetReason(r, reason, detail);
            r.S = r.S with { BlockReason = reason, BlockDetail = detail };
            SaveRow(r);
            AppendLog(r, TransferEvent.Retry, fault, o.Status, r.S.DurableBytes, delayMs, o.Detail);
        }

        void Fail(Row r, TransferFault fault, int status, string detail, long nowUtc)
        {
            if (_book.Root(r.S.RootId) is { } root) TransferDisk.TryDelete(TransferDisk.StagedPath(root.Path, r.Request.Id));   // §4.4: no staged file
            _shelf.Drop(r.Request.Id);
            r.Plan = null;
            r.RetryAtMs = 0;
            r.S = r.S with
            {
                State = TransferState.Failed, RunId = null, DurableBytes = 0, RetryAtUtcMs = 0, RetryDelayMs = 0, LastFault = fault,
                LastStatus = status, BlockReason = BlockReason.None, BlockDetail = detail, EndedUtcMs = nowUtc,
            };
            r.Reason = BlockReason.None;
            r.Detail = detail;
            r.ProgressDirty = false;
            SaveRow(r);
            AppendLog(r, TransferEvent.Failed, fault, status, 0, 0, detail);
            NotifyEnd(r, new TransferEnd(TransferEndKind.Failed, fault, status, detail));
            _structureDirty = true;
        }

        /// <summary>§5.1: a decrease parks the newest running rows on the host down to its new limit (no attempt counted).</summary>
        void ParkOverLimit(TransferHost h)
        {
            int over = TransferHosts.OverLimit(h);
            while (over-- > 0)
            {
                Row? newest = null;
                foreach (Row r in _active)
                    if (r.Step == Step.Transfer && ReferenceEquals(r.Host, r.HostStarted ? h : null) && r.PendingStop == BlockReason.None
                        && r.Run!.Phase != TransferPhase.Committing && (newest is null || r.StartedMs > newest.StartedMs)) newest = r;
                if (newest is null) return;
                newest.PendingStop = BlockReason.Queued;
                newest.Run!.Stop(BlockReason.Queued, TransferRunStop.Hold);
            }
        }

        // ══ managed runs: the ticket's reservation (§3.4) ════════════════════════════════════════════════════════════

        sealed class ResizeAsk(TransferRun run, long total)
        {
            public readonly TransferRun Run = run;
            public readonly long Total = total;
            public readonly TaskCompletionSource<bool> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        bool ResizeFromWorker(TransferRun run, long total)
        {
            if (Environment.CurrentManagedThreadId == _thread.ManagedThreadId) return ResizeOnThread(run, total);
            var ask = new ResizeAsk(run, total);
            if (!TryAddInbox(new Cmd(CmdKind.Resize, run.Request.Id, "", 0, run.RunId, ask))) return false;
            return ask.Done.Task.Wait(5_000) && ask.Done.Task.Result;
        }

        bool ResizeOnThread(TransferRun run, long total)
        {
            if (RowOfRun(run.Request.Id, run.RunId) is not { } r) return false;
            return _book.Resize(ref r.Claim, total, CountsQuota(r));
        }

        // ══ the tick: running gates, playback, AIMD, meters, the 4 Hz figures (§4.2, §5.1, §5.5, §11) ══════════════════

        void Tick(long now)
        {
            _lastTickMs = now;
            long ticks = Stopwatch.GetTimestamp();
            if (_book.Tick(ticks)) _structureDirty = true;
            foreach (VolumeLedger v in _book.Volumes)
                if (v.TakeToast() && AnyRowOn(v)) Toast(v.Name);

            // closing gates stop running rows within one tick (§4.2); playback parks after 10 s urgent (§5.5)
            TransferEnvironment env = GateEnv(now);
            long nowUtc = NowUtcMs;
            bool parkForPlayback = _demand == PlaybackDemand.Urgent && now - _urgentSinceMs >= UrgentParkMs;
            for (int i = 0; i < _active.Count; i++)
            {
                Row r = _active[i];
                if (r.Run is not { } run || r.Step == Step.Recover || r.PendingStop != BlockReason.None || run.Phase == TransferPhase.Committing) continue;
                if (run.Durable >= 0 && run.Durable != r.S.DurableBytes && r.Step == Step.Transfer) { r.S = r.S with { DurableBytes = run.Durable }; r.ProgressDirty = true; }
                BlockReason reason = GateOf(r, in env, now, nowUtc, true, out _);
                if (reason == BlockReason.Playback && !parkForPlayback) continue;
                if (!TransferRules.StopsRun(reason)) continue;
                r.PendingStop = reason;
                run.Stop(reason, TransferRunStop.Hold);
            }

            // AIMD (§5.1)
            if (_hosts.Tick(now, _demand != PlaybackDemand.Idle))
            {
                _structureDirty = true;
                foreach (Row r in _active) if (r.HostStarted && r.Host is { } h && TransferHosts.OverLimit(h) > 0) ParkOverLimit(h);
            }

            // meters and the frame (§11)
            int n = 0;
            long totalDone = 0, totalLength = 0, remaining = 0, received = _receivedBase;
            double totalRate = 0;
            foreach (Row r in _order)
            {
                if (r.Cancelled || r.S.State is TransferState.Done or TransferState.Failed) continue;
                long length = r.Plan?.Length ?? r.S.Length;
                long done = r.S.DurableBytes;
                if (r.Run is { } run && r.Step == Step.Transfer)
                {
                    done = Math.Max(done, run.Position);
                    received += run.Received;
                    r.Meter.Sample(run.Received, ticks);
                    totalRate += r.Meter.Fast;
                    if (r.Slot >= 0 && n < TransferBoard.Slots)
                        _frame[n++] = new LiveFigures
                        {
                            Slot = r.Slot, Done = done, Total = Math.Max(0, length), Rate = r.Meter.Fast,
                            Eta = TransferRules.EtaSeconds(Math.Max(0, length - done), r.Meter.Slow, r.Meter.Samples),
                        };
                }
                else if (r.Slot >= 0 && n < TransferBoard.Slots)
                    _frame[n++] = new LiveFigures { Slot = r.Slot, Done = done, Total = Math.Max(0, length), Rate = 0, Eta = -1 };
                if (length > 0) { totalLength += length; totalDone += Math.Min(done, length); }
                if (r.Run is not null || r.Reason is BlockReason.None or BlockReason.Queued) remaining += Math.Max(0, length - done);
            }
            _totalMeter.Sample(received, ticks);
            _frame[n++] = new LiveFigures
            {
                Slot = TransferBoard.TotalSlot, Done = totalDone, Total = totalLength, Rate = totalRate,
                Eta = _active.Count > 0 ? TransferRules.EtaSeconds(remaining, _totalMeter.Slow, _totalMeter.Samples) : -1,
            };
            _frameCount = n;
            bool live = _active.Count > 0;
            if (live || _figuresLive) PublishFigures(_frame.AsSpan(0, n));
            _figuresLive = live;
            if (!s_observed.IsEmpty) PostGroupProgress();
        }

        bool AnyRowOn(VolumeLedger v)
        {
            foreach (Row r in _order)
                if (r.S.State is TransferState.Queued or TransferState.Active && _book.Root(r.S.RootId) is { } root && ReferenceEquals(root.Ledger, v)) return true;
            return false;
        }

        static void Toast(string drive)
            => Post(() => Notify.Say(Strings.Downloads.Toast.Storage(drive), InfoBarSeverity.Warning, dedupeKey: "downloads-storage-" + drive));

        void PostGroupProgress()
        {
            foreach (KeyValuePair<string, int> watched in s_observed)
            {
                if (!_groups.TryGetValue(watched.Key, out Group? g)) continue;
                long done = 0, total = 0;
                double rate = 0, slow = 0;
                int samples = int.MaxValue, items = 0, itemsDone = g.CommittedThisSession;
                string active = "";
                TransferPhase phase = TransferPhase.Waiting;
                BlockReason blocked = BlockReason.None;
                foreach (Row r in _order)
                {
                    if (!string.Equals(r.S.GroupId, g.Id, StringComparison.Ordinal) || r.Cancelled) continue;
                    items++;
                    if (r.S.State == TransferState.Done) { itemsDone++; continue; }
                    long length = Math.Max(0, r.Plan?.Length ?? r.S.Length);
                    long d = r.Run is { } run && r.Step == Step.Transfer ? Math.Max(r.S.DurableBytes, run.Position) : r.S.DurableBytes;
                    total += length; done += Math.Min(d, length);
                    if (r.Run is { } live && r.Step == Step.Transfer)
                    {
                        rate += r.Meter.Fast; slow += r.Meter.Slow; samples = Math.Min(samples, r.Meter.Samples);
                        if (active.Length == 0) { active = r.S.Label; phase = live.Phase; }
                    }
                    else if (blocked == BlockReason.None && r.Reason is not (BlockReason.None or BlockReason.Queued)) blocked = r.Reason;
                }
                items += g.CommittedThisSession;
                var progress = new TransferGroupProgress(done, total, rate,
                    active.Length > 0 ? TransferRules.EtaSeconds(total - done, slow, samples == int.MaxValue ? 0 : samples) : -1,
                    itemsDone, items, active, phase, active.Length > 0 ? BlockReason.None : blocked);
                string id = g.Id;
                Post(() => NotifyProgress(id, in progress));
            }
        }

        void NotifyEnd(Row r, TransferEnd end)
        {
            if (!s_observed.ContainsKey(r.S.GroupId)) return;
            TransferRequest request = r.Request;
            Post(() => NotifyEnded(request, in end));
        }

        // ══ the board (§11.2): structure on events ═══════════════════════════════════════════════════════════════════

        void Publish(bool publishStatus)
        {
            if (publishStatus) PublishStatus();
            if (!_loaded) return;
            TransferTotals totals = Totals();
            if (!_structureDirty && !_issuesDirty && totals == _lastTotals) return;
            _lastTotals = totals;
            var rows = new List<TransferRowFacts>(_order.Count);
            foreach (Row r in _order)
            {
                if (r.Cancelled || r.S.State == TransferState.Done) continue;
                rows.Add(FactsOf(r));
            }
            rows.Sort((a, b) =>
            {
                long ga = _groups.TryGetValue(a.GroupId, out Group? x) ? x.Seq : 0, gb = _groups.TryGetValue(b.GroupId, out Group? y) ? y.Seq : 0;
                return ga != gb ? ga.CompareTo(gb) : a.Seq.CompareTo(b.Seq);
            });
            IReadOnlyList<TransferIssue>? issues = _issuesDirty ? _issues.ToArray() : null;
            _structureDirty = _issuesDirty = false;
            PublishStructure(rows.ToArray(), totals, issues);
        }

        TransferRowFacts FactsOf(Row r)
        {
            byte state = r.Run is { } run
                ? r.Step == Step.Recover || run.Phase == TransferPhase.Committing ? TransferState.Committing : TransferState.Active
                : r.S.State;
            bool paused = _groups.TryGetValue(r.S.GroupId, out Group? g) && g.Paused;
            BlockReason reason = r.Run is not null || r.S.State is TransferState.Failed or TransferState.Done ? BlockReason.None : r.Reason;
            string detail = r.S.State == TransferState.Failed ? r.S.BlockDetail : reason == BlockReason.None ? "" : r.Detail;
            return new TransferRowFacts(r.S.TransferId, r.S.ProviderId, r.S.GroupId, g?.Label ?? r.S.GroupId, r.S.Label,
                r.Plan?.Length ?? r.S.Length, r.S.DurableBytes, state, reason, detail, r.S.LastFault, r.S.LastStatus,
                reason == BlockReason.RetryAt ? r.S.RetryAtUtcMs : 0, r.S.Override, paused, r.Slot, r.S.Seq);
        }

        TransferTotals Totals()
        {
            int running = 0, queued = 0, failed = 0;
            long totalBytes = 0, queuedBytes = 0;
            string auth = "";
            VolumeLedger? volume = null;
            foreach (Row r in _order)
            {
                if (r.Cancelled || r.S.State == TransferState.Done) continue;
                if (r.Run is not null) running++;
                else if (r.S.State == TransferState.Failed) failed++;
                else queued++;
                long length = Math.Max(0, r.Plan?.Length ?? r.S.Length);
                totalBytes += length;
                RootAccount? root = _book.Root(r.S.RootId);
                volume ??= root?.Ledger;
                if (r.Run is null && r.S.State == TransferState.Queued && r.Reason is BlockReason.None or BlockReason.Queued or BlockReason.Storage
                    && root is not null && ReferenceEquals(root.Ledger, volume))
                    queuedBytes += Math.Max(0, length - r.S.DurableBytes);
                if (r.Reason == BlockReason.Auth && auth.Length == 0) auth = r.S.ProviderId;
            }
            if (volume is null) foreach (RootAccount root in _book.Roots) { volume = root.Ledger; break; }
            return new TransferTotals(running, queued, failed, totalBytes, volume?.Name ?? "", volume?.Free ?? 0,
                volume is null ? 0 : DiskBook.ProjectShortBy(volume, queuedBytes), _policy.PausedAll, !_lockHeld, auth, _policy.WindowStart);
        }

        void PublishStatus()
        {
            int pending = 0, active = _active.Count, queued = 0, blocked = 0, failed = 0, done = 0;
            foreach (Row r in _order)
            {
                if (r.Cancelled) continue;
                switch (r.S.State)
                {
                    case TransferState.Done: done++; continue;
                    case TransferState.Failed when r.Run is null: failed++; continue;
                }
                pending++;
                if (r.Run is not null) continue;
                queued++;
                if (r.Reason is not (BlockReason.None or BlockReason.Queued)) blocked++;
            }
            _status = new TransferStatus(true, _loaded, _lockHeld, pending, active, queued, blocked, failed, done, _passes);
        }

        // ══ persistence: "at once" writes and the 2 s batch (§10) ════════════════════════════════════════════════════

        void SaveRow(Row r)
        {
            StoredTransfer row = r.S with { BlockReason = r.Reason, BlockDetail = r.S.State == TransferState.Failed ? r.S.BlockDetail : r.Detail };
            if (r.Run is { Phase: TransferPhase.Committing }) row = row with { State = TransferState.Committing };   // the worker wrote it
            r.ProgressDirty = false;
            _db?.Write(static (d, tx, s) => { d.SaveTransfer(tx, (StoredTransfer)s!); return true; }, row);
        }

        readonly record struct ProgressEntry(string Id, long Durable, BlockReason Reason, string Detail);
        sealed record Batch(ProgressEntry[] Progress, HostStatsRow[] Hosts);

        void FlushBatch(long now)
        {
            _lastBatchMs = now;
            List<ProgressEntry>? progress = null;
            foreach (Row r in _order)
            {
                if (!r.ProgressDirty || r.Cancelled) continue;
                if (r.Run is { Phase: TransferPhase.Committing } || r.Step == Step.Recover) continue;
                r.ProgressDirty = false;
                (progress ??= []).Add(new ProgressEntry(r.S.TransferId, r.S.DurableBytes, r.Reason, r.Detail));
            }
            _hostRows.Clear();
            _hosts.TakeDirty(_hostRows, NowUtcMs);
            if (progress is null && _hostRows.Count == 0) return;
            var batch = new Batch(progress?.ToArray() ?? [], [.. _hostRows]);
            _db?.Write(static (d, tx, s) =>
            {
                var b = (Batch)s!;
                foreach (ProgressEntry p in b.Progress) d.SaveProgress(tx, p.Id, p.Durable, p.Reason, p.Detail);
                foreach (HostStatsRow h in b.Hosts)
                    d.SaveHostStats(tx, new StoredHostStats(h.Host, h.UpdatedUtcMs, h.RateBps, h.WindowLimit, h.RttMs, h.Requests, h.Faults, h.Throttles, h.RangesOk));
                return true;
            }, batch);
        }

        static bool IsIssue(byte e) => e is TransferEvent.Retry or TransferEvent.Failed or TransferEvent.Blocked;

        void AppendLog(Row r, byte e, TransferFault fault, int status, long bytes, long ms, string detail)
        {
            var entry = new StoredLogEntry(0, NowUtcMs, r.S.TransferId, r.S.ProviderId, r.S.Label, r.HostKey, e, fault, status, r.Reason,
                bytes, ms, detail);
            _db?.Write(static (d, tx, s) => { d.AppendLog(tx, (StoredLogEntry)s!); return true; }, entry);
            Remember(entry with { Seq = ++_logSeq });
            if (IsIssue(e))
            {
                _issues.Insert(0, entry.ToIssue());
                if (_issues.Count > IssuesKept) _issues.RemoveAt(_issues.Count - 1);
                _issuesDirty = true;
            }
            Log.Info(TransferDisk.LogCategory, "transfers.log " + EventWord(e) + " " + r.S.TransferId + (fault != TransferFault.None ? " " + fault : "")
                + (status > 0 ? " " + status.ToString(CultureInfo.InvariantCulture) : "") + " bytes=" + bytes.ToString(CultureInfo.InvariantCulture)
                + (detail.Length > 0 ? " (" + detail + ")" : ""));
        }

        void Remember(in StoredLogEntry e)
        {
            _recent.Enqueue(e);
            while (_recent.Count > RecentKept) _recent.Dequeue();
        }

        // ══ shutdown (§9.4) ══════════════════════════════════════════════════════════════════════════════════════════

        void Drain()
        {
            long start = NowMs;
            foreach (Row r in _active) r.Run?.Stop(BlockReason.Queued, TransferRunStop.Shutdown);
            while (_active.Count > 0 && NowMs - start < DrainMs)
            {
                if (s_inbox.TryTake(out Cmd c, 25) && c.Kind is CmdKind.Durable or CmdKind.RunEnded or CmdKind.Phase or CmdKind.Validators or CmdKind.Snapshot)
                    Apply(in c);
                SettleEnded();
            }
            int abandoned = _active.Count;
            foreach (Row r in _active) if (r.Run is { } run && run.Durable > r.S.DurableBytes) { r.S = r.S with { DurableBytes = run.Durable }; r.ProgressDirty = true; }
            FlushBatch(NowMs);
            int left = (int)Math.Max(100, 2_000 - (NowMs - start));
            if (_ownsDb) _db?.Close(left);
            else _db?.Flush(left);
            _lock?.Dispose();
            _lock = null;
            _clients.Dispose();
            _shelf.Clear();
            _status = new TransferStatus();
            Log.Info(TransferDisk.LogCategory, string.Create(CultureInfo.InvariantCulture,
                $"shutdown in {NowMs - start} ms; {abandoned} runs abandoned (recovery restarts them)"));
        }

        // ══ the orphan sweep (§8.5) ══════════════════════════════════════════════════════════════════════════════════

        void SweepNow()
        {
            var live = new HashSet<string>(StringComparer.Ordinal);
            foreach (Row r in _order)
                if (r.S.State is TransferState.Queued or TransferState.Active or TransferState.Committing) live.Add(TransferDisk.Id32(r.Request.Id));
            _book.Sweep(live, DateTime.UtcNow);
        }

        // ══ the root move (§8.4) and its sink ════════════════════════════════════════════════════════════════════════

        List<RootMoveFile> FilesOf(string rootId)
        {
            var files = new List<RootMoveFile>();
            foreach (Row r in _order)
                if (r.S.State == TransferState.Done && string.Equals(r.S.RootId, rootId, StringComparison.Ordinal))
                    files.Add(new RootMoveFile(r.Request.Id, r.S.FinalPath, new Integrity(r.S.HashKind, r.S.HashHex)));
            return files;
        }

        void OnMoveRoot(string rootId, string to, RootMoveMode mode)
        {
            if (_moveJob is not null || _movePending is not null) { Refuse("a move is already running"); return; }
            if (_book.Root(rootId) is not { Movable: true } root) { Refuse("root '" + rootId + "' cannot move"); return; }
            List<RootMoveFile> files = FilesOf(rootId);
            RootMovePrepare verdict = RootMoveJob.Prepare(_book, root, to, mode, files, out RootMoveRecord? record, out long shortBy);
            if (verdict != RootMovePrepare.Ready || record is null)
            {
                Refuse(verdict + (shortBy > 0 ? " short by " + shortBy.ToString(CultureInfo.InvariantCulture) : ""));
                return;
            }
            _moveRefused = "";
            root.Moving = true;                                                           // Park: gate Moving on every row of the root
            _movePending = (record, files);
            _structureDirty = true;

            void Refuse(string why)
            {
                _moveRefused = why;
                Log.Warn(TransferDisk.LogCategory, "move root=" + rootId + " refused: " + why);
            }
        }

        /// <summary>Park done: no run on the root. Partial rows restart from 0 (their staged files go with the old folder),
        /// the root_moves row is written, the job starts.</summary>
        void TryStartMove()
        {
            if (_movePending is not { } pending || _db is not { } db) return;
            RootMoveRecord record = pending.Record;
            foreach (Row r in _active) if (string.Equals(r.S.RootId, record.RootId, StringComparison.Ordinal)) return;
            _movePending = null;
            if (record.MoveId == 0)
            {
                foreach (Row r in _order)
                {
                    if (!string.Equals(r.S.RootId, record.RootId, StringComparison.Ordinal) || r.S.State != TransferState.Queued || r.S.DurableBytes == 0) continue;
                    r.S = r.S with { DurableBytes = 0 };
                    _shelf.Drop(r.Request.Id);
                    SaveRow(r);
                }
                long moveId = 0;
                var stored = new StoredRootMove(0, record.RootId, record.FromPath, record.ToPath, record.Mode, (byte)record.Phase, record.Cursor,
                    record.FilesDone, record.BytesDone, record.BytesTotal, record.Error);
                Task<bool> insert = db.WriteAsync((d, tx) => { moveId = d.InsertRootMove(tx, stored); return true; });
                if (!insert.Wait(5_000) || !insert.Result)
                {
                    if (_book.Root(record.RootId) is { } root) root.Moving = false;
                    _moveRefused = "the database did not take the move";
                    _structureDirty = true;
                    return;
                }
                record = record with { MoveId = moveId };
            }
            var job = new RootMoveJob(record, pending.Files, this);
            _moveJob = job;
            Log.Info(TransferDisk.LogCategory, "move root=" + record.RootId + " to " + record.ToPath + " (" + record.Mode + ") starts at " + record.Phase);
            Task.Run(() => job.RunAsync(CancellationToken.None)).ContinueWith(static (t, s) =>
            {
                var j = (RootMoveJob)s!;
                RootMoveRecord final = t.Status == TaskStatus.RanToCompletion ? t.Result : j.Record;
                TryAddInbox(new Cmd(CmdKind.MoveEnded, default, final.RootId, 0, 0, final));
            }, job, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        void OnMoveEnded(RootMoveRecord record)
        {
            _moveJob = null;
            if (_book.Root(record.RootId) is { } root) root.Moving = false;
            if (record.Phase == RootMovePhase.Done && record.Mode != RootMoveMode.Move)
            {
                // Start empty: the Done rows of the old folder are forgotten (deleted with it, or left there unowned).
                foreach (Row r in RowsOf(record.RootId)) { }
                var forget = new List<Row>();
                foreach (Row r in _order)
                    if (r.S.State == TransferState.Done && string.Equals(r.S.RootId, record.RootId, StringComparison.Ordinal)) forget.Add(r);
                foreach (Row r in forget) OnForget(r);
            }
            Log.Info(TransferDisk.LogCategory, string.Create(CultureInfo.InvariantCulture,
                $"move root={record.RootId} ended {record.Phase} files={record.FilesDone} bytes={record.BytesDone} {record.Error}"));
            _moveRefused = record.Phase is RootMovePhase.Failed or RootMovePhase.Cancelled ? record.Phase + ": " + record.Error : "";
            _structureDirty = true;
        }

        static StoredRootMove Stored(RootMoveRecord r) => new(r.MoveId, r.RootId, r.FromPath, r.ToPath, r.Mode, (byte)r.Phase, r.Cursor,
            r.FilesDone, r.BytesDone, r.BytesTotal, r.Error);

        void IRootMoveSink.Checkpoint(RootMoveRecord record)
            => _db?.Write(static (d, tx, s) => { d.SaveRootMove(tx, (StoredRootMove)s!); return true; }, Stored(record));

        async ValueTask<bool> IRootMoveSink.SwapAsync(RootMoveRecord record, CancellationToken ct)
        {
            if (_db is not { } db) return false;
            RootAccount? root = _book.Root(record.RootId);
            var storedRoot = new StoredRoot(record.RootId, record.ToPath, true, root?.QuotaBytes ?? 0);
            StoredRootMove move = Stored(record);
            bool ok = await db.WriteAsync((d, tx) => { d.SaveRoot(tx, storedRoot); d.SaveRootMove(tx, move); return true; }).ConfigureAwait(false);
            if (!ok) return false;
            TryAddInbox(new Cmd(CmdKind.RootSwapped, default, record.RootId, 0, 0, record.ToPath));
            string id = record.RootId, path = record.ToPath;
            Post(() => ApplyRootPath(id, path));                                          // the setting key, after the swap
            return true;
        }

        void IRootMoveSink.Ended(RootMoveRecord record)
            => _db?.Write(static (d, tx, s) => { d.SaveRootMove(tx, (StoredRootMove)s!); return true; }, Stored(record));

        // ══ the snapshot (§13.3) ═════════════════════════════════════════════════════════════════════════════════════

        const int SnapshotRows = 200;

        byte[] SnapshotBytes()
        {
            var buffer = new ArrayBufferWriter<byte>(16 * 1024);
            using (var w = new Utf8JsonWriter(buffer))
            {
                w.WriteStartObject();
                WriteSnapshot(w);
                w.WriteEndObject();
            }
            return buffer.WrittenSpan.ToArray();
        }

        void WriteSnapshot(Utf8JsonWriter w)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            long now = NowMs, nowUtc = NowUtcMs;
            OfflineDbFacts? facts = _db?.Facts;
            w.WriteString("at", DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", inv));
            w.WriteNumber("schema", facts?.Schema ?? 0);
            w.WriteString("lock", _lockHeld ? "held" : "refused");
            w.WriteBoolean("engine", true);
            w.WriteBoolean("loaded", _loaded);
            w.WriteBoolean("suspended", _suspended);
            w.WriteStartObject("db");
            if (facts is not null)
            {
                w.WriteString("status", facts.Status.ToString());
                w.WriteNumber("schema", facts.Schema);
                w.WriteNumber("knownSchema", facts.KnownSchema);
                w.WriteString("journalMode", facts.JournalMode);
                w.WriteString("synchronous", facts.SynchronousName);
                w.WriteBoolean("foreignKeys", facts.ForeignKeys);
                w.WriteNumber("busyTimeoutMs", facts.BusyTimeoutMs);
                w.WriteString("detail", facts.Detail);
                OfflineDbCounters counters = _db!.Counters;
                w.WriteNumber("jobs", counters.Jobs);
                w.WriteNumber("dropped", counters.Dropped);
                w.WriteNumber("refused", counters.Refused);
                w.WriteNumber("faults", counters.Faults);
            }
            w.WriteEndObject();

            TransferEnvironment env = _env;
            w.WriteStartObject("env");
            w.WriteBoolean("online", env.Online);
            w.WriteBoolean("portal", env.Portal);
            w.WriteBoolean("metered", env.Metered);
            w.WriteBoolean("onBattery", env.OnBattery);
            w.WriteBoolean("saver", env.BatterySaver);
            w.WriteString("playback", env.Playback.ToString());
            w.WriteNumber("minute", env.LocalMinute);
            w.WriteBoolean("staged", _stagedEnv is not null);
            w.WriteBoolean("forced", _stagedEnv is null && _ambient.Forced);
            w.WriteEndObject();

            w.WriteStartObject("policy");
            w.WriteBoolean("pausedAll", _policy.PausedAll);
            w.WriteBoolean("allowMetered", _policy.AllowMetered);
            w.WriteBoolean("allowOnBattery", _policy.AllowOnBattery);
            w.WriteStartArray("window");
            w.WriteNumberValue(_policy.WindowStart);
            w.WriteNumberValue(_policy.WindowEnd);
            w.WriteEndArray();
            w.WriteNumber("capBps", _policy.CapBytesPerSecond);
            w.WriteNumber("quota", _policy.QuotaBytes);
            w.WriteEndObject();

            TransferTotals totals = Totals();
            long doneBytes = 0;
            bool moving = _active.Count > 0;
            if (moving) foreach (LiveFigures f in _frame) if (f.Slot == TransferBoard.TotalSlot) { doneBytes = f.Done; break; }
            w.WriteStartObject("totals");
            w.WriteNumber("running", totals.Running);
            w.WriteNumber("queued", totals.Queued);
            w.WriteNumber("failed", totals.Failed);
            w.WriteNumber("bps", moving ? (long)_totalMeter.Fast : 0);
            w.WriteNumber("etaS", moving ? TransferRules.EtaSeconds(Math.Max(0, totals.TotalBytes - doneBytes), _totalMeter.Slow, _totalMeter.Samples) : -1);
            w.WriteNumber("doneBytes", doneBytes);
            w.WriteNumber("totalBytes", totals.TotalBytes);
            w.WriteNumber("receivedBytes", _receivedBase + SumReceived());
            w.WriteString("volume", totals.Volume);
            w.WriteNumber("freeBytes", totals.FreeBytes);
            w.WriteNumber("shortBy", totals.ShortBy);
            w.WriteEndObject();

            Span<int> reasons = stackalloc int[TransferRules.ReasonCount];
            int done = 0;
            foreach (Row r in _order)
            {
                if (r.Cancelled) continue;
                if (r.S.State == TransferState.Done) { done++; continue; }
                if (r.Run is null && r.S.State == TransferState.Queued && (int)r.Reason < reasons.Length) reasons[(int)r.Reason]++;
            }
            w.WriteStartObject("reasons");
            for (int i = 0; i < reasons.Length; i++) if (reasons[i] > 0) w.WriteNumber(((BlockReason)i).ToString(), reasons[i]);
            w.WriteEndObject();

            var hosts = new List<HostSnapshot>();
            _hosts.Snapshot(hosts, now);
            w.WriteStartArray("hosts");
            foreach (HostSnapshot h in hosts)
            {
                w.WriteStartObject();
                w.WriteString("host", h.Host);
                w.WriteNumber("limit", h.Limit);
                w.WriteNumber("cap", h.Cap);
                w.WriteBoolean("probing", h.Probing);
                w.WriteNumber("bestBps", h.BestBps);
                w.WriteNumber("rttMs", h.RttMs);
                w.WriteNumber("rttBaseMs", h.RttBaseMs);
                w.WriteNumber("holdMs", h.HoldMs);
                w.WriteString("circuit", h.Circuit);
                w.WriteNumber("requests", h.Requests);
                w.WriteNumber("faults", h.Faults);
                w.WriteNumber("throttles", h.Throttles);
                w.WriteNumber("running", h.Running);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("figures");                                                 // the last 4 Hz frame (slot -1: the totals)
            for (int i = 0; i < _frameCount; i++)
            {
                LiveFigures f = _frame[i];
                w.WriteStartObject();
                w.WriteNumber("slot", f.Slot);
                w.WriteNumber("done", f.Done);
                w.WriteNumber("total", f.Total);
                w.WriteNumber("bps", (long)f.Rate);
                w.WriteNumber("etaS", f.Eta);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            _book.WriteSnapshot(w);                                                       // "volumes" and "sweep"

            w.WriteStartArray("roots");
            foreach (RootAccount root in _book.Roots)
            {
                w.WriteStartObject();
                w.WriteString("id", root.Id);
                w.WriteString("path", root.Path);
                w.WriteBoolean("movable", root.Movable);
                w.WriteBoolean("moving", root.Moving);
                w.WriteBoolean("missing", root.Missing);
                w.WriteNumber("stored", root.StoredBytes);
                w.WriteNumber("quotaReserved", root.QuotaReserved);
                w.WriteNumber("staging", StagingCount(root.Path));
                w.WriteBoolean("marker", TransferDisk.HasMarker(root.Path));
                w.WriteEndObject();
            }
            w.WriteEndArray();

            int total = 0;
            foreach (Row r in _order) if (!r.Cancelled && r.S.State != TransferState.Done) total++;
            w.WriteNumber("rowsTotal", total);
            w.WriteNumber("doneTotal", done);
            w.WriteStartArray("rows");
            int written = 0;
            foreach (Row r in _order)
            {
                if (r.Cancelled || r.S.State == TransferState.Done) continue;
                if (written++ >= SnapshotRows) break;
                TransferRowFacts f = FactsOf(r);
                w.WriteStartObject();
                w.WriteString("id", r.S.TransferId);
                w.WriteString("provider", r.S.ProviderId);
                w.WriteString("group", r.S.GroupId);
                w.WriteString("class", r.S.Class.ToString());
                w.WriteString("state", StateWord(f.State));
                w.WriteString("step", r.Step.ToString());
                w.WriteString("reason", f.Reason.ToString());
                if (f.ReasonDetail.Length > 0) w.WriteString("reasonDetail", f.ReasonDetail);
                w.WriteNumber("length", f.Length);
                w.WriteNumber("durable", r.S.DurableBytes);
                w.WriteNumber("position", r.Run is { } run ? run.Position : r.S.DurableBytes);
                w.WriteNumber("received", r.Run?.Received ?? 0);
                w.WriteNumber("bps", r.Run is not null ? (long)r.Meter.Fast : 0);
                w.WriteNumber("attemptsServer", r.S.AttemptsServer);
                w.WriteNumber("attemptsLocal", r.S.AttemptsLocal);
                w.WriteNumber("hashFailures", r.S.HashFailures);
                w.WriteNumber("retryInMs", r.RetryAtMs > now ? r.RetryAtMs - now : 0);
                w.WriteString("lastFault", r.S.LastFault.ToString());
                w.WriteNumber("lastStatus", r.S.LastStatus);
                w.WriteString("override", r.S.Override.ToString());
                w.WriteNumber("boost", r.S.Boost);
                w.WriteString("host", r.HostKey);
                w.WriteNumber("liveSlot", r.Slot);
                w.WriteBoolean("staged", _book.Root(r.S.RootId) is { } root && File.Exists(TransferDisk.StagedPath(root.Path, r.Request.Id)));
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("log");
            foreach (StoredLogEntry e in _recent)
            {
                w.WriteStartObject();
                w.WriteNumber("seq", e.Seq);
                w.WriteString("at", DateTimeOffset.FromUnixTimeMilliseconds(e.AtUtcMs).ToString("yyyy-MM-ddTHH:mm:ssZ", inv));
                w.WriteString("id", e.TransferId);
                w.WriteString("event", EventWord(e.Event));
                w.WriteString("fault", e.Fault.ToString());
                w.WriteNumber("status", e.Status);
                w.WriteNumber("bytes", e.Bytes);
                w.WriteNumber("ms", e.Ms);
                w.WriteString("detail", e.Detail);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            if (_moveJob?.Record is { } move)
            {
                w.WriteStartObject("move");
                w.WriteNumber("id", move.MoveId);
                w.WriteString("root", move.RootId);
                w.WriteString("from", move.FromPath);
                w.WriteString("to", move.ToPath);
                w.WriteString("mode", move.Mode.ToString());
                w.WriteString("phase", move.Phase.ToString());
                w.WriteNumber("files", move.FilesDone);
                w.WriteNumber("bytes", move.BytesDone);
                w.WriteNumber("bytesTotal", move.BytesTotal);
                w.WriteEndObject();
            }
            else if (_movePending is { } pending) w.WriteString("move", "parking " + pending.Record.RootId);
            else w.WriteNull("move");
            if (_moveRefused.Length > 0) w.WriteString("moveError", _moveRefused);
            _ = nowUtc;
        }

        long SumReceived()
        {
            long n = 0;
            foreach (Row r in _active) if (r.Run is { } run) n += run.Received;
            return n;
        }

        static int StagingCount(string rootPath)
        {
            try
            {
                string dir = TransferDisk.StagingDir(rootPath);
                return Directory.Exists(dir) ? Directory.GetFiles(dir).Length : 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return -1; }
        }

        static string StateWord(byte state) => state switch
        {
            TransferState.Queued => "Queued",
            TransferState.Active => "Active",
            TransferState.Committing => "Committing",
            TransferState.Done => "Done",
            TransferState.Failed => "Failed",
            _ => state.ToString(CultureInfo.InvariantCulture),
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
            _ => e.ToString(CultureInfo.InvariantCulture),
        };
    }
}
