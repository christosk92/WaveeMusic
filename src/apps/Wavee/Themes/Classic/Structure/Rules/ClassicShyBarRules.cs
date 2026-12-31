// ── Themes/Classic/Structure/Rules/ClassicShyBarRules.cs — the numbers of Classic's pinned bar ────────────────────────────────────────
//
// The band's own geometry (56 tall, its words' 20 line, the 24 between its parts, the title's 280) is the core's `Detail.BandLayout`, which the page hosts read too.
// This is what the band has beside its words: the cover the head's own shrinks into, and the byline's line.

namespace Wavee.Themes.Classic;

/// <summary>The numbers of Classic's pinned bar.</summary>
public static class ClassicShyBarRules
{
    /// <summary>The cover (or the portrait) at the bar's start: its edge, its gap to the title and a record's corner.</summary>
    public const float Cover = 32f, CoverGap = 12f, CoverRadius = 4f;

    /// <summary>What an album's or a list's title keeps beside the cover: a band whose words leave it less (a narrow page with Insights) has no cover.</summary>
    public const float TitleRoom = 96f;

    /// <summary>The band's cover is decoded at this many pixels (sharp at 200 %).</summary>
    public const int CoverDecode = 64;

    /// <summary>The byline's line under the title (Caption 12/16).</summary>
    public const float BylineLine = 16f;
}
