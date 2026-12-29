// ── Themes/Common/Rules/CommonDropPanelRules.cs — the drop panel's numbers (#240 §3.15, board 22) ──────────────────────────────

using FluentGpu.Animation;
using FluentGpu.Foundation;

namespace Wavee.Themes.Common;

/// <summary>The drop panel's numbers (WinUI and Classic).</summary>
internal static class CommonDropPanelRules
{
    /// <summary>The drop panel (#240 §3.15, board 22): its key, and each zone's (a lint and trace family).</summary>
    public const string DropPanelKey = "shell.drop-panel";

    static readonly string[] s_dropZoneKeys = ["shell.drop-zone.0", "shell.drop-zone.1", "shell.drop-zone.2", "shell.drop-zone.3"];

    public static string DropZoneKey(int index) => s_dropZoneKeys[Math.Clamp(index, 0, s_dropZoneKeys.Length - 1)];

    /// <summary>The panel card: 16 around the zones, 8 between them (board 22: a 720 card for three 222 zones), and 16 kept from the
    /// page's edges.</summary>
    public static readonly Edges4 DropPanelPadding = new(16f, 16f, 16f, 16f), DropLayerPadding = new(16f, 16f, 16f, 16f);
    public const float DropZoneGap = 8f, DropZoneW = 222f, DropZoneH = 226f, DropPanelPad = 16f;

    /// <summary>Where the page is narrower than the card, the zones of a row shrink together to 120 at least, the width that holds every
    /// word of a verb and its consequence in all of Wavee's languages (Dutch "bibliotheek": 106). Narrower still they stand two in a
    /// row, each 212 high.</summary>
    public const float DropZoneMinW = 120f, DropZonePairH = 212f;

    /// <summary>The card's narrowest: what the narrowest window (300) leaves inside the layer's margins. A page squeezed narrower beside
    /// an open pane gives way to it.</summary>
    public const float DropPanelMinW = 268f;

    /// <summary>How the zones stand on the page: how many in a row, and one zone's size.</summary>
    public readonly record struct DropFit(int PerRow, float ZoneW, float ZoneH)
    {
        /// <summary>The card's width: a row of zones, the gaps and the padding.</summary>
        public float CardW => PerRow * ZoneW + (PerRow - 1) * DropZoneGap + 2f * DropPanelPad;

        /// <summary>One zone's width: the last of three standing two in a row has its row to itself and fills it.</summary>
        public float WidthOf(int index, int zones) => index == zones - 1 && zones % PerRow == 1 && PerRow > 1 ? PerRow * ZoneW + DropZoneGap : ZoneW;
    }

    /// <summary>The fit of <paramref name="zones"/> zones on <paramref name="page"/>: one row where each keeps
    /// <see cref="DropZoneMinW"/>, else rows of two. A page too short for two rows (464) keeps the one row.</summary>
    public static DropFit Fit(Size2 page, int zones)
    {
        zones = Math.Max(1, zones);
        float room = Math.Max(DropPanelMinW, page.Width - DropLayerPadding.Left - DropLayerPadding.Right) - 2f * DropPanelPad;
        float oneRow = ZoneWidth(room, zones);
        bool pairs = zones > 2 && oneRow < DropZoneMinW && page.Height >= 2f * DropZonePairH + DropZoneGap + 2f * DropPanelPad;
        return pairs ? new DropFit(2, ZoneWidth(room, 2), DropZonePairH) : new DropFit(zones, oneRow, DropZoneH);
    }

    static float ZoneWidth(float room, int perRow) => Math.Min(DropZoneW, (room - (perRow - 1) * DropZoneGap) / perRow);

    /// <summary>The strokes: 1 for the card and a resting zone (dashed 4 on, 4 off), 2 for the lit zone; the lit zone's accent tint.</summary>
    public const float DropStroke = 1f, DropHotStroke = 2f, DropDash = 4f, DropHotTintA = 0.16f;

    /// <summary>A zone's inside, centred: the 52 glyph plate (a 20 glyph) and 18 under it; the title (Subtitle, 3 lines at most) and
    /// 4 above the consequence (Body, 2 lines): 198 at most, inside the 212 of a zone in a row of two. The words keep 3 from its sides.</summary>
    public static readonly Edges4 DropZonePadding = new(3f, 0f, 3f, 0f), DropGlyphMargin = new(0f, 0f, 0f, 18f), DropDetailMargin = new(0f, 4f, 0f, 0f);
    public const float DropGlyphPlate = 52f, DropGlyph = 20f;
    public const int DropTitleLines = 3, DropDetailLines = 2;

    /// <summary>The panel's entrance and exit: WinUI's flyout fade (167 ms decelerate in, 83 ms accelerate out).</summary>
    public static readonly LayoutTransition DropPanelMotion = new(TransitionChannels.Opacity,
        TransitionDynamics.Tween(Design.Motion.Fast, Easing.FluentDecelerate),
        Enter: new EnterExit(Opacity: 0f, Active: true), Exit: new EnterExit(Opacity: 0f, Active: true),
        ExitDynamics: TransitionDynamics.Tween(Design.Motion.Faster, Easing.FluentAccelerate));
}
