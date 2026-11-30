using FluentGpu.Controls;

namespace Wavee;

internal static class CoreUiEvents
{
    internal static event Action<string, InfoBarSeverity, string?, Action?, string?>? Notice;
    internal static event Action<SidebarLibraryWrites?>? LibraryActionsChanged;
    internal static event Action<DragPayload>? PlaylistRequested;
    internal static event Action? AccountCleared;

    internal static void Say(string message, InfoBarSeverity severity = InfoBarSeverity.Informational,
        string? actionLabel = null, Action? onAction = null, string? dedupeKey = null)
        => Notice?.Invoke(message, severity, actionLabel, onAction, dedupeKey);

    internal static void LibraryActions(SidebarLibraryWrites? writes) => LibraryActionsChanged?.Invoke(writes);
    internal static void CreatePlaylist(DragPayload payload) => PlaylistRequested?.Invoke(payload);
    internal static void ClearAccount() => AccountCleared?.Invoke();
}
