// ── Shell/PlayerPalette.cs ─────────────────────────────────────────────────────────────────────────────────────────
// PlayerPalette: the playing cover → the one set of colours both the full-screen and the mini player are drawn in
//
// Role: CORE
//
// The rule is `CoverColours.Of` (Theming\Contracts\PlayerColours.cs); what the theme makes of it is its `StageStyle.Colours`. Here is only where the
// inputs come from: the cover's grading (which may arrive after the cover, so the read is a subscription), and the switch "Colour from the cover",
// one switch per theme that both players share.

using FluentGpu.Foundation;

using Wavee.Theming.Contracts;

namespace Wavee;

/// <summary>The players' colours for a cover.</summary>
public static class PlayerPalette
{
    /// <summary>The set for the cover at <paramref name="url"/> ("" = none) on a dark or a light player. Subscribes to the cover's grading, to the
    /// switch and to the theme.</summary>
    public static PlayerColours Of(string url, bool dark)
    {
        bool wanted = MiniPlayer.ColourFromCover();
        PlayerColours? cover = null;
        if (wanted && url.Length > 0)
        {
            _ = Palette.Watch(url).Value;
            // the ground from the half graded for this side, the accent from the other one: a deep ground wants the light half's strong colour
            if (Palette.TryScheme(url, lightTheme: !dark, out var ground))
            {
                var strong = Palette.TryScheme(url, lightTheme: dark, out var other) ? other : ground;
                cover = CoverColours.Of(ColorScience.ToColor(ground.BackgroundBase), Design.Palette.ChromeAccent(strong), dark, StageStyle.Active.SystemAccent(dark));
            }
        }
        return StageStyle.Active.Colours(cover, dark);
    }

    /// <summary>The visualizers' palette over a set: the cover's deep side where the set came from the cover, else the accent's own.</summary>
    public static Visualizer.Palette Visual(string url, in PlayerColours colours)
        => Visualizer.Palette.From(colours.Accent,
            MiniPlayer.ColourFromCover() && Palette.TryScheme(url, lightTheme: !colours.Dark, out var scheme) ? scheme : null, colours.Dark);
}
