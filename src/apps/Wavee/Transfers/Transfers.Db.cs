// ── Transfers/Transfers.Db.cs ────────────────────────────────────────────────────────────────────────────────────────
// OfflineDb, OfflineDbStatus, OfflineDbFacts, OfflineDbCounters, StoredTransfer, StoredSource, StoredGroup, StoredRoot,
// StoredLogEntry, StoredHostStats, StoredRootMove, StoredState
//
// Role: PERSISTENCE (plan offline-transfer-engine-implementation.md §10, D4, D10, §9.1 step 2-3, §9.4)
//
//   any thread         Post / Write / AskAsync / WriteAsync put ONE job into a bounded queue (TryAdd, never Add): a full
//                      queue refuses, it never blocks. AddMigration registers a schema step (the offline manager's
//                      migration 2, the outbox's).
//   wavee-offline-db   the ONLY thread that touches offline.db. It opens the file (the four pragmas of §10), migrates it
//                      forward with PRAGMA user_version, one transaction per step, runs every job in order, and at the
//                      end checkpoints (TRUNCATE) and closes. The prepared statements below run here and nowhere else.
//
// Unlike Store (a cache whose file name carries its fingerprint), this file holds intent: it is versioned and migrated,
// never thrown away. A file a newer Wavee wrote (user_version above what this build knows) is not opened: status TooNew,
// and the engine runs read-only and says so. An unreadable file (SQLITE_CORRUPT / SQLITE_NOTADB at the first statements)
// is set aside under a dated name, never deleted, and a fresh one is created; Facts.SetAside names the copy so the
// outbox can try to read its rows back (offline-app-behaviour §5.6).
//
// The UI thread never calls Open, never waits on a job and never reads the file (plan §10, last write rule).

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Wavee;

// ══ facts ════════════════════════════════════════════════════════════════════════════════════════════════════════════

internal enum OfflineDbStatus : byte
{
    /// <summary>The thread is opening the file; jobs wait behind the open.</summary>
    Opening,
    /// <summary>Writable, migrated to <see cref="OfflineDb.KnownSchema"/>.</summary>
    Open,
    /// <summary>Opened read-only: another process holds the lock (plan D11). Reads work, writes are refused.</summary>
    ReadOnly,
    /// <summary>The file's user_version is above what this build knows. Not opened: reads are empty, writes refused.</summary>
    TooNew,
    /// <summary>The file would not open at all. Reads are empty, writes refused.</summary>
    Failed,
    /// <summary>After <see cref="OfflineDb.Close"/>.</summary>
    Closed,
}

/// <summary>What the open found, for the diagnostics snapshot (`"schema": 1` and the pragmas read back, plan §13.3).
/// Immutable; replaced as a whole, so any thread may read <see cref="OfflineDb.Facts"/>.</summary>
/// <param name="Schema">The file's user_version after migration; 0 when nothing was opened.</param>
/// <param name="KnownSchema">The highest version this build can migrate to.</param>
/// <param name="JournalMode">PRAGMA journal_mode read back ("wal").</param>
/// <param name="Synchronous">PRAGMA synchronous read back (2 = FULL).</param>
/// <param name="BusyTimeoutMs">PRAGMA busy_timeout read back.</param>
/// <param name="SetAside">The path an unreadable file was moved to this open; "" when none.</param>
/// <param name="Detail">created | opened | migrated:&lt;from&gt;-&lt;to&gt; | recreated:&lt;why&gt; | too-new:&lt;v&gt; | failed:&lt;why&gt;</param>
internal sealed record OfflineDbFacts(
    OfflineDbStatus Status, int Schema, int KnownSchema, string JournalMode, int Synchronous, bool ForeignKeys,
    int BusyTimeoutMs, string Path, string SetAside, string Detail)
{
    public bool Writable => Status == OfflineDbStatus.Open;

    /// <summary>The snapshot's words for <see cref="Synchronous"/>.</summary>
    public string SynchronousName => Synchronous switch { 0 => "OFF", 1 => "NORMAL", 2 => "FULL", 3 => "EXTRA", _ => "?" };
}

/// <param name="Jobs">Jobs run.</param>
/// <param name="Dropped">Jobs a full or closed queue refused.</param>
/// <param name="Refused">Writes refused because the file is not writable.</param>
/// <param name="Faults">Jobs that threw (each is one `offline-db` warning line).</param>
internal readonly record struct OfflineDbCounters(long Jobs, long Dropped, long Refused, long Faults, int Queued);

// ══ stored rows (the columns of §10, migration 1) ════════════════════════════════════════════════════════════════════

/// <summary>One `transfers` row. Immutable: the scheduler makes a new one with <c>with</c> and hands it to a write job.</summary>
internal sealed record StoredTransfer
{
    public required string TransferId { get; init; }
    public required string ProviderId { get; init; }
    public required string GroupId { get; init; }
    public required string RootId { get; init; }
    public required string Label { get; init; }
    public string Payload { get; init; } = "";
    public TransferClass Class { get; init; } = TransferClass.User;
    public GateOverride Override { get; init; }
    /// <summary>A <see cref="TransferState"/> code.</summary>
    public byte State { get; init; } = TransferState.Queued;
    public long Seq { get; init; }
    public long Boost { get; init; }
    /// <summary>LengthHint until planned, then the plan's; -1 unknown.</summary>
    public long Length { get; init; } = -1;
    public HashKind HashKind { get; init; }
    public string HashHex { get; init; } = "";
    public string PlanStamp { get; init; } = "";
    /// <summary>Flushed to disk AND recorded (plan D9).</summary>
    public long DurableBytes { get; init; }
    public long ReservedBytes { get; init; }
    public long StoredBytes { get; init; }
    public string FinalPath { get; init; } = "";
    /// <summary>Set while Active / Committing.</summary>
    public string? RunId { get; init; }
    public int AttemptsServer { get; init; }
    public int AttemptsLocal { get; init; }
    public int HashFailures { get; init; }
    public long RetryAtUtcMs { get; init; }
    public long RetryDelayMs { get; init; }
    public BlockReason BlockReason { get; init; } = BlockReason.Queued;
    public string BlockDetail { get; init; } = "";
    public TransferFault LastFault { get; init; }
    public int LastStatus { get; init; }
    public long CreatedUtcMs { get; init; }
    public long EndedUtcMs { get; init; }
    /// <summary>The host key ("name:port") of the row's last start; "" until it first starts. Host only, never a path or a query.</summary>
    public string Host { get; init; } = "";

    /// <summary>A fresh row for an enqueue.</summary>
    public static StoredTransfer From(TransferRequest request, long seq, long nowUtcMs) => new()
    {
        TransferId = request.Id.Value, ProviderId = request.ProviderId, GroupId = request.GroupId, RootId = request.RootId,
        Label = request.Label, Payload = request.Payload, Class = request.Class, Override = request.Override,
        Seq = seq, Length = request.LengthHint, CreatedUtcMs = nowUtcMs,
    };

    /// <summary>The request as the provider gets it back at plan and commit time. The group's label lives in
    /// `transfer_groups`.</summary>
    public TransferRequest ToRequest(string groupLabel) => new()
    {
        Id = new TransferId(TransferId), ProviderId = ProviderId, GroupId = GroupId, RootId = RootId, Label = Label,
        GroupLabel = groupLabel, LengthHint = Length, Class = Class, Override = Override, Payload = Payload,
    };
}

/// <summary>One `transfer_sources` row: validators and per-source progress. URLs are never stored.</summary>
/// <param name="AcceptsRanges">-1 unknown, 0 no, 1 yes.</param>
internal readonly record struct StoredSource(
    string TransferId, int Ordinal, long Offset, long Length, string ETag, string LastModified, int AcceptsRanges, long DurableBytes);

internal readonly record struct StoredGroup(string GroupId, string ProviderId, string Label, bool Paused, long Seq);

/// <param name="QuotaBytes">0: none.</param>
internal readonly record struct StoredRoot(string RootId, string Path, bool Movable, long QuotaBytes);

/// <summary>One `transfer_log` row. <see cref="Seq"/> is assigned by the insert (0 going in).</summary>
/// <param name="Event">A <see cref="TransferEvent"/> code.</param>
/// <param name="Host">Host only, never a path or a query.</param>
internal readonly record struct StoredLogEntry(
    long Seq, long AtUtcMs, string TransferId, string ProviderId, string Label, string Host, byte Event, TransferFault Fault,
    int Status, BlockReason Reason, long Bytes, long Ms, string Detail)
{
    public TransferIssue ToIssue() => new(AtUtcMs, TransferId, Label, Event, Fault, Status, Bytes, (int)Math.Clamp(Ms, 0, int.MaxValue));
}

/// <param name="RangesOk">-1 unknown, 0 no, 1 yes.</param>
internal readonly record struct StoredHostStats(
    string Host, long UpdatedUtcMs, long RateBps, int WindowLimit, int RttMs, long Requests, long Faults, long Throttles, int RangesOk);

/// <summary>One `root_moves` row (plan §8.4). <see cref="MoveId"/> is assigned by <see cref="OfflineDb.InsertRootMove"/>.</summary>
/// <param name="State">One of the constants below.</param>
/// <param name="Cursor">The last transfer_id moved.</param>
internal readonly record struct StoredRootMove(
    long MoveId, string RootId, string FromPath, string ToPath, RootMoveMode Mode, byte State, string Cursor,
    long FilesDone, long BytesDone, long BytesTotal, string Error)
{
    public const byte Copying = 0, Verifying = 1, Deleting = 2, Done = 3, Failed = 4, Cancelled = 5;
    public bool Finished => State is Done or Failed or Cancelled;
}

/// <summary>Everything the scheduler loads once at start (plan §10: the board is fed from memory afterwards).</summary>
/// <param name="Log">The last 500 log rows, oldest first.</param>
internal sealed record StoredState(
    IReadOnlyList<StoredRoot> Roots, IReadOnlyList<StoredGroup> Groups, IReadOnlyList<StoredTransfer> Transfers,
    IReadOnlyList<StoredSource> Sources, IReadOnlyList<StoredLogEntry> Log, IReadOnlyList<StoredHostStats> Hosts,
    IReadOnlyList<StoredRootMove> Moves)
{
    public static StoredState Empty { get; } = new([], [], [], [], [], [], []);
}

// ══ the database ═════════════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>The single writer of <c>&lt;LocalFolder&gt;\Offline\offline.db</c> (plan D4). The engine opens it in
/// <c>Transfers.Use</c>; the offline manager (M1) and the outbox add their tables with <see cref="AddMigration"/> and post
/// their work to the same thread.</summary>
internal sealed partial class OfflineDb
{
    public const string FileName = "offline.db";
    /// <summary>The engine's own schema: migration 1.</summary>
    public const int EngineSchema = 1;
    /// <summary>The engine's second step: the row keeps the host it last ran on (`transfers.host`), so a row recovered after a
    /// restart and not planned again (a paused pack) still names its host. Versions follow ship order: 2 and 4 are the
    /// offline manager's, 3 the outbox's.</summary>
    public const int HostSchema = 5;
    const int QueueCapacity = 4_096;
    const string Category = "offline-db";

    // ── the one instance ─────────────────────────────────────────────────────────────────────────────────────────────

    static readonly Lock s_gate = new();
    static OfflineDb? s_current;

    /// <summary>The open instance; null before <see cref="Open"/> and after <see cref="Close"/>.</summary>
    public static OfflineDb? Current => Volatile.Read(ref s_current);

    /// <summary>Open <c>&lt;folder&gt;\offline.db</c> on its own thread and return at once; <see cref="Opened"/> completes
    /// when the file is open and migrated. Jobs posted meanwhile run after the open. <paramref name="writable"/> false:
    /// another process holds the lock file (plan D11), so the file is opened read-only and not migrated. A second call
    /// while one is open returns that one.</summary>
    public static OfflineDb Open(string folder, bool writable)
    {
        lock (s_gate)
        {
            if (s_current is { } open)
            {
                if (!string.Equals(open.Path, System.IO.Path.Combine(folder, FileName), StringComparison.OrdinalIgnoreCase))
                    Log.Warn(Category, $"open: already open at {open.Path}; the second folder is ignored");
                return open;
            }
            var db = new OfflineDb(System.IO.Path.Combine(folder, FileName), writable);
            s_current = db;
            db._thread.Start();
            return db;
        }
    }

    OfflineDb(string path, bool writable)
    {
        Path = path;
        _writable = writable;
        _facts = new OfflineDbFacts(OfflineDbStatus.Opening, 0, KnownSchema, "", 0, false, 0, path, "", "");
        _thread = new Thread(Loop) { IsBackground = true, Name = "wavee-offline-db" };
    }

    public string Path { get; }

    /// <summary>Any thread. Replaced as a whole when the open ends and at close.</summary>
    public OfflineDbFacts Facts => Volatile.Read(ref _facts);

    /// <summary>Completes when the open has ended, whatever its outcome (continuations run off the db thread).</summary>
    public Task<OfflineDbFacts> Opened => _opened.Task;

    public OfflineDbCounters Counters => new(
        Interlocked.Read(ref _jobs), Interlocked.Read(ref _dropped), Interlocked.Read(ref _refused), Interlocked.Read(ref _faults),
        _queue.Count);

    /// <summary>Db thread only: the connection, for a job that runs its own SQL (the offline manager's statements).
    /// Null when nothing is open (TooNew, Failed). Never keep it past the job.</summary>
    public SqliteConnection? Connection { get { Own(); return _conn; } }

    readonly bool _writable;
    readonly Thread _thread;
    readonly BlockingCollection<Job> _queue = new(QueueCapacity);
    readonly TaskCompletionSource<OfflineDbFacts> _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    OfflineDbFacts _facts;
    SqliteConnection? _conn;          // db thread only
    int _threadId;
    long _jobs, _dropped, _refused, _faults;

    // ── jobs: any thread ─────────────────────────────────────────────────────────────────────────────────────────────

    enum JobKind : byte { Plain, Write, Migrate, Barrier }

    /// <summary>One queued job: a kind, the delegate and one state reference, so a job with a cached static delegate
    /// and a reference state does not allocate.</summary>
    readonly record struct Job(JobKind Kind, Delegate? Fn, object? State);

    /// <summary>Run <paramref name="job"/> on the db thread, outside a transaction (reads, the loader). False: refused
    /// (closed or full). Read-only and TooNew files take jobs too: the job sees <see cref="Facts"/>.</summary>
    public bool Post(Action<OfflineDb, object?> job, object? state = null) => Enqueue(new Job(JobKind.Plain, job, state));

    /// <summary>Run <paramref name="job"/> on the db thread inside ONE transaction. It returns true to commit; false or a
    /// throw rolls back. False here: refused at once (not writable, closed or full). Plan §10 "at once" and the 2 s batch
    /// are both one Write.</summary>
    public bool Write(Func<OfflineDb, SqliteTransaction, object?, bool> job, object? state = null)
    {
        OfflineDbStatus status = Facts.Status;
        if (!_writable || status is OfflineDbStatus.TooNew or OfflineDbStatus.Failed or OfflineDbStatus.Closed)
        {
            Interlocked.Increment(ref _refused);
            return false;
        }
        return Enqueue(new Job(JobKind.Write, job, state));
    }

    /// <summary>A read with an answer. Allocates (a task and a holder): for start-up and verbs, not for ticks. Faults with
    /// <see cref="InvalidOperationException"/> when refused.</summary>
    public Task<T> AskAsync<T>(Func<OfflineDb, T> job)
    {
        var ask = new Ask<T>(job);
        if (!Post(static (db, s) => ((Ask<T>)s!).Run(db), ask))
            ask.Done.TrySetException(new InvalidOperationException("offline.db refused the job (closed or full)"));
        return ask.Done.Task;
    }

    /// <summary>A write with an answer (the outbox: "nothing is half-recorded", a refused insert reverts the control).
    /// True: committed. False: the job rolled back or the file is not writable. A SQLite error (SQLITE_FULL) faults the
    /// task.</summary>
    public Task<bool> WriteAsync(Func<OfflineDb, SqliteTransaction, bool> job)
    {
        var ask = new AskWrite(job);
        if (!Write(static (db, tx, s) => ((AskWrite)s!).Run(db, tx), ask)) ask.Done.TrySetResult(false);
        return ask.Done.Task;
    }

    /// <summary>Block until every job queued before this call has run. Never the UI thread. False: timed out or refused.</summary>
    public bool Flush(int timeoutMs)
    {
        if (Environment.CurrentManagedThreadId == _threadId) return true;
        var done = new ManualResetEventSlim(false);    // NOT disposed: a late barrier may still Set it
        if (!Enqueue(new Job(JobKind.Barrier, null, done))) return false;
        return done.Wait(timeoutMs);
    }

    /// <summary>Exit tail (plan §9.4, after the scheduler's last batch): stop taking jobs, run what is queued, checkpoint
    /// (TRUNCATE), close, join the thread within <paramref name="timeoutMs"/>. Never the UI thread. Idempotent.</summary>
    public void Close(int timeoutMs)
    {
        lock (s_gate) { if (ReferenceEquals(s_current, this)) s_current = null; }
        try { _queue.CompleteAdding(); } catch (ObjectDisposedException) { }
        if (Environment.CurrentManagedThreadId == _threadId) return;   // a job closing its own db: the loop ends after it
        if (_thread.IsAlive && !_thread.Join(Math.Max(0, timeoutMs)))
            Log.Warn(Category, $"close: the db thread did not end within {timeoutMs} ms; it closes the file when its job returns");
    }

    bool Enqueue(in Job job)
    {
        try
        {
            if (_queue.TryAdd(job)) return true;           // TryAdd, never Add: a full queue refuses, it never blocks
        }
        catch (InvalidOperationException) { }              // closed to new work (ObjectDisposedException included)
        Interlocked.Increment(ref _dropped);
        return false;
    }

    sealed class Ask<T>(Func<OfflineDb, T> job)
    {
        public readonly TaskCompletionSource<T> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Run(OfflineDb db)
        {
            try { Done.TrySetResult(job(db)); }
            catch (Exception ex) { Done.TrySetException(ex); throw; }
        }
    }

    sealed class AskWrite(Func<OfflineDb, SqliteTransaction, bool> job)
    {
        public readonly TaskCompletionSource<bool> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool _ran;

        public bool Run(OfflineDb db, SqliteTransaction tx)
        {
            _ran = true;
            try { return job(db, tx); }
            catch (Exception ex) { Done.TrySetException(ex); throw; }
        }

        /// <summary>Db thread, after the commit or the rollback.</summary>
        public void Settle(bool committed, Exception? fault)
        {
            if (fault is not null) Done.TrySetException(fault);
            else Done.TrySetResult(_ran && committed);
        }
    }

    // ── the thread ───────────────────────────────────────────────────────────────────────────────────────────────────

    void Loop()
    {
        _threadId = Environment.CurrentManagedThreadId;
        OpenOnThread();
        _opened.TrySetResult(Facts);
        while (true)
        {
            Job job;
            try { if (!_queue.TryTake(out job, Timeout.Infinite)) break; }
            catch (InvalidOperationException) { break; }
            Run(in job);
        }
        CloseOnThread();
    }

    void Run(in Job job)
    {
        Interlocked.Increment(ref _jobs);
        switch (job.Kind)
        {
            case JobKind.Barrier:
                ((ManualResetEventSlim)job.State!).Set();
                return;
            case JobKind.Migrate:
                if (_conn is not null && Facts.Writable) MigrateAndPublish("migrate");
                return;
            case JobKind.Plain:
                try { ((Action<OfflineDb, object?>)job.Fn!)(this, job.State); }
                catch (Exception ex) { Fault("job", ex); }
                return;
            case JobKind.Write:
                RunWrite((Func<OfflineDb, SqliteTransaction, object?, bool>)job.Fn!, job.State);
                return;
        }
    }

    void RunWrite(Func<OfflineDb, SqliteTransaction, object?, bool> fn, object? state)
    {
        var ask = state as AskWrite;
        if (_conn is null || !Facts.Writable)
        {
            Interlocked.Increment(ref _refused);
            ask?.Settle(false, null);
            return;
        }
        bool committed = false;
        Exception? fault = null;
        try
        {
            using SqliteTransaction tx = _conn.BeginTransaction();
            if (fn(this, tx, state)) { tx.Commit(); committed = true; }
            else tx.Rollback();
        }
        catch (Exception ex) { fault = ex; Fault("write", ex); }
        ask?.Settle(committed, fault);
    }

    /// <summary>Throws when called off the db thread: every statement below is thread-affine.</summary>
    void Own()
    {
        if (Environment.CurrentManagedThreadId != _threadId)
            throw new InvalidOperationException("offline.db is touched from the wavee-offline-db thread only");
    }

    void Fault(string what, Exception ex)
    {
        Interlocked.Increment(ref _faults);
        Log.Warn(Category, $"{what} failed: {ex.GetType().Name} {(ex is SqliteException s ? "sqlite=" + s.SqliteErrorCode.ToString(CultureInfo.InvariantCulture) + " " : "")}{ex.Message}");
    }

    // ── open ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    const string WritePragmas = "PRAGMA busy_timeout=5000; PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON;";
    // journal_mode is a property of the file: a read-only connection cannot set it and does not need to.
    const string ReadPragmas = "PRAGMA busy_timeout=5000; PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON;";

    void OpenOnThread()
    {
        long started = Stopwatch.GetTimestamp();
        string setAside = "";
        try
        {
            string? dir = System.IO.Path.GetDirectoryName(Path);
            if (_writable && !string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (!_writable && !File.Exists(Path))
            {
                Publish(OfflineDbStatus.ReadOnly, 0, "absent", setAside);
                return;
            }
            bool existed = File.Exists(Path);
            int version;
            try { version = Connect(); }
            catch (SqliteException ex) when (_writable && IsUnreadable(ex))
            {
                // The file is not a database sqlite can read. It holds intent, so it is set aside, never deleted.
                string why = "sqlite" + (ex.SqliteErrorCode & 0xFF).ToString(CultureInfo.InvariantCulture);
                Disconnect();
                setAside = SetAside(Path);
                Log.Warn(Category, $"open: unreadable ({why}); set aside as {setAside}, starting a new file");
                version = Connect();
                existed = false;
                _recreated = why;
            }
            if (version > KnownSchema)
            {
                // A newer Wavee wrote it. Not opened (plan §10): the engine runs read-only and says so.
                Disconnect();
                Publish(OfflineDbStatus.TooNew, version, "too-new:" + version.ToString(CultureInfo.InvariantCulture), setAside);
                return;
            }
            if (!_writable)
            {
                Publish(OfflineDbStatus.ReadOnly, version, "opened", setAside);
                return;
            }
            _setAside = setAside;
            _openDetail = _recreated is { } r ? "recreated:" + r : existed ? "opened" : "created";
            MigrateAndPublish("open");
        }
        catch (Exception ex)
        {
            Disconnect();
            Interlocked.Increment(ref _faults);
            Log.Error(Category, "open failed: the transfer engine runs read-only this session", ex);
            Publish(OfflineDbStatus.Failed, 0, "failed:" + ex.GetType().Name, setAside);
        }
        finally
        {
            OfflineDbFacts f = Facts;
            Log.Info(Category, $"open status={f.Status} schema={f.Schema}/{f.KnownSchema} journal={f.JournalMode} sync={f.SynchronousName} " +
                $"fk={(f.ForeignKeys ? 1 : 0)} busy={f.BusyTimeoutMs} outcome={f.Detail} ms={(long)Stopwatch.GetElapsedTime(started).TotalMilliseconds}");
        }
    }

    string? _recreated;
    string _setAside = "", _openDetail = "";

    /// <summary>Open the connection, run the pragmas (the first statements that touch the file, so an unreadable file
    /// throws here) and read user_version.</summary>
    int Connect()
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = _writable ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadOnly,
            Pooling = false,           // the file is released on close: a set-aside or a root move can move it
        };
        _conn = new SqliteConnection(csb.ToString());
        _conn.Open();
        Exec(_writable ? WritePragmas : ReadPragmas);
        return (int)ScalarLong("PRAGMA user_version;");
    }

    void Disconnect()
    {
        DropPrepared();
        if (_conn is null) return;
        try { _conn.Close(); _conn.Dispose(); } catch (SqliteException) { }
        _conn = null;
    }

    static bool IsUnreadable(SqliteException ex) => (ex.SqliteErrorCode & 0xFF) is 11 /* CORRUPT */ or 26 /* NOTADB */;

    /// <summary>Move the file and its WAL and shared-memory files aside under one dated name. Returns the new path.</summary>
    static string SetAside(string path)
    {
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string dir = System.IO.Path.GetDirectoryName(path) ?? "";
        string aside = System.IO.Path.Combine(dir, $"offline.corrupt-{stamp}.db");
        for (int i = 1; File.Exists(aside); i++)
            aside = System.IO.Path.Combine(dir, $"offline.corrupt-{stamp}-{i.ToString(CultureInfo.InvariantCulture)}.db");
        File.Move(path, aside);
        foreach (string suffix in (ReadOnlySpan<string>)["-wal", "-shm"])
        {
            if (!File.Exists(path + suffix)) continue;
            try { File.Move(path + suffix, aside + suffix); }
            catch (IOException) { try { File.Delete(path + suffix); } catch (IOException) { } }
        }
        return aside;
    }

    void Publish(OfflineDbStatus status, int schema, string detail, string setAside)
    {
        string journal = "";
        int sync = 0, busy = 0;
        bool fk = false;
        if (_conn is not null)
        {
            journal = ScalarText("PRAGMA journal_mode;");
            sync = (int)ScalarLong("PRAGMA synchronous;");
            fk = ScalarLong("PRAGMA foreign_keys;") != 0;
            busy = (int)ScalarLong("PRAGMA busy_timeout;");
            if (_writable && !string.Equals(journal, "wal", StringComparison.OrdinalIgnoreCase))
                Log.Warn(Category, $"open: journal_mode is {journal}, not wal (a network or read-only volume?)");
        }
        Volatile.Write(ref _facts, new OfflineDbFacts(status, schema, KnownSchema, journal, sync, fk, busy, Path, setAside, detail));
    }

    // ── close: the db thread's last step ─────────────────────────────────────────────────────────────────────────────

    void CloseOnThread()
    {
        if (_conn is not null && Facts.Writable)
        {
            try { Exec("PRAGMA wal_checkpoint(TRUNCATE);"); } catch (SqliteException ex) { Fault("checkpoint", ex); }
        }
        Disconnect();
        OfflineDbFacts f = Facts;
        Volatile.Write(ref _facts, f with { Status = OfflineDbStatus.Closed });
        Log.Info(Category, $"close jobs={Interlocked.Read(ref _jobs)} dropped={Interlocked.Read(ref _dropped)} faults={Interlocked.Read(ref _faults)}");
    }

    // ══ migrations (plan §10: user_version, forward only, one transaction per step) ══════════════════════════════════

    readonly record struct Migration(int Version, string Name, Action<SqliteConnection, SqliteTransaction> Step);

    static readonly SortedList<int, Migration> s_migrations = new()
    {
        [EngineSchema] = new(EngineSchema, "transfer engine", static (c, tx) => Exec(c, tx, Migration1)),
        [HostSchema] = new(HostSchema, "transfer host", static (c, tx) => Exec(c, tx, MigrationHost)),
    };

    /// <summary>The highest version this build migrates to: the end of the unbroken run of registered steps from 1.</summary>
    public static int KnownSchema
    {
        get
        {
            lock (s_gate)
            {
                int v = 0;
                while (s_migrations.ContainsKey(v + 1)) v++;
                return v;
            }
        }
    }

    /// <summary>Register a schema step. Versions are assigned in ship order (offline-app-behaviour §3: the offline
    /// manager's tables are migration 2, the outbox takes the next free one when it ships). Register BEFORE the file is
    /// opened (<c>Transfers.Use</c>): a file at a version this build has not registered yet reads as TooNew. A step
    /// registered while the file is open and writable runs at once on the db thread. The step runs inside the
    /// transaction that also sets user_version; it must not change pragmas that cannot run in a transaction.</summary>
    public static void AddMigration(int version, string name, Action<SqliteConnection, SqliteTransaction> step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (version <= EngineSchema) throw new ArgumentOutOfRangeException(nameof(version), "migration 1 is the engine's");
        OfflineDb? open;
        lock (s_gate)
        {
            if (s_migrations.TryGetValue(version, out Migration existing))
            {
                if (ReferenceEquals(existing.Step, step)) return;                 // the same registration again
                throw new InvalidOperationException($"offline.db migration {version} is already '{existing.Name}'");
            }
            s_migrations.Add(version, new Migration(version, name, step));
            open = s_current;
        }
        if (open is not null && open._writable) open.Enqueue(new Job(JobKind.Migrate, null, null));
    }

    /// <summary>Db thread: run every step above the file's version, one transaction each, then publish the facts. A step
    /// that fails stops the run there: the file stays at the last good version and is opened read-only for this
    /// session (its tables may be missing what this build expects).</summary>
    void MigrateAndPublish(string why)
    {
        int from = (int)ScalarLong("PRAGMA user_version;");
        int to = KnownSchema, at = from;
        Migration[] steps;
        lock (s_gate) steps = [.. s_migrations.Values];
        foreach (Migration m in steps)
        {
            if (m.Version <= at) continue;
            if (m.Version != at + 1) break;                                     // a gap: stop at the unbroken run
            try
            {
                using SqliteTransaction tx = _conn!.BeginTransaction();
                m.Step(_conn, tx);
                Exec(_conn, tx, "PRAGMA user_version=" + m.Version.ToString(CultureInfo.InvariantCulture) + ";");
                tx.Commit();
                at = m.Version;
                Log.Info(Category, $"migrated to {m.Version} ({m.Name})");
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _faults);
                Log.Error(Category, $"migration {m.Version} ({m.Name}) failed; the file stays at {at} and is read-only this session", ex);
                DropPrepared();
                Publish(OfflineDbStatus.ReadOnly, at, $"failed-migration:{m.Version}", _setAside);
                return;
            }
        }
        string detail = why == "open" ? (at != from ? $"{_openDetail};migrated:{from}-{at}" : _openDetail) : $"migrated:{from}-{at}";
        Publish(OfflineDbStatus.Open, at, detail, _setAside);
        if (at < to) Log.Warn(Category, $"schema {at} < known {to}");
    }

    const string MigrationHost = "ALTER TABLE transfers ADD COLUMN host TEXT NOT NULL DEFAULT '';";

    const string Migration1 = """
        CREATE TABLE roots (
          root_id      TEXT PRIMARY KEY,
          path         TEXT NOT NULL,
          movable      INTEGER NOT NULL DEFAULT 0,
          quota_bytes  INTEGER NOT NULL DEFAULT 0
        ) WITHOUT ROWID;

        CREATE TABLE transfer_groups (
          group_id     TEXT PRIMARY KEY,
          provider_id  TEXT NOT NULL,
          label        TEXT NOT NULL DEFAULT '',
          paused       INTEGER NOT NULL DEFAULT 0,
          seq          INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE TABLE transfers (
          transfer_id      TEXT PRIMARY KEY,
          provider_id      TEXT NOT NULL,
          group_id         TEXT NOT NULL REFERENCES transfer_groups(group_id),
          root_id          TEXT NOT NULL REFERENCES roots(root_id),
          label            TEXT NOT NULL,
          payload          TEXT NOT NULL DEFAULT '',
          class            INTEGER NOT NULL,
          gate_override    INTEGER NOT NULL DEFAULT 0,
          state            INTEGER NOT NULL,
          seq              INTEGER NOT NULL,
          boost            INTEGER NOT NULL DEFAULT 0,
          length           INTEGER NOT NULL DEFAULT -1,
          hash_kind        INTEGER NOT NULL DEFAULT 0,
          hash_hex         TEXT NOT NULL DEFAULT '',
          plan_stamp       TEXT NOT NULL DEFAULT '',
          durable_bytes    INTEGER NOT NULL DEFAULT 0,
          reserved_bytes   INTEGER NOT NULL DEFAULT 0,
          stored_bytes     INTEGER NOT NULL DEFAULT 0,
          final_path       TEXT NOT NULL DEFAULT '',
          run_id           TEXT,
          attempts_server  INTEGER NOT NULL DEFAULT 0,
          attempts_local   INTEGER NOT NULL DEFAULT 0,
          hash_failures    INTEGER NOT NULL DEFAULT 0,
          retry_at_utc_ms  INTEGER NOT NULL DEFAULT 0,
          retry_delay_ms   INTEGER NOT NULL DEFAULT 0,
          block_reason     INTEGER NOT NULL DEFAULT 1,
          block_detail     TEXT NOT NULL DEFAULT '',
          last_fault       INTEGER NOT NULL DEFAULT 0,
          last_status      INTEGER NOT NULL DEFAULT 0,
          created_utc_ms   INTEGER NOT NULL,
          ended_utc_ms     INTEGER NOT NULL DEFAULT 0
        ) WITHOUT ROWID;
        CREATE INDEX transfers_pick  ON transfers(state, class, boost DESC, seq);
        CREATE INDEX transfers_group ON transfers(group_id, seq);
        CREATE INDEX transfers_root  ON transfers(root_id, state);

        CREATE TABLE transfer_sources (
          transfer_id    TEXT NOT NULL REFERENCES transfers(transfer_id) ON DELETE CASCADE,
          ordinal        INTEGER NOT NULL,
          "offset"       INTEGER NOT NULL,
          length         INTEGER NOT NULL,
          etag           TEXT NOT NULL DEFAULT '',
          last_modified  TEXT NOT NULL DEFAULT '',
          accepts_ranges INTEGER NOT NULL DEFAULT -1,
          durable_bytes  INTEGER NOT NULL DEFAULT 0,
          PRIMARY KEY (transfer_id, ordinal)
        ) WITHOUT ROWID;

        CREATE TABLE transfer_log (
          seq          INTEGER PRIMARY KEY AUTOINCREMENT,
          at_utc_ms    INTEGER NOT NULL,
          transfer_id  TEXT NOT NULL,
          provider_id  TEXT NOT NULL,
          label        TEXT NOT NULL,
          host         TEXT NOT NULL DEFAULT '',
          event        INTEGER NOT NULL,
          fault        INTEGER NOT NULL DEFAULT 0,
          status       INTEGER NOT NULL DEFAULT 0,
          reason       INTEGER NOT NULL DEFAULT 0,
          bytes        INTEGER NOT NULL DEFAULT 0,
          ms           INTEGER NOT NULL DEFAULT 0,
          detail       TEXT NOT NULL DEFAULT ''
        );

        CREATE TABLE host_stats (
          host            TEXT PRIMARY KEY,
          updated_utc_ms  INTEGER NOT NULL,
          rate_bps        INTEGER NOT NULL DEFAULT 0,
          window_limit    INTEGER NOT NULL DEFAULT 2,
          rtt_ms          INTEGER NOT NULL DEFAULT 0,
          requests        INTEGER NOT NULL DEFAULT 0,
          faults          INTEGER NOT NULL DEFAULT 0,
          throttles       INTEGER NOT NULL DEFAULT 0,
          ranges_ok       INTEGER NOT NULL DEFAULT -1
        ) WITHOUT ROWID;

        CREATE TABLE root_moves (
          move_id       INTEGER PRIMARY KEY,
          root_id       TEXT NOT NULL REFERENCES roots(root_id),
          from_path     TEXT NOT NULL,
          to_path       TEXT NOT NULL,
          mode          INTEGER NOT NULL,
          state         INTEGER NOT NULL,
          cursor        TEXT NOT NULL DEFAULT '',
          files_done    INTEGER NOT NULL DEFAULT 0,
          bytes_done    INTEGER NOT NULL DEFAULT 0,
          bytes_total   INTEGER NOT NULL DEFAULT 0,
          error         TEXT NOT NULL DEFAULT ''
        );
        """;

    // ══ SQL helpers (db thread) ══════════════════════════════════════════════════════════════════════════════════════

    void Exec(string sql)
    {
        using SqliteCommand cmd = _conn!.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    static int Exec(SqliteConnection c, SqliteTransaction tx, string sql)
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return cmd.ExecuteNonQuery();
    }

    long ScalarLong(string sql)
    {
        using SqliteCommand cmd = _conn!.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar() switch { long l => l, int i => i, string s when long.TryParse(s, out long p) => p, _ => 0 };
    }

    string ScalarText(string sql)
    {
        using SqliteCommand cmd = _conn!.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) ?? "";
    }

    // ── prepared statements ──────────────────────────────────────────────────────────────────────────────────────────

    readonly Dictionary<string, SqliteCommand> _prepared = new(StringComparer.Ordinal);   // db thread only

    /// <summary>Db thread: the prepared command for <paramref name="sql"/>, created once per connection with one
    /// parameter per distinct <c>$name</c> in the text. The offline manager prepares its statements here too, so they
    /// are disposed with the connection. Set its <see cref="SqliteCommand.Transaction"/> before each run (or use
    /// <see cref="Bind"/>).</summary>
    public SqliteCommand Prepare(string sql)
    {
        Own();
        if (_conn is null) throw new InvalidOperationException("offline.db is not open");
        if (_prepared.TryGetValue(sql, out SqliteCommand? cmd)) return cmd;
        cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        for (int i = 0; i < sql.Length; i++)
        {
            if (sql[i] != '$') continue;
            int end = i + 1;
            while (end < sql.Length && (char.IsAsciiLetterOrDigit(sql[end]) || sql[end] == '_')) end++;
            string name = sql[i..end];
            if (end > i + 1 && !cmd.Parameters.Contains(name)) cmd.Parameters.Add(new SqliteParameter { ParameterName = name });
            i = end - 1;
        }
        _prepared[sql] = cmd;
        return cmd;
    }

    /// <summary>The prepared command for <paramref name="sql"/>, attached to <paramref name="tx"/> (null: none).</summary>
    public SqliteCommand Bind(string sql, SqliteTransaction? tx)
    {
        SqliteCommand cmd = Prepare(sql);
        cmd.Transaction = tx;
        return cmd;
    }

    void DropPrepared()
    {
        foreach (SqliteCommand cmd in _prepared.Values) cmd.Dispose();
        _prepared.Clear();
    }

    static void Set(SqliteCommand cmd, string name, object? value) => cmd.Parameters[name].Value = value ?? DBNull.Value;
}

// ══ the engine's statements (migration 1's tables) ═══════════════════════════════════════════════════════════════════

internal sealed partial class OfflineDb
{
    /// <summary>Every 32nd log insert trims the log to its last 500 rows (plan §10).</summary>
    const int LogKeep = 500, LogTrimEvery = 32, HostsKeep = 64;
    int _logInserts;                                                    // db thread

    // ── load (start, plan §9.1) ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Db thread: every row the scheduler keeps in memory. Empty when nothing is open or the tables are not
    /// there (a read-only open of a file the lock holder has not migrated yet).</summary>
    public StoredState LoadAll()
    {
        Own();
        if (_conn is null || Facts.Schema < EngineSchema) return StoredState.Empty;

        var roots = new List<StoredRoot>();
        using (SqliteDataReader r = Bind("SELECT root_id, path, movable, quota_bytes FROM roots;", null).ExecuteReader())
            while (r.Read()) roots.Add(new(r.GetString(0), r.GetString(1), r.GetInt64(2) != 0, r.GetInt64(3)));

        var groups = new List<StoredGroup>();
        using (SqliteDataReader r = Bind("SELECT group_id, provider_id, label, paused, seq FROM transfer_groups ORDER BY seq;", null).ExecuteReader())
            while (r.Read()) groups.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3) != 0, r.GetInt64(4)));

        var transfers = new List<StoredTransfer>();
        bool withHost = Facts.Schema >= HostSchema;                   // a read-only open of a file not migrated yet has no host column
        using (SqliteDataReader r = Bind(withHost ? SelectTransfers : SelectTransfersNoHost, null).ExecuteReader())
            while (r.Read()) transfers.Add(ReadTransfer(r, withHost));

        var sources = new List<StoredSource>();
        using (SqliteDataReader r = Bind("SELECT transfer_id, ordinal, \"offset\", length, etag, last_modified, accepts_ranges, durable_bytes " +
                                         "FROM transfer_sources ORDER BY transfer_id, ordinal;", null).ExecuteReader())
            while (r.Read())
                sources.Add(new(r.GetString(0), r.GetInt32(1), r.GetInt64(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetInt32(6), r.GetInt64(7)));

        var log = new List<StoredLogEntry>();
        using (SqliteDataReader r = Bind("SELECT seq, at_utc_ms, transfer_id, provider_id, label, host, event, fault, status, reason, bytes, ms, detail " +
                                         "FROM (SELECT * FROM transfer_log ORDER BY seq DESC LIMIT $keep) ORDER BY seq;", null)
                   .WithValue("$keep", LogKeep).ExecuteReader())
            while (r.Read()) log.Add(ReadLog(r));

        var hosts = new List<StoredHostStats>();
        using (SqliteDataReader r = Bind("SELECT host, updated_utc_ms, rate_bps, window_limit, rtt_ms, requests, faults, throttles, ranges_ok " +
                                         "FROM host_stats ORDER BY updated_utc_ms DESC;", null).ExecuteReader())
            while (r.Read())
                hosts.Add(new(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetInt32(3), r.GetInt32(4), r.GetInt64(5), r.GetInt64(6), r.GetInt64(7), r.GetInt32(8)));

        var moves = new List<StoredRootMove>();
        using (SqliteDataReader r = Bind("SELECT move_id, root_id, from_path, to_path, mode, state, cursor, files_done, bytes_done, bytes_total, error " +
                                         "FROM root_moves ORDER BY move_id;", null).ExecuteReader())
            while (r.Read())
                moves.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), (RootMoveMode)r.GetInt32(4), (byte)r.GetInt32(5),
                    r.GetString(6), r.GetInt64(7), r.GetInt64(8), r.GetInt64(9), r.GetString(10)));

        return new StoredState(roots, groups, transfers, sources, log, hosts, moves);
    }

    const string SelectTransferColumns =
        "SELECT transfer_id, provider_id, group_id, root_id, label, payload, class, gate_override, state, seq, boost, length, " +
        "hash_kind, hash_hex, plan_stamp, durable_bytes, reserved_bytes, stored_bytes, final_path, run_id, attempts_server, " +
        "attempts_local, hash_failures, retry_at_utc_ms, retry_delay_ms, block_reason, block_detail, last_fault, last_status, " +
        "created_utc_ms, ended_utc_ms";
    const string SelectTransfers = SelectTransferColumns + ", host FROM transfers ORDER BY seq;";
    const string SelectTransfersNoHost = SelectTransferColumns + " FROM transfers ORDER BY seq;";

    static StoredTransfer ReadTransfer(SqliteDataReader r, bool withHost) => new()
    {
        TransferId = r.GetString(0), ProviderId = r.GetString(1), GroupId = r.GetString(2), RootId = r.GetString(3),
        Label = r.GetString(4), Payload = r.GetString(5), Class = (TransferClass)r.GetInt32(6), Override = (GateOverride)r.GetInt32(7),
        State = (byte)r.GetInt32(8), Seq = r.GetInt64(9), Boost = r.GetInt64(10), Length = r.GetInt64(11),
        HashKind = (HashKind)r.GetInt32(12), HashHex = r.GetString(13), PlanStamp = r.GetString(14),
        DurableBytes = r.GetInt64(15), ReservedBytes = r.GetInt64(16), StoredBytes = r.GetInt64(17), FinalPath = r.GetString(18),
        RunId = r.IsDBNull(19) ? null : r.GetString(19), AttemptsServer = r.GetInt32(20), AttemptsLocal = r.GetInt32(21),
        HashFailures = r.GetInt32(22), RetryAtUtcMs = r.GetInt64(23), RetryDelayMs = r.GetInt64(24),
        BlockReason = (BlockReason)r.GetInt32(25), BlockDetail = r.GetString(26), LastFault = (TransferFault)r.GetInt32(27),
        LastStatus = r.GetInt32(28), CreatedUtcMs = r.GetInt64(29), EndedUtcMs = r.GetInt64(30),
        Host = withHost ? r.GetString(31) : "",
    };

    static StoredLogEntry ReadLog(SqliteDataReader r) => new(
        r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), (byte)r.GetInt32(6),
        (TransferFault)r.GetInt32(7), r.GetInt32(8), (BlockReason)r.GetInt32(9), r.GetInt64(10), r.GetInt64(11), r.GetString(12));

    // ── recovery (plan §9.1 step 3, the SQL half; the Committing rows are the scheduler's to settle) ──────────────────

    /// <summary>Db thread, inside a Write: Active rows become Queued with run_id cleared (counters and durable_bytes
    /// kept), and a retry wait further away than its delay + 60 s is clamped to now + delay (the clock went backwards).
    /// Returns the Active rows requeued.</summary>
    public int Recover(SqliteTransaction tx, long nowUtcMs)
    {
        int requeued = Bind("UPDATE transfers SET state=0, run_id=NULL WHERE state=1;", tx).ExecuteNonQuery();
        Bind("UPDATE transfers SET retry_at_utc_ms=$now+retry_delay_ms WHERE state=0 AND retry_at_utc_ms>$now+retry_delay_ms+60000;", tx)
            .WithValue("$now", nowUtcMs).ExecuteNonQuery();
        return requeued;
    }

    // ── roots and groups ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Insert the root if it is new; a stored root keeps its path (a root move owns that). True: inserted.</summary>
    public bool EnsureRoot(SqliteTransaction tx, in StoredRoot root)
        => Bind("INSERT OR IGNORE INTO roots(root_id, path, movable, quota_bytes) VALUES($id, $path, $movable, $quota);", tx)
            .WithValue("$id", root.RootId).WithValue("$path", root.Path).WithValue("$movable", root.Movable ? 1L : 0L)
            .WithValue("$quota", root.QuotaBytes).ExecuteNonQuery() == 1;

    /// <summary>Insert or replace the root (the swap of a root move, a quota change).</summary>
    public void SaveRoot(SqliteTransaction tx, in StoredRoot root)
        => Bind("INSERT INTO roots(root_id, path, movable, quota_bytes) VALUES($id, $path, $movable, $quota) " +
                "ON CONFLICT(root_id) DO UPDATE SET path=excluded.path, movable=excluded.movable, quota_bytes=excluded.quota_bytes;", tx)
            .WithValue("$id", root.RootId).WithValue("$path", root.Path).WithValue("$movable", root.Movable ? 1L : 0L)
            .WithValue("$quota", root.QuotaBytes).ExecuteNonQuery();

    public void SaveGroup(SqliteTransaction tx, in StoredGroup group)
        => Bind("INSERT INTO transfer_groups(group_id, provider_id, label, paused, seq) VALUES($id, $provider, $label, $paused, $seq) " +
                "ON CONFLICT(group_id) DO UPDATE SET label=excluded.label, paused=excluded.paused;", tx)
            .WithValue("$id", group.GroupId).WithValue("$provider", group.ProviderId).WithValue("$label", group.Label)
            .WithValue("$paused", group.Paused ? 1L : 0L).WithValue("$seq", group.Seq).ExecuteNonQuery();

    /// <summary>Delete a group that no transfer names any more. True: deleted.</summary>
    public bool DeleteGroupIfEmpty(SqliteTransaction tx, string groupId)
        => Bind("DELETE FROM transfer_groups WHERE group_id=$id AND NOT EXISTS(SELECT 1 FROM transfers WHERE group_id=$id);", tx)
            .WithValue("$id", groupId).ExecuteNonQuery() == 1;

    // ── transfers ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Enqueue, idempotent by id: the group row is created if new (its label and pause kept if not), then the
    /// transfer is inserted unless it exists. True: a new row.</summary>
    public bool InsertTransfer(SqliteTransaction tx, StoredTransfer row, string groupLabel, long groupSeq)
    {
        Bind("INSERT OR IGNORE INTO transfer_groups(group_id, provider_id, label, paused, seq) VALUES($id, $provider, $label, 0, $seq);", tx)
            .WithValue("$id", row.GroupId).WithValue("$provider", row.ProviderId).WithValue("$label", groupLabel)
            .WithValue("$seq", groupSeq).ExecuteNonQuery();
        SqliteCommand cmd = Bind("INSERT OR IGNORE INTO transfers(" + TransferColumns + ") VALUES(" + TransferValues + ");", tx);
        BindTransfer(cmd, row);
        return cmd.ExecuteNonQuery() == 1;
    }

    /// <summary>Write every column of the row ("at once" changes: state, plan facts, attempts, boost, cancel). Inserts
    /// it if it is not there.</summary>
    public void SaveTransfer(SqliteTransaction tx, StoredTransfer row)
    {
        SqliteCommand cmd = Bind("INSERT INTO transfers(" + TransferColumns + ") VALUES(" + TransferValues + ") ON CONFLICT(transfer_id) DO UPDATE SET " +
            "label=excluded.label, payload=excluded.payload, class=excluded.class, gate_override=excluded.gate_override, " +
            "state=excluded.state, seq=excluded.seq, boost=excluded.boost, length=excluded.length, hash_kind=excluded.hash_kind, " +
            "hash_hex=excluded.hash_hex, plan_stamp=excluded.plan_stamp, durable_bytes=excluded.durable_bytes, " +
            "reserved_bytes=excluded.reserved_bytes, stored_bytes=excluded.stored_bytes, final_path=excluded.final_path, " +
            "run_id=excluded.run_id, attempts_server=excluded.attempts_server, attempts_local=excluded.attempts_local, " +
            "hash_failures=excluded.hash_failures, retry_at_utc_ms=excluded.retry_at_utc_ms, retry_delay_ms=excluded.retry_delay_ms, " +
            "block_reason=excluded.block_reason, block_detail=excluded.block_detail, last_fault=excluded.last_fault, " +
            "last_status=excluded.last_status, ended_utc_ms=excluded.ended_utc_ms, host=excluded.host;", tx);
        BindTransfer(cmd, row);
        cmd.ExecuteNonQuery();
    }

    /// <summary>The 2 s batch (plan §10): one prepared UPDATE per dirty row, resume point and reason together. The file
    /// was flushed before <paramref name="durableBytes"/> was taken (plan §6.2 step 7).</summary>
    public void SaveProgress(SqliteTransaction tx, string transferId, long durableBytes, BlockReason reason, string reasonDetail)
        => Bind("UPDATE transfers SET durable_bytes=$durable, block_reason=$reason, block_detail=$detail WHERE transfer_id=$id;", tx)
            .WithValue("$id", transferId).WithValue("$durable", durableBytes).WithValue("$reason", (long)reason)
            .WithValue("$detail", reasonDetail).ExecuteNonQuery();

    /// <summary>The guarded completion (plan §2.2): the engine's UPDATE only matches the run that is committing, then
    /// <paramref name="onCompleting"/> (TransferOptions.OnCompleting) runs in the same transaction. False: roll back the
    /// whole Write (another run owns the row, or the offline manager refused). <paramref name="deleteRow"/>: a provider
    /// whose files do not count against the quota (packs) leaves no Done row.</summary>
    public bool Complete(SqliteTransaction tx, TransferRequest request, string runId, in CommitResult result, long nowUtcMs,
        bool deleteRow, Func<SqliteConnection, SqliteTransaction, TransferRequest, CommitResult, bool>? onCompleting)
    {
        int changed = Bind("UPDATE transfers SET state=3, run_id=NULL, stored_bytes=$stored, final_path=$final, reserved_bytes=0, " +
                           "block_reason=0, block_detail='', ended_utc_ms=$now WHERE transfer_id=$id AND run_id=$run AND state=2;", tx)
            .WithValue("$id", request.Id.Value).WithValue("$run", runId).WithValue("$stored", result.StoredBytes)
            .WithValue("$final", result.FinalPath).WithValue("$now", nowUtcMs).ExecuteNonQuery();
        if (changed != 1) return false;
        if (onCompleting is not null && !onCompleting(_conn!, tx, request, result)) return false;
        if (deleteRow) DeleteTransfer(tx, request.Id.Value);
        return true;
    }

    /// <summary>Cancel, Forget, a Done pack row. Its sources go with it (ON DELETE CASCADE).</summary>
    public bool DeleteTransfer(SqliteTransaction tx, string transferId)
        => Bind("DELETE FROM transfers WHERE transfer_id=$id;", tx).WithValue("$id", transferId).ExecuteNonQuery() == 1;

    const string TransferColumns =
        "transfer_id, provider_id, group_id, root_id, label, payload, class, gate_override, state, seq, boost, length, hash_kind, " +
        "hash_hex, plan_stamp, durable_bytes, reserved_bytes, stored_bytes, final_path, run_id, attempts_server, attempts_local, " +
        "hash_failures, retry_at_utc_ms, retry_delay_ms, block_reason, block_detail, last_fault, last_status, created_utc_ms, ended_utc_ms, host";

    const string TransferValues =
        "$id, $provider, $group, $root, $label, $payload, $class, $override, $state, $seq, $boost, $length, $hash_kind, " +
        "$hash_hex, $stamp, $durable, $reserved, $stored, $final, $run, $attempts_server, $attempts_local, " +
        "$hash_failures, $retry_at, $retry_delay, $reason, $detail, $fault, $status, $created, $ended, $host";

    static void BindTransfer(SqliteCommand cmd, StoredTransfer t)
    {
        Set(cmd, "$id", t.TransferId); Set(cmd, "$provider", t.ProviderId); Set(cmd, "$group", t.GroupId); Set(cmd, "$root", t.RootId);
        Set(cmd, "$label", t.Label); Set(cmd, "$payload", t.Payload); Set(cmd, "$class", (long)t.Class); Set(cmd, "$override", (long)t.Override);
        Set(cmd, "$state", (long)t.State); Set(cmd, "$seq", t.Seq); Set(cmd, "$boost", t.Boost); Set(cmd, "$length", t.Length);
        Set(cmd, "$hash_kind", (long)t.HashKind); Set(cmd, "$hash_hex", t.HashHex); Set(cmd, "$stamp", t.PlanStamp);
        Set(cmd, "$durable", t.DurableBytes); Set(cmd, "$reserved", t.ReservedBytes); Set(cmd, "$stored", t.StoredBytes);
        Set(cmd, "$final", t.FinalPath); Set(cmd, "$run", t.RunId); Set(cmd, "$attempts_server", (long)t.AttemptsServer);
        Set(cmd, "$attempts_local", (long)t.AttemptsLocal); Set(cmd, "$hash_failures", (long)t.HashFailures);
        Set(cmd, "$retry_at", t.RetryAtUtcMs); Set(cmd, "$retry_delay", t.RetryDelayMs); Set(cmd, "$reason", (long)t.BlockReason);
        Set(cmd, "$detail", t.BlockDetail); Set(cmd, "$fault", (long)t.LastFault); Set(cmd, "$status", (long)t.LastStatus);
        Set(cmd, "$created", t.CreatedUtcMs); Set(cmd, "$ended", t.EndedUtcMs); Set(cmd, "$host", t.Host);
    }

    // ── sources ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The validators of a source's first response ("at once"), and its ranged progress.</summary>
    public void SaveSource(SqliteTransaction tx, in StoredSource s)
        => Bind("INSERT INTO transfer_sources(transfer_id, ordinal, \"offset\", length, etag, last_modified, accepts_ranges, durable_bytes) " +
                "VALUES($id, $ordinal, $offset, $length, $etag, $modified, $ranges, $durable) ON CONFLICT(transfer_id, ordinal) DO UPDATE SET " +
                "\"offset\"=excluded.\"offset\", length=excluded.length, etag=excluded.etag, last_modified=excluded.last_modified, " +
                "accepts_ranges=excluded.accepts_ranges, durable_bytes=excluded.durable_bytes;", tx)
            .WithValue("$id", s.TransferId).WithValue("$ordinal", (long)s.Ordinal).WithValue("$offset", s.Offset)
            .WithValue("$length", s.Length).WithValue("$etag", s.ETag).WithValue("$modified", s.LastModified)
            .WithValue("$ranges", (long)s.AcceptsRanges).WithValue("$durable", s.DurableBytes).ExecuteNonQuery();

    /// <summary>A changed plan (PlanChanged): the stored validators belong to the old file.</summary>
    public void DeleteSources(SqliteTransaction tx, string transferId)
        => Bind("DELETE FROM transfer_sources WHERE transfer_id=$id;", tx).WithValue("$id", transferId).ExecuteNonQuery();

    // ── the log ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Append one event; every 32nd insert trims to the last 500 in the same transaction. Returns its seq.</summary>
    public long AppendLog(SqliteTransaction tx, in StoredLogEntry e)
    {
        long seq = Convert.ToInt64(Bind(
                "INSERT INTO transfer_log(at_utc_ms, transfer_id, provider_id, label, host, event, fault, status, reason, bytes, ms, detail) " +
                "VALUES($at, $id, $provider, $label, $host, $event, $fault, $status, $reason, $bytes, $ms, $detail) RETURNING seq;", tx)
            .WithValue("$at", e.AtUtcMs).WithValue("$id", e.TransferId).WithValue("$provider", e.ProviderId).WithValue("$label", e.Label)
            .WithValue("$host", e.Host).WithValue("$event", (long)e.Event).WithValue("$fault", (long)e.Fault).WithValue("$status", (long)e.Status)
            .WithValue("$reason", (long)e.Reason).WithValue("$bytes", e.Bytes).WithValue("$ms", e.Ms).WithValue("$detail", e.Detail)
            .ExecuteScalar(), CultureInfo.InvariantCulture);
        if (++_logInserts % LogTrimEvery == 0)
            Bind("DELETE FROM transfer_log WHERE seq <= (SELECT MAX(seq) FROM transfer_log) - $keep;", tx).WithValue("$keep", LogKeep).ExecuteNonQuery();
        return seq;
    }

    /// <summary>The page's "Clear" on the issues list.</summary>
    public void ClearLog(SqliteTransaction tx) => Bind("DELETE FROM transfer_log;", tx).ExecuteNonQuery();

    // ── host stats ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Upsert one host (in the 2 s batch) and keep the 64 most recently updated.</summary>
    public void SaveHostStats(SqliteTransaction tx, in StoredHostStats h)
    {
        Bind("INSERT INTO host_stats(host, updated_utc_ms, rate_bps, window_limit, rtt_ms, requests, faults, throttles, ranges_ok) " +
             "VALUES($host, $at, $rate, $limit, $rtt, $requests, $faults, $throttles, $ranges) ON CONFLICT(host) DO UPDATE SET " +
             "updated_utc_ms=excluded.updated_utc_ms, rate_bps=excluded.rate_bps, window_limit=excluded.window_limit, rtt_ms=excluded.rtt_ms, " +
             "requests=excluded.requests, faults=excluded.faults, throttles=excluded.throttles, ranges_ok=excluded.ranges_ok;", tx)
            .WithValue("$host", h.Host).WithValue("$at", h.UpdatedUtcMs).WithValue("$rate", h.RateBps).WithValue("$limit", (long)h.WindowLimit)
            .WithValue("$rtt", (long)h.RttMs).WithValue("$requests", h.Requests).WithValue("$faults", h.Faults)
            .WithValue("$throttles", h.Throttles).WithValue("$ranges", (long)h.RangesOk).ExecuteNonQuery();
        Bind("DELETE FROM host_stats WHERE host NOT IN (SELECT host FROM host_stats ORDER BY updated_utc_ms DESC LIMIT $keep);", tx)
            .WithValue("$keep", HostsKeep).ExecuteNonQuery();
    }

    // ── root moves (plan §8.4) ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Start a move job. Returns its move_id.</summary>
    public long InsertRootMove(SqliteTransaction tx, in StoredRootMove m)
        => Convert.ToInt64(Bind("INSERT INTO root_moves(root_id, from_path, to_path, mode, state, cursor, files_done, bytes_done, bytes_total, error) " +
                                "VALUES($root, $from, $to, $mode, $state, $cursor, $files, $bytes, $total, $error) RETURNING move_id;", tx)
            .WithValue("$root", m.RootId).WithValue("$from", m.FromPath).WithValue("$to", m.ToPath).WithValue("$mode", (long)m.Mode)
            .WithValue("$state", (long)m.State).WithValue("$cursor", m.Cursor).WithValue("$files", m.FilesDone)
            .WithValue("$bytes", m.BytesDone).WithValue("$total", m.BytesTotal).WithValue("$error", m.Error).ExecuteScalar(),
            CultureInfo.InvariantCulture);

    /// <summary>The cursor every 32 files or 256 MiB, and each state change. The Swap is this plus <see cref="SaveRoot"/>
    /// in ONE Write.</summary>
    public void SaveRootMove(SqliteTransaction tx, in StoredRootMove m)
        => Bind("UPDATE root_moves SET state=$state, cursor=$cursor, files_done=$files, bytes_done=$bytes, bytes_total=$total, error=$error " +
                "WHERE move_id=$move;", tx)
            .WithValue("$move", m.MoveId).WithValue("$state", (long)m.State).WithValue("$cursor", m.Cursor).WithValue("$files", m.FilesDone)
            .WithValue("$bytes", m.BytesDone).WithValue("$total", m.BytesTotal).WithValue("$error", m.Error).ExecuteNonQuery();
}

/// <summary>Chained parameter binding for <see cref="OfflineDb"/>'s prepared commands.</summary>
internal static class OfflineDbCommandExtensions
{
    public static SqliteCommand WithValue(this SqliteCommand cmd, string name, object? value)
    {
        cmd.Parameters[name].Value = value ?? DBNull.Value;
        return cmd;
    }
}
