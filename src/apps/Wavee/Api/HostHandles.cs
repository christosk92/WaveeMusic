using System.Security.Cryptography;

namespace Wavee;

/// <summary>Opaque entity handles are stable within an account generation and only resolved on the writer.</summary>
internal static class HostHandles
{
    const int Capacity = 32768;
    static readonly Dictionary<EntityId, string> ByEntity = new();
    static readonly Dictionary<string, EntityId> ByHandle = new(StringComparer.Ordinal);
    static readonly Queue<EntityId> History = new();
    static uint s_epoch;

    internal static string? Entity(EntityId id)
    {
        if (id.IsEmpty) return null;
        ObserveEpoch();
        if (ByEntity.TryGetValue(id, out var known)) return known;
        if (History.Count == Capacity)
        {
            var oldest = History.Dequeue();
            ByEntity.Remove(oldest, out var expired);
            ByHandle.Remove(expired!);
        }
        string handle = "entity:" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        ByEntity.Add(id, handle);
        ByHandle.Add(handle, id);
        History.Enqueue(id);
        return handle;
    }

    internal static bool TryEntity(string handle, out EntityId id)
    {
        ObserveEpoch();
        return ByHandle.TryGetValue(handle, out id);
    }

    static void ObserveEpoch()
    {
        uint epoch = Entities.Current.Epoch;
        if (epoch == s_epoch) return;
        s_epoch = epoch;
        ByEntity.Clear();
        ByHandle.Clear();
        History.Clear();
    }
}
