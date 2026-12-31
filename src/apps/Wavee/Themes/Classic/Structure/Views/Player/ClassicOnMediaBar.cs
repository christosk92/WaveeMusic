// ── Themes/Classic/Structure/Views/Player/ClassicOnMediaBar.cs — the parts of Classic's bar over a picture ─────────────────────────────
//
// What `ClassicOnMedia` is built of: dark translucent pills, 40 targets in the on-media ink, the time on its own pill and the shade under all of it. The ink
// is the ON-MEDIA ladder (`R.OnMedia`): the bar stands over a picture, which is media in a light app too. The numbers are `ClassicOnMediaLayout`'s.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming.Roles;
using static FluentGpu.Dsl.Ui;

using M = Wavee.Themes.Classic.ClassicOnMediaLayout;

namespace Wavee.Themes.Classic;

internal static class ClassicOnMediaBar
{
    /// <summary>A pill whose content changed its width moves there and carries the ones after it along.</summary>
    public static readonly LayoutTransition Move = new(TransitionChannels.Bounds, TransitionDynamics.Spring(M.MoveResponse, M.MoveDamping), SizeMode.Reflow);

    /// <summary>The shade under the bar: nothing at the top of the band, the theme's veil from <see cref="ClassicOnMediaLayout.ScrimSolidAt"/> down.</summary>
    public static GradientSpec Shade()
    {
        ColorF veil = StageInk.Arm(Tok.Theme).Veil;
        return GradientDown(new GradientStop(0f, veil with { A = 0f }), new GradientStop(M.ScrimSolidAt, veil with { A = M.ScrimA }), new GradientStop(1f, veil with { A = M.ScrimA }));
    }

    /// <summary><paramref name="control"/> as a slot that comes and goes with a fold, cross-fading as the theme's declared swap
    /// (<see cref="ClassicTierMotion.SwapFade"/>).</summary>
    public static Element Folds(Element control) => control with
    {
        Enter = ClassicTierMotion.SwapFade, Exit = ClassicTierMotion.SwapFade, Transition = ClassicTierMotion.SwapFadeMotion,
    };

    /// <summary>The time pill's content: the labels on one line.</summary>
    public static BoxEl TimeBox(Element[] labels) => new()
    {
        Height = M.Button, Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.XS, Padding = new Edges4(M.TimePadX, 0f, M.TimePadX, 0f),
        Children = labels,
    };

    /// <summary>The "/" between the elapsed and the total time.</summary>
    public static Element TimeSlash() => Caption("/") with { Color = R.OnMedia.Ink };   // loc-allow: the times' own separator

    /// <summary>A group of controls on its dark pill; the pointer over it holds the bar on screen (over the empty row it does not).</summary>
    public static BoxEl Pill(Element[] kids, Action<bool> overControls) => new()
    {
        Height = M.PillH, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center, Padding = Edges4.All(M.PillPad), Corners = Radii.Circle(M.PillH),
        Fill = R.OnMedia.CoverScrim with { A = M.PillA },
        OnHoverMove = _ => overControls(true), OnPointerExit = () => overControls(false),
        Children = kids,
    };

    /// <summary>A 40 glyph button (a plate on hover and press).</summary>
    public static BoxEl Glyph(string glyph, Action? onClick, bool enabled, float size = M.Glyph, Action<NodeHandle>? onRealized = null) => new()
    {
        Width = M.Button, Height = M.Button, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Corners = Radii.Circle(M.Button),
        Fill = ColorF.Transparent,
        HoverFill = enabled ? R.OnMedia.Ink with { A = M.GlyphHoverA } : ColorF.Transparent,
        PressedFill = enabled ? R.OnMedia.Ink with { A = M.GlyphPressedA } : ColorF.Transparent,
        BrushTransitionMs = Design.Motion.Faster,
        HoverScale = R.Motion.ScaleEmphatic.HoverIf(enabled), PressScale = R.Motion.ScaleEmphatic.PressIf(enabled),
        Role = AutomationRole.Button, Focusable = enabled, AllowFocusOnInteraction = false, IsEnabled = enabled, OnClick = enabled ? onClick : null,
        Cursor = enabled ? CursorId.Hand : (CursorId?)null, OnRealized = onRealized,
        Children = [new TextEl(glyph) { Size = size, FontFamily = Tok.Definition.Fonts.Icon, Color = enabled ? R.OnMedia.Ink : R.OnMedia.InkTertiary }],
    };
}
