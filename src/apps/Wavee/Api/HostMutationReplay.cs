using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Wavee.Sdk.Host;

namespace Wavee;

/// <summary>Preserves the first outcome of a playback or queue command across retries in one host epoch.</summary>
internal static class HostMutationReplay
{
    private const int MaxRecords = 2048;
    private const int TombstoneMask = (1 << 21) - 1;
    private static readonly Dictionary<(string Client, string Id), Entry> Records = new();
    private static readonly Queue<(string Client, string Id)> Order = new();
    private static readonly System.Collections.BitArray Retired = new(TombstoneMask + 1);
    private static (uint Scope, bool SignedIn, int User) s_accountGeneration;

    internal sealed record Entry(string Hash, TaskCompletionSource<JsonObject> Result);

    internal static Task<JsonObject> Execute(string client, (uint Scope, bool SignedIn, int User) accountGeneration, string method, JsonObject args,
        Func<CancellationToken, ValueTask<JsonObject>> execute)
    {
        if (s_accountGeneration != accountGeneration)
        {
            Records.Clear();
            Order.Clear();
            Retired.SetAll(false);
            s_accountGeneration = accountGeneration;
        }

        string id = HostWire.String(args, "mutationId")!;
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(method + "\n" + Sorted(args)!.ToJsonString())));
        var key = (client, id);
        if (Records.TryGetValue(key, out var prior))
            return prior.Hash == hash ? prior.Result.Task
                : Task.FromResult(HostApiError.Create("MUTATION_ID_REUSED", "This mutation ID already belongs to different arguments."));

        if (WasRetired(key))
            return Task.FromResult(HostApiError.Create("OUTCOME_UNKNOWN", "The previous result aged out. Read current state before issuing another command."));
        if (Records.Count >= MaxRecords && !RetireOldestCompleted())
            return Task.FromResult(HostApiError.Create("RATE_LIMITED", "Too many Wavee commands are pending."));

        var entry = new Entry(hash, new(TaskCreationOptions.RunContinuationsAsynchronously));
        Records.Add(key, entry);
        Order.Enqueue(key);
        _ = CommitAsync(entry, execute);
        return entry.Result.Task;
    }

    private static bool RetireOldestCompleted()
    {
        int count = Order.Count;
        for (int i = 0; i < count; i++)
        {
            var key = Order.Dequeue();
            if (!Records[key].Result.Task.IsCompleted)
            {
                Order.Enqueue(key);
                continue;
            }

            Records.Remove(key);
            var (one, two, three) = TombstonePositions(key);
            Retired[one] = Retired[two] = Retired[three] = true;
            return true;
        }

        return false;
    }

    private static bool WasRetired((string Client, string Id) key)
    {
        var (one, two, three) = TombstonePositions(key);
        return Retired[one] && Retired[two] && Retired[three];
    }

    private static (int One, int Two, int Three) TombstonePositions((string Client, string Id) key)
    {
        // Bounded membership prevents an aged-out command from executing twice. A false positive asks for a fresh read.
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key.Client + "\n" + key.Id));
        return (BitConverter.ToInt32(hash, 0) & TombstoneMask, BitConverter.ToInt32(hash, 4) & TombstoneMask,
            BitConverter.ToInt32(hash, 8) & TombstoneMask);
    }

    private static async Task CommitAsync(Entry entry, Func<CancellationToken, ValueTask<JsonObject>> execute)
    {
        try { entry.Result.SetResult(await execute(CancellationToken.None).ConfigureAwait(false)); }
        catch (Exception)
        {
            entry.Result.SetResult(HostApiError.Create("OUTCOME_UNKNOWN", "Read current state before issuing another command."));
        }
    }

    private static JsonNode? Sorted(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            var ordered = new JsonObject();
            foreach (var (key, value) in obj.OrderBy(property => property.Key, StringComparer.Ordinal))
                ordered[key] = Sorted(value);
            return ordered;
        }
        if (node is JsonArray array)
        {
            var ordered = new JsonArray();
            foreach (var value in array) ordered.Add(Sorted(value));
            return ordered;
        }
        return node?.DeepClone();
    }
}

