using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Wavee.Sdk.Host;

public sealed record HostResource(string Topic, string Uri, string Name);

/// <summary>Connection method and notification names shared by Host API clients and servers.</summary>
public static class HostWire
{
    public const string ConnectMethod = "host.connect";
    public const string ListenAcknowledged = "state.acknowledged";
    public const string Invalidated = "state.invalidated";
    public const string GrantsChanged = "host.grants_changed";
    public const int Version = 1;

    public static IReadOnlyList<HostResource> Resources { get; } = Array.AsReadOnly(new HostResource[]
    {
        new("playback", "wavee://state/playback", "Playback"),
        new("output", "wavee://state/output", "Output"),
        new("queue", "wavee://state/queue", "Queue"),
        new("host", "wavee://state/host", "Host"),
        new("local", "wavee://state/library/local", "Local library"),
    });

    /// <summary>Derives the API and single-instance suffix from a profile root. Null uses the default profile.</summary>
    public static string InstanceForProfile(string? profileRoot)
    {
        const string defaultId = "Wavee";
        if (string.IsNullOrWhiteSpace(profileRoot)) return defaultId;

        uint hash = 2166136261u;
        foreach (char c in NormalizeProfile(profileRoot))
        {
            hash ^= c;
            hash = unchecked(hash * 16777619u);
        }
        return defaultId + "." + hash.ToString("x8", CultureInfo.InvariantCulture);
    }

    public static string NormalizeProfile(string profileRoot)
    {
        string path = profileRoot.Trim();
        try { path = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        return path.TrimEnd('\\', '/').ToUpperInvariant();
    }

    public static JsonTypeInfo<JsonObject> ObjectType => HostJsonContext.Default.JsonObject;

    public static string? String(JsonObject? obj, string key) =>
        obj?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    public static bool? Boolean(JsonObject? obj, string key) =>
        obj?[key] is JsonValue value && value.TryGetValue<bool>(out var result) ? result : null;

    public static int? Integer(JsonObject? obj, string key) =>
        obj?[key] is JsonValue value && value.TryGetValue<int>(out var result) ? result : null;

    public static JsonObject Error(string code, string message, string? retry = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (retry is not null) error["retry"] = retry;
        return error;
    }
}

[JsonSerializable(typeof(JsonObject))]
internal sealed partial class HostJsonContext : JsonSerializerContext;

