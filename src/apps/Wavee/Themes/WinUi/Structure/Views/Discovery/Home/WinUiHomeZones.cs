// ── Themes/WinUi/Structure/Views/Discovery/Home/WinUiHomeZones.cs — WinUI's Home zone column, chapters and bodies (themes plan 6.2; P6 W5) ───
//
// Boards W-Home, W-Home2, W-Home-Compact / -Small / -Huge / -Huge4K. Nothing here is a card template or a hover recipe of its own: every zone body is composed
// from exactly the pieces the app's native pages compose — `PagedShelf` + `HomeCards.ShelfCell` + `HomeCardNav`, `Controls.Surface` rows (`Shape.Row*`) in a
// `GridEl`, stock `SettingsCard`, `Ui.Card`, `Controls.Vacancy`. The data pipeline (`Zone`, `ZoneCluster`, `RecentsCells`, `ReleaseListRules`, `ShelfLead`,
// `EpisodeCaption`) is core; every COUNT AND SIZE below is the content tier's `WinUiHomeLayout` (`Rules\Tiers.Discovery.cs`): the shelf's card band and column
// cap, the grids' column bands, the zone gap, and the two pairs Huge draws (the daylist 2 : 1 with the release list; Because you like 1 : 1 with Continue
// listening).
//
// ── THE CHAPTER SHAPE (one per zone) ──────────────────────────────────────────────────────────────────────────────────
//
//   BoxEl { Key = "zone:" + key, ScrollScope = key, Layout = Reflow }      — the SAME node at every tier: a width change FLIPs it (250 ms)
//   └─ BoxEl { Animate = Design.Entrance.Row(i) }                           — the entrance (its stagger) on the inner box
//      ├─ HEADER  [ title 20/28 over the subtitle 12/16 (Compact: the title alone) · tools: "See all" · divider · ‹ pips › ]
//      └─ BODY    HeaderGap (12; 8 below Standard) under it
//
// The headers are NOT sticky (W-Home2 pins the facet row alone); the page's pinned band cuts the content under it.
//
// ── THE SHELF PAGER LIVES IN THE HEADER (the engine's E4 external-controller shape) ───────────────────────────────────
//
// A cover shelf's chevrons and pips sit in the header's tools slot: the shelf is built `pager: ShelfPager.None, controller: c` and the header's tools are a
// `ShelfTools` leaf reading the same `ShelfController`'s four published signals. The controller must be reference-stable for the shelf's lifetime (PagedShelf
// freezes it at mount), so a shelf zone renders through the tiny `ShelfChapter` component that OWNS its controller; every other zone is a plain static tree.
//
// ── THE BODIES (the `Home.Zone.<Kind>` keys) ─────────────────────────────────────────────────────────────────────────────
//   Daylist                                   the daylist card host (Home.Daylist)                                         no header
//   RecentGrid                                the Jump back in host (Home.Zone.RecentGrid): tiles of 64 (48 art), the history tile   tools: Listening history
//   CoverShelf/MixedCovers/RadioShelf/ShowGrid  PagedShelf of HomeCards.ShelfCell (+ 2-span lead cell)                       tools: See all · ‹ pips ›
//   WideTiles/VideoTiles                      PagedShelf of 16:9 HomeCards.ShelfCell                                         tools: See all · ‹ pips ›
//   ReleaseList                               GridEl of Surface(Row) 56 high, the "New" chip and the when at the end         tools: See all
//   SpineShelf                                the Spine Shelf (WinUiHomeShelf over Home/SpineShelf): one open card + spines   tools: ‹ › (pages)
//   PodcastGroups                             GridEl of Ui.Card(avatar + name, then three Surface(Row(40)))
//   BrowseTiles                               GridEl of SettingsCard tiles + the Charts sub-block (Home.Charts)
//   LeadGrid/CompactGrid/ArtistCircles/
//   CappedShelf                               the Home rhythm templates (WinUiHomeZones.Rhythm.cs)                           tools: See all N
//   ReleaseSpotlight                          the Release Spotlight (WinUiHomeSpotlight over Home/ReleaseSpotlight): one release card, pages ‹ pips ›
//   EpisodeLead/EpisodeRows                   GridEl of Surface(Episode.RowData, EpisodeRow)
//   ContinueEpisodes                          GridEl of the same row + the resume rung (CardData.Below)
//   EmptyFacet                                Controls.Vacancy(Empty, ... -> Browse)                                         no header
//
// THE SKELETON. The deriver cannot run a component's Render — a bare `ComponentEl` derives to ONE bar — so every slot and host the column places carries a
// `SkeletonProxy` that is the SAME static builder its template runs (`BodyTree`, `WinUiHomeRecents.Skeleton`, `WinUiHomeDaylist.Skeleton`, the charts tree over
// its fallback model): the cold load shimmers as the header + the real cards.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Scene;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Theming;
using Wavee.HomeUi;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's Home zone column.</summary>
internal static partial class WinUiHomeZones
{
    /// <summary>The registered template of every `Home.Zone.{Kind}` key whose body needs nothing but its zone.</summary>
    public static Element BodyTemplate(HomeZoneProps props, in ViewContext ctx)
        => BodyTree(props.Zone, props.Overlay, props.Controller, WinUiHomeTiers.Of(ctx.Tier()), ctx.Hooks);

    // ══ 1. THE COLUMN ═══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Every zone of <paramref name="m"/> as a chapter (`Design.Entrance.Row(i)` per zone), then the "Customize Home" link on the All facet
    /// (<paramref name="facet"/> empty). At Huge the daylist shares a row with the release list (2 : 1, W-Home-Huge) and "Because you like" with "Continue
    /// listening" (1 : 1): each pair stands at its first member's place and the second leaves its own.</summary>
    public static Element Column(ScreenModel m, string facet, IOverlayService? overlay, WinUiHomeLayout layout)
    {
        var zones = m.Zones;
        bool all = facet.Length == 0;
        var kids = new List<Element>(zones.Count + 1);

        int release = layout.DaylistBeside ? IndexOf(zones, ZoneKind.ReleaseList) : -1;
        int cluster = layout.ClustersBeside ? IndexOfCluster(zones) : -1;
        int cont = layout.ClustersBeside ? IndexOf(zones, ZoneKind.ContinueEpisodes) : -1;
        bool pairClusters = cluster >= 0 && cont >= 0;
        bool pairHero = release >= 0 && IndexOf(zones, ZoneKind.Daylist) >= 0;

        for (int i = 0; i < zones.Count; i++)
        {
            var zone = zones[i];
            if (pairHero && zone.Kind == ZoneKind.Daylist)
            {
                kids.Add(Beside(zone, zones[release], i, overlay, layout, share: WinUiHomeTiers.HeroShare, otherShare: 1f));
                continue;
            }
            if (pairHero && i == release) continue;
            if (pairClusters && i == Math.Min(cluster, cont))
            {
                kids.Add(Beside(zones[cluster], zones[cont], i, overlay, layout, share: 1f, otherShare: 1f));
                continue;
            }
            if (pairClusters && (i == cluster || i == cont)) continue;
            kids.Add(Chapter(zone, i, overlay, layout));
        }
        // The Customize link moves like a chapter (a FLIP into its new place: the chapters above it lay out their new heights at once and reveal them),
        // its entrance on the inner box.
        // Only while this build offers a way to change Home (HomeCustomize, owner 2026-11-18: off for the release); the air above it goes with it.
        if (all && HomeVerbs.CanCustomize)
            kids.Add(new BoxEl
            {
                Key = "customize", Direction = 1, MinWidth = 0f, Layout = WinUiDiscoveryMotion.Reflow,
                Children =
                [
                    new BoxEl
                    {
                        Direction = 0, MinWidth = 0f, Animate = Design.Entrance.Row(zones.Count),
                        Children = [HyperlinkButton.Create(Loc.Get(Strings.Home.Customizer.Title), HomeVerbs.OpenCustomize)],
                    },
                ],
            });
        // The air between chapters is a spacer whose height eases through real layout (the tier's ZoneGap changes at every window edge): a Gap
        // stepped every chapter at once (each slid back over its FLIP) and the Customize link under them, which has no FLIP, jumped the sum.
        // Each spacer is keyed by the chapter it precedes, so a Huge pairing that drops a chapter drops its spacer with it.
        var spaced = new List<Element>(kids.Count * 2);
        for (int i = 0; i < kids.Count; i++)
        {
            if (i > 0) spaced.Add(WinUiDiscoveryMotion.AirV("zone-air:" + kids[i].Key, layout.ZoneGap));
            spaced.Add(kids[i]);
        }
        return new BoxEl
        {
            Direction = 1, MinWidth = 0f, AlignItems = FlexAlign.Stretch, EntranceGroup = true,   // a page entrance staggers the chapters (WinUiPageMotion)
            Children = spaced.ToArray(),
        };
    }

    static int IndexOf(IReadOnlyList<Zone> zones, ZoneKind kind)
    {
        for (int i = 0; i < zones.Count; i++) if (zones[i].Kind == kind) return i;
        return -1;
    }

    static int IndexOfCluster(IReadOnlyList<Zone> zones)
    {
        for (int i = 0; i < zones.Count; i++) if (zones[i].Kind is ZoneKind.PodcastGroups) return i;
        return -1;
    }

    /// <summary>Two chapters as ONE row (a Huge pair): the first takes <paramref name="share"/> parts, the second <paramref name="otherShare"/>, 24 apart.</summary>
    static Element Beside(Zone a, Zone b, int index, IOverlayService? overlay, WinUiHomeLayout layout, float share, float otherShare) => new BoxEl
    {
        Key = "zone:" + a.Key + "+" + b.Key, Direction = 0, Gap = WinUiHomeTiers.HeroGap, MinWidth = 0f, AlignItems = FlexAlign.Start,
        Layout = WinUiDiscoveryMotion.Reflow, EntranceGroup = true,
        Children =
        [
            Chapter(a, index, overlay, layout) with { Grow = share, Shrink = 1f, Basis = 0f },
            Chapter(b, index + 1, overlay, layout) with { Grow = otherShare, Shrink = 1f, Basis = 0f },
        ],
    };

    /// <summary>One zone's chapter box: the keyed scope carrying the entrance. A shelf zone mounts <see cref="WinUiHomeShelfChapter"/> (it owns the pager
    /// controller); everything else is a plain tree. The skeleton deriver cannot run a component's Render, so the shelf chapter hands it a
    /// <see cref="ComponentEl.SkeletonProxy"/>: the SAME static <c>Chapter(zone, overlay, controller)</c> its Render calls, with no controller.</summary>
    static BoxEl Chapter(Zone zone, int index, IOverlayService? overlay, WinUiHomeLayout layout)
    {
        Element content = IsShelf(zone.Kind)
            ? Embed.Comp(new ShelfChapterProps(zone, overlay, layout), static () => new WinUiHomeShelfChapter())
                with { SkeletonProxy = () => Chapter(zone, overlay, controller: null, layout) }
            : Chapter(zone, overlay, controller: null, layout);
        return new BoxEl
        {
            Key = "zone:" + zone.Key, Direction = 1, MinWidth = 0f, AlignItems = FlexAlign.Stretch,
            ScrollScope = zone.Key,
            // A page entrance enters the inner box, the one the mount entrance moves (the FLIP box stays a frame).
            EntranceGroup = true,
            // A width change moves and resizes the SAME zone: it FLIPs into its new box. The entrance (its stagger) rides the inner box.
            Layout = WinUiDiscoveryMotion.Reflow,
            Children =
            [
                new BoxEl
                {
                    Direction = 1, MinWidth = 0f, AlignItems = FlexAlign.Stretch, Animate = Design.Entrance.Row(index),
                    Children = [content],
                },
            ],
        };
    }

    /// <summary>A zone's chapter content alone (the header and the body; a shelf through its pager-owning component), with no FLIP or entrance box of
    /// its own: the pinned board's full-row section tile, whose packed wrapper is the box that moves.</summary>
    /// <para><paramref name="headerTail"/> ends the header row after its tools (the board's tile menu button): the body keeps the chapter's full
    /// width, so it lays out exactly as the page's chapter does.</para>
    internal static Element ChapterContent(Zone zone, IOverlayService? overlay, WinUiHomeLayout layout, Element? headerTail = null)
        => IsShelf(zone.Kind)
            ? Embed.Comp(new ShelfChapterProps(zone, overlay, layout) { Tail = headerTail }, static () => new WinUiHomeShelfChapter())
                with { SkeletonProxy = () => Chapter(zone, overlay, controller: null, layout, headerTail) }
            : Chapter(zone, overlay, controller: null, layout, headerTail);

    /// <summary>Whether a zone's chapter has a header row (the board's tile menu button then rides it).</summary>
    internal static bool HasHeader(ZoneKind kind) => kind is not (ZoneKind.Daylist or ZoneKind.EmptyFacet);

    static bool IsShelf(ZoneKind kind) => kind is ZoneKind.CoverShelf or ZoneKind.MixedCovers or ZoneKind.RadioShelf
        or ZoneKind.ShowGrid or ZoneKind.WideTiles or ZoneKind.VideoTiles or ZoneKind.BookShelf or ZoneKind.SpineShelf or ZoneKind.PodcastGroups
        or ZoneKind.ReleaseSpotlight;

    /// <summary>A body that pages its tall items (the Spine Shelf's pages, the podcast groups): its header carries the previous and next buttons at every tier.</summary>
    static bool IsPagedGrid(ZoneKind kind) => kind is ZoneKind.SpineShelf or ZoneKind.PodcastGroups or ZoneKind.ReleaseSpotlight;

    /// <summary>Header + body, or the bare body for a headerless zone.</summary>
    internal static Element Chapter(Zone zone, IOverlayService? overlay, ShelfController? controller, WinUiHomeLayout layout, Element? headerTail = null)
    {
        Element body = Body(zone, overlay, controller, layout);
        Element? header = Header(zone, controller is not null && (IsPagedGrid(zone.Kind) || ShelfBandOf(zone.Kind, layout).Pager) ? controller : null, layout, headerTail);
        if (header is null) return body;
        return new BoxEl
        {
            Direction = 1, MinWidth = 0f, AlignItems = FlexAlign.Stretch, Gap = layout.HeaderGap,
            Children = [header.Value, body],
        };
    }

    /// <summary>The chapter header: the zone's title (20/28 display) over its subtitle (12/16 secondary; none at Compact) and the tools at the end ("See all" /
    /// "Listening history", then the shelf pager). Null for the headerless kinds (Daylist, EmptyFacet).</summary>
    static Element? Header(Zone zone, ShelfController? controller, WinUiHomeLayout layout, Element? tail = null)
    {
        bool sub = layout.HeaderSubtitles;
        switch (zone.Kind)
        {
            case ZoneKind.Daylist or ZoneKind.EmptyFacet:
                return null;
            case ZoneKind.RecentGrid:
                return ModuleHeader(
                    zone.Title ?? Loc.Get(Strings.Sidebar.Section.RecentlyPlayed),
                    sub ? zone.Subtitle ?? Loc.Get(Strings.Home.RecentsSub) : null,
                    HyperlinkButton.Create(Loc.Get(Strings.Home.ListeningHistory), HomeVerbs.OpenRecents), layout, tail);
            case ZoneKind.ReleaseList:
                return ModuleHeader(zone.Title ?? Loc.Get(Strings.Home.Zone.FromArtistsYouFollow),
                                    sub ? zone.Subtitle ?? Loc.Get(Strings.Home.ReleasedThisWeek) : null,
                                    ShelfHeaderTools(HomeVerbs.SeeAll(zone), null, HomeVerbs.SeeAllLabel(zone)), layout, tail);
            default:
                // The spotlight's pages are releases: its pager shows their dots (the concept's) where the header has the room (not at Compact, where
                // they took the title's words), a paged grid's only the chevrons.
                var tools = ShelfHeaderTools(HomeVerbs.SeeAll(zone), controller, HomeVerbs.SeeAllLabel(zone),
                                             pips: !IsPagedGrid(zone.Kind) || zone.Kind == ZoneKind.ReleaseSpotlight && layout.Tier != WidthTier.Compact,
                                             divider: layout.Tier != WidthTier.Compact);
                return zone.Header is { } entity
                    ? EntityHeader(entity, tools, layout, tail)
                    : ModuleHeader(zone.Title ?? "", sub ? zone.Subtitle : null, tools, layout, tail);
        }
    }

    /// <summary>A chapter header (W-Home): the title's line over the subtitle's, the tools at the end. A non-drillable label: no chevron, no click.</summary>
    internal static Element ModuleHeader(string title, string? subtitle, Element? tools, WinUiHomeLayout layout, Element? tail = null)
    {
        var kids = new List<Element>(2)
        {
            R.Type.ModuleHeader(title) with { MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f },
        };
        if (subtitle is { Length: > 0 })
            kids.Add(Ui.Caption(subtitle).Secondary() with { MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f });
        return new BoxEl
        {
            Direction = 0, Gap = WinUiHomeRules.HeaderGap, AlignItems = FlexAlign.Center, MinWidth = 0f, MinHeight = layout.HeaderToolsH,
            Children =
            [
                new BoxEl { Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, Children = kids.ToArray() },
                tools ?? new BoxEl(),
                tail ?? new BoxEl(),
            ],
        };
    }

    /// <summary>A shelf header's tools: the "See all" link (when the zone has a backing section), then — while the shelf pages — a 16-px vertical divider and the
    /// pager (‹ pips ›). Null when the header has neither. Compact (<paramref name="divider"/> false) leaves the hairline out: beside "See all", the
    /// chevrons and the board's menu it took the title's last letters ("Because you li…" at 400).</summary>
    static Element? ShelfHeaderTools(Action? seeAll, ShelfController? controller, string label, bool pips = true, bool divider = true)
    {
        Element? link = seeAll is null ? null : HyperlinkButton.Create(label, seeAll) with { Shrink = 0f };
        bool leadingDivider = link is not null && divider;
        Element? pager = controller is null ? null
            : Embed.Comp(() => new WinUiHomeShelfTools(new ShelfPagerSource(controller), leadingDivider, pips)) with { Key = leadingDivider ? "tools+link" : "tools" };
        if (link is null) return pager;
        if (pager is null) return link;
        return new BoxEl
        {
            Direction = 0, Gap = Spacing.S, AlignItems = FlexAlign.Center, Shrink = 0f, Children = [link.Value, pager.Value],
        };
    }

    // ══ 2. THE BODIES ═══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>A zone's body alone (no header). <paramref name="controller"/> is the shelf pager's external controller when the header owns the pips/chevrons;
    /// null lets a shelf keep its own built-in pager. The daylist and the Recents grid mount their core hosts (they read core state); every other kind is its
    /// `Home.Zone.{Kind}` slot.</summary>
    static Element Body(Zone zone, IOverlayService? overlay, ShelfController? controller, WinUiHomeLayout layout) => zone.Kind switch
    {
        ZoneKind.Daylist => Embed.Comp(new DaylistProps(zone, overlay), static () => new DaylistCard())
            with { SkeletonProxy = () => WinUiHomeDaylist.Skeleton(layout) },
        // The proxy is the view's own static tree at neutral live facts: a cold load shimmers as the tile grid, not as one default bar.
        ZoneKind.RecentGrid => Embed.Comp(new RecentGridProps(zone), static () => new RecentGrid())
            with { SkeletonProxy = () => WinUiHomeRecents.Skeleton(zone, layout) },
        _ => ZoneSlot(zone, overlay, controller, layout),
    };

    /// <summary>The kind's `Home.Zone.{Kind}` slot over the zone, its proxy the same static tree the template builds.</summary>
    static Element ZoneSlot(Zone zone, IOverlayService? overlay, ShelfController? controller, WinUiHomeLayout layout)
    {
        if (!HomeZoneKeys.TryKeyOf(zone.Kind, out var key)) return new BoxEl();
        Element slot = Slots.View(key, new HomeZoneProps(zone, overlay, controller));
        return slot.Is(out ComponentEl component) ? component with { SkeletonProxy = () => BodyTree(zone, overlay, controller: null, layout) } : slot;
    }

    /// <summary>The picture of every kind that is a pure function of its zone: what the `Home.Zone.{Kind}` template and its skeleton proxy both build.
    /// <paramref name="hooks"/> is the template's (null for a proxy): a row that shows what it showed last render is handed back as the same element
    /// (<see cref="ItemMemo"/>), so a tier re-render re-renders none of its surfaces.</summary>
    internal static Element BodyTree(Zone zone, IOverlayService? overlay, ShelfController? controller, WinUiHomeLayout layout,
                                     RenderContext? hooks = null) => zone.Kind switch
    {
        ZoneKind.VideoTiles when IsOneEpisode(zone) => VideoCard(zone.Items[0], layout),
        ZoneKind.CoverShelf or ZoneKind.MixedCovers or ZoneKind.RadioShelf or ZoneKind.ShowGrid
            or ZoneKind.WideTiles or ZoneKind.VideoTiles => Shelf(zone, overlay, controller, layout),
        ZoneKind.MoodPlates => MoodPlates(zone, layout, hooks),
        ZoneKind.BookShelf => BookShelf(zone, overlay, controller, layout),
        ZoneKind.LeadGrid => LeadGrid(zone, overlay, layout),
        ZoneKind.CompactGrid => CompactGrid(zone, overlay, layout),
        ZoneKind.ArtistCircles => ArtistCircles(zone, overlay, layout),
        ZoneKind.CappedShelf => CappedShelf(zone, overlay, layout),
        ZoneKind.ReleaseList => ReleaseList(zone, layout, hooks),
        ZoneKind.SpineShelf => WinUiHomeShelf.Body(zone, layout, controller),
        ZoneKind.ReleaseSpotlight => WinUiHomeSpotlight.Body(zone, layout, controller),
        ZoneKind.PodcastGroups => ClusterGrid(zone, layout, controller),
        ZoneKind.BrowseTiles => BrowseTiles(zone, layout, hooks),
        ZoneKind.EpisodeLead or ZoneKind.EpisodeRows => EpisodeGrid(zone, layout.Episodes, WinUiHomeRules.CardGap),
        ZoneKind.ContinueEpisodes => EpisodeGrid(zone, layout.Continue, WinUiHomeRules.CardGap),
        ZoneKind.EmptyFacet => EmptyFacet(zone),
        _ => new BoxEl(),
    };

    static IOverlayService? HostOf(IOverlayService? overlay) => Controls.IsNullOverlay(overlay) ? null : overlay;

    // ── 2.1 cover shelves: PagedShelf of the house shelf cell ────────────────────────────────────────────────────────────────

    /// <summary>Three shapes of ONE shelf. A WIDE shelf (WideTiles/VideoTiles) is 16:9 cells — the card's header image (or its cover) through
    /// <c>CardData.CoverAspect</c>, an owner · count meta line, the wide min/max card widths. A COVER shelf whose lead carries a header image gets PagedShelf's
    /// 2-span lead cell: the lead is <c>ShelfLead.LeadAspect</c> wide so its cover is exactly as tall as the squares beside it; the template follows the cell,
    /// so a page too narrow for the span mounts the lead as a plain square (the engine's rule, never ours). Everything else is the square cell, verbatim.</summary>
    static Element Shelf(Zone zone, IOverlayService? overlay, ShelfController? controller, WinUiHomeLayout layout)
    {
        bool wide = zone.Kind is ZoneKind.WideTiles or ZoneKind.VideoTiles;
        var band = ShelfBandOf(zone.Kind, layout);
        var cards = ShelfLead.Merge(zone.Items, zone.Lead);   // lead at index 0, exactly once
        bool leadWide = layout.ShelfLead && !wide && zone.Lead is { } lead && cards.Count > 0 && lead.HeaderImageUrl is { Length: > 0 };
        var items = new HomeCards.ShelfItem[cards.Count];
        for (int i = 0; i < items.Length; i++)
        {
            var c = cards[i];
            string second = HomeCards.PlainText(c.Subtitle);
            // Only an artist is a disc. A radio station's art is Spotify's own square design (its circles are drawn IN the image).
            bool circular = c.Kind == HomeCardKind.Artist;
            items[i] = wide
                ? HomeCards.ShelfItemOf(in c, second, circular: false, wideArt: c.VideoThumbUrl ?? c.HeaderImageUrl ?? c.ImageUrl,
                                        meta: c.IsBlank ? " " : CardMeta.Of(c.OwnerName, c.TrackCount))
                : leadWide && i == 0
                    ? HomeCards.ShelfItemOf(in c, second, circular: false, wideArt: c.HeaderImageUrl, captionLines: 2,
                                            meta: CardMeta.Of(null, c.TrackCount), metaInline: true)
                    : HomeCards.ShelfItemOf(in c, second, circular);
        }
        var host = HostOf(overlay);

        Element Cell(in HomeCards.ShelfItem item, float cellW, float coverAspect)
        {
            var c = item.Card;
            return HomeCards.ShelfCell(in item, cellW, () => HomeCardNav.Open(in c), () => HomeCardNav.Play(in c),
                                       HomeCardNav.DragOf(in c), host, HomeCardNav.MenuOf(in c), coverAspect, flush: true);
        }

        float squareAspect = wide ? R.Space.WideTileAspect : 1f;
        Func<float, float> cardHeight = wide ? s_wideCardHeight : CoverCardHeight(HomeCards.CaptionLinesOf(items));

        return GridFill.Balanced(zone.Key, items.Length + (leadWide ? WinUiHomeRules.LeadSpan - 1 : 0), band.MinCardW, band.MaxCardW, band.MaxColumns, band.FixedCardW, band.Gap,
            band2 => PagedShelf.Create<HomeCards.ShelfItem>(items,
            (item, i, cardW) => Cell(in item, cardW, squareAspect),
            onInvoke: static (item, _) => HomeCardNav.Open(item.Card),   // the slot owns the click: the card's own open, the lead cell's too
            cardWidthBound: true,   // the surface binds the slot's live width: a slide re-lays the cards out, no slot re-renders
            cardHeight: cardHeight,
            // The header owns the pager (the controller) where the tier pages the shelf; a tier that does not shows none.
            pager: controller is null ? (band.Pager ? ShelfPager.Chevrons | ShelfPager.Pips : ShelfPager.None) : ShelfPager.None,
            controller: controller,
            minCardW: band.MinCardW, maxCardW: band2.MaxCardW, maxColumns: band2.MaxColumns, fixedCardW: band.FixedCardW,
            gap: band.Gap, edgeFade: HomeModuleLayout.ShelfEdgeFade, snap: ShelfSnap.Page, offPageDim: HomeModuleLayout.OffPageDim, pageMemoryKey: zone.Key,
            prevGlyph: Icons.ChevronLeft, nextGlyph: Icons.ChevronRight,
            lift: ShelfLift.None,   // the shared card hovers fill-only: no lift halo to reserve clearance for
            keyOf: static (item, i) => item.Card.IsBlank
                ? "home-shelf-blank:" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : "home-shelf-card:" + item.Card.Uri,
            // The lead span is a LIVE prop (it follows whether THIS lead has a header image); the minimum column count is frozen mount configuration.
            leadSpan: leadWide ? WinUiHomeRules.LeadSpan : 1,
            leadCardAt: leadWide
                ? (item, i, leadW) => Cell(in item, leadW, ShelfLead.LeadAspect(leadW, band.Gap, WinUiHomeRules.LeadSpan, Spacing.S))
                : null,
            leadMinColumns: wide ? 0 : WinUiHomeRules.LeadMinColumns)
           // ONE key at every tier: the card band, the column cap, the pager and the card height are live props, so a width change re-fits the SAME shelf
           // (its cards, its page and the header's controller survive) instead of remounting it.
           with { Key = "home-shelf:" + zone.Key });
    }

    /// <summary>The height a zone's chapter lays out at, at a content width: the header (its title and subtitle lines, its tools' floor) and the header
    /// gap over the body, from the SAME numbers the body reserves its height with (a shelf's fitted card, the release rows' grid, the Recents rows, the
    /// daylist card's cover and padding). 0 where the body's height is its content's (the pinned board then measures it): the board packs a full row at
    /// this height, so a chapter that knows its height mounts in its box and nothing re-packs.</summary>
    internal static float ChapterExtent(Zone zone, WinUiHomeLayout layout, float width)
    {
        if (width <= 0f) return 0f;
        float head = 0f;
        bool sub = layout.HeaderSubtitles;
        switch (zone.Kind)
        {
            case ZoneKind.Daylist:
                return WinUiHomeDaylist.Extent(layout);
            case ZoneKind.EmptyFacet:
                return 0f;
            case ZoneKind.RecentGrid or ZoneKind.ReleaseList:
                head = HeadExtent(true, layout) + layout.HeaderGap;   // both fall back to their own subtitle
                break;
            default:
                head = (zone.Header is not null ? EntityHeadExtent(layout) : HeadExtent(sub && zone.Subtitle is { Length: > 0 }, layout)) + layout.HeaderGap;
                break;
        }
        switch (zone.Kind)
        {
            case ZoneKind.RecentGrid:
            {
                int rows = layout.RecentsRows;
                return head + rows * layout.RecentsRowH + (rows - 1) * layout.RecentsGap;
            }
            case ZoneKind.ReleaseList:
            {
                int n = Math.Min(zone.Items.Count, WinUiHomeRules.ReleaseRowsMax);
                if (n == 0) return 0f;
                int rows = GridFill.Rows(n, GridFill.Columns(n, layout.Releases.Columns(width, WinUiHomeRules.ReleaseColGap)));
                return head + rows * WinUiHomeRules.ReleaseRowH + (rows - 1) * WinUiHomeRules.ReleaseRowGap;
            }
            case ZoneKind.VideoTiles when IsOneEpisode(zone):
                return VideoCardExtent(layout) is var v && v > 0f ? head + v : 0f;
            case ZoneKind.MoodPlates:
                return MoodPlatesExtent(zone, layout, width) is var m && m > 0f ? head + m : 0f;
            case ZoneKind.SpineShelf:
            {
                float g = WinUiHomeShelf.Extent(zone, layout);
                if (g <= 0f) return 0f;
                // A paging shelf's header carries its previous and next buttons.
                if (zone.Clusters is { } cs && SpineShelfRules.Pages(cs.Count) > 1)
                    head = MathF.Max(head - layout.HeaderGap, WinUiHomeRules.PagerToolsH) + layout.HeaderGap;
                return head + g;
            }
            case ZoneKind.ReleaseSpotlight:
            {
                float g = WinUiHomeSpotlight.Extent(zone, layout);
                if (g <= 0f) return 0f;
                // A paging spotlight's header carries its previous and next buttons.
                if (ReleaseSpotlightView.Pages(zone)) head = MathF.Max(head - layout.HeaderGap, WinUiHomeRules.PagerToolsH) + layout.HeaderGap;
                return head + g;
            }
            case ZoneKind.LeadGrid or ZoneKind.CompactGrid or ZoneKind.ArtistCircles or ZoneKind.CappedShelf:
                return RhythmExtent(zone, layout, width) is var r && r > 0f ? head + r : 0f;
            case ZoneKind.BookShelf:
            {
                var band = layout.Shelf;
                var (_, cardW) = FillRowVirtualLayout.Fit(width, band.MinCardW, band.MaxCardW, band.Gap, 0, band.FixedCardW, band.MaxColumns);
                if (band.Pager) head = MathF.Max(head - layout.HeaderGap, WinUiHomeRules.PagerToolsH) + layout.HeaderGap;
                return head + s_bookHeight(cardW);
            }
            case ZoneKind.CoverShelf or ZoneKind.MixedCovers or ZoneKind.RadioShelf or ZoneKind.ShowGrid or ZoneKind.WideTiles or ZoneKind.VideoTiles:
            {
                if (layout.ShelfLead) return 0f;   // a 2-span lead changes the row: measured
                bool wide = zone.Kind is ZoneKind.WideTiles or ZoneKind.VideoTiles;
                var band = ShelfBandOf(zone.Kind, layout);
                var (_, cardW) = FillRowVirtualLayout.Fit(width, band.MinCardW, band.MaxCardW, band.Gap, 0, band.FixedCardW, band.MaxColumns);
                float card = wide ? s_wideCardHeight(cardW) : CoverCardHeight(HomeCards.CaptionLinesOf(ShelfItems(zone, wide))).Invoke(cardW);
                // A paging shelf's header carries the pager's chevrons: the header is at least their height.
                if (band.Pager) head = MathF.Max(head - layout.HeaderGap, WinUiHomeRules.PagerToolsH) + layout.HeaderGap;
                return head + card;
            }
            default:
                return 0f;
        }
    }

    /// <summary>A chapter header's height: the title's line over the subtitle's, never under the tools' floor.</summary>
    static float HeadExtent(bool subtitle, WinUiHomeLayout layout)
        => MathF.Max(layout.HeaderToolsH, WinUiHomeRules.TitleLine + (subtitle ? WinUiHomeRules.SubtitleLine : 0f));

    /// <summary>A shelf's items, as <see cref="Shelf"/> builds them (no lead: <see cref="ChapterExtent"/> asks only where the lead is off).</summary>
    static HomeCards.ShelfItem[] ShelfItems(Zone zone, bool wide)
    {
        var cards = ShelfLead.Merge(zone.Items, zone.Lead);
        var items = new HomeCards.ShelfItem[cards.Count];
        for (int i = 0; i < items.Length; i++)
        {
            var c = cards[i];
            string second = HomeCards.PlainText(c.Subtitle);
            items[i] = wide
                ? HomeCards.ShelfItemOf(in c, second, circular: false, wideArt: c.HeaderImageUrl ?? c.ImageUrl, meta: c.IsBlank ? " " : CardMeta.Of(c.OwnerName, c.TrackCount))
                : HomeCards.ShelfItemOf(in c, second, c.Kind == HomeCardKind.Artist);
        }
        return items;
    }

    /// <summary>The shelf band of a zone kind in <paramref name="layout"/>: the wide tiles' or the covers'.</summary>
    internal static WinUiShelfBand ShelfBandOf(ZoneKind kind, WinUiHomeLayout layout)
        => kind is ZoneKind.WideTiles or ZoneKind.VideoTiles ? layout.WideShelf : layout.Shelf;

    // The shelf extents as cached delegates (one per shape, never a per-render closure). Every Home cover is FLUSH (W-Home: the first cover on the section
    // title's line, no 8-px plate inset), so the extents read the flush cover too.
    static readonly Func<float, float> s_wideCardHeight =
        static w => SurfaceGeometry.ShelfHeight(w, R.Space.WideTileAspect, captionLines: 1, metaLine: true, flush: true);
    static readonly Func<float, float> s_coverCardHeight1 = static w => SurfaceGeometry.ShelfHeight(w, 1f, captionLines: 1, metaLine: false, flush: true);
    static readonly Func<float, float> s_coverCardHeight2 = static w => SurfaceGeometry.ShelfHeight(w, 1f, captionLines: 2, metaLine: false, flush: true);

    static readonly Dictionary<int, Func<float, float>> s_coverCardHeightN = new();

    static Func<float, float> CoverCardHeight(int captionLines)
    {
        if (captionLines <= 1) return s_coverCardHeight1;
        if (captionLines == 2) return s_coverCardHeight2;
        if (!s_coverCardHeightN.TryGetValue(captionLines, out var height))
            s_coverCardHeightN[captionLines] = height = w => SurfaceGeometry.ShelfHeight(w, 1f, captionLines, metaLine: false, flush: true);
        return height;
    }

    /// <summary>The shelf pager in the header's tools slot: ‹ pips › — the stock pips between two stock chevrons, every action routed back through the controller.
    /// Reads the controller's four value signals, so only this leaf re-renders on a page change. <paramref name="leadingDivider"/> puts the 16-px vertical
    /// divider between the header's "See all" link and the pager — it comes and goes WITH the pager, so a one-page shelf shows the bare link.</summary>
    internal sealed class WinUiHomeShelfTools(IPager controller, bool leadingDivider, bool pips = true) : Component
    {
        public override Element Render()
        {
            int count = controller.PageCount.Value;
            int page = controller.Page.Value;
            bool canPrev = controller.CanPrev.Value;
            bool canNext = controller.CanNext.Value;
            if (count <= 1) return new BoxEl();
            var kids = new List<Element>(4);
            if (leadingDivider) kids.Add(ToolsDivider());
            // keyed for the inspector and the live driver (`click key=shelf-tools:next`; nth counts the ones on the window)
            kids.Add(IconButton.Create(Icons.ChevronLeft, controller.Prev, isEnabled: canPrev) with { Key = "shelf-tools:prev" });
            if (pips) kids.Add(PipsPager.Controlled(count, page, controller.GoTo));
            kids.Add(IconButton.Create(Icons.ChevronRight, controller.Next, isEnabled: canNext) with { Key = "shelf-tools:next" });
            return new BoxEl
            {
                Direction = 0, Gap = Spacing.S, AlignItems = FlexAlign.Center, Shrink = 0f, Children = kids.ToArray(),
            };
        }
    }

    /// <summary>The 16-px vertical hairline between a header's link and its pager.</summary>
    static Element ToolsDivider()
        => new BoxEl { Width = 1f, Height = WinUiHomeRules.ToolsDividerH, Shrink = 0f, Fill = Tok.StrokeDividerDefault };

    /// <summary>Props for <see cref="WinUiHomeShelfChapter"/>: the zone by value (a re-plan with equal content is a no-op at the embed boundary); the overlay
    /// service by reference.</summary>
    internal sealed record ShelfChapterProps(Zone Zone, IOverlayService? Overlay, WinUiHomeLayout Layout)
    {
        /// <summary>The header row's tail (the pinned board's tile menu button), or null.</summary>
        public Element? Tail { get; init; }

        public bool Equals(ShelfChapterProps? o) => o is not null && Zone.Equals(o.Zone) && ReferenceEquals(Overlay, o.Overlay) && Layout.Equals(o.Layout)
            && Equals(Tail, o.Tail);
        public override int GetHashCode() => Zone.GetHashCode();
    }

    /// <summary>A shelf zone's chapter: owns the ONE <see cref="ShelfController"/> its header's pager and its shelf share (a plain field — reference-stable for
    /// the shelf's lifetime, per PagedShelf's contract). Its embed's skeleton proxy is the same static chapter builder without the controller.</summary>
    internal sealed class WinUiHomeShelfChapter : Component
    {
        readonly ShelfController _controller = new();

        public override Element Render()
        {
            var p = UseProps<ShelfChapterProps>();
            string key = p.Zone.Key;
            UseEffect(() => GridFill.Register(key, _controller));
            return Chapter(p.Zone, p.Overlay, _controller, p.Layout, p.Tail);
        }
    }

    // ── 2.3 release list: "From artists you follow" — rows of 56, two columns (one beside the daylist at Huge) ───────────────────

    static Element ReleaseList(Zone zone, WinUiHomeLayout layout, RenderContext? hooks)
    {
        var items = zone.Items;
        int n = Math.Min(items.Count, WinUiHomeRules.ReleaseRowsMax);
        if (n == 0) return new BoxEl();

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var tz = TimeZoneInfo.Local;
        var culture = System.Globalization.CultureInfo.CurrentCulture;

        var rows = new Element[n];
        for (int i = 0; i < n; i++)
        {
            var c = items[i];
            var key = new ReleaseRowKey(c, c.Uri, c.Title, HomeCards.PlainText(c.Subtitle), c.ImageUrl,
                                        ReleaseListRules.TypeLabel(c), ReleaseListRules.DateLabel(c, nowMs, tz, culture));
            rows[i] = ItemMemo.Of(hooks, key, s_releaseRow);
        }
        var band = layout.Releases;
        return GridFill.Responsive("releases:" + zone.Key, n, w => band.Columns(w, WinUiHomeRules.ReleaseColGap),
            (cols, w) => GridFill.Build(rows, cols, w, WinUiHomeRules.ReleaseColGap, WinUiHomeRules.ReleaseRowGap, WinUiHomeRules.ReleaseRowH),
            FirstWidth(band, WinUiHomeRules.ReleaseColGap));
    }

    /// <summary>Everything a release row shows: the card, its strings and its art (the row's <see cref="ItemMemo"/> key).</summary>
    readonly record struct ReleaseRowKey(HomeCard Card, string Uri, string Title, string Sub, string? Image, string Type, string When);

    static readonly Func<ReleaseRowKey, Element> s_releaseRow = static k => ReleaseRow(in k);

    static Element ReleaseRow(in ReleaseRowKey k)
    {
        var c = k.Card;
        string type = k.Type, when = k.When;
        var trailingKids = new List<Element>(2);
        if (type.Length > 0) trailingKids.Add(Controls.RowChip(type));
        if (when.Length > 0) trailingKids.Add(R.Type.TrackMeta(when) with { Color = Tok.TextTertiary, MaxLines = 1 });
        Element? trailing = trailingKids.Count == 0 ? null : new BoxEl
        {
            Direction = 0, Gap = Spacing.S, AlignItems = FlexAlign.Center, Shrink = 0f, Children = trailingKids.ToArray(),
        };

        string sub = k.Sub;
        var data = new Controls.CardData(k.Uri, k.Title, sub.Length > 0 ? Meta(sub) : null, k.Image,
            () => HomeCardNav.Open(in c), () => HomeCardNav.Play(in c), Drag: HomeCardNav.DragOf(in c))
            { Trailing = trailing, Menu = HomeCardNav.MenuOf(in c) };
        return new BoxEl
        {
            Key = "release:" + k.Uri, Direction = 1, MinWidth = 0f, Layout = WinUiDiscoveryMotion.Shove,
            Children = [Controls.Surface(data, Shape.Row(WinUiHomeRules.ReleaseArt))],
        };
    }

    // ── 2.5 browse tiles: stock SettingsCards in the tile skin, then the Charts sub-block ─────────────────────────────────────────

    static Element BrowseTiles(Zone zone, WinUiHomeLayout layout, RenderContext? hooks)
    {
        var items = zone.Items;
        if (items.Count == 0) return new BoxEl();
        var tiles = new Element[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            var c = items[i];
            tiles[i] = ItemMemo.Of(hooks, new BrowseTileKey(c, c.Uri, c.Title, HomeCards.PlainText(c.Subtitle), c.ImageUrl), s_browseTile);
        }
        return new BoxEl
        {
            Direction = 1, MinWidth = 0f, Gap = Spacing.M, AlignItems = FlexAlign.Stretch,
            Children =
            [
                GridFill.Responsive("browse-tiles:" + zone.Key, tiles.Length, w => layout.Tiles.Columns(w, WinUiHomeRules.CardGap),
                    (cols, w) => GridFill.Build(tiles, cols, w, WinUiHomeRules.CardGap, WinUiHomeRules.CardGap), FirstWidth(layout.Tiles, WinUiHomeRules.CardGap)),
                ChartsBlock(),
            ],
        };
    }

    /// <summary>Everything a browse tile shows (its <see cref="ItemMemo"/> key).</summary>
    readonly record struct BrowseTileKey(HomeCard Card, string Uri, string Title, string Sub, string? Image);

    static readonly Func<BrowseTileKey, Element> s_browseTile = static k =>
    {
        var c = k.Card;
        return SettingsCard.Create(new SettingsCard.Options
        {
            Header = k.Title,
            Description = k.Sub.Length > 0 ? k.Sub : null,
            HeaderIconElement = Controls.Artwork(k.Image, WinUiHomeRules.TileArt, WinUiHomeRules.TileArt, Radii.Control,
                                                 connect: Design.MorphKeys.ForUri(k.Uri)),
            IsClickEnabled = true,
            OnClick = () => HomeCardNav.Open(in c),
            Style = Controls.TileCardStyle, Parts = Controls.TileCardParts,
        }) with { Key = "browse-tile:" + k.Uri, Layout = WinUiDiscoveryMotion.Shove };
    };

    /// <summary>The Browse facet's "Charts" sub-block: the core host owns the section's demand and the derived tile model and mounts `Home.Charts`; its skeleton
    /// proxy is the same static tree over <see cref="ChartTilesModel.Fallback"/>.</summary>
    static Element ChartsBlock()
        => Embed.Comp(static () => new ChartsBlockView()) with { Key = "home:charts", SkeletonProxy = s_chartsProxy };

    static readonly Func<Element> s_chartsProxy = static () => WinUiHomeCharts.Tree(ChartTilesModel.Fallback);

    // ── 2.6 episodes: Shape.EpisodeRow fed by Episode.RowData — the podcast caption, the resume rung, the episode menu ────────────

    static Element EpisodeGrid(Zone zone, WinUiGridBand band, float gap)
    {
        var cards = ShelfLead.Merge(zone.Items, zone.Lead);   // the lead episode is row 1, once
        if (cards.Count == 0) return new BoxEl();
        var clock = Episode.RowClock.Now();                    // one clock per grid: every row agrees on "Today"
        var rows = new Element[cards.Count];
        for (int i = 0; i < rows.Length; i++) rows[i] = EpisodeRow(cards[i], clock);
        // Rows auto-height: two-line titles and a progress rung.
        return GridFill.Responsive("episodes:" + zone.Key, rows.Length, w => band.Columns(w, gap),
            (cols, w) => GridFill.Build(rows, cols, w, gap, Spacing.XS), FirstWidth(band, gap));
    }

    /// <summary>One Home episode row: the card's own facts (its section facts win over the columns — a resume point or an explicit mark the feed stated) through
    /// the episode adapter, so the row has the menu every episode surface has. Click opens the episode, the FAB plays it.</summary>
    static Element EpisodeRow(HomeCard e, Episode.RowClock clock)
    {
        string uri = e.Uri;
        var episode = e.Target.Kind == EntityKind.Episode ? new Episode(e.Target.Slot) : default;
        string show = e.ShowName is { Length: > 0 } s ? s : HomeCards.PlainText(e.Subtitle);
        var facts = new Episode.RowFacts(uri, e.Title, show, e.ImageUrl, e.IsExplicit, e.HasVideo,
                                         e.ReleasedAtMs, e.DurationMs, e.ResumeMs);
        var options = new Episode.RowOptions(OnClick: () => HomeCardNav.Open(in e), OnPlay: () => HomeCardNav.Play(in e), Clock: clock);
        return new BoxEl
        {
            Key = "episode:" + uri, Direction = 1, MinWidth = 0f, Layout = WinUiDiscoveryMotion.Shove,
            Children = [Controls.Surface(Episode.RowData(episode, in facts, in options), Shape.EpisodeRow)],
        };
    }

    // ── 2.7 the empty facet: the app's one vacancy, with the facet's own words ───────────────────────────────────────────────────

    static Element EmptyFacet(Zone zone)
    {
        var (title, body, action) = EmptyFacetCopy.Keys(zone.Key);
        return Controls.Vacancy(Controls.VacancyVoice.Empty,
            title: Loc.Get(title), subtitle: Loc.Get(body), actionLabel: Loc.Get(action),
            onAction: HomeVerbs.EmptyFacetAction(zone.Key));
    }

    // ══ 3. SHARED ═══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>A one-line secondary caption, ellipsised.</summary>
    internal static TextEl Meta(string s)
        => R.Type.TrackMeta(s) with { MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f };
}
