using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentGpu.Signals;
using Wavee.Sdk.Host;

namespace Wavee;

/// <summary>Host API access for the current profile. All reads and writes occur on the host writer.</summary>
internal static class HostGrants
{
    private const int MaxClients = 64, MaxAudit = 64;
    private static readonly SettingKey<bool> CliKey = new("HostApi.CliAllowed", true);
    private static readonly SettingKey<bool> AgentKey = new("HostApi.AgentEnabled", false);
    private static readonly SettingKey<int> AgentScopesKey = new("HostApi.AgentScopes", (int)HostScope.ReadState);
    private static readonly SettingKey<string> ClientsKey = new("HostApi.Clients", "");

    private static readonly Dictionary<string, Entry> Clients = new(StringComparer.Ordinal);
    private static readonly Queue<Request> Audit = new();

    internal static event Action? Changed;
    internal static readonly Signal<uint> RequestEpoch = new(0);

    internal sealed record PairedClient(string Id, string Name, HostScope Scopes, DateTimeOffset PairedAt);
    internal sealed record Pairing(PairedClient Client, string Token);
    internal sealed record Request(DateTimeOffset Time, string Actor, string ActorKind, string Method, string Outcome);
    private sealed record Entry(PairedClient Client, byte[] Hash);

    internal static bool CliAllowed => Platform.Settings.Get(CliKey);
    internal static bool AgentEnabled => Platform.Settings.Get(AgentKey);
    internal static HostScope AgentScopes => (HostScope)Platform.Settings.Get(AgentScopesKey) & HostScopes.Agent;

    internal static void Initialize()
    {
        Clients.Clear();
        Audit.Clear();
        string stored = Platform.Settings.Get(ClientsKey);
        if (stored.Length is 0 or > 128 * 1024) return;

        try
        {
            if (JsonNode.Parse(stored) is not JsonArray array) return;
            foreach (JsonObject row in array.OfType<JsonObject>().Take(MaxClients))
            {
                if (HostWire.String(row, "id") is not { Length: 32 } id ||
                    HostWire.String(row, "name") is not { Length: > 0 and <= 80 } name ||
                    HostWire.String(row, "hash") is not { Length: 64 } hashText ||
                    !DateTimeOffset.TryParse(HostWire.String(row, "pairedAt"), out var time) ||
                    !HostScopes.TryParse(row["scopes"] as JsonArray, out var scopes))
                    continue;

                var hash = new byte[32];
                if (Convert.FromHexString(hashText, hash, out _, out int read) != OperationStatus.Done || read != hash.Length) continue;
                Clients[id] = new Entry(new PairedClient(id, name, scopes, time), hash);
            }
        }
        catch (JsonException)
        {
            // A malformed setting grants nobody access.
            Clients.Clear();
        }
    }

    internal static void SetCliAllowed(bool value)
    {
        if (value == CliAllowed) return;
        Platform.Settings.Set(CliKey, value);
        Changed?.Invoke();
    }

    internal static void SetAgentEnabled(bool value)
    {
        if (value == AgentEnabled) return;
        Platform.Settings.Set(AgentKey, value);
        Changed?.Invoke();
    }

    internal static void SetAgentScopes(HostScope value)
    {
        value &= HostScopes.Agent;
        if (AgentScopes == value) return;
        Platform.Settings.Set(AgentScopesKey, (int)value);
        Changed?.Invoke();
    }

    internal static IReadOnlyList<PairedClient> List() => Clients.Values.Select(entry => entry.Client)
        .OrderBy(client => client.PairedAt).ToArray();

    internal static Pairing? Pair(string name, HostScope scopes)
    {
        name = name.Trim();
        if (name.Length is 0 or > 80 || name.Any(char.IsControl) || scopes == HostScope.None ||
            (scopes & ~HostScopes.Pairable) != 0 || Clients.Count >= MaxClients)
            return null;

        byte[] secret = RandomNumberGenerator.GetBytes(32);
        var client = new PairedClient(Guid.NewGuid().ToString("N"), name, scopes, DateTimeOffset.UtcNow);
        var entry = new Entry(client, SHA256.HashData(secret));
        Clients.Add(client.Id, entry);
        try { Save(); }
        catch { Clients.Remove(client.Id); throw; }
        string token = Convert.ToHexStringLower(secret);
        CryptographicOperations.ZeroMemory(secret);
        return new Pairing(client, token);
    }

    internal static bool Revoke(string id)
    {
        if (!Clients.Remove(id, out var entry)) return false;
        try { Save(); }
        catch { Clients.Add(id, entry); throw; }
        Changed?.Invoke();
        return true;
    }

    internal static PairedClient? Authenticate(string? token)
    {
        Span<byte> secret = stackalloc byte[32];
        if (token is not { Length: 64 } || Convert.FromHexString(token, secret, out _, out int read) != OperationStatus.Done || read != 32)
            return null;

        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(secret, hash);
        CryptographicOperations.ZeroMemory(secret);
        PairedClient? found = null;
        foreach (var entry in Clients.Values)
            if (CryptographicOperations.FixedTimeEquals(hash, entry.Hash)) found = entry.Client;
        return found;
    }

    internal static PairedClient? Find(string id) => Clients.GetValueOrDefault(id)?.Client;

    internal static JsonObject Describe(PairedClient client) => new()
    {
        ["id"] = client.Id,
        ["name"] = client.Name,
        ["scopes"] = HostScopes.Format(client.Scopes),
        ["pairedAt"] = client.PairedAt.ToString("O"),
    };

    private static void Save()
    {
        var stored = new JsonArray();
        foreach (var entry in Clients.Values)
        {
            var row = Describe(entry.Client);
            row["hash"] = Convert.ToHexStringLower(entry.Hash);
            stored.Add((JsonNode)row);
        }
        Platform.Settings.Set(ClientsKey, stored.ToJsonString());
    }

    internal static IReadOnlyList<Request> Recent() => Audit.Reverse().ToArray();

    internal static void Record(string actor, string kind, string method, string outcome)
    {
        if (Audit.Count >= MaxAudit) Audit.Dequeue();
        Audit.Enqueue(new Request(DateTimeOffset.UtcNow, actor, kind, method, outcome));
        RequestEpoch.Value = unchecked(RequestEpoch.Peek() + 1);
    }
}


