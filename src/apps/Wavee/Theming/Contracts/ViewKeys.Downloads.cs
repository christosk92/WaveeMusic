// ── Theming/Contracts/ViewKeys.Downloads.cs — the downloads page and the global downloads indicator (transfer plan 12.1, visuals concept 4b) ──
//
// `Pages.Downloads` is the transfer engine's page (route `downloads`): the head (counts, Pause all, the four figure tiles, the overall bar), at most one
// banner, the All / Problems / Recent issues selector, the grouped rows with their reason chips, and the issue log. `Shell.DownloadsIndicator` is the one
// always-visible activity slot per window (a sidebar footer row, a titlebar button, a band word line or a disc) with its flyout.
//
// What stays core (`Downloads`, `Screens/DownloadsPage.Host.cs`): the projection of the engine's board into rows, chips, the banner and its words, the
// countdown words, the cached figure strings and every verb. A theme draws what the props carry.

using FluentGpu.Theming;

namespace Wavee.Theming.Contracts;

public static partial class ViewKeys
{
    /// <summary>The downloads page (the `downloads` route). Mounted by `Downloads.Page`. Props: <see cref="DownloadsPageProps"/>.</summary>
    public static readonly ViewKey<DownloadsPageProps> DownloadsPage = new("Pages.Downloads");

    /// <summary>The global downloads indicator and its flyout (visuals concept 4b). Mounted by `Downloads.Indicator(form)`, which the shell places
    /// per theme. Props: <see cref="DownloadsIndicatorProps"/>.</summary>
    public static readonly ViewKey<DownloadsIndicatorProps> DownloadsIndicator = new("Shell.DownloadsIndicator");
}
