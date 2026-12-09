// ── Themes/Classic/Structure/Views/Pages/ClassicArtistSections.cs — Classic's artist page sections (themes plan 6.1, T10b1) ─────
//
// From `Entities\Artist.Page.cs` §2.3 (the Top-tracks band), §2.6 (the shelves: appears on, music videos, playlists, concerts, merch, gallery, "Fans also like")
// and §2.7 (the biography / profile-facts band): the section BODIES under the hero. The section plan, the pivot's membership, the shelf caps and the
// biography's rules (`ArtistSections`) stay core; what a card opens, plays or puts in its menu is `ArtistVerbs` and the handles' own commands.
//
// A section is an accent-ruled header over its body — never a card (ch 08 §0 #11, Sections.cs:39-42) — except the biography band, the page's one exception.

using System.Globalization;
using FluentGpu;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.Classic;

/// <summary>The page view's latched layout decisions: plain fields that outlive a render (the view's hook cell), exactly the host fields they replace.</summary>
internal sealed class ClassicArtistLatch
{
    /// <summary>The Top band's wide/stacked decision (the band ladder, `ClassicArtistTiers.TopBand`: 760, held down to 736 once wide).</summary>
    public bool TopBandWide = true;

    /// <summary>The biography band's mode (the detail page's mode ladder) and whether it has decided once.</summary>
    public int BioMode;
    public bool BioModeInitialized;

    /// <summary>The structure's media-surface templates (T8c): the pick card's clickable shell is the surface's.</summary>
    public SurfaceStyle? Surface;

    /// <summary>The structure's chart templates (T8c): the page's skeleton draws the chart's own skeleton from them.</summary>
    public ArtistChartStyle? Chart;

    Artist _menuArtist;
    Func<ContextMenuModel?>? _menu;

    /// <summary>The hero's More menu (C-Artist-Huge): the artist's container menu as its own page's hero offers it, built at open for the artist of the latest
    /// render. One delegate per mount.</summary>
    public Func<ContextMenuModel?> ArtistMenu(Artist a)
    {
        _menuArtist = a;
        return _menu ??= () =>
        {
            var artist = _menuArtist;
            return artist.IsValid
                ? Menus.Container(ActionTarget.ForArtist(artist.Uri, artist.Name), Controls.ArtUrl(artist.ImageId), null, new ContainerExtras { OnPage = true })
                : null;
        };
    }
}

/// <summary>Wavee Classic's artist page sections.</summary>
internal static class ClassicArtistSections
{
    /// <summary>A section is an accent-ruled header over its body — never a card (ch 08 §0 #11, Sections.cs:39-42). The profile page's sections draw the same shell.</summary>
    public static Element SectionBlock(string title, Element body, ColorF accent) => new BoxEl
    {
        Direction = 1, Gap = Spacing.M, MinWidth = 0f,
        Children = [Controls.AccentHeader(title, accent), body],
    };

    /// <summary>The Upcoming section's card: the band (cover · copy · date · actions in one row) from Small up, the column arm at Compact, where the
    /// band's row left the copy ~37 DIP and "Upcoming · Album" ran out of it (audit B8). The arms swap on a declared fade across the 528 edge.</summary>
    static Element UpcomingSection(Artist a, Func<ColorF> accent, WidthTier tier)
    {
        bool column = tier == WidthTier.Compact;
        return ClassicArtistBanners.UpcomingCard(a, accent, wide: column) with
        {
            Key = column ? "upcoming:column" : "upcoming:band",
            Enter = ClassicTierMotion.SwapFade, Exit = ClassicTierMotion.SwapFade, Transition = ClassicTierMotion.SwapFadeMotion,
        };
    }

    /// <summary>One section's body, in the plan's order (ArtistPage.cs:234-269).</summary>
    public static Element Body(ArtistSection s, ArtistPageProps p, ClassicArtistLatch latch, SurfaceStyle? surface, ClassicArtistLayout layout)
    {
        Artist a = p.Artist;
        ColorF accent = p.Accent;
        var shelf = layout.Shelf;
        // Offline, a list this PC never saved keeps its heading over the one-line vacancy (offline plan §6.6).
        if (Artist.SectionNotSaved(a, s)) return SectionBlock(Artist.NotSavedTitle(s), Artist.NotSavedLine(), accent);
        return s switch
        {
            ArtistSection.Popular => TopBand(p, latch, surface, layout),
            ArtistSection.Upcoming => SectionBlock(Loc.Get(Strings.Artist.Upcoming), UpcomingSection(a, p.AccentFn, layout.Tier), accent),
            ArtistSection.LatestRelease => SectionBlock(Loc.Get(Strings.Artist.LatestRelease), ClassicArtistBanners.LatestBanner(a.Latest, accent), accent),
            ArtistSection.Albums => Discography(a, DiscoFacet.Albums, p, layout),
            ArtistSection.Singles => Discography(a, DiscoFacet.Singles, p, layout),
            ArtistSection.Compilations => Discography(a, DiscoFacet.Compilations, p, layout),
            ArtistSection.AppearsOn => AppearsOnShelf(a, accent, shelf),
            ArtistSection.Tour => ClassicArtistBanners.TourBanner(a, accent),
            ArtistSection.MusicVideos => VideosShelf(a, accent, shelf),
            ArtistSection.Playlists => PlaylistsShelf(a, accent, shelf),
            ArtistSection.Concerts => ConcertsShelf(a, accent, shelf),
            ArtistSection.Merch => MerchShelf(a, accent, shelf),
            ArtistSection.Biography => BiographyBand(p, latch, accent, layout),
            ArtistSection.Gallery => GalleryShelf(p, accent, shelf),
            ArtistSection.Related => ArtistsShelf(a.RelatedSlots, accent, shelf),
            _ => ArtistsShelf(p.Fans, accent, shelf),
        };
    }

    // ── the discography facets (Discography.cs; C-Artist-Compact) ─────────────────────────────────────────────────────

    static readonly string[] s_discoArmKeys = ["disco-arm:grid", "disco-arm:strip"];

    /// <summary>One discography facet in the tier's arm: the core's inline facet (the accent-spined header, the grid and its album drawer) or, where the
    /// record draws a strip (C-Artist-Compact), the facet's releases as a strip of album cards at the shelves' fit (152 cards on 12, the third peeking) under
    /// an accent header; a card opens its album. The arm is keyed by what it is, never by the tier, and a crossing that swaps it cross-fades the two while
    /// the sections under it glide (the page's section holders).</summary>
    static Element Discography(Artist a, DiscoFacet facet, ArtistPageProps p, ClassicArtistLayout layout)
    {
        bool strip = layout.DiscoStrip;
        Element body = strip
            ? FacetStrip(a, facet, p.Accent, layout.Shelf)
            : Artist.FacetSection(a, facet, p.AccentFn, Detail.BandLayout.Height, ArtistSections.FacetExpandedTopInset);
        return new BoxEl
        {
            Direction = 1, MinWidth = 0f,
            Children =
            [
                new BoxEl
                {
                    Key = s_discoArmKeys[strip ? 1 : 0], Direction = 1, MinWidth = 0f,
                    Enter = ClassicArtistTiers.ArmFade, Exit = ClassicArtistTiers.ArmFade, Transition = ClassicArtistTiers.ArmFadeMotion,
                    Children = [body],
                },
            ],
        };
    }

    /// <summary>The facet's releases as a strip (C-Artist-Compact's "Albums": no drawer, a card opens its album); nothing while the facet has none.</summary>
    static Element FacetStrip(Artist a, DiscoFacet facet, ColorF accent, ClassicShelfBand band)
    {
        ReadOnlySpan<int> slots = facet switch
        {
            DiscoFacet.Singles => a.SingleSlots,
            DiscoFacet.Compilations => a.CompilationSlots,
            _ => a.AlbumSlots,
        };
        if (slots.Length == 0) return new BoxEl();
        return ShelfOf(Items(slots, EntityKind.Album, slots.Length), AlbumCard, Artist.FacetTitle(facet), accent, band, s_squareHeight,
                       static (item, _) => OpenAlbum(item));
    }

    // ── the Top-tracks band (TopTracks.cs:17-104) ────────────────────────────────────────────────────────────────────

    /// <summary>The chart beside ONE featured object — the pick, or (no pick) the upcoming card — at ≥ 760 (736 once
    /// wide), stacked below it otherwise. Decided at the 900-DIP pre-measure width on the first composed frame
    /// (parity 90); the featured child's key folds the arm (props freeze at mount).</summary>
    static Element TopBand(ArtistPageProps p, ClassicArtistLatch latch, SurfaceStyle? surface, ClassicArtistLayout layout)
    {
        float share = layout.ChartShare;
        Artist a = p.Artist;
        bool pick = a.HasPick;
        bool upcomingInRail = ArtistSections.UpcomingInRail(pick, a.HasPreRelease && a.HasUpcoming);
        IReadSignal<ColorF> accentSignal = p.AccentSignal;
        Func<ColorF> accentFn = p.AccentFn;
        ColorF accent = p.Accent;
        IOverlayService? overlay = p.Overlay;
        // C-Artist-Huge4K: the artist's next concert sits under the pick, beside the chart.
        int concert = layout.UpcomingBesidePick && pick && a.ConcertSlots.Length > 0 ? a.ConcertSlots[0] : Table.None;
        return Responsive.Of("artist:top-band", w =>
        {
            bool wide = latch.TopBandWide = ClassicArtistTiers.TopBandWide(w, latch.TopBandWide);
            Element tracks = Artist.Chart(a, accentSignal);
            if (!pick && !upcomingInRail) return new BoxEl { Direction = 1, MinWidth = 0f, Children = [tracks] };
            // The card's column arm: beside the chart (the rail), and at Compact under it too, where the band arm's row (the photograph or the
            // cover beside the copy) left the copy ~36 DIP ("Out now" one letter a line; audit B8).
            bool columnArm = wide || layout.Tier == WidthTier.Compact;
            Element featured = pick
                ? PickColumn(ClassicArtistPick.Card(a, accentFn, horizontal: !columnArm, overlay, surface), wide && layout.PickHeading, accent, columnArm)
                : SectionBlock(Loc.Get(Strings.Artist.Upcoming), ClassicArtistBanners.UpcomingCard(a, accentFn, columnArm), accent)
                    with
                    {
                        Key = columnArm ? "featured:upcoming:rail" : "featured:upcoming:band",
                        Enter = ClassicTierMotion.SwapFade, Exit = ClassicTierMotion.SwapFade, Transition = ClassicTierMotion.SwapFadeMotion,
                    };
            // The featured column keeps the pick as its first child at every tier, so the concert card coming or going on a crossing never remounts it.
            Element[] column = wide && concert > Table.None ? [featured, NextConcert(new Concert(concert))] : [featured];
            return new BoxEl
            {
                Direction = (byte)(wide ? 0 : 1), Gap = Spacing.XL, MinWidth = 0f,
                AlignItems = wide ? FlexAlign.Start : FlexAlign.Stretch,
                Children =
                [
                    new BoxEl { Direction = 1, Grow = wide ? share : 0f, Basis = wide ? 0f : float.NaN, MinWidth = 0f, Children = [tracks] },
                    new BoxEl
                    {
                        Direction = 1, Grow = wide ? 1f : 0f, Basis = wide ? 0f : float.NaN, MinWidth = 0f, Gap = Spacing.M,
                        Animate = ClassicArtistTiers.HeroMotion, Children = column,
                    },
                ],
            };
        }, fallback: MathF.Max(1f, p.Width - 2f * layout.ColumnInset(p.Width, p.Metrics.Gutter)));
    }

    /// <summary>The pick as the featured column's first child: the card alone, or (Huge, <see cref="ClassicArtistLayout.PickHeading"/>: C-Artist-Huge, C-Artist-Huge4K) under an
    /// "Artist pick" accent header like the chart's beside it, 12 apart. The wrapper is keyed on the arm and the card inside it on its own key at every tier, and the heading
    /// is a keyed child that fades in and out, so a crossing between Standard and Huge neither remounts the card (its photo, its decode) nor snaps the heading in: the
    /// column's height tween (<see cref="ClassicArtistTiers.HeroMotion"/>) eases the card down by the header's height.</summary>
    static Element PickColumn(Element card, bool heading, ColorF accent, bool column) => new BoxEl
    {
        // The rail card (the photograph a band under the comment, beside the chart) and the band card (the photograph a column at the card's
        // right, under the chart) are two compositions: the arms swap keyed under the declared tier cross-fade, never as a cut.
        Key = column ? "featured:pick:rail" : "featured:pick:band", Direction = 1, Gap = Spacing.M, MinWidth = 0f,
        Enter = ClassicTierMotion.SwapFade, Exit = ClassicTierMotion.SwapFade, Transition = ClassicTierMotion.SwapFadeMotion,
        Children = heading
            ?
            [
                Controls.AccentHeader(Loc.Get(Strings.Artist.ArtistPick), accent) with
                {
                    Key = "featured:pick:heading",
                    Enter = ClassicArtistTiers.ArmFade, Exit = ClassicArtistTiers.ArmFade, Transition = ClassicArtistTiers.ArmFadeMotion,
                },
                card with { Key = "featured:pick:card" },
            ]
            : [card with { Key = "featured:pick:card" }],
    };

    /// <summary>The artist's next concert under the pick (C-Artist-Huge4K): the date block, "Upcoming", the concert and its venue and city; a click opens the
    /// concert. Keyed on the concert; it fades in and out on a crossing while the featured column's height tweens.</summary>
    static Element NextConcert(Concert c)
    {
        var (venue, city) = Concert.StubFacts(c);
        string place = city.Length > 0 ? venue + ", " + city : venue;
        return new BoxEl
        {
            Key = "featured:concert:" + c.Slot.ToString(CultureInfo.InvariantCulture),
            Direction = 0, Gap = Spacing.M, AlignItems = FlexAlign.Center, MinWidth = 0f,
            Padding = Edges4.All(Spacing.M), Corners = CornerRadius4.All(Radii.Card),
            Fill = Tok.FillCardSecondary, HoverFill = Tok.FillCardDefault, BorderWidth = 1f, BorderColor = Tok.StrokeCardDefault,
            Role = AutomationRole.Button, Focusable = true, FocusVisualMargin = Design.FocusInsetBordered, Cursor = CursorId.Hand,
            OnClick = () => ArtistVerbs.OpenConcert(c),
            Enter = ClassicArtistTiers.ArmFade, Exit = ClassicArtistTiers.ArmFade, Transition = ClassicArtistTiers.ArmFadeMotion,
            Children =
            [
                ClassicConcertCells.DateBlock(c.LocalDate),
                new BoxEl
                {
                    Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f,
                    Children =
                    [
                        Caption(Loc.Get(Strings.Artist.Upcoming)) with { Weight = 600, Color = Tok.TextSecondary, MaxLines = 1 },
                        BodyStrong(c.TitleOrVenue) with { Color = Tok.TextPrimary, MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
                        Caption(place) with { Color = Tok.TextSecondary, MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
                    ],
                },
            ],
        };
    }

    // ── the shelves (Shelves.cs, Discography.cs's appears-on; W19) ───────────────────────────────────────────────────

    /// <summary>One shelf card's identity + the data it paints that is not on the handle: a slot, its row version, an
    /// optional id (a playlist subtitle, a video thumb, a gallery image) and an int (a video's duration). A record, so the
    /// shelf's gate compares it by VALUE.</summary>
    readonly record struct ShelfEntity(int Slot, uint Version, StringId Sub, int Aux, string Key);

    /// <summary>A measured PagedShelf under an accent header, at the tier's fit (<paramref name="band"/>: cards between 150 and 200, gap 12, stock chevrons;
    /// a 164 strip whose third card peeks at Compact; ten columns at Huge), one row, edge fade 36. The items are VALUE records (slot + version), so a publish that changes nothing
    /// a card paints rebuilds no card; a hydrated name bumps the version and rebuilds exactly that card. <paramref name="cardHeight"/> is the card's own extent at
    /// a fitted width, and every shelf states it: the strip (and its loading shims) is exactly that tall, so a shelf of short tiles (the concert stubs) never
    /// reserves a cover card's height under them.</summary>
    static Element ShelfOf(ShelfEntity[] items, Func<ShelfEntity, int, float, Element> cardAt, string title, ColorF accent, ClassicShelfBand band,
                           Func<float, float> cardHeight, Action<ShelfEntity, int>? onInvoke = null)
        => new BoxEl
        {
            Direction = 1, MinWidth = 0f,
            // Each shelf hands its card's extent: the surface cards' `s_shelfShape` (a fixed square art and label budget), the
            // videos' 16:9 extent, the stub's, the merch card's, the gallery's square. Supplying the height formula keeps the virtual shelf
            // from mounting a probe row of full cards (artwork, tooltips, playback overlays) just to discover a height
            // it already knows. The probe was a major source of late mount/layout bursts during navigation and could
            // make the page appear to flicker.
            // A shelf of SURFACE cards passes `onInvoke` (the slot root is then the one click/focus owner: one Tab stop
            // per card, Enter/Space invoke); a shelf whose cards own their click (concert stub, merch, gallery) omits it.
            Children = [PagedShelf.Create(items, cardAt, onInvoke: onInvoke, cardHeight: cardHeight,
                header: Controls.AccentHeader(title, accent), measured: false, keyOf: s_shelfKey,
                pager: band.Pager ? ShelfPager.Chevrons : ShelfPager.None, minCardW: band.MinCardW, maxCardW: band.MaxCardW, gap: band.Gap,
                fixedCardW: band.FixedCardW, maxColumns: band.MaxColumns,
                lift: ShelfLift.None) with { Key = ShelfKey }],   // the shared card hovers fill-only: no lift halo to reserve clearance for
        };

    static readonly Func<ShelfEntity, int, string> s_shelfKey = static (item, _) => item.Key;

    /// <summary>The shelf's ONE key: its fit (the strip, the column cap, the plain fit) and its pager are live props of the mounted PagedShelf, so a tier crossing
    /// re-fits the SAME shelf (its cards and its page survive) instead of remounting it.</summary>
    internal const string ShelfKey = "shelf";
    static readonly Func<float, float> s_squareHeight = static w => SurfaceGeometry.ShelfHeight(w);

    /// <summary>A gallery photograph is a w x w square with no caption: the strip is exactly the square.</summary>
    static readonly Func<float, float> s_galleryHeight = static w => w;

    static ShelfEntity[] Items(ReadOnlySpan<int> slots, EntityKind kind, int cap)
    {
        int n = Math.Min(slots.Length, cap);
        var items = new ShelfEntity[n];
        for (int i = 0; i < n; i++)
        {
            int s = slots[i];
            uint version = kind switch
            {
                EntityKind.Album => new Album(s).Version,
                EntityKind.Artist => new Artist(s).Version,
                EntityKind.Playlist => new Playlist(s).Version,
                EntityKind.Track => new Track(s).Version,
                EntityKind.Concert => new Concert(s).Version,
                _ => 0u,
            };
            items[i] = new ShelfEntity(s, version, default, 0, s.ToString(CultureInfo.InvariantCulture));
        }
        return items;
    }

    static Element AppearsOnShelf(Artist a, ColorF accent, ClassicShelfBand band)
        => ShelfOf(Items(a.AppearsOnSlots, EntityKind.Album, ArtistSections.AppearsOnCap), AlbumCard,
                   Loc.Get(Strings.Artist.AppearsOn), accent, band, s_squareHeight, static (item, _) => OpenAlbum(item));

    /// <summary>The album card's click, shared with the shelf slot's <c>onInvoke</c>.</summary>
    static void OpenAlbum(ShelfEntity item) => Track.GoToAlbum(new Album(item.Slot));

    /// <summary>Square cover, title, and the year — or the kind when the year is unknown (parity 56).</summary>
    static Element AlbumCard(ShelfEntity item, int index, float w)
    {
        var al = new Album(item.Slot);
        string uri = al.Uri.Text;
        string title = al.Title;
        string? cover = Controls.ArtUrl(al.ImageId);
        string sub = al.Year > 0 ? al.Year.ToString(CultureInfo.CurrentCulture) : Detail.Text.KindLabel(al.Kind);
        var data = new Controls.CardData(uri, title, CardSubtitle(sub), cover,
            OnClick: () => OpenAlbum(item),
            OnPlay: () => ArtistVerbs.PlayOrToggle(al.Id),
            Drag: Drag.Source(() => new DragPayload(DragKind.Album, uri, uri, title, new EntityRef(EntityKind.Album, al.Slot), ArtUrl: cover)))
        {
            Menu = () => Menus.Container(ActionTarget.ForAlbum(al.Uri, title), cover, sub),
        };
        return Controls.Surface(data, s_shelfShape, w);
    }

    /// <summary>The artist shelves' card: a square cover, a title and a subtitle capped at two lines
    /// (<see cref="CardSubtitle"/>) — exactly the extent <see cref="ShelfOf"/> hands the shelf
    /// (<c>SurfaceGeometry.ShelfHeight(w)</c> = <c>w + 66</c>).</summary>
    static readonly SurfaceShape s_shelfShape = Shape.Shelf(captionLines: 2);

    static Element VideosShelf(Artist a, ColorF accent, ClassicShelfBand band)
    {
        var slots = a.VideoSlots;
        var payload = a.VideoPayload;
        int n = Math.Min(slots.Length, ArtistSections.VideoCap);
        var items = new ShelfEntity[n];
        for (int i = 0; i < n; i++)
        {
            var v = i < payload.Length ? payload[i] : default;
            items[i] = new ShelfEntity(slots[i], new Track(slots[i]).Version, v.Thumb, v.DurationMs,
                slots[i].ToString(CultureInfo.InvariantCulture));
        }
        return ShelfOf(items, VideoCard, Loc.Get(Strings.Artist.MusicVideos), accent, band, cardHeight: s_videoHeight,
                       onInvoke: static (item, _) => PlayVideo(item));
    }

    /// <summary>The video card's click and ▶, shared with the shelf slot's <c>onInvoke</c>: it plays the track.</summary>
    static void PlayVideo(ShelfEntity item) => ArtistVerbs.Play(new Track(item.Slot).Id);

    /// <summary>The 16:9 music-video card: the shared surface's <see cref="Shape.Video"/> (the FAB at rest, the real
    /// now-playing overlay, the corner "…", the hover plate, the hand cursor) over the thumb at 16:9 and the duration
    /// as its caption. It stands for its TRACK — the menu is the track's, the drag carries the track, a click plays it.</summary>
    static Element VideoCard(ShelfEntity item, int index, float w)
    {
        var t = new Track(item.Slot);
        string uri = t.Uri.Text;
        string title = t.Title;
        string? thumb = Controls.ArtUrl(item.Sub);
        Action play = () => PlayVideo(item);
        var data = new Controls.CardData(uri, title, null, thumb,
            OnClick: play,
            OnPlay: play,
            Drag: Drag.Source(() => new DragPayload(DragKind.Track, uri, uri, title,
                new EntityRef(EntityKind.Track, t.Slot), Tracks: [t], ArtUrl: thumb)))
        {
            CoverAspect = VideoAspect,
            Caption = item.Aux > 0 ? Track.Format.TrackTime(item.Aux) : null,
            Menu = () => Track.Menu([t], in s_trackMenu),
        };
        return Controls.Surface(data, Shape.Video, w);
    }

    /// <summary>A video thumb's width ÷ height, and the shelf's extent for it: <c>ShelfHeight</c> at that aspect with
    /// the video shape's one caption line (the duration) — the renderer and this estimator both read
    /// <see cref="SurfaceGeometry"/>, so the virtual shelf never mounts a probe row.</summary>
    const float VideoAspect = 16f / 9f;
    static readonly Func<float, float> s_videoHeight = static w => SurfaceGeometry.StackExtent(Shape.Video, w, VideoAspect);

    static readonly Track.MenuOptions s_trackMenu = new(ShowGoToAlbum: true);

    static Element PlaylistsShelf(Artist a, ColorF accent, ClassicShelfBand band)
    {
        var slots = a.PlaylistSlots;
        var subtitles = a.PlaylistSubtitleIds;
        int n = Math.Min(slots.Length, ArtistSections.PlaylistCap);
        var items = new ShelfEntity[n];
        for (int i = 0; i < n; i++)
            items[i] = new ShelfEntity(slots[i], new Playlist(slots[i]).Version, i < subtitles.Length ? subtitles[i] : default, 0,
                slots[i].ToString(CultureInfo.InvariantCulture));
        return ShelfOf(items, PlaylistCard, Loc.Get(Strings.Artist.PlaylistsDiscovery), accent, band, s_squareHeight,
                       static (item, _) => OpenPlaylist(item));
    }

    /// <summary>The playlist card's click, shared with the shelf slot's <c>onInvoke</c>.</summary>
    static void OpenPlaylist(ShelfEntity item) => ArtistVerbs.OpenPlaylist(new Playlist(item.Slot));

    static Element PlaylistCard(ShelfEntity item, int index, float w)
    {
        var pl = new Playlist(item.Slot);
        string uri = pl.Uri.Text;
        string title = ArtistVerbs.Text(pl.TitleId);
        string sub = ArtistVerbs.Text(item.Sub);
        string? cover = Controls.ArtUrl(pl.ImageId);
        var data = new Controls.CardData(uri, title, CardSubtitle(sub), cover,
            OnClick: () => OpenPlaylist(item),
            OnPlay: () => ArtistVerbs.PlayOrToggle(pl.Id),
            Drag: Drag.Source(() => new DragPayload(DragKind.Playlist, uri, uri, title, new EntityRef(EntityKind.Playlist, pl.Slot), ArtUrl: cover)))
        {
            Menu = () => Menus.Container(ActionTarget.ForPlaylist(pl.Uri, title), cover, sub),
        };
        return Controls.Surface(data, s_shelfShape, w);
    }

    static Element ConcertsShelf(Artist a, ColorF accent, ClassicShelfBand band)
        => ShelfOf(Items(a.ConcertSlots, EntityKind.Concert, ArtistSections.ConcertCap), s_concertCard,
                   Loc.Get(Strings.Artist.UpcomingConcerts), accent, band, s_stubHeight);

    /// <summary>The stub's extent at any width: <see cref="ClassicConcertRules.StubH"/>, the height the stub itself is built at.</summary>
    static readonly Func<float, float> s_stubHeight = static _ => ClassicConcertRules.StubH;

    /// <summary>The concert stub is the concert cells' (`ClassicConcertCells.Stub`, T10b3; ch 08 §9: 0.2.9's ArtistPage.ConcertStub). No menu.</summary>
    static readonly Func<ShelfEntity, int, float, Element> s_concertCard = static (item, _, w) =>
    {
        var c = new Concert(item.Slot);
        return ClassicConcertCells.Stub(c, () => ArtistVerbs.OpenConcert(c), w);
    };

    static Element MerchShelf(Artist a, ColorF accent, ClassicShelfBand band)
        => ShelfOf(Items(a.MerchSlots, EntityKind.Unknown, ArtistSections.MerchCap), s_merchCard, Loc.Get(Strings.Artist.Merch), accent, band, s_merchHeight);

    /// <summary>The merch card's extent at a card width, the height the card is built at: the padding (S over the art, M under the price), the square art
    /// inside the S side padding, the two gaps, the name's two lines and the price's one (<see cref="ClassicArtistRules.MerchLine"/> each).</summary>
    static readonly Func<float, float> s_merchHeight = static w
        => Spacing.S + (w - 2f * Spacing.S) + 2f * Spacing.S + (ClassicArtistRules.MerchNameLines + 1) * ClassicArtistRules.MerchLine + Spacing.M;

    /// <summary>Square art, a 2-line name, the price in accent ink (Shelves.cs:139-165). 0.2.9's card was the one inert
    /// card on the page (parity 91): 0.3 opens the shop link when the row carries one. The card is <see cref="s_merchHeight"/> tall: the name keeps
    /// its two lines' room, so every price in the row sits on one line and a two-line name never runs past the strip.</summary>
    static readonly Func<ShelfEntity, int, float, Element> s_merchCard = static (item, _, w) =>
    {
        ref readonly Merch merch = ref Album.MerchAt(item.Slot);
        string name = ArtistVerbs.Text(merch.Name);
        string price = ArtistVerbs.Text(merch.Price);
        string? image = Controls.ArtUrl(merch.ImageId);
        string shop = ArtistVerbs.Text(merch.ShopUrl);
        bool link = shop.Length > 0;
        return new BoxEl
        {
            Direction = 1, Gap = Spacing.S, Width = w, Height = s_merchHeight(w), Shrink = 0f, ClipToBounds = true,
            Padding = new Edges4(Spacing.S, Spacing.S, Spacing.S, Spacing.M),
            Corners = CornerRadius4.All(Radii.Card), Fill = Tok.FillCardSecondary,
            BorderWidth = 1f, BorderColor = Tok.StrokeCardDefault, HoverFill = Tok.FillCardDefault,
            HoverScale = R.Motion.ScaleStandard.Hover,
            Role = link ? AutomationRole.Button : AutomationRole.None, Focusable = link,
            FocusVisualMargin = Design.FocusInsetBordered,
            Cursor = link ? CursorId.Hand : null,
            OnClick = link ? () => ArtistVerbs.OpenLink(shop) : null,
            Children =
            [
                new BoxEl
                {
                    ZStack = true, ClipToBounds = true, Corners = CornerRadius4.All(Radii.Control),
                    Children = [Controls.ArtworkFill(image, Radii.Control)],
                },
                R.Type.DenseTitle(name) with
                {
                    Color = Tok.TextPrimary, Wrap = TextWrap.Wrap, MaxLines = ClassicArtistRules.MerchNameLines, LineHeight = ClassicArtistRules.MerchLine,
                    Trim = TextTrim.CharacterEllipsis, Grow = 1f,
                },
                R.Type.DenseTitle(price) with { Weight = 700, Color = Tok.AccentTextPrimary, MaxLines = 1, LineHeight = ClassicArtistRules.MerchLine },
            ],
        };
    };

    static Element GalleryShelf(ArtistPageProps p, ColorF accent, ClassicShelfBand band)
    {
        var ids = p.Artist.GallerySlots;
        int n = Math.Min(ids.Length, ArtistSections.GalleryCap);
        var items = new ShelfEntity[n];
        var urls = new string[n];
        for (int i = 0; i < n; i++)
        {
            items[i] = new ShelfEntity(i, 0, ids[i], 0, "g" + i.ToString(CultureInfo.InvariantCulture));
            urls[i] = Controls.ArtUrl(ids[i]) ?? "";
        }
        Action<string[], int> open = p.OpenGallery;
        return ShelfOf(items, (item, index, w) => new BoxEl
        {
            Width = w, Height = w, Corners = CornerRadius4.All(Radii.Card), ClipToBounds = true,
            Role = AutomationRole.Button, Focusable = true, FocusVisualMargin = Design.FocusInsetBordered,
            Cursor = CursorId.Hand,
            HoverScale = R.Motion.ScaleStandard.Hover, PressScale = R.Motion.ScaleStandard.Press,
            OnClick = () => open(urls, index),
            Children = [Controls.Artwork(urls[index], w, w, Radii.Card, decodePx: 480)],
        }, Loc.Get(Strings.Artist.Gallery), accent, band, s_galleryHeight);
    }

    /// <summary>"Fans also like": circular cards with the subtitle "Artist" — the related artists, or the fallback
    /// pool of followed artists (the section keys differ, so the two never share a subtree).</summary>
    static Element ArtistsShelf(ReadOnlySpan<int> slots, ColorF accent, ClassicShelfBand band)
        => ShelfOf(Items(slots, EntityKind.Artist, ArtistSections.FansCap), ArtistCard,
                   Loc.Get(Strings.Detail.FansAlsoLike), accent, band, s_squareHeight, static (item, _) => OpenArtist(item));

    /// <summary>The artist card's click, shared with the shelf slot's <c>onInvoke</c>.</summary>
    static void OpenArtist(ShelfEntity item) => Track.GoToArtist(new Artist(item.Slot));

    static Element ArtistCard(ShelfEntity item, int index, float w)
    {
        var ar = new Artist(item.Slot);
        string uri = ar.Uri.Text;
        string name = ar.Name;
        string? image = Controls.ArtUrl(ar.ImageId);
        string sub = Loc.Get(Strings.Search.TypeArtist);
        var data = new Controls.CardData(uri, name, CardSubtitle(sub), image,
            OnClick: () => OpenArtist(item),
            OnPlay: () => ArtistVerbs.PlayOrToggle(ar.Id),
            Circular: true,
            Drag: Drag.Source(() => new DragPayload(DragKind.Artist, uri, uri, name, new EntityRef(EntityKind.Artist, ar.Slot), ArtUrl: image)))
        {
            Menu = () => Menus.Container(ActionTarget.ForArtist(ar.Uri, name), image, sub),
        };
        return Controls.Surface(data, s_shelfShape, w);
    }

    static Element CardSubtitle(string text) => R.Type.TrackMeta(text) with
    {
        MaxLines = 2, Wrap = TextWrap.Wrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
    };

    // ── the card menu (W27) ──
    // Every card on the page (album, playlist, artist, video) carries its menu in the surface's data (`CardData.Menu`);
    // the host attaches the right-click funnel and the corner "…". The container cards' menu is Menus.Container.

    // ── the biography band (Biography.cs, W18) ───────────────────────────────────────────────────────────────────────

    /// <summary>The biography card (Grow 2) beside the profile facts (Grow 1) at mode 0 of the detail page's mode
    /// ladder (≥ 820, re-entered at 844), stacked below. Two genuine object panels — the page's one exception to
    /// "sections are not cards". A zero stat drops its tile; no tiles ⇒ the biography takes the full width.</summary>
    static Element BiographyBand(ArtistPageProps p, ClassicArtistLatch latch, ColorF accent, ClassicArtistLayout layout)
    {
        Artist a = p.Artist;
        string bio = ArtistVerbs.Text(a.BioId);
        LinkEdge[] links = a.Links.ToArray();
        CityEdge[] cities = a.TopCities.ToArray();
        long monthly = a.MonthlyListeners, followers = a.Followers;
        long albums = Artist.FacetTotal(a, DiscoFacet.Albums), singles = Artist.FacetTotal(a, DiscoFacet.Singles);
        long concerts = a.ConcertSlots.Length;
        int relatedCount = p.RelatedCount;
        return Responsive.Of("artist:bio-band", w =>
        {
            latch.BioMode = ClassicDetailTiers.ModeFor(w, latch.BioMode, latch.BioModeInitialized);   // the detail page's mode ladder (Tiers.Detail.cs)
            latch.BioModeInitialized = true;
            bool wide = latch.BioMode == 0;

            int leftCount = 1 + (bio.Length > 0 ? 1 : 0) + (links.Length > 0 ? 1 : 0) + (cities.Length > 0 ? 1 : 0);
            var leftKids = new Element[leftCount];
            int k = 0;
            leftKids[k++] = Controls.AccentHeader(Loc.Get(Strings.Artist.Biography), accent);
            if (bio.Length > 0)
                leftKids[k++] = Controls.RichText(bio, ClassicArtistRules.BioFontSize, Tok.TextSecondary, Tok.AccentTextPrimary,
                    w * (wide ? ClassicArtistRules.BioWideShare : 1f) - ClassicArtistRules.BioTextInset, 14, ArtistVerbs.OpenRoute);
            if (links.Length > 0) leftKids[k++] = LinkPills(links);
            if (cities.Length > 0) leftKids[k] = CityBars(cities, accent);
            Element left = new BoxEl
            {
                Direction = 1, Gap = Spacing.L, Grow = wide ? 2f : 0f, Basis = wide ? 0f : float.NaN,
                MinWidth = 0f, ClipToBounds = true,
                Padding = new Edges4(Spacing.XL, Spacing.L, Spacing.XL, Spacing.L),
                Corners = CornerRadius4.All(Radii.Card), Fill = Tok.FillCardSecondary,
                BorderWidth = 1f, BorderColor = Tok.StrokeCardDefault,
                Children = leftKids,
            };

            Span<ArtistFact> facts = stackalloc ArtistFact[6];
            int n = ArtistSections.FactTiles(monthly, followers, albums, singles, concerts, relatedCount, facts);
            Element band;
            if (n == 0)
                band = new BoxEl { Key = "artist-biography:stacked", Direction = 1, Children = [left] };
            else
            {
                var tiles = new Element[n];
                for (int i = 0; i < n; i++) tiles[i] = FactTile(ClassicArtistHero.CountLabel(facts[i].Value), FactLabel(facts[i].Kind));
                Element right = new BoxEl
                {
                    Direction = 1, Gap = Spacing.M, Grow = wide ? 1f : 0f, Basis = wide ? 0f : float.NaN, MinWidth = 0f,
                    Children =
                    [
                        Controls.AccentHeader(Loc.Get(Strings.Artist.ProfileFacts), accent),
                        new BoxEl { Direction = 0, Gap = Spacing.M, Wrap = true, Children = tiles },
                    ],
                };
                band = new BoxEl
                {
                    // The arm is in the key (props freeze at mount); a KEYED CHILD, since a key on the box's own root
                    // output would be inert.
                    Key = wide ? "artist-biography:wide" : "artist-biography:stacked",
                    Direction = (byte)(wide ? 0 : 1), Gap = Spacing.XL,
                    AlignItems = wide ? FlexAlign.Start : FlexAlign.Stretch,
                    Children = [left, right],
                };
            }
            return new BoxEl { Direction = 1, MinWidth = 0f, Children = [band] };
        }, fallback: MathF.Max(1f, p.Width - 2f * layout.ColumnInset(p.Width, p.Metrics.Gutter)));
    }

    static string FactLabel(ArtistFactKind kind) => kind switch
    {
        ArtistFactKind.Monthly => Loc.Get(Strings.Artist.Stat.Monthly),
        ArtistFactKind.Followers => Loc.Get(Strings.Artist.Stat.Followers),
        ArtistFactKind.Albums => Loc.Get(Strings.Artist.Stat.Albums),
        ArtistFactKind.Singles => Loc.Get(Strings.Artist.Stat.Singles),
        ArtistFactKind.Concerts => Loc.Get(Strings.Artist.Stat.Concerts),
        _ => Loc.Get(Strings.Artist.Stat.Related),
    };

    /// <summary>The biography band's profile-facts tile (Biography.cs:125-134): Basis 140, pad 16, r8, the 28/36/600
    /// title rung over a caption. NOT <c>Controls.StatTile</c> — that is ch 02 W23's 18/800 album-facts tile, a
    /// different object; ch 08 W18 / parity 67 pin this one.</summary>
    static Element FactTile(string value, string label) => new BoxEl
    {
        Direction = 1, Gap = Spacing.XS, Grow = 1f, Basis = ClassicArtistRules.FactBasis, MinWidth = 0f,
        Padding = Edges4.All(Spacing.L),
        Corners = CornerRadius4.All(Radii.Card), Fill = Tok.FillCardSecondary,
        BorderWidth = 1f, BorderColor = Tok.StrokeCardDefault,
        Children = [Title(value) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis }, Caption(label)],
    };

    /// <summary>The external links (Workstream B: the "social links" row is the grammar's LINK role — a stock
    /// <c>HyperlinkButton</c>, not a bordered pill). 0.2.9's were boxes with NO click at all (parity 92); they
    /// open now.</summary>
    static Element LinkPills(LinkEdge[] links)
    {
        var pills = new Element[links.Length];
        for (int i = 0; i < links.Length; i++)
        {
            string name = ArtistVerbs.Text(links[i].Name);
            string url = ArtistVerbs.Text(links[i].Url);
            pills[i] = HyperlinkButton.Create(name, () => ArtistVerbs.OpenLink(url));
        }
        return new BoxEl { Direction = 0, Gap = Spacing.S, Wrap = true, Children = pills };
    }

    /// <summary>"Listened to most in": each city 34 tall, a 4-DIP accent bar proportional to listeners / max.</summary>
    static Element CityBars(CityEdge[] cities, ColorF accent)
    {
        long max = 1;
        for (int i = 0; i < cities.Length; i++) if (cities[i].Listeners > max) max = cities[i].Listeners;
        var rows = new Element[cities.Length + 1];
        rows[0] = R.Type.Eyebrow(Loc.Get(Strings.Artist.ListenedMostIn)) with { Color = Tok.TextTertiary };
        for (int i = 0; i < cities.Length; i++)
        {
            float frac = (float)((double)cities[i].Listeners / max);
            rows[i + 1] = new BoxEl
            {
                Direction = 1, Gap = ClassicArtistRules.CityGap, Height = ClassicArtistRules.CityRow,
                Children =
                [
                    new BoxEl
                    {
                        Direction = 0, AlignItems = FlexAlign.Center,
                        Children =
                        [
                            new TextEl(ArtistVerbs.Text(cities[i].City))
                            {
                                Size = ClassicArtistRules.CityNameSize, Color = Tok.TextPrimary, Grow = 1f, Basis = 0f, MinWidth = 0f,
                                MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
                            },
                            R.Type.DenseMeta(ClassicArtistHero.CountLabel(cities[i].Listeners)) with { Color = Tok.TextSecondary },
                        ],
                    },
                    new BoxEl
                    {
                        Direction = 0, Height = ClassicArtistRules.CityBar,
                        Children =
                        [
                            new BoxEl { Grow = MathF.Max(0.001f, frac), Height = ClassicArtistRules.CityBar, Corners = CornerRadius4.All(ClassicArtistRules.CityBar / 2f), Fill = accent },
                            new BoxEl { Grow = MathF.Max(0.001f, 1f - frac), Height = ClassicArtistRules.CityBar },
                        ],
                    },
                ],
            };
        }
        return new BoxEl { Direction = 1, Gap = Spacing.S, Children = rows };
    }
}
