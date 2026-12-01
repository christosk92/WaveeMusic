using System.Text.Json;
using System.Text.Json.Serialization;
using Wavee.Sdk;

namespace Wavee.Module.Radio;

internal sealed record DirectorySearchPage(string Path, long SavedAt, RadioStationResult[] Stations, int? NextOffset);
internal sealed record DirectoryStationEntry(long SavedAt, RadioStationResult Station);
internal sealed record DirectorySnapshot(
    int Version,
    string[] Mirrors,
    long MirrorsSavedAt,
    DirectorySearchPage[] Pages,
    DirectoryStationEntry[] Stations,
    long RetryAt,
    int RateLimitFailures,
    long LastSuccess)
{
    public const int CurrentVersion = 1;
    public static readonly DirectorySnapshot Empty = new(CurrentVersion, [], 0, [], [], 0, 0, 0);
}

internal sealed record BrowserStation(
    [property: JsonPropertyName("stationuuid")] string? Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("url")] string? StreamUrl,
    [property: JsonPropertyName("url_resolved")] string? ResolvedUrl,
    [property: JsonPropertyName("homepage")] string? Homepage,
    [property: JsonPropertyName("favicon")] string? ArtworkUrl,
    [property: JsonPropertyName("countrycode")] string? CountryCode,
    [property: JsonPropertyName("language")] string? Language,
    [property: JsonPropertyName("tags")] string? Tags,
    [property: JsonPropertyName("codec")] string? Codec);

internal sealed record BrowserMirror([property: JsonPropertyName("name")] string? Name);

[JsonSerializable(typeof(DirectorySnapshot))]
[JsonSerializable(typeof(BrowserStation[]))]
[JsonSerializable(typeof(BrowserMirror[]))]
internal sealed partial class RadioBrowserJson : JsonSerializerContext;

internal sealed partial class RadioBrowserDirectory
{
    private const int MaxPages = 48;
    private const int MaxStations = 192;
    private const int DefaultCacheBudget = 2 * 1024 * 1024;
    private static readonly TimeSpan CacheRetention = TimeSpan.FromDays(7);
    private static readonly TimeSpan SearchFreshness = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StationFreshness = TimeSpan.FromMinutes(20);

    private DirectorySnapshot _snapshot;
    private readonly string? _cachePath;
    private readonly int _cacheBudget;

    private DirectorySnapshot LoadSnapshot()
    {
        if (_cachePath is null) return DirectorySnapshot.Empty;
        try
        {
            using var file = new FileStream(_cachePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length > _cacheBudget)
            {
                _log(ModuleLogLevel.Warn, "radio.directory.cache outcome=size-limit");
                return DirectorySnapshot.Empty;
            }
            DirectorySnapshot? data = JsonSerializer.Deserialize(file, RadioBrowserJson.Default.DirectorySnapshot);
            if (data is not { Version: DirectorySnapshot.CurrentVersion, Pages: not null, Stations: not null, Mirrors: not null })
            {
                _log(ModuleLogLevel.Warn, "radio.directory.cache outcome=invalid-version");
                return DirectorySnapshot.Empty;
            }

            long now = Now();
            return data with
            {
                Mirrors = data.Mirrors.Where(IsMirror).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxMirrors).ToArray(),
                Pages = data.Pages.Where(p => p is not null && p.Path is not null && p.Stations is not null &&
                    p.Stations.Length <= PageSize && WithinAge(p.SavedAt, now, CacheRetention)).Take(MaxPages).ToArray(),
                Stations = data.Stations.Where(e => e?.Station is { } station && Guid.TryParse(station.Id, out _) &&
                    WithinAge(e.SavedAt, now, CacheRetention)).Take(MaxStations).ToArray(),
            };
        }
        catch (FileNotFoundException) { return DirectorySnapshot.Empty; }
        catch (DirectoryNotFoundException) { return DirectorySnapshot.Empty; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _log(ModuleLogLevel.Warn, $"radio.directory.cache outcome=read-failed fault={ex.GetType().Name}");
            return DirectorySnapshot.Empty;
        }
    }

    // Called with _gate held so concurrent requests cannot persist older snapshots out of order.
    private void SaveSnapshot()
    {
        if (_cachePath is null) return;
        string temporary = _cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            DirectorySnapshot data = _snapshot;
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(data, RadioBrowserJson.Default.DirectorySnapshot);
            while (bytes.Length > _cacheBudget && (data.Pages.Length > 0 || data.Stations.Length > 0))
            {
                data = data with
                {
                    Pages = data.Pages[..(data.Pages.Length / 2)],
                    Stations = data.Stations[..(data.Stations.Length / 2)],
                };
                bytes = JsonSerializer.SerializeToUtf8Bytes(data, RadioBrowserJson.Default.DirectorySnapshot);
            }
            if (bytes.Length > _cacheBudget) return;
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, _cachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log(ModuleLogLevel.Warn, $"radio.directory.cache outcome=write-failed fault={ex.GetType().Name}");
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }

    private DirectorySearchPage? CachedPage(string path, long now)
    {
        lock (_gate)
            return Array.Find(_snapshot.Pages, p => p.Path == path && WithinAge(p.SavedAt, now, CacheRetention));
    }

    private DirectoryStationEntry? CachedStation(string id, long now)
    {
        lock (_gate)
            return Array.Find(_snapshot.Stations, p => p.Station.Id == id && WithinAge(p.SavedAt, now, CacheRetention));
    }

    private void RememberPage(DirectorySearchPage page)
    {
        lock (_gate)
        {
            _snapshot = _snapshot with
            {
                Pages = [page, .. _snapshot.Pages.Where(p => p.Path != page.Path &&
                    WithinAge(p.SavedAt, page.SavedAt, CacheRetention)).Take(MaxPages - 1)],
            };
            RememberStations(page.Stations, page.SavedAt);
            SaveSnapshot();
        }
    }

    private void RememberStations(RadioStationResult[] stations, long savedAt)
    {
        var ids = stations.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        _snapshot = _snapshot with
        {
            Stations = [.. stations.Select(s => new DirectoryStationEntry(savedAt, s)),
                .. _snapshot.Stations.Where(p => !ids.Contains(p.Station.Id) &&
                    WithinAge(p.SavedAt, savedAt, CacheRetention)).Take(MaxStations - stations.Length)],
        };
    }

    private static bool WithinAge(long saved, long now, TimeSpan age)
        => saved > 0 && saved <= now && now - saved < age.TotalMilliseconds;
}
