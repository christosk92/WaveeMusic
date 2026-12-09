// ── Transfers/Transfers.Worker.cs ────────────────────────────────────────────────────────────────────────────────────
// TransferWorker, TransferRun, TransferRunKit, TransferRunOutcome, TransferRunNote, TransferRunEnd, TransferRunStop
//
// Role: ENGINE, the worker (plan offline-transfer-engine-implementation.md §6.2 steps 1 and 3-10, §6.3, §6.4, §6.5, the
// read loop of §5.3, the fault table of §7, the commit contract of §3.2, the ticket of §3.4, the Committing rows of §9.1)
//
//   scheduler      (Transfers.Engine.cs, WP-6) builds one TransferRun per run of one row and starts ONE of:
//                    TransferWorker.StartPlan(run)      step 1: ask the provider, check the plan's rules (§3.1), compare it
//                                                       with the row's stored facts. Ends Planned (Outcome.Plan,
//                                                       Outcome.PlanChanged) or Faulted. The scheduler then reserves
//                                                       (step 2, DiskBook.TryReserve: scheduler thread), admits the host and
//                                                       starts the transfer with the plan.
//                    TransferWorker.StartRun(run)       steps 3-10 with run.Plan set: open or resume the staged file, size
//                                                       it, rebuild the hash, request each source from the durable point,
//                                                       read, pace, hash, write, flush, verify, commit. A ProviderManaged
//                                                       plan runs through the ticket instead.
//                    TransferWorker.StartRecovery(run)  §9.1 step 3: a row found Committing at start.
//                  It stops a run with run.Stop(reason, kind) and never waits on it; Shutdown awaits the returned tasks
//                  against its own deadline.
//   worker (pool)  touches the staged file, the run's own figures (Received, Position, Durable, Phase: any-thread reads),
//                  the HashShelf, and exactly two statements of offline.db: the Committing mark and the completion
//                  transaction, because they must bracket the provider's commit (a worker event could reach the database
//                  after the commit it guards). Everything else leaves as events into the scheduler's inbox (Durable,
//                  Phase, Validators, RunEnded). The run object is the truth: an event is a wake-up a full inbox may
//                  drop, and the scheduler's next pass reads the run.
//
// Nothing here posts to the UI, reads a signal, names a provider, or touches a scheduler-thread ledger (DiskBook,
// TransferHosts): what those need is in the outcome.

using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.Win32.SafeHandles;

namespace Wavee;

// ══ the run's vocabulary ═════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>Why the scheduler stopped a run (<see cref="TransferRun.Stop"/>).</summary>
internal enum TransferRunStop : byte
{
    None,
    /// <summary>A gate closed, a park for a higher class or a smaller host window, a pause: staged bytes and the live
    /// hash are kept; the row returns to Queued with the reason.</summary>
    Hold,
    /// <summary>Cancel, CancelGroup, Forget: the row goes away, so the worker deletes the staged file.</summary>
    Discard,
    /// <summary>PowerSession.Suspending (plan §9.2): as Hold.</summary>
    Suspend,
    /// <summary>Transfers.Shutdown (plan §9.4): as Hold, against the 1.5 s deadline.</summary>
    Shutdown,
}

/// <summary>How a run ended (<see cref="TransferRunOutcome.Kind"/>).</summary>
internal enum TransferRunEnd : byte
{
    /// <summary>The plan step: <see cref="TransferRunOutcome.Plan"/> is the checked plan.</summary>
    Planned,
    /// <summary>The provider holds the file. <see cref="TransferRunOutcome.Completed"/>: the completion transaction committed.</summary>
    Committed,
    /// <summary>The scheduler stopped it (<see cref="TransferRunOutcome.StopKind"/>, <see cref="TransferRunOutcome.StopReason"/>). Not
    /// an attempt.</summary>
    Stopped,
    /// <summary><see cref="TransferRunOutcome.Fault"/> says why (plan §7).</summary>
    Faulted,
    /// <summary>A replan inside the run described another file (stamp, length, digest or sources): <see cref="TransferRunOutcome.Plan"/>
    /// is the new plan, the staged bytes are stale (Durable 0). PlanChanged: logged, not an attempt; start again.</summary>
    PlanChanged,
    /// <summary>Recovery found neither the provider's file nor a staged file that verifies: start again from 0.</summary>
    Requeued,
    /// <summary>At the Committing mark the row was no longer this run's (cancelled meanwhile). Nothing was committed.</summary>
    Superseded,
}

/// <summary>Something a run met and went on from (RangeIgnored, ValidatorChanged, RangeNotSatisfiable, a replan, a
/// connect fault answered by a mirror, a part cut back on a cold resume). The scheduler logs each and feeds the host's
/// figures (<see cref="Host"/>: host only, never a path or a query).</summary>
/// <param name="Offset">The file offset the run was at.</param>
internal readonly record struct TransferRunNote(TransferFault Fault, int Status, string Host, long Offset, string Detail, bool TimedOut);

/// <summary>What one run did, for the scheduler to settle the row (state, counters, backoff, the reservation, the host,
/// the log). Immutable.
/// <para>The scheduler's part, in short: <see cref="Counter"/> says which attempt counter grows (§4.4; a run whose
/// <see cref="Progressed"/> is true resets the server and local counters first); <see cref="TransferRules.GivesUp"/>
/// and <see cref="Final"/> say Failed; <see cref="TransferHosts.Faulted"/> takes <see cref="HostKey"/>, <see cref="Fault"/>,
/// <see cref="TimedOut"/>, <see cref="Status"/> and <see cref="RetryAfterSeconds"/>; <see cref="Answered"/> is
/// <see cref="TransferHosts.Answered"/>; DiskFull is <see cref="DiskBook.OnDiskFull"/>, VolumeGone
/// <see cref="DiskBook.OnVolumeGone"/>, Auth the provider's Auth gate; Committed is <see cref="DiskBook.Commit"/>, every
/// other end <see cref="DiskBook.Release"/>.</para></summary>
internal sealed record TransferRunOutcome
{
    public required long RunId { get; init; }
    public required TransferRunEnd Kind { get; init; }
    public TransferFault Fault { get; init; }
    /// <summary>The HTTP status of the answer that ended the run; 0 when none did (a socket fault, a disk fault).</summary>
    public int Status { get; init; }
    public int RetryAfterSeconds { get; init; }
    /// <summary>One of the engine's own timers fired (headers, idle, connect): <see cref="TransferRules.Halves"/>.</summary>
    public bool TimedOut { get; init; }
    /// <summary>Words for the log and the row's detail. Never a URL, a header or a query.</summary>
    public string Detail { get; init; } = "";
    /// <summary>IdnHost:Port of the last request; "" before any.</summary>
    public string HostKey { get; init; } = "";
    /// <summary>At least one body byte arrived this run (§7: Reset and EarlyEnd count only when none did).</summary>
    public bool ByteArrived { get; init; }
    /// <summary>The same fault came back after the one replan the table allows (the "first time" rows of §7).</summary>
    public bool Again { get; init; }
    /// <summary>A person must act: Gone, ClientError or LengthMismatch after the replan, PathTooLong, CommitRejected.</summary>
    public bool Final { get; init; }
    /// <summary>A source's 2xx answer was read: the host's line works (the breaker closes).</summary>
    public bool Answered { get; init; }
    /// <summary>durable_bytes when the run began.</summary>
    public long StartDurable { get; init; }
    /// <summary>durable_bytes now: flushed AND to be recorded. 0 after a deleted or stale staged file.</summary>
    public long Durable { get; init; }
    /// <summary>Source bytes kept this run.</summary>
    public long Received { get; init; }
    /// <summary>PartHashMismatch: the source whose part failed (Durable is its offset). -1 otherwise.</summary>
    public int FailedPart { get; init; } = -1;
    /// <summary>Planned and PlanChanged: the plan.</summary>
    public TransferPlan? Plan { get; init; }
    /// <summary>Planned: the plan describes another file than the row's stored facts (§6.2 step 1). The scheduler deletes
    /// the sources, zeroes durable_bytes, stores the new facts and logs PlanChanged; the staged file is resized by the
    /// next run.</summary>
    public bool PlanChanged { get; init; }
    /// <summary>Committed: the provider's answer.</summary>
    public CommitResult Commit { get; init; }
    /// <summary>Committed: the completion transaction (the engine's guarded UPDATE plus TransferOptions.OnCompleting)
    /// committed. False: it rolled back (the row was not this run's, or the offline manager refused); the provider holds
    /// the file all the same.</summary>
    public bool Completed { get; init; }
    /// <summary>The staged file was deleted by this run (HashMismatch, CommitCorrupt, CommitRejected, Discard, recovery).</summary>
    public bool StagedDeleted { get; init; }
    /// <summary>The file was checked by length and validators only (the provider allows unverified): the done line says
    /// "unverified".</summary>
    public bool Unverified { get; init; }
    /// <summary>The digest was SHA-1 or MD5: the done line says "weak".</summary>
    public bool Weak { get; init; }
    public TransferRunStop StopKind { get; init; }
    public BlockReason StopReason { get; init; }
    public IReadOnlyList<TransferRunNote> Notes { get; init; } = [];
    /// <summary>Wall time of the run.</summary>
    public long Ms { get; init; }

    /// <summary>The attempt counter this end grows (§4.4). None for Planned, Committed, Stopped, PlanChanged, Requeued.</summary>
    public FaultCounter Counter => Kind == TransferRunEnd.Faulted ? TransferRules.Counts(Fault, ByteArrived, Again) : FaultCounter.None;

    /// <summary>The run moved the resume point forward by 1 MiB or more: the server and local counters reset.</summary>
    public bool Progressed => Durable - StartDurable >= TransferRules.ProgressReset;
}

/// <summary>The engine's services every run shares. Built once by the scheduler; <see cref="Db"/> is the open database
/// (null: no database, so the commit path records nothing).</summary>
internal sealed record TransferRunKit
{
    public required TransferOptions Options { get; init; }
    public required TransferPacer Pacer { get; init; }
    public required TransferClients Clients { get; init; }
    public required HashShelf Shelf { get; init; }
    public OfflineDb? Db { get; init; }
}

// ══ one run of one transfer: the scheduler's handle ══════════════════════════════════════════════════════════════════

/// <summary>One run of one transfer. The scheduler builds it (the inputs), the worker fills the live figures and the
/// outcome, and the scheduler samples and settles it. Any thread reads the figures.</summary>
internal sealed class TransferRun
{
    // ── inputs: fixed for the run ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Unique in the process; the row's <c>run_id</c> is <see cref="RunKey"/>, written with the Active state
    /// BEFORE the run starts (the Committing mark and the completion match it).</summary>
    public required long RunId { get; init; }
    public required TransferRequest Request { get; init; }
    public required ITransferProvider Provider { get; init; }
    /// <summary>The row as stored when the run began: durable_bytes, the stored plan facts (stamp, length, digest),
    /// stored_bytes and final_path for recovery.</summary>
    public required StoredTransfer Row { get; init; }
    /// <summary>The root's live path at admission.</summary>
    public required string RootPath { get; init; }
    public required TransferRunKit Kit { get; init; }
    /// <summary>StartRun: the plan the plan step returned. null for StartPlan and StartRecovery.</summary>
    public TransferPlan? Plan { get; init; }
    /// <summary>The row's stored transfer_sources (validators by ordinal). A stored source whose offset or length does
    /// not match the plan's is ignored.</summary>
    public IReadOnlyList<StoredSource> Sources { get; init; } = [];
    /// <summary>The host the run was admitted on (TransferHosts.Get of the first source's URL). Its Note* counters take
    /// this run's requests, headers times and bytes; a mirror on another host is not counted.</summary>
    public TransferHost? Host { get; init; }
    /// <summary>The volume of the run's claim (DiskClaim.Volume): <see cref="VolumeLedger.AddWritten"/> after each write.</summary>
    public VolumeLedger? Volume { get; init; }
    /// <summary>A managed run's <see cref="ITransferTicket.Reserve"/>: the scheduler resizes the claim
    /// (<see cref="DiskBook.Resize"/>) on ITS thread and answers. null: always true.</summary>
    public Func<TransferRun, long, bool>? Resize { get; init; }

    string? _runKey;
    /// <summary>The <c>run_id</c> column's text.</summary>
    public string RunKey => _runKey ??= RunId.ToString(CultureInfo.InvariantCulture);

    // ── control: scheduler → worker ──────────────────────────────────────────────────────────────────────────────────

    readonly CancellationTokenSource _stop = new();
    int _stopKind, _stopReason;

    /// <summary>Cancelled by <see cref="Stop"/>. Never by anything else.</summary>
    public CancellationToken Token => _stop.Token;
    public TransferRunStop StopKind => (TransferRunStop)Volatile.Read(ref _stopKind);
    public BlockReason StopReason => (BlockReason)Volatile.Read(ref _stopReason);

    /// <summary>Any thread. Stop the run: it writes the block in hand, flushes, records the resume point and ends Stopped
    /// (§4.2 "a closing gate stops a running transfer", §9.2, §9.4). A commit already in flight is not interrupted. A
    /// later Discard upgrades an earlier Hold (a Cancel after a pause).</summary>
    public void Stop(BlockReason reason, TransferRunStop kind = TransferRunStop.Hold)
    {
        if (kind == TransferRunStop.None) kind = TransferRunStop.Hold;
        if (Volatile.Read(ref _stopKind) == 0 || kind == TransferRunStop.Discard)
        {
            Volatile.Write(ref _stopReason, (int)reason);
            Volatile.Write(ref _stopKind, (int)kind);
        }
        try { _stop.Cancel(); }
        catch (ObjectDisposedException) { }
        catch (AggregateException) { }                               // a registration threw: the token is cancelled all the same
    }

    // ── live figures: worker → any thread ────────────────────────────────────────────────────────────────────────────

    TransferWire? _wire;
    long _received, _position, _durable = -1;
    int _phase, _sized;
    TransferRunOutcome? _outcome;
    readonly Queue<StoredSource> _validators = new();

    /// <summary>Source bytes kept this run. The one counter the scheduler samples at 4 Hz for the meter.</summary>
    public long Received => (Volatile.Read(ref _wire)?.Received ?? 0) + Volatile.Read(ref _received);

    /// <summary>The file offset bytes have arrived up to (written or in the block in hand): the row's done bytes.</summary>
    public long Position => Volatile.Read(ref _position);

    /// <summary>The resume point: flushed to the disk. -1 before the run read it.</summary>
    public long Durable => Volatile.Read(ref _durable);

    /// <summary>The plan's length; -1 unknown.</summary>
    public long Total => Plan?.Length ?? Row.Length;

    public TransferPhase Phase => (TransferPhase)Volatile.Read(ref _phase);

    /// <summary>The outcome once the run ended; null while it runs.</summary>
    public TransferRunOutcome? Outcome => Volatile.Read(ref _outcome);
    public bool Ended => Outcome is not null;

    /// <summary>True once, after the staged file got its size (step 4): the scheduler calls
    /// <see cref="DiskBook.OnSized"/> for the run's claim.</summary>
    public bool TakeSized() => Interlocked.CompareExchange(ref _sized, 2, 1) == 1;

    /// <summary>Validators whose event a full inbox refused (the event's Ref carries the same row when it is taken).
    /// Drain when a run ends.</summary>
    public int TakeValidators(List<StoredSource> into)
    {
        lock (_validators)
        {
            int n = _validators.Count;
            while (_validators.Count > 0) into.Add(_validators.Dequeue());
            return n;
        }
    }

    internal void AttachWire(TransferWire wire) => Volatile.Write(ref _wire, wire);
    internal void AddReceived(long bytes) => Interlocked.Add(ref _received, bytes);
    internal void SetPosition(long position) => Volatile.Write(ref _position, position);
    internal void MarkSized() => Interlocked.CompareExchange(ref _sized, 1, 0);

    /// <summary>The resume point the run starts from: no event (the scheduler stored it).</summary>
    internal void SeedDurable(long durable)
    {
        Volatile.Write(ref _durable, durable);
        Volatile.Write(ref _position, durable);
    }

    internal void SetDurable(long durable)
    {
        Volatile.Write(ref _durable, durable);
        Send(Transfers.CmdKind.Durable, durable);
    }

    internal void SetPhase(TransferPhase phase)
    {
        if (Interlocked.Exchange(ref _phase, (int)phase) != (int)phase) Send(Transfers.CmdKind.Phase, (long)phase);
    }

    internal void KeepValidators(in StoredSource source)
    {
        if (Send(Transfers.CmdKind.Validators, source.Ordinal, source)) return;
        lock (_validators) _validators.Enqueue(source);
    }

    /// <summary>Once: the outcome, then the RunEnded wake-up.</summary>
    internal void End(TransferRunOutcome outcome)
    {
        if (Interlocked.CompareExchange(ref _outcome, outcome, null) is not null) return;
        Send(Transfers.CmdKind.RunEnded, 0, outcome);
    }

    bool Send(Transfers.CmdKind kind, long a, object? payload = null)
        => Transfers.TrySendEvent(new Transfers.Cmd(kind, Request.Id, Request.GroupId, a, RunId, payload));
}

// ══ the worker ═══════════════════════════════════════════════════════════════════════════════════════════════════════

internal static class TransferWorker
{
    /// <summary>A signed URL is replanned this long before it stops working (§3.1 SourceUrl.ExpiresUtc).</summary>
    static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(60);
    /// <summary>The block in hand is written after this long with bytes in it, full or not (§5.3).</summary>
    const long BlockHoldMs = 250;
    /// <summary>Replans for a near expiry within one run; then the request goes out as it is.</summary>
    const int MaxExpiryReplans = 3;
    /// <summary>Object changes answered within one run; the next one ends it as ValidatorChanged.</summary>
    const int MaxValidatorChanges = 2;

    /// <summary>A placeholder for the runs that carry no plan (the plan step, recovery).</summary>
    static readonly TransferPlan NoPlan = new() { Length = -1, Integrity = Integrity.None, Sources = [] };

    // ── the scheduler's three doors ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Step 1 on the thread pool. The returned task never faults; the result is <see cref="TransferRun.Outcome"/>.</summary>
    public static Task StartPlan(TransferRun run) => Task.Run(() => new Job(run).PlanAsync());

    /// <summary>Steps 3-10 on the thread pool, with <see cref="TransferRun.Plan"/> set. Never faults.</summary>
    public static Task StartRun(TransferRun run)
    {
        if (run.Plan is null) throw new ArgumentException("StartRun needs the plan the plan step returned", nameof(run));
        return Task.Run(() => new Job(run).RunAsync());
    }

    /// <summary>§9.1 step 3, a row found Committing: the provider already holds the file (finish the row), or the staged
    /// file is complete and verifies (commit it), or neither (Requeued from 0). Never faults.</summary>
    public static Task StartRecovery(TransferRun run) => Task.Run(() => new Job(run).RecoverAsync());

    // ── plan rules (§3.1) ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>null when <paramref name="plan"/> keeps the rules the engine enforces before using a plan; otherwise the
    /// rule it broke (a PlanFailed detail: a provider bug).</summary>
    public static string? Validate(TransferPlan? plan, TransferProviderFacts facts)
    {
        if (plan is null) return "the provider returned no plan";
        if (plan.Kind == TransferPlanKind.ProviderManaged) return null;            // the provider moves the bytes itself
        IReadOnlyList<SourceUrl>? sources = plan.Sources;
        if (sources is null || sources.Count == 0) return "the plan has no source";
        if (plan.Length < -1) return "the plan's length is negative";
        long at = 0;
        bool everyPart = true;
        for (int i = 0; i < sources.Count; i++)
        {
            SourceUrl? s = sources[i];
            if (s?.Url is not { IsAbsoluteUri: true } url || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp))
                return string.Create(CultureInfo.InvariantCulture, $"source {i} has no http(s) URL");
            if (s.Offset != at) return string.Create(CultureInfo.InvariantCulture, $"source {i} starts at {s.Offset}, expected {at}");
            if (s.Length < 0)
            {
                if (s.Length != -1 || sources.Count != 1 || plan.Length != -1) return string.Create(CultureInfo.InvariantCulture, $"source {i} has no length");
            }
            else at += s.Length;
            everyPart &= s.Part.IsSet;
        }
        if (plan.Length >= 0 && at != plan.Length) return string.Create(CultureInfo.InvariantCulture, $"the sources cover {at} bytes, the plan says {plan.Length}");
        if (plan.Length < 0 && sources[0].Length >= 0) return "the plan's length is unknown but its source's is not";
        if (!plan.Integrity.IsSet && !everyPart && !facts.AllowsUnverified) return "the plan carries no digest";
        return null;
    }

    /// <summary>The two plans describe the same file: kind, length, digest, stamp and every source's slice and part
    /// digest. URLs, headers and expiry may differ (a replan for a fresh signature).</summary>
    public static bool SameFile(TransferPlan a, TransferPlan b)
    {
        if (a.Kind != b.Kind || a.Length != b.Length || a.Integrity != b.Integrity
            || !string.Equals(a.Stamp, b.Stamp, StringComparison.Ordinal) || a.Sources.Count != b.Sources.Count) return false;
        for (int i = 0; i < a.Sources.Count; i++)
        {
            SourceUrl x = a.Sources[i], y = b.Sources[i];
            if (x.Offset != y.Offset || x.Length != y.Length || x.Part != y.Part) return false;
        }
        return true;
    }

    /// <summary>§6.2 step 1: the plan describes another file than the row's stored facts. A row never planned before (no
    /// stamp, no digest) has no facts to differ from, unless it already holds staged bytes of another length.</summary>
    public static bool PlanChanged(TransferPlan plan, StoredTransfer row)
    {
        bool planned = row.PlanStamp.Length > 0 || row.HashKind != HashKind.None;
        if (!planned) return row.DurableBytes > 0 && row.Length != plan.Length;
        return !string.Equals(plan.Stamp, row.PlanStamp, StringComparison.Ordinal) || plan.Length != row.Length
            || plan.Integrity.Kind != row.HashKind
            || !string.Equals(plan.Integrity.Hex ?? "", row.HashHex, StringComparison.OrdinalIgnoreCase);
    }

    // ══ one job: the working state of one run ════════════════════════════════════════════════════════════════════════

    /// <summary>The worker's state for one run. Lives on the thread pool; one awaited path at a time, so no field needs
    /// a lock. The run object carries what other threads read.</summary>
    sealed class Job
    {
        readonly TransferRun _run;
        readonly TransferRunKit _kit;
        readonly TransferOptions _o;
        readonly TransferId _id;
        readonly long _started = Stopwatch.GetTimestamp();
        readonly long _startDurable;
        readonly Func<TransferId, long, Exception?>? _writeFault;

        TransferPlan _plan;
        SourceState[] _known = [];
        readonly string _path;
        SafeFileHandle? _handle;
        TransferClients.Lease? _lease;
        TransferWire? _wire;
        byte[]? _block;

        // the write path: block [0, _fill) belongs at file offset _blockStart; everything before _blockStart is written
        int _fill;
        long _blockStart, _durable, _hashedTo;
        long _blockTicks, _flushTicks;

        // hashing: _whole covers [0, _hashedTo); _part covers [source(_partIndex).Offset, _hashedTo)
        IncrementalHash? _whole, _part;
        int _partIndex = -1;

        // what the outcome reports
        List<TransferRunNote>? _notes;
        string _hostKey = "";
        int _status;
        bool _byteArrived, _answered, _stagedDeleted;
        ulong _replanned;                                            // one bit per TransferFault: its one replan is spent
        int _expiryReplans, _validatorChanges;

        public Job(TransferRun run)
        {
            _run = run;
            _kit = run.Kit;
            _o = run.Kit.Options;
            _id = run.Request.Id;
            _plan = run.Plan ?? NoPlan;
            _startDurable = Math.Max(0, run.Row.DurableBytes);
            _durable = _startDurable;
            _writeFault = run.Provider.Facts.WriteFault;
            _path = TransferDisk.StagedPath(run.RootPath, _id);
        }

        long Position => _blockStart + _fill;

        // ══ step 1: the plan ═════════════════════════════════════════════════════════════════════════════════════════

        public async Task PlanAsync()
        {
            TransferRunOutcome outcome;
            try
            {
                _run.SeedDurable(_durable);
                PlanAnswer a = await AskPlanAsync().ConfigureAwait(false);
                if (a.Fault == TransferFault.Cancelled) outcome = Make(TransferRunEnd.Stopped);
                else if (a.Plan is null)
                    outcome = Make(TransferRunEnd.Faulted) with
                    {
                        Fault = a.Fault, Detail = a.Detail, RetryAfterSeconds = a.RetryAfterSeconds,
                        Final = TransferRules.IsFinal(a.Fault),                   // the provider says Gone: its plan IS the replan
                    };
                else outcome = Make(TransferRunEnd.Planned) with { Plan = a.Plan, PlanChanged = PlanChanged(a.Plan, _run.Row) };
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                outcome = Make(TransferRunEnd.Faulted) with { Fault = TransferFault.Unknown, Detail = DetailOf(ex) };
            }
            _run.End(outcome);
        }

        readonly record struct PlanAnswer(TransferPlan? Plan, TransferFault Fault, string Detail, int RetryAfterSeconds);

        /// <summary>Ask the provider and check the rules. A TransferFaultException is the provider's own verdict; anything
        /// else it throws is PlanFailed (a provider bug, the log says which type). Fault Cancelled: our stop.</summary>
        async ValueTask<PlanAnswer> AskPlanAsync()
        {
            CancellationToken ct = _run.Token;
            if (ct.IsCancellationRequested) return new PlanAnswer(null, TransferFault.Cancelled, "", 0);
            TransferPlan? plan;
            try { plan = await _run.Provider.PlanTransferAsync(_run.Request, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new PlanAnswer(null, TransferFault.Cancelled, "", 0); }
            catch (TransferFaultException tf) { return new PlanAnswer(null, tf.Fault, tf.Message, tf.RetryAfterSeconds); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return new PlanAnswer(null, TransferFault.PlanFailed, "the provider's plan threw " + ex.GetType().Name, 0);
            }
            string? broken = Validate(plan, _run.Provider.Facts);
            return broken is null ? new PlanAnswer(plan, TransferFault.None, "", 0) : new PlanAnswer(null, TransferFault.PlanFailed, broken, 0);
        }

        // ══ steps 3-10: the transfer ═════════════════════════════════════════════════════════════════════════════════

        public async Task RunAsync()
        {
            TransferRunOutcome outcome;
            try { outcome = await RunCoreAsync().ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A fault outside every handler below (a bug in this file): end the run as Unknown, never leave it open.
                Log.Warn(TransferDisk.LogCategory, "transfers.worker " + _id + " ended by " + ex.GetType().Name, ex);
                outcome = Make(TransferRunEnd.Faulted) with { Fault = TransferFault.Unknown, Detail = DetailOf(ex) };
            }
            finally { Cleanup(); }
            _run.End(outcome);
        }

        async ValueTask<TransferRunOutcome> RunCoreAsync()
        {
            CancellationToken ct = _run.Token;
            _run.SeedDurable(_durable);
            if (_plan.Kind == TransferPlanKind.ProviderManaged) return await ManagedAsync(ct).ConfigureAwait(false);

            try
            {
                if (ct.IsCancellationRequested) return await StopAsync().ConfigureAwait(false);
                _known = KnownValidators();
                _block = ArrayPool<byte>.Shared.Rent(TransferDisk.BlockBytes);
                _lease = _kit.Clients.Take(_run.Provider);
                _wire = new TransferWire(ct, _kit.Pacer, _o.HeadersTimeoutMs, _o.IdleTimeoutMs);
                _run.AttachWire(_wire);

                // 3. open, on the local ladder (a scanner holding the file a moment)
                _handle = await TransferDisk.OpenStagedAsync(_path, ct).ConfigureAwait(false);

                // 4. size: a known length preallocates; a replaced or truncated file resumes from 0
                long keep = TransferDisk.PrepareLength(_handle, _plan.Length, _durable);
                _run.MarkSized();
                _blockStart = _hashedTo = keep;
                _run.SetPosition(keep);
                if (keep != _durable) SetDurable(keep);

                // 5. the hash up to the resume point: the shelf (a pause in this session), else read back from the disk
                RestoreHashes();
                if (_hashedTo != _blockStart) await RewindAsync(_blockStart, ct).ConfigureAwait(false);
                _flushTicks = Stopwatch.GetTimestamp();

                // 6-8. request, receive, check parts
                _run.SetPhase(TransferPhase.Receiving);
                TransferRunOutcome? early = await ReceiveAsync(ct).ConfigureAwait(false);
                if (early is not null) return early;

                // 9-10.
                return await FinishAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                bool timedOut = false;
                TransferFault fault = _wire is { } wire ? wire.Classify(ex, out timedOut) : TransferRules.Classify(ex);
                if (fault == TransferFault.Cancelled && !ct.IsCancellationRequested) fault = TransferFault.Unknown;   // not ours
                if (fault == TransferFault.Cancelled) return await StopAsync().ConfigureAwait(false);
                string detail = fault == TransferFault.Stall && _wire is { TimerDetail.Length: > 0 } w ? w.TimerDetail : DetailOf(ex);
                int retryAfter = ex is TransferFaultException tf ? tf.RetryAfterSeconds : 0;
                return await FaultAsync(fault, 0, retryAfter, timedOut, detail, again: false).ConfigureAwait(false);
            }
        }

        /// <summary>Validators stored for each source of this plan (a stored row whose slice differs belongs to another plan).</summary>
        SourceState[] KnownValidators()
        {
            IReadOnlyList<SourceUrl> sources = _plan.Sources;
            var known = new SourceState[sources.Count];
            for (int i = 0; i < known.Length; i++) known[i] = SourceState.Unknown;
            foreach (StoredSource s in _run.Sources)
            {
                if ((uint)s.Ordinal >= (uint)known.Length) continue;
                SourceUrl src = sources[s.Ordinal];
                if (src.Offset != s.Offset || src.Length != s.Length) continue;
                known[s.Ordinal] = SourceState.FromStored(s.ETag, s.LastModified, s.AcceptsRanges);
            }
            return known;
        }

        /// <summary>§6.2 step 5: the live state of a paused transfer, kept in memory, so pause and resume read nothing back.
        /// Leaves <see cref="_hashedTo"/> unequal to the resume point when the state must be rebuilt from the disk.</summary>
        void RestoreHashes()
        {
            if (_blockStart == 0)
            {
                _kit.Shelf.Drop(_id);
                _whole = TransferDisk.NewHash(_plan.Integrity.Kind);
                _hashedTo = 0;
                return;
            }
            _hashedTo = -1;
            if (!_kit.Shelf.Take(_id, _plan.Stamp, _blockStart, out IncrementalHash? whole, out IncrementalHash? part, out int partIndex)) return;
            bool fits = (whole is not null) == _plan.Integrity.IsSet
                        && (partIndex < 0 ? part is null : partIndex < _plan.Sources.Count && _plan.Sources[partIndex].Part.IsSet && part is not null);
            if (!fits) { whole?.Dispose(); part?.Dispose(); return; }
            _whole = whole; _part = part; _partIndex = partIndex;
            _hashedTo = _blockStart;
        }

        // ── 6-8: request each source from the durable point, read, write ────────────────────────────────────────────

        async ValueTask<TransferRunOutcome?> ReceiveAsync(CancellationToken ct)
        {
            int si = SourceAt(Position), mirror = 0, lastSi = -1;
            bool after416 = false;
            while (si < _plan.Sources.Count)
            {
                if (si != lastSi) { mirror = 0; after416 = false; lastSi = si; }
                SourceUrl s = _plan.Sources[si];
                long end = s.Length >= 0 ? s.Offset + s.Length : -1;
                if (end >= 0 && Position >= end) { si++; continue; }
                if (!EnsurePart(si, s))
                {
                    await RewindAsync(s.Offset, ct).ConfigureAwait(false);     // mid-part without its running hash
                    si = SourceAt(Position);
                    continue;
                }

                // a signed URL about to stop working: ask again first (60 s before)
                if (s.ExpiresUtc is { } expires && expires - DateTimeOffset.UtcNow < ExpiryMargin && _expiryReplans < MaxExpiryReplans)
                {
                    _expiryReplans++;
                    TransferRunOutcome? replanned = await ReplanAsync(TransferFault.None, "the URL expires " + expires.ToString("O", CultureInfo.InvariantCulture)).ConfigureAwait(false);
                    if (replanned is not null) return replanned;
                    mirror = 0;
                    continue;
                }

                Uri url = mirror == 0 || mirror > s.Mirrors.Count ? s.Url : s.Mirrors[mirror - 1];
                long skip = Position - s.Offset;
                _hostKey = TransferHttp.HostKey(url);
                TransferHost? host = _run.Host is { } h && string.Equals(h.Key, _hostKey, StringComparison.Ordinal) ? h : null;

                using HttpRequestMessage request = TransferHttp.Ask(s, url, skip, in _known[si]);
                HttpResponseMessage response;
                try { response = await _wire!.SendAsync(_lease!.Http, request, host).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
                {
                    TransferFault fault = _wire!.Classify(ex, out bool timedOut);
                    string detail = fault == TransferFault.Stall ? _wire.TimerDetail : DetailOf(ex);
                    if (fault == TransferFault.Connect && mirror < s.Mirrors.Count)
                    {
                        Note(fault, 0, timedOut, detail + "; trying a mirror");                   // §7: the next mirror at once
                        mirror++;
                        continue;
                    }
                    return await FaultAsync(fault, 0, 0, timedOut, detail, again: false).ConfigureAwait(false);
                }

                using (response)
                {
                    _status = (int)response.StatusCode;
                    TransferAnswer a = TransferHttp.Judge(response, s, skip, in _known[si], _plan.BinaryBody, after416);
                    switch (a.Kind)
                    {
                        case AnswerKind.Fault:
                            if (TransferRules.ReplansOnce(a.Fault) && SpendReplan(a.Fault))
                            {
                                Note(a.Fault, a.Status, false, a.Detail);
                                TransferRunOutcome? replanned = await ReplanAsync(a.Fault, a.Detail).ConfigureAwait(false);
                                if (replanned is not null) return replanned;
                                mirror = 0;
                                continue;
                            }
                            return await FaultAsync(a.Fault, a.Status, a.RetryAfterSeconds, false, a.Detail,
                                again: TransferRules.ReplansOnce(a.Fault)).ConfigureAwait(false);

                        case AnswerKind.AskAgain:                                                    // 416: our offset is past the object
                            Note(a.Fault, a.Status, false, "416 at " + skip.ToString(CultureInfo.InvariantCulture) + "; asking again without a range");
                            _answered = true;
                            await RewindAsync(s.Offset, ct).ConfigureAwait(false);
                            int back = SourceAt(Position);
                            if (back == si) after416 = true;
                            si = back;
                            continue;

                        case AnswerKind.Restart:                                                     // the object changed (§6.3)
                        {
                            _answered = true;
                            Note(a.Fault, a.Status, false, a.Detail);
                            Keep(si, s, a.Seen);
                            if (++_validatorChanges > MaxValidatorChanges)
                                return await FaultAsync(TransferFault.ValidatorChanged, a.Status, 0, false, "the object kept changing", again: true).ConfigureAwait(false);
                            // A digest planned for the old object cannot match the new one: ask the provider at once. The
                            // same file under the same facts: restart the source; other facts: PlanChanged ends the run.
                            TransferRunOutcome? replanned = await ReplanAsync(TransferFault.ValidatorChanged, a.Detail).ConfigureAwait(false);
                            if (replanned is not null) return replanned;
                            await RewindAsync(s.Offset, ct).ConfigureAwait(false);
                            if (!a.BodyUsable || Position != s.Offset) { si = SourceAt(Position); continue; }
                            _wire!.Begin(0, a.Expect);
                            break;
                        }

                        default:                                                                     // Body
                            _answered = true;
                            if (a.Fault == TransferFault.RangeIgnored && _known[si].AcceptsRanges != 0)
                                Note(a.Fault, a.Status, false, a.Detail);                            // once per source
                            Keep(si, s, a.Seen);
                            _wire!.Begin(a.Drop, a.Expect);
                            break;
                    }

                    Stream body = await response.Content.ReadAsStreamAsync(_wire!.Token).ConfigureAwait(false);
                    await ReadBodyAsync(body).ConfigureAwait(false);
                    await WriteBlockAsync().ConfigureAwait(false);                                  // the source's last bytes
                }

                // 8. the source is complete: its part digest
                if (s.Part.IsSet && _part is not null && _partIndex == si)
                {
                    bool ok = TransferDisk.Matches(_part, s.Part, reset: false);
                    if (!ok) return PartFailed(si, s);
                    _part.Dispose(); _part = null; _partIndex = -1;
                }
                if (end < 0) break;                                                                  // an unknown length ends with its body
                si++;
            }
            return null;
        }

        /// <summary>The body into the block: 256 KiB reads (the wire's, paced), the block written when full or after
        /// 250 ms with bytes in it, a resume point every FlushBytes or FlushMs. Faults are thrown.</summary>
        async ValueTask ReadBodyAsync(Stream body)
        {
            byte[] block = _block!;
            while (true)
            {
                if (_fill == TransferDisk.BlockBytes) await WriteBlockAsync().ConfigureAwait(false);
                int n = await _wire!.ReadAsync(body, block.AsMemory(_fill, TransferDisk.BlockBytes - _fill)).ConfigureAwait(false);
                if (n <= 0) return;
                long now = Stopwatch.GetTimestamp();
                if (_fill == 0) _blockTicks = now;
                _fill += n;
                _byteArrived = true;
                _run.SetPosition(Position);
                if (_fill == TransferDisk.BlockBytes || Ms(now - _blockTicks) >= BlockHoldMs) await WriteBlockAsync().ConfigureAwait(false);
                if (_blockStart > _durable && (_blockStart - _durable >= _o.FlushBytes || Ms(now - _flushTicks) >= _o.FlushMs)) FlushDurable();
            }
        }

        /// <summary>The block in hand: hashed in write order, then one positioned write. The fixture's write seam runs first.</summary>
        [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
        async ValueTask WriteBlockAsync()
        {
            if (_fill == 0) return;
            int n = _fill;
            _whole?.AppendData(_block!, 0, n);
            _part?.AppendData(_block!, 0, n);
            _hashedTo = _hashedTo == _blockStart ? _blockStart + n : -1;                     // -1: the hash is not the file's
            if (_writeFault?.Invoke(_id, _blockStart) is { } injected) { _hashedTo = -1; throw injected; }
            try { await RandomAccess.WriteAsync(_handle!, _block.AsMemory(0, n), _blockStart, CancellationToken.None).ConfigureAwait(false); }
            catch { _hashedTo = -1; throw; }
            _run.Volume?.AddWritten(n);
            _blockStart += n;
            _fill = 0;
        }

        /// <summary>§6.2 step 7: the bytes are on the disk before the number is recorded, never the other way round.</summary>
        void FlushDurable()
        {
            TransferDisk.Flush(_handle!);
            _flushTicks = Stopwatch.GetTimestamp();
            if (_blockStart != _durable) SetDurable(_blockStart);
        }

        void SetDurable(long durable)
        {
            _durable = durable;
            _run.SetDurable(durable);
        }

        /// <summary>Back to <paramref name="target"/> (a source's start after a 416 or an object change, a part without its
        /// hash): the block in hand is dropped, the resume point lowered at once, and the hashes rebuilt from the disk
        /// (§6.2 step 5, which also checks every complete part and may cut back further).</summary>
        async ValueTask RewindAsync(long target, CancellationToken ct)
        {
            _fill = 0;
            target = Math.Clamp(target, 0, _blockStart);
            _blockStart = target;
            _hashedTo = -1;
            _run.SetPosition(target);
            if (_durable > target) SetDurable(target);
            _whole?.Dispose();
            _whole = TransferDisk.NewHash(_plan.Integrity.Kind);
            _part?.Dispose();
            _part = null;
            _partIndex = -1;
            RebuildResult r = await TransferDisk.RebuildAsync(_handle!, target, _whole, _plan.Sources, _block!, ct).ConfigureAwait(false);
            _part = r.Part;
            _partIndex = r.PartIndex;
            if (r.FailedPart >= 0)
                Note(TransferFault.PartHashMismatch, 0, false, string.Create(CultureInfo.InvariantCulture, $"part {r.FailedPart} failed its digest on the way back; cut back to {r.Durable}"));
            _blockStart = _hashedTo = r.Durable;
            _run.SetPosition(r.Durable);
            if (_durable > r.Durable) SetDurable(r.Durable);
        }

        /// <summary>The running hash of source <paramref name="si"/>'s part. False: the run is inside the part without its
        /// hash (rewind to the part's start).</summary>
        bool EnsurePart(int si, SourceUrl s)
        {
            if (!s.Part.IsSet)
            {
                if (_partIndex != si && _part is not null) { _part.Dispose(); _part = null; _partIndex = -1; }
                return true;
            }
            if (_partIndex == si && _part is not null) return true;
            if (Position != s.Offset) return false;
            _part?.Dispose();
            _part = TransferDisk.NewHash(s.Part.Kind);
            _partIndex = si;
            return true;
        }

        /// <summary>§6.2 step 8: a part's digest failed. The resume point goes back to the part's start (not 0) and the run
        /// ends; the next run plans again and rebuilds the hash from the disk.</summary>
        TransferRunOutcome PartFailed(int si, SourceUrl s)
        {
            string detail = string.Create(CultureInfo.InvariantCulture, $"part {si}: {s.Part.Kind} {s.Part.Hex} != {TransferDisk.HexOf(_part!)}");
            _part!.Dispose(); _part = null; _partIndex = -1;
            TransferDisk.Flush(_handle!);                         // the parts before it are on the disk before the number moves
            _fill = 0;
            _blockStart = s.Offset;
            _hashedTo = -1;
            _run.SetPosition(s.Offset);
            SetDurable(s.Offset);
            Log.Info(TransferDisk.LogCategory, "transfers.worker " + _id + " " + detail);
            return Make(TransferRunEnd.Faulted) with { Fault = TransferFault.PartHashMismatch, Detail = detail, FailedPart = si };
        }

        /// <summary>Keep a source's validators when they are new or changed ("at once": the Validators event).</summary>
        void Keep(int si, SourceUrl s, SourceState seen)
        {
            SourceState known = _known[si];
            if (string.Equals(known.ETag ?? "", seen.ETag ?? "", StringComparison.Ordinal) && known.LastModified == seen.LastModified
                && known.AcceptsRanges == seen.AcceptsRanges) return;
            _known[si] = seen;
            _run.KeepValidators(new StoredSource(_id.Value, si, s.Offset, s.Length, seen.ETag ?? "", seen.LastModifiedText, seen.AcceptsRanges, 0));
        }

        /// <summary>The first source the file offset <paramref name="position"/> lies in; the source count at the end.</summary>
        int SourceAt(long position)
        {
            IReadOnlyList<SourceUrl> sources = _plan.Sources;
            for (int i = 0; i < sources.Count; i++)
                if (sources[i].Length < 0 || position < sources[i].Offset + sources[i].Length) return i;
            return sources.Count;
        }

        // ── replans (§7: Auth, Gone, ClientError, LengthMismatch once; ValidatorChanged; a URL near its expiry) ─────────

        bool SpendReplan(TransferFault f)
        {
            ulong bit = 1UL << (int)f;
            if ((_replanned & bit) != 0) return false;
            _replanned |= bit;
            return true;
        }

        /// <summary>Ask the provider again. null: the same file, carry on under the new URLs and headers. An outcome: the
        /// run ends (the provider refused, or the plan describes another file: PlanChanged).</summary>
        async ValueTask<TransferRunOutcome?> ReplanAsync(TransferFault why, string detail)
        {
            Log.Info(TransferDisk.LogCategory, "transfers.worker " + _id + " replans (" + (why == TransferFault.None ? detail : why.ToString()) + ")");
            PlanAnswer a = await AskPlanAsync().ConfigureAwait(false);
            if (a.Fault == TransferFault.Cancelled) return await StopAsync().ConfigureAwait(false);
            if (a.Plan is null)
                return await FaultAsync(a.Fault, _status, a.RetryAfterSeconds, false, a.Detail, again: why != TransferFault.None).ConfigureAwait(false);
            if (!SameFile(_plan, a.Plan))
            {
                await SettleAsync().ConfigureAwait(false);
                ShelfDrop();
                SetDurable(0);                                                           // the staged bytes are another file's
                return Make(TransferRunEnd.PlanChanged) with { Fault = TransferFault.PlanChanged, Plan = a.Plan, Detail = "the replan describes another file" };
            }
            _plan = a.Plan;
            return null;
        }

        // ── 9-10: the end of the body, the digest, the commit ────────────────────────────────────────────────────────

        async ValueTask<TransferRunOutcome> FinishAsync(CancellationToken ct)
        {
            await WriteBlockAsync().ConfigureAwait(false);
            long length = Position;
            if (_plan.Length >= 0 && length != _plan.Length)
                return await FaultAsync(TransferFault.LengthMismatch, 0, 0, false,
                    string.Create(CultureInfo.InvariantCulture, $"the sources ended at {length}, the plan says {_plan.Length}"), again: false).ConfigureAwait(false);
            FlushDurable();
            _run.SetPhase(TransferPhase.Verifying);
            _handle!.Dispose();
            _handle = null;

            if (_whole is not null && !TransferDisk.Matches(_whole, _plan.Integrity, reset: false))
            {
                // §7 HashMismatch: delete the staged file, zero the resume point, download again; the log has both digests.
                string detail = string.Create(CultureInfo.InvariantCulture, $"{_plan.Integrity.Kind} {_plan.Integrity.Hex} != {TransferDisk.HexOf(_whole)}");
                _stagedDeleted = await TransferDisk.DeleteAsync(_path, CancellationToken.None).ConfigureAwait(false);
                ShelfDrop();
                SetDurable(0);
                Log.Info(TransferDisk.LogCategory, "transfers.worker " + _id + " " + detail);
                return Make(TransferRunEnd.Faulted) with { Fault = TransferFault.HashMismatch, Detail = detail };
            }
            _whole?.Dispose();
            _whole = null;
            if (ct.IsCancellationRequested) return await StopAsync().ConfigureAwait(false);   // verified, not yet handed over
            return await CommitAsync(new StagedFile(_path, length, _plan.Integrity), length, ct).ConfigureAwait(false);
        }

        /// <summary>§3.2 and §6.2 step 10: Committing written at once, the provider's commit (Busy on the local ladder),
        /// then the completion transaction and the staged file's deletion if it is still there.</summary>
        async ValueTask<TransferRunOutcome> CommitAsync(StagedFile staged, long length, CancellationToken ct)
        {
            _run.SetPhase(TransferPhase.Committing);
            int marked = await MarkCommittingAsync(length).ConfigureAwait(false);
            if (marked == 0) return Make(TransferRunEnd.Superseded) with { Detail = "the row was no longer this run's at the commit" };
            if (marked < 0)
                return Make(TransferRunEnd.Faulted) with { Fault = TransferFault.IoOther, Detail = "offline.db refused the Committing mark" };

            CommitResult result = default;
            for (int attempt = 0; ; attempt++)
            {
                TransferFault fault = TransferFault.None;
                string detail = "";
                try
                {
                    // Not the run's token: a commit in flight is not interrupted (a half-unpacked archive is worse than a late exit).
                    result = await _run.Provider.CommitAsync(_run.Request, staged, CancellationToken.None).ConfigureAwait(false);
                    if (result.Outcome != CommitOutcome.Busy) break;
                    fault = TransferFault.Sharing;
                    detail = result.Detail;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    fault = TransferRules.Classify(ex);
                    if (fault == TransferFault.Cancelled) fault = TransferFault.Unknown;   // the provider's own cancellation
                    detail = "commit: " + DetailOf(ex);
                    if (fault != TransferFault.Sharing)
                        return Make(TransferRunEnd.Faulted) with { Fault = fault, Detail = detail, Final = TransferRules.IsFinal(fault) };
                }
                int wait = TransferRules.LadderMs(attempt);                                     // §6.5: 100 ... 1,600 ms
                if (wait < 0) return Make(TransferRunEnd.Faulted) with { Fault = TransferFault.Sharing, Detail = "the destination stayed busy: " + detail };
                try { await Task.Delay(wait, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return Make(TransferRunEnd.Stopped); }   // verified file kept for the next run
            }

            switch (result.Outcome)
            {
                case CommitOutcome.Corrupt:                                                     // as HashMismatch
                    _stagedDeleted = await TransferDisk.DeleteAsync(staged.Path, CancellationToken.None).ConfigureAwait(false);
                    ShelfDrop();
                    SetDurable(0);
                    return Make(TransferRunEnd.Faulted) with { Fault = TransferFault.CommitCorrupt, Detail = result.Detail };
                case CommitOutcome.Rejected:                                                    // ends the transfer
                    _stagedDeleted = await TransferDisk.DeleteAsync(staged.Path, CancellationToken.None).ConfigureAwait(false);
                    ShelfDrop();
                    SetDurable(0);
                    return Make(TransferRunEnd.Faulted) with { Fault = TransferFault.CommitRejected, Detail = result.Detail, Final = true };
                default:
                    return await CommittedAsync(result, staged.Path, length).ConfigureAwait(false);
            }
        }

        async ValueTask<TransferRunOutcome> CommittedAsync(CommitResult result, string stagedPath, long length)
        {
            bool completed = await CompleteAsync(result, length).ConfigureAwait(false);
            if (stagedPath.Length > 0 && File.Exists(stagedPath))                              // §3.2 rule 5
                _stagedDeleted = await TransferDisk.DeleteAsync(stagedPath, CancellationToken.None).ConfigureAwait(false);
            ShelfDrop();
            bool everyPart = _plan.Sources.Count > 0;
            bool weak = _plan.Integrity.Kind is HashKind.Sha1 or HashKind.Md5;
            foreach (SourceUrl s in _plan.Sources)
            {
                everyPart &= s.Part.IsSet;
                weak |= s.Part.Kind is HashKind.Sha1 or HashKind.Md5;
            }
            return Make(TransferRunEnd.Committed) with
            {
                Commit = result, Completed = completed, Detail = result.Detail,
                Unverified = !ReferenceEquals(_plan, NoPlan) && !_plan.Integrity.IsSet && !everyPart,
                Weak = weak,
            };
        }

        // ── the two commit-path statements ───────────────────────────────────────────────────────────────────────────

        /// <summary>The row becomes Committing for this run. A Committing row of an earlier process (recovery) is adopted.</summary>
        const string MarkSql =
            "UPDATE transfers SET state=2, run_id=$run, durable_bytes=$durable, block_reason=0, block_detail='' " +
            "WHERE transfer_id=$id AND ((state=1 AND (run_id=$run OR run_id IS NULL)) OR state=2);";

        /// <summary>1: marked. 0: the row is not this run's (cancelled, or another run). -1: the database refused the job.
        /// No database: 1 (nothing to guard).</summary>
        async ValueTask<int> MarkCommittingAsync(long length)
        {
            if (_kit.Db is not { } db) return 1;
            string id = _id.Value, run = _run.RunKey;
            int changed = -1;
            try
            {
                await db.WriteAsync((d, tx) =>
                {
                    changed = d.Bind(MarkSql, tx).WithValue("$id", id).WithValue("$run", run).WithValue("$durable", length).ExecuteNonQuery();
                    return changed == 1;
                }).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
            {
                Log.Warn(TransferDisk.LogCategory, "transfers.worker " + id + " Committing mark failed", ex);
                return -1;
            }
            return changed < 0 ? -1 : Math.Min(changed, 1);
        }

        /// <summary>The guarded completion (plan §2.2): the engine's UPDATE, then TransferOptions.OnCompleting, in ONE
        /// transaction. The mark runs first in the same transaction, so a managed run (never marked) completes too.</summary>
        async ValueTask<bool> CompleteAsync(CommitResult result, long length)
        {
            if (_kit.Db is not { } db) return false;
            TransferRequest request = _run.Request;
            string id = _id.Value, run = _run.RunKey;
            bool deleteRow = !_run.Provider.Facts.CountsAgainstQuota;                         // packs leave no Done row
            Func<SqliteConnection, SqliteTransaction, TransferRequest, CommitResult, bool>? onCompleting = _o.OnCompleting;
            try
            {
                bool done = await db.WriteAsync((d, tx) =>
                {
                    d.Bind(MarkSql, tx).WithValue("$id", id).WithValue("$run", run).WithValue("$durable", length).ExecuteNonQuery();
                    return d.Complete(tx, request, run, in result, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), deleteRow, onCompleting);
                }).ConfigureAwait(false);
                if (!done) Log.Info(TransferDisk.LogCategory, "transfers.worker " + id + " completion rolled back");
                return done;
            }
            catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
            {
                Log.Warn(TransferDisk.LogCategory, "transfers.worker " + id + " completion failed", ex);
                return false;
            }
        }

        // ══ §9.1 step 3: a row found Committing ══════════════════════════════════════════════════════════════════════

        public async Task RecoverAsync()
        {
            TransferRunOutcome outcome;
            try { outcome = await RecoverCoreAsync().ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Log.Warn(TransferDisk.LogCategory, "transfers.worker " + _id + " recovery ended by " + ex.GetType().Name, ex);
                outcome = Make(TransferRunEnd.Faulted) with { Fault = TransferFault.Unknown, Detail = DetailOf(ex) };
            }
            finally { Cleanup(); }
            _run.End(outcome);
        }

        async ValueTask<TransferRunOutcome> RecoverCoreAsync()
        {
            CancellationToken ct = _run.Token;
            StoredTransfer row = _run.Row;
            _run.SeedDurable(_durable);
            _run.SetPhase(TransferPhase.Committing);

            bool held;
            try { held = await _run.Provider.IsCommittedAsync(_run.Request, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return Make(TransferRunEnd.Stopped); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return Make(TransferRunEnd.Faulted) with { Fault = TransferFault.Unknown, Detail = "IsCommittedAsync: " + DetailOf(ex) };
            }

            if (held)                                                                           // the crash fell after the rename
            {
                var result = new CommitResult(CommitOutcome.Committed,
                    row.StoredBytes > 0 ? row.StoredBytes : Math.Max(0, row.Length), row.FinalPath, "recovered");
                return await CommittedAsync(result, _path, Math.Max(0, row.Length)).ConfigureAwait(false);
            }

            var want = new Integrity(row.HashKind, row.HashHex);
            if (File.Exists(_path))
            {
                _block = ArrayPool<byte>.Shared.Rent(TransferDisk.BlockBytes);
                _run.SetPhase(TransferPhase.Verifying);
                bool good = await TransferDisk.VerifyFileAsync(_path, want, row.Length, _block, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) return Make(TransferRunEnd.Stopped);
                if (good)
                {
                    long length = new FileInfo(_path).Length;
                    SetDurable(length);
                    return await CommitAsync(new StagedFile(_path, length, want), length, ct).ConfigureAwait(false);
                }
                _stagedDeleted = await TransferDisk.DeleteAsync(_path, CancellationToken.None).ConfigureAwait(false);
            }
            ShelfDrop();
            SetDurable(0);
            return Make(TransferRunEnd.Requeued) with { Detail = "recovery: neither the provider's file nor a staged file that verifies" };
        }

        // ══ provider-managed media (§3.4) ════════════════════════════════════════════════════════════════════════════

        async ValueTask<TransferRunOutcome> ManagedAsync(CancellationToken ct)
        {
            _run.SetPhase(TransferPhase.Receiving);
            var ticket = new Ticket(_run);
            CommitResult result;
            try { result = await _run.Provider.RunManagedAsync(_run.Request, ticket, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return Make(TransferRunEnd.Stopped); }
            catch (TransferFaultException tf)
            {
                return Make(TransferRunEnd.Faulted) with
                {
                    Fault = tf.Fault, Detail = tf.Message, RetryAfterSeconds = tf.RetryAfterSeconds, Final = TransferRules.IsFinal(tf.Fault),
                };
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return Make(TransferRunEnd.Faulted) with { Fault = TransferFault.Unknown, Detail = DetailOf(ex) };   // §3.4: anything else
            }
            _byteArrived = _run.Received > 0;
            return result.Outcome switch
            {
                CommitOutcome.Committed => await CommittedAsync(result, "", _run.Position).ConfigureAwait(false),
                CommitOutcome.Busy => Make(TransferRunEnd.Faulted) with { Fault = TransferFault.Sharing, Detail = result.Detail },
                CommitOutcome.Corrupt => Make(TransferRunEnd.Faulted) with { Fault = TransferFault.CommitCorrupt, Detail = result.Detail },
                _ => Make(TransferRunEnd.Faulted) with { Fault = TransferFault.CommitRejected, Detail = result.Detail, Final = true },
            };
        }

        /// <summary>The provider's hold on the engine's slot: its bytes feed the meter, the cap and the figures.</summary>
        sealed class Ticket(TransferRun run) : ITransferTicket
        {
            const int HaltedMs = 100;

            public CancellationToken Stop => run.Token;
            public string RootPath => run.RootPath;

            public int Report(int bytes)
            {
                if (bytes <= 0) return 0;
                run.AddReceived(bytes);
                run.SetPosition(run.Position + bytes);
                run.Host?.NoteBytes(bytes);
                TransferPacer pacer = run.Kit.Pacer;
                if (pacer.Halted) return HaltedMs;                                              // playback is urgent
                return pacer.ReserveMs(bytes);                                                  // the one bucket every worker shares
            }

            public bool Reserve(long totalBytes) => run.Resize?.Invoke(run, totalBytes) ?? true;
        }

        // ══ the ends ═════════════════════════════════════════════════════════════════════════════════════════════════

        /// <summary>The scheduler stopped the run: the block in hand written, flushed, the resume point recorded, the live
        /// hash shelved (Hold, Suspend, Shutdown), or the staged file deleted (Discard).</summary>
        async ValueTask<TransferRunOutcome> StopAsync()
        {
            await SettleAsync().ConfigureAwait(false);
            if (_run.StopKind == TransferRunStop.Discard)
            {
                _handle?.Dispose();
                _handle = null;
                _stagedDeleted = await TransferDisk.DeleteAsync(_path, CancellationToken.None).ConfigureAwait(false);
                ShelfDrop();
                SetDurable(0);
            }
            else Shelve();
            return Make(TransferRunEnd.Stopped);
        }

        /// <summary>A fault ends the run: what arrived is kept (written, flushed, recorded) and the hash shelved, so a
        /// Reset resumes at once without reading back.</summary>
        async ValueTask<TransferRunOutcome> FaultAsync(TransferFault fault, int status, int retryAfterSeconds, bool timedOut, string detail, bool again)
        {
            if (fault == TransferFault.Cancelled) return await StopAsync().ConfigureAwait(false);
            await SettleAsync().ConfigureAwait(false);
            Shelve();
            if (fault == TransferFault.CaptivePortal) TransferAmbient.NotePortal(_hostKey);
            bool final = TransferRules.IsFinal(fault)
                         || (again && fault is TransferFault.Gone or TransferFault.ClientError or TransferFault.LengthMismatch);
            return Make(TransferRunEnd.Faulted) with
            {
                Fault = fault, Status = status, RetryAfterSeconds = retryAfterSeconds, TimedOut = timedOut, Detail = detail,
                Again = again, Final = final,
            };
        }

        /// <summary>Write the block in hand when the hash and the file agree up to it, then flush and record. Never throws:
        /// a disk that refuses leaves the last recorded point standing.</summary>
        async ValueTask SettleAsync()
        {
            if (_handle is null) return;
            if (_fill > 0 && _hashedTo == _blockStart)
            {
                try { await WriteBlockAsync().ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
            }
            _fill = 0;
            try { FlushDurable(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
            _run.SetPosition(_blockStart);
        }

        /// <summary>Keep the live hash for the next run of this session when it covers exactly the recorded point.</summary>
        void Shelve()
        {
            if (_durable <= 0 || _hashedTo != _durable || _blockStart != _durable || (_whole is null && _part is null)) return;
            _kit.Shelf.Put(_id, _plan.Stamp, _durable, _whole, _part, _partIndex);
            _whole = null;                                                                      // the shelf owns them now
            _part = null;
            _partIndex = -1;
        }

        void ShelfDrop() => _kit.Shelf.Drop(_id);

        void Note(TransferFault fault, int status, bool timedOut, string detail)
        {
            (_notes ??= []).Add(new TransferRunNote(fault, status, _hostKey, Position, detail, timedOut));
            Log.Info(TransferDisk.LogCategory, "transfers.worker " + _id + " " + fault + (detail.Length > 0 ? ": " + detail : ""));
        }

        TransferRunOutcome Make(TransferRunEnd kind) => new()
        {
            RunId = _run.RunId, Kind = kind, Status = _status, HostKey = _hostKey,
            ByteArrived = _byteArrived || _run.Received > 0, Answered = _answered,
            StartDurable = _startDurable, Durable = Math.Max(0, _durable), Received = _run.Received,
            StagedDeleted = _stagedDeleted, StopKind = _run.StopKind, StopReason = _run.StopReason,
            Notes = _notes is null ? [] : _notes.ToArray(),
            Ms = (long)Stopwatch.GetElapsedTime(_started).TotalMilliseconds,
        };

        void Cleanup()
        {
            _handle?.Dispose();
            _handle = null;
            _whole?.Dispose();
            _whole = null;
            _part?.Dispose();
            _part = null;
            _wire?.Dispose();
            _lease?.Dispose();
            _lease = null;
            if (_block is not null) { ArrayPool<byte>.Shared.Return(_block); _block = null; }
        }

        static long Ms(long ticks) => ticks * 1_000 / Stopwatch.Frequency;
    }

    /// <summary>Words for an exception: its type and the code that classifies it. Never its message (an HTTP message can
    /// carry a URL), except our own TransferFaultException's, whose words we chose.</summary>
    static string DetailOf(Exception ex)
    {
        while (ex is AggregateException { InnerException: { } inner }) ex = inner;
        return ex switch
        {
            TransferFaultException tf => tf.Message,
            HttpRequestException hre => "HttpRequestException " + hre.HttpRequestError
                                        + (hre.StatusCode is { } code ? " " + ((int)code).ToString(CultureInfo.InvariantCulture) : ""),
            HttpIOException hio => "HttpIOException " + hio.HttpRequestError,
            IOException io => io.GetType().Name + " 0x" + io.HResult.ToString("X8", CultureInfo.InvariantCulture),
            _ => ex.GetType().Name,
        };
    }
}
