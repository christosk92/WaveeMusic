// ── Transfers/Transfers.Rules.cs ─────────────────────────────────────────────────────────────────────────────────────
// TransferEnvironment, TransferPolicy, ItemFacts, PickKey, FaultCounter, HostWindow, Bucket, Meter, TransferRules
//
// Role: CORE (pure: no I/O, no engine, no app type; System only. Plan offline-transfer-engine-implementation.md §2.3)
//
// Every decision of the transfer engine: the gate (§4.2), the order (§4.3), giving up (§4.4), the host windows (§5.1),
// the bandwidth cap (§5.3), the error table and backoff (§7), the disk sums (§8), the meters and the ETA (§11), the banner
// (§12.3) and the quantised keys the screen binds (§11.2). The scheduler, the workers and the page only execute what
// these functions answer.

using System.Diagnostics;
using System.Net.Sockets;

namespace Wavee;

// ══ gate inputs (§4.2) ═══════════════════════════════════════════════════════════════════════════════════════════════

/// <param name="Forced">The network is off because the user chose Offline mode: the Offline gate's detail is "mode".</param>
internal readonly record struct TransferEnvironment(
    bool Online, bool Portal, bool Metered, bool OnBattery, bool BatterySaver, PlaybackDemand Playback, int LocalMinute,
    bool Forced = false);

/// <summary>The user's download settings (plan §12.4). Window minutes are after local midnight; start == end means always.
/// <paramref name="CapBytesPerSecond"/> 0: no cap. <paramref name="QuotaBytes"/> 0: no limit (the Storage limit dial).</summary>
internal readonly record struct TransferPolicy(
    bool PausedAll, bool AllowMetered, bool AllowOnBattery, int WindowStart, int WindowEnd, long CapBytesPerSecond,
    long QuotaBytes = 0);

internal readonly record struct ItemFacts(
    TransferClass Class, GateOverride Override, bool ReadOnly, bool GroupPaused, bool RootMoving, bool StorageShort,
    bool NeedsAuth, bool HostOpen, long RetryAtUtcMs);

// ══ order (§4.3) ═════════════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>A row whose gate is None, as the pick sees it: lowest (Class, -Boost, GroupRank, Seq) first.</summary>
/// <param name="Boost">The rising stamp of <c>Transfers.Boost</c>; 0 when never boosted.</param>
/// <param name="GroupRank">0 for the group with the largest deficit (<see cref="TransferRules.ServeGroup"/>), 1 the next.</param>
internal readonly record struct PickKey(TransferClass Class, long Boost, int GroupRank, long Seq);

/// <summary>Which attempt counter a fault grows (plan §4.4, the "Counts" column of §7).</summary>
internal enum FaultCounter : byte { None, Server, Local, Hash }

// ══ host windows (§5.1) ══════════════════════════════════════════════════════════════════════════════════════════════

internal struct HostWindow
{
    public int Limit;              // transfers allowed on this host now
    public int Cap;
    public bool Probing;           // Limit was raised at the start of the current window
    public double BestRate;        // bytes/s measured at the last accepted Limit
    public long WindowBytes;       // bytes received in the current window
    public long SaturatedMs;       // time in this window with every slot busy AND a row waiting for the host
    public long HoldUntilMs;       // no probe before this
    public int FailedProbes;
    public double RttBaseMs;       // lowest time-to-headers seen in the last 5 min
    public double RttNowMs;        // EWMA of time-to-headers, alpha 0.25
}

// ══ the bandwidth cap (§5.3) ═════════════════════════════════════════════════════════════════════════════════════════

/// <summary>One token bucket for all workers, in the virtual-scheduling form: no waiter queue, no lock, no allocation.
/// A caller learns how long to wait before it may consume.</summary>
internal sealed class Bucket
{
    long _rate;                 // bytes per second; 0 = no cap
    long _tat;                  // theoretical arrival time, Stopwatch ticks
    const long BurstMs = 250;

    public void SetRate(long bytesPerSecond) => Volatile.Write(ref _rate, Math.Max(0, bytesPerSecond));

    /// <summary>Reserve <paramref name="bytes"/>. Returns the ticks to wait before using them.</summary>
    public long Reserve(int bytes, long nowTicks)
    {
        long rate = Volatile.Read(ref _rate);
        if (rate <= 0) return 0;
        long cost = bytes * Stopwatch.Frequency / rate;
        long burst = BurstMs * Stopwatch.Frequency / 1000;
        while (true)
        {
            long tat = Volatile.Read(ref _tat);
            long start = Math.Max(tat, nowTicks - burst);
            if (Interlocked.CompareExchange(ref _tat, start + cost, tat) == tat) return Math.Max(0, start - nowTicks);
        }
    }
}

// ══ meters (§11.1) ═══════════════════════════════════════════════════════════════════════════════════════════════════

/// <summary>Speed of a row or of everything: a fast EWMA (3 s, the figure) and a slow one (15 s, the ETA). Replaces
/// AiLyrics.Rules.SpeedMeter. <see cref="Samples"/> counts accepted samples for <see cref="TransferRules.EtaSeconds"/>.</summary>
internal struct Meter
{
    long _lastBytes, _lastTicks; bool _seeded;
    public double Fast, Slow;                           // bytes per second
    public int Samples;
    public void Sample(long bytes, long nowTicks)
    {
        if (!_seeded) { _lastBytes = bytes; _lastTicks = nowTicks; _seeded = true; return; }
        double dt = (nowTicks - _lastTicks) / (double)Stopwatch.Frequency;
        if (dt < 0.2) return;
        double inst = (bytes - _lastBytes) / dt;
        Fast = Fast <= 0 ? inst : Fast + (1 - Math.Exp(-dt / 3.0)) * (inst - Fast);
        Slow = Slow <= 0 ? inst : Slow + (1 - Math.Exp(-dt / 15.0)) * (inst - Slow);
        _lastBytes = bytes; _lastTicks = nowTicks;
        if (Samples < int.MaxValue) Samples++;
    }
    public void Reset() => this = default;
}

internal static class TransferRules
{
    // ══ gate (§4.2) ══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Number of <see cref="BlockReason"/> values: the length of a per-reason count array.</summary>
    public const int ReasonCount = (int)BlockReason.Playback + 1;

    /// <summary>The first reason that fails, in this fixed order. A gate is not an attempt.</summary>
    public static BlockReason Gate(in ItemFacts i, in TransferEnvironment e, in TransferPolicy p, long nowUtcMs)
    {
        if (i.ReadOnly) return BlockReason.ReadOnly;
        if (p.PausedAll) return BlockReason.PausedAll;
        if (i.GroupPaused) return BlockReason.PausedGroup;
        if (i.RootMoving) return BlockReason.Moving;
        if (i.StorageShort) return BlockReason.Storage;
        if (i.NeedsAuth) return BlockReason.Auth;
        if (!e.Online) return BlockReason.Offline;
        if (e.Portal) return BlockReason.CaptivePortal;
        if (i.HostOpen) return BlockReason.HostDown;
        bool now = i.Class == TransferClass.Interactive;            // someone is waiting on these bytes
        if (e.Metered && !p.AllowMetered && !now && (i.Override & GateOverride.Metered) == 0) return BlockReason.Metered;
        if (e.BatterySaver && !now && (i.Override & GateOverride.Battery) == 0) return BlockReason.BatterySaver;
        if (e.OnBattery && !p.AllowOnBattery && !now && (i.Override & GateOverride.Battery) == 0) return BlockReason.OnBattery;
        if (!now && (i.Override & GateOverride.Schedule) == 0 && !InWindow(p.WindowStart, p.WindowEnd, e.LocalMinute))
            return BlockReason.ScheduleWindow;
        if (i.RetryAtUtcMs > nowUtcMs) return BlockReason.RetryAt;
        if (e.Playback == PlaybackDemand.Urgent && !now) return BlockReason.Playback;
        return BlockReason.None;
    }

    /// <summary>start == end: always. start &lt; end: inside. Otherwise the window wraps midnight.</summary>
    public static bool InWindow(int start, int end, int minute)
        => start == end || (start < end ? minute >= start && minute < end : minute >= start || minute < end);

    /// <summary>A closing gate stops a running transfer within one tick; <see cref="BlockReason.RetryAt"/> and
    /// <see cref="BlockReason.Queued"/> never stop a run.</summary>
    public static bool StopsRun(BlockReason reason) => reason is not (BlockReason.None or BlockReason.Queued or BlockReason.RetryAt);

    /// <summary>The override "Download now" / "Download anyway" applies for a row waiting for <paramref name="reason"/>;
    /// <see cref="GateOverride.None"/> when no override lifts it.</summary>
    public static GateOverride OverrideFor(BlockReason reason) => reason switch
    {
        BlockReason.Metered => GateOverride.Metered,
        BlockReason.BatterySaver or BlockReason.OnBattery => GateOverride.Battery,
        BlockReason.ScheduleWindow => GateOverride.Schedule,
        _ => GateOverride.None,
    };

    // ══ order and fairness (§4.3) ════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Running transfers across the profile.</summary>
    public const int GlobalLimit = 6;
    /// <summary>Deficit round robin quantum between groups of one class.</summary>
    public const long Quantum = 32L << 20;
    /// <summary>What a row of unknown length charges its group.</summary>
    public const long UnknownCharge = 8L << 20;
    /// <summary>A host parks a lower-class row for a higher one at most this often.</summary>
    public const int ParkIntervalMs = 5_000;

    /// <summary>Lowest (Class, -Boost, GroupRank, Seq) first: negative when <paramref name="a"/> runs before <paramref name="b"/>.</summary>
    public static int ComparePick(in PickKey a, in PickKey b)
    {
        int c = ((byte)a.Class).CompareTo((byte)b.Class);
        if (c != 0) return c;
        c = b.Boost.CompareTo(a.Boost);
        if (c != 0) return c;
        c = a.GroupRank.CompareTo(b.GroupRank);
        return c != 0 ? c : a.Seq.CompareTo(b.Seq);
    }

    /// <summary>The index of the row to start among eligible rows; -1 when there is none.</summary>
    public static int Pick(ReadOnlySpan<PickKey> eligible)
    {
        int best = -1;
        for (int i = 0; i < eligible.Length; i++)
            if (best < 0 || ComparePick(in eligible[i], in eligible[best]) < 0) best = i;
        return best;
    }

    /// <summary>The group to serve: the largest deficit, the first on a tie. -1 when the span is empty.</summary>
    public static int ServeGroup(ReadOnlySpan<long> deficits)
    {
        int best = -1;
        for (int i = 0; i < deficits.Length; i++) if (best < 0 || deficits[i] > deficits[best]) best = i;
        return best;
    }

    /// <summary>What a started row costs its group's deficit.</summary>
    public static long DeficitCharge(long length) => length > 0 ? length : UnknownCharge;

    /// <summary>When every waiting group's deficit is negative, top each up by the quantum. True when it did.</summary>
    public static bool TopUp(Span<long> deficits)
    {
        if (deficits.IsEmpty) return false;
        foreach (long d in deficits) if (d >= 0) return false;
        for (int i = 0; i < deficits.Length; i++) deficits[i] += Quantum;
        return true;
    }

    // ══ attempts and giving up (§4.4) ════════════════════════════════════════════════════════════════════════════════

    public const int MaxServerAttempts = 8, MaxLocalAttempts = 5, MaxHashFailures = 2, MaxPlanFailures = 5;
    /// <summary>A run that made this much progress resets the server and local counters.</summary>
    public const long ProgressReset = 1L << 20;

    /// <summary>The row needs a person (state Failed): the quarantine of the review.</summary>
    public static bool GivesUp(int attemptsServer, int attemptsLocal, int hashFailures)
        => attemptsServer >= MaxServerAttempts || attemptsLocal >= MaxLocalAttempts || hashFailures >= MaxHashFailures;

    // ══ host windows: AIMD (§5.1) ════════════════════════════════════════════════════════════════════════════════════

    public const int WindowMs = 8_000;
    public const double Gain = 0.10;
    public const int StartLimit = 2;

    /// <summary>A host's ceiling: min(provider cap, plan cap, 6); a cap of 0 or less is "the engine's".</summary>
    public static int HostCap(int providerCap, int planCap)
    {
        int cap = GlobalLimit;
        if (providerCap > 0) cap = Math.Min(cap, providerCap);
        if (planCap > 0) cap = Math.Min(cap, planCap);
        return cap;
    }

    /// <summary>A fresh window: start 2 (or the limit <c>host_stats</c> remembered, at most 4), never above the cap.</summary>
    public static HostWindow NewWindow(int cap, int remembered = StartLimit)
    {
        int c = Math.Max(1, cap);
        return new HostWindow { Cap = c, Limit = Math.Clamp(Math.Min(remembered, 4), 1, c) };
    }

    /// <summary>Called by the scheduler when a host's window has 8 s of saturated time. Returns the new limit.</summary>
    public static int OnWindowEnd(ref HostWindow w, long nowMs, bool playbackStreaming)
    {
        double rate = w.WindowBytes * 1000.0 / Math.Max(1, w.SaturatedMs);
        bool slow = w.RttBaseMs > 0 && w.RttNowMs > 2 * w.RttBaseMs && w.RttNowMs - w.RttBaseMs > 100;
        if (slow) { Decrease(ref w, nowMs, halve: false, holdMs: 30_000); }
        else if (w.Probing)
        {
            if (rate >= w.BestRate * (1 + Gain)) { w.BestRate = rate; w.FailedProbes = 0; }        // the extra slot paid
            else
            {
                w.Limit = Math.Max(1, w.Limit - 1);                                                   // it did not: take it back
                w.FailedProbes = Math.Min(w.FailedProbes + 1, 4);
                w.HoldUntilMs = nowMs + (60_000L << (w.FailedProbes - 1));                            // 1, 2, 4, 8 min
            }
            w.Probing = false;
        }
        else if (!playbackStreaming && w.Limit < w.Cap && nowMs >= w.HoldUntilMs)
        {
            w.BestRate = rate; w.Limit++; w.Probing = true;                                           // additive increase
        }
        w.WindowBytes = 0; w.SaturatedMs = 0;
        return w.Limit;
    }

    /// <summary>429, 503, connect timeout, idle timeout: multiplicative decrease, at once, not at a window edge.</summary>
    public static void Decrease(ref HostWindow w, long nowMs, bool halve, long holdMs)
    {
        w.Limit = Math.Max(1, halve ? w.Limit / 2 : w.Limit - 1);
        w.Probing = false; w.BestRate = 0;
        w.HoldUntilMs = Math.Max(w.HoldUntilMs, nowMs + holdMs);
    }

    /// <summary>One time-to-headers sample: the EWMA (alpha 0.25) and the base (lowest seen; the caller forgets it after
    /// 5 min).</summary>
    public static void SampleRtt(ref HostWindow w, double ms)
    {
        if (ms < 0) return;
        w.RttNowMs = w.RttNowMs <= 0 ? ms : w.RttNowMs + 0.25 * (ms - w.RttNowMs);
        if (w.RttBaseMs <= 0 || ms < w.RttBaseMs) w.RttBaseMs = ms;
    }

    // ══ error taxonomy (§7) ══════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>What a worker or a plan call caught. Our own token's cancellation is <see cref="TransferFault.Cancelled"/>;
    /// the engine's timers (connect 15 s, headers 30 s, idle 60 s) are classified by the caller that armed them
    /// (<see cref="TransferFault.Connect"/>, <see cref="TransferFault.Stall"/>).</summary>
    public static TransferFault Classify(Exception ex)
    {
        while (ex is AggregateException { InnerException: { } inner }) ex = inner;
        switch (ex)
        {
            case TransferFaultException tf: return tf.Fault;
            case OperationCanceledException: return TransferFault.Cancelled;
            case HttpIOException hio: return hio.HttpRequestError == HttpRequestError.ResponseEnded ? TransferFault.EarlyEnd : TransferFault.Reset;
            case HttpRequestException hre:
                switch (hre.HttpRequestError)
                {
                    case HttpRequestError.NameResolutionError: return TransferFault.Dns;
                    case HttpRequestError.ConnectionError or HttpRequestError.ProxyTunnelError: return TransferFault.Connect;
                    case HttpRequestError.SecureConnectionError: return TransferFault.Tls;
                    case HttpRequestError.ResponseEnded: return TransferFault.EarlyEnd;
                    case HttpRequestError.HttpProtocolError: return TransferFault.Reset;
                    case HttpRequestError.InvalidResponse: return TransferFault.ClientError;
                }
                if (hre.StatusCode is { } status) return ClassifyStatus((int)status);
                return hre.InnerException is SocketException or IOException ? TransferFault.Reset : TransferFault.Unknown;
            case PathTooLongException: return TransferFault.PathTooLong;
            case DirectoryNotFoundException or DriveNotFoundException: return TransferFault.VolumeGone;
            case UnauthorizedAccessException: return TransferFault.AccessDenied;
            case IOException io:
                TransferFault byCode = ClassifyHResult(io.HResult);
                if (byCode != TransferFault.IoOther) return byCode;
                return io.InnerException is SocketException ? TransferFault.Reset : TransferFault.IoOther;   // a socket read mid-body
            default: return TransferFault.Unknown;
        }
    }

    /// <summary>A Win32 HRESULT on a file operation (open, SetLength, write, flush, rename).</summary>
    public static TransferFault ClassifyHResult(int hresult) => unchecked((uint)hresult) switch
    {
        0x80070070 or 0x80070027 => TransferFault.DiskFull,          // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL
        0x80070020 or 0x80070021 => TransferFault.Sharing,           // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
        0x80070015 or 0x8007001F => TransferFault.VolumeGone,        // ERROR_NOT_READY, ERROR_GEN_FAILURE
        0x80070003 or 0x8007000F => TransferFault.VolumeGone,        // ERROR_PATH_NOT_FOUND, ERROR_INVALID_DRIVE
        0x800700CE => TransferFault.PathTooLong,                     // ERROR_FILENAME_EXCED_RANGE
        0x80070005 => TransferFault.AccessDenied,                    // ERROR_ACCESS_DENIED
        _ => TransferFault.IoOther,
    };

    /// <summary>An HTTP status. 2xx is <see cref="TransferFault.None"/>; a 3xx that reached us (a redirect loop, or more
    /// than the handler follows) is a client error.</summary>
    public static TransferFault ClassifyStatus(int status) => status switch
    {
        >= 200 and < 300 => TransferFault.None,
        401 or 403 => TransferFault.Auth,
        404 or 410 => TransferFault.Gone,
        429 => TransferFault.Throttled,
        503 or 408 => TransferFault.ServerBusy,
        416 => TransferFault.RangeNotSatisfiable,
        >= 500 and < 600 => TransferFault.ServerError,
        _ => TransferFault.ClientError,
    };

    /// <summary>The counter a fault grows. <paramref name="byteArrived"/>: the run received at least one byte;
    /// <paramref name="again"/>: the same fault already ended the previous run of this transfer (the "first time" rows).</summary>
    public static FaultCounter Counts(TransferFault f, bool byteArrived, bool again = false) => f switch
    {
        TransferFault.Connect or TransferFault.Tls or TransferFault.Stall or TransferFault.Throttled or TransferFault.ServerBusy
            or TransferFault.ServerError or TransferFault.ClientError => FaultCounter.Server,
        TransferFault.Reset or TransferFault.EarlyEnd => byteArrived ? FaultCounter.None : FaultCounter.Server,
        TransferFault.Auth or TransferFault.LengthMismatch => again ? FaultCounter.Server : FaultCounter.None,
        TransferFault.PartHashMismatch or TransferFault.HashMismatch or TransferFault.CommitCorrupt => FaultCounter.Hash,
        TransferFault.Sharing or TransferFault.PathTooLong or TransferFault.AccessDenied or TransferFault.IoOther
            or TransferFault.PlanFailed or TransferFault.Unknown => FaultCounter.Local,
        _ => FaultCounter.None,
    };

    /// <summary>Congestion: halve the host's window at once (429, 503 / 408, an idle stall, a connect timeout).</summary>
    public static bool Halves(TransferFault f, bool timedOut = false)
        => f is TransferFault.Stall or TransferFault.Throttled or TransferFault.ServerBusy || (f == TransferFault.Connect && timedOut);

    /// <summary>The fault feeds the host's circuit breaker.</summary>
    public static bool FeedsBreaker(TransferFault f) => f is TransferFault.Connect or TransferFault.ServerError or TransferFault.Stall;

    /// <summary>The engine asks the provider for a new plan once before acting on the fault.</summary>
    public static bool ReplansOnce(TransferFault f)
        => f is TransferFault.Auth or TransferFault.Gone or TransferFault.ClientError or TransferFault.LengthMismatch;

    /// <summary>The fault ends the transfer as Failed without a retry timer (a person must act).</summary>
    public static bool IsFinal(TransferFault f)
        => f is TransferFault.Gone or TransferFault.PathTooLong or TransferFault.CommitRejected;

    /// <summary>The backoff base of a fault: 5 s for the ones the table says "from 5 s", else 2 s.</summary>
    public static int BackoffBaseMs(TransferFault f)
        => f is TransferFault.Dns or TransferFault.Sharing or TransferFault.IoOther ? 5_000 : 2_000;

    /// <summary>Circuit breaker: this many breaker faults in a row with no success between them open the circuit.</summary>
    public const int BreakerThreshold = 5;

    /// <summary>How long the circuit stays open the <paramref name="opens"/>-th time in a row (1-based): 30 s, 1, 2, 5 min.</summary>
    public static int BreakerOpenMs(int opens) => opens switch
    {
        <= 1 => 30_000,
        2 => 60_000,
        3 => 120_000,
        _ => 300_000,
    };

    /// <summary>The local ladder (§6.5): the wait before try <paramref name="attempt"/> (0-based) of a sharing or lock
    /// violation: 100, 200, 400, 800, 1,600 ms; -1 after five tries.</summary>
    public static int LadderMs(int attempt) => attempt is >= 0 and < 5 ? 100 << attempt : -1;

    // ══ backoff (§7.1) ═══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Milliseconds to wait before the next run. Equal jitter: half the ceiling plus a random half.</summary>
    public static int BackoffMs(int inARow, int retryAfterSeconds, uint random, int baseMs = 2_000)
    {
        if (retryAfterSeconds > 0) return Math.Min(retryAfterSeconds, 3_600) * 1_000 + (int)(random % 1_000);
        long ceiling = Math.Min(900_000L, (long)baseMs << Math.Clamp(inARow, 0, 10));          // 2 s ... 15 min
        return (int)(ceiling / 2 + random % (uint)(ceiling / 2 + 1));
    }

    /// <summary>§9.3: a stored wait further away than its own delay plus 60 s means the clock went backwards; clamp it.</summary>
    public static long ClampRetryAt(long retryAtUtcMs, long retryDelayMs, long nowUtcMs)
        => retryAtUtcMs - nowUtcMs > retryDelayMs + 60_000 ? nowUtcMs + retryDelayMs : retryAtUtcMs;

    // ══ disk (§8) ════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>THE home of the reserve rule: max(5 GiB, 5 % of the volume).</summary>
    public static long VolumeFloor(long volumeTotalBytes) => Math.Max(5L << 30, volumeTotalBytes / 20);

    public static long ClusterRound(long bytes, int clusterBytes)
        => clusterBytes <= 0 ? bytes : (bytes + clusterBytes - 1) / clusterBytes * clusterBytes;

    /// <summary>Bytes a new transfer may still take on a volume. Negative: short by that much.</summary>
    public static long Headroom(long free, long total, long outstanding) => free - VolumeFloor(total) - outstanding;

    // ══ meters and ETA (§11.1) ═══════════════════════════════════════════════════════════════════════════════════════

    /// <summary>-1: unknown. Rounded so the text changes rarely: 5 s steps under a minute, 1 min steps under an hour,
    /// 5 min steps above.</summary>
    public static int EtaSeconds(long remaining, double slowRate, int samples)
    {
        if (samples < 20 || slowRate < 1024 || remaining <= 0) return remaining <= 0 ? 0 : -1;
        double s = remaining / slowRate;
        return s < 60 ? (int)Math.Ceiling(s / 5) * 5 : s < 3600 ? (int)Math.Ceiling(s / 60) * 60 : (int)Math.Ceiling(s / 300) * 300;
    }

    // ══ quantised keys the screen binds (§11.2) ══════════════════════════════════════════════════════════════════════

    /// <summary>Distinct speed keys: 0.0 to 204.7 MB/s.</summary>
    public const int SpeedKeys = 2_048;
    /// <summary>Bytes per second in one 0.1 MB/s step.</summary>
    public const double SpeedStep = 104_857.6;
    const long MiB = 1L << 20, GiB = 1L << 30;

    /// <summary>A speed in 0.1 MB/s steps, clamped to [0, <see cref="SpeedKeys"/>).</summary>
    public static int SpeedKey(double bytesPerSecond)
    {
        if (!(bytesPerSecond > 0)) return 0;
        double k = Math.Round(bytesPerSecond / SpeedStep);
        return k >= SpeedKeys - 1 ? SpeedKeys - 1 : (int)k;
    }

    /// <summary>Bytes in 1 MB steps under 1 GB (key = MB, 0 to 1,023) and 0.1 GB steps above (key = 1,024 + tenths of a
    /// GB, so 1.0 GB is 1,034). <see cref="BytesKeyIsGb"/> and <see cref="BytesKeyValue"/> read a key back.</summary>
    public static long BytesKey(long bytes)
    {
        if (bytes <= 0) return 0;
        if (bytes < GiB) return bytes / MiB;
        return 1_024 + (long)(bytes / (double)GiB * 10);
    }

    public static bool BytesKeyIsGb(long key) => key >= 1_024;

    /// <summary>MB for a key under 1 GB, tenths of a GB above.</summary>
    public static long BytesKeyValue(long key) => key >= 1_024 ? key - 1_024 : Math.Max(0, key);

    // ══ settings choices (§12.4) ═════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The Storage limit dial's choices: No limit, 10, 25, 50, 100, 250, 500 GB.</summary>
    public static ReadOnlySpan<long> QuotaChoices => [0L, 10L << 30, 25L << 30, 50L << 30, 100L << 30, 250L << 30, 500L << 30];

    /// <summary>The download speed limit dial's choices in KiB per second: No limit, 512 KB/s, 1, 2, 5, 10, 25 MB/s.</summary>
    public static ReadOnlySpan<int> CapChoices => [0, 512, 1_024, 2_048, 5_120, 10_240, 25_600];

    /// <summary>The choice index of a stored quota; an unlisted value shows the nearest choice not above it.</summary>
    public static int QuotaIndex(long quotaBytes)
    {
        ReadOnlySpan<long> c = QuotaChoices;
        if (quotaBytes <= 0) return 0;
        int best = 1;
        for (int i = 1; i < c.Length; i++) if (c[i] <= quotaBytes) best = i;
        return best;
    }

    public static long QuotaOf(int index) => (uint)index < (uint)QuotaChoices.Length ? QuotaChoices[index] : 0;

    /// <summary>The choice index of a stored cap; an unlisted value shows the nearest choice not above it.</summary>
    public static int CapIndex(int capKiB)
    {
        ReadOnlySpan<int> c = CapChoices;
        if (capKiB <= 0) return 0;
        int best = 1;
        for (int i = 1; i < c.Length; i++) if (c[i] <= capKiB) best = i;
        return best;
    }

    public static int CapKiBOf(int index) => (uint)index < (uint)CapChoices.Length ? CapChoices[index] : 0;

    /// <summary>The policy's cap from the stored KiB per second.</summary>
    public static long CapBytesPerSecond(int capKiB) => capKiB <= 0 ? 0 : capKiB * 1_024L;

    // ══ the banner (§12.3) ═══════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>At most one banner: the first of ReadOnly, Storage, Auth (sign in), CaptivePortal, Offline, Metered,
    /// BatterySaver, OnBattery, ScheduleWindow, PausedAll for which at least one row waits.
    /// <paramref name="waitingByReason"/> is indexed by <see cref="BlockReason"/> (<see cref="ReasonCount"/> long or
    /// shorter). <paramref name="offlineStripShows"/>: the shell's own offline lane is up, so the Offline banner is
    /// suppressed (one loud layer). <see cref="BlockReason.None"/>: no banner.</summary>
    public static BlockReason Banner(ReadOnlySpan<int> waitingByReason, bool offlineStripShows)
    {
        foreach (BlockReason r in BannerOrder)
        {
            if (r == BlockReason.Offline && offlineStripShows) continue;
            int i = (int)r;
            if (i < waitingByReason.Length && waitingByReason[i] > 0) return r;
        }
        return BlockReason.None;
    }

    static ReadOnlySpan<BlockReason> BannerOrder =>
    [
        BlockReason.ReadOnly, BlockReason.Storage, BlockReason.Auth, BlockReason.CaptivePortal, BlockReason.Offline,
        BlockReason.Metered, BlockReason.BatterySaver, BlockReason.OnBattery, BlockReason.ScheduleWindow, BlockReason.PausedAll,
    ];
}
