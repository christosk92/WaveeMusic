// ── Themes/Common/CommonPlayerControls.cs — the app's own switch and slider in a player's colours ─────────────────────
//
// The controls are the stock ones, so their behaviour, their keys and their motion are the ones of every other page; only their colours come from the
// song (`PlayerColours`), and a slider takes the track and the thumb of the theme's progress line.

using FluentGpu.Controls;
using FluentGpu.Foundation;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

internal static class CommonPlayerControls
{
    /// <summary>The accent under the pointer and under a press: that much of the ink on it mixed in.</summary>
    const float HoverMix = 0.08f, PressMix = 0.16f;
    /// <summary>A control that takes no input, and the edge and knob of a switch that is off.</summary>
    const float DisabledA = 0.36f, OffEdgeA = 0.54f, OffKnobA = 0.72f;

    static ColorF Hover(in PlayerColours c) => ColorF.Lerp(c.Accent, c.OnAccent, HoverMix);
    static ColorF Press(in PlayerColours c) => ColorF.Lerp(c.Accent, c.OnAccent, PressMix);

    public static ToggleSwitch.Style Switch(in PlayerColours c) => ToggleSwitch.DefaultStyle with
    {
        MinWidth = 0f,
        OffFill = ColorF.Transparent, OffHover = c.Wash, OffPressed = c.Press, OffBorder = c.Ink with { A = OffEdgeA }, OffKnob = c.Ink with { A = OffKnobA },
        OnFill = c.Accent, OnHover = Hover(in c), OnPressed = Press(in c), OnKnob = c.OnAccent, KnobStrokeOn = null,
        Foreground = c.Ink, HeaderColor = c.Ink,
        OffFillDisabled = ColorF.Transparent, OffBorderDisabled = c.Line, OffKnobDisabled = c.Line, OnFillDisabled = c.Line, OnKnobDisabled = c.Ground,
        ForegroundDisabled = c.Ink with { A = DisabledA }, HeaderColorDisabled = c.Ink with { A = DisabledA },
    };

    /// <summary>A slider with the track and the thumb of <paramref name="look"/>.</summary>
    public static PlayerSliderLook Slide(in PlayerColours c, PlayerRailLook look)
    {
        ColorF ring = look.ThumbFill(c), dot = look.ThumbDot > 0f ? c.Accent : ring, off = c.Ink with { A = DisabledA };
        float inner = look.ThumbDot > 0f ? look.ThumbDot : look.Thumb;
        return new(Slider.DefaultStyle with
        {
            TrackHeight = look.Track, TrackCornerRadius = look.Corner,
            RailFill = c.Line, RailFillDisabled = c.Line,
            ValueFill = c.Accent, ValueFillPointerOver = Hover(in c), ValueFillPressed = Press(in c), ValueFillDisabled = off,
            ThumbRingDiameter = look.Thumb, ThumbCornerRadius = 0.5f * look.Thumb, InnerThumbDiameter = inner,
            ThumbRing = ring, ThumbFill = dot, ThumbFillPointerOver = dot, ThumbFillPressed = dot, ThumbFillDisabled = look.ThumbDot > 0f ? off : ring with { A = DisabledA },
            ThumbBorder = look.ThumbRing > 0f ? GradientSpec.Solid(look.ThumbRingInk) : null, ThumbBorderWidth = look.ThumbRing,
            InnerRestScale = 1f, InnerHoverScale = look.ThumbDot > 0f ? CommonPlayerRailRules.ThumbHot : 1f, InnerPressScale = 1f, InnerDisabledScale = 1f,
            TickFill = c.Line, InlineTickFill = c.Soft, TickFillDisabled = c.Line,
        }, look.Handle);
    }
}
