// ── Themes/Common/AppIconMark.cs — the app's own icon as an element ─────────────────────────────────────────────────────────────
//
// The W that the taskbar, Start and the Store show, as a picture any surface can place: the rate & star card's head, and the About
// heroes of WinUI and Classic (which drew a generic music note in an accent tile until 0.4). It ships beside the exe as
// assets\AppIcon\appicon-card.png: the 1254-px source cut to 160 px by assets/AppIcon/generate-appicon.ps1 (the source never ships),
// which covers a 64-DIP tile on a 250 % display. The picture carries its own rounded tile with transparent corners, so a caller gives
// it an edge and the corners its placeholder takes until the file decodes.

using FluentGpu.Dsl;
using FluentGpu.Foundation;

namespace Wavee.Themes.Common;

internal static class AppIconMark
{
    /// <summary>Where the icon ships: `assets\**` is copied beside the exe (Wavee.csproj).</summary>
    public const string Folder = "assets/AppIcon", File = "appicon-card.png";

    /// <summary>The size the icon is decoded at: the file's own 160 px.</summary>
    public const float DecodePx = 160f;

    static readonly string s_path = Path.Combine(AppContext.BaseDirectory, Folder, File);

    /// <summary>The icon, <paramref name="edge"/> DIP square; <paramref name="corners"/> shape the placeholder that shows until it decodes.</summary>
    public static ImageEl Image(float edge, CornerRadius4 corners) => new()
    {
        Source = s_path, Width = edge, Height = edge, Fit = ImageFit.Cover, DecodePx = DecodePx, Corners = corners,
        Placeholder = Tok.FillSubtleSecondary,
    };
}
