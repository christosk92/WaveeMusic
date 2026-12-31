// ── Themes/Common/Rules/CommonPlayerRailRules.cs — the fixed numbers of the players' progress line ─────────────────────

using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

internal static class CommonPlayerRailRules
{
    /// <summary>The band that takes the hand: between the mini player's times, across the full screen.</summary>
    public const float RowBand = 22f, StageBand = 28f;
    public static float BandOf(PlayerSeekForm form) => form == PlayerSeekForm.Stage ? StageBand : RowBand;

    /// <summary>The line along a window's foot: at rest, under the pointer, and the band around it.</summary>
    public const float EdgeRest = 3f, EdgeHot = 5f, EdgeBand = 12f;

    /// <summary>A line that takes no input is drawn at this share of its strength.</summary>
    public const float DisabledAlpha = 0.4f;

    /// <summary>The thumb under the pointer, and how long it takes to answer.</summary>
    public const float ThumbHot = 1.12f, ThumbMs = 120f;
}
