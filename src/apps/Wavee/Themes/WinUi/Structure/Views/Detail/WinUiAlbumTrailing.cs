// ── Themes/WinUi/Structure/Views/Detail/WinUiAlbumTrailing.cs — WinUI's album trailing band (themes plan 6.1, T9b) ────────────────────────────
//
// From `Entities\Album.Page.cs` §3 and `Entities\Album.UI.cs` §3: the band under the rows. `Album.TrailingHost` keeps the demand, the pending gate with its
// one-swap latch and the deadline; `Album.SectionsHost` keeps the stamp, the demand of the video counterparts and which sections are present; `Album.StackHost`
// keeps the expand state and its stamp. Every row's data (the related albums, the playlists, the merch listings, the fans, the videos) reaches the views as
// the plain records of `Theming\Contracts\DetailAlbumProps.cs`, with the verbs (open, play, drag, menu, watch) as closures the core built.
//
//   · the REGION (`TrailingTemplate`): ONE `SkelRegionEl`, shimmering from the first frame and revealing once into whatever it resolves to — the sections, or a
//     collapsed empty box. The shimmer is shaped by what the row already knows (`PageRules.SkeletonShape`) and the region is keyed on that shape, so a single
//     never reserves an album's rows block and the reveal does not collapse the page under the cursor;
//   · the SECTIONS (`SectionsTemplate`): the music videos (ONE video keeps the hero card's geometry; TWO OR MORE get a horizontal shelf through the shared
//     `PagedShelf`), About the artist, Fans also like, and the list sections, in that fixed order;
//   · the STACK (`StackTemplate`): a capped vertical stack under a section header; "Show all N" lengthens it IN PLACE and is one-way;
//   · the HUGE ASIDE (`AsideTemplate`, contract 1.21, C-Album-Huge / -Huge4K): About this release, the artist card with its image band, Fans also like as
//     a four-column grid and "More by", 24 apart in the frame's docked aside column. While it is docked the band leaves those sections out and the rail its
//     release row (`Detail.AsideDocked`);
//   · the SKELETON: the section skeletons `PageRules.SkeletonShape` names, in the loaded band's own order. The sizes are `PageRules.Skel*` (derived from the
//     real builders, pinned by facts) so `PageRules.SkeletonHeight` equals what is drawn and the reveal is a dissolve, not a snap. It deliberately UNDER-states
//     (no "show all", merch or two-video shelf placeholder).

using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Signals;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using PageRules = Wavee.Album.PageRules;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's album trailing views.</summary>
internal static class WinUiAlbumTrailing
{
    static readonly Func<bool> s_never = static () => false;

    /// <summary>True under the docked aside's column only. The page-wide <c>Detail.AsideDocked</c> is true for the whole two-column arm, so a stack under
    /// the list ("Featured on") read it too and kept the aside's two columns at the main column's width: two 800-wide covers on a 2560 window.</summary>
    static readonly Context<bool> s_inAside = new(false);

    // ══ 1. THE REGION ═══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The registered template of <see cref="ViewKeys.AlbumTrailing"/>.</summary>
    public static Element TrailingTemplate(AlbumTrailingProps p, in ViewContext ctx)
    {
        var shape = p.Shape;
        return new BoxEl
        {
            Direction = 1, AlignSelf = FlexAlign.Stretch,
            Children =
            [
                new SkelRegionEl(
                    Pending: p.Pending, Failed: s_never, Content: p.Content, ShimmerSource: () => TrailingSkeleton(in shape), OnFailed: null,
                    Reveal: SkelReveal.FadeOnly, Style: SkeletonStyle.Default, Group: null, SmoothResize: true)
                { Key = p.SkeletonKey },
            ],
        };
    }

    // ══ 1b. THE HUGE ASIDE (W-Album-Huge, W-Album-Huge4K) ═══════════════════════════════════════════════════════════════════

    /// <summary>The registered template of <see cref="ViewKeys.AlbumAside"/>: About this album, Artists on this album and "More by", 24 apart in the docked aside's
    /// column. "Fans also like" stays under the list (<c>DetailTierLayout.FansInBand</c>), so the aside never carries it.</summary>
    public static Element AsideTemplate(AlbumAsideProps p, in ViewContext ctx)
    {
        var kids = new List<Element>(4);
        if (p.Release is { } release) kids.Add(release);
        IReadOnlyList<Artist> artists = p.Artists.Count > 0 ? p.Artists : p.About is { } lead ? [lead] : [];
        if (artists.Count > 0) kids.Add(AsideArtists(artists, p.AlbumTitle));
        if (p.Fans.Count > 0) kids.Add(Section(Loc.Get(Strings.Detail.FansAlsoLike), FansRow(p.Fans)));
        if (p.MoreBy is { } moreBy) kids.Add(Ctx.Provide(s_inAside, true, moreBy));
        return CommonAlbumAside.Column(p.Arrival, new BoxEl
        {
            Direction = 1, Gap = WinUiDetailRules.AsideSectionGap, MinWidth = 0f, AlignSelf = FlexAlign.Stretch, Children = kids.ToArray(),
        });
    }

    /// <summary>"Artists on this album": a 64 card per billed artist (the portrait, the name over the listeners or "Featured on", Follow).</summary>
    static Element AsideArtists(IReadOnlyList<Artist> artists, string albumTitle)
    {
        var rows = new Element[artists.Count];
        for (int i = 0; i < rows.Length; i++) rows[i] = ArtistRow(artists[i], i == 0, albumTitle);
        return new BoxEl
        {
            Key = "aside:artists", Direction = 1, Gap = WinUiDetailRules.AsideTitleGap, MinWidth = 0f,
            Children =
            [
                R.Type.RailHeader(Loc.Get(Strings.Theme.Winui.Detail.ArtistsOnAlbum)) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f },
                new BoxEl { Direction = 1, Gap = WinUiDetailRules.ArtistRowGapBetween, MinWidth = 0f, Children = rows },
            ],
        };
    }

    static Element ArtistRow(Artist artist, bool lead, string albumTitle)
    {
        string uri = artist.Uri.Text;
        string name = artist.Name;
        long monthly = artist.MonthlyListeners;
        string sub = lead && monthly > 0
            ? Strings.Theme.Winui.Detail.MonthlyListeners(count: monthly.ToString("N0", CultureInfo.CurrentCulture))
            : Strings.Theme.Winui.Detail.FeaturedOn(title: albumTitle);
        var open = () => Track.GoToArtist(artist);
        return new BoxEl
        {
            Key = "aside:artist:" + uri,
            Direction = 0, AlignItems = FlexAlign.Center, Gap = WinUiDetailRules.ArtistRowGap, Height = WinUiDetailRules.ArtistRowHeight, MinWidth = 0f,
            Padding = new Edges4(WinUiDetailRules.ArtistRowPad, 0f, WinUiDetailRules.ArtistRowPad, 0f),
            Corners = CornerRadius4.All(WinUiDetailRules.CardRadius), Fill = Prop.Of(static () => Tok.FillCardDefault),
            BorderWidth = 1f, BorderColor = Prop.Of(static () => Tok.StrokeCardDefault),
            Children =
            [
                PersonPicture.Create("", WinUiDetailRules.ArtistPortrait, displayName: name, imageSourcePath: Controls.ArtUrl(artist.ImageId)),
                new BoxEl
                {
                    Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Role = AutomationRole.Hyperlink, Focusable = true, Cursor = CursorId.Hand, OnClick = open,
                    Children =
                    [
                        new TextEl(name)
                        {
                            Size = WinUiDetailRules.ArtistNameSize, LineHeight = WinUiDetailRules.ArtistNameLine, Weight = 600, Color = Tok.TextPrimary,
                            HoverColor = Tok.AccentTextPrimary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
                        },
                        new TextEl(sub)
                        {
                            Size = WinUiDetailRules.ArtistSubSize, LineHeight = WinUiDetailRules.ArtistSubLine, Color = Tok.TextSecondary,
                            MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
                        },
                    ],
                },
                WinUiDetailKit.Follow(uri, name) with { Key = "aside:follow:" + uri, },
            ],
        };
    }

    // ══ 2. THE SECTIONS ═════════════════════════════════════════════════════════════════════════════════════════════════

    static Edges4 SectionPad => new(0f, WinUiDetailRules.BandSectionGap, 0f, 0f);

    /// <summary>The registered template of <see cref="ViewKeys.AlbumSections"/>: the sections the host decided are present, each in its place.</summary>
    public static Element SectionsTemplate(AlbumSectionsProps p, in ViewContext ctx)
    {
        var enter = WinUiDetailRules.SwapEnter(WinUiDetailRules.Rendered(ctx.Hooks));
        if (!p.Any) return new BoxEl();   // nothing to show: the region eases to zero

        // Each section KEYED (audit B9): About and "More by" leave the band while the Huge aside holds them, and the sections after them must keep their
        // nodes (positional wrappers re-dealt every later section to its neighbour's box). What moves to the aside cross-fades on the form swap.
        var sections = new List<Element>(7);
        if (p.Videos.Count > 0) sections.Add(Keyed("section:videos", VideosSection(p.Videos, p.CustomVideo, p.Overlay), enter));
        if (p.About is { } lead) sections.Add(Keyed("section:about", AboutSection(lead, WinUiDetailTiers.ColumnOf(ctx.Tier())), enter));
        if (p.Fans.Count > 0) sections.Add(Keyed("section:fans", Section(Loc.Get(Strings.Detail.FansAlsoLike), FansRow(p.Fans)), enter));
        for (int i = 0; i < p.Lists.Count; i++)
            sections.Add(Keyed("section:" + (p.Lists[i].Key ?? i.ToString(CultureInfo.InvariantCulture)), ListSection(p.Lists[i]), enter));
        return new BoxEl { Direction = 1, AlignSelf = FlexAlign.Stretch, Children = sections.ToArray() };
    }

    /// <summary>A section under its own key, its place FLIPping when a section before it comes or goes; it enters and leaves on the form swap.</summary>
    static Element Keyed(string key, Element section, EnterExit? enter) => new BoxEl
    {
        Key = key, Direction = 1, AlignSelf = FlexAlign.Stretch, Layout = WinUiDetailKit.Shove, Enter = enter, Exit = WinUiDetailRules.FormSwap,
        Children = [section],
    };

    /// <summary>The list section wrapper: the page's trailing padding around a capped, expandable stack.</summary>
    static Element ListSection(Element stack) => new BoxEl
    {
        Direction = 1, AlignSelf = FlexAlign.Stretch, Padding = SectionPad,
        Children = [stack],
    };

    /// <summary>A plain section (no cap, no link): "Fans also like".</summary>
    static Element Section(string title, Element body) => new BoxEl
    {
        Direction = 1, Gap = Spacing.M, AlignSelf = FlexAlign.Stretch, Padding = SectionPad,
        Children = [R.Type.RailHeader(title), body],
    };

    static Element SubtitleLine(string text)
        => R.Type.TrackMeta(text) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f };

    /// <summary>What a media surface shows for one related album, playlist or artist: the subtitle is a plain string the view paints.</summary>
    static Controls.CardData CardOf(TrailCardData c)
        => new(c.Uri, c.Title, c.Subtitle is { } subtitle ? SubtitleLine(subtitle) : null, c.CoverUrl, c.OnClick, c.OnPlay, c.Circular,
            Drag: c.Drag is { } drag ? Drag.Source(drag) : null)
        { Menu = c.Menu };

    // ── the fans ──

    static readonly SurfaceShape s_fanShape = Shape.Shelf(captionLines: 1);

    /// <summary>"Fans also like" (W-Album-Huge): up to seven columns 24 apart of a 56 portrait with the name over "Artist", the click opening the artist; as many
    /// columns as the measured width keeps at 130 each: the grid's own auto-fill. ONE grid of keyed cells: a width that changes the column count re-flows
    /// the same cells, each sliding to its new cell (a line box per row re-mounted every fan that changed rows).</summary>
    static Element FansRow(IReadOnlyList<TrailCardData> fans)
    {
        var cells = new Element[fans.Count];
        for (int i = 0; i < fans.Count; i++) cells[i] = Fan(fans[i]);
        return new GridEl
        {
            MinColWidth = WinUiDetailRules.FansItemMin, MaxColumns = WinUiDetailRules.FansColumns,
            ColGap = WinUiDetailRules.FansGap, RowGap = WinUiDetailRules.FansRowGap, Children = cells,
        };
    }

    static Element Fan(TrailCardData c) => new BoxEl
    {
        Key = c.Key, Direction = 0, AlignItems = FlexAlign.Center, Gap = WinUiDetailRules.FansNameGap, Shrink = 0f, MinWidth = 0f,
        Layout = WinUiDiscoveryMotion.Reflow,
        Role = AutomationRole.Hyperlink, Focusable = true, Cursor = CursorId.Hand, OnClick = c.OnClick,
        Corners = Radii.ControlAll, FocusVisualMargin = Design.FocusInsetRow,
        Children =
        [
            PersonPicture.Create("", WinUiDetailRules.FansPortrait, displayName: c.Title, imageSourcePath: c.CoverUrl),
            new BoxEl
            {
                Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f,
                Children =
                [
                    new TextEl(c.Title)
                    {
                        Size = WinUiDetailRules.ArtistNameSize, LineHeight = WinUiDetailRules.ArtistNameLine, Weight = 600, Color = Tok.TextPrimary,
                        HoverColor = Tok.AccentTextPrimary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
                    },
                    new TextEl(c.Subtitle ?? Loc.Get(Strings.Search.TypeArtist))
                    {
                        Size = WinUiDetailRules.ArtistSubSize, LineHeight = WinUiDetailRules.ArtistSubLine, Color = Tok.TextSecondary,
                        MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
                    },
                ],
            },
        ],
    };

    /// <summary>The About card's Follow: WinUI's neutral toggle, not the shared accent-tinted one; the 40 target at Compact.</summary>
    static readonly Func<string, string, Element> s_follow = static (uri, name) => WinUiDetailKit.Follow(uri, name);
    static readonly Func<string, string, Element> s_followCompact = static (uri, name) => WinUiDetailKit.Follow(uri, name, ControlSize.Large);

    /// <summary>"About the artist": the shared <see cref="Controls.ArtistAboutCard"/> in its page row layout (the link is the focusable click owner; Follow is
    /// its sibling, never nested inside it). The card is at least the skeleton's reserve (<see cref="PageRules.SkelAboutH"/>): a bio-less artist's card would
    /// otherwise land shorter than the skeleton it replaces and pull the sections under it up.</summary>
    static Element AboutSection(Artist artist, WidthTier tier)
    {
        var card = Controls.ArtistAboutCard(artist, AboutLayout.Page,
            follow: WinUiDetailRules.TargetOf(tier) > WinUiDetailRules.Target ? s_followCompact : s_follow);
        if (card.Is(out BoxEl box)) card = box with { MinHeight = PageRules.SkelAboutH };
        return new BoxEl
        {
            Direction = 1, AlignSelf = FlexAlign.Stretch, Padding = SectionPad,
            Children = [card with { Key = "about:" + artist.Uri.Text }],
        };
    }

    // ── the music-video section (ch 05 W12; the 2026-09-17 rewrite) ──
    //
    // ONE thumbnail rule for both arms: EVERY still is the video's own (PageRules.SelectVideos → Track.VideoImageId, the counterpart's art, the song's art — in
    // that order). ONE click rule for both arms: the card plays the VIDEO — that is, the SONG that owns it, because kind 99 keys a video on its song.

    /// <summary>The section's two arms (<see cref="PageRules.ArmFor"/>). ONE video keeps the hero card's geometry (200×116 thumb under a 44 FAB) and its "WATCH
    /// THE OFFICIAL VIDEO" eyebrow. TWO OR MORE get a HORIZONTAL SHELF through the shared <c>PagedShelf</c>, so the edge fades, the pips and the page snap are
    /// the engine's and not hand-rolled. Its section box has no bottom padding: About-the-artist supplies that step. <paramref name="overlay"/> is the hero's
    /// context-menu host (a shelf card's surface finds its own).</summary>
    static Element VideosSection(IReadOnlyList<AlbumVideoCard> videos, bool customVideo, IOverlayService? overlay)
    {
        Element body = PageRules.ArmFor(videos.Count) switch
        {
            PageRules.VideoArm.Hero => VideoHero(videos[0], customVideo, overlay),
            PageRules.VideoArm.Shelf => VideoShelf(videos),
            _ => new BoxEl(),
        };
        return new BoxEl
        {
            Direction = 1, AlignSelf = FlexAlign.Stretch,
            Padding = SectionPad,
            Children = [body],
        };
    }

    /// <summary>The HERO arm: one video as a wide ROW — a 200×116 thumb beside its text — which the Video stack (a cover over its labels) cannot express, so it
    /// keeps its own layout and takes the surface's RULES instead of its tree: the ownership rule (Button role, focus stop and hand cursor exactly when the card
    /// is invokable), the real now-playing overlay at rest over the thumb (the FAB, the equalizer pill and its tooltip), and — a music video is a track — the
    /// track's drag and context menu, the menu through a hot-revealed "…" as on every other media surface. Without an overlay host the menu and its "…" are
    /// simply absent.</summary>
    static Element VideoHero(AlbumVideoCard v, bool customVideo, IOverlayService? overlay)
    {
        var mode = SurfaceRules.Ownership(inSlot: false, hasClick: true);
        bool menu = !Controls.IsNullOverlay(overlay) && v.Uri.Length > 0;
        Element thumbnail = new BoxEl
        {
            Width = WinUiAlbumLayout.HeroThumbW, Height = WinUiAlbumLayout.HeroThumbH, Shrink = 0f, ZStack = true,
            Corners = CornerRadius4.All(Radii.Control), ClipToBounds = true,
            Children =
            [
                Controls.Artwork(v.Thumb, WinUiAlbumLayout.HeroThumbW, WinUiAlbumLayout.HeroThumbH, Radii.Control),
                Controls.NowPlayingOverlay(v.Uri, v.Watch, WinUiAlbumLayout.HeroFab, centred: true, atRest: true),
            ],
        };
        Element text = new BoxEl
        {
            Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Gap = Spacing.XS,
            Children =
            [
                R.Type.Eyebrow(Loc.Get(customVideo ? Strings.LinkedVideo.CustomLabel : Strings.Detail.WatchOfficialVideo))
                    with { Color = Tok.TextTertiary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
                Controls.TrimmedTitle(R.Type.RailHeader(v.Title)
                    with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f }, v.Title),
                new TextEl(v.Meta)
                {
                    Size = WinUiAlbumLayout.VideoMetaSize, LineHeight = WinUiAlbumLayout.VideoMetaLine, Color = Tok.TextSecondary,
                    MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
                },
            ],
        };
        var hero = new BoxEl
        {
            Key = v.Key,
            Direction = 0, Gap = Spacing.L, AlignItems = FlexAlign.Center,
            Padding = new Edges4(Spacing.M, Spacing.M, Spacing.L, Spacing.M),
            Corners = CornerRadius4.All(Radii.Card), Fill = Tok.FillCardSecondary,
            BorderWidth = 1f, BorderColor = Tok.StrokeCardDefault, ClipToBounds = true,
            HoverFill = Tok.FillCardDefault,
            Role = mode.Role, Focusable = mode.OwnsFocus, Cursor = SurfaceRules.Cursor(in mode),
            FocusVisualMargin = Design.FocusInsetBordered,
            OnClick = v.Watch,
            Draggable = Drag.Source(v.Drag),
            Children = menu ? [thumbnail, text, SurfaceParts.Action(Controls.MoreButton(null, requestsContext: true, restOpacity: 0f))] : [thumbnail, text],
        };
        return menu ? ContextSheets.Attach(hero, overlay!, v.Menu) : hero;
    }

    /// <summary>The SHELF arm: one horizontal, page-snapping strip of video cards under a "Music videos" header — the artist page's own video shelf, on the
    /// same shared <see cref="PagedShelf"/>. Nothing here is hand-rolled: the edge feather is the control's <c>edgeFade</c>, the dots are its
    /// <see cref="ShelfPager.Pips"/> (a stock <c>PipsPager</c>), and <see cref="ShelfSnap.Page"/> is what makes a fling, a chevron and a pip all rest on a
    /// page boundary.
    /// <para><c>measured: true</c> — an album has a handful of videos, so the strip lays them all out and sizes itself to the tallest card instead of
    /// estimating a height. That is also what keeps the strip from jumping: nothing is guessed and then corrected.</para>
    /// <para>The shelf builds its OWN header row — <c>[header, spacer, pips, chevrons]</c> — so the header passed here is just the title and the count, and the
    /// pager lands at the trailing edge.</para></summary>
    static Element VideoShelf(IReadOnlyList<AlbumVideoCard> videos)
    {
        var items = new AlbumVideoCard[videos.Count];
        for (int i = 0; i < items.Length; i++) items[i] = videos[i];
        return PagedShelf.Create(items, s_videoCard,
            header: VideoShelfHeader(items.Length),
            pager: ShelfPager.Chevrons | ShelfPager.Pips,
            minCardW: WinUiAlbumLayout.VideoCardMinW, maxCardW: WinUiAlbumLayout.VideoCardMaxW, gap: Spacing.M, headerGap: Spacing.M,
            snap: ShelfSnap.Page, edgeFade: R.Space.FadeRail,
            prevGlyph: Icons.ChevronLeft, nextGlyph: Icons.ChevronRight,
            lift: ShelfLift.None,   // the shared card hovers fill-only: no lift halo to reserve clearance for
            onInvoke: s_videoInvoke,   // the slot owns the click: the card's own Watch
            measured: true, keyOf: s_videoKey, maxItems: PageRules.VideoCap);
    }

    // Reference-stable: a shelf re-render must not rebuild its card/key delegates (PagedShelf re-pushes them as props).
    static readonly Func<AlbumVideoCard, int, float, Element> s_videoCard = static (v, _, w) => VideoShelfCard(v, w);
    static readonly Func<AlbumVideoCard, int, string> s_videoKey = static (v, _) => v.Key;
    static readonly Action<AlbumVideoCard, int> s_videoInvoke = static (v, _) => v.Watch();

    /// <summary>The shelf's title and count. The shelf's own row supplies the spacer and the pager after it.</summary>
    static Element VideoShelfHeader(int count) => new BoxEl
    {
        Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, MinWidth = 0f,
        Children =
        [
            R.Type.RailHeader(Loc.Get(Strings.Artist.MusicVideos))
                with { MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
            R.Type.DenseTitle(count.ToString(CultureInfo.CurrentCulture)) with
            {
                Color = Tok.TextTertiary, MaxLines = 1, Shrink = 0f,
            },
        ],
    };

    /// <summary>One shelf cell: the shared <see cref="Shape.Video"/> surface — the video's own still fitted 16:9 to the card width the shelf hands it, the
    /// real now-playing overlay (FAB at rest), its title and its duration as the caption, the track's menu behind the corner "…" and the right-click, the
    /// track's drag, the hand cursor and the focus stop. (No explicit key: the shelf keys each card through <c>keyOf</c>.)</summary>
    static Element VideoShelfCard(AlbumVideoCard v, float width)
        => Controls.Surface(new Controls.CardData(v.Uri, v.Title, null, v.Thumb, v.Watch, v.Watch, Drag: Drag.Source(v.Drag))
        {
            CoverAspect = WinUiAlbumLayout.VideoAspect,
            Caption = v.Duration,
            Menu = v.Menu,
        }, Shape.Video, width);

    // ══ 3. THE STACK ════════════════════════════════════════════════════════════════════════════════════════════════════

    static readonly SurfaceShape s_gridShape = Shape.Shelf(captionLines: 2);

    /// <summary>The registered template of <see cref="ViewKeys.AlbumTrailStack"/>: a section header (Subtitle, with "Show all N" in the accent on its line) over the
    /// covers as a grid of cards, 2 columns 16 apart in the docked aside (W-Album-Huge: "More by"), 150 to 200 wide 12 apart under the list; merch listings stay
    /// rows. "Show all N" lengthens it IN PLACE (the new height reveals) and is one-way.</summary>
    public static Element StackTemplate(AlbumTrailStackProps p, in ViewContext ctx)
    {
        bool aside = ctx.Hooks.UseContext(s_inAside);
        var cards = new List<TrailCardData>(p.Rows.Count);
        var rows = new List<Element>(2);
        for (int i = 0; i < p.Rows.Count; i++)
        {
            var row = p.Rows[i];
            if (row.Kind == TrailRowKind.Card) cards.Add(row.Card!);
            else if (row.Kind == TrailRowKind.Merch) rows.Add(MerchRow(row.Merch!));
        }
        var body = new List<Element>(2);
        if (cards.Count > 0)
            body.Add(Responsive.Of("album:stack:" + p.Title, w => CardGrid(cards, w, aside), fallback: aside ? WinUiDetailRules.AsideWidth : WinUiDetailRules.ShelfMaxCard));
        body.AddRange(rows);

        Element title = R.Type.RailHeader(p.Title) with
        {
            Grow = 1f, MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
        };
        Element header = new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, MinWidth = 0f,
            Children = p.Count > p.Shown
                ? [title, HyperlinkButton.Create(Strings.Home.ShowAllCount(p.Count), p.Expand, size: ControlSize.Small)]
                : [title],
        };
        return new BoxEl
        {
            Direction = 1, Gap = WinUiDetailRules.BandTitleGap, Grow = 1f, AlignSelf = FlexAlign.Stretch,
            // "Show all" lengthens the box in place: the new height reveals.
            Children = [header, new BoxEl { Direction = 1, Gap = WinUiDetailRules.StackRowGap, Animate = Design.Reveal.Resize, Children = body.ToArray() }],
        };
    }

    /// <summary>The cards in equal columns of the measured width: two in the aside, else as many as keep each between the shelf's 150 and 200. ONE grid of
    /// keyed cards whose column count is a live prop: a width that changes it re-flows the same cards, each sliding to its new cell (a line box per row
    /// re-mounted every card that changed rows).</summary>
    static Element CardGrid(IReadOnlyList<TrailCardData> cards, float width, bool aside)
    {
        float gap = aside ? WinUiDetailRules.MoreGap : WinUiDetailRules.ShelfGap;
        int columns = aside
            ? (int)WinUiDetailRules.MoreColumns
            : Math.Max(1, (int)MathF.Ceiling((width + gap) / (WinUiDetailRules.ShelfMaxCard + gap)));
        float cell = MathF.Max(1f, (width - (columns - 1) * gap) / columns);   // the track's width: the shelf shape sizes its cover from it
        var tracks = new TrackSize[columns];
        Array.Fill(tracks, TrackSize.Star());
        var cells = new Element[cards.Count];
        for (int i = 0; i < cards.Count; i++)
            cells[i] = Controls.Surface(CardOf(cards[i]), s_gridShape, cell) with { Key = cards[i].Key, Layout = WinUiDiscoveryMotion.Reflow };
        return new GridEl { Columns = tracks, ColGap = gap, RowGap = gap, Children = cells };
    }

    /// <summary>A merch listing: not a media row — nothing to play, and its call to action is the PRICE, trailing in accent ink ("Buy" when the wire gave
    /// none). With no shop url it is a listing, not a dead button: no scale, no role, no focus stop, no cursor, no click.</summary>
    static Element MerchRow(MerchRowData m)
    {
        bool live = m.Open is not null;
        return new BoxEl
        {
            Key = m.Key,
            Direction = 0, Height = WinUiAlbumLayout.MerchRowH, AlignItems = FlexAlign.Center, Gap = Spacing.M,
            Padding = new Edges4(Spacing.S, 0f, Spacing.S, 0f),
            Corners = Radii.CardAll,
            Fill = Tok.FillCardSecondary, HoverFill = Tok.FillCardDefault, PressedFill = Tok.FillSubtleTertiary,
            BorderWidth = 1f, BorderColor = Tok.StrokeCardDefault,
            HoverScale = R.Motion.ScaleSubtle.HoverIf(live), PressScale = R.Motion.ScaleSubtle.PressIf(live),
            Role = live ? AutomationRole.Button : AutomationRole.None,
            Focusable = live, Cursor = live ? CursorId.Hand : (CursorId?)null,
            OnClick = m.Open,
            Children =
            [
                Controls.Artwork(m.ImageUrl, WinUiAlbumLayout.MerchArt, WinUiAlbumLayout.MerchArt, Radii.Control),
                R.Type.TrackTitle(m.Name) with { Grow = 1f, Basis = 0f, MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
                new TextEl(m.Price.Length > 0 ? m.Price : Loc.Get(Strings.Artist.Buy))
                {
                    Size = WinUiAlbumLayout.MerchPriceSize, LineHeight = WinUiAlbumLayout.MerchPriceLine, Weight = 600, Shrink = 0f,
                    Color = Tok.AccentTextPrimary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
                },
            ],
        };
    }

    // ══ 4. THE SKELETON ═════════════════════════════════════════════════════════════════════════════════════════════════
    //
    // Video (when known), About (no header), Fans also like (header + a clipped row of circular cards), then the list-section blocks.

    static Element TrailingSkeleton(in PageRules.TrailingShape shape)
    {
        var sections = new List<Element>(3 + shape.RowBlocks);
        if (shape.Video) sections.Add(shape.VideoShelf ? VideoShelfSkeleton() : VideoSkeleton());
        if (shape.About) sections.Add(AboutSkeleton());
        if (shape.Fans) sections.Add(SectionSkeleton(FansSkeleton()));
        for (int i = 0; i < shape.RowBlocks; i++) sections.Add(SectionSkeleton(RowsSkeleton()));
        return new BoxEl { Direction = 1, AlignSelf = FlexAlign.Stretch, Children = sections.ToArray() };
    }

    static BoxEl Bone(float w, float h, float radius = WinUiAlbumLayout.BoneRadius)
        => new() { Width = w, Height = h, Shrink = 0f, Corners = CornerRadius4.All(radius), Fill = Tok.FillSubtleSecondary };

    /// <summary>A text-column bone: up to <paramref name="maxW"/> wide, narrower when the column is (a narrow list column must not push the bar past the
    /// card).</summary>
    static BoxEl TextBone(float maxW, float h)
        => new() { MaxWidth = maxW, Height = h, AlignSelf = FlexAlign.Stretch, Corners = CornerRadius4.All(WinUiAlbumLayout.BoneRadius), Fill = Tok.FillSubtleSecondary };

    /// <summary>The single-video hero's face: a 200×116 thumb beside three bars, under the section's own pad (no bottom).</summary>
    static Element VideoSkeleton() => new BoxEl
    {
        Direction = 1, AlignSelf = FlexAlign.Stretch, Padding = new Edges4(Spacing.L, Spacing.XL, Spacing.L, 0f),
        Children =
        [
            new BoxEl
            {
                Direction = 0, Gap = Spacing.L, AlignItems = FlexAlign.Center,
                Padding = new Edges4(Spacing.M, Spacing.M, Spacing.L, Spacing.M),
                Corners = CornerRadius4.All(Radii.Card), Fill = Tok.FillCardDefault, ClipToBounds = true,
                Children =
                [
                    Bone(PageRules.SkelVideoThumbW, PageRules.SkelVideoThumbH, Radii.Control),
                    new BoxEl
                    {
                        Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Gap = Spacing.S,
                        Children =
                        [
                            TextBone(WinUiAlbumLayout.SkelEyebrowW, WinUiAlbumLayout.SkelEyebrowH),
                            TextBone(WinUiAlbumLayout.SkelTitleW, WinUiAlbumLayout.SkelTitleH),
                            TextBone(WinUiAlbumLayout.SkelMetaW, WinUiAlbumLayout.SkelEyebrowH),
                        ],
                    },
                ],
            },
        ],
    };

    /// <summary>Two or more videos load as the shelf (<see cref="VideoShelf"/>), not the single hero: the shelf's header row (title bar left, the pager's 32 DIP
    /// right), then one clipped row of 16:9 cards at the shelf's narrowest card width (<see cref="WinUiAlbumLayout.VideoCardMinW"/>), under the section's
    /// own pad (no bottom).</summary>
    static Element VideoShelfSkeleton()
    {
        var cards = new Element[PageRules.SkelVideoShelfCards];
        var seed = Controls.CardData.Seed with { CoverAspect = WinUiAlbumLayout.VideoAspect };
        for (int i = 0; i < cards.Length; i++) cards[i] = Controls.Surface(seed, Shape.Video, WinUiAlbumLayout.VideoCardMinW);
        return new BoxEl
        {
            Direction = 1, AlignSelf = FlexAlign.Stretch, Gap = PageRules.SkelVideoShelfGap,
            Padding = new Edges4(Spacing.L, Spacing.XL, Spacing.L, 0f),
            Children =
            [
                new BoxEl
                {
                    Direction = 0, AlignItems = FlexAlign.Center, Height = PageRules.SkelVideoShelfHeaderH,
                    Children = [Bone(WinUiAlbumLayout.SkelHeaderBarW, PageRules.SkelHeaderBarH)],
                },
                new BoxEl { Direction = 0, Gap = Spacing.M, ClipToBounds = true, Children = cards },
            ],
        };
    }

    /// <summary>"About the artist": the card has no header — an 84 circle, two bars and the Follow cell, in the page row layout (<c>Controls.PageAbout</c>: the
    /// link cell carries no right padding, the Follow cell its own L on both sides).</summary>
    static Element AboutSkeleton() => new BoxEl
    {
        Direction = 1, AlignSelf = FlexAlign.Stretch, Padding = SectionPad,
        Children =
        [
            new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Height = PageRules.SkelAboutH,
                Corners = CornerRadius4.All(Radii.Card), Fill = Tok.FillCardDefault, ClipToBounds = true,
                Children =
                [
                    new BoxEl
                    {
                        Direction = 0, Gap = Spacing.L, AlignItems = FlexAlign.Center, Grow = 1f, Basis = 0f, MinWidth = 0f,
                        Padding = new Edges4(Spacing.L, Spacing.M, 0f, Spacing.M),
                        Children =
                        [
                            Bone(PageRules.SkelAboutPortrait, PageRules.SkelAboutPortrait, PageRules.SkelAboutPortrait / 2f),
                            new BoxEl
                            {
                                Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Gap = Spacing.S,
                                Children = [TextBone(WinUiAlbumLayout.SkelAboutNameW, WinUiAlbumLayout.SkelAboutNameH),
                                            TextBone(WinUiAlbumLayout.SkelAboutBioW, WinUiAlbumLayout.SkelEyebrowH)],
                            },
                        ],
                    },
                    new BoxEl
                    {
                        Shrink = 0f, Padding = new Edges4(Spacing.L, 0f, Spacing.L, 0f),
                        Children = [Bone(WinUiAlbumLayout.SkelFollowW, WinUiAlbumLayout.SkelFollowH, WinUiAlbumLayout.SkelFollowRadius)],
                    },
                ],
            },
        ],
    };

    /// <summary>"Fans also like": the real row's seed face — circular 148-wide shelf cards in one clipped row.</summary>
    static Element FansSkeleton()
    {
        var cards = new Element[PageRules.FansCap];
        var seed = Controls.CardData.Seed with { Circular = true };
        for (int i = 0; i < cards.Length; i++) cards[i] = Controls.Surface(seed, s_fanShape, PageRules.FanCardW);
        return new BoxEl { Direction = 0, Gap = Spacing.M, ClipToBounds = true, Children = cards };
    }

    /// <summary>The rows block: the SEED face of the real rows' own shape (<see cref="Shape.RowTileStill"/>), which is as tall as the live row (its 64 floor,
    /// pinned by a fact) because every line keeps its box.</summary>
    static Element RowsSkeleton()
    {
        var rows = new Element[PageRules.SkelRows];
        for (int i = 0; i < rows.Length; i++) rows[i] = Controls.Surface(Controls.CardData.Seed, Shape.RowTileStill);
        return new BoxEl { Direction = 1, Gap = PageRules.SkelRowGap, Children = rows };
    }

    // SectionPad's vertical sum is PageRules.SkelSectionPadV; the gap is PageRules.SkelSectionGap; the header line box is PageRules.SkelHeaderH with its
    // 160×18 bone centred in it.
    static Element SectionSkeleton(Element body) => new BoxEl
    {
        Direction = 1, Gap = PageRules.SkelSectionGap, AlignSelf = FlexAlign.Stretch, Padding = SectionPad,
        Children =
        [
            new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Height = PageRules.SkelHeaderH,
                Children = [Bone(WinUiAlbumLayout.SkelHeaderBarW, PageRules.SkelHeaderBarH)],
            },
            body,
        ],
    };
}
