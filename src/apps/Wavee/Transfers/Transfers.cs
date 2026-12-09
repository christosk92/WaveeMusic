// ── Transfers/Transfers.cs ───────────────────────────────────────────────────────────────────────────────────────────
// TransferId, TransferClass, GateOverride, HashKind, Integrity, TransferRequest, SourceUrl, TransferPlanKind, TransferPlan,
// StagedFile, CommitOutcome, CommitResult, TransferProviderFacts, ITransferProvider, TransferFaultException, ITransferTicket,
// TransferRoot, PlaybackDemand, TransferOptions, ITransferObserver, TransferGroupProgress, TransferPhase, TransferEndKind,
// TransferEnd, BlockReason, TransferFault, TransferState, TransferEvent
//
// Role: CONTRACTS (plan offline-transfer-engine-implementation.md §3, §4.2, §7, §10)
//
// The engine's vocabulary. A provider describes a file (PlanTransferAsync) and takes the verified file (CommitAsync);
// everything between is the engine's. Nothing here names a provider, a theme or a signal (layer rule, plan §2.3).

using Microsoft.Data.Sqlite;

namespace Wavee;

// ══ identity, request, plan (§3.1) ═══════════════════════════════════════════════════════════════════════════════════

/// <summary>Stable, provider-scoped identity of one file. Offline assets use the AcquisitionId text; packs use
/// "ai-lyrics:&lt;sha256&gt;". It names the row, the staged file and the log lines.</summary>
internal readonly record struct TransferId(string Value)
{
    public bool IsValid => !string.IsNullOrEmpty(Value);
    public override string ToString() => Value;
}

/// <summary>Lower value runs first. Interactive is reserved for bytes someone is waiting on now.</summary>
internal enum TransferClass : byte { Interactive = 0, Prefetch = 1, User = 2, Repair = 3 }

[Flags] internal enum GateOverride : byte { None = 0, Metered = 1, Battery = 2, Schedule = 4, All = 7 }

internal enum HashKind : byte { None = 0, Sha256 = 1, Sha1 = 2, Md5 = 3 }

/// <summary>What a run of bytes must hash to. Hex is lower-case.</summary>
internal readonly record struct Integrity(HashKind Kind, string Hex)
{
    public static Integrity None => default;
    public static Integrity Sha256(string hex) => new(HashKind.Sha256, hex.ToLowerInvariant());
    public bool IsSet => Kind != HashKind.None && !string.IsNullOrEmpty(Hex);
}

/// <summary>What a caller asks for. This is the durable part: it is stored, survives a restart and is handed back to
/// the provider at plan and commit time. It carries no URL.</summary>
internal sealed record TransferRequest
{
    public required TransferId Id { get; init; }
    public required string ProviderId { get; init; }
    /// <summary>The unit a person pauses and reads as one thing: a collection, a language pack.</summary>
    public required string GroupId { get; init; }
    /// <summary>The storage root the file lands under (a registered <see cref="TransferRoot"/>).</summary>
    public required string RootId { get; init; }
    /// <summary>What the row says. A proper noun or an already-localized string.</summary>
    public required string Label { get; init; }
    public string GroupLabel { get; init; } = "";
    /// <summary>Size before planning, for the storage projection and the ETA. -1: unknown.</summary>
    public long LengthHint { get; init; } = -1;
    public TransferClass Class { get; init; } = TransferClass.User;
    public GateOverride Override { get; init; }
    /// <summary>Opaque to the engine. The provider's own key for the file.</summary>
    public string Payload { get; init; } = "";
}

/// <summary>One URL and the slice of the file it supplies. Sources are ordered, contiguous and cover the file.</summary>
internal sealed record SourceUrl
{
    public required Uri Url { get; init; }
    public required long Offset { get; init; }
    /// <summary>-1 only in a single-source plan whose total length is unknown.</summary>
    public required long Length { get; init; }
    /// <summary>The digest of exactly this slice (a pack part). None: only the whole file is checked.</summary>
    public Integrity Part { get; init; }
    /// <summary>The same bytes elsewhere, tried in order after a connect-class fault on <see cref="Url"/>.</summary>
    public IReadOnlyList<Uri> Mirrors { get; init; } = [];
    /// <summary>Request headers the provider needs. Never logged, never stored.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];
    /// <summary>When a signed URL stops working. The engine replans 60 s before, and on 401 / 403.</summary>
    public DateTimeOffset? ExpiresUtc { get; init; }
}

internal enum TransferPlanKind : byte { Managed = 0, ProviderManaged = 1 }

/// <summary>The provider's description of one file. Never stored: a restart or an expiry asks again.</summary>
/// <remarks>Rules the engine enforces before using a plan, each a <see cref="TransferFault.PlanFailed"/> if broken: at
/// least one source; offsets contiguous from 0; Σ Length == <see cref="Length"/> when the length is known;
/// <see cref="Integrity"/> set or every source's <see cref="SourceUrl.Part"/> set, unless the provider's facts say
/// <see cref="TransferProviderFacts.AllowsUnverified"/>.</remarks>
internal sealed record TransferPlan
{
    /// <summary>Exact; -1 unknown (no preallocation, no ETA).</summary>
    public required long Length { get; init; }
    /// <summary>The whole file.</summary>
    public required Integrity Integrity { get; init; }
    public required IReadOnlyList<SourceUrl> Sources { get; init; }
    public TransferPlanKind Kind { get; init; }
    /// <summary>The provider's version of the file. A replan with a different stamp discards the staged bytes.</summary>
    public string Stamp { get; init; } = "";
    /// <summary>Space the commit needs beyond the staged file itself (an unpack, a compiled cache).</summary>
    public long CommitExtraBytes { get; init; }
    /// <summary>The provider's cap for one host. 0: the engine's.</summary>
    public int MaxConnectionsPerHost { get; init; }
    /// <summary>The provider permits parallel ranges of ONE url (plan §5.4). Off by default.</summary>
    public bool AllowRanges { get; init; }
    /// <summary>The body is never HTML. A text/html answer is then a captive portal, not the file.</summary>
    public bool BinaryBody { get; init; } = true;
}

// ══ the staged file and the commit (§3.2) ════════════════════════════════════════════════════════════════════════════

/// <summary>A complete file the engine has flushed, closed and verified. It is on the volume of the request's root,
/// under that root's .staging folder, so a rename into place never crosses a volume.</summary>
internal readonly record struct StagedFile(string Path, long Length, Integrity Verified);

internal enum CommitOutcome : byte
{
    /// <summary>The provider holds the bytes now (renamed into place, or consumed and deleted).</summary>
    Committed,
    /// <summary>The destination is in use. The engine keeps the staged file and tries again on the local ladder.</summary>
    Busy,
    /// <summary>The bytes verified but the provider cannot use them (an archive that does not open). Counts as a
    /// hash failure: staged file deleted, download again, quarantine after the second.</summary>
    Corrupt,
    /// <summary>The provider will never accept this file (the item was removed meanwhile). Ends the transfer.</summary>
    Rejected,
}

/// <param name="StoredBytes">Bytes the result occupies, for the quota.</param>
/// <param name="FinalPath">Path relative to the root when the engine may move it with the root; "" when it may not.</param>
internal readonly record struct CommitResult(CommitOutcome Outcome, long StoredBytes = 0, string FinalPath = "", string Detail = "");

// ══ the provider (§3.3) ══════════════════════════════════════════════════════════════════════════════════════════════

internal sealed record TransferProviderFacts
{
    /// <summary>The Wire log's client name ("ai-lyrics"): Platform.Wire.Handler(client, ...).</summary>
    public required string WireClient { get; init; }
    /// <summary>null: the engine builds a SocketsHttpHandler (plan §5.2). A fixture hands an in-process one.</summary>
    public HttpMessageHandler? Transport { get; init; }
    public bool TransportIsInProcess { get; init; }
    public int MaxConnectionsPerHost { get; init; } = 4;
    /// <summary>Its finished files count toward the download quota (offline media: yes; packs: no).</summary>
    public bool CountsAgainstQuota { get; init; } = true;
    /// <summary>Rows found at start run again without being asked. False: they come back group-paused.</summary>
    public bool ResumesAfterRestart { get; init; } = true;
    /// <summary>A plan may carry no digest at all.</summary>
    public bool AllowsUnverified { get; init; }
    /// <summary>The fixture's write seam (plan §13.4): called by the worker before each write with the transfer and the
    /// file offset of the write; a non-null exception is thrown as if the write had failed (`diskfull@3m`). Only the
    /// fixture provider sets it; null everywhere else.</summary>
    internal Func<TransferId, long, Exception?>? WriteFault { get; init; }
}

internal interface ITransferProvider
{
    string Id { get; }
    TransferProviderFacts Facts { get; }

    /// <summary>Describe the file. May use the network. Throws <see cref="TransferFaultException"/> to say why not.</summary>
    ValueTask<TransferPlan> PlanTransferAsync(TransferRequest request, CancellationToken ct);

    /// <summary>Take the verified file (plan §3.2).</summary>
    ValueTask<CommitResult> CommitAsync(TransferRequest request, StagedFile staged, CancellationToken ct);

    /// <summary>Recovery: does the provider already hold this file from an earlier commit?</summary>
    ValueTask<bool> IsCommittedAsync(TransferRequest request, CancellationToken ct);

    /// <summary>Provider-managed plans only.</summary>
    ValueTask<CommitResult> RunManagedAsync(TransferRequest request, ITransferTicket ticket, CancellationToken ct)
        => throw new NotSupportedException();
}

/// <summary>What a plan or a managed run throws to choose the engine's action (plan §7).</summary>
internal sealed class TransferFaultException(TransferFault fault, string detail, int retryAfterSeconds = 0) : Exception(detail)
{
    public TransferFault Fault { get; } = fault;
    public int RetryAfterSeconds { get; } = retryAfterSeconds;
}

// ══ provider-managed media: the ticket (§3.4) ═══════════════════════════════════════════════════════════════════════

/// <summary>The escape hatch: the provider's own code moves the bytes, but it cannot start outside a slot, cannot run
/// through a gate, and its bytes are counted. It gets no resume points, validators, hashing or error table.</summary>
internal interface ITransferTicket
{
    /// <summary>Cancelled when a gate closes, the user pauses, the app suspends or shuts down. Honour it within 1 s.</summary>
    CancellationToken Stop { get; }
    /// <summary>Where the provider may write: the root's own folder. The reservation already covers LengthHint.</summary>
    string RootPath { get; }
    /// <summary>Call for every block received. Feeds the meter, the cap and the figures. Returns the delay the
    /// provider must wait before its next read (the bandwidth cap), in milliseconds; 0 almost always.</summary>
    int Report(int bytes);
    /// <summary>Raise or lower the reservation once the true size is known. False: the volume cannot take it, stop.</summary>
    bool Reserve(long totalBytes);
}

// ══ the engine's surface (§3.5) ═════════════════════════════════════════════════════════════════════════════════════

internal sealed record TransferRoot(string Id, string Path, bool Movable);

internal enum PlaybackDemand : byte { Idle, Streaming, Urgent }

internal sealed record TransferOptions
{
    /// <summary>&lt;LocalFolder&gt;\Offline</summary>
    public required string DbFolder { get; init; }
    public required IReadOnlyList<TransferRoot> Roots { get; init; }
    /// <summary>Any thread. Set at the composition root from playback's public facts (plan §5.5).</summary>
    public Func<PlaybackDemand> Playback { get; init; } = static () => PlaybackDemand.Idle;
    /// <summary>Runs on the db thread INSIDE the completion transaction, after the engine's own UPDATE.
    /// Return false to roll both back (the offline manager's guarded asset completion).</summary>
    public Func<SqliteConnection, SqliteTransaction, TransferRequest, CommitResult, bool>? OnCompleting { get; init; }
    /// <summary>The inspector and the fixture: no admission delay, no boot sweep.</summary>
    public bool Immediate { get; init; }

    // The inspector's `downloads do=start idle= connect= flush=` (plan §13.2): shorter timers and resume points for a run.
    // The defaults are the engine's own (plan §5.2, §6.2 step 7).

    /// <summary>Time allowed to connect (plan §5.2).</summary>
    public int ConnectTimeoutMs { get; init; } = 15_000;
    /// <summary>Time allowed from request to response headers (plan §5.2).</summary>
    public int HeadersTimeoutMs { get; init; } = 30_000;
    /// <summary>Time without a byte before a run is a <see cref="TransferFault.Stall"/> (plan §5.2).</summary>
    public int IdleTimeoutMs { get; init; } = 60_000;
    /// <summary>A resume point every this many bytes ... (plan §6.2 step 7).</summary>
    public long FlushBytes { get; init; } = 8L << 20;
    /// <summary>... or every this many milliseconds, whichever is first.</summary>
    public int FlushMs { get; init; } = 5_000;
}

/// <summary>A consumer's view of its own group. Both calls arrive on the UI thread through the installed poster.</summary>
internal interface ITransferObserver
{
    /// <summary>At most 4 times a second while bytes move.</summary>
    void OnProgress(in TransferGroupProgress progress);
    /// <summary>Once per item, when it ends for good: committed, failed, cancelled.</summary>
    void OnEnded(TransferRequest request, in TransferEnd end);
}

internal readonly record struct TransferGroupProgress(
    long DoneBytes, long TotalBytes, double BytesPerSecond, int EtaSeconds,
    int ItemsDone, int ItemsTotal, string ActiveLabel, TransferPhase Phase, BlockReason Blocked);

internal enum TransferPhase : byte { Waiting, Receiving, Verifying, Committing }
internal enum TransferEndKind : byte { Committed, Failed, Cancelled }
internal readonly record struct TransferEnd(TransferEndKind Kind, TransferFault Fault, int Status, string Detail);

// ══ gates (§4.2) ═════════════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>Why a row is not running. Every waiting row stores exactly one, the first that fails in the fixed order of
/// <see cref="TransferRules.Gate"/>, so the UI never flickers between two true reasons. Stored as an integer: append only.</summary>
internal enum BlockReason : byte
{
    None = 0,          // running
    Queued = 1,        // eligible, no free slot
    ReadOnly = 2,      // another process holds the lock file
    PausedAll = 3,
    PausedGroup = 4,
    Moving = 5,        // its root is being moved
    Storage = 6,       // floor or quota
    Auth = 7,          // the provider needs the user
    Offline = 8,
    CaptivePortal = 9, // a network that answers with its own page
    HostDown = 10,     // circuit open
    Metered = 11,
    BatterySaver = 12,
    OnBattery = 13,
    ScheduleWindow = 14,
    RetryAt = 15,
    Playback = 16,     // yielding to playback
}

// ══ error taxonomy (§7) ══════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>What ended a run. <see cref="TransferRules.Classify(Exception)"/> maps what a worker caught to one; the table
/// of plan §7 is the whole policy. Stored as an integer: append only.</summary>
internal enum TransferFault : byte
{
    None, Dns, Connect, Tls, Reset, EarlyEnd, Stall, Auth, Gone, Throttled, ServerBusy, ServerError, ClientError,
    RangeNotSatisfiable, RangeIgnored, ValidatorChanged, LengthMismatch, PartHashMismatch, HashMismatch,
    CaptivePortal, DiskFull, Sharing, VolumeGone, PathTooLong, AccessDenied, IoOther, PlanChanged, PlanFailed,
    CommitCorrupt, CommitRejected, Cancelled, Unknown,
}

// ══ stored codes (§10) ═══════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>The `transfers.state` column and <see cref="TransferRowFacts.State"/>.</summary>
internal static class TransferState
{
    public const byte Queued = 0, Active = 1, Committing = 2, Done = 3, Failed = 4;
}

/// <summary>The `transfer_log.event` column and <see cref="TransferIssue.Event"/>.</summary>
internal static class TransferEvent
{
    public const byte Done = 0, Retry = 1, Failed = 2, Blocked = 3, Resumed = 4, Cancelled = 5, Moved = 6;
}
