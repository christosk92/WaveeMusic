// ── Themes/Classic/Structure/Views/Queue/ClassicQueueStagePane.cs — Classic's `Queue.StagePane` (themes plan 6.1, T7d) ─────────────
//
// From `Shell/Stage.UI.cs` (the column: "Up next" and the Autoplay switch over a scroller) and `Entities/Queue.UI.cs` (the rows). The core host
// (`Queue.StagePaneHost`) keeps the reads, the split, the ONE page counter of the continuous list, the realized slots, the reorder lane and
// the verbs; this view draws the column in the stage's ink.
//
//   column  [ "Up next" · Autoplay ToggleSwitch ] · lane[ virtual list[ headers · Next row · rows · Show more | "Nothing up next" ] ]
//
// The body is ONE VIRTUALIZED list (the rail panel's way, `ClassicQueuePanel`): only the rows the viewport shows, and its overscan, are built, with
// KEYED identity, so a track change (the head of the queue advancing) moves the rows it keeps and builds only the one that scrolls in. The slots'
// extents are stated EXACTLY (the lane's drag maths reads the same numbers); the vacancy sentence is measured on its first realize.
//
// Every metric scales by `Stage.Layout.QueueScale` (1 on the board, 1.25 on a 2560×1080 ultrawide) and is rounded as rendered, because the
// lane's drag maths needs each slot's height EXACT. The first upcoming song is the NEXT row (larger art, an eyebrow, display type); each section
// opens with a caption and its count; a row shows its position, which turns into the grip on hover while the list owns the drag; an end-aligned
// duration, a hover-revealed ✕, glass instead of the row-hover plate, autoplay at 0.68. The stage's accent, scale and width are the stage's
// ambient context (`Stage.StageContext`); the Autoplay switch's signal mirrors the queue's autoplay fact (a switch binds a signal). Beside the
// music video (`QueueStagePaneProps.Video`, Theatre) every row leads with the stage's 16:9 thumbnail (`ClassicStageThumb`: the video's still, or
// the audio-only track's cover inset on a plate) and drops the position column; the rhythm stays one row height. There the column is the
// Theatre panel's OPEN LIST (the board "B · Open list"): one header row ("Up next" in BodyStrong, the upcoming count, Autoplay and its switch)
// standing for the lead section's caption, rows at the list's inner padding with the list item's plates (the next-up row on a quiet plate), and the
// list fading into the page over its foot.
//
// VIDEOS IN THE LIST (contract 1.105). Every row of a track with a music video carries the track lists' film glyph right after its title (absent, it
// moves nothing). While a track with a video plays as its video (`StageCtx.VideosPlay`: video is on, so the next such track plays as video) such a
// row's thumbnail is the video's 16:9 still; otherwise every row shows its square cover. The Up next tab's thumbnail is a 16:9 SLOT at the art's
// height (`ClassicQueueRules.StageRowThumbW`): the still fills it, a cover sits centred in it, so the row's height and its text column never move
// when a thumbnail flips. Theatre's rows keep their 16:9 thumbnail (`ClassicStageThumb`): the still, or the cover inset on its plate.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;

using Ink = Wavee.Theming.Roles.StageInk;

namespace Wavee.Themes.Classic;

/// <summary>The stage's Up next column.</summary>
internal sealed class ClassicQueueStagePane : Component
{
    readonly Signal<bool> _autoplay = new(true);   // seeded once, mirrored from the fact by the effect — never a new signal per render
    Func<QueueSlot, float>? _extentOf;
    Action<bool>? _setAutoplay, _setCrossfade;
    readonly Signal<bool> _crossfade = new(false);   // the Crossfade switch's cell, mirrored from the props like Autoplay's
    QueueProps _queue = null!;
    /// <summary>Offline (8.3): the "Waiting for connection" note the queue's caption carries (<see cref="QueueStagePaneProps.WaitingNote"/>).</summary>
    Func<string>? _waitingNote;
    float _s = 1f;
    bool _video;
    bool _stills;   // StageCtx.VideosPlay: a track with a video shows its still
    QueueSection? _lead;   // Theatre's open list: the first section with rows, whose caption the list's header row stands for
    QueueStagePaneProps _props = null!;
    bool _art;
    readonly FluentGpu.Scene.ExtentTableVirtualLayout _layout = new();
    float[] _extents = new float[64];
    /// <summary>The list's last item is the vacancy sentence ("Nothing up next") when the queue is empty: its estimate until its first measure.</summary>
    const float VacancyEstimate = 64f;
    Func<int, Element>? _item;

    /// <summary>The first row of the whole upcoming list is the Next row: its extent includes the gap under it.</summary>
    bool IsNextSlot(QueueSlot slot) => slot.IsRow && _queue.TryRow(slot.Section, slot.Pos, out var row) && IsNext(row);

    /// <summary>The Next row: in Theatre's list the first listed row (what plays next, on its quiet plate); in the audio column the row at the queue's
    /// index 0, as it always was.</summary>
    bool IsNext(in QueueRowProps row) => _video ? _queue.Rows.Length > 0 && _queue.Rows[0].Index == row.Index && _queue.Rows[0].ItemId == row.ItemId : row.Index == 0;

    /// <summary>One row as a component on DATA-ONLY props (the row's identity, what it shows by <see cref="IQueueLane.RowStamp"/>, its form): a re-render
    /// of the column (the head of the queue advancing on a track change) re-pushes an equal record to every row that did not change, which then
    /// renders nothing, so its overlay, its tooltips and its art are neither rebuilt nor re-diffed. The row's section position is left out: it moves
    /// for every row when the head advances and no row draws it.</summary>
    Element RowOf(QueueStagePaneProps props, in QueueRowProps row, bool art)
    {
        var kind = _video ? (IsNext(row) ? RowKind.VideoNext : RowKind.Video) : IsNext(row) ? RowKind.Next : RowKind.Plain;
        return Embed.Comp(new RowProps(props.Lane, props.Verbs, row with { Position = 0 }, props.Lane.RowStamp(row.Ref), kind, art, _s, _queue.Viewer, _stills),
            static () => new StageRow());
    }

    float ExtentOf(QueueSlot slot) => slot.Kind switch
    {
        QueueSlotKind.More => Px(ClassicQueueRules.MoreRowH) + Px(Spacing.XS) + Px(Spacing.XXS),   // = ShowMore's rendered height + margins (each term rounded as rendered)
        QueueSlotKind.Header => _video && slot.Section == _lead ? 0f : ClassicQueueRules.StageHeaderH * _s,
        _ => IsNextSlot(slot) ? ((_video ? ClassicQueueRules.StageVideoNextH : ClassicQueueRules.StageNextH) + ClassicQueueRules.StageNextGap) * _s
                              : (_video ? ClassicQueueRules.StageVideoRowH : ClassicQueueRules.StageRowH) * _s,
    };

    float Px(float v) => MathF.Round(v * _s);

    public override Element Render()
    {
        var props = UseProps<QueueStagePaneProps>();
        var lane = props.Lane;
        _queue = props.Queue;
        _waitingNote = props.WaitingNote;
        _setAutoplay ??= props.Verbs.SetAutoplay;
        _setCrossfade ??= props.Verbs.SetCrossfade;
        bool crossfadeOn = props.Crossfade;
        UseEffect(() => _crossfade.SetIfChanged(crossfadeOn), DepKey.From(crossfadeOn));
        var ctx = UseContext(Stage.StageContext)!;
        var set = ctx.Accent.Value;
        bool autoplay = _queue.Autoplay.Enabled;
        UseEffect(() => _autoplay.SetIfChanged(autoplay), DepKey.From(autoplay));
        // the stage's own ink for the OFF state too: the stock Off* ramp is the app THEME's, and the stage's ground is not (V-U30)
        var toggle = ToggleSwitch.DefaultStyle with
        {
            OnFill = set.Fill, OnHover = set.FillSecondary, OnPressed = set.FillTertiary, OnKnob = set.Ink,
            OffFill = Ink.GlassRest, OffHover = Ink.GlassHover, OffPressed = Ink.GlassPressed, OffBorder = Ink.InkSecondary, OffKnob = Ink.InkSecondary,
            Foreground = Ink.Ink, MinWidth = ClassicQueueRules.SwitchMinW,
        };
        var layout = ctx.Layout.Value;
        // the Huge 4K stage's Up next column beside the lyrics (C-Stage-Huge4K) stands in its own frame: the board's 1x rows across that frame's
        // width, not the pane region's scale and list cap
        _s = props.Aside ? 1f : layout.QueueScale;
        // beside the music video (Theatre) every row leads with its 16:9 thumbnail (the video's still, or the cover on a plate)
        _video = props.Video;
        _stills = ctx.VideosPlay.Value;
        _lead = _video ? LeadSection(_queue.Counts) : null;
        lane.SetMetrics((_video ? ClassicQueueRules.StageVideoRowH : ClassicQueueRules.StageRowH) * _s, _extentOf ??= ExtentOf);
        bool art = !ClassicOptions.HideTrackArt();

        _props = props;
        _art = art;
        // the items, in list order: the lane's slots (under the live projection while a row is lifted, so each position states the extent of the
        // slot shown there), then the vacancy sentence when nothing is up next
        int n = lane.SlotCount + (_queue.Empty ? 1 : 0);
        if (_extents.Length < n) _extents = new float[n * 2];
        for (int i = 0; i < lane.SlotCount; i++) _extents[i] = ExtentOf(lane.SlotAt(lane.ItemAt(i)));
        if (_queue.Empty) _extents[n - 1] = -VacancyEstimate;
        _layout.SetExtents(_extents.AsSpan(0, n));
        var list = Virtual.Custom(n, _layout, _item ??= Item) with
        {
            Grow = 1f, MinHeight = 0f, KeyedIdentity = true, AutoEdgeFade = true,
            AutoEdgeFadeBand = _video ? ClassicStageTheatreGeometry.ListFadeH : 0f,
            ScrollKey = _video ? "stagequeue:theatre" : props.Aside ? "stagequeue:aside" : "stagequeue",
        };
        Element rows = lane.List(list, lane.SlotCount > 0 ? "stagelane:upcoming" : "stagelane:empty").As<BoxEl>() with { Grow = 1f, MinHeight = 0f };

        float s = _s;
        if (_video) return OpenList(rows, toggle);
        return new BoxEl
        {
            Direction = 1, Grow = 1f, MinHeight = 0f, MinWidth = 0f, ClipToBounds = true, MaxWidth = props.Aside ? float.NaN : layout.QueueListMaxW,
            Children =
            [
                new BoxEl
                {
                    // the title, then the "between songs" pair (design 5.4); a narrow column wraps the pair under the title instead of crowding it
                    Direction = 0, Wrap = true, AlignItems = FlexAlign.Center, Justify = FlexJustify.SpaceBetween, Gap = Spacing.S, Margin = new Edges4(0f, 0f, 0f, Spacing.M),
                    Children =
                    [
                        new TextEl(Loc.Get(Strings.Stage.UpNext)) { Size = MathF.Round(28f * s), LineHeight = MathF.Round(36f * s), Weight = 600, FontFamily = ClassicStageLayerGeometry.DisplayFace, Color = Ink.Ink },
                        new BoxEl
                        {
                            Key = "stage:upnext:between", Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.M,
                            Children = BetweenSongs(props, toggle, MathF.Round(14f * s), MathF.Round(20f * s), length: true),
                        },
                    ],
                },
                rows,
            ],
        };
    }

    /// <summary>The list's item <paramref name="i"/>: a lane slot (a section header, a row, a "Show more"), or the vacancy sentence after them.</summary>
    Element Item(int i)
    {
        var props = _props;
        var lane = props.Lane;
        if ((uint)i >= (uint)lane.SlotCount) return EmptySentence(_video);
        int item = lane.ItemAt(i);
        var slot = lane.SlotAt(item);
        if (slot.Kind == QueueSlotKind.More) return ShowMore(props, slot.Section);
        // the open list's header row names the lead section (Theatre): its own caption is a zero-height slot (its extent is 0 too)
        if (slot.Kind == QueueSlotKind.Header)
            return _video && slot.Section == _lead && !slot.IsSegmentHeader ? new BoxEl { Key = "stagehdr:" + QueueSections.Tag(slot.Section), Height = 0f, BlocksDragArm = true }
                 : _queue.SegmentOf(slot) is { } segment ? SegmentHeader(segment) : StageHeader(slot.Section);
        return _queue.TryRow(slot.Section, slot.Pos, out var row)
            ? lane.Lane(item, RowOf(props, row, _art), lane.RowKey("s", row.ItemId, row.Index))
            : new BoxEl { Key = "stagegap:" + i };
    }

    /// <summary>Theatre's open list (the board "B · Open list"): the header row on the picture's top edge ("Up next" in BodyStrong with the upcoming
    /// count as a caption; "Autoplay" and its switch at the right), the rows under it, the list fading into the page over its foot (the scroller's
    /// own alpha mask: still while it does not scroll).</summary>
    Element OpenList(Element rows, ToggleSwitch.Style toggle) => new BoxEl
    {
        Direction = 1, Grow = 1f, MinHeight = 0f, MinWidth = 0f, ClipToBounds = true,
        Children =
        [
            new BoxEl
            {
                Height = ClassicStageTheatreGeometry.HeaderH, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S,
                Padding = new Edges4(ClassicStageTheatreGeometry.ListPad, 0f, ClassicStageTheatreGeometry.ListPad, 0f),
                Margin = new Edges4(0f, 0f, 0f, ClassicStageTheatreGeometry.HeaderGap),
                Children =
                [
                    Ui.BodyStrong(Loc.Get(Strings.Stage.UpNext)) with { Color = Ink.Ink, MaxLines = 1, Wrap = TextWrap.NoWrap, Shrink = 0f },
                    Ui.Caption(_queue.Counts.Total > 0 ? FormatCache.Int(_queue.Counts.Total) : "") with { Color = Ink.InkTertiary, MaxLines = 1, Wrap = TextWrap.NoWrap },
                    new BoxEl { Grow = 1f, MinWidth = 0f, HitTestVisible = false },
                    Ui.Caption(Loc.Get(Strings.Player.Autoplay)) with { Color = Ink.InkSecondary, MaxLines = 1, Wrap = TextWrap.NoWrap },
                    ToggleSwitch.Create(_autoplay, _setAutoplay, style: toggle),
                    // the pair's second switch; the open list's one-line header has no room for the length (the column's own header carries it)
                    Ui.Caption(Loc.Get(Strings.Player.Crossfade)) with { Color = Ink.InkSecondary, MaxLines = 1, Wrap = TextWrap.NoWrap },
                    ToggleSwitch.Create(_crossfade, _setCrossfade, style: toggle) with { Key = "stage:upnext:crossfade" },
                ],
            },
            rows,
        ],
    };

    /// <summary>The "between songs" pair (design 5.4): "Autoplay" and its switch, then "Crossfade" and its switch, and (where asked) its length as a
    /// small link to the duration in Settings. The words are the column's own (14/20 at the stage's scale).</summary>
    Element[] BetweenSongs(QueueStagePaneProps props, ToggleSwitch.Style toggle, float size, float line, bool length)
    {
        var kids = new List<Element>(5)
        {
            new TextEl(Loc.Get(Strings.Player.Autoplay)) { Size = size, LineHeight = line, Color = Ink.Ink },
            ToggleSwitch.Create(_autoplay, _setAutoplay, style: toggle),
            new TextEl(Loc.Get(Strings.Player.Crossfade)) { Size = size, LineHeight = line, Color = Ink.Ink },
            ToggleSwitch.Create(_crossfade, _setCrossfade, style: toggle) with { Key = "stage:upnext:crossfade" },
        };
        // While a mixed playlist plays the note "Mix is on for this playlist" stands where the length rests (#48).
        if (length && props.CrossfadeNote.Length > 0)
            kids.Add(new TextEl(props.CrossfadeNote) { Key = "stage:upnext:crossfade:note", Size = size, LineHeight = line, Color = Ink.InkSecondary, MaxLines = 1 });
        else if (length && props.CrossfadeLength.Length > 0 && props.OpenCrossfadeLength is { } open)
            kids.Add(ToolTip.Wrap(new BoxEl
            {
                Key = "stage:upnext:crossfade:length", MinHeight = ClassicQueueRules.StageLinkMinH, Justify = FlexJustify.Center, AlignItems = FlexAlign.Center,
                Padding = new Edges4(Spacing.XS, 0f, Spacing.XS, 0f), Corners = Radii.ControlAll, HoverFill = Ink.GlassHover,
                Role = AutomationRole.Hyperlink, Focusable = true, Cursor = CursorId.Hand, OnClick = open,
                Children = [new TextEl(props.CrossfadeLength) { Size = size, LineHeight = line, Color = props.Crossfade ? Ink.InkSecondary : Ink.InkTertiary, HoverColor = Ink.Ink }],
            }, Loc.Get(Strings.Player.CrossfadeLengthTip)));
        return kids.ToArray();
    }

    /// <summary>The first section that has rows (the order the list shows them in), or none.</summary>
    static QueueSection? LeadSection(in QueueCounts c)
        => c.Queue > 0 ? QueueSection.Queue : c.NextUp > 0 ? QueueSection.NextUp : c.Autoplay > 0 ? QueueSection.Autoplay : null;

    /// <summary>"Nothing up next": the one sentence under an empty list (Theatre's open list: at its rows' inner padding, under the header's text).</summary>
    static Element EmptySentence(bool video) => new BoxEl
    {
        Key = "stagequeue:empty", Padding = new Edges4(video ? ClassicStageTheatreGeometry.ListPad : 0f, Spacing.XXL, 0f, 0f),
        Children = [new TextEl(Loc.Get(Strings.Player.QueueEmpty)) { Size = ClassicQueueRules.EmptySize, LineHeight = ClassicQueueRules.EmptyLine, Color = Ink.InkTertiary }],
    };

    enum RowKind : byte { Plain, Next, Video, VideoNext }

    /// <summary>A row's props: the surface's lane and verbs (one each per surface), the row (its section position zeroed), the digest of what it shows,
    /// its form, the art option, the stage's queue scale, whether the queue is only viewed and whether a video's still stands for its track
    /// (<c>StageCtx.VideosPlay</c>). Equal records render nothing.</summary>
    sealed record RowProps(IQueueLane Lane, IQueueVerbs Verbs, QueueRowProps Row, ulong Stamp, RowKind Kind, bool Art, float Scale, bool Viewer, bool Stills);

    /// <summary>One row of the column (see <see cref="RowOf"/>).</summary>
    sealed class StageRow : Component
    {
        float _s = 1f;

        float Px(float v) => MathF.Round(v * _s);

        public override Element Render()
        {
            var p = UseProps<RowProps>();
            _s = p.Scale;
            return p.Kind switch
            {
                RowKind.Video => VideoRow(p, p.Row, p.Art, next: false),
                RowKind.VideoNext => VideoRow(p, p.Row, p.Art, next: true),
                RowKind.Next => NextRow(p, p.Row, p.Art),
                _ => Row(p, p.Row, p.Art),
            };
        }

        Element Row(RowProps p, in QueueRowProps row, bool art)
        {
            var lane = p.Lane;
            var verbs = p.Verbs;
            EntityRef r = row.Ref;
            QueueRowText text = lane.TextOf(r);
            QueueRowVideo video = lane.VideoOf(r);
            ulong itemId = row.ItemId;
            int index = row.Index;
            bool viewer = p.Viewer;
            var kids = new List<Element>(5)
            {
                // The row's position; on hover it gives way to the grip (an affordance, not a control: the whole row is the
                // drag source, and a viewer never sees the grip).
                new BoxEl
                {
                    Width = Px(ClassicQueueRules.StageGripW), Shrink = 0f, ZStack = true, HitTestVisible = false,
                    Children =
                    [
                        new BoxEl
                        {
                            AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch, Direction = 0, Justify = FlexJustify.End, AlignItems = FlexAlign.Center,
                            HoverOpacity = viewer ? 1f : 0f, HitTestVisible = false,
                            Children = [new TextEl(FormatCache.Int(index + 1)) { Size = Px(12f), LineHeight = Px(16f), Color = Ink.InkTertiary, Wrap = TextWrap.NoWrap }],
                        },
                        new BoxEl
                        {
                            AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch, Direction = 0, Justify = FlexJustify.End, AlignItems = FlexAlign.Center,
                            Opacity = 0f, HoverOpacity = viewer ? 0f : 1f, HitTestVisible = false,
                            Children = [new TextEl(Icons.GripperBar) { Size = Px(14f), FontFamily = Tok.Definition.Fonts.Icon, Color = Ink.InkTertiary }],
                        },
                    ],
                },
            };
            if (art) kids.Add(ArtSlot(text, video, p.Stills, () => verbs.Play(itemId, index, r), Px(ClassicQueueRules.StageRowThumbW), Px(ClassicQueueRules.StageRowArt), Px(26f), (int)Px(96f)));
            kids.Add(TitleBlock(text, Px(14f), Px(20f), 600, null, Px(12f), Px(16f), video.HasVideo ? Px(ClassicTrackRowLayout.FilmGlyphSize) : 0f));
            // Tabular by geometry: a fixed end-aligned slot, so every colon lands on the same x.
            kids.Add(new BoxEl
            {
                Width = Px(ClassicQueueRules.StageTimeW), Shrink = 0f, Direction = 0, Justify = FlexJustify.End, AlignItems = FlexAlign.Center,
                Children = [new TextEl(text.DurationMs > 0 ? lane.Clock(text.DurationMs) : "") { Size = Px(12f), LineHeight = Px(16f), Color = Ink.InkTertiary, Wrap = TextWrap.NoWrap }],
            });
            kids.Add(RemoveSlot(verbs, row));

            var el = new BoxEl
            {
                Key = lane.RowKey("s", itemId, index) + ":art=" + art + ":s=" + Px(100f),
                Draggable = lane.OwnDrag(itemId, index, r),
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Px(Spacing.M), MinHeight = Px(ClassicQueueRules.StageRowH), Height = Px(ClassicQueueRules.StageRowH),
                Padding = new Edges4(Px(Spacing.S), 0f, Px(Spacing.S), 0f), Corners = Radii.ControlAll,
                Fill = Ink.GlassRest, HoverFill = Ink.GlassHover, PressedFill = Ink.GlassPressed, BrushTransitionMs = Design.Motion.Faster,
                PressScale = R.Motion.ScaleSubtle.Press,
                Opacity = row.Section == QueueSection.Autoplay ? ClassicQueueRules.StageAutoplayDim : 1f,
                Role = AutomationRole.Button, Cursor = CursorId.Hand, Focusable = true, AllowFocusOnInteraction = false,
                OnClick = () => verbs.Play(itemId, index, r),
                Enter = ClassicQueue.RowEnter,
                Exit = ClassicQueue.RowExit,
                Layout = LayoutTransition.Slide,
                Children = kids.ToArray(),
            };
            return lane.Attach(el, itemId, index, r);
        }

        /// <summary>The first upcoming song, set apart: larger art, a "Next" eyebrow, the title in display type, on a quiet
        /// plate. Same verbs as any row (click skips to it, drag reorders it, ✕ removes it).</summary>
        Element NextRow(RowProps p, in QueueRowProps row, bool art)
        {
            var lane = p.Lane;
            var verbs = p.Verbs;
            EntityRef r = row.Ref;
            QueueRowText text = lane.TextOf(r);
            QueueRowVideo video = lane.VideoOf(r);
            ulong itemId = row.ItemId;
            int index = row.Index;
            var kids = new List<Element>(4);
            if (art) kids.Add(ArtSlot(text, video, p.Stills, () => verbs.Play(itemId, index, r), Px(ClassicQueueRules.StageNextThumbW), Px(ClassicQueueRules.StageNextArt), Px(32f), (int)Px(192f)));
            kids.Add(TitleBlock(text, Px(22f), Px(28f), 600, Loc.Get(Strings.Stage.NextTrack), Px(14f), Px(20f), video.HasVideo ? Px(ClassicTrackRowLayout.FilmGlyphSize) : 0f));
            kids.Add(new BoxEl
            {
                Shrink = 0f, Direction = 0, Justify = FlexJustify.End, AlignItems = FlexAlign.Center,
                Children = [new TextEl(text.DurationMs > 0 ? lane.Clock(text.DurationMs) : "") { Size = Px(14f), LineHeight = Px(20f), Color = Ink.InkSecondary, Wrap = TextWrap.NoWrap }],
            });
            kids.Add(RemoveSlot(verbs, row));

            var el = new BoxEl
            {
                Key = lane.RowKey("s", itemId, index) + ":next:art=" + art + ":s=" + Px(100f),
                Draggable = lane.OwnDrag(itemId, index, r),
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Px(Spacing.L), Height = Px(ClassicQueueRules.StageNextH),
                Margin = new Edges4(0f, 0f, 0f, Px(ClassicQueueRules.StageNextGap)),
                Padding = new Edges4(Px(Spacing.M), 0f, Px(Spacing.S), 0f), Corners = Radii.CardAll,
                Fill = Ink.Plate, HoverFill = Ink.PlateHover, PressedFill = Ink.GlassPressed, BrushTransitionMs = Design.Motion.Faster,
                BorderWidth = 1f, BorderColor = Ink.Stroke,
                PressScale = R.Motion.ScaleSubtle.Press,
                Opacity = row.Section == QueueSection.Autoplay ? ClassicQueueRules.StageAutoplayDim : 1f,
                Role = AutomationRole.Button, Cursor = CursorId.Hand, Focusable = true, AllowFocusOnInteraction = false,
                OnClick = () => verbs.Play(itemId, index, r),
                Enter = ClassicQueue.RowEnter,
                Exit = ClassicQueue.RowExit,
                Layout = LayoutTransition.Slide,
                Children = kids.ToArray(),
            };
            return lane.Attach(el, itemId, index, r);
        }

        /// <summary>A row beside the music video (Theatre; the board "Classic · Theatre"): the 16:9 thumbnail (the video's still, or the audio-only
        /// track's cover inset on a plate, tagged so the two kinds read apart) with the play overlay, the title over the artists, the duration and
        /// the hover ✕. The first upcoming song keeps its plate, eyebrow and larger thumbnail. Same verbs as any row (click plays it, the lane drags
        /// it, right-click opens its menu).</summary>
        Element VideoRow(RowProps p, in QueueRowProps row, bool art, bool next)
        {
            var lane = p.Lane;
            var verbs = p.Verbs;
            EntityRef r = row.Ref;
            QueueRowText text = lane.TextOf(r);
            QueueRowVideo video = lane.VideoOf(r);
            float film = video.HasVideo ? Px(ClassicTrackRowLayout.FilmGlyphSize) : 0f;
            ulong itemId = row.ItemId;
            int index = row.Index;
            var kids = new List<Element>(4);
            if (art)
            {
                float tw = Px(next ? ClassicQueueRules.StageVideoNextThumbW : ClassicQueueRules.StageVideoThumbW);
                float th = Px(next ? ClassicQueueRules.StageVideoNextThumbH : ClassicQueueRules.StageVideoThumbH);
                kids.Add(new BoxEl
                {
                    Width = tw, Height = th, Shrink = 0f, ZStack = true, ClipToBounds = true, Corners = Radii.ControlAll,
                    Children = [ClassicStageThumb.Of(text, video, tw, th, Radii.Control, stills: p.Stills), Controls.NowPlayingOverlay(text.Uri, () => verbs.Play(itemId, index, r), Px(26f), centred: true)],
                });
            }
            kids.Add(next
                ? TitleBlock(text, Px(16f), Px(22f), 600, Loc.Get(Strings.Stage.NextTrack), Px(12f), Px(16f), film)
                : TitleBlock(text, Px(13f), Px(18f), 600, null, Px(12f), Px(16f), film));
            kids.Add(new BoxEl
            {
                Width = Px(ClassicQueueRules.StageTimeW), Shrink = 0f, Direction = 0, Justify = FlexJustify.End, AlignItems = FlexAlign.Center,
                Children = [new TextEl(text.DurationMs > 0 ? lane.Clock(text.DurationMs) : "") { Size = Px(12f), LineHeight = Px(16f), Color = Ink.InkTertiary, Wrap = TextWrap.NoWrap }],
            });
            kids.Add(RemoveSlot(verbs, row));

            var el = new BoxEl
            {
                Key = lane.RowKey("s", itemId, index) + (next ? ":vnext" : ":v") + ":art=" + art + ":s=" + Px(100f),
                Draggable = lane.OwnDrag(itemId, index, r),
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Px(Spacing.M),
                Height = Px(next ? ClassicQueueRules.StageVideoNextH : ClassicQueueRules.StageVideoRowH),
                Margin = next ? new Edges4(0f, 0f, 0f, Px(ClassicQueueRules.StageNextGap)) : default,
                Padding = new Edges4(Px(ClassicStageTheatreGeometry.ListPad), 0f, Px(ClassicStageTheatreGeometry.ListPad), 0f), Corners = Radii.ControlAll,
                Fill = next ? Ink.Plate : Ink.GlassRest, HoverFill = next ? Ink.PlateHover : Ink.GlassHover, PressedFill = Ink.GlassPressed,
                BrushTransitionMs = Design.Motion.Faster,
                PressScale = R.Motion.ScaleSubtle.Press,
                Opacity = row.Section == QueueSection.Autoplay ? ClassicQueueRules.StageAutoplayDim : 1f,
                Role = AutomationRole.Button, Cursor = CursorId.Hand, Focusable = true, AllowFocusOnInteraction = false,
                OnClick = () => verbs.Play(itemId, index, r),
                Enter = ClassicQueue.RowEnter,
                Exit = ClassicQueue.RowExit,
                Layout = LayoutTransition.Slide,
                Children = kids.ToArray(),
            };
            return lane.Attach(el, itemId, index, r);
        }

        static Element RemoveSlot(IQueueVerbs verbs, in QueueRowProps row)
        {
            ulong itemId = row.ItemId;
            int index = row.Index;
            EntityRef r = row.Ref;
            return row.Removable
                ? new BoxEl { Opacity = 0f, HoverOpacity = 1f, Shrink = 0f, BlocksDragArm = true, Children = [StageGlyph(Icons.ChromeClose, () => verbs.Remove(itemId, index, r))] }
                : new BoxEl { Width = Controls.IconButtonSize, Shrink = 0f };
        }

    }

    /// <summary>Title over artists (an explicit badge before the artists when the track is explicit), with an optional
    /// eyebrow above; a track with a music video carries the track lists' film glyph right after its title (<paramref name="film"/>: its size, 0 for
    /// none; the title yields first, the glyph keeps its size). A THIN row (title unknown) keeps the slot empty.</summary>
    static Element TitleBlock(QueueRowText text, float titleSize, float titleLine, ushort titleWeight, string? eyebrow, float subSize, float subLine, float film)
    {
        if (text.Thin) return new BoxEl { Grow = 1f, Basis = 0f, MinWidth = 0f };
        var lines = new List<Element>(3);
        if (eyebrow is not null)
        {
            var e = R.Type.Eyebrow(eyebrow);   // never under the ramp's own eyebrow (Theatre's small rows would put it under the type floor)
            lines.Add(e with { Size = MathF.Max(e.Size, MathF.Round(subSize * 0.86f)), Color = Ink.InkSecondary, MaxLines = 1 });
        }
        var title = new TextEl(text.Title)
        {
            Size = titleSize, LineHeight = titleLine, Weight = titleWeight, FontFamily = eyebrow is null ? null : R.Type.DisplayFace,
            Color = Ink.Ink, Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
        };
        lines.Add(film > 0f
            ? new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.XS, MinWidth = 0f,
                Children = [title with { Shrink = 1f }, new TextEl(Icons.Movie) { Size = film, FontFamily = Tok.Definition.Fonts.Icon, Color = Ink.InkTertiary, Shrink = 0f }],
            }
            : title);
        Element artists = new TextEl(text.Artists) { Size = subSize, LineHeight = subLine, Color = Ink.InkSecondary, Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f };
        lines.Add(text.Explicit
            ? new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.XS, MinWidth = 0f,
                          Children = [Controls.ExplicitBadge(MathF.Round(subLine * 0.8f), Ink.InkTertiary), artists] }
            : artists);
        return new BoxEl { Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Justify = FlexJustify.Center, Gap = 1f, Children = lines.ToArray() };
    }

    /// <summary>The Up next tab's thumbnail: a <paramref name="slotW"/> x <paramref name="h"/> 16:9 slot holding the video's still (a track with a
    /// video while <paramref name="stills"/>) or the square cover centred in it, the now-playing overlay's play FAB on the art itself (never over the
    /// slot's empty sides). The slot never changes size, so the row's text column stays put when the art flips.</summary>
    static Element ArtSlot(in QueueRowText text, in QueueRowVideo video, bool stills, Action play, float slotW, float h, float fab, int decode)
    {
        bool still = stills && video.HasVideo;
        float w = still ? slotW : h;
        return new BoxEl
        {
            Width = slotW, Height = h, Shrink = 0f, Direction = 0, Justify = FlexJustify.Center, AlignItems = FlexAlign.Center,
            Children =
            [
                new BoxEl
                {
                    Width = w, Height = h, Shrink = 0f, ZStack = true, ClipToBounds = true, Corners = Radii.ControlAll,
                    Children =
                    [
                        Controls.Artwork(still ? video.Still : text.Art, w, h, Radii.Control, decodePx: still ? (int)MathF.Round(decode * slotW / h) : decode),
                        Controls.NowPlayingOverlay(text.Uri, play, fab, centred: true),
                    ],
                },
            ],
        };
    }

    /// <summary>AI DJ: a segment's caption in the section caption's grammar (its label for the name), "Let DJ pick starts here" in the stage's ink
    /// at its end where the button lands (the queue by segment, plan-dj §2.8).</summary>
    Element SegmentHeader(QueueSegment segment)
    {
        string mark = QueueProps.SegmentMark(segment);
        var kids = new List<Element>(2) { R.Type.Eyebrow(QueueProps.SegmentTitle(segment)) with { Size = Px(ClassicQueueRules.StageCaptionSize), Color = Ink.InkTertiary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis } };
        if (mark.Length > 0)
            kids.Add(new TextEl(mark) { Size = Px(ClassicQueueRules.StageCaptionSize), LineHeight = Px(ClassicQueueRules.StageCaptionLine), Weight = 600, Color = Ink.InkSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f });
        return new BoxEl
        {
            Key = "stagehdr:" + segment.Key,
            Direction = 0, AlignItems = FlexAlign.End, Gap = Spacing.S, Height = Px(ClassicQueueRules.StageHeaderH),
            Padding = new Edges4(Px(Spacing.S), 0f, Px(Spacing.S), Px(Spacing.XS)),
            Layout = LayoutTransition.Slide, BlocksDragArm = true,
            Children = kids.ToArray(),
        };
    }

    /// <summary>A section caption in the stage's ink: the section's name and its count (the rail's grammar, on media).</summary>
    Element StageHeader(QueueSection section)
    {
        string title = ClassicQueue.SectionTitle(section);
        Element eyebrow = R.Type.Eyebrow(title) with { Size = Px(12f), Color = Ink.InkTertiary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis };
        Element count = new TextEl(FormatCache.Int(_queue.Counts.Of(section))) { Size = Px(12f), LineHeight = Px(16f), Weight = 600, Color = Ink.InkTertiary };
        // Offline (8.3, 10.5): "Waiting for connection" after the queue's count while a queued row cannot play now; out of the row otherwise.
        Func<string>? waiting = section == QueueSection.Queue ? _waitingNote : null;
        return new BoxEl
        {
            Key = "stagehdr:" + QueueSections.Tag(section),
            Direction = 0, AlignItems = FlexAlign.End, Gap = Spacing.S, Height = Px(ClassicQueueRules.StageHeaderH),
            Padding = new Edges4(Px(Spacing.S), 0f, Px(Spacing.S), Px(Spacing.XS)),
            Layout = LayoutTransition.Slide,
            BlocksDragArm = true,                                              // a slot, never a handle
            Children = waiting is null
                ? [eyebrow, count]
                :
                [
                    eyebrow, count,
                    new TextEl("")
                    {
                        Text = Prop.Of(waiting), Visible = Prop.Of(() => waiting().Length > 0),
                        Size = Px(12f), LineHeight = Px(16f), Color = Ink.InkSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f,
                    },
                ],
        };
    }

    Element ShowMore(QueueStagePaneProps props, QueueSection section)
    {
        int remaining = props.Lane.Remaining(section);
        var verbs = props.Verbs;
        return new BoxEl
        {
            Key = "stagemore:" + QueueSections.Tag(section),
            // scaled like every other stage slot: height + margins sum to ExtentOf's More extent (the virtualizer's offsets)
            Direction = 0, Height = Px(ClassicQueueRules.MoreRowH), Gap = Px(Spacing.S), AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            BlocksDragArm = true, Margin = new Edges4(0f, Px(Spacing.XS), 0f, Px(Spacing.XXS)), Corners = Radii.ControlAll,
            Fill = Ink.GlassRest, HoverFill = Ink.GlassHover, PressedFill = Ink.GlassPressed,
            Role = AutomationRole.Button, Cursor = CursorId.Hand, Focusable = true, OnClick = () => verbs.ShowMore(section),
            Layout = LayoutTransition.Slide,
            Children =
            [
                new TextEl(Icons.ChevronDown) { Size = Px(12f), FontFamily = Tok.Definition.Fonts.Icon, Color = Ink.InkSecondary },
                new TextEl("·  " + remaining) { Size = Px(12f), LineHeight = Px(16f), Color = Ink.InkTertiary },
            ],
        };
    }

    static BoxEl StageGlyph(string glyph, Action onClick) => new()
    {
        Width = Controls.IconButtonSize, Height = Controls.IconButtonSize, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
        Corners = Radii.ControlAll, Fill = Ink.GlassRest, HoverFill = Ink.GlassHover, PressedFill = Ink.GlassPressed,
        BrushTransitionMs = Design.Motion.Faster,
        HoverScale = R.Motion.ScaleEmphatic.Hover, PressScale = R.Motion.ScaleEmphatic.Press,
        Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand, OnClick = onClick,
        Children = [new TextEl(glyph) { Size = ClassicQueueRules.GlyphSize, FontFamily = Tok.Definition.Fonts.Icon, Color = Ink.InkSecondary, HoverColor = Ink.Ink }],
    };
}
