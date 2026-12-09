// ── Themes/Zune/Structure/Rules/ZuneSyncRules.cs — the numbers of Zune's Sync group (offline plan 10.6; package O12) ──────────────────────
//
// Z-OfflineSync: the group is flat blocks on the panel, one 1-DIP hairline between them, the words in the panel's ink and the choices as
// accent words (24 apart); the sending block draws the indeterminate bar across the block. Data, not decisions: `ZuneNotifications.cs` reads them.

using FluentGpu.Foundation;

namespace Wavee.Themes.Zune;

/// <summary>The constants of Zune's Sync group.</summary>
internal static class ZuneSyncRules
{
    /// <summary>A block's padding (12 above and below, on the panel's own column) and the hairline under it.</summary>
    public static readonly Edges4 BlockPadding = new(0f, 12f, 0f, 12f);

    /// <summary>The hairline between blocks.</summary>
    public const float Hairline = 1f;

    /// <summary>The gap between a block's lines, and the gap between its choices.</summary>
    public const float LineGap = 2f, WordsGap = 24f;

    /// <summary>The choices' row under the words.</summary>
    public static readonly Edges4 WordsMargin = new(0f, 4f, 0f, 0f);

    /// <summary>The sending track's margin.</summary>
    public static readonly Edges4 TrackMargin = new(0f, 8f, 0f, 0f);

    /// <summary>The glyph before the head line and the failed heading.</summary>
    public const float Glyph = 14f, GlyphGap = 10f;

    /// <summary>The glyph's drop onto the first line.</summary>
    public static readonly Edges4 GlyphMargin = new(0f, 2f, 0f, 0f);
}
