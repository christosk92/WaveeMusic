// ── Transfers/Transfers.Net.cs ───────────────────────────────────────────────────────────────────────────────────────
// TransferHttp, SourceState, AnswerKind, TransferAnswer, TransferWire, TransferPacer, TransferClients, HostAdmit,
// TransferHost, TransferHosts, HostStatsRow, HostSnapshot, TransferAmbient
//
// Role: ENGINE / NETWORK (plan offline-transfer-engine-implementation.md §4.1 SampleEnvironment, §5.1, §5.2, §5.3, §6.3,
// §7, §9.2; offline-app-behaviour-implementation.md 3.3, 4.5)
//
//   connections      one HttpClient per provider (TransferClients), built by TransferHttp.Build, replaced after a wake;
//                    a run takes a lease and the old client is disposed when its last lease ends.
//   one response     TransferHttp.Ask builds the GET (Range from the durable point, If-Range on the stored validator);
//                    TransferHttp.Judge reads the headers into one TransferAnswer (§6.3's table, §7's HTTP rows).
//   one run          TransferWire: the 30 s headers timer, the 60 s idle timer armed ONLY around a socket read, the
//                    discarded prefix of a server that ignored Range, the length bound, the received counter, and the
//                    classification of what was caught (which of our timers fired).
//   the cap          TransferPacer: the one token bucket of every worker (§5.3) plus the playback hold (§5.5).
//   per host         TransferHosts: AIMD windows (§5.1), the circuit breaker and the Retry-After quiet (§7), RTT, the
//                    host_stats figures (§10) and the diag snapshot's "hosts" (§13.3). Scheduler thread; workers only
//                    add to Interlocked counters on their TransferHost.
//   the environment  TransferAmbient: Online / Portal / Forced from Connectivity.Now (the one home of "is there a
//                    network", O1), metered from Platform.Network.Current, power from PowerSession.ReadPower every 2 s.
//
// Nothing here names a provider or reads a signal. The decisions themselves are TransferRules' (Transfers.Rules.cs).

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using FluentGpu.WindowsApi.Power;

namespace Wavee;

// ══ requests and answers (§5.2, §6.3) ═══════════════════════════════════════════════════════════════════════════════

/// <summary>What is known about one source's object: its strong validator, its date and whether it serves ranges. Stored
/// in <c>transfer_sources</c> (etag, last_modified, accepts_ranges) and handed back to <see cref="TransferHttp.Ask"/> to
/// pin a resumed range with If-Range.</summary>
/// <param name="ETag">A STRONG entity tag as the header spells it, quotes included (<c>"abc"</c>); null or "" when none.
/// A weak tag cannot pin a range and is never kept.</param>
/// <param name="AcceptsRanges">-1 unknown, 0 no, 1 yes (the column's codes).</param>
internal readonly record struct SourceState(string? ETag, DateTimeOffset? LastModified, sbyte AcceptsRanges)
{
    /// <summary>Nothing known yet (a source never asked).</summary>
    public static SourceState Unknown => new(null, null, -1);

    public bool HasETag => !string.IsNullOrEmpty(ETag);

    /// <summary>The <c>last_modified</c> column's text (RFC 1123); "" when none.</summary>
    public string LastModifiedText => LastModified is { } d ? d.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>A stored row back into a state. A date that does not parse is dropped (the request then goes out unpinned
    /// by date and the digest is the guard).</summary>
    public static SourceState FromStored(string etag, string lastModified, int acceptsRanges)
    {
        DateTimeOffset? date = null;
        if (lastModified.Length > 0 && DateTimeOffset.TryParse(lastModified, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out DateTimeOffset d)) date = d;
        return new SourceState(etag.Length > 0 ? etag : null, date, (sbyte)Math.Clamp(acceptsRanges, -1, 1));
    }

    /// <summary>The answer is the object these validators describe: the strong tags are equal, or, with no tag known on
    /// our side, the dates are equal. With nothing known on our side it is never "the same".</summary>
    public bool SameObject(in SourceState seen)
    {
        if (HasETag) return string.Equals(ETag, seen.ETag, StringComparison.Ordinal);
        return LastModified is { } mine && seen.LastModified is { } theirs && mine == theirs;
    }
}

/// <summary>What the worker does with a response (§6.3).</summary>
internal enum AnswerKind : byte
{
    /// <summary>Read the body. Discard <see cref="TransferAnswer.Drop"/> bytes first (a server that ignored Range), then
    /// every byte kept is the source's next byte from the requested offset.</summary>
    Body,
    /// <summary>The object is not the one we started (<see cref="TransferFault.ValidatorChanged"/>): the source starts
    /// again from its offset and the hash is rebuilt to that offset. When <see cref="TransferAnswer.BodyUsable"/> the
    /// body is the whole new object from its first byte and may be written from the source's offset at once; otherwise
    /// close it and ask again without a range.</summary>
    Restart,
    /// <summary>416 to a range (<see cref="TransferFault.RangeNotSatisfiable"/>): our offset is past the object. Durable
    /// bytes go back to the source's offset and the source is asked again without a range.</summary>
    AskAgain,
    /// <summary>End the run with <see cref="TransferAnswer.Fault"/>. Nothing of this body is written.</summary>
    Fault,
}

/// <summary>One response's meaning. <see cref="Seen"/> is the validators to store (the first response of a source, or
/// a change).</summary>
/// <param name="Status">The HTTP status, for the row's <c>last_status</c>.</param>
/// <param name="Fault">For <see cref="AnswerKind.Fault"/> the fault; for the other kinds the fault to LOG (RangeIgnored,
/// ValidatorChanged, RangeNotSatisfiable) or None.</param>
/// <param name="Expect">Bytes the kept body must carry: the rest of the source, -1 when the source's length is unknown.</param>
internal readonly record struct TransferAnswer(
    AnswerKind Kind, TransferFault Fault, int Status, long Drop, long Expect, bool BodyUsable, int RetryAfterSeconds,
    SourceState Seen, string Detail);

internal static class TransferHttp
{
    /// <summary>The handler and client of one provider (§5.2). A provider's own transport (the fixture's in-process one)
    /// is used as it is and is never disposed with the client: the provider owns it, and a wake rebuilds the client
    /// around it again.</summary>
    public static HttpClient Build(TransferProviderFacts facts, int connectTimeoutMs)
    {
        HttpMessageHandler inner = facts.Transport ?? new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),            // as the pack client (AiLyrics.Pack.cs)
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(60),
            ConnectTimeout = TimeSpan.FromMilliseconds(Math.Max(1, connectTimeoutMs)),
            AutomaticDecompression = DecompressionMethods.None,             // the digest is of the bytes on the wire
            EnableMultipleHttp2Connections = true,
            MaxConnectionsPerServer = 8,                                    // above the AIMD ceiling; the window is the limit
            InitialHttp2StreamWindowSize = 4 << 20,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
        };
        var http = new HttpClient(Wire.Handler(facts.WireClient, inner, storms: false, inProcess: facts.TransportIsInProcess),
            disposeHandler: facts.Transport is null)
        {
            Timeout = Timeout.InfiniteTimeSpan,                             // the engine's own timers decide (TransferWire)
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Wavee");
        return http;
    }

    /// <summary>The unit of the host windows: <c>IdnHost:Port</c>.</summary>
    public static string HostKey(Uri url) => url.IdnHost + ":" + url.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The GET of one source from <paramref name="skip"/> bytes into it (0: the whole source, no Range). If-Range
    /// takes a STRONG etag or a date; with neither the range goes out unpinned and the digest is the only guard.</summary>
    public static HttpRequestMessage Ask(SourceUrl s, Uri url, long skip, in SourceState known)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (KeyValuePair<string, string> h in s.Headers) req.Headers.TryAddWithoutValidation(h.Key, h.Value);
        if (skip > 0)
        {
            req.Headers.Range = new RangeHeaderValue(skip, null);
            RangeConditionHeaderValue? pin = null;
            if (known.HasETag)
            {
                try { pin = new RangeConditionHeaderValue(new EntityTagHeaderValue(known.ETag!)); }
                catch (FormatException) { pin = null; }                     // a stored tag that is not a tag: use the date
            }
            if (pin is null && known.LastModified is { } date) pin = new RangeConditionHeaderValue(date);
            if (pin is not null) req.Headers.IfRange = pin;
        }
        return req;
    }

    /// <summary>The headers of a response, judged (§6.3 and the HTTP rows of §7).</summary>
    /// <param name="s">The source asked.</param>
    /// <param name="skip">The offset into the source that was asked (0: no Range was sent).</param>
    /// <param name="known">The validators stored before the request.</param>
    /// <param name="binaryBody">The plan promises a binary body: text/html is then a captive portal.</param>
    /// <param name="after416">The previous answer for this source in this run was a 416 (a second one is LengthMismatch).</param>
    public static TransferAnswer Judge(HttpResponseMessage resp, SourceUrl s, long skip, in SourceState known, bool binaryBody, bool after416)
    {
        int status = (int)resp.StatusCode;
        HttpContentHeaders content = resp.Content.Headers;

        if (status is < 200 or >= 300)
        {
            TransferFault f = TransferRules.ClassifyStatus(status);
            if (f == TransferFault.RangeNotSatisfiable)
                return skip > 0 && !after416
                    ? new TransferAnswer(AnswerKind.AskAgain, f, status, 0, -1, false, 0, known, "")
                    : Failed(TransferFault.LengthMismatch, status, "416 without a range to drop");
            int retryAfter = f is TransferFault.Throttled or TransferFault.ServerBusy ? RetryAfterSeconds(resp) : 0;
            return new TransferAnswer(AnswerKind.Fault, f, status, 0, -1, false, retryAfter, known, "HTTP " + status.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        // A portal answers 200 with its own page where a file was promised. Only a success is read this way: a CDN's 404
        // or 503 page is HTML too, and its status says what it is.
        if (binaryBody && IsHtml(content)) return Failed(TransferFault.CaptivePortal, status, "text/html where a file was promised");
        // The handler sends no Accept-Encoding, so an encoded body is not the bytes the digest describes.
        if (content.ContentEncoding.Count > 0) return Failed(TransferFault.ClientError, status, "Content-Encoding " + string.Join(",", content.ContentEncoding));

        SourceState seen = Validators(resp, known, partial: status == 206);
        long rest = s.Length >= 0 ? Math.Max(0, s.Length - skip) : -1;
        long? length = content.ContentLength;

        if (status == 206)
        {
            ContentRangeHeaderValue? range = content.ContentRange;
            bool startsRight = range is { HasRange: true, From: { } from } && from == skip;
            bool totalRight = s.Length < 0 || range?.Length is null || range.Length == s.Length;
            if (!startsRight || !totalRight)
                return new TransferAnswer(AnswerKind.Restart, TransferFault.ValidatorChanged, status, 0, s.Length, false, 0, seen,
                    "206 answers " + (range?.ToString() ?? "no Content-Range") + " for " + skip.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (rest >= 0 && length is { } n206 && n206 != rest) return Failed(TransferFault.LengthMismatch, status, "206 carries " + n206 + ", expected " + rest);
            return new TransferAnswer(AnswerKind.Body, TransferFault.None, status, 0, rest, true, 0, seen with { AcceptsRanges = 1 }, "");
        }

        // 200 (or another 2xx): the whole object.
        bool lengthWrong = s.Length >= 0 && length is { } whole && whole != s.Length;
        if (skip == 0)
        {
            if (lengthWrong) return Failed(TransferFault.LengthMismatch, status, "Content-Length " + length + ", planned " + s.Length);
            sbyte ranges = AcceptsRanges(resp) ?? known.AcceptsRanges;
            return new TransferAnswer(AnswerKind.Body, TransferFault.None, status, 0, s.Length, true, 0, seen with { AcceptsRanges = ranges }, "");
        }
        if (known.SameObject(in seen))
        {
            // The server ignores Range (RangeIgnored): read and discard the prefix, continue. The digest still judges.
            if (lengthWrong) return Failed(TransferFault.LengthMismatch, status, "Content-Length " + length + ", planned " + s.Length);
            return new TransferAnswer(AnswerKind.Body, TransferFault.RangeIgnored, status, skip, rest, true, 0, seen with { AcceptsRanges = 0 },
                "200 to a range; discarding " + skip.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        // Validators differ or are absent: a new object (or one we cannot prove is the same). Start the source again; the
        // body is that object from its first byte, usable when its length fits the plan.
        return new TransferAnswer(AnswerKind.Restart, TransferFault.ValidatorChanged, status, 0, s.Length, !lengthWrong, 0, seen,
            known.HasETag || known.LastModified is not null ? "200 to a range with other validators" : "200 to a range, no validator to compare");
    }

    static TransferAnswer Failed(TransferFault fault, int status, string detail)
        => new(AnswerKind.Fault, fault, status, 0, -1, false, 0, SourceState.Unknown, detail);

    static bool IsHtml(HttpContentHeaders content)
    {
        string? media = content.ContentType?.MediaType;
        return media is not null && (media.Equals("text/html", StringComparison.OrdinalIgnoreCase)
                                     || media.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The validators a response carries. A 206 that omits them keeps the ones we asked with (servers may leave
    /// them off a partial answer).</summary>
    static SourceState Validators(HttpResponseMessage resp, in SourceState known, bool partial)
    {
        EntityTagHeaderValue? tag = resp.Headers.ETag;
        string? etag = tag is { IsWeak: false } ? tag.Tag : null;
        DateTimeOffset? date = resp.Content.Headers.LastModified;
        if (partial)
        {
            etag ??= known.ETag;
            date ??= known.LastModified;
        }
        return new SourceState(etag, date, known.AcceptsRanges);
    }

    static sbyte? AcceptsRanges(HttpResponseMessage resp)
    {
        foreach (string unit in resp.Headers.AcceptRanges)
        {
            if (unit.Equals("bytes", StringComparison.OrdinalIgnoreCase)) return 1;
            if (unit.Equals("none", StringComparison.OrdinalIgnoreCase)) return 0;
        }
        return null;
    }

    /// <summary>Retry-After as seconds from now (a delta or a date); 0 when absent or past. TransferRules.BackoffMs caps it at 1 h.</summary>
    public static int RetryAfterSeconds(HttpResponseMessage resp)
    {
        RetryConditionHeaderValue? retry = resp.Headers.RetryAfter;
        if (retry is null) return 0;
        double seconds = retry.Delta is { } delta ? delta.TotalSeconds
            : retry.Date is { } date ? (date - DateTimeOffset.UtcNow).TotalSeconds : 0;
        return seconds <= 0 ? 0 : (int)Math.Min(Math.Ceiling(seconds), 86_400);
    }
}

// ══ one run on the wire: timers, the read, the classification (§5.2, §5.3, §7) ══════════════════════════════════════

/// <summary>The network half of one run of one transfer. Created by the worker with the run's token, disposed when the
/// run ends. Holds the run's timers: 30 s to response headers and 60 s without a byte, armed only around the request and
/// the socket read, so time spent waiting for the bandwidth cap or the disk never trips them. Not thread-safe: one
/// worker uses it; <see cref="Received"/> is the one figure another thread reads.</summary>
internal sealed class TransferWire : IDisposable
{
    const int MaxRead = 256 << 10;                         // a socket read is at most 256 KiB (§5.3)

    enum WireTimer : byte { None, Headers, Idle }

    readonly CancellationToken _run;
    readonly CancellationTokenSource _timers;
    readonly TransferPacer _pacer;
    readonly int _headersMs, _idleMs;
    volatile WireTimer _armed, _fired;
    TransferHost? _host;
    long _drop, _remaining = -1, _received;

    /// <param name="run">The run's own token: the scheduler's cancel (a gate, a verb, a suspend, the shutdown).</param>
    public TransferWire(CancellationToken run, TransferPacer pacer, int headersTimeoutMs, int idleTimeoutMs)
    {
        _run = run;
        _pacer = pacer;
        _headersMs = Math.Max(1, headersTimeoutMs);
        _idleMs = Math.Max(1, idleTimeoutMs);
        _timers = CancellationTokenSource.CreateLinkedTokenSource(run);
        _timers.Token.UnsafeRegister(static w => { var self = (TransferWire)w!; if (!self._run.IsCancellationRequested) self._fired = self._armed; }, this);
    }

    /// <summary>The run's token joined with its timers: everything this run awaits on the wire uses it.</summary>
    public CancellationToken Token => _timers.Token;

    /// <summary>Source bytes kept this run (not the discarded prefix). Any thread: the scheduler samples it at 4 Hz.</summary>
    public long Received => Volatile.Read(ref _received);

    /// <summary>The host of the current request (its counters take this run's bytes).</summary>
    public TransferHost? Host => _host;

    /// <summary>Send <paramref name="request"/> and return at its headers. The time to headers feeds the host's RTT. The
    /// caller judges the answer (<see cref="TransferHttp.Judge"/>) and, for a body, calls <see cref="Begin"/>.</summary>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    public async ValueTask<HttpResponseMessage> SendAsync(HttpClient http, HttpRequestMessage request, TransferHost? host)
    {
        _host = host;
        host?.NoteRequest();
        long start = Stopwatch.GetTimestamp();
        Arm(WireTimer.Headers, _headersMs);
        HttpResponseMessage resp = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, _timers.Token).ConfigureAwait(false);
        Disarm();
        host?.NoteHeaders(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        return resp;
    }

    /// <summary>A body begins: discard <paramref name="drop"/> bytes first, then accept exactly <paramref name="expect"/>
    /// (-1: unknown). From a <see cref="TransferAnswer"/>: <c>Begin(a.Drop, a.Expect)</c>.</summary>
    public void Begin(long drop, long expect)
    {
        _drop = Math.Max(0, drop);
        _remaining = expect;
    }

    /// <summary>The next kept bytes of the body into <paramref name="into"/>; 0 at its end. Waits out the playback hold,
    /// arms the idle timer only around the socket read, pays the bandwidth bucket for every byte on the wire (a discarded
    /// prefix too), and counts. Throws <see cref="TransferFaultException"/>: <see cref="TransferFault.EarlyEnd"/> when the
    /// body ends before the expected length, <see cref="TransferFault.LengthMismatch"/> when it runs past it.</summary>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    public async ValueTask<int> ReadAsync(Stream body, Memory<byte> into)
    {
        if (into.IsEmpty) return 0;
        while (true)
        {
            if (_pacer.Halted) await _pacer.WaitWhileHaltedAsync(_timers.Token).ConfigureAwait(false);
            int want = _pacer.ReadSize(Math.Min(into.Length, MaxRead));
            if (_drop > 0) want = (int)Math.Min(want, _drop);
            Arm(WireTimer.Idle, _idleMs);
            int n = await body.ReadAsync(into[..want], _timers.Token).ConfigureAwait(false);
            Disarm();
            if (n <= 0)
            {
                if (_drop > 0 || _remaining > 0)
                    throw new TransferFaultException(TransferFault.EarlyEnd, "the body ended " + (_drop + Math.Max(0, _remaining)).ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes early");
                return 0;
            }
            _host?.NoteBytes(n);
            await _pacer.PayAsync(n, _timers.Token).ConfigureAwait(false);
            if (_drop > 0) { _drop -= n; continue; }                 // the prefix of a server that ignored Range
            if (_remaining >= 0)
            {
                if (n > _remaining) throw new TransferFaultException(TransferFault.LengthMismatch, "the body runs past the planned length");
                _remaining -= n;
            }
            Interlocked.Add(ref _received, n);
            return n;
        }
    }

    /// <summary>What ended the run, as §7 names it. Adds what only the run knows to <see cref="TransferRules.Classify"/>:
    /// which of OUR timers fired (headers or idle: <see cref="TransferFault.Stall"/>), a connect timeout
    /// (<see cref="TransferFault.Connect"/>), and a request the Wire gate refused (Offline mode: <see cref="TransferFault.Dns"/>,
    /// which counts nothing; the Offline gate then holds the row). <paramref name="timedOut"/> feeds
    /// <see cref="TransferRules.Halves"/>.</summary>
    public TransferFault Classify(Exception ex, out bool timedOut)
    {
        timedOut = false;
        while (ex is AggregateException { InnerException: { } inner }) ex = inner;
        if (ex is OperationCanceledException oce)
        {
            if (_run.IsCancellationRequested) return TransferFault.Cancelled;
            if (_fired != WireTimer.None) { timedOut = true; return TransferFault.Stall; }
            if (oce.InnerException is TimeoutException) { timedOut = true; return TransferFault.Connect; }   // SocketsHttpHandler.ConnectTimeout
        }
        if (ex is HttpRequestException { HttpRequestError: HttpRequestError.Unknown, StatusCode: null, InnerException: null } && (Wire.IsGated || Wire.IsOffline))
            return TransferFault.Dns;
        return TransferRules.Classify(ex);
    }

    /// <summary>The words of a timer that fired, for the log line ("" when none did).</summary>
    public string TimerDetail => _fired switch
    {
        WireTimer.Headers => "no response headers in " + (_headersMs / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture) + " s",
        WireTimer.Idle => "no byte for " + (_idleMs / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture) + " s",
        _ => "",
    };

    void Arm(WireTimer which, int ms)
    {
        _armed = which;
        try { _timers.CancelAfter(ms); } catch (ObjectDisposedException) { }
    }

    void Disarm()
    {
        _armed = WireTimer.None;
        try { _timers.CancelAfter(Timeout.Infinite); } catch (ObjectDisposedException) { }
    }

    public void Dispose() => _timers.Dispose();
}

// ══ the bandwidth cap and the playback hold (§5.3, §5.5) ═════════════════════════════════════════════════════════════

/// <summary>The one pacer of every worker: the user's cap as a <see cref="Bucket"/>, and the playback hold, which stops
/// every read at once while playback is <see cref="PlaybackDemand.Urgent"/>. Any thread; set by the scheduler.</summary>
internal sealed class TransferPacer
{
    const int HaltPollMs = 100;

    readonly Bucket _bucket = new();
    long _cap;
    int _halted;

    /// <summary>The user's cap in bytes per second; 0: none.</summary>
    public long Cap => Volatile.Read(ref _cap);

    public void SetCap(long bytesPerSecond)
    {
        long cap = Math.Max(0, bytesPerSecond);
        Volatile.Write(ref _cap, cap);
        _bucket.SetRate(cap);
    }

    /// <summary>Playback is urgent: stop reading now (true), or go on (false).</summary>
    public void Halt(bool on) => Volatile.Write(ref _halted, on ? 1 : 0);

    public bool Halted => Volatile.Read(ref _halted) != 0;

    /// <summary>The size of the next socket read: <paramref name="max"/>, or an eighth of a second of the cap while one
    /// is set, so a capped stream arrives in small, even steps.</summary>
    public int ReadSize(int max)
    {
        long cap = Volatile.Read(ref _cap);
        return cap <= 0 ? max : (int)Math.Clamp(cap / 8, Math.Min(4_096, max), max);
    }

    /// <summary>Pay for <paramref name="bytes"/> just read; completes at once unless the cap asks for a wait. Paying after
    /// the read (not reserving the request size before it) keeps the rate exact when a read returns less than asked.</summary>
    public ValueTask PayAsync(int bytes, CancellationToken ct)
    {
        long ticks = _bucket.Reserve(bytes, Stopwatch.GetTimestamp());
        if (ticks <= 0) return default;
        int ms = (int)Math.Clamp((ticks * 1000 + Stopwatch.Frequency - 1) / Stopwatch.Frequency, 1, 60_000);
        return new ValueTask(Task.Delay(ms, ct));
    }

    /// <summary>A managed run's ticket (§3.4): pay for <paramref name="bytes"/> in the shared bucket and return the wait in
    /// milliseconds before the provider's next read; 0 almost always.</summary>
    public int ReserveMs(int bytes)
    {
        long ticks = _bucket.Reserve(bytes, Stopwatch.GetTimestamp());
        return ticks <= 0 ? 0 : (int)Math.Clamp((ticks * 1000 + Stopwatch.Frequency - 1) / Stopwatch.Frequency, 1, 60_000);
    }

    /// <summary>Wait while playback holds the link.</summary>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    public async ValueTask WaitWhileHaltedAsync(CancellationToken ct)
    {
        while (Halted) await Task.Delay(HaltPollMs, ct).ConfigureAwait(false);
    }
}

// ══ one client per provider (§5.2, §9.2) ═════════════════════════════════════════════════════════════════════════════

/// <summary>The providers' HTTP clients. A run takes a lease for its whole length; <see cref="ReplaceAll"/> (a wake: the
/// pooled connections are dead) retires every client, and a retired one is disposed when its last lease ends. Any thread.</summary>
internal sealed class TransferClients : IDisposable
{
    internal sealed class Entry(HttpClient http)
    {
        public readonly HttpClient Http = http;
        public int Leases;
        public bool Retired;
    }

    readonly Dictionary<string, Entry> _live = new(StringComparer.Ordinal);
    readonly object _gate = new();
    int _connectTimeoutMs = 15_000;

    /// <summary>The connect timer of the clients built from now on (<see cref="TransferOptions.ConnectTimeoutMs"/>).</summary>
    public int ConnectTimeoutMs
    {
        get => Volatile.Read(ref _connectTimeoutMs);
        set => Volatile.Write(ref _connectTimeoutMs, Math.Max(1, value));
    }

    /// <summary>The live client of <paramref name="provider"/>, built on first use. Dispose the lease once, when the run ends.</summary>
    public Lease Take(ITransferProvider provider)
    {
        lock (_gate)
        {
            if (!_live.TryGetValue(provider.Id, out Entry? entry))
            {
                entry = new Entry(TransferHttp.Build(provider.Facts, ConnectTimeoutMs));
                _live[provider.Id] = entry;
            }
            entry.Leases++;
            return new Lease(this, entry);
        }
    }

    /// <summary>A wake: every client is retired and the next lease builds a new one.</summary>
    public void ReplaceAll()
    {
        lock (_gate)
        {
            foreach (Entry entry in _live.Values) Retire(entry);
            _live.Clear();
        }
    }

    /// <summary>A provider left (or its facts changed): its client is retired.</summary>
    public void Forget(string providerId)
    {
        lock (_gate)
        {
            if (_live.Remove(providerId, out Entry? entry)) Retire(entry);
        }
    }

    public void Dispose() => ReplaceAll();

    static void Retire(Entry entry)
    {
        entry.Retired = true;
        if (entry.Leases == 0) entry.Http.Dispose();
    }

    void Release(Entry entry)
    {
        lock (_gate)
        {
            entry.Leases--;
            if (entry.Retired && entry.Leases == 0) entry.Http.Dispose();
        }
    }

    /// <summary>One run's hold on a client.</summary>
    public sealed class Lease : IDisposable
    {
        readonly TransferClients _owner;
        readonly Entry _entry;
        int _released;

        internal Lease(TransferClients owner, Entry entry) { _owner = owner; _entry = entry; }

        public HttpClient Http => _entry.Http;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) _owner.Release(_entry);
        }
    }
}

// ══ per host: AIMD windows, the circuit breaker, stats (§5.1, §7, §10) ═══════════════════════════════════════════════

/// <summary>Whether a host takes another transfer now (<see cref="TransferHosts.Admit"/>).</summary>
internal enum HostAdmit : byte
{
    /// <summary>Start it.</summary>
    Ok,
    /// <summary>The window is full: the row waits as <see cref="BlockReason.Queued"/> and the host counts as saturated.</summary>
    Full,
    /// <summary>The host asked for quiet (Retry-After on a 429 or 503): the row waits as <see cref="BlockReason.Queued"/>.</summary>
    Quiet,
    /// <summary>The circuit is open: the row waits as <see cref="BlockReason.HostDown"/> (a mirror on another host may run).</summary>
    Open,
    /// <summary>The circuit's time is up: this one row may go as the probe; <see cref="TransferHosts.Started"/> sends it.</summary>
    Probe,
}

/// <summary>One host. The window, the breaker and the stats are the scheduler's; the Note* counters are written by
/// workers (Interlocked) and drained by <see cref="TransferHosts.Tick"/>.</summary>
internal sealed class TransferHost
{
    public readonly string Key;
    /// <summary>Scheduler thread.</summary>
    public HostWindow Window;
    /// <summary>Transfers holding a connection to this host now. Scheduler thread (Started / Ended).</summary>
    public int Running { get; internal set; }

    // the breaker (scheduler thread)
    internal int BreakerFaults, BreakerOpens, TlsInARow;
    internal long OpenUntilMs, QuietUntilMs, LastGoodUtcMs, RttBaseAtMs, LastTickMs, TouchedMs;
    internal bool Open, ProbeOut;
    internal int WaitingMarks;

    // the stats (scheduler thread, except _requests)
    internal long Faults, Throttles;
    internal sbyte RangesOk = -1;
    internal bool Dirty;

    // from workers (any thread)
    long _bytes, _rttSumMicros, _requests;
    int _rttCount;

    internal TransferHost(string key, HostWindow window, long nowMs)
    {
        Key = key;
        Window = window;
        LastTickMs = TouchedMs = nowMs;
    }

    /// <summary>Requests sent to this host (any thread).</summary>
    public long Requests => Volatile.Read(ref _requests);

    /// <summary>Worker: a request leaves.</summary>
    public void NoteRequest() => Interlocked.Increment(ref _requests);

    /// <summary>Worker: bytes arrived from this host (every byte on the wire, a discarded prefix too).</summary>
    public void NoteBytes(int n) => Interlocked.Add(ref _bytes, n);

    /// <summary>Worker: one time-to-headers sample.</summary>
    public void NoteHeaders(double ms)
    {
        if (!(ms >= 0)) return;
        Interlocked.Add(ref _rttSumMicros, (long)(ms * 1000));
        Interlocked.Increment(ref _rttCount);
    }

    internal long TakeBytes() => Interlocked.Exchange(ref _bytes, 0);

    internal bool TakeRtt(out double meanMs)
    {
        int n = Interlocked.Exchange(ref _rttCount, 0);
        long sum = Interlocked.Exchange(ref _rttSumMicros, 0);
        meanMs = n > 0 ? sum / 1000.0 / n : 0;
        return n > 0;
    }

    internal void Seed(long requests) => Volatile.Write(ref _requests, requests);
}

/// <summary>One <c>host_stats</c> row (§10), for the database batch.</summary>
internal readonly record struct HostStatsRow(
    string Host, long UpdatedUtcMs, long RateBps, int WindowLimit, int RttMs, long Requests, long Faults, long Throttles, sbyte RangesOk);

/// <summary>One entry of the diag snapshot's <c>"hosts"</c> (§13.3).</summary>
internal readonly record struct HostSnapshot(
    string Host, int Limit, int Cap, bool Probing, long BestBps, int RttMs, int RttBaseMs, long HoldMs, string Circuit,
    long Requests, long Faults, long Throttles, int Running);

/// <summary>Every host the engine talks to. SCHEDULER THREAD ONLY, apart from the workers' Note* calls on a
/// <see cref="TransferHost"/>. Times are <see cref="TransferNet.NowMs"/> (monotonic) unless named Utc.</summary>
internal sealed class TransferHosts
{
    /// <summary>The RTT base is the lowest time-to-headers of the last 5 min.</summary>
    const long RttBaseLifeMs = 5 * 60_000;
    /// <summary>A tick longer than this (a sleep, a stalled scheduler) adds no saturated time.</summary>
    const long MaxTickMs = 1_000;
    /// <summary>What a congestion fault without Retry-After holds the window for.</summary>
    const long CongestionHoldMs = 30_000;
    /// <summary>Kept in memory (and in host_stats): the most recently used hosts.</summary>
    const int MaxHosts = 64;

    readonly Dictionary<string, TransferHost> _hosts = new(StringComparer.Ordinal);

    public int Count => _hosts.Count;

    /// <summary>The host of <paramref name="url"/>, made with a fresh window on first use. <paramref name="providerCap"/>
    /// and <paramref name="planCap"/> lower its ceiling (§5.1: min(provider, plan, 6)).</summary>
    public TransferHost Get(Uri url, int providerCap, int planCap, long nowMs) => Get(TransferHttp.HostKey(url), providerCap, planCap, nowMs);

    public TransferHost Get(string key, int providerCap, int planCap, long nowMs)
    {
        int cap = TransferRules.HostCap(providerCap, planCap);
        if (!_hosts.TryGetValue(key, out TransferHost? h))
        {
            h = new TransferHost(key, TransferRules.NewWindow(cap), nowMs);
            _hosts[key] = h;
            Prune(nowMs);
        }
        else if (cap < h.Window.Cap) ApplyCap(h, cap);
        h.TouchedMs = nowMs;
        return h;
    }

    public TransferHost? Find(string key) => _hosts.TryGetValue(key, out TransferHost? h) ? h : null;

    /// <summary>A host remembered in <c>host_stats</c> (§10): the next session starts at the limit it settled at (at most 4).</summary>
    public void Seed(in HostStatsRow row, long nowMs)
    {
        var h = new TransferHost(row.Host, TransferRules.NewWindow(TransferRules.GlobalLimit, row.WindowLimit), nowMs)
        {
            Faults = row.Faults, Throttles = row.Throttles, RangesOk = row.RangesOk,
        };
        h.Window.BestRate = row.RateBps;
        if (row.RttMs > 0) h.Window.RttNowMs = row.RttMs;
        h.Seed(row.Requests);
        _hosts[row.Host] = h;
    }

    /// <summary>Lower (never raise) a host's ceiling: a plan or a provider with a smaller cap.</summary>
    public static void ApplyCap(TransferHost h, int cap)
    {
        h.Window.Cap = Math.Max(1, cap);
        if (h.Window.Limit > h.Window.Cap) { h.Window.Limit = h.Window.Cap; h.Dirty = true; }
    }

    // ── admission ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>May another transfer start on <paramref name="h"/> now? A <see cref="HostAdmit.Full"/> answer marks the
    /// host as having a row waiting (the "saturated" half of §5.1's window).</summary>
    public static HostAdmit Admit(TransferHost h, long nowMs)
    {
        if (h.Open)
        {
            if (nowMs < h.OpenUntilMs || h.ProbeOut) return HostAdmit.Open;
            return h.Running == 0 ? HostAdmit.Probe : HostAdmit.Open;
        }
        if (nowMs < h.QuietUntilMs) return HostAdmit.Quiet;
        if (h.Running >= h.Window.Limit) { h.WaitingMarks++; return HostAdmit.Full; }
        return HostAdmit.Ok;
    }

    /// <summary>The block reason of an answer that is not a start; <see cref="BlockReason.None"/> for Ok and Probe.</summary>
    public static BlockReason ReasonOf(HostAdmit admit) => admit switch
    {
        HostAdmit.Full or HostAdmit.Quiet => BlockReason.Queued,
        HostAdmit.Open => BlockReason.HostDown,
        _ => BlockReason.None,
    };

    /// <summary>A transfer took a connection to <paramref name="h"/>.</summary>
    public static void Started(TransferHost h, long nowMs)
    {
        h.Running++;
        h.TouchedMs = nowMs;
        if (h.Open && nowMs >= h.OpenUntilMs) h.ProbeOut = true;
    }

    /// <summary>A transfer let go of <paramref name="h"/> (any ending: done, fault, park, cancel).</summary>
    public static void Ended(TransferHost h, long nowMs)
    {
        h.Running = Math.Max(0, h.Running - 1);
        h.TouchedMs = nowMs;
    }

    /// <summary>How many running transfers are over the host's limit after a decrease: the scheduler parks that many of
    /// the newest (resume points kept, no attempt counted).</summary>
    public static int OverLimit(TransferHost h) => Math.Max(0, h.Running - h.Window.Limit);

    // ── outcomes ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The host answered properly (a 2xx we can read): the breaker closes, the TLS streak ends.</summary>
    public static void Answered(TransferHost h, long nowUtcMs, sbyte rangesOk = -1)
    {
        h.BreakerFaults = 0;
        h.TlsInARow = 0;
        h.LastGoodUtcMs = nowUtcMs;
        if (h.Open)
        {
            h.Open = false;
            h.ProbeOut = false;
            h.BreakerOpens = 0;
            Log.Info("transfers", "transfers.host " + h.Key + " circuit closed");
        }
        if (rangesOk >= 0 && rangesOk != h.RangesOk) h.RangesOk = rangesOk;
        h.Dirty = true;
    }

    /// <summary>A run on <paramref name="h"/> ended with <paramref name="fault"/>. Applies the congestion decrease (429,
    /// 503 / 408, a stall, a connect timeout: halve at once), the Retry-After quiet (no request to the host until then),
    /// the circuit breaker (5 Connect / ServerError / Stall in a row open it for 30 s, then 1, 2, 5 min; a failed probe
    /// opens it again) and the stats. Returns the host's new limit.</summary>
    /// <param name="status">The HTTP status of the answer, 0 when none came.</param>
    public static int Faulted(TransferHost h, TransferFault fault, bool timedOut, int status, int retryAfterSeconds, long nowMs)
    {
        if (fault is TransferFault.None or TransferFault.Cancelled) return h.Window.Limit;
        if (IsWireFault(fault)) { h.Faults++; h.Dirty = true; }
        if (fault == TransferFault.Throttled) h.Throttles++;
        if (fault == TransferFault.RangeIgnored) h.RangesOk = 0;
        h.TlsInARow = fault == TransferFault.Tls ? h.TlsInARow + 1 : 0;

        if (TransferRules.Halves(fault, timedOut))
        {
            int before = h.Window.Limit;
            long hold = retryAfterSeconds > 0 ? Math.Min(retryAfterSeconds, 3_600) * 1_000L : CongestionHoldMs;
            TransferRules.Decrease(ref h.Window, nowMs, halve: true, holdMs: hold);
            if (h.Window.Limit != before)
                Log.Info("transfers", "transfers.host " + h.Key + " limit " + before + "->" + h.Window.Limit + " (" + fault + ")");
        }
        if (retryAfterSeconds > 0 && fault is TransferFault.Throttled or TransferFault.ServerBusy)
            h.QuietUntilMs = Math.Max(h.QuietUntilMs, nowMs + Math.Min(retryAfterSeconds, 3_600) * 1_000L);

        if (TransferRules.FeedsBreaker(fault))
        {
            h.BreakerFaults++;
            if (h.Open ? h.ProbeOut : h.BreakerFaults >= TransferRules.BreakerThreshold) OpenCircuit(h, nowMs);
        }
        else if (status > 0 || Answers(fault))
        {
            // The server answered (with a refusal or a page we cannot use): the line to it works.
            h.BreakerFaults = 0;
            if (h.Open) { h.Open = false; h.ProbeOut = false; h.BreakerOpens = 0; }
        }
        return h.Window.Limit;
    }

    static void OpenCircuit(TransferHost h, long nowMs)
    {
        h.BreakerOpens = Math.Min(h.BreakerOpens + 1, 8);
        h.Open = true;
        h.ProbeOut = false;
        h.OpenUntilMs = nowMs + TransferRules.BreakerOpenMs(h.BreakerOpens);
        h.BreakerFaults = 0;
        h.Dirty = true;
        Log.Info("transfers", "transfers.host " + h.Key + " circuit open for " + TransferRules.BreakerOpenMs(h.BreakerOpens) / 1000 + " s");
    }

    /// <summary>§7, Tls: three in a row on one host with the clock within a day of the last good response is a broken
    /// chain, not a passing fault: the row fails. Otherwise the clock is suspect and the backoff goes on.</summary>
    public static bool TlsGivesUp(TransferHost h, long nowUtcMs)
        => h.TlsInARow >= 3 && h.LastGoodUtcMs != 0 && Math.Abs(nowUtcMs - h.LastGoodUtcMs) < 86_400_000L;

    /// <summary>Faults the host's stats count: the wire's, not the disk's or our own.</summary>
    static bool IsWireFault(TransferFault f) => f is TransferFault.Dns or TransferFault.Connect or TransferFault.Tls
        or TransferFault.Reset or TransferFault.EarlyEnd or TransferFault.Stall or TransferFault.Auth or TransferFault.Gone
        or TransferFault.Throttled or TransferFault.ServerBusy or TransferFault.ServerError or TransferFault.ClientError
        or TransferFault.RangeNotSatisfiable or TransferFault.ValidatorChanged or TransferFault.LengthMismatch
        or TransferFault.CaptivePortal;

    /// <summary>Faults that are an answer from the server even without a status we kept.</summary>
    static bool Answers(TransferFault f) => f is TransferFault.Auth or TransferFault.Gone or TransferFault.Throttled
        or TransferFault.ServerBusy or TransferFault.ClientError or TransferFault.RangeNotSatisfiable or TransferFault.RangeIgnored
        or TransferFault.ValidatorChanged or TransferFault.LengthMismatch;

    // ── the tick: windows and RTT (§5.1) ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Scheduler, each tick after Admit: drain the workers' counters, add saturated time (every slot busy AND a
    /// row waiting for the host) and its bytes, close a window after 8 s of it (<see cref="TransferRules.OnWindowEnd"/>),
    /// and age the RTT base. <paramref name="playbackStreaming"/>: no window grows. True when any limit changed (the
    /// scheduler then admits again, or parks down to the new limit).</summary>
    public bool Tick(long nowMs, bool playbackStreaming)
    {
        bool changed = false;
        foreach (TransferHost h in _hosts.Values)
        {
            long bytes = h.TakeBytes();
            if (h.TakeRtt(out double rtt))
            {
                double baseBefore = h.Window.RttBaseMs;
                TransferRules.SampleRtt(ref h.Window, rtt);
                if (h.Window.RttBaseMs != baseBefore) h.RttBaseAtMs = nowMs;
            }
            if (h.Window.RttBaseMs > 0 && nowMs - h.RttBaseAtMs > RttBaseLifeMs)
            {
                h.Window.RttBaseMs = h.Window.RttNowMs;                 // forget a base older than 5 min
                h.RttBaseAtMs = nowMs;
            }

            long dt = Math.Clamp(nowMs - h.LastTickMs, 0, MaxTickMs);
            h.LastTickMs = nowMs;
            bool saturated = h.Running > 0 && h.Running >= h.Window.Limit && h.WaitingMarks > 0;
            h.WaitingMarks = 0;
            if (!saturated) continue;
            h.Window.SaturatedMs += dt;
            h.Window.WindowBytes += bytes;
            if (h.Window.SaturatedMs < TransferRules.WindowMs) continue;

            int before = h.Window.Limit;
            TransferRules.OnWindowEnd(ref h.Window, nowMs, playbackStreaming);
            if (h.Window.Limit != before)
            {
                changed = true;
                h.Dirty = true;
                Log.Info("transfers", "transfers.host " + h.Key + " limit " + before + "->" + h.Window.Limit
                    + (h.Window.Probing ? " (probe)" : h.Window.Limit < before ? " (probe did not pay, hold " + Math.Max(0, h.Window.HoldUntilMs - nowMs) / 1000 + " s)" : ""));
            }
        }
        return changed;
    }

    /// <summary>A wake (§9.2): windows, RTT baselines and breakers back to their start values; a time step across a sleep
    /// would poison an EWMA. The stats stay.</summary>
    public void ResetAfterWake(long nowMs)
    {
        foreach (TransferHost h in _hosts.Values)
        {
            h.Window = TransferRules.NewWindow(h.Window.Cap);
            h.TakeBytes();
            h.TakeRtt(out _);
            h.Open = h.ProbeOut = false;
            h.BreakerFaults = h.BreakerOpens = h.TlsInARow = 0;
            h.QuietUntilMs = h.OpenUntilMs = 0;
            h.WaitingMarks = 0;
            h.LastTickMs = h.RttBaseAtMs = nowMs;
        }
    }

    /// <summary>Over <see cref="MaxHosts"/>: forget the least recently used hosts that hold no connection.</summary>
    void Prune(long nowMs)
    {
        while (_hosts.Count > MaxHosts)
        {
            TransferHost? oldest = null;
            foreach (TransferHost h in _hosts.Values)
                if (h.Running == 0 && (oldest is null || h.TouchedMs < oldest.TouchedMs)) oldest = h;
            if (oldest is null || nowMs - oldest.TouchedMs < 1_000) return;
            _hosts.Remove(oldest.Key);
        }
    }

    // ── what leaves: the batch and the snapshot ──────────────────────────────────────────────────────────────────────

    /// <summary>The hosts whose figures changed since the last batch, as <c>host_stats</c> rows (§10: batched every 2 s).</summary>
    public void TakeDirty(List<HostStatsRow> into, long nowUtcMs)
    {
        foreach (TransferHost h in _hosts.Values)
        {
            if (!h.Dirty) continue;
            h.Dirty = false;
            into.Add(new HostStatsRow(h.Key, nowUtcMs, (long)h.Window.BestRate, h.Window.Limit, (int)Math.Round(h.Window.RttNowMs),
                h.Requests, h.Faults, h.Throttles, h.RangesOk));
        }
    }

    /// <summary>The diag snapshot's <c>"hosts"</c>.</summary>
    public void Snapshot(List<HostSnapshot> into, long nowMs)
    {
        foreach (TransferHost h in _hosts.Values)
        {
            string circuit = !h.Open ? "closed" : h.ProbeOut ? "probing" : nowMs >= h.OpenUntilMs ? "half-open" : "open";
            into.Add(new HostSnapshot(h.Key, h.Window.Limit, h.Window.Cap, h.Window.Probing, (long)h.Window.BestRate,
                (int)Math.Round(h.Window.RttNowMs), (int)Math.Round(h.Window.RttBaseMs), Math.Max(0, h.Window.HoldUntilMs - nowMs),
                circuit, h.Requests, h.Faults, h.Throttles, h.Running));
        }
    }
}

// ══ the environment the gates read (§4.1 SampleEnvironment; offline plan 3.3, 4.5) ═══════════════════════════════════

/// <summary>The scheduler's reading of the machine. Network facts come from <see cref="Connectivity.Now"/> (the one home of
/// "is there a network": the engine does not subscribe the OS itself, so the Downloads page and the shell strip never
/// disagree); metered from <c>Platform.Network.Current</c>; battery and battery saver from
/// <see cref="PowerSession.ReadPower"/> at most every 2 s (the ambient tick's cadence). All any-thread reads; no signal is
/// touched. SCHEDULER THREAD.
/// <para>Connectivity to environment (offline plan 4.5): Online and Connecting → online; NoNetwork → offline; Portal →
/// online with <c>Portal</c> (the gate says CaptivePortal); ServiceDown → online (rows wait by their own faults);
/// OfflineMode → offline with <see cref="Forced"/> (the row's detail is "mode").</para></summary>
internal sealed class TransferAmbient
{
    const long PowerEveryMs = 2_000;

    long _powerAtMs = long.MinValue / 2, _onlineSinceMs;
    bool _onBattery, _saver, _online;

    /// <summary>The last sample's network is off because the user chose Offline mode (the Offline gate's detail "mode").</summary>
    public bool Forced { get; private set; }

    /// <summary>The network state the last sample read.</summary>
    public NetState Net { get; private set; } = NetState.Connecting;

    /// <summary>Read the machine now. <paramref name="playback"/> is the composition root's delegate's answer.</summary>
    public TransferEnvironment Sample(long nowMs, PlaybackDemand playback)
    {
        NetSnapshot net = Connectivity.Now;
        Net = net.State;
        Forced = net.State == NetState.OfflineMode;
        bool online = net.State is not (NetState.NoNetwork or NetState.OfflineMode);
        bool portal = net.State == NetState.Portal;
        if (online != _online) { _online = online; _onlineSinceMs = nowMs; }

        if (nowMs - _powerAtMs >= PowerEveryMs) ReadPower(nowMs);
        bool metered = Platform.Network.Current.IsMetered;
        DateTime local = DateTime.Now;
        return new TransferEnvironment(online, portal, metered, _onBattery, _saver, playback, local.Hour * 60 + local.Minute);
    }

    /// <summary>How long the network has read online (0 while it does not): a wake admits after Online plus 2 s (§9.2).</summary>
    public long OnlineForMs(long nowMs) => _online ? Math.Max(0, nowMs - _onlineSinceMs) : 0;

    /// <summary>A wake: read the power again at the next sample.</summary>
    public void AfterWake() => _powerAtMs = long.MinValue / 2;

    /// <summary>The Offline gate's <c>block_detail</c>: "mode" when the user chose it (the chip reads "Offline mode", not
    /// "No connection").</summary>
    public string OfflineDetail => Forced ? "mode" : "";

    /// <summary>ANY THREAD: a response was a page where a file was promised (<see cref="TransferFault.CaptivePortal"/>).
    /// The evidence goes to Connectivity, which folds it into <see cref="NetState.Portal"/> and clears it on the next proper
    /// provider answer or OS change; the gate follows at the next sample.</summary>
    public static void NotePortal(string hostKey) => Connectivity.ReportPortal("transfers " + hostKey);

    void ReadPower(long nowMs)
    {
        _powerAtMs = nowMs;
        try
        {
            PowerStatus p = PowerSession.ReadPower();
            _saver = p.EnergySaverOn;
            _onBattery = p.HasBattery && p.Source == PowerSource.Dc;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _saver = false;                                             // a failed read resolves plugged, as the ambient tick does
            _onBattery = false;
        }
    }
}

/// <summary>The network file's clock.</summary>
internal static class TransferNet
{
    static readonly long s_ticksPerMs = Math.Max(1, Stopwatch.Frequency / 1000);

    /// <summary>Monotonic milliseconds (§9.3: every in-process wait, window and timer uses Stopwatch).</summary>
    public static long NowMs => Stopwatch.GetTimestamp() / s_ticksPerMs;
}
