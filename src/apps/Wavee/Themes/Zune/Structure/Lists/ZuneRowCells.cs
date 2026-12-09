// ── Themes/Zune/Structure/Lists/ZuneRowCells.cs — Zune's track-row cells and the eager grid (themes plan 6.3; P5 Z3) ───────────────
//
// The ONE-SHOT row the eager lists build (Home's top tracks, the library reader's blocks, Recents, the album drawer's rows) and the cells
// Zune's rows share, drawn from Z-State-Rows, Z-Album and Z-Artist:
//
//   #        the track number in the Numeral role (22·300, tertiary): an album's rows read as a numbered list (Z-Album). The playing row
//            trades it for the accent bars (`Controls.Equalizer`, keyed "zune.row.now" so a test can find the playing row); a buffering row
//            for the ring; on ROW hover the play / pause glyph fades in over it (no hover play for a withheld row).
//   heart    filled in the accent when liked, the outline in the secondary ink when not, revealed on row hover (Z-State-Rows: "hover · ♡ and
//            ⋯ replace the time"), popping on a like edge.
//   title    the TrackTitle role (15/20, regular: Zune's titles never bold), the accent on the playing row; a video's film glyph after it.
//   subline  the TrackMeta role (13/18): [E] · the linked artists · the album, accent on the playing row.
//   factual  every number, album, adder, date, plays and time in the DenseMeta role (13/18), the secondary ink, the accent on the playing row.
//
// WHAT THE CORE KEEPS. The state a cell reflects (`Track.StateOf`, the like edge, `Track.LikedNow`), the data helpers (`Track.ContainerOf`,
// `NowUnix`, `AddedByLabel`, `DeckPlaying`), the navigation (`GoToArtistAt`, `GoToContainer`) and the lane wrappers (`Track.RowCenterCell`,
// `RowLeftCell`, `RowEndCell`, `MoreCell`). Track.RowState.OnThisPc is drawn as the ring that leads the subline (`OnThisPcMark`); an offline session dims a row it cannot reach (Z9).
//
// Every reveal (`HoverOpacity`) sits on a NON-interactive wrapper so it inherits the row's hover; every in-row affordance sets
// `BlocksDragArm`. Numbers are `Rules\ZuneListRules.cs` (WVTH003).

using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Signals;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.Zune;

using Wavee.Themes.Common;

using CellKey = global::Wavee.Track.CellKey;
using ColumnSet = global::Wavee.Track.ColumnSet;
using Format = global::Wavee.Track.Format;
using GridOptions = global::Wavee.Track.GridOptions;
using RowMetrics = global::Wavee.Track.RowMetrics;
using RowState = global::Wavee.Track.RowState;

/// <summary>Zune's eager grid and the track-row cells it is made of.</summary>
internal static class ZuneRowCells
{
    /// <summary>The key of the playing row's bars (Z-State-Rows: "playing · accent ink and bars, no plate").</summary>
    public const string NowKey = "zune.row.now";

    /// <summary>The one accent Zune's rows speak in (the style's swatch, never the OS ramp).</summary>
    public static readonly Func<ColorF> Accent = static () => R.Ink.AccentDecor;

    // ══ THE EAGER GRID ═══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The eager row: the lanes of <paramref name="set"/> over <paramref name="tracks"/>, every cell keyed with <see cref="CellKey"/>,
    /// every wrapper <c>MinWidth = 0</c> + clipped so a squeezed lane yields. A set that reserves the Actions / Expand lane always gets a cell
    /// there, so the cell count equals the track count.</summary>
    public static Element Grid(Track t, int displayIndex, in RowState st, in ColumnSet set, TrackSize[] tracks,
                               float rowH, Element title, in GridOptions o)
    {
        long now = o.NowUnixSeconds > 0 ? o.NowUnixSeconds : Track.NowUnix;
        bool unplayable = t.NotYetOut(now) || t.Unplayable();
        bool gone = !unplayable && Track.OfflineGone(t, st.OnThisPc);   // the session is down and the audio is not on this PC
        bool withheld = unplayable || gone;
        Track d = t.ForDisplay;
        bool isNow = st.IsNow;
        ColorF accent = R.Ink.AccentDecor;
        ColorF secondary = ZuneListRules.RowInk(isNow, accent, Tok.TextSecondary);
        float art = o.Art > 0f ? o.Art : RowMetrics.ThumbSize;
        bool artistInTitle = o.ShowTrackArtist && !set.Artist;
        bool badge = o.ShowListBadges && d.IsExplicit;

        var cells = new Element[Track.CellCount(in set)];
        int i = 0;

        if (!set.IndexHidden)
            cells[i++] = NumberCell(displayIndex, in st, withheld ? null : o.OnPlay, o.HoverPaused, o.ChartStatus, CellKey.Num);
        if (set.Heart)
            cells[i++] = Track.RowCenterCell(HeartReveal(Heart(st.Saved, o.OnLike, o.LikePop), LikedNow(t)), CellKey.Heart);
        if (set.Thumb)
            cells[i++] = Track.RowCenterCell(Controls.Artwork(Track.RowArtUrl(d), art, art, R.Shape.Cover,
                                                        decodePx: Track.RowArtDecodePx), CellKey.Art);

        // The "on this PC" ring leads a subline that has words; alone it rides the title line, so the row keeps one line (V15: ragged 42 / 50 rows).
        // The 14 slot's first claim is the row's own actions waiting or failed (offline plan 10.5); it rides where the ring would.
        SyncMark sync = SyncUi.MarkOf(t);
        DownloadMark download = OfflineUi.MarkOf(t, st.OnThisPc);   // M5: the download mark (stored, moving, waiting, paused, failed, the cache's ring)
        // The Compact row form has no time lane (RowMetrics.ShowDuration): a download that needs attention says "failed" at the end of the subline
        // instead, in critical ink, as the bound table's Compact row does (InlineFailed); the mark then leads that subline, never rides alone.
        bool inlineFailed = !withheld && download == DownloadMark.Attention && !RowMetrics.ShowDuration(in set);
        bool showMeta = artistInTitle || o.ShowAlbumInMeta || badge || inlineFailed;
        bool cached = st.OnThisPc;
        bool loneRing = (download != DownloadMark.None || sync != SyncMark.None) && !inlineFailed && !(showMeta && MetadataSpeaks(d, artistInTitle, o.ShowAlbumInMeta, badge));
        Element titleLine = t.HasVideo || loneRing ? TitleWithMarks(title, isNow, t.HasVideo, loneRing, secondary, loneRing ? SyncMarkOrRing(t, sync, secondary, cached) : null) : title;
        cells[i++] = new BoxEl
        {
            Key = CellKey.Title, Direction = 0, AlignItems = FlexAlign.Center, MinWidth = 0f, ClipToBounds = true,
            Children =
            [
                new BoxEl
                {
                    Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f,
                    Children = showMeta && !loneRing ? [titleLine, MetadataLine(d, artistInTitle, o.ShowAlbumInMeta, badge, secondary, cached, sync, download, inlineFailed)] : [titleLine],
                },
            ],
        };

        if (set.Artist) cells[i++] = Track.RowLeftCell(ArtistLinks(d, secondary), CellKey.Artist);
        if (set.Album) cells[i++] = Track.RowLeftCell(AlbumLink(d, secondary), CellKey.Album);
        if (set.By) cells[i++] = Track.RowLeftCell(Factual(AddedByName(o.AddedBy), secondary, fill: true), CellKey.By);
        if (set.Date) cells[i++] = Track.RowLeftCell(Factual(Format.DateAddedLabel(o.AddedAt, now), secondary, fill: true), CellKey.Date);
        if (set.Plays)
            cells[i++] = Track.RowEndCell(Factual(withheld || t.PlayCount == 0 ? Format.Dash : Format.PlaysLabel(t.PlayCount),
                                                  ZuneListRules.RowInk(isNow, accent, Tok.TextTertiary)), CellKey.Plays);
        if (RowMetrics.ShowTempo(in set)) cells[i++] = Track.RowEndCell(TempoCell(t, isNow ? accent : null), CellKey.Tempo);
        if (RowMetrics.ShowHeartTrailing(in set))
            cells[i++] = Track.RowControlCell(HeartReveal(Heart(st.Saved, o.OnLike, o.LikePop), LikedNow(t)), CellKey.HeartTrailing);

        if (RowMetrics.ShowDuration(in set))
        {
            string durationText = gone ? Track.OfflineReason(t) : Track.DurationLabel(t, now);
            // A withheld row's reason takes the column gap before the lane too (CommonReasonLane), in an unclipped time cell.
            cells[i++] = withheld
                ? CommonReasonLane.TimeCell(CommonReasonLane.Bleed(ToolTip.Wrap(Reason(durationText), Track.WithheldReason(t, now) ?? Loc.Get(Strings.Track.NotOnThisPcReason)),
                                                                   RowMetrics.ColGapFor(set.Tier)))
                : Track.RowEndCell(
                    // A download that needs attention says "failed" in the lane, in critical ink (visuals concept section 2); the mark says which.
                    download == DownloadMark.Attention ? FailedLane()
                    : Factual(durationText, secondary), CellKey.Duration);
        }

        if (set.Actions)
            cells[i++] = o.ActionsCell is { } actions ? Keyed(actions, CellKey.More) : Track.RowCenterCell(new BoxEl(), CellKey.More);
        if (set.Expand)
            cells[i++] = o.ExpandCell is { } expand ? Keyed(expand, CellKey.Expand) : Track.RowCenterCell(new BoxEl(), CellKey.Expand);

        // Zune's rows are full-width plates (no inset): the grid pays the whole gutter.
        float padX = RowMetrics.PadXFor(set.Tier);
        var grid = new GridEl
        {
            Columns = tracks, ColGap = RowMetrics.ColGapFor(set.Tier), RowHeight = rowH, Grow = 1f,
            Padding = new Edges4(padX, 0f, padX, 0f),
            Children = cells,
        };
        // The whole row steps back (Z-State-Rows); the grid has no opacity, so a withheld row (a rare, static fact) wraps it in one box.
        return withheld
            ? new BoxEl { Direction = 0, Grow = 1f, AlignItems = FlexAlign.Stretch, MinWidth = 0f, Opacity = Track.RowNotYetOutOpacity, Children = [grid] }
            : grid;
    }

    /// <summary>The eager title: one plain ellipsis run in the TrackTitle role, the accent on the playing row.</summary>
    public static TextEl TitleCell(Track t, bool isNow)
        => R.Type.TrackTitle(t.ForDisplay.Title) with
        {
            Color = ZuneListRules.RowInk(isNow, R.Ink.AccentDecor, Tok.TextPrimary),
            Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
        };

    // ══ THE CELLS ════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The # cell: buffering → the ring; playing → the accent bars (keyed <see cref="NowKey"/>); otherwise the number in the Numeral
    /// role with the chart mark beside it. On ROW hover the rest layer fades out and the play / pause glyph fades in; a null
    /// <paramref name="onPlay"/> (a withheld row, a skeleton) reveals nothing.</summary>
    public static Element NumberCell(int displayIndex, in RowState st, Action? onPlay, IReadSignal<bool>? hoverPaused, byte chartStatus,
                                     string? key = null, bool large = false)
    {
        ColorF accent = R.Ink.AccentDecor;
        Element rest;
        if (st.IsBuffering) rest = Track.Spinner();
        else if (st.IsNow)
            rest = new BoxEl
            {
                Key = NowKey, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                Children = [Controls.Equalizer(Track.DeckPlaying, Accent, Track.RowEqualizerHeight, hoverPaused)],
            };
        else
        {
            TextEl number = (large ? R.Type.NumeralLarge(RowNumberLabel(displayIndex + 1)) : R.Type.Numeral(RowNumberLabel(displayIndex + 1)))
                with { Color = Tok.TextTertiary, MaxLines = 1, Wrap = TextWrap.NoWrap };
            rest = ChartGlyph(chartStatus) is { } glyph
                ? new BoxEl { Direction = 0, Gap = ZuneListRules.NumberGap, AlignItems = FlexAlign.Center, Children = [number, glyph] }
                : number;
        }

        bool reveal = st.IsBuffering || onPlay is not null;
        var restLayer = new BoxEl
        {
            Grow = 1f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            HoverOpacity = reveal ? 0f : float.NaN,
            Children = [rest],
        };
        if (!reveal)
            return new BoxEl { Key = key, ZStack = true, MinWidth = 0f, ClipToBounds = true, Children = [restLayer] };

        Element transport = st.IsBuffering
            ? Track.Spinner()
            : new BoxEl
            {
                Width = Track.RowTransportBox, Height = Track.RowTransportBox, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                PressScale = R.Motion.ScaleEmphatic.Press,
                Children = [Icon(st.IsNow && st.IsPlaying ? Icons.Pause : Icons.Play, ZuneListRules.TransportGlyph,
                                 st.IsNow ? accent : Tok.TextPrimary)],
            };
        Element revealed = onPlay is null
            ? transport
            : new BoxEl
            {
                Grow = 1f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                OnClick = onPlay, Cursor = CursorId.Hand, Role = AutomationRole.Button, BlocksDragArm = true,
                Children = [transport],
            };
        return new BoxEl
        {
            Key = key, ZStack = true, MinWidth = 0f, ClipToBounds = true,
            Children =
            [
                restLayer,
                new BoxEl
                {
                    Direction = 0, Grow = 1f, AlignItems = onPlay is null ? FlexAlign.Center : FlexAlign.Stretch,
                    Justify = FlexJustify.Center, Opacity = 0f, HoverOpacity = 1f,
                    Children = [revealed],
                },
            ],
        };
    }

    const byte ChartUp = 2, ChartDown = 3, ChartNew = 4;

    /// <summary>The chart movement beside the number: up / down / "new" / nothing for Equal and Unknown (never a guessed arrow).</summary>
    static Element? ChartGlyph(byte status) => status switch
    {
        ChartUp => ChartMark("▲", Tok.SystemFillSuccess),
        ChartDown => ChartMark("▼", Tok.SystemFillCritical),
        ChartNew => ChartMark(Loc.Get(Track.LocChartNew), Tok.SystemFillSuccess),
        _ => null,
    };

    static TextEl ChartMark(string text, ColorF ink) => new(text)
    {
        Size = ZuneListRules.ChartMarkSize, LineHeight = ZuneListRules.ChartMarkLine, Weight = 700, Color = ink,
    };

    static string?[] s_rowNumberLabels = new string?[256];

    /// <summary>The row number as text, formatted ONCE per value for the life of the process (a recycle never formats a number).</summary>
    internal static string RowNumberLabel(int n)
    {
        if (n < 0) return "";
        if (n >= s_rowNumberLabels.Length)
        {
            if (n >= 1 << 16) return n.ToString(CultureInfo.InvariantCulture);
            int size = s_rowNumberLabels.Length;
            while (size <= n) size *= 2;
            Array.Resize(ref s_rowNumberLabels, size);
        }
        return s_rowNumberLabels[n] ??= n.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The row's heart: filled in the accent when liked, the outline in the secondary ink when not. <paramref name="pop"/> is the
    /// caller's like EDGE (the glyph mounts with the pop spring once); a null <paramref name="onLike"/> is a static, inert heart.</summary>
    public static Element Heart(bool saved, Action? onLike, bool pop)
        => new BoxEl
        {
            Width = RowMetrics.HeartCol, Height = RowMetrics.HeartCol,
            AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Corners = Radii.Circle(RowMetrics.HeartCol),
            Cursor = onLike is null ? null : CursorId.Hand, OnClick = onLike,
            Role = onLike is null ? AutomationRole.None : AutomationRole.Button,
            BlocksDragArm = true,
            Children =
            [
                new BoxEl
                {
                    Key = saved ? "hg:on" : "hg:off",
                    Animate = pop && saved ? ZuneListRules.HeartPop : null,
                    Children = [Icon(saved ? Icons.HeartFill : Icons.Heart, ZuneListRules.HeartGlyph, saved ? R.Ink.AccentAction : Tok.TextSecondary)],
                },
            ],
        }.Interactive(Interaction.Subtle);

    /// <summary>The heart's row reveal: rest opacity 1 while <paramref name="shown"/> holds (a liked row, or the focused one), 0 otherwise;
    /// 1 on ROW hover. The reveal rides a non-interactive wrapper, so it follows the row's hover.</summary>
    internal static Element HeartReveal(Element heart, Func<bool> shown) => new BoxEl
    {
        Grow = 1f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
        Opacity = Prop.Of(() => shown() ? 1f : 0f), HoverOpacity = 1f,
        Children = [heart],
    };

    static Func<bool> LikedNow(Track t)
    {
        var track = t;
        return () => Track.LikedNow(track);
    }

    /// <summary>A title with its marks: the title, then the film glyph (a video) and the "on this PC" ring (when no subline carries it) right after
    /// it (the title yields first).</summary>
    static Element TitleWithMarks(Element title, bool isNow, bool video, bool onThisPc, ColorF ink, Element? mark = null)
    {
        var kids = new List<Element>(3) { new BoxEl { Direction = 0, Shrink = 1f, MinWidth = 0f, ClipToBounds = true, Children = [title] } };
        if (video) kids.Add(Icon(Icons.Movie, ZuneListRules.FilmGlyph, ZuneListRules.RowInk(isNow, R.Ink.AccentDecor, Tok.TextTertiary)) with { Shrink = 0f });
        if (onThisPc && mark is not null) kids.Add(mark);
        return new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.XS, MinWidth = 0f, ClipToBounds = true,
            Children = kids.ToArray(),
        };
    }

    /// <summary>Does <see cref="MetadataLine"/> have something besides the ring to show (the episode eyebrow, the explicit mark, a linked artist or
    /// album)?</summary>
    static bool MetadataSpeaks(Track t, bool showArtists, bool showAlbum, bool explicitBadge)
        => t.IsPodcast || explicitBadge || (showArtists && t.DisplayArtistCount > 0) || (showAlbum && Track.ContainerOf(t).Name.Length > 0);

    /// <summary>The subline: [EPISODE] · [E] · the linked artists · the album, one ellipsized run whose artist and album parts are links.
    /// <paramref name="failed"/> (a row with no time lane whose download needs attention) closes it with " · failed" in critical ink, held whole while the
    /// run before it ellipsizes.</summary>
    public static Element MetadataLine(Track t, bool showArtists, bool showAlbum, bool explicitBadge, ColorF ink, bool onThisPc = false, SyncMark sync = SyncMark.None,
        DownloadMark download = DownloadMark.None, bool failed = false)
    {
        bool episode = t.IsPodcast;
        int artistCount = showArtists ? t.DisplayArtistCount : 0;
        var container = Track.ContainerOf(t);
        bool album = (showAlbum || episode) && container.Name.Length > 0;
        TextSpan[]? spans = Track.BuildLinkSpans(t, artistCount, album ? container : default);

        var kids = new List<Element>(5);
        if (episode)
            kids.Add(R.Type.Eyebrow(Loc.Get(Strings.Detail.Badge.Episode)) with { Color = Tok.TextTertiary, Shrink = 0f, MaxLines = 1 });
        if (sync != SyncMark.None || download != DownloadMark.None) kids.Add(SyncMarkOrRing(t, sync, ink, onThisPc));
        if (explicitBadge) kids.Add(ExplicitMark());
        if (spans is not null)
        {
            var meta = R.Type.TrackMeta("");
            kids.Add(new SpanTextEl(spans)
            {
                Size = meta.Size, LineHeight = meta.LineHeight, Color = ink,
                Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MaxLines = 1,
                Grow = failed ? 0f : 1f, Basis = failed ? float.NaN : 0f, Shrink = 1f, MinWidth = 0f,   // with "Failed" after it the run hugs its words, so the word follows them
                OnSpanClick = Track.LinkClick(t, artistCount, album),
            });
        }
        if (failed)
        {
            var meta = R.Type.TrackMeta("");
            string word = Loc.Get(Strings.Downloads.Mark.Failed);
            kids.Add(ToolTip.Wrap(new TextEl(spans is null ? word : ZuneListRules.InlineDurationLead + word)
            {
                Size = meta.Size, LineHeight = meta.LineHeight, Case = R.Case.For(LabelKind.Label), Color = Prop.Of(static () => Tok.SystemFillCritical),
                Wrap = TextWrap.NoWrap, MaxLines = 1, Shrink = 0f,
                Margin = spans is null ? default : new Edges4(-ZuneListRules.MetaGap, 0f, 0f, 0f),   // the lead's " · " is the gap
            }, Loc.Get(Strings.Downloads.Mark.Attention)));
        }
        return new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = ZuneListRules.MetaGap, MinWidth = 0f, ClipToBounds = true,
            Children = kids.ToArray(),
        };
    }

    /// <summary>What the 14 slot holds (offline plan 10.5): a failed sync, then a pending one, then the download mark (M5: every state, the cache's ring
    /// among them; <paramref name="cached"/> is the row's "on this PC" fact).</summary>
    static Element SyncMarkOrRing(Track t, SyncMark sync, ColorF ink, bool cached)
    {
        if (sync != SyncMark.None) return SyncMarkGlyph(sync, ink, SyncUi.MarkTip(t));
        EntityId id = t.Id;
        return Common.CommonDownloadsMarks.Row(() => id, () => cached, static () => false, ZuneListRules.DownloadMark, ink, ZuneListRules.OnPcAfter);
    }

    /// <summary>A sync mark in the 14 slot: the pending glyph in the line's ink ("Waiting to sync"), or the caution glyph in the caution ink
    /// ("Didn't sync · {reason}").</summary>
    internal static Element SyncMarkGlyph(SyncMark mark, Prop<ColorF> ink, string tip) => ToolTip.Wrap(new BoxEl
    {
        Width = ZuneListRules.OnPcMark, Height = ZuneListRules.OnPcMark, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
        Margin = new Edges4(0f, 0f, ZuneListRules.OnPcAfter, 0f),
        Children = [Icon(mark == SyncMark.Failed ? Icons.Warning : Icons.Refresh, ZuneListRules.SyncGlyph) with { Color = mark == SyncMark.Failed ? Tok.SystemFillCaution : ink }],
    }, tip);

    /// <summary>The bound table's sync marks: both glyphs in the one 14 slot, each shown by its own bound flip, the tooltip bound;
    /// <paramref name="where"/> says whether this slot (the title line's or the subline's) is the one the row uses.</summary>
    internal static Element[] SyncMarkBound(Track.BoundRow r, Prop<ColorF> ink, Func<bool> where)
    {
        // Each glyph's flip rides a plain box around its tooltip host: a hidden glyph then leaves the line's flow and costs no gap (a flip inside
        // the bound tooltip's host still did: 8 DIP before every row's artists).
        Prop<string?> tip = Prop.Of<string?>(() => SyncUi.MarkTip(r.P.Track));
        return
        [
            SyncSlot(Prop.Of(() => SyncUi.MarkOf(r.P.Track) == SyncMark.Pending && where()), ToolTip.Wrap(new BoxEl
            {
                Width = ZuneListRules.OnPcMark, Height = ZuneListRules.OnPcMark, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                Margin = new Edges4(0f, 0f, ZuneListRules.OnPcAfter, 0f),
                Children = [Icon(Icons.Refresh, ZuneListRules.SyncGlyph) with { Color = ink }],
            }, tip)),
            SyncSlot(Prop.Of(() => SyncUi.MarkOf(r.P.Track) == SyncMark.Failed && where()), ToolTip.Wrap(new BoxEl
            {
                Width = ZuneListRules.OnPcMark, Height = ZuneListRules.OnPcMark, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                Margin = new Edges4(0f, 0f, ZuneListRules.OnPcAfter, 0f),
                Children = [Icon(Icons.Warning, ZuneListRules.SyncGlyph) with { Color = Tok.SystemFillCaution }],
            }, tip)),
        ];
    }

    static BoxEl SyncSlot(Prop<bool> visible, Element glyph) => new() { Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f, Visible = visible, Children = [glyph] };

    /// <summary>The square "E" (Zune squares every plate).</summary>
    internal static BoxEl ExplicitMark() => new()
    {
        Width = ZuneListRules.ExplicitBox, Height = ZuneListRules.ExplicitBox, Shrink = 0f,
        AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Fill = Tok.TextTertiary,
        Children = [new TextEl("E") { Size = ZuneListRules.ExplicitType, Weight = 700, Color = Tok.TextInverse }],
    };

    /// <summary>The artist lane: one ellipsized run of per-artist links.</summary>
    static Element ArtistLinks(Track t, ColorF ink)
    {
        var meta = R.Type.DenseMeta("");
        return Track.ArtistLinks(t, meta.Size, meta.LineHeight, ink);
    }

    /// <summary>The album lane as one link; a name-less ref states the absence with the em dash and stays clickable whenever a uri exists.</summary>
    static Element AlbumLink(Track t, ColorF ink)
    {
        var container = Track.ContainerOf(t);
        bool named = container.Name.Length > 0;
        bool link = container.Uri.IsValid;
        var track = t;
        var meta = R.Type.DenseMeta("");
        return new SpanTextEl(new[] { new TextSpan(named ? container.Name : Format.Dash, IsLink: link) })
        {
            Size = meta.Size, LineHeight = meta.LineHeight, Color = named ? ink : Tok.TextTertiary,
            Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MaxLines = 1,
            Grow = 1f, Basis = 0f, MinWidth = 0f,
            OnSpanClick = link ? (Action<int>)(_ => Track.GoToContainer(track)) : null,
        };
    }

    /// <summary>The Added-by name once identity is known, else nothing (never a uri fragment).</summary>
    static string AddedByName(User by) => by.Slot > 0 && by.Knows(UserFields.Identity) ? Track.AddedByLabel(by) : "";

    /// <summary>"[swatch] 101.5 · 8B", empty until the audio facts land.</summary>
    static Element TempoCell(Track t, ColorF? ink)
    {
        if (!t.Knows(TrackFields.Audio) || t.Tempo == 0) return new BoxEl();
        string? key = Format.CamelotLabel(t.Camelot) ?? Format.KeyLabel(t.Key);
        var parts = new List<Element>(4);
        if (t.CamelotColor != 0)
            parts.Add(new BoxEl
            {
                Width = ZuneListRules.TempoDot, Height = ZuneListRules.TempoDot, Opacity = ZuneListRules.TempoDotOpacity,
                Fill = R.Ink.DataDot(t.CamelotColor), AlignSelf = FlexAlign.Center,
            });
        parts.Add(Factual(Format.TempoLabel(t.Tempo), ink ?? Tok.TextSecondary));
        if (key is not null)
        {
            parts.Add(Factual("·", ink ?? Tok.TextTertiary));
            parts.Add(Factual(key, ink ?? Tok.TextTertiary));
        }
        return new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.XS, Children = parts.ToArray() };
    }

    /// <summary>A withheld row's short reason in the time lane, broken balanced over two lines (<see cref="CommonReasonLane.Break"/>).</summary>
    static TextEl Reason(string text) => ReasonStyle with { Text = CommonReasonLane.Break(text, ReasonStyle) };

    /// <summary>The reason's rung (Z-State-Rows: 11, the dense meta line height, tertiary, end-aligned, at most two lines; never shrunk). Shared with the
    /// bound table.</summary>
    internal static TextEl ReasonStyle => new("")
    {
        Size = ZuneListRules.ReasonSize, LineHeight = R.Type.DenseMeta("").LineHeight,
        Color = Tok.TextTertiary, Wrap = TextWrap.Wrap, MaxLines = 2, TextAlign = TextAlign.End, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f,   // a reason longer than the lane (offline: "Needs a connection") takes a second line, right-aligned, inside the row
    };

    /// <summary>The time lane of a row whose download needs attention: "failed" (the label case) at the reason rung in critical ink, "download failed"
    /// as its tooltip (visuals concept section 2: the lane speaks only for faults). Shared with the bound table.</summary>
    internal static Element FailedLane()
        => ToolTip.Wrap(new TextEl(Loc.Get(Strings.Downloads.Mark.Failed))
        {
            Size = ZuneListRules.ReasonSize, LineHeight = R.Type.DenseMeta("").LineHeight, Case = R.Case.For(LabelKind.Label),
            Color = Prop.Of(static () => Tok.SystemFillCritical), Wrap = TextWrap.NoWrap, MaxLines = 1, TextAlign = TextAlign.End, Trim = TextTrim.CharacterEllipsis,
            MinWidth = 0f, Shrink = 1f,
        }, Loc.Get(Strings.Downloads.Mark.Attention));

    /// <summary>The factual rung (DenseMeta 13/18) for every number, album, adder, date, plays, tempo and time.</summary>
    internal static TextEl Factual(string text, ColorF color, bool fill = false) => R.Type.DenseMeta(text) with
    {
        Color = color, Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
        Grow = fill ? 1f : 0f, Basis = fill ? 0f : float.NaN, MinWidth = 0f,
    };

    static Element Keyed(Element cell, string key) => cell.Key == key ? cell : cell with { Key = key };
}
