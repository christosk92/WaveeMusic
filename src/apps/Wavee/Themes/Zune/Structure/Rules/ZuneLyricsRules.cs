// ── Themes/Zune/Structure/Rules/ZuneLyricsRules.cs — the numbers of Zune's lyrics surface (P5 Z4c) ──────────────────────────

using Wavee.Theming.Contracts;

namespace Wavee.Themes.Zune;

/// <summary>What <c>ZuneLyrics</c> lays out around the lines.</summary>
public static class ZuneLyricsRules
{
    /// <summary>The video note (12, 600) and the resync word (13/18 in the accent, 600), the ring (18), the gaps and pad of the flat plate.</summary>
    public const float VideoNoteSize = 12f, ResyncLabelSize = 13f, ResyncLabelLine = 18f, ResyncRing = 18f, ResyncGap = 8f, ResyncPadX = 12f,
        ResyncPadY = 6f, ResyncRiseDy = 4f;

    public const ushort NoteWeight = 600, ResyncWeight = 600;

    /// <summary>The dots' entrance scale and corner fraction (a dot is round: Zune's one round part on the lyrics surface).</summary>
    public const float DotsEnterScale = 0.72f, DotRadiusFraction = 0.5f;

    /// <summary>The resync word's target: a finger's in a Compact window.</summary>
    public static float TargetOf(WidthTier window) => window == WidthTier.Compact ? 40f : 36f;
}
