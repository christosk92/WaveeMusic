// ── Theming/Policies/DetailTierPolicy.cs — what a structure decides about the detail pages per window tier (themes plan 3.2, 3.6; TC5) ──
//
// The detail frame's STATE MACHINE is core (`Detail.FrameHost`, `Track.TableHost`): it resolves the page MODE (the two-column rail arms or the
// vertical hero arm) from the page's own measured width, the table TIER (which lanes a width admits) from the list column's, and the HEIGHT rung (the
// rail title's cap and the description's clamp) from the window's height. WHERE those ladders break and how they hold is the structure's: it declares
// them as named sub-ladders of its `TierPolicy` (`DetailLadders.Mode` / `.Table` / `.Height`), written with the engine's `TierLadder`, so they hold
// like the window tiers and a crossing found after mount commits on the first frame that is not resized and animates (plan 3.3).
//
// WHAT EACH WINDOW TIER LAYS OUT is the structure's too (`DetailTierLayout`, one per band): the table's form (the Compact row, the lanes a band never
// admits, the row height and art floors), whether the insights pane docks beside the list instead of covering it, the rail's resting width where the
// user never dragged it, the hero action row's extra height (the Compact 40 targets) and the rail title's cap and clamp per height rung. A structure that
// declares nothing gets `Default`: the shell as it shipped (no Compact form, a sheet everywhere, the kinds' own rail widths, 40 / 28 and 6 / 3).

using FluentGpu.Foundation;
using Wavee.Theming.Contracts;

namespace Wavee.Theming;

/// <summary>The ids of the detail frame's sub-ladders in a structure's <see cref="TierPolicy.Ladders"/>, and their index maps.</summary>
public static class DetailLadders
{
    /// <summary>The page MODE ladder, measured on the page's own content column. Index 0 is the vertical hero arm, the top index the widest
    /// two-column arm (index = <c>VerticalMode - mode</c>).</summary>
    public const string Mode = "detail.mode";

    /// <summary>The track table's TIER ladder, measured on the list column. Index 0 is the narrowest tier, the top index tier 0 (the widest:
    /// index = <c>TableTiers - 1 - tier</c>).</summary>
    public const string Table = "detail.table";

    /// <summary>The HEIGHT rungs, measured on the window's height: index 0 short (the description's tight clamp), 1 regular, 2 tall (the rail
    /// title's tall cap).</summary>
    public const string Height = "detail.height";

    /// <summary>The page modes (0 the widest two-column arm … 3 the vertical arm).</summary>
    public const int Modes = 4;

    /// <summary>The table tiers (0 the widest … 6 the narrowest).</summary>
    public const int TableTiers = 7;

    /// <summary>The height rungs.</summary>
    public const int HeightRungs = 3;

    /// <summary>The mode of a mode-ladder index (an index past the ladder is the widest arm).</summary>
    public static int ModeOf(int index) => Math.Clamp(Modes - 1 - index, 0, Modes - 1);

    /// <summary>The mode-ladder index of a mode.</summary>
    public static int IndexOfMode(int mode) => Math.Clamp(Modes - 1 - mode, 0, Modes - 1);

    /// <summary>The table tier of a table-ladder index.</summary>
    public static int TierOf(int index) => Math.Clamp(TableTiers - 1 - index, 0, TableTiers - 1);

    /// <summary>The table-ladder index of a table tier.</summary>
    public static int IndexOfTier(int tier) => Math.Clamp(TableTiers - 1 - tier, 0, TableTiers - 1);

    /// <summary>The structure's ladder <paramref name="id"/>, or one that always answers its top index (the widest arm, tier 0, the tall
    /// rung: the shell before tiers) where the structure declares none.</summary>
    public static TierLadder Of(TierPolicy? policy, string id)
    {
        if (policy is not null && policy.TryGetLadder(id, out var ladder)) return ladder;
        return id switch { Mode => s_topMode, Table => s_topTable, _ => s_topHeight };
    }

    static readonly TierLadder s_topMode = AlwaysTop(Modes - 1);
    static readonly TierLadder s_topTable = AlwaysTop(TableTiers - 1);
    static readonly TierLadder s_topHeight = AlwaysTop(HeightRungs - 1);

    /// <summary>A ladder whose every edge lies below zero, so every usable value is at its top index.</summary>
    static TierLadder AlwaysTop(int edges)
    {
        var e = new TierEdge[edges];
        for (int i = 0; i < edges; i++) e[i] = new TierEdge(-(edges - i));
        return new TierLadder(e);
    }
}

/// <summary>What the track table lays out in one window tier, on top of what its width ladder admits.</summary>
/// <param name="CompactRows">The Compact row form: no column header (its hairline stays), the heart in the trailing lane, no versions chevron lane,
/// the duration folded into a Modern row's subline.</param>
/// <param name="AlbumColumn">The Album lane may show (false: never at this tier, whatever the width).</param>
/// <param name="PlaysColumn">The Plays lane may show.</param>
/// <param name="DateColumn">The Date added lane may show on a list that is not quiet (a quiet list, Liked Songs, keeps its date wherever the width does).</param>
/// <param name="ModernRow">The Modern row height floor (0: the density's), exact in the Compact form.</param>
/// <param name="ClassicRow">The Classic row height floor (0: the density's), exact in the Compact form.</param>
/// <param name="Art">The row art floor (0: the density's), exact in the Compact form.</param>
/// <param name="ListIndex">A LIST's "#" lane shows (a playlist's or Liked Songs' position). False: a Modern row of a list drops the lane (board C-TrackList
/// compact); an album's track number and the Classic row keep theirs. Appended (contract 1.22).</param>
/// <param name="HoverActions">No heart lane and no "..." lane (leading or trailing): the heart and the "..." stand in the duration lane on row hover and
/// focus, in the time's place (Z-Album, Z-Liked). Ignored by the Compact row form. Appended (contract 1.32).</param>
/// <param name="OneLineTrim">An album's numbered rows (one line, no art lane) stand this far UNDER the density's row (Z-Album: 42 under the 52), never
/// under 0. Appended (contract 1.32).</param>
/// <param name="HeartTrailing">Every list states its like in the TRAILING lane, just before the time (WinUI: Plays / Date | heart | time | "..."), not in a leading lane after the "#"
/// (the Modern row's) and not only on a quiet list (Liked Songs). Ignored by the Compact form, which always trails it. Appended (contract 1.52, P6 W3).</param>
/// <param name="KeepDuration">The Compact row form keeps its duration LANE (WinUI's two-line row at Compact: title over "artist - plays", then the time, the heart and the "..."),
/// where the Modern Compact form folds the time into the subline. Appended (contract 1.52, P6 W3).</param>
/// <param name="DurationWidth">The time lane's width where the structure widens it past the core's 52 (WinUI: 72, 80 at Huge, so a withheld row's "Unavailable" or release date fits); 0 keeps the core's. Appended (contract 1.52, P6 W3).</param>
/// <param name="VersionsLane">The versions chevron's lane may show (false: never at this tier, whatever the width: WinUI's Small band has none). Appended (contract 1.52, P6 W3).</param>
/// <param name="ListVersionsLane">A LIST's rows (a playlist, Liked Songs: anything but an album) may show the versions chevron's lane too (false: an album's rows alone keep it,
/// WinUI's W-Playlist / W-LikedSongs draw none; the drawer stays reachable through the row menu). Appended (P6 playlist-load lane).</param>
/// <param name="HeartWidth">The trailing heart's lane where the structure widens it past the core's 28 (WinUI Compact: 40, the owner's Compact target); 0 keeps the
/// core's. Appended (P6 playlist-load lane).</param>
/// <param name="TuneInHero">A playlist's Tune is the HERO's action at this tier (WinUI, W-Playlist: Play · Shuffle · Invite · Tune · Share), so the list bar leaves
/// it out (false: the list bar keeps it, as it always has). Appended (P6 playlist-load lane).</param>
/// <param name="PageMenu">Where the page's "…" lives at this tier (<see cref="DetailPageMenu"/>): both the hero's page menu and the list bar's "…" (the
/// default), or ONE that carries the other's items (Classic Compact keeps the list bar's "More list options", Zune and WinUI Compact the hero's, as their
/// boards draw them; Zune and WinUI at every size, their boards drawing one "…" throughout). Appended (contract 1.76, audit B8 r2).</param>
/// <param name="ListRowAir">The air a LIST's two-line rows add to the density's row (a playlist, Liked Songs; never an album's one-line rows nor the Classic skin):
/// WinUI's 2 at Small and Standard (W-Playlist, W-PlaylistFollowed, W-LikedSongs: a 48 row 2 under the last, a 50 pitch), so every density keeps its own step;
/// 0 leaves the density's row. Appended (P6 playlist-load lane).</param>
public sealed record DetailTableTier(bool CompactRows, bool AlbumColumn, bool PlaysColumn, bool DateColumn,
    float ModernRow = 0f, float ClassicRow = 0f, float Art = 0f, bool ListIndex = true, bool HoverActions = false, float OneLineTrim = 0f,
    bool HeartTrailing = false, bool KeepDuration = false, bool VersionsLane = true, float DurationWidth = 0f, bool ListVersionsLane = true,
    float HeartWidth = 0f, bool TuneInHero = false, float ListRowAir = 0f, DetailPageMenu PageMenu = DetailPageMenu.Both)
{
    /// <summary>Every lane the width admits, the density's rows.</summary>
    public static DetailTableTier Standard { get; } = new(CompactRows: false, AlbumColumn: true, PlaysColumn: true, DateColumn: true);

    /// <summary>The row height of the skin (<paramref name="classic"/>) given the density's <paramref name="density"/>.</summary>
    public float RowFor(bool classic, float density)
    {
        float floor = classic ? ClassicRow : ModernRow;
        return floor <= 0f ? density : CompactRows ? floor : MathF.Max(floor, density);
    }

    /// <summary>The art edge given the density's <paramref name="density"/>.</summary>
    public float ArtFor(float density) => Art <= 0f ? density : CompactRows ? Art : MathF.Max(Art, density);
}

/// <summary>What the detail pages lay out in one window tier.</summary>
/// <param name="Table">The track table's form and lane caps.</param>
/// <param name="InsightsDocked">The insights pane docks beside the list (a column of its own) instead of covering it as a sheet.</param>
/// <param name="RailRest">The rail's resting width in the widest arm where the user never dragged it (0: the kind's own).</param>
/// <param name="HeroActionExtra">How much taller than the nominal 36 the vertical hero's action row is (the Compact 40 targets: 8).</param>
/// <param name="AsideDocked">A two-column page with an aside (<c>Detail.FrameSlots.Aside</c>, or facts to show) docks it as a right column: the album's release
/// facts, artist, fans and "More by", a playlist's recommendations and insights, which then leave the rail, the band under the rows and the list's tail
/// (<c>Detail.AsideDocked</c>). Appended (contract 1.21).</param>
/// <param name="InsightsRestOpen">The insights pane rests OPEN where it is a column of the page (docked, or in the aside) until the user moves it; never
/// over the list as a sheet (tuned Classic I1: a sheet never opens by itself). Appended (contract 1.21).</param>
/// <param name="PageInsetX">The hero arm's page inset, left and right, for the LIST under the hero (the track table's chrome, rows, trailing band): the structure's page
/// gutter, applied as padding on the outer scroller's content so the scroller itself (and its scroll bar) keeps the card's edge. The hero is the structure's own view and
/// insets itself. 0 keeps the shell as it shipped (the table's own gutter). Appended (contract 1.53, P6 W6a).</param>
/// <param name="BandHeight">The pinned context band's height the hero collapses into (the table's chrome sticks under it and its rows clip at it); 0 keeps the shell's 56
/// (<see cref="Detail.VerticalLayout.CompactIdentityHeight"/>). Appended (contract 1.53, P6 W6a).</param>
/// <param name="AsideInHero">The HERO arm docks the aside too (a right column beside the hero and the list, WinUI Huge: W-Album-Huge's 420 About / Artists / More by), where the
/// two-column arm does under <see cref="AsideDocked"/>; the page's aside body then leaves the band under the rows. Appended (contract 1.53, P6 W6a).</param>
/// <param name="FansInBand">While the aside is docked the album's "Fans also like" stays in the band UNDER THE LIST (W-Album-Huge) instead of moving into the aside with the rest. Appended (contract 1.53).</param>
/// <param name="ReleaseInRail">While the aside is docked the album's release facts stay in the identity column (Z-Album) instead of opening the aside with the rest, so
/// the aside does not wait for them. Appended.</param>
public sealed record DetailTierLayout(DetailTableTier Table, bool InsightsDocked, float RailRest, float HeroActionExtra,
    bool AsideDocked = false, bool InsightsRestOpen = false, float PageInsetX = 0f, float BandHeight = 0f, bool AsideInHero = false, bool FansInBand = false,
    bool ReleaseInRail = false)
{
    /// <summary>The band height of this layout: its own, else the shell's 56.</summary>
    public float BandOf => BandHeight > 0f ? BandHeight : Detail.VerticalLayout.CompactIdentityHeight;

    /// <summary>The shell as it shipped: the density's rows, the sheet, the kinds' own rail widths, the nominal action row.</summary>
    public static DetailTierLayout Standard { get; } = new(DetailTableTier.Standard, InsightsDocked: false, RailRest: 0f, HeroActionExtra: 0f);
}

/// <summary>What a structure decides for the detail pages per window tier and per height rung.</summary>
/// <param name="Compact">The Compact band's layout.</param>
/// <param name="Small">The Small band's.</param>
/// <param name="Standard">The Standard band's (the tuned design).</param>
/// <param name="Huge">The Huge band's (and Huge 4K's, where the structure draws none of its own).</param>
/// <param name="RailTitleShort">The rail title's size cap on a short or regular window.</param>
/// <param name="RailTitleTall">The rail title's size cap on a tall window.</param>
/// <param name="DescriptionShort">The rail description's clamp on a short window.</param>
/// <param name="DescriptionRegular">The rail description's clamp otherwise.</param>
public sealed record DetailTierPolicy(DetailTierLayout Compact, DetailTierLayout Small, DetailTierLayout Standard, DetailTierLayout Huge,
    float RailTitleShort, float RailTitleTall, int DescriptionShort, int DescriptionRegular)
{
    /// <summary>The shell as it shipped: one layout at every band, 28 / 40 and 3 / 6.</summary>
    public static DetailTierPolicy Default { get; } = new(DetailTierLayout.Standard, DetailTierLayout.Standard, DetailTierLayout.Standard,
        DetailTierLayout.Standard, RailTitleShort: 28f, RailTitleTall: 40f, DescriptionShort: 3, DescriptionRegular: 6);

    /// <summary>The layout of window tier <paramref name="tier"/> (Huge 4K reads Huge's).</summary>
    public DetailTierLayout For(WidthTier tier) => tier switch
    {
        WidthTier.Compact => Compact,
        WidthTier.Small => Small,
        WidthTier.Standard => Standard,
        _ => Huge,
    };

    /// <summary>The Huge band's wide twin (Classic's Huge 4K: C-Album-Huge4K), used from <see cref="HugeWideRung"/> on; null: Huge's at every Huge width.
    /// Appended (contract 1.21).</summary>
    public DetailTierLayout? HugeWide { get; init; }

    /// <summary>The window-width rung of the structure's <see cref="TierPolicy.Rungs"/> from which a Huge window reads <see cref="HugeWide"/>. Appended (contract 1.21).</summary>
    public string? HugeWideRung { get; init; }

    /// <summary>The most the structure's display title HANGS left of the page column at any tier (Zune's panorama, set left of the column by the light
    /// face's side bearing so its stems stand on the margin: Z-Album). The hero arm's clipping containers, which sit on that column (the list's drop
    /// surface, the album's scroller), reach this far further out and inset their contents by as much, so the hang is drawn and nothing else moves.
    /// One number for every tier: those containers fix it at mount, and a crossing must never leave a wider hang than the room. 0: no hang, the
    /// containers are the column. Appended (contract 1.83, audit FU2d).</summary>
    public float LeadBleed { get; init; }

    /// <summary>Is the facts' window a Huge one past <see cref="HugeWideRung"/>?</summary>
    public bool IsHugeWide(in TierFacts facts)
        => HugeWide is not null && HugeWideRung is { } rung && facts.Policy is { } policy && facts.Window >= WidthTier.Huge
           && policy.IndexOfRung(rung) >= 0 && facts.Rung(rung);

    /// <summary>A page laid out in a Compact CONTENT column reads <see cref="Compact"/> whatever the window (a docked pane beside it in a wider window:
    /// WinUI's dock and yield leaves it 300-640), instead of the window tier's lanes squeezed into it. False (the default): the window tier's layout at
    /// every content width, as before. Appended.</summary>
    public bool CompactColumn { get; init; }

    /// <summary>The layout of the facts' window tier (the wide Huge twin past its rung); Standard's where no frame resolved the tiers (a view mounted alone).
    /// Under <see cref="CompactColumn"/>, a Compact content column reads <see cref="Compact"/>.</summary>
    public DetailTierLayout For(in TierFacts facts)
    {
        if (facts.Policy is null) return Standard;
        if (CompactColumn && facts.Content == WidthTier.Compact) return Compact;
        return IsHugeWide(in facts) ? HugeWide! : For(facts.Window);
    }

    /// <summary>The rail title's cap at height rung <paramref name="rung"/> (<see cref="DetailLadders.Height"/>).</summary>
    public float RailTitleFor(int rung) => rung >= DetailLadders.HeightRungs - 1 ? RailTitleTall : RailTitleShort;

    /// <summary>The rail description's clamp at height rung <paramref name="rung"/>.</summary>
    public int DescriptionFor(int rung) => rung <= 0 ? DescriptionShort : DescriptionRegular;
}

/// <summary>Where a detail page's "…" lives at a tier (<see cref="DetailTableTier.PageMenu"/>). Appended (contract 1.76, audit B8 r2).</summary>
public enum DetailPageMenu : byte
{
    /// <summary>Two: the hero's page menu (share, go to artist, …) and the list bar's "…" (the list options: row size, select, sort when folded, …).</summary>
    Both,
    /// <summary>One, the list bar's: the hero draws no "…" and the bar's menu carries the page menu's items after its own.</summary>
    ListBar,
    /// <summary>One, the hero's: the list bar draws no "…" and the hero's menu carries the list options after the page's own items.</summary>
    Hero,
}
