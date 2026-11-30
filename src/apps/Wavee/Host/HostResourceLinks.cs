using Wavee.Sdk.Host;

namespace Wavee;

internal static class HostResourceLinks
{
    const string Prefix = "wavee://state/";

    internal static bool IsSupported(string raw)
        => raw is Prefix + "host" or Prefix + "playback" or Prefix + "output" or Prefix + "queue"
            or Prefix + "library/liked" or Prefix + "library/folders" or Prefix + "library/local"
            || HostOperations.IsAutomationAddress(raw)
            || raw.StartsWith(Prefix + "playlist/", StringComparison.Ordinal) && raw.Length <= 256
                && HostHandles.TryEntity(raw[(Prefix.Length + "playlist/".Length)..], out EntityId id)
                && id.Kind == EntityKind.Playlist;

    internal static bool TryConsume(ReadOnlySpan<char> raw)
    {
        if (!raw.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            && !raw.StartsWith("wavee://automation/", StringComparison.OrdinalIgnoreCase)
            && !raw.StartsWith("wavee://operations/", StringComparison.OrdinalIgnoreCase)
            && !raw.StartsWith("wavee://review/", StringComparison.OrdinalIgnoreCase)
            && !raw.Equals(HostWire.ReviewUri, StringComparison.OrdinalIgnoreCase)) return false;

        string uri = raw.ToString();
        if (!IsSupported(uri)) return true;
        Tray.Host.ShowWindow();
        if (HostOperations.IsAutomationAddress(uri))
        {
            AutomationScreen.OpenResource(uri);
            return true;
        }
        switch (uri)
        {
            case Prefix + "host":
                Shell.ApplyDeepLink("wavee://open?route=settings&arg=clients-and-agents");
                break;
            case Prefix + "playback":
                Shell.PanelHost.Shared.SetMode(Shell.RailMode.NowPlaying);
                break;
            case Prefix + "output":
                Shell.ApplyDeepLink("wavee://open?route=settings&arg=playback");
                break;
            case Prefix + "queue":
                Shell.PanelHost.Shared.SetMode(Shell.RailMode.Queue);
                break;
            case Prefix + "library/liked":
                Shell.ApplyDeepLink("wavee://open?route=liked");
                break;
            case Prefix + "library/folders":
                Shell.ApplyDeepLink("wavee://open?route=playlists");
                break;
            case Prefix + "library/local":
                Shell.ApplyDeepLink("wavee://open?route=local");
                break;
            default:
                if (HostHandles.TryEntity(uri[(Prefix.Length + "playlist/".Length)..], out var id))
                    Shell.ApplyDeepLink("wavee://open?route=playlist&arg=" + Uri.EscapeDataString(id.Text));
                break;
        }
        return true;
    }
}
