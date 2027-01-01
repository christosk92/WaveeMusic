// ── Themes/WinUi/Structure/Rules/WinUiPlayerRules.cs — WinUI's hand on the full-screen and the mini player ─────────────────────────────
//
// The look is the one Classic wears too (`CommonPlayerLook`); WinUI's own are the corners of its controls and the slider's thumb on the progress line: a
// ring in the control's solid fill with the accent in it.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Pal;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.WinUi;

internal static class WinUiPlayerRules
{
    /// <summary>The ring's hairline and its shadow, on whatever ground the song gives.</summary>
    static readonly ColorF s_ring = ColorF.FromRgba(0, 0, 0, 0x24), s_shadow = ColorF.FromRgba(0, 0, 0, 0x3D);

    /// <summary>The line across the full screen, and the smaller one between the mini player's times.</summary>
    static readonly PlayerRailLook s_stage = new()
    {
        Track = 4f, Corner = 2f, Thumb = 20f, ThumbDot = 10f, ThumbFill = Knob, ThumbRing = 1f, ThumbRingInk = s_ring, ThumbShadow = new ShadowSpec(3f, 1f, 0f, s_shadow),
    };

    static readonly PlayerRailLook s_mini = s_stage with { Thumb = 14f, ThumbDot = 7f };

    /// <summary>The slider's ring: the control's solid fill of the side the song is drawn on.</summary>
    static ColorF Knob(PlayerColours colours) => (colours.Dark ? Tok.Definition.Dark : Tok.Definition.Light).FillControlSolid;

    /// <summary>The full screen: a picture's corners, a control's, a list row's plate, a menu's.</summary>
    public static readonly StageStyle Stage = CommonPlayerLook.Fluent(picture: 8f, button: static _ => 4f, row: 5f, sheet: 8f, Rail, s_stage);

    /// <summary>The mini player lets a little of its acrylic window through.</summary>
    public static readonly MiniPlayerStyle Mini = CommonPlayerLook.FluentMini(picture: 4f, slot: 1) with
    {
        GroundAlpha = 0.82f, MaterialLight = WindowMaterial.Acrylic, MaterialDark = WindowMaterial.Acrylic,
    };

    static Element Rail(PlayerSeekRequest request) => CommonPlayerRail.Draw(request, request.Form == PlayerSeekForm.Stage ? s_stage : s_mini);
}
