// ── Themes/Common/CommonStageQueue.cs — what plays next, beside the full-screen player's picture ────────────────────────────
//
// One list in play order: what was queued by hand, what the playlist or album goes on with (its name is the heading), what autoplay adds. A press plays a
// row, a drag moves it, the cross that takes the time's place under the pointer removes it, a right-click opens its menu. After the last song stands how
// much is left and what happens then; the switches for it are in the panel's settings. In a theme that asks for it (`StageStyle.PlayedBefore`) the list ends
// with what was played before.
//
// The list is virtual: only the rows in sight are built, each on props that carry data alone, so the next song moves the rows it keeps and draws none of
// them again. Every height is stated as it is drawn (`Measure`): the drag counts in them.
//
// VIDEOS. A song with a video has the film sign after its name. While videos play as videos (`StageCtx.VideosPlay`) its picture is the video's still, cut to
// the square of a cover, so the row stands the same.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scene;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;

using P = Wavee.Themes.Common.CommonStageParts;
using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonStageQueue
{
    public static Element Template(QueueStagePaneProps props, in ViewContext ctx) => Embed.Comp(props, static () => new List());

    /// <summary>The list's heights at the stage's unit, each rounded as it is drawn.</summary>
    readonly record struct Measure(float U, float Bleed, float Cover, float Row, float HeadLine, float HeadGap, float Section, float TailAir, float TailLine)
    {
        public static Measure Of(float u, float bleed, StageStyle style)
        {
            float cover = MathF.Round(S.RowCover.At(u));
            return new(u, bleed, cover, cover + 2f * MathF.Round(S.RowPad * u), MathF.Ceiling(style.Heading.LineAt(u)), MathF.Round(S.HeadingGap * u),
                MathF.Round(S.SectionGap * u), MathF.Round(S.TailAir * u), MathF.Ceiling(style.RowMeta.LineAt(u)));
        }

        /// <summary>A heading; every one but the first stands clear of the rows over it.</summary>
        public float Head(bool lead) => (lead ? 0f : Section) + HeadLine + HeadGap;

        /// <summary>What is left: the line, the words, and the air before the rows autoplay adds.</summary>
        public float Tail => 2f * TailAir + S.TailRule + TailLine + HeadGap;
    }

    sealed class List : Component
    {
        readonly ExtentTableVirtualLayout _layout = new();
        readonly Func<QueueSlot, float> _extentOf;
        readonly Func<int, Element> _item;
        float[] _extents = new float[64];
        QueueStagePaneProps _p = null!;
        StageStyle _style = null!;
        Stage.Layout _l;
        Measure _m;
        PlayerColours _c;
        QueueSlot _lead;
        int _past;   // the item that opens what was played before
        bool _stills, _art;

        public List()
        {
            _extentOf = ExtentOf;
            _item = Item;
        }

        public override Element Render()
        {
            var p = _p = UseProps<QueueStagePaneProps>();
            var st = UseContext(Stage.StageContext)!;
            var l = CommonStagePanel.Standing(st, ref _l);
            var style = _style = StageStyle.Active;
            _c = st.Colours.Value;
            _m = Measure.Of(l.ListU, CommonStagePanel.Bleed(in l), style);
            _stills = st.VideosPlay.Value;
            _art = style.RowArt();
            var lane = p.Lane;
            lane.SetMetrics(_m.Row, _extentOf);

            // the lane's slots, under the drag's own order while a row is lifted, then what is left (autoplay's rows stand under it) or that nothing is
            int slots = lane.SlotCount;
            _lead = slots > 0 ? lane.SlotAt(0) : default;
            bool end = true;
            var past = p.Queue.History;
            if (_extents.Length < slots + 2 + past.Length) _extents = new float[2 * slots + 2 + past.Length];
            for (int i = 0; i < slots; i++)
            {
                var slot = lane.SlotAt(lane.ItemAt(i));
                _extents[i] = ExtentOf(slot);
                if (slot is { Kind: QueueSlotKind.Header, Section: QueueSection.Autoplay }) end = false;
            }
            int n = slots + (end ? 1 : 0);
            if (end) _extents[slots] = p.Queue.Empty ? _m.HeadLine + _m.HeadGap + _m.TailLine : _m.Tail;
            _past = n;
            if (past.Length > 0)
            {
                _extents[n++] = _m.Head(false);
                for (int i = 0; i < past.Length; i++) _extents[n++] = _m.Row;
            }
            _layout.SetExtents(_extents.AsSpan(0, n));
            var list = Virtual.Custom(n, _layout, _item) with
            {
                Grow = 1f, MinHeight = 0f, KeyedIdentity = true, AutoEdgeFade = true, ScrollKey = "stagequeue",
                Margin = new Edges4(0f, 0f, -S.BarLane, 0f),   // the rows leave it free (s_lane)
            };
            // in the mini player whatever takes no press moves the window: not the list, whose scroll bar is grabbed
            return lane.List(list, slots > 0 ? "stagelane:upcoming" : "stagelane:empty").As<BoxEl>() with { Grow = 1f, MinHeight = 0f, WindowDrag = WindowDragRole.NoDrag };
        }

        float ExtentOf(QueueSlot slot) => slot.Kind switch
        {
            QueueSlotKind.More => S.MoreRow,
            QueueSlotKind.Header => slot.Section == QueueSection.Autoplay && Left.Songs > 0 ? _m.Tail : _m.Head(slot == _lead),
            _ => _m.Row,
        };

        QueueLeft Left => _p.Left;

        Element Item(int i)
        {
            var lane = _p.Lane;
            if (i > _past) return Past(_p.Queue.History[i - _past - 1]);
            if (i == _past) return Heading("past", false, [_style.Heading.One(Loc.Get(Strings.Stage.Panel.PlayedBefore), _m.U, _c.Ink)]);
            if ((uint)i >= (uint)lane.SlotCount) return _p.Queue.Empty ? Nothing() : Tail();
            int item = lane.ItemAt(i);
            var slot = lane.SlotAt(item);
            switch (slot.Kind)
            {
                case QueueSlotKind.More: return More(slot.Section);
                case QueueSlotKind.Header: return slot.Section == QueueSection.Autoplay && Left.Songs > 0 ? Tail() : Head(slot);
            }
            if (!_p.Queue.TryRow(slot.Section, slot.Pos, out var row)) return new BoxEl { Key = "stagegap:" + i, Height = _m.Row };
            // the row's place in its section is no part of what it shows, and moves for every row with the next song
            return lane.Lane(item, Embed.Comp(new RowProps(lane, _p.Verbs, row with { Position = 0 }, lane.RowStamp(row.Ref), _m, _art, _p.Queue.Viewer, _stills), static () => new Row()),
                lane.RowKey("s", row.ItemId, row.Index));
        }

        static readonly Edges4 s_lane = new(0f, 0f, S.BarLane, 0f);

        // ── the headings and the end ─────────────────────────────────────────────────────────

        /// <summary>What a part of the list is: queued by hand, the playlist or album that plays, one of the DJ's sets, autoplay.</summary>
        Element Head(QueueSlot slot)
        {
            var queue = _p.Queue;
            bool lead = slot == _lead;
            string key, title, mark = "";
            if (queue.SegmentOf(slot) is { } segment)
                (key, title, mark) = (segment.Key, QueueProps.SegmentTitle(segment), QueueProps.SegmentMark(segment));
            else
                (key, title) = (QueueSections.Tag(slot.Section), slot.Section switch
                {
                    QueueSection.Queue => Loc.Get(Strings.Player.NextInQueue),
                    QueueSection.NextUp => queue.PlayingFrom is { Name.Length: > 0 } from ? Strings.Player.PlayingFrom(from.Name) : Loc.Get(Strings.Player.NextUp),
                    _ => Loc.Get(Strings.Player.Autoplay),
                });
            // the way into the next song ("Mixing ..."): it comes and goes with the pair that plays, so it stands where nothing makes room for it
            if (lead && mark.Length == 0) mark = _p.MixLine;
            var parts = new List<Element>(3) { _style.Heading.One(title, _m.U, _c.Ink) };
            if (mark.Length > 0) parts.Add(_style.RowMeta.One(mark, _m.U, _c.Soft));
            if (slot.Section == QueueSection.Queue && !queue.Viewer) parts.Add(Clear());
            return Heading(key, lead, parts.ToArray());
        }

        BoxEl Heading(string key, bool lead, Element[] parts) => new()
        {
            Key = "stagehdr:" + key, Margin = s_lane, Direction = 0, AlignItems = FlexAlign.End, Justify = FlexJustify.SpaceBetween, Gap = S.TailGap, Height = _m.Head(lead),
            Padding = new Edges4(_m.Bleed, lead ? 0f : _m.Section, _m.Bleed, _m.HeadGap), Layout = LayoutTransition.Slide, BlocksDragArm = true, Children = parts,
        };

        /// <summary>Takes out what was queued by hand, beside its heading.</summary>
        Element Clear()
        {
            var verbs = _p.Verbs;
            float reach = 0.5f * MathF.Max(0f, S.Reach - _m.TailLine);
            return new BoxEl
            {
                Key = "stagequeue:clear", Shrink = 0f, HitSlop = new Edges4(S.TailGap, reach, S.TailGap, reach), Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent,
                Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand, OnClick = verbs.Clear,
                Children = [_style.RowMeta.One(Loc.Get(Strings.Player.Clear), _m.U, _c.Soft) with { HoverColor = _c.Ink }],
            };
        }

        /// <summary>A song that was played before: when, in the place of its length.</summary>
        Element Past(QueueHistoryRow past)
        {
            var (text, verbs) = (_p.Lane.TextOf(past.Ref), _p.Verbs);
            string when = Wavee.HomeUi.WhenCaption.Of(past.PlayedAtMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), playingNow: false, TimeZoneInfo.Local, System.Globalization.CultureInfo.CurrentCulture);
            var parts = new List<Element>(3);
            if (_art) parts.Add(Controls.Artwork(text.Art, _m.Cover, _m.Cover, S.RowCoverCorner * _style.PictureCorner));
            parts.Add(text.Thin ? Unknown(in _m, in _c) : Names(_style, in _m, in _c, in text, film: false));
            parts.Add(Time(_style, in _m, in _c, when) with { Shrink = 0f });
            return new BoxEl
            {
                Key = "stagepast:" + past.Uri, Margin = s_lane, Height = _m.Row, Direction = 0, AlignItems = FlexAlign.Center, Gap = MathF.Round(S.RowGap * _m.U), Padding = new Edges4(_m.Bleed, 0f, _m.Bleed, 0f),
                Corners = CornerRadius4.All(_style.RowCorner), Fill = ColorF.Transparent, HoverFill = _c.Wash, PressedFill = _c.Press, BrushTransitionMs = S.AnswerMs,
                Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand, OnClick = () => verbs.PlayHistory(past),
                Layout = LayoutTransition.Slide, BlocksDragArm = true, Children = parts.ToArray(),
            };
        }

        /// <summary>How much is left, and what comes then.</summary>
        Element Tail()
        {
            var left = Left;
            string songs = Strings.Detail.SongCount(left.Songs);
            int minutes = (int)Math.Max(1L, (left.Ms + 30_000L) / 60_000L);
            string words = left.Ms <= 0L ? songs
                : Strings.Stage.Panel.Left(songs, minutes >= 60 ? Strings.Detail.DurationHrMin(minutes / 60, minutes % 60) : Strings.Detail.DurationMin(minutes));
            return new BoxEl
            {
                Key = "stagetail", Margin = s_lane, Direction = 1, Height = _m.Tail, Padding = new Edges4(_m.Bleed, _m.TailAir, _m.Bleed, _m.HeadGap), Layout = LayoutTransition.Slide, BlocksDragArm = true,
                Children =
                [
                    new BoxEl { Height = S.TailRule, Shrink = 0f, Fill = _c.Line },
                    new BoxEl
                    {
                        Direction = 0, Justify = FlexJustify.SpaceBetween, Gap = S.TailGap, Margin = new Edges4(0f, _m.TailAir, 0f, 0f),
                        Children =
                        [
                            _style.RowMeta.One(words, _m.U, _c.Soft),
                            _style.RowMeta.One(Loc.Get(_p.Queue.Autoplay.Enabled ? Strings.Stage.Panel.ThenAutoplay : Strings.Stage.Panel.ThenStops), _m.U, _c.Soft),
                        ],
                    },
                ],
            };
        }

        Element Nothing() => new BoxEl
        {
            Key = "stagequeue:empty", Margin = s_lane, Direction = 1, Gap = _m.HeadGap, Padding = new Edges4(_m.Bleed, 0f, _m.Bleed, 0f),
            Children =
            [
                _style.Heading.One(Loc.Get(Strings.Player.QueueEmpty), _m.U, _c.Ink),
                _style.RowMeta.One(Loc.Get(_p.Queue.Autoplay.Enabled ? Strings.Player.AutoplayHint : Strings.Stage.Panel.ThenStops), _m.U, _c.Soft),
            ],
        };

        Element More(QueueSection section)
        {
            var verbs = _p.Verbs;
            return new BoxEl
            {
                Key = "stagemore:" + QueueSections.Tag(section), Margin = s_lane, Direction = 0, AlignItems = FlexAlign.Center, Gap = MathF.Round(S.RowGap * _m.U), Height = S.MoreRow, Padding = new Edges4(_m.Bleed, 0f, _m.Bleed, 0f),
                Corners = CornerRadius4.All(_style.RowCorner), Fill = ColorF.Transparent, HoverFill = _c.Wash, PressedFill = _c.Press, BrushTransitionMs = S.AnswerMs,
                Role = AutomationRole.Button, Focusable = true, Cursor = CursorId.Hand, OnClick = () => verbs.ShowMore(section), Layout = LayoutTransition.Slide, BlocksDragArm = true,
                Children =
                [
                    new BoxEl
                    {
                        Width = _art ? _m.Cover : S.TailGap, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                        Children = [P.GlyphOf(Icons.ChevronDown, _style.RowMeta.Size.At(_m.U), _c.Soft)],
                    },
                    _style.RowMeta.One(Strings.Stage.Panel.ShowMore(_p.Lane.Remaining(section)), _m.U, _c.Soft),
                ],
            };
        }
    }

    // ══ A ROW ════════════════════════════════════════════════════════════════════════

    /// <summary>What a row shows and does, as data: equal props draw nothing.</summary>
    sealed record RowProps(IQueueLane Lane, IQueueVerbs Verbs, QueueRowProps Queued, ulong Stamp, Measure M, bool Art, bool Viewer, bool Stills);

    sealed class Row : Component
    {
        readonly Signal<bool> _hot = new(false);
        readonly Action<Point2> _in;
        readonly Action _out;

        public Row()
        {
            _in = _ => _hot.SetIfChanged(true);
            _out = () => _hot.SetIfChanged(false);
        }

        public override Element Render()
        {
            var p = UseProps<RowProps>();
            var c = UseContext(Stage.StageContext)!.Colours.Value;
            var style = StageStyle.Active;
            var (lane, verbs, m) = (p.Lane, p.Verbs, p.M);
            var queued = p.Queued;
            EntityRef r = queued.Ref;
            ulong id = queued.ItemId;
            int index = queued.Index;
            var text = lane.TextOf(r);
            var video = lane.VideoOf(r);

            var parts = new List<Element>(3);
            if (p.Art) parts.Add(Controls.Artwork(p.Stills && video is { HasVideo: true, Still: { } still } ? still : text.Art, m.Cover, m.Cover, S.RowCoverCorner * style.PictureCorner));
            parts.Add(text.Thin ? Unknown(in m, in c) : Names(style, in m, in c, in text, video.HasVideo));
            string time = text.DurationMs > 0 ? lane.Clock(text.DurationMs) : "";
            parts.Add(new BoxEl
            {
                ZStack = true, Shrink = 0f, MinWidth = S.Reach, Height = m.Row,
                Children =
                [
                    new BoxEl
                    {
                        AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.End, HitTestVisible = false, HoverOpacity = queued.Removable ? 0f : float.NaN,
                        Children = [Time(style, in m, in c, time)],
                    },
                    queued.Removable
                        ? new BoxEl
                        {
                            // its picture stands where the time ended; only a pointer that is here reaches it, never a finger that meant the row
                            AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.End, OffsetX = m.Bleed, Opacity = 0f, HoverOpacity = 1f, HitTestVisible = Prop.Of(() => _hot.Value), BlocksDragArm = true,
                            Children = [Remove(style, in m, in c, () => verbs.Remove(id, index, r))],
                        }
                        : new BoxEl { Visible = false },
                ],
            });

            var row = new BoxEl
            {
                Key = lane.RowKey("s", id, index), Margin = new Edges4(0f, 0f, S.BarLane, 0f), Height = m.Row, ZStack = true, Corners = CornerRadius4.All(style.RowCorner),
                Fill = ColorF.Transparent, HoverFill = c.Wash, PressedFill = c.Press, BrushTransitionMs = S.AnswerMs,
                Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand,
                Draggable = lane.OwnDrag(id, index, r), OnClick = () => verbs.Play(id, index, r), OnHoverMove = _in, OnPointerExit = _out,
                Enter = S.RowEnter, Exit = S.RowExit, Layout = LayoutTransition.Slide,
                Children =
                [
                    new BoxEl
                    {
                        Direction = 0, AlignItems = FlexAlign.Center, Gap = MathF.Round(S.RowGap * m.U), Padding = new Edges4(m.Bleed, 0f, m.Bleed, 0f), HitTestPassThrough = true,
                        Children = parts.ToArray(),
                    },
                    // the grip: the whole row drags, this says so
                    p.Viewer || !queued.Draggable
                        ? new BoxEl { Visible = false }
                        : new BoxEl
                        {
                            Width = m.Bleed, Height = m.Row, AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.Start, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                            Opacity = 0f, HoverOpacity = 1f, HitTestVisible = false, Children = [P.GlyphOf(Icons.GripperBar, S.Grip, c.Dim)],
                        },
                ],
            };
            return lane.Attach(row, id, index, r);
        }
    }

    // ── what a list's row is made of (the artist's songs are the same rows) ───────────────────────────────

    static Element Names(StageStyle style, in Measure m, in PlayerColours c, in QueueRowText text, bool film)
        => Names(style, m.U, in c, text.Title, text.Artists, text.Explicit, film, c.Ink);

    /// <summary>The name over a second line; the film sign keeps its size where the name gives way.</summary>
    public static Element Names(StageStyle style, float u, in PlayerColours c, string title, string under, bool explicitWords, bool film, ColorF ink)
    {
        Element name = style.RowTitle.One(title, u, ink);
        if (film)
            name = new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.XS, MinWidth = 0f, Children = [name, P.GlyphOf(Icons.Movie, S.RowSign * style.RowMeta.Size.At(u), c.Soft) with { Shrink = 0f }],
            };
        Element second = style.RowMeta.One(under, u, c.Soft);
        if (explicitWords)
            second = new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.XS, MinWidth = 0f, Children = [Controls.ExplicitBadge(MathF.Round(S.RowSign * style.RowMeta.Size.At(u)), c.Soft), second] };
        return new BoxEl { Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Justify = FlexJustify.Center, HitTestVisible = false, Children = [name, second] };
    }

    public static TextEl Time(StageStyle style, float u, in PlayerColours c, string time) => style.RowMeta.Set(time, u, c.Soft) with { Wrap = TextWrap.NoWrap, FontFeatures = FontFeatures.TabularFigures };

    static TextEl Time(StageStyle style, in Measure m, in PlayerColours c, string time) => Time(style, m.U, in c, time);

    /// <summary>A song whose name is still being asked for.</summary>
    static Element Unknown(in Measure m, in PlayerColours c)
    {
        var bar = new BoxEl { Height = MathF.Round(S.UnknownH * m.U), Corners = Radii.ControlAll, Fill = c.Wash };
        return new BoxEl
        {
            Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Justify = FlexJustify.Center, Gap = MathF.Round(S.UnknownH * m.U), AlignItems = FlexAlign.Start, HitTestVisible = false,
            Children = [bar with { Width = S.UnknownName * m.U }, bar with { Width = S.UnknownArtist * m.U }],
        };
    }

    static Element Remove(StageStyle style, in Measure m, in PlayerColours c, Action remove) => ToolTip.Wrap(new BoxEl
    {
        Width = S.Reach, Height = S.Reach, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Corners = CornerRadius4.All(style.ButtonCorner(S.Reach)),
        Fill = ColorF.Transparent, HoverFill = c.Wash, PressedFill = c.Press, BrushTransitionMs = S.AnswerMs,
        Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand, OnClick = remove,
        Children = [P.GlyphOf(Icons.ChromeClose, S.RowSign * style.RowMeta.Size.At(m.U), c.Soft) with { HoverColor = c.Ink }],
    }, Loc.Get(Strings.Menu.RemoveFromQueue));
}
