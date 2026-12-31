// ── Themes/Classic/Structure/Rules/Tiers.PanelContent.cs — what the side panel's views lay out per window tier (themes plan 3.2; TC3) ──
//
// The queue, lyrics and video views lay out at whatever width the panel frame gives them (200-500, `ClassicPanelTiers`) because every row is
// fluid; what changes per WINDOW tier is the hit target: a Compact window shows the panel as a sheet or an overlay, so its targets are at least
// 40 x 40 (the brief's Compact rule).

using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Classic;

/// <summary>The panel views' contents, per window tier.</summary>
public static class ClassicPanelContentTiers
{
    private static readonly ClassicPanelContentLayout[] s_tiers =
    [
        // Compact: the panel is a sheet or an overlay; every target of its content is at least 40 x 40.
        new(WidthTier.Compact, Target: 40f, HeartBox: 40f, CloseBox: 40f, MediaGlyphBox: 40f, MediaStripH: 40f, MediaChromeAtRest: true, VideoTitleActions: false),
        // Small up: the boards' desktop targets (the 26 heart lane, the 32 close, the hover-revealed 24 media glyphs on their 30 strip).
        new(WidthTier.Small, Target: 0f, HeartBox: 26f, CloseBox: 32f, MediaGlyphBox: 24f, MediaStripH: 30f, MediaChromeAtRest: false, VideoTitleActions: false),
        new(WidthTier.Standard, Target: 0f, HeartBox: 26f, CloseBox: 32f, MediaGlyphBox: 24f, MediaStripH: 30f, MediaChromeAtRest: false, VideoTitleActions: false),
        // Huge (C-Video-Huge): the video's title row carries the heart and the "..." beside the title.
        new(WidthTier.Huge, Target: 0f, HeartBox: 26f, CloseBox: 32f, MediaGlyphBox: 24f, MediaStripH: 30f, MediaChromeAtRest: false, VideoTitleActions: true),
    ];

    /// <summary>The video title row's heart and "..." buttons (C-Video-Huge: 32 x 32, 12 from the title).</summary>
    public const float VideoTitleButton = 32f, VideoTitleGap = 12f;

    /// <summary>The record for window tier <paramref name="window"/> (Huge 4K reads Huge's).</summary>
    public static ClassicPanelContentLayout For(WidthTier window) => s_tiers[Math.Min((int)window, (int)WidthTier.Huge)];

    /// <summary>The record for <paramref name="facts"/>; Standard's where no frame resolved the tiers.</summary>
    public static ClassicPanelContentLayout Of(in TierFacts facts) => For(facts.Policy is null ? WidthTier.Standard : facts.Window);
}

/// <summary>What Classic's queue, lyrics and video views lay out inside the panel in one window tier.</summary>
/// <param name="Tier">The window tier.</param>
/// <param name="Target">The least hit target of the content (0: the desktop sizes stand).</param>
/// <param name="HeartBox">The queue rows' heart button.</param>
/// <param name="CloseBox">The queue rows' remove button.</param>
/// <param name="MediaGlyphBox">The video surfaces' chrome glyph buttons (the docked strip, the floating picture).</param>
/// <param name="MediaStripH">The video surfaces' chrome strip.</param>
/// <param name="MediaChromeAtRest">The video chrome shows at rest (no hover on a narrow, touch-sized window: C-Video-Compact).</param>
/// <param name="VideoTitleActions">The video body's title row carries the heart and the "..." beside the title (C-Video-Huge).</param>
public sealed record ClassicPanelContentLayout(WidthTier Tier, float Target, float HeartBox, float CloseBox, float MediaGlyphBox, float MediaStripH, bool MediaChromeAtRest,
    bool VideoTitleActions)
{
    /// <summary><paramref name="desktop"/> raised to the tier's least target.</summary>
    public float AtLeast(float desktop) => MathF.Max(desktop, Target);

    /// <summary>The least size a target box takes in this tier: the tier's target, or none (auto) where the desktop sizes stand.</summary>
    public float MinTarget => Target > 0f ? Target : float.NaN;
}
