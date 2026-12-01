using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Wavee.Sdk;

namespace Wavee.Module.Radio;

internal sealed partial class RadioBrowserDirectory : IDisposable
{
    private const string DiscoveryHost = "all.api.radio-browser.info";
    private const string EventSearch = "radio.directory.search";
    private const string EventLookup = "radio.directory.lookup";
    private const string EventClick = "radio.directory.click";
    private const int PageSize = 24;
    private const int MaxOffset = 10_000;
    private const int MaxMirrors = 12;
    private const int MaxResponseBytes = 512 * 1024;
    private static readonly TimeSpan RequestBudget = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AttemptBudget = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MirrorFreshness = TimeSpan.FromHours(1);

    private readonly object _gate = new();
    private readonly HttpClient _http;
    private readonly Action<ModuleLogLevel, string> _log;
    private readonly Dictionary<string, Flight> _flights = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _mirrorCooldown = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _discovery = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private string? _preferredMirror;
    private bool _probingAfterRateLimit;
    private long _discoverAgainAt;
    private string _availability = "unknown";

    internal RadioBrowserDirectory(ModuleContext ctx, Action<ModuleLogLevel, string> log)
    {
        _log = log;
        _cachePath = string.IsNullOrWhiteSpace(ctx.DataDir) ? null : Path.Combine(ctx.DataDir, "radio-directory-v1.json");
        _cacheBudget = ctx.CacheBudgetBytes > 0
            ? (int)Math.Min(ctx.CacheBudgetBytes, DefaultCacheBudget)
            : DefaultCacheBudget;
        _snapshot = LoadSnapshot();

        _http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = false,
            ConnectTimeout = AttemptBudget,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _http.DefaultRequestHeaders.UserAgent.Add(RadioModule.ServiceUserAgent(ctx.HostVersion));
    }

    internal async ValueTask<RadioSearchResult> SearchAsync(RadioSearchRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string operation = Operation(request.OperationId);
        long started = Stopwatch.GetTimestamp();
        if (SearchPath(request) is not { } path)
        {
            var invalid = ReadResult.Failed(RadioDirectory.ErrorInvalidRequest, "invalid-request");
            LogRead(EventSearch, operation, started, invalid, 0, null);
            return new RadioSearchResult([], null, false, null, invalid.Error);
        }

        long now = Now();
        DirectorySearchPage? page = CachedPage(path, now);
        if (!request.ForceRefresh && page is not null &&
            (request.PreferCache || WithinAge(page.SavedAt, now, SearchFreshness)))
        {
            bool fresh = WithinAge(page.SavedAt, now, SearchFreshness);
            LogRead(EventSearch, operation, started, ReadResult.Cache, page.Stations.Length, page.SavedAt);
            return new RadioSearchResult(page.Stations, page.NextOffset, true, null,
                fresh ? null : RadioDirectory.ErrorUnavailable);
        }

        ReadResult result = await ReadSharedAsync(path, EventSearch, operation, ct).ConfigureAwait(false);
        if (result.Stations is { } rows)
        {
            RadioStationResult[] stations = KnownStations(rows.Take(PageSize));
            int? next = rows.Length > PageSize && request.Offset + PageSize <= MaxOffset
                ? request.Offset + PageSize
                : null;
            RememberPage(new DirectorySearchPage(path, Now(), stations, next));
            LogRead(EventSearch, operation, started, result, stations.Length, null);
            return new RadioSearchResult(stations, next, false, null, null);
        }

        page = CachedPage(path, Now());
        LogRead(EventSearch, operation, started, result, page?.Stations.Length ?? 0, page?.SavedAt);
        return new RadioSearchResult(page?.Stations ?? [], page?.NextOffset, page is not null, result.RetryAt, result.Error);
    }

    internal async ValueTask<RadioStationLookupResult> LookupAsync(RadioStationRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string operation = Operation(request.OperationId);
        long started = Stopwatch.GetTimestamp();
        if (!Guid.TryParseExact(request.Id, "D", out Guid stationGuid))
        {
            var invalid = ReadResult.Failed(RadioDirectory.ErrorInvalidRequest, "invalid-request");
            LogRead(EventLookup, operation, started, invalid, 0, null);
            return new RadioStationLookupResult(null, false, null, invalid.Error);
        }

        string id = stationGuid.ToString("D");
        long now = Now();
        DirectoryStationEntry? entry = CachedStation(id, now);
        if (!request.ForceRefresh && entry is not null && WithinAge(entry.SavedAt, now, StationFreshness))
        {
            LogRead(EventLookup, operation, started, ReadResult.Cache, 1, entry.SavedAt);
            return new RadioStationLookupResult(entry.Station, true, null, null);
        }

        ReadResult result = await ReadSharedAsync("/json/stations/byuuid/" + id, EventLookup, operation, ct).ConfigureAwait(false);
        if (result.Stations is { } rows)
        {
            RadioStationResult? station = KnownStations(rows).FirstOrDefault(s => s.Id == id);
            lock (_gate)
            {
                if (station is not null)
                {
                    RememberStations([station], Now());
                }
                else
                {
                    _snapshot = _snapshot with { Stations = _snapshot.Stations.Where(e => e.Station.Id != id).ToArray() };
                }
                SaveSnapshot();
            }
            LogRead(EventLookup, operation, started, result, station is null ? 0 : 1, null);
            return new RadioStationLookupResult(station, false, null,
                station is null ? RadioDirectory.ErrorStationNotFound : null);
        }

        entry = CachedStation(id, Now());
        LogRead(EventLookup, operation, started, result, entry is null ? 0 : 1, entry?.SavedAt);
        return new RadioStationLookupResult(entry?.Station, entry is not null, result.RetryAt, result.Error);
    }

    internal async ValueTask TuneAsync(RadioTuneRequest request, CancellationToken ct)
    {
        if (!Guid.TryParseExact(request.Id, "D", out Guid id)) return;
        string operation = Operation(request.OperationId);
        long started = Stopwatch.GetTimestamp();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, _shutdown.Token);
        ReadResult result = await FetchAsync("/json/url/" + id.ToString("D"), EventClick, operation,
            reportClick: true, lifetime.Token).ConfigureAwait(false);
        LogRead(EventClick, operation, started, result, 0, null);
    }

    internal DiagnosticsReport Diagnostics()
    {
        lock (_gate)
        {
            long now = Now();
            long? newest = _snapshot.Pages.FirstOrDefault()?.SavedAt;
            long? retryAt = RetryAtLocked(now);
            return new DiagnosticsReport([new DiagnosticsSection("Radio Browser", [
                ["Status", _snapshot.RetryAt > now ? "rate-limited" : _availability],
                ["User-Agent", _http.DefaultRequestHeaders.UserAgent.ToString()],
                ["Mirrors", AvailableMirrorsLocked(now).Length.ToString(CultureInfo.InvariantCulture)],
                ["Last success (UTC)", DiagnosticDate(_snapshot.LastSuccess)],
                ["Newest cached page", newest is long saved
                    ? Math.Max(0, now - saved).ToString(CultureInfo.InvariantCulture) + " ms ago" : "None"],
                ["Retry after (UTC)", DiagnosticDate(retryAt ?? 0)],
            ])]);
        }
    }

    private sealed class Flight(CancellationTokenSource stop, Task<ReadResult> result)
    {
        public readonly CancellationTokenSource Stop = stop;
        public readonly Task<ReadResult> Result = result;
        public int Waiters;
    }

    private readonly record struct ReadResult(BrowserStation[]? Stations, string? Error, string Outcome,
        long? RetryAt = null, int Attempts = 0, string? Mirror = null, int? Status = null)
    {
        public static ReadResult Failed(string error, string outcome, long? retryAt = null)
            => new(null, error, outcome, retryAt);

        public static readonly ReadResult Cache = new(null, null, "cache");
    }

    private async Task<ReadResult> ReadSharedAsync(string path, string eventName, string operation, CancellationToken ct)
    {
        Flight flight;
        lock (_gate)
        {
            if (!_flights.TryGetValue(path, out Flight? pending))
            {
                CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
                pending = new Flight(stop, Task.Run(() => FetchAsync(path, eventName, operation, reportClick: false, stop.Token)));
                _flights.Add(path, pending);
            }
            flight = pending;
            flight.Waiters++;
        }

        try
        {
            return await flight.Result.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _log(ModuleLogLevel.Debug, $"{eventName} op={operation} outcome=cancelled");
            throw;
        }
        finally
        {
            bool drop;
            lock (_gate)
            {
                drop = --flight.Waiters == 0;
                if (drop) _flights.Remove(path);
            }
            if (drop)
            {
                flight.Stop.Cancel();
                _ = flight.Result.ContinueWith(static (task, state) =>
                {
                    _ = task.Exception;
                    ((CancellationTokenSource)state!).Dispose();
                }, flight.Stop, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
    }

    private async Task<ReadResult> FetchAsync(string path, string eventName, string operation, bool reportClick,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        bool recoveryProbe;
        lock (_gate)
        {
            long now = Now();
            if (_snapshot.RetryAt > now || _probingAfterRateLimit || (reportClick && _snapshot.RetryAt != 0))
                return ReadResult.Failed(RadioDirectory.ErrorRateLimited, "provider-cooldown", _snapshot.RetryAt);
            recoveryProbe = _snapshot.RetryAt > 0;
            _probingAfterRateLimit = recoveryProbe;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(RequestBudget);
        string? mirror = null;
        int attempts = 0;
        int? status = null;
        string outcome = "no-mirror";
        try
        {
            await DiscoverMirrorsAsync(operation, deadline.Token).ConfigureAwait(false);
            string[] mirrors;
            lock (_gate) mirrors = AvailableMirrorsLocked(Now());

            foreach (string candidate in mirrors.Take(reportClick ? 1 : 2))
            {
                lock (_gate)
                {
                    if (_snapshot.RetryAt > Now())
                        return new(null, RadioDirectory.ErrorRateLimited, "provider-cooldown", _snapshot.RetryAt, attempts);
                }
                mirror = candidate;
                status = null;
                attempts++;
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                attempt.CancelAfter(AttemptBudget);
                try
                {
                    using HttpResponseMessage response = await _http.GetAsync(Endpoint(mirror, path),
                        HttpCompletionOption.ResponseHeadersRead, attempt.Token).ConfigureAwait(false);
                    status = (int)response.StatusCode;
                    if (status == 429)
                    {
                        long retryAt = RateLimit(response.Headers.RetryAfter, mirror, Now());
                        return new(null, RadioDirectory.ErrorRateLimited, "rate-limited", retryAt, attempts, mirror, status);
                    }
                    if (response.IsSuccessStatusCode)
                    {
                        BrowserStation[] page = reportClick ? [] : await ReadJsonAsync(response,
                            RadioBrowserJson.Default.BrowserStationArray, attempt.Token).ConfigureAwait(false);
                        if (!reportClick)
                            NoteSuccess(mirror);
                        return new(page, null, "ok", null, attempts, mirror, status);
                    }
                    if (status >= 400 && status < 500 && status != 408)
                        return new(null, RadioDirectory.ErrorInvalidRequest, "http-client", null, attempts, mirror, status);

                    outcome = "http-unavailable";
                    CoolMirror(mirror, status == 503 ? response.Headers.RetryAfter : null, Now());
                }
                catch (OperationCanceledException) when (!deadline.IsCancellationRequested)
                {
                    outcome = "timeout";
                    CoolMirror(mirror, null, Now());
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
                {
                    outcome = ex is JsonException ? "invalid-payload" : "connection-failed";
                    CoolMirror(mirror, null, Now());
                }

                _log(ModuleLogLevel.Debug, $"{eventName}.attempt op={operation} attempt={attempts} mirror={mirror} " +
                    $"status={status?.ToString(CultureInfo.InvariantCulture) ?? "-"} outcome={outcome}");
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            outcome = "timeout";
        }
        finally
        {
            if (recoveryProbe) FinishRecoveryProbe(ct.IsCancellationRequested);
        }

        lock (_gate)
        {
            long now = Now();
            if (!reportClick)
                SetAvailabilityLocked(_snapshot.RetryAt > now ? "rate-limited" : "unavailable");
            string error = _snapshot.RetryAt > now ? RadioDirectory.ErrorRateLimited : RadioDirectory.ErrorUnavailable;
            return new(null, error, outcome, RetryAtLocked(now), attempts, mirror, status);
        }
    }

    private async Task DiscoverMirrorsAsync(string operation, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!DiscoveryDueLocked(Now())) return;
        }
        await _discovery.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                if (!DiscoveryDueLocked(Now())) return;
            }

            using var dns = CancellationTokenSource.CreateLinkedTokenSource(ct);
            dns.CancelAfter(TimeSpan.FromMilliseconds(850));
            string[] hosts;
            try
            {
                IPAddress[] addresses = await Dns.GetHostAddressesAsync(DiscoveryHost, dns.Token).ConfigureAwait(false);
                string?[] names = await Task.WhenAll(addresses.Take(MaxMirrors)
                    .Select(address => MirrorNameAsync(address, dns.Token))).ConfigureAwait(false);
                hosts = names.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
            catch (Exception ex) when (ex is SocketException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                hosts = [];
            }

            string source = "dns";
            if (hosts.Length == 0)
            {
                lock (_gate) hosts = _snapshot.Mirrors;
                source = hosts.Length > 0 ? "cache" : "https";
                if (hosts.Length == 0) hosts = await DiscoverOverHttpAsync(ct).ConfigureAwait(false);
            }

            lock (_gate)
            {
                // Cache old names as secondary candidates so a temporarily incomplete DNS answer remains usable.
                string[] available = hosts.Concat(_snapshot.Mirrors).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(MaxMirrors).ToArray();
                long now = Now();
                if (hosts.Length > 0 && source != "cache")
                {
                    _snapshot = _snapshot with { Mirrors = available, MirrorsSavedAt = now };
                    SaveSnapshot();
                }
                else
                {
                    _discoverAgainAt = now + Random.Shared.Next(12_000, 20_001);
                }
                _log(ModuleLogLevel.Debug, $"radio.directory.mirror op={operation} source={source} " +
                    $"eligible={AvailableMirrorsLocked(now).Length} outcome={(available.Length > 0 ? "ok" : "unavailable")}");
            }
        }
        finally
        {
            _discovery.Release();
        }
    }

    private bool DiscoveryDueLocked(long now)
        => _discoverAgainAt <= now && _snapshot.RetryAt <= now &&
            !WithinAge(_snapshot.MirrorsSavedAt, now, MirrorFreshness);

    private static async Task<string?> MirrorNameAsync(IPAddress address, CancellationToken ct)
    {
        try
        {
            IPHostEntry entry = await Dns.GetHostEntryAsync(address).WaitAsync(ct).ConfigureAwait(false);
            string host = entry.HostName.TrimEnd('.').ToLowerInvariant();
            return IsMirror(host) ? host : null;
        }
        catch (SocketException) { return null; }
    }

    private async Task<string[]> DiscoverOverHttpAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(950));
        try
        {
            using HttpResponseMessage response = await _http.GetAsync(Endpoint(DiscoveryHost, "/json/servers"),
                HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if ((int)response.StatusCode == 429)
                RateLimit(response.Headers.RetryAfter, DiscoveryHost, Now());
            if (!response.IsSuccessStatusCode) return [];
            BrowserMirror[] rows = await ReadJsonAsync(response, RadioBrowserJson.Default.BrowserMirrorArray, timeout.Token)
                .ConfigureAwait(false);
            return rows.Select(row => row?.Name?.TrimEnd('.').ToLowerInvariant()).OfType<string>()
                .Where(IsMirror).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxMirrors).ToArray();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException ||
            (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return [];
        }
    }

    private static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response, JsonTypeInfo<T> type, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > MaxResponseBytes)
            throw new JsonException("Radio Browser response size limit exceeded.");
        await using Stream source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var bytes = new MemoryStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (bytes.Length + count > MaxResponseBytes)
                throw new JsonException("Radio Browser response size limit exceeded.");
            bytes.Write(buffer.AsSpan(0, count));
        }
        return JsonSerializer.Deserialize(bytes.GetBuffer().AsSpan(0, (int)bytes.Length), type)
            ?? throw new JsonException("Missing Radio Browser response.");
    }

    private void NoteSuccess(string mirror)
    {
        lock (_gate)
        {
            long now = Now();
            _preferredMirror = mirror;
            _mirrorCooldown.Remove(mirror);
            bool recovered = _snapshot.RetryAt != 0 && _snapshot.RetryAt <= now;
            _snapshot = _snapshot with
            {
                LastSuccess = now,
                RetryAt = recovered ? 0 : _snapshot.RetryAt,
                RateLimitFailures = recovered ? 0 : _snapshot.RateLimitFailures,
            };
            if (_snapshot.RetryAt <= now)
                SetAvailabilityLocked("available");
            if (recovered)
                SaveSnapshot();
        }
    }

    private void FinishRecoveryProbe(bool cancelled)
    {
        lock (_gate)
        {
            long now = Now();
            if (!cancelled && _snapshot.RetryAt != 0 && _snapshot.RetryAt <= now)
            {
                _snapshot = _snapshot with { RetryAt = now + Random.Shared.Next(8000, 12_001) };
                SaveSnapshot();
            }
            _probingAfterRateLimit = false;
        }
    }

    private long RateLimit(RetryConditionHeaderValue? header, string mirror, long now)
    {
        lock (_gate)
        {
            int failures = Math.Clamp(_snapshot.RateLimitFailures, 0, 6);
            long delay = Math.Min(300_000, (8000 << failures) + Random.Shared.Next(2000));
            long retryAt = Math.Max(_snapshot.RetryAt, RetryTime(header, now) ?? now + delay);
            _snapshot = _snapshot with { RetryAt = retryAt, RateLimitFailures = failures + 1 };
            SetAvailabilityLocked("rate-limited");
            SaveSnapshot();
            _log(ModuleLogLevel.Debug, $"radio.directory.retry mirror={mirror} provider=true retryAt={retryAt}");
            return retryAt;
        }
    }

    private void CoolMirror(string mirror, RetryConditionHeaderValue? header, long now)
    {
        long retryAt = RetryTime(header, now) ?? now + Random.Shared.Next(12_000, 20_001);
        lock (_gate) _mirrorCooldown[mirror] = retryAt;
        _log(ModuleLogLevel.Debug, $"radio.directory.mirror mirror={mirror} outcome=cooldown retryAt={retryAt}");
    }

    private string[] AvailableMirrorsLocked(long now)
        => _snapshot.Mirrors.Where(m => !_mirrorCooldown.TryGetValue(m, out long due) || due <= now)
            .OrderByDescending(m => m == _preferredMirror).ToArray();

    private long? RetryAtLocked(long now)
    {
        if (_snapshot.RetryAt > now) return _snapshot.RetryAt;
        if (_snapshot.Mirrors.Length == 0) return _discoverAgainAt > now ? _discoverAgainAt : null;
        if (_snapshot.Mirrors.Any(m => !_mirrorCooldown.TryGetValue(m, out long when) || when <= now))
            return null;
        return _snapshot.Mirrors.Min(m => _mirrorCooldown[m]);
    }

    private void SetAvailabilityLocked(string status)
    {
        if (_availability == status) return;
        _availability = status;
        _log(status == "available" ? ModuleLogLevel.Info : ModuleLogLevel.Warn,
            $"radio.directory.status outcome={status}");
    }

    private void LogRead(string name, string operation, long started, ReadResult result, int count, long? saved)
    {
        string outcome = result.Outcome == "ok" && count == 0 && name != EventClick ? "no-results" : result.Outcome;
        long now = Now();
        TimeSpan ageLimit = name == EventLookup ? StationFreshness : SearchFreshness;
        string cache = saved is null ? "none" : WithinAge(saved.Value, now, ageLimit) ? "hit" : "stale";
        string age = saved is long time ? Math.Max(0, Now() - time).ToString(CultureInfo.InvariantCulture) : "-";
        string elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture);
        _log(result.Error is null ? ModuleLogLevel.Info : name == EventClick ? ModuleLogLevel.Debug : ModuleLogLevel.Warn,
            $"{name} op={operation} elapsedMs={elapsed} " +
                $"attempts={result.Attempts} mirror={result.Mirror ?? "-"} status={result.Status} count={count} " +
                $"cache={cache} ageMs={age} outcome={outcome} retryAt={result.RetryAt}");
    }

    private static string? SearchPath(RadioSearchRequest request)
    {
        string query = request.Query?.Trim() ?? "";
        string country = request.CountryCode?.Trim().ToUpperInvariant() ?? "";
        string language = request.Language?.Trim() ?? "";
        string tag = request.Tag?.Trim() ?? "";
        if (query.Length > 160 || language.Length > 64 || tag.Length > 80 || request.Offset is < 0 or > MaxOffset ||
            (country.Length != 0 && (country.Length != 2 || !country.All(char.IsAsciiLetter))))
            return null;

        // Case folding keeps the same API query and cache key for spelling-case changes.
        var path = new StringBuilder("/json/stations/search?hidebroken=true&order=clickcount&reverse=true&limit=");
        path.Append((PageSize + 1).ToString(CultureInfo.InvariantCulture));
        path.Append("&offset=").Append(request.Offset.ToString(CultureInfo.InvariantCulture));
        if (query.Length > 0) path.Append("&name=").Append(Uri.EscapeDataString(query.ToLowerInvariant()));
        if (country.Length > 0) path.Append("&countrycode=").Append(country);
        if (language.Length > 0) path.Append("&language=").Append(Uri.EscapeDataString(language.ToLowerInvariant()));
        if (tag.Length > 0) path.Append("&tag=").Append(Uri.EscapeDataString(tag.ToLowerInvariant()));
        return path.ToString();
    }

    private static RadioStationResult[] KnownStations(IEnumerable<BrowserStation> rows)
    {
        var result = new List<RadioStationResult>();
        var seen = new HashSet<Guid>();
        foreach (BrowserStation row in rows)
        {
            if (row is null || !Guid.TryParseExact(row.Id, "D", out Guid id) || Bounded(row.Name, 200) is not { } name)
                continue;
            string? resolved = PublicUrl(row.ResolvedUrl);
            if ((PublicUrl(row.StreamUrl) ?? resolved) is not { } url || !seen.Add(id)) continue;
            result.Add(new RadioStationResult(id.ToString("D"), name, url, resolved, PublicUrl(row.Homepage),
                PublicUrl(row.ArtworkUrl), Bounded(row.CountryCode, 2), Bounded(row.Language, 120),
                Bounded(row.Tags, 256), Bounded(row.Codec, 24)));
        }
        return [.. result];
    }

    private static string? Bounded(string? value, int max)
        => value?.Trim() is { Length: > 0 } text && text.Length <= max && !text.Any(char.IsControl) ? text : null;

    private static string? PublicUrl(string? value)
    {
        if (Bounded(value, 2048) is not { } text || !Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) ||
            uri.Scheme is not ("http" or "https") || uri.IsLoopback || uri.UserInfo.Length > 0)
            return null;
        if (IPAddress.TryParse(uri.IdnHost.Trim('[', ']'), out IPAddress? ip))
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            byte[] bytes = ip.GetAddressBytes();
            if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal ||
                ip.IsIPv6Multicast || ip.Equals(IPAddress.IPv6Any) ||
                (bytes.Length == 4 && (bytes[0] is 0 or 10 or 127 or >= 224 ||
                    bytes[0] == 169 && bytes[1] == 254 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
                    bytes[0] == 192 && bytes[1] == 168)))
                return null;
        }
        else if (!uri.IdnHost.Contains('.') || uri.IdnHost.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return uri.AbsoluteUri;
    }

    private static string Operation(string? input)
        => ValidToken(input, 48) ? input! : Guid.NewGuid().ToString("N");

    private static bool ValidToken(string? input, int length)
        => input is { Length: > 0 } && input.Length <= length &&
            input.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '+');

    private static bool IsMirror(string name)
        => name.EndsWith(".api.radio-browser.info", StringComparison.OrdinalIgnoreCase) && name != DiscoveryHost &&
            Uri.CheckHostName(name) == UriHostNameType.Dns;

    private static Uri Endpoint(string host, string path) => new("https://" + host + path);
    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static long? RetryTime(RetryConditionHeaderValue? retry, long now)
    {
        if (retry?.Delta is { } delta && delta > TimeSpan.Zero)
            return now + (long)delta.TotalMilliseconds;
        if (retry?.Date is { } date && date.ToUnixTimeMilliseconds() > now)
            return date.ToUnixTimeMilliseconds();
        return null;
    }

    private static string DiagnosticDate(long stamp)
        => stamp is > 0 and <= 253402300799999
            ? DateTimeOffset.FromUnixTimeMilliseconds(stamp).ToString("O", CultureInfo.InvariantCulture)
            : "None";

    public void Dispose()
    {
        _shutdown.Cancel();
        _http.Dispose();
        _shutdown.Dispose();
    }
}
