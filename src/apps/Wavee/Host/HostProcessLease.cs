using System.Security.Principal;

namespace Wavee;

/// <summary>The window gate redirects in its own desktop session. This lease covers concurrent sessions of the same user.</summary>
internal static class HostProcessLease
{
    internal static Mutex? TryAcquire(string instance)
    {
        using var identity = WindowsIdentity.GetCurrent();
        string sid = identity.User?.Value ?? throw new InvalidOperationException("The Windows user SID is unavailable.");
        var lease = new Mutex(true, $"Global\\Wavee-{sid}-{instance}-host", out bool created);
        if (created) return lease;
        lease.Dispose();
        return null;
    }
}
