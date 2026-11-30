using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Wavee.Sdk.Host;

/// <summary>The setup commands printed by the CLI and copied by Settings.</summary>
public static class HostClientConfiguration
{
    public static readonly IReadOnlyList<string> Clients =
        Array.AsReadOnly(new[] { "claude-code", "claude-desktop", "vscode", "generic" });

    public static string Render(string client, string command = "wavee")
    {
        if (!Clients.Contains(client, StringComparer.Ordinal))
            throw new ArgumentException("Unknown agent client.", nameof(client));
        if (client == "claude-code")
        {
            string executable = command == "wavee" ? command : "'" + command.Replace("'", "''", StringComparison.Ordinal) + "'";
            return "claude mcp add --scope user wavee -- " + executable + " mcp";
        }

        var server = new JsonObject { ["command"] = command, ["args"] = new JsonArray(JsonValue.Create("mcp")) };
        if (client == "vscode") server["type"] = "stdio";
        var config = new JsonObject
        {
            [client == "vscode" ? "servers" : "mcpServers"] = new JsonObject { ["wavee"] = server },
        };
        return config.ToJsonString(new System.Text.Json.JsonSerializerOptions(HostWire.ObjectType.Options) { WriteIndented = true });
    }

    const string BackgroundKey = @"Software\Wavee\Host";
    const string BackgroundValue = "AllowBackgroundStart";

    [SupportedOSPlatform("windows")]
    public static bool ReadBackgroundStart(string? profile)
    {
        try
        {
            if (!string.IsNullOrEmpty(profile))
            {
                using var file = File.OpenRead(Path.Combine(profile, "settings.json"));
                using var json = JsonDocument.Parse(file);
                return json.RootElement.TryGetProperty("host.allowBackgroundStart", out var setting) &&
                    setting.ValueKind == JsonValueKind.String && bool.TryParse(setting.GetString(), out bool allowed) && allowed;
            }

            return Registry.GetValue(@"HKEY_CURRENT_USER\" + BackgroundKey, BackgroundValue, 0) is 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or System.Security.SecurityException or InvalidOperationException)
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    public static void WriteBackgroundStart(bool allowed)
        => Registry.SetValue(@"HKEY_CURRENT_USER\" + BackgroundKey, BackgroundValue, allowed ? 1 : 0, RegistryValueKind.DWord);

    public const string Instructions =
        "Wavee controls the local player. Read wavee://state/host, playback, output and queue first. " +
        "Resolve names with wavee_search and ask the listener when candidates are ambiguous. " +
        "Use handles and a fresh expected revision. Keep the same mutation ID only for an identical retry. " +
        "Use wavee_changes with a bounded wait for new playback or queue changes. " +
        "Only target this_device. Song details, local search, playback and queue may require the listener to enable scopes in Settings.";

    public const string Skill = """
        ---
        name: wavee
        description: Set up and control the local Wavee music player, find tracks, and follow playback changes.
        ---

        Run `wavee setup --json` to see the missing steps. Start with `wavee host start`
        and `wavee login` when asked. Present the Spotify pairing link and code to the listener.
        Print the appropriate MCP configuration with `wavee mcp config --client <client>`.
        The listener enables agent access and chooses scopes under Settings > Clients and agents.

        Read Wavee's current state before taking an action. Resolve names through Wavee and ask about
        ambiguous results. Use the application's opaque handles and revision fields. Report what Wavee
        confirmed. Use the change feed for progress and check the current state before retrying an
        action whose outcome is unknown.
        """;
}
