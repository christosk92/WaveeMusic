// ── Themes/Zune/Structure/Rules/ZuneRecentsRules.cs — the numbers of Zune's Recents page (themes plan 6.3; P5 Z7) ───────────────────────────
//
// Boards Z-Recents (Standard), -Compact, -Small, -Huge. The page has no masthead and no pivot strip: the band's row 2 carries the four pivots
// (all · music · podcasts · artists) and the "overview" word, published by the core host. What the page draws:
//
//   the list    day headings (22 light, a hairline, the count at the end; the core's 48 band, the sticky copy pinned over the rows), then the core's
//               64 rows: the kind word (64), the 48 art, the title over its caption, the time (64) and the chevron (32), the drawer under an open
//               row (40 track rows, 72 in). Small drops the kind word into the caption and sizes to the 52-ish board row; Compact stacks it and
//               makes the chevron a 40 target. The row height itself is the core's (`RecentsLayout.RowHeight`, 64): the measured layout, the
//               sticky band and the drawer's cached extent all read it, so no tier changes it.
//   overview    beside the list from Small: 220 (Small), 300 (Standard), 420 (Huge), 28 / 48 / 56 from the list. The month grids (7 equal columns,
//               cells 24 / 28 / 48 tall), the heat key, "jump to today" and the busiest day. Compact has none beside the list: the "overview" word
//               zooms the list out to the calendar (the host's semantic zoom), which every tier keeps. While zoomed out the aside sums the month up
//               (its plays, the days with music, the busiest day, the most played) instead of repeating the calendar, its key and "jump to today".
//   calendar    the zoomed-out view: every month as a card of seven columns of SQUARE cells (the column's width / 7, capped per tier: 52 / 44 /
//               44 / 56), the month's name in the display voice over its line, initials over the columns; a month with no plays is its name
//               and line alone.
//
// WVTH003 allows literals only here; WVTH013 keeps every width decision in the tier record (`ZuneRecentsTiers`, by CONTENT tier).

using FluentGpu.Foundation;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Zune;

/// <summary>Which of the display roles a heading wears.</summary>
public enum ZuneRecentsHead : byte
{
    /// <summary>The 22/28 light voice.</summary>
    Small,
    /// <summary>The 26/32 light voice.</summary>
    Standard,
    /// <summary>The 40/48 light voice (the page hero).</summary>
    Large,
}

/// <summary>The numbers and node keys of Zune's Recents page.</summary>
public static class ZuneRecentsRules
{
    // ── the node keys (the tests find them) ──────────────────────────────────────────────────────────────────────────────

    /// <summary>The page, its column, the list column, the overview aside and its body, the month grid prefix, the kind lane.</summary>
    public const string PageKey = "zune-recents-page", ColumnKey = "zune-recents-column", ListKey = "zune-recents-list", AsideKey = "zune-recents-aside",
        OverviewKey = "zune-recents-overview", MonthPrefix = "zune-recents-month:", KindLaneKey = "zune-recents-kind";

    // ── the page ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The list's foot (the shell clips above the player bar; this is breathing room).</summary>
    public const float PageBottom = 16f;

    /// <summary>A day heading: the gap between its label, its hairline and its count; the hairline's height; the hairline's floor (it never collapses
    /// beside a long label or count, so every heading wears the one form: label, rule, count).</summary>
    public const float DayGap = 16f, DayRule = 1f, DayRuleMin = 24f;

    /// <summary>The distance from a row's trailing edge to its chevron glyph's right edge, which a day heading's count aligns to: the row's pad, then
    /// (where the played-at stamp is not stacked) the "..." lane and the gap before it, then the chevron lane's air around its glyph.</summary>
    public static float CountInset(bool stacked, float chevronLane, float moreLane, float gap)
        => RowPadX + (stacked ? 0f : moreLane + gap) + (chevronLane - ChevronGlyph) / 2f;

    /// <summary>The row's plate pads nothing at its sides: the art (from Standard, the kind word) leads on the gutter with the plate flush with it, as
    /// Z-Recents' plate starts at its kind word and Z-Recents-Compact's art sits on the gutter; the trailing cluster ends on the right edge.</summary>
    public const float RowPadX = 0f;

    // ── the row ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The art square (the surface's own floor), the Saved stack's member tile and context tile.</summary>
    public const float CardArt = 48f, SavedTile = 36f, SavedContext = 40f;

    /// <summary>The decode sizes of the context art and of a Saved member's cover.</summary>
    public const int ContextDecodePx = 96, MemberDecodePx = 80;

    /// <summary>The quiet name bar of a row whose target has no identity yet (width, height).</summary>
    public const float NameBar = 140f, NameBarHeight = 10f;

    /// <summary>The time lane's width and the chevron's glyph.</summary>
    public const float TimeLane = 64f, ChevronGlyph = 12f;

    /// <summary>The Saved check, the Saved line's weight, and the Saved stack's steps (the two member covers' x, and the context tile's drop).</summary>
    public const float CheckSize = 12f, SavedStepFirst = 6f, SavedStepSecond = 12f, SavedDrop = 8f;

    /// <summary>The Saved line's weight.</summary>
    public const ushort SavedWeight = 600;

    // ── the drawer ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The drawer's left inset (under the art), its air under the last child, a child's art and its episode floor.</summary>
    public const float DrawerInset = 72f, DrawerPadBottom = 8f, ChildArt = 40f, ChildEpisodeMinHeight = 56f;

    /// <summary>A child's lanes: the number, the duration, the played-at stamp and the actions.</summary>
    public const float ChildNumCol = 36f, DurationCol = 52f, ChildWhenCol = 60f, ChildActionsCol = 40f;

    // ── the overview ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The aside's fade when a tier crossing adds or removes it, in milliseconds.</summary>
    public const float AsideFadeMs = 160f;

    /// <summary>The aside's top (under the band, level with the first day heading), the gap between its blocks, the gap in a month grid, the heat key's swatch.</summary>
    public const float AsideTop = 4f, AsideGap = 12f, GridGap = 4f, SwatchEdge = 12f, SwatchGap = 2f;

    /// <summary>The heat key's levels (the board's four swatches: quiet, light, medium, busy).</summary>
    public static readonly int[] KeyLevels = [0, 1, 3, 5];

    /// <summary>The heat's alpha floor (a level-1 day is this faint; level 5 is the accent itself).</summary>
    public const float HeatFloor = 0.3f;

    /// <summary>Today's ring, and the hairline round a day before the play history.</summary>
    public const float TodayRing = 2f, UnknownRing = 1f;

    /// <summary>A week's days and the heat's levels (0..5).</summary>
    public const int Week = 7, HeatLevels = 6;

    /// <summary>A heated cell's numeral inks: the one that reads further on the level's fill (pure black and white: the widest pair, so the worst
    /// fill between them still clears 4.5 : 1).</summary>
    public static readonly ColorF InkDark = ColorF.FromRgba(0x00, 0x00, 0x00), InkLight = ColorF.FromRgba(0xFF, 0xFF, 0xFF);

    /// <summary>A month card in the zoomed-out calendar: the gap under its title block, and the gap between the name and its line.</summary>
    public const float MonthTitleGap = 12f, MonthLineGap = 2f;

    /// <summary>The weekday initials' band over a card's columns, and a card's cell aspect (square).</summary>
    public const float WeekdayBand = 18f, CellAspect = 1f;

    /// <summary>The zoomed-out aside's summary slots, fixed so moving from month to month moves nothing: a line, the month's name, the figure
    /// (the plays in the display voice; Small's smaller voice), and the air before the busiest day.</summary>
    public const float SummaryLine = 20f, SummaryMonth = 32f, SummaryFigure = 56f, SummaryFigureSmall = 36f, SummaryBreak = 8f;

    /// <summary>The zoomed-out band: the readout's basis before the key and the word wrap under it, and its gap above the cards.</summary>
    public const float ReadoutBasis = 260f, CalendarBandGap = 24f;

    /// <summary>A card's name line (its estimate: the 26/32 voice; Huge's 40/48 measures) and its line under it (the grid's row seed only).</summary>
    public const float MonthNameH = 32f, MonthLineH = 18f;

    /// <summary>The crossfade when the aside swaps its body (the overview zooming out or in).</summary>
    public const float AsideSwapMs = 180f;
}

/// <summary>What Zune's Recents page lays out in one CONTENT tier.</summary>
public sealed record ZuneRecentsLayout : ITierLayoutRecord
{
    /// <inheritdoc />
    public required WidthTier Tier { get; init; }

    /// <inheritdoc />
    public System.Collections.Immutable.ImmutableArray<TierRegion> Regions { get; init; } = System.Collections.Immutable.ImmutableArray<TierRegion>.Empty;

    /// <summary>The page's gutter (the frame's).</summary>
    public required float Gutter { get; init; }

    /// <summary>The kind word stands in its own lane before the art (64, Huge 80: the art 64 / 80 in, the plate padding nothing); 0 folds it into the
    /// caption (Small, Compact).</summary>
    public required float KindLane { get; init; }

    /// <summary>The row folds the played-at stamp under the caption and the trailing cluster is the chevron's lane alone (Compact).</summary>
    public required bool Stacked { get; init; }

    /// <summary>The chevron lane: 40 at Compact (a target), 32 elsewhere.</summary>
    public required float ChevronLane { get; init; }

    /// <summary>A drawer child's height: 44 at Compact, 36 at Small, 40 elsewhere.</summary>
    public required float ChildRowH { get; init; }

    /// <summary>The drawer's inset under the art.</summary>
    public required float DrawerInset { get; init; }

    /// <summary>The overview beside the list: its width (0: none, the zoom only) and its gap from the list.</summary>
    public required float AsideW { get; init; }

    /// <summary>See <see cref="AsideW"/>.</summary>
    public required float AsideGap { get; init; }

    /// <summary>How many months the aside shows.</summary>
    public required int AsideMonths { get; init; }

    /// <summary>A month grid's cell height in the aside.</summary>
    public required float CellH { get; init; }

    /// <summary>The aside's heading voice.</summary>
    public required ZuneRecentsHead AsideHead { get; init; }

    /// <summary>The day heading's voice.</summary>
    public required ZuneRecentsHead DayHead { get; init; }

    /// <summary>The month grids' gap inside the aside.</summary>
    public required float GridGap { get; init; }

    /// <summary>The zoomed-out calendar's largest square cell (a card's cells are its width / 7, never wider than this: 52 at Compact, a target
    /// with room), the gap between its cells, the gap between its month cards and a card's narrowest column.</summary>
    public required float CalendarCellMax { get; init; }

    /// <inheritdoc cref="CalendarCellMax"/>
    public required float CalendarCellGap { get; init; }

    /// <inheritdoc cref="CalendarCellMax"/>
    public required float CalendarGap { get; init; }

    /// <inheritdoc cref="CalendarCellMax"/>
    public required float MonthMinW { get; init; }

    /// <summary>A month card's name voice.</summary>
    public required ZuneRecentsHead MonthHead { get; init; }

    /// <summary>A month card's widest: seven cells at their cap and the six gaps between them.</summary>
    public float MonthMaxW => 7f * CalendarCellMax + 6f * CalendarCellGap;

    /// <summary>The aside docks beside the list.</summary>
    public bool HasAside => AsideW > 0f;
}

/// <summary>Zune's Recents tier records (content tier; ZT7 tunes Compact, Small and Huge against their boards).</summary>
public static class ZuneRecentsTiers
{
    private static ZuneRecentsLayout Make(WidthTier tier, float kindLane, bool stacked, float chevron, float child, float drawer, float asideW, float asideGap,
        int months, float cellH, ZuneRecentsHead asideHead, ZuneRecentsHead dayHead, float gridGap, float calCellMax, float calCellGap, float calGap,
        float monthMinW, ZuneRecentsHead monthHead) => new()
    {
        Tier = tier, Gutter = ZuneTiers.Frame(tier).Gutter, KindLane = kindLane, Stacked = stacked, ChevronLane = chevron, ChildRowH = child, DrawerInset = drawer,
        AsideW = asideW, AsideGap = asideGap, AsideMonths = months, CellH = cellH, AsideHead = asideHead, DayHead = dayHead, GridGap = gridGap,
        CalendarCellMax = calCellMax, CalendarCellGap = calCellGap, CalendarGap = calGap, MonthMinW = monthMinW, MonthHead = monthHead,
    };

    private static readonly ZuneRecentsLayout[] s_records =
    [
        // Compact (Z-Recents-Compact): the kind folds into the caption stack, a 40 chevron, 44 drawer rows, no aside (the overview word zooms).
        Make(WidthTier.Compact, kindLane: 0f, stacked: true, chevron: 40f, child: 44f, drawer: 56f, asideW: 0f, asideGap: 0f, months: 0, cellH: 0f,
            ZuneRecentsHead.Small, ZuneRecentsHead.Small, gridGap: 4f, calCellMax: 52f, calCellGap: 4f, calGap: 32f, monthMinW: 280f, ZuneRecentsHead.Standard),
        // Small (Z-Recents-Small): the kind in the caption, the time and a 28 chevron, 36 drawer rows, a 220 overview 28 from the list.
        Make(WidthTier.Small, kindLane: 0f, stacked: false, chevron: 32f, child: 36f, drawer: 60f, asideW: 220f, asideGap: 28f, months: 1, cellH: 24f,
            ZuneRecentsHead.Small, ZuneRecentsHead.Small, gridGap: 3f, calCellMax: 44f, calCellGap: 4f, calGap: 32f, monthMinW: 280f, ZuneRecentsHead.Standard),
        // Standard (Z-Recents): the tuned page, a 300 overview 48 from the list.
        Make(WidthTier.Standard, kindLane: 64f, stacked: false, chevron: 32f, child: 40f, drawer: 72f, asideW: 300f, asideGap: 48f, months: 2, cellH: 28f,
            ZuneRecentsHead.Standard, ZuneRecentsHead.Small, gridGap: 4f, calCellMax: 44f, calCellGap: 4f, calGap: 40f, monthMinW: 290f, ZuneRecentsHead.Standard),
        // Huge (Z-Recents-Huge): an 80 kind lane, 44 drawer rows, a 420 overview 56 from the list, 48 cells.
        Make(WidthTier.Huge, kindLane: 80f, stacked: false, chevron: 32f, child: 44f, drawer: 136f, asideW: 420f, asideGap: 56f, months: 2, cellH: 48f,
            ZuneRecentsHead.Large, ZuneRecentsHead.Standard, gridGap: 5f, calCellMax: 56f, calCellGap: 6f, calGap: 48f, monthMinW: 340f, ZuneRecentsHead.Large),
    ];

    /// <summary>The record of content tier <paramref name="content"/> (Huge 4K reads Huge's: pages cap at 2400, decision 2).</summary>
    public static ZuneRecentsLayout For(WidthTier content) => s_records[Math.Clamp((int)content, 0, s_records.Length - 1)];

    /// <summary>The record for <paramref name="facts"/>; Standard's where no frame resolved the tiers (a view mounted alone).</summary>
    /// <summary>The record for <paramref name="facts"/>: its content tier's, on the FRAME's gutter (the window tier's: the band, the title bar's wordmark and every page share
    /// one left edge, so a docked panel that narrows the content never moves it).</summary>
    public static ZuneRecentsLayout Of(in TierFacts facts)
    {
        var record = OfContent(in facts);
        float gutter = ZuneTiers.GutterOf(in facts);
        return facts.Policy is null || record.Gutter == gutter ? record : record with { Gutter = gutter };
    }

    private static ZuneRecentsLayout OfContent(in TierFacts facts) => For(facts.Policy is null ? WidthTier.Standard : facts.Content);
}
