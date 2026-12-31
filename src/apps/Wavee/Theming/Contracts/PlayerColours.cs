// ── Theming/Contracts/PlayerColours.cs — the one set of colours the full-screen and the mini player are drawn in ──────────────
//
// Both players draw EVERYTHING of one song in one set: the ground, its lit side, the ink and ONE accent (the progress line, the play button,
// what is on, the chosen word). It comes from the cover while "Colour from the cover" is on for the theme, else it is the theme's own. A theme
// states what it does with the cover in `StageStyle.Colours` (Zune keeps black and white and takes the accent alone); how a cover becomes a set
// is `CoverColours.Of`, one rule for every theme.
//
// THE CONTRAST IS DECIDED HERE, not at the places that draw. The ground's lightness is held in a band the ink is chosen for, so the soft ink
// reads as text on it whatever the cover, and the accent is lifted (dark) or deepened (light) until it reads on the ground.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;

namespace Wavee.Theming.Contracts;

/// <summary>One song's colours, for both players.</summary>
/// <param name="Ground">What everything stands on.</param>
/// <param name="Lit">The ground's lit side: the wash behind the cover, the mini player's upper corner.</param>
/// <param name="Ink">Text and pictures of buttons.</param>
/// <param name="Accent">The one accent.</param>
/// <param name="OnAccent">The ink on a fill of <paramref name="Accent"/>.</param>
/// <param name="Dark">Light ink on a dark ground.</param>
public readonly record struct PlayerColours(ColorF Ground, ColorF Lit, ColorF Ink, ColorF Accent, ColorF OnAccent, bool Dark)
{
    /// <summary>The ink's steps: soft (labels, the lines to come), dim (notes), a track or a rule, a hovered button's plate, a pressed one's.</summary>
    public const float SoftA = 0.66f, DimA = 0.54f, LineA = 0.24f, WashA = 0.09f, PressA = 0.15f;

    /// <summary>A sheet (a menu, the mini player's options) goes this far from a cover's ground toward black, or white on a light set. On a ground
    /// without a colour it is a step lighter, on pure white a step darker, or it would not stand out.</summary>
    const float SheetMix = 0.18f, PlainMix = 0.09f, WhiteMix = 0.04f, NoColour = 0.03f, NearWhite = 0.985f;

    public ColorF Soft => Ink with { A = SoftA };
    public ColorF Dim => Ink with { A = DimA };
    public ColorF Line => Ink with { A = LineA };
    public ColorF Wash => Ink with { A = WashA };
    public ColorF Press => Ink with { A = PressA };

    /// <summary>The ground of a menu over the player.</summary>
    public ColorF Sheet
    {
        get
        {
            ColorF black = ColorF.FromRgba(0, 0, 0), white = ColorF.FromRgba(255, 255, 255);
            float most = MathF.Max(Ground.R, MathF.Max(Ground.G, Ground.B)), least = MathF.Min(Ground.R, MathF.Min(Ground.G, Ground.B));
            if (most - least > NoColour) return ColorF.Lerp(Ground, Dark ? black : white, SheetMix);
            return Dark ? ColorF.Lerp(Ground, white, PlainMix) : least > NearWhite ? ColorF.Lerp(Ground, black, WhiteMix) : white;
        }
    }

    /// <summary>The same set with <paramref name="accent"/> as its accent.</summary>
    public PlayerColours With(ColorF accent) => this with { Accent = accent, OnAccent = ColorContrast.PickContrast(accent) };
}

/// <summary>A cover's grading as a set of colours.</summary>
public static class CoverColours
{
    /// <summary>The lightness (HSV value) the ground and its lit side are held in, and the most saturation they keep: deep enough for white ink at
    /// its soft step, light enough for near-black.</summary>
    const float DarkMin = 0.12f, DarkMax = 0.25f, DarkSaturation = 0.80f, DarkLit = 0.12f, DarkLitSaturation = 0.90f;
    const float LightMin = 0.90f, LightMax = 0.96f, LightSaturation = 0.16f, LightLit = 0.05f, LightLitSaturation = 0.45f;
    /// <summary>The ink on a light set: the cover's hue, almost black.</summary>
    const float LightInkSaturation = 0.55f, LightInkValue = 0.13f;

    /// <summary>The set a cover graded as <paramref name="background"/> (its base) and <paramref name="accent"/> gives, dark or light.
    /// <paramref name="system"/>: the accent where the cover's own cannot be made to read.</summary>
    public static PlayerColours Of(ColorF background, ColorF accent, bool dark, ColorF system)
    {
        var (hue, saturation, value) = background.ToHsv();
        ColorF ground, lit, ink;
        if (dark)
        {
            float s = MathF.Min(saturation, DarkSaturation), v = Math.Clamp(value, DarkMin, DarkMax);
            ground = ColorF.FromHsv(hue, s, v);
            lit = ColorF.FromHsv(hue, s * DarkLitSaturation, v + DarkLit);
            ink = ColorF.FromRgba(255, 255, 255);
        }
        else
        {
            float s = MathF.Min(saturation, LightSaturation), v = Math.Clamp(value, LightMin, LightMax);
            ground = ColorF.FromHsv(hue, s, v);
            lit = ColorF.FromHsv(hue, s * LightLitSaturation, MathF.Min(1f, v + LightLit));
            ink = ColorF.FromHsv(hue, saturation < ColorScience.NeutralS ? 0f : LightInkSaturation, LightInkValue);
        }
        var fill = ColorScience.AccentFloor(accent with { A = 1f }, dark ? ThemeKind.Dark : ThemeKind.Light, ground, system);
        return new PlayerColours(ground, lit, ink, fill, ColorContrast.PickContrast(fill), dark);
    }
}
