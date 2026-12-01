namespace Wavee.Sdk;

/// <summary>Capability and machine-readable outcomes for radio directory requests.</summary>
public static class RadioDirectory
{
    public const string Capability = "radio-directory";
    public const string ErrorUnavailable = "directory-unavailable";
    public const string ErrorUnsupported = "directory-unsupported";
    public const string ErrorRateLimited = "directory-rate-limited";
    public const string ErrorInvalidRequest = "directory-invalid-request";
    public const string ErrorStationNotFound = "directory-station-not-found";
}

/// <summary>A page of station search with optional country, language and tag filters.</summary>
public sealed record RadioSearchRequest(string Query, string? CountryCode, string? Language, string? Tag, int Offset = 0)
{
    /// <summary>An opaque correlation identifier assigned by the app.</summary>
    public string? OperationId { get; init; }
    /// <summary>Refresh even when the cached page is still fresh.</summary>
    public bool ForceRefresh { get; init; }
    /// <summary>Return a cached page immediately when one exists, including a stale page.</summary>
    public bool PreferCache { get; init; }
}

/// <summary>A directory station. <paramref name="Id"/> is stable when either stream URL changes.</summary>
public sealed record RadioStationResult(string Id, string Name, string StreamUrl, string? ResolvedUrl, string? Homepage,
    string? ArtworkUrl, string? CountryCode, string? Language, string? Tags, string? Codec);

/// <summary>A station page. A fallback may carry both cached stations and a machine-readable error.</summary>
public sealed record RadioSearchResult(RadioStationResult[] Stations, int? NextOffset, bool Cached, long? RetryAtUnixMs, string? Error);

/// <summary>Look up a station by its stable directory id.</summary>
public sealed record RadioStationRequest(string Id)
{
    /// <summary>An opaque correlation identifier assigned by the app.</summary>
    public string? OperationId { get; init; }
    /// <summary>Refresh even when the cached station is still fresh.</summary>
    public bool ForceRefresh { get; init; }
}

/// <summary>A station lookup with a possible cached answer and a possible machine-readable error.</summary>
public sealed record RadioStationLookupResult(RadioStationResult? Station, bool Cached, long? RetryAtUnixMs, string? Error);

/// <summary>Record an intentional tune-in to a directory station.</summary>
public sealed record RadioTuneRequest(string Id)
{
    /// <summary>An opaque correlation identifier assigned by the app.</summary>
    public string? OperationId { get; init; }
}
