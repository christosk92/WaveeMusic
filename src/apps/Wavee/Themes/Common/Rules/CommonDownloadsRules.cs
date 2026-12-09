// ── Themes/Common/Rules/CommonDownloadsRules.cs — the numbers of the downloads page and the downloads indicator (transfer plan 12.1, visuals 4b) ──
//
// From the canvases' Downloads, DownloadsCompact and Activity boards (WinUI, Zune, Classic working copies) and the plan's column sketch. Data, not
// decisions (WVTH003 allows literals only here, in `Rules\**`); the tier decisions are `CommonDownloadsLayout` (Tiers.cs), the words are the core's.

using FluentGpu.Animation;
using FluentGpu.Foundation;

namespace Wavee.Themes.Common;

/// <summary>The constants of the downloads page and the downloads indicator.</summary>
public static class CommonDownloadsRules
{
    // ── keys ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The head block (title, counts, Pause all, tiles, the overall bar, the banner, the selector).</summary>
    public const string HeadKey = "downloads:head";
    /// <summary>A figure tile: + its index.</summary>
    public const string FigureKey = "downloads:figure:";
    /// <summary>The overall bar.</summary>
    public const string TotalKey = "downloads:total";
    /// <summary>The banner.</summary>
    public const string BannerKey = "downloads:banner";
    /// <summary>The view selector.</summary>
    public const string ViewsKey = "downloads:views";
    /// <summary>The list.</summary>
    public const string ListKey = "downloads:list";
    /// <summary>The issue log.</summary>
    public const string IssuesKey = "downloads:issues";
    /// <summary>An empty view's vacancy.</summary>
    public const string EmptyKey = "downloads:empty";
    /// <summary>The page's two forms: the head pinned over the list, or the head as the list's first item (Compact, Short).</summary>
    public const string PinnedKey = "downloads:pinned", ScrollsKey = "downloads:scrolls";

    /// <summary>The two forms cross-fade when the page's tier crosses between them: the page's declared tier swap (opacity only, the control's fast
    /// clock), as the library's split arms do.</summary>
    public static readonly EnterExit FormSwap = SwapFamilies.Declare("Common.Downloads.FormSwap", new EnterExit(Opacity: 0f, Active: true));
    public static MotionTokenDef FormSwapMotion => MotionTok.ControlFast;

    /// <summary>The page gutters: spacers that ease to a new width when a tier crossing changes it (through real layout, so the column rides it),
    /// as the local collection's do.</summary>
    public const string GutterStartKey = "downloads:gutter:start", GutterEndKey = "downloads:gutter:end";
    public const float GutterMs = 250f;
    public static readonly LayoutTransition GutterEase = new(TransitionChannels.Size, TransitionDynamics.Tween(GutterMs, Easing.SmoothOut),
        Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Width);
    /// <summary>The indicator.</summary>
    public const string IndicatorKey = "downloads:indicator";
    /// <summary>The indicator's flyout.</summary>
    public const string FlyoutKey = "downloads:flyout";

    // ── the head ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The download glyph beside the page title.</summary>
    public const float TitleGlyphSize = 24f;
    /// <summary>The Compact title wraps to this many lines before it ellipsizes.</summary>
    public const int TitleLines = 2;
    /// <summary>Pause all and Resume all share one width, so a flip never moves the counts beside it.</summary>
    public const float PauseAllWidth = 120f;
    /// <summary>A count pill's and a meta line's text size and line height.</summary>
    public const float SmallTextSize = 12f;
    /// <inheritdoc cref="SmallTextSize"/>
    public const float SmallTextLine = 16f;
    /// <summary>A count pill's height.</summary>
    public const float PillHeight = 24f;
    /// <summary>The weight of a count pill's words.</summary>
    public const int PillWeight = 400;
    /// <summary>The four tiles' widest extent together (4 x 240, the board).</summary>
    public const float TilesMaxWidth = 960f;
    /// <summary>The tile card's hairline.</summary>
    public const float TileBorder = 1f;

    // ── the list (the plan's columns) ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>An item on one line (Small and up).</summary>
    public const float RowOneLine = 48f;
    /// <summary>An item on two lines (Compact).</summary>
    public const float RowTwoLines = 72f;
    /// <summary>A group header.</summary>
    public const float GroupExtent = 48f;
    /// <summary>The Compact head's seed extent in the list, before it is measured.</summary>
    public const float HeadEstimate = 520f;
    /// <summary>A row's progress track.</summary>
    public const float BarWidth = 160f;
    /// <summary>The Compact row's progress track.</summary>
    public const float CompactBarWidth = 80f;
    /// <summary>The size column ("412 MB of 1.1 GB").</summary>
    public const float SizeWidth = 150f;
    /// <summary>The status box: a chip OR the speed and the time left, never wider.</summary>
    public const float StatusWidth = 210f;
    /// <summary>The speed inside the status box ("12.4 MB/s"); the time left takes the rest, trimmed past it (the board's 190 widened to fit
    /// "Less than a minute" in Zune's and Classic's type).</summary>
    public const float SpeedWidth = 80f;
    /// <summary>The actions column (a verb and Cancel), right-aligned.</summary>
    public const float ActionsWidth = 170f;
    /// <summary>A group's verb box (Pause or Resume), right-aligned.</summary>
    public const float GroupVerbWidth = 96f;
    /// <summary>A group's rule.</summary>
    public const float RuleThickness = 1f;
    /// <summary>A chip's height and side padding.</summary>
    public const float ChipHeight = 24f;
    /// <inheritdoc cref="ChipHeight"/>
    public const float ChipPadX = 8f;
    /// <summary>The Cancel glyph.</summary>
    public const float CancelGlyph = 12f;
    /// <summary>A track's ink: the board's 12 % white over the page.</summary>
    public const float TrackAlpha = 0.12f;
    /// <summary>A caution or critical chip's plate: the tone at this alpha.</summary>
    public const float ChipToneAlpha = 0.22f;

    /// <summary>How often a counting-down chip ("Retrying in 12 s") re-asks its words.</summary>
    public const float CountdownMs = 1000f;

    // ── Recent issues ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>An issue line's least height.</summary>
    public const float IssueRowMin = 48f;
    /// <summary>The time column.</summary>
    public const float IssueTimeWidth = 56f;
    /// <summary>The item column.</summary>
    public const float IssueTitleWidth = 160f;
    /// <summary>The Compact item column.</summary>
    public const float CompactIssueTitleWidth = 110f;

    // ── the indicator (visuals concept 4b) ────────────────────────────────────────────────────────────────────────────

    /// <summary>The nav row: two lines tall in every state, so nothing moves.</summary>
    public const float NavRowHeight = 52f;
    /// <summary>The ring or glyph.</summary>
    public const float GlyphSize = 16f;
    /// <summary>The titlebar button's edge.</summary>
    public const float ButtonEdge = 32f;
    /// <summary>The count badge's least edge and its words.</summary>
    public const float BadgeEdge = 16f;
    /// <inheritdoc cref="BadgeEdge"/>
    public const float BadgeTextSize = 11f;
    /// <summary>The badge's overhang past the button's corner.</summary>
    public const float BadgeOverhang = -3f;
    /// <summary>The critical dot.</summary>
    public const float DotSize = 6f;
    /// <summary>The Zune word line's reserved width.</summary>
    public const float WordLineWidth = 180f;
    /// <summary>The Zune line track.</summary>
    public const float LineThickness = 2f;
    /// <summary>The gap between the words and the line.</summary>
    public const float WordLineGap = 4f;
    /// <summary>The Zune disc's edge.</summary>
    public const float DiscEdge = 32f;
    /// <summary>The disc's outline at rest.</summary>
    public const float DiscStroke = 2f;
    /// <summary>The badge's weight.</summary>
    public const int BadgeWeight = 600;
    /// <summary>The ring follows the overall fraction in 1/50 steps (2 %): a determinate ring re-renders its arc per change.</summary>
    public const float RingSteps = 50f;
    /// <summary>The flyout's width.</summary>
    public const float FlyoutWidth = 360f;
    /// <summary>The flyout's padding.</summary>
    public const float FlyoutPad = 16f;

    // ── the marks and the header control (visuals concept sections 2 and 4.1; M5) ───────────────────────────────────────

    /// <summary>The ring's steps: a downloading mark re-renders once per step (30 degrees), never per tick.</summary>
    public const int MarkSteps = 12;
    /// <summary>The short accent arc of a download that has stored nothing yet.</summary>
    public const float MarkMinSweep = 36f;
    /// <summary>The Downloading ring's track: the primary ink at 15 % (visuals 2: 12-18 %).</summary>
    public const float MarkTrackAlpha = 0.15f;
    /// <summary>The worded control (WinUI's Header board: 172 wide in every state): its padding, the mark's gap and its border.</summary>
    public const float ControlPadX = 11f;
    public const float ControlGap = 8f;
    public const float ControlBorder = 1f;
    /// <summary>A label width where no text seam can measure (a headless backend without fonts).</summary>
    public const float ControlFallbackLabel = 112f;
    /// <summary>The remove confirm under the control (the boards' card).</summary>
    public const string ConfirmKey = "downloads:confirm";
    public const float ConfirmWidth = 320f;
    /// <summary>The sidebar's trailing collection mark (section 4.6): 12 in a 14 slot.</summary>
    public const float SidebarMark = 12f, SidebarRing = 1.5f, SidebarGlyph = 8f;
    /// <summary>The header mark inside the Download control.</summary>
    public const float HeaderMark = 16f, HeaderRing = 2f, HeaderGlyph = 9f;

    // ── the episode button (visuals concept 4.5; G7) ─────────────────────────────────────────────────────────────────────

    /// <summary>An episode row's download button: a 32 DIP target (the row's own action size) around a 20 DIP mark (the Podcast boards).</summary>
    public const float EpisodeMark = 20f, EpisodeRing = 2f, EpisodeGlyph = 10f;
    /// <summary>An Unavailable episode's button: disabled, at the concept's dim.</summary>
    public const float UnavailableOpacity = 0.45f;
}
