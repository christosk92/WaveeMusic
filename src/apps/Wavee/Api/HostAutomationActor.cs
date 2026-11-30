using Wavee.Sdk.Host;

namespace Wavee;

/// <summary>Current approval principal on the host writer, independent of the connection that created a request.</summary>
internal readonly record struct HostAutomationActor(string Id, string Kind, string Label, HostScope Scopes,
    bool Display, uint AccountGeneration, Func<HostScope, bool> HasCurrentGrant)
{
    internal static HostAutomationActor Desktop => Restore("desktop", "desktop", "Wavee", display: true);

    internal static HostAutomationActor Restore(string kind, string id, string label, bool display)
    {
        uint generation = Entities.ScopeEpoch.Peek();
        var session = Spotify.Current;
        var scopes = ScopesFor(kind, id);
        return new(id, kind, label, scopes, display && (kind != "agent" || scopes.HasFlag(HostScope.SongDetails)),
            generation, required =>
            {
                var current = Spotify.Current;
                return Entities.ScopeEpoch.Peek() == generation && current.Username == session.Username &&
                    current.LoggedIn == session.LoggedIn && IsValid(kind, id) && ScopesFor(kind, id).HasFlag(required);
            });
    }

    internal static HostScope ScopesFor(string kind, string id) => kind switch
    {
        "desktop" when id == "desktop" => HostScopes.Pairable,
        "cli" when id == "cli" && HostGrants.CliAllowed => HostScopes.Pairable,
        "agent" when id == "agent" && HostGrants.AgentEnabled => HostGrants.AgentScopes,
        "paired" when HostGrants.Find(id) is { } client => client.Scopes,
        _ => HostScope.None,
    };

    internal static bool IsValid(string kind, string id) => kind switch
    {
        "desktop" => id == "desktop",
        "cli" => id == "cli" && HostGrants.CliAllowed,
        "agent" => id == "agent" && HostGrants.AgentEnabled,
        "paired" => HostGrants.Find(id) is not null,
        _ => false,
    };
}
