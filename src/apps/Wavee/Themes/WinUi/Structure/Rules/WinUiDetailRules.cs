// ── Themes/WinUi/Structure/Rules/WinUiDetailRules.cs — the numbers of WinUI's detail frame, album and hero (themes plan 6.2; P6 W6a) ──────────────────
//
// What the detail views (`Views\Detail\WinUiDetail*.cs`, `WinUiAlbum*.cs`) read instead of writing a literal (WVTH003 allows literals only in `Rules\**`).
// Boards: W-Album and its -Compact / -Small / -Huge / -Huge4K twins, W-SkeletonAlbum (-Compact / -Huge), W-Shell-Short. The tier records are `Tiers.Detail.cs`.
//
//   THE HERO (tall). The cover from the tier's edge (168; 232 at Huge) up to the words' height (WinUiHeroBalance: up to 280, 320 at
//   Huge, and 40 % of the row; owner 2026-11-29), r8 with the card shadow; the words bottom-aligned beside it: the eyebrow (Caption 12/16 in Text 2; 14/20 at
//   Huge), the title (Title Large 40/52), the billed artists as links in the accent beside their avatars (24 with a 2 ring, 28 at Huge, -8 overlap) and the
//   meta, then the action row 12 under (14 at Huge): the accent Play SplitButton, Shuffle and Save as bordered words (glyphs alone at Compact), Share and the
//   "..." plain, in ONE row that folds Share, then the words, then Tune into the "..." as it narrows (WinUiHeroBalance). Targets 32; 40 at Compact.
//   THE COMPACT HERO, in a window of any height: the cover bleeds (WinUiCoverBleed; owner 2026-12-31) and the words stand on it from the gutter: the title 28/36,
//   a list's description, ONE line of facts (what the eyebrow says elsewhere stands in it), the actions.
//   THE SHORT HERO (a window under 720 tall, from Small up): the 104 cover, the title 28/36, no eyebrow; with the list bar under it the hero is 168 tall, so the
//   sticky bar takes over after 120 of scroll.
//   THE STICKY BAR: 48 tall (the band the table's chrome pins under and the rows clip at), a 2c2c2c layer with a hairline under it, a 32 cover, the title
//   Body Strong 14/20 over the byline Caption 12/16, and Play as an accent button, on the tier's inset.
//
// Public, so `Wavee.Tests` pins the numbers.

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

/// <summary>The constants of WinUI's detail pages.</summary>
public static class WinUiDetailRules
{

    // ── the arms' cross-fade, the dock's reveal, the title's lines, the decode buckets ───────────────────────────────────────

    /// <summary>An arm enters and leaves on its opacity alone (a theme swap's cross-fade), on the control's fast beat.</summary>
    public static readonly EnterExit ArmFade = new(Opacity: 0f, Active: true);

    /// <inheritdoc cref="ArmFade"/>
    public static MotionTokenDef ArmFadeMotion => MotionTok.ControlFast;

    /// <summary>A hero piece only one form draws (audit B9: the cover beside the words and the one that bleeds, the billed avatars, the eyebrow and the description the short form drops):
    /// it enters and leaves on its opacity alone while the rest of the hero re-arranges.</summary>
    public static readonly EnterExit FormSwap = SwapFamilies.Declare("WinUi.Detail.FormSwap", new(Opacity: 0f, Active: true));

    /// <summary>A swap piece's Enter: <see cref="FormSwap"/> once its view has rendered before (a crossing mounts the other place's piece, which fades in), none
    /// on the view's first render (the page's own entrance owns that).</summary>
    public static EnterExit? SwapEnter(bool rendered) => rendered ? FormSwap : null;

    /// <summary>The covers of two heads, the one beside the words and the one under them, take turns on the form swap: the one that goes is out of the words' way before they pass
    /// it, and the one that comes waits until they have.</summary>
    public static EnterExit? CoverEnter(bool rendered) => rendered ? FormSwap with { DelayMs = MotionTok.ControlFaster.DurationMs } : null;

    /// <inheritdoc cref="CoverEnter"/>
    public static TransitionDynamics CoverLeaves => MotionTok.ControlFaster.ToDynamics();

    /// <summary>Has this view rendered before (false on its first render, true after)? Call it once per template, unconditionally, before any branch.</summary>
    public static bool Rendered(FluentGpu.Hooks.RenderContext hooks)
    {
        var seen = hooks.UseRef(false);
        bool was = seen.Value;
        seen.Value = true;
        return was;
    }

    /// <summary>The docked slot easing its width open and closed (350 ms open, 120 ms close, the WinUI sheet spline), the column inside keeping its full width.
    /// The width eases through REAL layout, so the page column beside it (the list, the hero) yields frame by frame: revealed, the slot was laid out at its
    /// new width at once and the page column snapped its whole width (488 at the 1920 crossing) under the easing edge.</summary>
    public static readonly LayoutTransition DockReveal = new(TransitionChannels.Size | TransitionChannels.Position,
        TransitionDynamics.Tween(350f, SheetSpline), SizeMode.Reflow, ExitDynamics: TransitionDynamics.Tween(120f, SheetSpline), Axes: SizeAxes.Width);

    /// <summary>The title wraps to at most this many lines.</summary>
    public const int TitleMaxLines = 2;

    /// <summary>The list bar's own inset inside the page inset (the table's bar surface pads 6).</summary>
    public const float BarInset = 6f;

    /// <summary>The cover's decode bucket for an edge, and the sticky bar's 32 cover.</summary>
    public static int CoverDecode(float edge) => edge <= 128f ? 256 : edge <= 288f ? 512 : 1024;

    /// <inheritdoc cref="CoverDecode"/>
    public const int BandCoverDecode = 256;

    /// <summary>The title bone's width: a share of the title's size.</summary>
    public static float SkelTitleW(WinUiHeroForm form) => form.TitleSize * 8f;

    // ── the insights sheet and the docked pane (the shared facts bento) ────────────────────────────────────────────────────

    /// <summary>The sheet's width, or this share of what it covers when that is narrower.</summary>
    public const float SheetWidth = 320f, SheetCoverFraction = 0.76f;

    /// <summary>The sheet's width over a region this wide; an unmeasured region answers <see cref="SheetWidth"/>.</summary>
    public static float SheetWidthFor(float coveredWidth)
        => !(coveredWidth > 0f) ? SheetWidth : MathF.Max(1f, MathF.Min(SheetWidth, MathF.Floor(coveredWidth * SheetCoverFraction)));

    /// <summary>The sheet's padding and the gap under its header; the bar toggle's edge and glyph; the close button's; the title's size and line; the cast's width.</summary>
    public const float SheetPad = 16f, SheetGap = 12f, SheetToggleEdge = 32f, SheetToggleGlyph = 15f, SheetCloseEdge = 32f, SheetCloseGlyph = 14f,
        SheetTitleSize = 16f, SheetTitleLine = 22f, SheetShadowW = 32f;

    /// <summary>The sheet's spline (0.1, 0.9, 0.2, 1.0).</summary>
    public static readonly EasingSpec SheetSpline = EasingSpec.CubicBezier(0.1f, 0.9f, 0.2f, 1.0f);

    /// <summary>The cast under the sheet's left edge: clear to 35 % black.</summary>
    public static ColorF SheetCastClear => ColorF.FromRgba(0, 0, 0, 0);

    /// <inheritdoc cref="SheetCastClear"/>
    public static ColorF SheetCastEdge => ColorF.FromRgba(0, 0, 0, 0x59);

    /// <summary>The docked insights pane (a column of the page): its width and the padding around the sheet's own.</summary>
    public const float DockedInsightsWidth = 360f;

    /// <inheritdoc cref="DockedInsightsWidth"/>
    public static readonly Edges4 DockPadding = new(4f, 8f, 4f, 8f);

    // ── the billed-artist line box ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The names' size, the "+N"'s size and line, and the trigger's side padding.</summary>
    public const float ArtistNamesSize = 14f, ArtistPlusSize = 12f, ArtistPlusLine = 16f, ArtistTriggerPadX = 6f;

    // ── the page inset (the frame's: 16 / 24 / 36 / 48, top 16 / 20 / 24 / 32) ──────────────────────────────────────────────

    /// <summary>The inset left and right of a window tier.</summary>
    public static float InsetOf(WidthTier tier) => tier switch { WidthTier.Compact => 16f, WidthTier.Small => 24f, WidthTier.Standard => 36f, _ => 48f };

    /// <summary>The inset at the top of a window tier.</summary>
    public static float InsetTopOf(WidthTier tier) => tier switch { WidthTier.Compact => 16f, WidthTier.Small => 20f, WidthTier.Standard => 24f, _ => 32f };

    /// <summary>The hit target of the hero's actions: 32, and the Compact 40.</summary>
    public const float Target = 32f, CompactTarget = 40f;

    /// <summary>The target of a window tier's buttons (32; the Compact 40).</summary>
    public static float TargetOf(WidthTier tier) => tier == WidthTier.Compact ? CompactTarget : Target;

    // ── the hero forms ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Compact, in a tall window as in a short one (owner 2026-12-31): the cover bleeds behind the words (<see cref="WinUiCoverBleed"/>, which also says where they
    /// start), the words 2 apart from the gutter, Title 28/36, a list's 24 portrait in the facts (its initials would fall under the type floor at 20), the actions 10 under, 8 to the list.</summary>
    public static WinUiHeroForm CompactHero { get; } = new(Bleeds: true, Cover: 0f, Gap: 0f, Eyebrow: false, EyebrowSize: 12f, EyebrowLine: 16f,
        TitleSize: 28f, TitleLine: 36f, InfoGap: 2f, Avatar: 0f, ActionTop: 10f, ListGap: 8f, TopInset: 0f, ListAvatar: 24f, ChipHeight: 18f);

    /// <summary>Small (W-Album-Small): the horizontal hero, a 168 cover, 24 gap, 20 over it.</summary>
    public static WinUiHeroForm SmallHero { get; } = new(Bleeds: false, Cover: 168f, Gap: 24f, Eyebrow: true, EyebrowSize: 12f, EyebrowLine: 16f,
        TitleSize: 40f, TitleLine: 52f, InfoGap: 4f, Avatar: 24f, ActionTop: 12f, ListGap: 12f, TopInset: 20f, CoverMax: 280f);

    /// <summary>Standard (W-Album): the same, 24 over it and 20 to the list bar.</summary>
    public static WinUiHeroForm StandardHero { get; } = SmallHero with { ListGap = 20f, TopInset = 24f };

    /// <summary>Huge (W-Album-Huge): a 232 cover, 32 gap, the eyebrow 14/20, the words 6 apart, 28 avatars, the actions 14 under, 24 to the list, 32 over it.</summary>
    public static WinUiHeroForm HugeHero { get; } = new(Bleeds: false, Cover: 232f, Gap: 32f, Eyebrow: true, EyebrowSize: 14f, EyebrowLine: 20f,
        TitleSize: 40f, TitleLine: 52f, InfoGap: 6f, Avatar: 28f, ActionTop: 14f, ListGap: 24f, TopInset: 32f, CoverMax: 320f);

    /// <summary>The short hero (W-Tiers "Small (height 600): short hero, cover 128, Title 28"; a window under 720 tall from Small up): the 128 cover, Title 28/36, no eyebrow,
    /// the air over it 8 and 8 to the list bar.</summary>
    public static WinUiHeroForm ShortHero { get; } = new(Bleeds: false, Cover: 128f, Gap: 16f, Eyebrow: false, EyebrowSize: 12f, EyebrowLine: 16f,
        TitleSize: 28f, TitleLine: 36f, InfoGap: 2f, Avatar: 0f, ActionTop: 8f, ListGap: 8f, TopInset: 8f, Description: false);

    /// <summary>The Small band's short hero (800 x 600: W-Playlist-Small, W-PlaylistFollowed-Small, W-LikedSongs-Small, W-Album-Small, W-Show-Small, W-Episode-Small all
    /// draw it): the 128 cover 20 from the words, the eyebrow (its chip 18), Title 28/36, a list's 20 portrait (an album's line is text alone), the actions 10 under.
    /// The words stay within the cover's height (18 + 2 + 36 + 2 + 24 + 10 + 32 = 124), so the short hero's band is unchanged.</summary>
    public static WinUiHeroForm SmallShortHero { get; } = ShortHero with
    {
        Gap = 20f, Eyebrow = true, ListAvatar = 20f, ActionTop = 10f, Description = false, ChipHeight = 18f,
    };

    /// <summary>The cover's corner radius (r8: W-Tokens' cover) and its shadow blur and alpha (the boards: 0 8 16 rgba(0,0,0,0.26)).</summary>
    public const float CoverRadius = 8f;

    /// <summary>The attribution's avatar ring (the card's colour round the portrait), and how far each overlaps the next.</summary>
    public const float AvatarRing = 2f, AvatarOverlap = 8f, AvatarGap = 8f;

    /// <summary>At most this many portraits stand in the pile (the board draws two); what leads the meta after the names.</summary>
    public const int AvatarMax = 3;

    /// <summary>What the names keep of a facts line that is too long for its column: they give way first, down to this, and only then the facts after them.</summary>
    public const float NamesFloor = 64f;

    /// <summary>What joins the names to the meta ("Edward Maya, Vika Jigulina · 15 songs · 57 min").</summary>
    public const string MetaLead = " · ";

    /// <summary>The "Saved" chip after the eyebrow (W-Playlist) or, at Compact, after the facts: 8 after the words, 0 6 padding, the 10 check 4 from its word, r4.</summary>
    public const float ChipAfterWords = 8f, ChipPad = 6f, ChipGap = 4f, ChipCheck = 10f, ChipRadius = 4f;

    /// <summary>The daylist strip's clock (the compact flip cells): the colon between two pairs of digits, its box and its run.</summary>
    public const float ClockColonW = 6f, ClockColonSize = 14f;

    /// <inheritdoc cref="ClockColonW"/>
    public const int ClockColonWeight = 300;

    /// <inheritdoc cref="ClockColonW"/>
    public const string ClockFont = "Segoe UI Variable Display";

    /// <summary>The air between a button on a cover ("Cover style" on Liked Songs, "Change cover" on one that bleeds) and the cover's edges.</summary>
    public const float CoverButtonAir = 10f;

    /// <summary>A playlist's picture is drawn a little richer than its file, the same on a list you may edit and on one you follow.</summary>
    public const float ListCoverSaturation = 1.18f;

    /// <summary>The veil over a whole cover you may change: under the pointer, darker while a picture is held over it, and what is written on it.</summary>
    public static readonly ColorF CoverVeil = ColorF.FromRgba(0, 0, 0, 133), CoverVeilOver = ColorF.FromRgba(0, 0, 0, 173), OnCoverVeil = ColorF.FromRgba(255, 255, 255);

    /// <summary>The veil's camera, the gap under it, its word (two lines at the most) and the ring while a picture is saved.</summary>
    public const float VeilGlyph = 32f, VeilGap = 6f, VeilWordSize = 12f, VeilWordMaxW = 120f, VeilRing = 20f;

    /// <inheritdoc cref="VeilGlyph"/>
    public const int VeilWordWeight = 600;

    /// <summary>What the chip takes of its line beside its word.</summary>
    public const float ChipChrome = ChipAfterWords + 2f * ChipPad + ChipCheck + ChipGap;

    /// <summary>The description line under the title (W-Playlist, W-PlaylistFollowed: 14/20).</summary>
    public const float DescriptionSize = 14f, DescriptionLine = 20f;

    /// <summary>The description's line count (one, ellipsized: the hero's heights never depend on its length).</summary>
    public const int DescriptionLines = 1;

    /// <summary>The Liked chip line's end fade where it rides the page bar.</summary>
    public const float ChipRailFade = 24f;

    /// <summary>A chip line's air (the Liked chips, a list's own filter bar): the rail's 8 split evenly, 4 above and 4 under, so the line stands centred
    /// between what is over it (the list bar at rest, the pinned band once it sticks) and the list's rule. The core's 8 all sat under it, so the stuck
    /// chips touched the band. The rail's extent (40 + 8, the table's arithmetic) is unchanged.</summary>
    public static Edges4 ChipRailAir => new(0f, Spacing.S / 2f, 0f, Spacing.S / 2f);

    /// <summary>A chip's hit slop above and under its 32 plate at Compact: the target is the Compact 40, the plate keeps the stock 32 (40-tall plates read
    /// as slabs in a narrow window).</summary>
    public static Edges4 CompactChipSlop => new(0f, (CompactTarget - Target) / 2f, 0f, (CompactTarget - Target) / 2f);

    /// <summary>A list's own filter bar (`WinUiListFilterBar`): the pills' 14 sides, the Notes toggle's quote mark at 16, the hairline between the toggle
    /// and the pills 20 tall.</summary>
    public const float FilterPillPadX = 14f, FilterMarkSize = 16f, FilterDividerHeight = 20f;

    /// <summary>The attribution line (14/20), and the small print of the hero's line (the "Saved" chip: 12/16).</summary>
    public const float AttributionSize = 14f, AttributionLine = 20f, MetaSize = 12f, MetaLine = 16f;

    /// <summary>The attribution row's FIXED box: the ringed portrait where the form draws portraits (24 + 2 x 2 = 28; 32 at Huge), else the 20 line. The row is reserved
    /// at this height from the first frame (the skeleton, a meta still loading, the facts arriving one by one), so nothing in the hero moves when its words land.</summary>
    public static float AttributionRow(float avatar) => avatar > 0f ? MathF.Max(avatar + 2f * AvatarRing, AttributionLine) : AttributionLine;

    /// <summary>The Play SplitButton: the label half's padding (0 14: the board's, 0 20 at Compact), the 32 chevron half, the 1-px divider at 20 %.</summary>
    /// <summary>Segoe Fluent Icons' SOLID transport pair (the boards draw the filled triangle and the bars).</summary>
    public const string PlaySolid = "", PauseSolid = "";

    public const float PlayPad = 14f, PlayPadCompact = 20f, PlayGlyph = 16f, PlayGap = 8f, SplitChevronGlyph = 12f, SplitDividerInk = 0.2f,
        SplitDivider = 1f;

    /// <summary>The action row's gap (8), and a bordered action's padding (0 12), glyph (16) and gap to its word (8).</summary>
    public const float ActionGap = 8f, ActionPad = 12f, ActionGlyph = 16f, ActionWordGap = 8f;

    // ── the balance and the fold (owner 2026-11-29, "go with concept 1": the hero-layout board's concept 1) ────────────────────────────────────────────────

    /// <summary>The cover's balance cap as a share of the words' row (the page column less the inset): with the form's <see cref="WinUiHeroForm.CoverMax"/>, the
    /// largest edge the cover grows to while it matches the words beside it (<see cref="WinUiHeroBalance"/>).</summary>
    public const float CoverShare = 0.40f;

    /// <summary>A width-driven switch of the hero (the fold mode, the title's step) goes back to its roomier form only once this much more room is there: a drag
    /// across the edge never flickers (the TierLadder hold).</summary>
    public const float FoldHold = 24f;

    /// <summary>The fold's margin over its estimate of the row's width (the labels are probed, the chrome is these numbers): a row the estimate fits fits.</summary>
    public const float FoldSlack = 8f;

    /// <summary>The action row's chrome around its probed words: a standard button's (0 11 padding), its glyph and the gap to the word, the Save toggle's
    /// (padding, the 14 heart and its 4).</summary>
    public const float ButtonChrome = 22f, GlyphChrome = 24f, ToggleChrome = 40f;

    /// <summary>The Play split's chrome around its word: the label half's padding, glyph and gap, the divider and the square chevron half.</summary>
    public static float PlayChrome(float target) => 2f * (target > Target ? PlayPadCompact : PlayPad) + PlayGlyph + PlayGap + SplitDivider + target;

    /// <summary>Tune's chrome around its word.</summary>
    public const float TuneChrome = 2f * ActionPad + ActionGlyph + ActionWordGap;

    // ── the sticky bar ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The bar's height (the band the hero collapses into), its cover and gap, the title and byline, and the Play button's padding.</summary>
    public const float BandHeight = 48f, BandCover = 32f, BandCoverRadius = 4f, BandGap = 12f, BandTitleSize = 14f, BandTitleLine = 20f,
        BandBylineSize = 12f, BandBylineLine = 16f, BandPlayPad = 16f;

    /// <summary>The short hero's height (8 over, the 128 cover, 8, the 44 list bar): the bar takes over after this less the 48 of scroll.</summary>
    public const float ShortHeroHeight = 188f, ShortCollapse = ShortHeroHeight - BandHeight;

    // ── the notice strip ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The strip's air: left and right (the page inset is added), top, bottom.</summary>
    public const float NoticeTop = 8f, NoticeBottom = 4f;

    // ── the aside (W-Album-Huge, W-Album-Huge4K) ─────────────────────────────────────────────────────────────────────────────

    /// <summary>The aside column's width (440; 480 from 3200), the air between it and the list (48), its top air (4) and the gap between its sections (24).</summary>
    public const float AsideWidth = 440f, AsideWideWidth = 480f, AsideGap = 48f, AsideTop = 4f, AsideSectionGap = 24f, AsideTitleGap = 8f;

    /// <summary>A section's title in the aside and under the table: Subtitle 20/28.</summary>
    public const float SectionTitleGap = 12f, SectionGap = 24f;

    /// <summary>The fact card (About this album): r8, a 44-tall row 12 gap, 16 padding, the key at 12 in a 120 lane, the value 14.</summary>
    public const float FactRowMin = 44f, FactPadX = 16f, FactKeyWidth = 120f, FactKeySize = 12f, FactValueSize = 14f, FactGap = 12f, CardRadius = 8f;

    /// <summary>An artist row ("Artists on this album"): 64 tall, 12 padding and gap, a 44 portrait, Follow at 32.</summary>
    public const float ArtistRowHeight = 64f, ArtistRowPad = 12f, ArtistPortrait = 44f, ArtistRowGap = 12f, ArtistNameSize = 14f, ArtistNameLine = 20f,
        ArtistSubSize = 12f, ArtistSubLine = 16f, ArtistRowGapBetween = 8f;

    /// <summary>"More by": two columns of covers 16 apart, the title 14/20 semibold 6 under, the sub 12/16.</summary>
    public const float MoreColumns = 2f, MoreGap = 16f, MoreTitleGap = 6f;

    /// <summary>"Fans also like" under the list at Huge: seven columns 24 apart, a 56 portrait 12 left of the name.</summary>
    public const float FansPortrait = 56f, FansGap = 24f, FansNameGap = 12f, FansRowGap = 16f, FansItemMin = 130f;

    /// <summary>The most fans in a row.</summary>
    public const int FansColumns = 7;

    // ── the trailing band under the list (Compact, Small, Standard) ──────────────────────────────────────────────────────────

    /// <summary>The band's section: title Subtitle 20/28, 12 over its body, 24 between sections; "Show all N" in the accent on the title's line.</summary>
    public const float BandSectionGap = 24f, BandTitleGap = 12f;

    /// <summary>The shelf's cards: between 150 and 200 wide, 12 apart; a Compact strip's 140 with the next card peeking.</summary>
    public const float ShelfMinCard = 150f, ShelfMaxCard = 200f, ShelfGap = 12f;

    /// <summary>The stack's rows (a related album or playlist, a merch listing): the row 56 tall, a 40 cover, the 4 between rows.</summary>
    public const float StackRow = 56f, StackArt = 40f, StackRowGap = 4f, MerchRow = 56f, MerchPriceSize = 14f, PlaceholderRow = 56f;

    /// <summary>The video hero card (one video): a 200x112 thumb beside its words; the shelf's 16:9 cards 220 to 300 wide.</summary>
    public const float VideoThumbW = 200f, VideoThumbH = 112f, VideoFab = 40f, VideoCardMinW = 220f, VideoCardMaxW = 300f, VideoAspect = 16f / 9f;

    /// <summary>The flyout of every billed artist: the row 44 tall, its portrait 32, the name 14/20 semibold, the row radius 4.</summary>
    public const float FlyoutPortrait = 32f, FlyoutNameSize = 14f, FlyoutNameLine = 20f, FlyoutRowRadius = 4f, FlyoutListGap = 2f;

    // ── the skeleton (W-SkeletonAlbum) ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The bones: the corner radius, the eyebrow, the attribution row's avatar and the action row's plates.</summary>
    public const float BoneRadius = 4f, SkelEyebrowW = 150f, SkelEyebrowH = 16f, SkelNameW = 272f, SkelNameH = 20f, SkelAvatar = 24f,
        SkelPlayW = 104f, SkelShuffleW = 88f, SkelSaveW = 88f, SkelMoreW = 32f;
}
