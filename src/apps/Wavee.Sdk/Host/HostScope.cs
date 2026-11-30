using System.Text.Json.Nodes;

namespace Wavee.Sdk.Host;

/// <summary>Host API permissions. Song details controls projection independently of operations.</summary>
[Flags]
public enum HostScope
{
    None = 0,
    ReadState = 1 << 0,
    SongDetails = 1 << 1,
    LocalSearch = 1 << 2,
    Playback = 1 << 3,
    Queue = 1 << 4,
    Approve = 1 << 5,
    ManageClients = 1 << 6,
    LibraryEdits = 1 << 7,
    AutomationRules = 1 << 8,
}

public static class HostScopes
{
    public const HostScope Pairable = HostScope.ReadState | HostScope.SongDetails | HostScope.LocalSearch |
        HostScope.Playback | HostScope.Queue | HostScope.Approve | HostScope.ManageClients |
        HostScope.LibraryEdits | HostScope.AutomationRules;
    public const HostScope Agent = Pairable & ~(HostScope.Approve | HostScope.ManageClients);

    public static IReadOnlyList<(string Name, HostScope Value)> All { get; } = Array.AsReadOnly(new[]
    {
        ("read_state", HostScope.ReadState),
        ("song_details", HostScope.SongDetails),
        ("local_search", HostScope.LocalSearch),
        ("playback", HostScope.Playback),
        ("queue", HostScope.Queue),
        ("library_edits", HostScope.LibraryEdits),
        ("automation_rules", HostScope.AutomationRules),
        ("approve", HostScope.Approve),
        ("manage_clients", HostScope.ManageClients),
    });

    public static JsonArray Format(HostScope scopes)
    {
        var array = new JsonArray();
        foreach (var (name, scope) in All)
            if (scopes.HasFlag(scope)) array.Add((JsonNode?)JsonValue.Create(name));
        return array;
    }

    public static bool TryParse(JsonArray? names, out HostScope result)
    {
        result = HostScope.None;
        if (names is null || names.Count > All.Count) return false;
        foreach (var node in names)
        {
            if (node is not JsonValue value || !value.TryGetValue<string>(out var name)) return false;
            HostScope matched = HostScope.None;
            foreach (var scope in All)
                if (scope.Name == name) { matched = scope.Value; break; }
            if (matched == HostScope.None || result.HasFlag(matched)) return false;
            result |= matched;
        }
        return true;
    }
}
