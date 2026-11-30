using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Wavee.Sdk.Host;

public sealed record HostResource(string Topic, string Uri, string Name,
    HostScope Scopes = HostScope.ReadState, bool Template = false);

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
        new("liked", "wavee://state/library/liked", "Liked Songs"),
        new("folders", "wavee://state/library/folders", "Playlist folders"),
        new("playlist", "wavee://state/playlist", "Playlist", Template: true),
        new("rules", "wavee://automation/rules", "Automation rules", HostScope.AutomationRules),
        new("operations", "wavee://operations", "Automation operation",
            HostScope.AutomationRules | HostScope.LibraryEdits | HostScope.Approve, Template: true),
    });

    public const string RulesUri = "wavee://automation/rules";
    public const string OperationsUri = "wavee://operations";
    public const string ReviewUri = "wavee://review";
    public static HostResource? Topic(string? name) => Resources.FirstOrDefault(resource => resource.Topic == name);

    public static HostResource? Resource(string? uri)
    {
        if (uri is null) return null;
        foreach (var resource in Resources)
        {
            if (resource.Uri == uri) return resource;
            if ((resource.Template || resource.Topic == "rules") &&
                uri.StartsWith(resource.Uri + "/", StringComparison.Ordinal) &&
                IsResourceId(uri.AsSpan(resource.Uri.Length + 1)))
                return resource;
        }
        return null;
    }

    public static bool IsResourceId(ReadOnlySpan<char> id)
    {
        if (id.Length is 0 or > 128) return false;
        foreach (char c in id)
            if (!char.IsAsciiLetterOrDigit(c) && c is not (':' or '-' or '_' or '.')) return false;
        return true;
    }

    public static bool CanRead(HostResource resource, HostScope grants) => (resource.Scopes & grants) != 0;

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
