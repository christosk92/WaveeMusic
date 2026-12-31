// ── Themes/Zune/Structure/Rules/ZuneVideoRules.cs — the numbers of Zune's video surfaces ─────────────────────────────────────
//
// Read off Z-Video (the fullscreen chrome and the placement menu) and Z-Mini (the floating mini player, the docked video), at the 1440 x 900 Standard
// frame.

using FluentGpu.Foundation;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Zune;

/// <summary>What the video surfaces draw in one window tier: the strips and their targets (Z-Video, Z-Mini; Compact has 40 targets).</summary>
/// <param name="Tier">The window tier.</param>
/// <param name="WordH">A word action's target height (the fullscreen bar's and the docked strip's: 36, 40 at Compact).</param>
/// <param name="StripH">The floating mini player's top strip (32, 40 at Compact).</param>
/// <param name="GlyphBox">A glyph button of the mini player (28, 40 at Compact).</param>
/// <param name="ChromeAtRest">The hover chrome shows at rest (there is no hover on a Compact window's touch).</param>
/// <param name="BarPadL">The fullscreen bar's left padding (the frame's gutter: 16 / 24 / 48 / 48 / 64).</param>
/// <param name="BarPadR">The fullscreen bar's right padding.</param>
/// <param name="BarH">The fullscreen bar's height (Z-Video 48; Z-Video-Huge 56; 72 at Huge 4K, the stage's head).</param>
/// <param name="BarGap">The gap between the fullscreen bar's parts.</param>
/// <param name="LabelSize">The bar's label and words: type size (13; 14 at Huge; 17 at Huge 4K).</param>
/// <param name="LabelLine">Their line height.</param>
/// <param name="TitleSize">The track's title in the bar.</param>
/// <param name="TitleLine">Its line height.</param>
public sealed record ZuneStageVideoLayout(WidthTier Tier, float WordH, float StripH, float GlyphBox, bool ChromeAtRest, float BarPadL, float BarPadR,
    float BarH, float BarGap, float LabelSize, float LabelLine, float TitleSize, float TitleLine, bool LabelShown = true, bool TitleCentered = true,
    bool PageForm = false);

/// <summary>The video surfaces' numbers and their per-window-tier record.</summary>
public static class ZuneStageVideoRules
{
    /// <summary>The fullscreen bar: the gap between the title and its "official video · artist" run, and between the words at the right.</summary>
    public const float TitleGap = 8f, WordGap = 24f;

    // ── the Compact page form (Z-Video-Compact) ──

    /// <summary>The picture's aspect under the bar (the boards' 16:9 at the window's width).</summary>
    public const float PageAspect = 9f / 16f;

    /// <summary>The page's inset, the air above the title, under the subtitle and above the list's heading, and the gap between the list's rows.</summary>
    public const float PagePad = 16f, PageTitleTop = 16f, PageSubGap = 2f, PageBlockGap = 16f;

    /// <summary>The page's transport block: the strip's seek row, its button row and its padding (ZuneOnMediaLayout).</summary>
    public static float PageTransportH => ZuneOnMediaLayout.SeekRowH + ZuneOnMediaLayout.GlyphBox + 2f * ZuneOnMediaLayout.Pad;

    /// <summary>The page's list rows: their height (the Compact 40 target plus air) and the radio dot's ring.</summary>
    public const float PageRowH = 48f, PageDot = 8f, PageDotGap = 16f;

    /// <summary>The bar's collapse chevron (the page form's way out, "⌄ video").</summary>
    public const float PageChevron = 16f;

    private static readonly ZuneStageVideoLayout[] s_tiers =
    [
        // Z-Video-Compact: 40 targets, the chrome at rest (touch), the 16 gutter
        // the PAGE form: the 16:9 picture under the bar, then the title, the transport and the placement list (no overlay over the picture)
        new(WidthTier.Compact, WordH: 40f, StripH: 40f, GlyphBox: 40f, ChromeAtRest: true, BarPadL: 16f, BarPadR: 4f,
            BarH: 48f, BarGap: 4f, LabelSize: 13f, LabelLine: 18f, TitleSize: 15f, TitleLine: 20f, PageForm: true),
        // Z-Video-Small
        new(WidthTier.Small, WordH: 36f, StripH: 32f, GlyphBox: 28f, ChromeAtRest: false, BarPadL: 24f, BarPadR: 12f,
            BarH: 48f, BarGap: 20f, LabelSize: 13f, LabelLine: 18f, TitleSize: 15f, TitleLine: 20f, LabelShown: false, TitleCentered: false),   // the title leads the bar, no "video · full screen"
        // Z-Video, Z-Mini (Standard)
        new(WidthTier.Standard, WordH: 36f, StripH: 32f, GlyphBox: 28f, ChromeAtRest: false, BarPadL: 48f, BarPadR: 24f,
            BarH: 48f, BarGap: 24f, LabelSize: 13f, LabelLine: 18f, TitleSize: 15f, TitleLine: 20f),
        // Z-Video-Huge: the 56 bar, 64 / 24, 14 type, 44 targets
        new(WidthTier.Huge, WordH: 44f, StripH: 32f, GlyphBox: 28f, ChromeAtRest: false, BarPadL: 64f, BarPadR: 24f,
            BarH: 56f, BarGap: 28f, LabelSize: 14f, LabelLine: 20f, TitleSize: 17f, TitleLine: 22f, TitleCentered: false),   // the title follows the label
        // Huge 4K (no video board: the stage's Huge 4K head): the 72 bar, 96 / 32, 17 type, 56 targets
        new(WidthTier.Huge4K, WordH: 56f, StripH: 40f, GlyphBox: 36f, ChromeAtRest: false, BarPadL: 96f, BarPadR: 32f,
            BarH: 72f, BarGap: 36f, LabelSize: 17f, LabelLine: 22f, TitleSize: 20f, TitleLine: 26f),
    ];

    /// <summary>The record for window tier <paramref name="window"/>.</summary>
    public static ZuneStageVideoLayout Of(WidthTier window)
    {
        var tier = s_tiers[Math.Clamp((int)window, 0, s_tiers.Length - 1)];
        return Wavee.Theming.InspectSwitches.HoverChromeAtRest && !tier.ChromeAtRest ? tier with { ChromeAtRest = true } : tier;   // `mount chrome=shown`: an agent has no pointer
    }

    /// <summary>The record for <paramref name="facts"/>; Standard's where no frame resolved the tiers (a view mounted alone).</summary>
    public static ZuneStageVideoLayout OfFacts(in TierFacts facts) => Of(facts.Policy is null ? WidthTier.Standard : facts.Window);

    // ── the poster and its notice ────────────────────────────────────────────────────────────────────────────────────────

    public const float PosterOpacity = 0.4f, PosterDecodePx = 256f;

    public const float NoticeRing = 20f, NoticeText = 12f, NoticeGlyph = 18f, NoticeGap = 8f;

    public const ushort NoticeWeight = 600;

    /// <summary>The "this screen can't show protected video" notice: its title's size (lowercase, the label case), its explanation's size,
    /// the widest it reads at, its inset from the video box's edges and its gaps.</summary>
    public const float ScreenNoticeTitle = 15f, ScreenNoticeBody = 12f, ScreenNoticeMaxW = 400f, ScreenNoticeInset = 16f, ScreenNoticeGap = 6f;

    // ── the strips ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The fullscreen bar: 48 tall (Z-Video), its parts 24 apart, the label 13/18, the title 15, the words 13/18.</summary>
    public const float FullscreenBarH = 48f, BarGap = 24f, LabelSize = 13f, LabelLine = 18f, TitleSize = 15f, TitleLine = 20f, WordSize = 13f, WordLine = 18f;

    public const ushort TitleWeight = 400;

    /// <summary>The mini player's glyph (13) and its hover and pressed plates (the on-media ink at these alphas), the grip mark.</summary>
    public const float GlyphSize = 13f, GlyphHoverAlpha = 0.14f, GlyphPressedAlpha = 0.22f, GripMark = 8f, GripMarkInset = 2f;

    /// <summary>The docked strip's gap between its words.</summary>
    public const float StripGap = 16f, StripPadX = 12f;

    /// <summary>The pop-out's band: the inset beside the OS resize strip.</summary>
    public const float BandInset = 12f;

    /// <summary>The watch page's play disc.</summary>
    public const float PlayDisc = 64f;
}
