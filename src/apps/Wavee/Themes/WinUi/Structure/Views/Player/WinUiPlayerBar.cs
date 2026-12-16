// ── Themes/WinUi/Structure/Views/Player/WinUiPlayerBar.cs — WinUI's `Player.Bar` (P6 W4a) ─────────────────────────────────────────────
//
// Boards Shell-Player, W-PlayerLight and the player table of W-Tiers. On the window's Mica (the style's player-bar layer) under a 1-px divider:
//
//   THE BAR (Compact 641 up, 72 tall): three columns in a 16 inset,
//     identity   the 48 cover (a link to the context; a film badge for a video) · the title (Body Strong, a link to the album or show) over the
//                artists (Caption, secondary) and, from Medium, "Playing on <device>" for a remote output · the 40 heart
//     centre    the level's seek column (300 / 420 / 520 / 720), the transport CENTRED over the seek row:
//                  transport 36   shuffle · previous · the 36 accent play circle · next · repeat (an episode: previous · -10 · play · +10 · next)
//                  seek 24        elapsed · the rail · remaining (40 slots either side)
//     tools      flush right, 4 apart: the episode speed · lyrics · queue · devices ("This PC" with its name at Huge) · mute · the volume slider
//                (96, 128 at Huge) · the video split · full screen · ⋯. A pane on show plates its button (the subtle fill).
//   At Compact the columns are `1fr 300 auto` 16 apart; from Medium the centre sits on the bar's centre line (`1fr | column | 1fr`, twin side
//   columns each at least the tools' width, the column between the 300 floor and the level's). Nothing in the row is sized by the track: the
//   lines are the level's slot (`MetaW`), every tool slot is the level's (the video split disabled in place without a video), so a skip moves
//   nothing.
//
//   THE MINI BAR (Compact window, 64 tall): the 2-px accent progress edge along the top, then ONE door to the now-playing sheet (the 40 cover
//   and the two lines; a remote output says "Playing on <device>" in the accent instead of the artists) · the heart · play · next (+10 for an
//   episode) · ⋯, which lists what the bar no longer shows (previous, shuffle, repeat, lyrics, queue, devices, mute, full screen).
//
// THE TIERS (`Rules\Tiers.Player.cs`). The level is the core's (the window width through the policy's levels, clamped to the window tier); the
// look is found from it. One element tree for every level: each control keeps its key, so a crossing fades the ones that come or go and FLIPs
// the rest over 167 ms; the bar's height changes only on the 641 crossing (64 ↔ 72), easing through real layout so the page above follows.
//
// THE CORE HALF RUNS FIRST: `props.Host.Use(ctx.Hooks)` runs the bar's bookkeeping hooks and answers the decided `PlayerBarView`; every hook below
// runs in every form, in the same order. The bar root is the layout firewall (`IsolateLayout`). The seek rail and the time labels are the core
// hosts `props.SeekBar` / `props.TimeText` (they mount `Player.SeekRail` / `Player.TimeLabel`, `WinUiTransport.cs`).

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;

using PL = Wavee.Themes.WinUi.WinUiPlayerLayout;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's play bar.</summary>
internal static partial class WinUiPlayerBar
{
    /// <summary>The registered template of <see cref="ViewKeys.PlayerBar"/>.</summary>
    public static Element Template(PlayerBarProps props, in ViewContext ctx)
    {
        var rc = ctx.Hooks;
        var verbs = props.Verbs;

        // ── the core half: its hooks, then the decided view ──
        var v = props.Host.Use(rc);
        var m = v.Metrics;
        var window = ctx.WindowTier();   // the window's tier alone: a content-tier crossing (a docking panel's slide) re-renders nothing here
        var look = WinUiPlayerTiers.LookOf(m, window);
        bool mini = look.Mini;
        bool reduced = ctx.Reduced;

        // ── hooks (positional, stable order, every form) ──
        var titleLinkHover = rc.UseSignal(false);
        var likeNode = rc.UseRef<NodeHandle>(default);
        var likePrevious = rc.UseRef((0, false));
        var metaNode = rc.UseRef<NodeHandle>(default);
        var facePrevious = rc.UseRef<EntityRef>(default);
        var videoAnchor = rc.UseRef<NodeHandle>(default);
        var videoMenu = rc.UseRef<OverlayHandle?>(null);
        var overlay = rc.UseContext(Overlay.Service);
        var input = rc.UseContext(InputHooks.Current);
        var begin = rc.UseContext(SharedTransition.Begin);
        var barNode = rc.UseRef<NodeHandle>(default);
        float artScale = rc.UseContext(Viewport.Scale);
        var marquees = rc.UseRef<Marquee.Group?>(null);   // the title and the artists: one line moves at a time, the title first
        marquees.Value ??= new Marquee.Group();
        // The play button and the volume control: the shortcuts and normalization hints' TeachingTips point at them (design 6.3 #5, #13).
        var playNode = rc.UseRef<NodeHandle>(default);
        var volumeNode = rc.UseRef<NodeHandle>(default);
        var hintAnchors = rc.UseRef<HintAnchors?>(null);
        hintAnchors.Value ??= new HintAnchors(playNode, volumeNode, barNode);
        var anchors = hintAnchors.Value;

        // The heart pops on the same playable's save edge only, on the captured node.
        int playingSlot = v.Face.IsNone ? 0 : v.Face.Slot;
        rc.UseLayoutEffect(() =>
        {
            var (previousSlot, previouslyLiked) = likePrevious.Value;
            likePrevious.Value = (playingSlot, v.Liked);
            if (props.LikePops(previousSlot, previouslyLiked, playingSlot, v.Liked) && v.LikeLit
                && !likeNode.Value.IsNull && rc.Anim is { } anim)
                anim.IconSwapIn(likeNode.Value);
        }, DepKey.From(playingSlot, v.Liked ? 1 : 0));

        // The face's one authored change: the text cross-fades when the identity it states swaps (never into or out of a hold).
        var faceRef = v.Face;
        rc.UseLayoutEffect(() =>
        {
            var was = facePrevious.Value;
            facePrevious.Value = faceRef;
            if (was.IsNone || faceRef.IsNone || was.Equals(faceRef)) return;
            if (metaNode.Value.IsNull || rc.Anim is not { } anim) return;
            anim.Animate(metaNode.Value, AnimChannel.Opacity, 0f, 1f, PL.FaceSwap.EffectiveDurationMs(AnimChannel.Opacity), Easing.FluentDecelerate);
        }, DepKey.From((int)faceRef.Kind, faceRef.Slot));

        // ── the identity ──────────────────────────────────────────────────────────────────────────────────────────────
        var meta = MetaColumn(props, v, mini, look.MetaW, titleLinkHover, metaNode, marquees.Value, anchors.OnLossless);
        var cover = Controls.Artwork(v.ArtUrl, look.Art, look.Art, PL.ArtCorner, morphKey: props.ArtMorphKey, scale: artScale,
            keepWhileHidden: true) with { Key = v.ArtKey };
        var art = new BoxEl
        {
            Key = "art", Width = look.Art, Height = look.Art, Shrink = 0f, ZStack = true, Animate = PL.MoveMotion,
            Cursor = !mini && v.ArtNav ? CursorId.Hand : null,
            OnClick = !mini && v.ArtNav ? props.NavigateArt : null,
            Role = !mini && v.ArtNav ? AutomationRole.Hyperlink : AutomationRole.None,
            Focusable = !mini && v.ArtNav,
            HitTestVisible = !mini,
            Children = v.HasVideo ? [cover, FilmBadge()] : [cover],
        };

        Element heart = HeartSlot(props, v, likeNode);

        // The bar's slot: its height (the Mini's 64 at Compact, 72 elsewhere; it eases through real layout on the 641 crossing, anchored at the
        // foot), the layout firewall, the bar's focus and key map, the Mica layer, the 1-px divider on top and, in the Mini bar, the 2-px accent
        // progress edge over the divider (it fades in and out with the form).
        Element[] hints = [];
        Element Bar(Element body) => new BoxEl
        {
            // The slot changes height on the 641 crossing (64 <-> 72) through real layout (a size channel, anchored at the foot): the page above
            // yields frame by frame and the bar, fixed to the foot, is revealed from the bottom up (as Zune's slot, ZT2).
            Direction = 1, Justify = FlexJustify.End, Height = WinUiPlayerTiers.HeightOf(window), Shrink = 0f, IsolateLayout = true,
            ClipToBounds = true, Animate = reduced ? null : WinUiPlayerTiers.SlotMotion,
            Children =
            [
                new BoxEl
                {
                    Key = PL.BarKey, Direction = 1, ZStack = true, Height = WinUiPlayerTiers.HeightOf(window), Shrink = 0f, Fill = R.Layer.PlayerBar,
                    Focusable = true, FocusVisualMargin = Edges4.All(Spacing.XXS), DropTarget = verbs.OsDrop,
                    OnRealized = node => barNode.Value = node,
                    // A press on the bar's own ground takes its key map: the press handler makes that ground a press target, and the engine's
                    // pointer focus focuses the bar without its ring (the board's bar has only its top divider); Tab still lands on it with the
                    // keyboard focus visual. NOT OnClick: that made the bar a button, so a focused bar spent Space on its own activation and
                    // never reached the key map (#232).
                    OnPointerPressed = static _ => { },
                    OnKeyDown = e => props.OnKey(e, input.GetFocus?.Invoke() == barNode.Value),
                    Children = mini
                        ? [Body(body), Divider(), ProgressEdge(props, v), .. hints]
                        : [Body(body), Divider(), .. hints],
                },
            ],
        };

        // ── THE FORM. ONE tree in every form: the Mini bar is the same row as the full bar with the identity turned into the door to the sheet,
        // the transport cut to play and next, the seek row gone and the tools cut to ⋯, so what survives the 641 crossing (the cover, the lines,
        // the heart, play, next, ⋯) keeps its node and glides into its new place, and what comes or goes fades in place. The two forms were two
        // trees: the cover, the lines, the heart, play, next and ⋯ re-mounted on every crossing.

        // ── the identity: the cover and the lines (the Mini bar's door to the sheet), then the heart ─────────────────────────────────────────
        var identityKids = new List<Element>(2) { art };
        if (v.ShowTitleBlock) identityKids.Add(meta);
        var identity = new BoxEl
        {
            Key = PL.DoorKey, Grow = mini ? 1f : 0f, Shrink = 1f, MinWidth = 0f, Height = mini ? PL.DoorH : float.NaN,
            Direction = 0, AlignItems = FlexAlign.Center, Gap = PL.IdGap,
            Padding = mini ? new Edges4(0f, 0f, PL.DoorPadRight, 0f) : default, Corners = CornerRadius4.All(PL.ButtonCorner), ClipToBounds = true,
            HoverFill = mini ? Tok.FillSubtleSecondary : ColorF.Transparent, PressedFill = mini ? Tok.FillSubtleTertiary : ColorF.Transparent,
            BrushTransitionMs = Design.Motion.Faster,
            Role = mini ? AutomationRole.Button : AutomationRole.None, Focusable = mini, AllowFocusOnInteraction = false,
            Cursor = mini ? CursorId.Hand : null, OnClick = mini ? props.OpenNowPlaying : null,
            Animate = PL.MoveMotion,
            Children = identityKids.ToArray(),
        };
        var leftKids = new List<Element>(3) { identity };
        if (v.ShowLikeSlot) leftKids.Add(heart);
        BoxEl left = new BoxEl
        {
            Key = PL.LeftKey, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, Direction = 0, AlignItems = FlexAlign.Center,
            Gap = mini ? PL.MiniGap : PL.IdGap,
            Animate = PL.MoveMotion, ClipToBounds = true,
            Draggable = v.Draggable ? Drag.Source(props.DragPayload) : null,
            Children = leftKids.ToArray(),
        };
        // Right-click / Menu key / long-press: the track menu over the now-playing target (the stage shares the seam).
        left = left.WithContextMenu(overlay, () => verbs.NowPlayingMenu());

        // ── the centre: the transport over the seek row (the Mini bar: play and next alone) ───────────────────────────────────────────────
        // The touch tier: the Mini bar's circle and next are the 40 floor (the board's 36 grows, owner rule).
        float transportH = mini ? PL.ToolBox : PL.TransportH;
        var transport = new List<Element>(7);
        if (v.OwnsTransport)
        {
            // AI DJ: "Let DJ pick" takes the shuffle slot's face while the DJ plays (the DJ locks shuffle anyway): a transport button like its
            // neighbours, so the identity's column keeps its width for the title. The slot node stays, so nothing in the row moves when the DJ
            // starts or ends; a level without the shuffle slot gives the DJ its own.
            DjChrome? dj = !mini && !v.Episode ? v.Dj : null;
            if (!mini && !v.Episode && (v.Slots & RightSlot.Shuffle) != 0)
                transport.Add(Lit(PL.ShuffleKey, dj is not null || (v.Lit & RightSlot.Shuffle) != 0, dj is not null
                    ? DjPick(dj) with { Key = PL.DjPickKey }
                    : ToolTip.Wrap(
                        Button(Icons.Shuffle, () => verbs.ToggleShuffle(), v.CanTransport && v.ShuffleLock is null, v.Shuffle, PL.TransportW, PL.TransportH, PL.Glyph),
                        v.ShuffleLock ?? Loc.Get(Strings.Player.Shuffle))));
            else if (dj is not null)
                transport.Add(Item(PL.DjPickKey, DjPick(dj)));
            if (!mini && v.ShowPrevNext)
                transport.Add(Item(PL.PrevKey, ToolTip.Wrap(
                    Button(Icons.Previous, () => verbs.Previous(), v.PrevEnabled, false, PL.TransportW, PL.TransportH, PL.Glyph), Loc.Get(Strings.Player.Previous))));
            if (!mini && v.Episode) transport.Add(Item("seek-back-10", StepButton(props, -PL.SeekStepMs, v.SeekStepEnabled, PL.TransportH)));
            transport.Add(PlayCircle(props, v, mini ? PL.ToolBox : PL.Play) with { Key = PL.PlayKey, OnRealized = anchors.OnPlay });
            if (v.Episode) transport.Add(Item("seek-forward-10", StepButton(props, PL.SeekStepMs, v.SeekStepEnabled, transportH)));
            if (!v.Episode && (mini || v.ShowPrevNext))
                transport.Add(Item(PL.NextKey, ToolTip.Wrap(
                    Button(Icons.Next, () => verbs.Next(), v.NextEnabled, false, mini ? PL.ToolBox : PL.TransportW, transportH, PL.Glyph),
                    Loc.Get(Strings.Player.Next))));
            if (!mini && !v.Episode && (v.Slots & RightSlot.Repeat) != 0)
                transport.Add(Lit(PL.RepeatKey, (v.Lit & RightSlot.Repeat) != 0, ToolTip.Wrap(
                    Button(v.RepeatGlyph, () => verbs.CycleRepeat(), v.CanTransport && v.RepeatLock is null, v.RepeatOn, PL.TransportW, PL.TransportH, PL.Glyph),
                    v.RepeatLock ?? Loc.Get(Strings.Player.Repeat))));
        }
        var centreKids = new List<Element>(2)
        {
            new BoxEl
            {
                Key = PL.TransportKey, Height = mini ? PL.ToolBox : PL.TransportRowH, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center,
                Justify = FlexJustify.Center, Gap = mini ? PL.MiniGap : PL.TransportGap, Animate = PL.MoveMotion, Children = transport.ToArray(),
            },
        };
        if (!mini) centreKids.Add(SeekRow(props, v, look));
        // From Medium the centre is the bar's centre (below): it starts from the 300 floor and fills toward the level's column first, its share
        // of the room many times the side columns'; at Compact and in the Mini bar it is the level's fixed column.
        bool centred = look.Level is not (WinUiBarLevel.Compact or WinUiBarLevel.Mini);
        var centre = new BoxEl
        {
            Key = PL.CentreKey, Width = !centred && !mini ? look.SeekW : float.NaN, Basis = centred ? PL.CentreMinW : float.NaN,
            Grow = centred ? PL.CentreFill : 0f, MaxWidth = centred ? look.SeekW : float.NaN,
            Shrink = 0f, Direction = 1, Justify = FlexJustify.Center, Animate = PL.MoveMotion,
            // A drop on the transport is PLAY NEXT: a front-insert, never an immediate playback change.
            DropTarget = Drop.Target<DragPayload>(Drag.Resource,
                accepts: static p => p.CanCopyTracks,
                onDrop: (p, session) => verbs.DropPlayNext(p),
                caption: static _ => Loc.Get(Strings.Drag.PlayNext),
                refusalCaption: static p => Loc.Get(p.Kind == DragKind.Artist ? Strings.Drag.CantAddArtist : Strings.Drag.NothingToAdd),
                visualPolicy: DropTargetVisualPolicy.Spotlight),
            Children = centreKids.ToArray(),
        };

        // ── the tools (the Mini bar: ⋯ alone, which lists what the bar no longer shows) ─────────────────────────────────────────────────
        var tools = new List<Element>(10);
        float toolsW = 0f;
        void AddTool(Element tool, float width)
        {
            if (tools.Count > 0) toolsW += PL.ToolGap;
            tools.Add(tool);
            toolsW += width;
        }
        if (mini) AddTool(Lit(PL.MoreKey, true, MoreMenu(props, v, mini: true)), PL.ToolBox);
        else
        {
            if (v.Episode && look.Speed && v.OwnsTransport)
                AddTool(Item(PL.SpeedKey, Embed.Comp(props, static () => new WinUiEpisodeSpeed())), PL.SpeedW);
            foreach (var slot in s_toolOrder)
            {
                if ((v.Slots & slot) == 0) continue;
                switch (slot)
                {
                    case RightSlot.Devices:
                        AddTool(Lit(PL.DevicesKey, (v.Lit & slot) != 0, Embed.Comp(new DevicesProps(props, look.DeviceLabel), static () => new WinUiDevicesButton())
                            with { Key = look.DeviceLabel ? "devices-label" : "devices-icon" }), look.DeviceLabel ? WinUiDevicesButton.LabelledW : PL.ToolBox);
                        break;
                    case RightSlot.VolumeSlider:
                        AddTool(Lit(PL.VolumeSliderKey, (v.Lit & slot) != 0, new BoxEl
                        {
                            Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center, Padding = new Edges4(PL.VolumeLead, 0f, 0f, 0f),
                            Children = [VolumeSlider.Create(props.Volume, props.SetVolume, new Slider.SliderOptions { ThumbToolTipValueConverter = props.VolumeText },
                                length: look.VolumeW, thickness: PL.VolumeThickness)],
                        }) with { OnRealized = anchors.OnVolume }, look.VolumeW + PL.VolumeLead);
                        break;
                    case RightSlot.Video:
                        // The level's slot whatever the track: disabled in place while the track has no video (never a hole, never a reflow).
                        AddTool(Lit(PL.VideoKey, (v.Lit & slot) != 0, VideoSplit(props, v, (v.Lit & slot) != 0 && v.HasVideo, overlay, videoAnchor, videoMenu)),
                            PL.SplitMainW + 1f + PL.SplitChevronW + 2f);
                        break;
                    case RightSlot.More:
                        AddTool(Lit(PL.MoreKey, (v.Lit & slot) != 0, MoreMenu(props, v, mini: false)), PL.ToolBox);
                        break;
                    case RightSlot.Volume when (v.Slots & RightSlot.VolumeSlider) == 0 && Tool(props, v, slot, begin) is BoxEl volume:
                        AddTool(volume with { OnRealized = anchors.OnVolume }, PL.ToolBox);   // no slider at this level: the hint points at the button
                        break;
                    default:
                        AddTool(Tool(props, v, slot, begin), PL.ToolBox);
                        break;
                }
            }
        }
        var right = new BoxEl
        {
            Key = PL.RightKey, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.End, Gap = PL.ToolGap,
            Animate = PL.MoveMotion, Children = tools.ToArray(),
        };
        // From Medium the centre sits on the bar's centre line (the board's `minmax(0, 1fr) column minmax(0, 1fr)`, WinUI's media transport):
        // the identity and the tools columns are twins (the same basis, the tools' width, and the same grow), so whatever room is left over
        // they take equal shares of it and the centre stays centred. The tools' width is the LEVEL's (every slot is reserved, the video split's
        // included), never the track's, so no skip moves a column. The room goes to the centre first (from the 300 floor up to the level's
        // column, `PL.CentreFill`); where the centre is at its column, `SpaceBetween` splits what is left on both sides of it, so the columns
        // keep their edges and the centre its line. Only below the floor (the low end of a level, under a hundred DIP) does the identity
        // give way and the centre sit left of the line, at a place that is still the window width's alone. At Compact and in the Mini bar the tools are
        // `auto` and the identity takes the rest. One column box at every level (its share is the level's), so the tools keep their nodes
        // across a level change.
        var rightColumn = new BoxEl
        {
            Key = "right-column", Grow = centred ? 1f : 0f, Shrink = 0f, Basis = centred ? toolsW : float.NaN, MinWidth = centred ? toolsW : 0f,
            Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.End, Animate = PL.MoveMotion, Children = [right],
        };
        if (centred) left = left with { Basis = toolsW };
        var row = new BoxEl
        {
            Key = PL.RowKey, Direction = 0, Grow = 1f, Shrink = 1f, MinWidth = 0f, AlignItems = FlexAlign.Center, Gap = look.ColumnGap,
            Justify = centred ? FlexJustify.SpaceBetween : FlexJustify.Start,
            Padding = mini ? PL.MiniPadding : PL.RowPadding,
            Children = [left, centre, rightColumn],
        };
        // The hints that point at the play button, the volume and the Lossless mark (out of layout: their tips float), only where the control is
        // drawn (the mark's tip: wherever the full bar's artists line holds the mark's place, so its confirmation outlives a "Hide badge"). The
        // bar is each tip's surface: the tip floats above the bar's top edge, never over its rows (the mark sits under the title).
        bool volumeShown = !mini && (v.Slots & (RightSlot.Volume | RightSlot.VolumeSlider)) != 0;
        hints = v.OwnsTransport && volumeShown
            ? [Hints.Pointer(HintSurfaces.PlayButton, anchors.Play, anchors.Bar), Hints.Pointer(HintSurfaces.PlayerVolume, anchors.Volume, anchors.Bar)]
            : v.OwnsTransport ? [Hints.Pointer(HintSurfaces.PlayButton, anchors.Play, anchors.Bar)]
            : volumeShown ? [Hints.Pointer(HintSurfaces.PlayerVolume, anchors.Volume, anchors.Bar)] : [];
        if (!mini && v.ShowTitleBlock && v.ShowArtistLine) hints = [.. hints, Hints.Pointer(HintSurfaces.PlayerBar, anchors.Lossless, anchors.Bar)];
        return Bar(row);
    }

    /// <summary>The play button's, the volume control's and the Lossless mark's nodes, captured once per bar with stable delegates (a TeachingTip's
    /// target), and the bar's own (the tips' surface: they float above its top edge).</summary>
    private sealed class HintAnchors
    {
        NodeHandle _lossless;
        public readonly Action<NodeHandle> OnPlay, OnVolume, OnLossless;
        public readonly Func<NodeHandle> Play, Volume, Lossless, Bar;

        public HintAnchors(Ref<NodeHandle> play, Ref<NodeHandle> volume, Ref<NodeHandle> bar)
        {
            OnPlay = h => play.Value = h;
            OnVolume = h => volume.Value = h;
            OnLossless = h => _lossless = h;
            Play = () => play.Value;
            Volume = () => volume.Value;
            Lossless = () => _lossless;
            Bar = () => bar.Value;
        }
    }

    /// <summary>The bar's row layer.</summary>
    private static BoxEl Body(Element row) => new() { Key = "body", Grow = 1f, Direction = 0, MinWidth = 0f, Children = [row] };

    /// <summary>The 1-px divider along the bar's top edge.</summary>
    private static BoxEl Divider() => new()
    {
        Key = "divider", Grow = 1f, Direction = 1, HitTestVisible = false,
        Children = [new BoxEl { Height = PL.DividerH, Shrink = 0f, Fill = Tok.StrokeDividerDefault }],
    };

    /// <summary>The Mini bar's 2-px accent progress edge over the bar's top edge (on the divider), the whole width; it fades in and out with the
    /// form. The edge seeks: the line's band (<see cref="WinUiTransportLayout.MiniScrubBand"/>, the template's) takes the pointer over the bar's
    /// top, the rest of the layer lets it through to the bar.</summary>
    private static BoxEl ProgressEdge(PlayerBarProps props, PlayerBarView v) => new()
    {
        Key = PL.EdgeKey, Direction = 1, Grow = 1f, HitTestPassThrough = true, Enter = PL.EdgeFade, Exit = PL.EdgeFade, Transition = PL.EdgeFadeMotion,
        Children =
        [
            v.TopEdgeSweeps || props.ProgressLine is null
                ? new BoxEl
                {
                    Height = WinUiTransportLayout.MiniProgressH, Shrink = 0f, Direction = 0, ClipToBounds = true, HitTestVisible = false,
                    Children = v.TopEdgeSweeps ? [ProgressBar.Indeterminate(v.Metrics.TopEdgeWidth)] : [new BoxEl { Grow = 1f }],
                }
                : new BoxEl { Shrink = 0f, Direction = 0, HitTestPassThrough = true, Children = [props.ProgressLine()] },
        ],
    };

    /// <summary>The seek row under the transport: the elapsed time, the rail and the remaining time; a load past the core's sweep delay fades
    /// the rail and runs the indeterminate sweep over its row (keeping the scrub state). It fades in and out with the form (the Mini bar has
    /// none), its height easing so the transport glides to the bar's middle.</summary>
    private static BoxEl SeekRow(PlayerBarProps props, PlayerBarView v, WinUiBarLook look)
    {
        var seekKids = new List<Element>(3);
        if (v.OwnsTransport)
        {
            if (v.ShowTimesElapsed) seekKids.Add(new BoxEl { Key = "elapsed", Shrink = 0f, Animate = PL.ItemMotion, Children = [props.TimeText(false)] });
            seekKids.Add(new BoxEl
            {
                Key = "seek", Direction = 0, Grow = 1f, Shrink = 1f, MinWidth = 0f, Animate = PL.MoveMotion,
                Opacity = v.TopEdgeSweeps ? 0f : 1f, Children = [props.SeekBar()],
            });
            if (v.ShowTimesRemaining) seekKids.Add(new BoxEl { Key = "remaining", Shrink = 0f, Animate = PL.ItemMotion, Children = [props.TimeText(true)] });
            if (v.TopEdgeSweeps) seekKids.Add(new BoxEl { Key = "sweep", Grow = 1f, HitTestVisible = false });
        }
        Element row = v.TopEdgeSweeps
            ? new BoxEl
            {
                Height = PL.SeekRowH, Shrink = 0f, ZStack = true,
                Children =
                [
                    new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = PL.SeekGap, Children = seekKids.ToArray() },
                    new BoxEl
                    {
                        Direction = 0, AlignItems = FlexAlign.Center, HitTestVisible = false,
                        Children = [new BoxEl { Grow = 1f, ClipToBounds = true, Direction = 0, Children = [ProgressBar.Indeterminate(look.SeekW)] }],
                    },
                ],
            }
            : new BoxEl
            {
                Height = PL.SeekRowH, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center, Gap = PL.SeekGap, Children = seekKids.ToArray(),
            };
        // The keyed box that comes and goes carries no size of its own (its row inside sets the 24): a leaving box with an authored size keeps its
        // room while it fades, which held the Mini bar's centre column at the full bar's seek width until the fade ended, then snapped it.
        return new BoxEl { Key = PL.SeekRowKey, Direction = 1, Shrink = 0f, Animate = PL.SeekRowMotion, Children = [row] };
    }

    /// <summary>The tools in the board's order (the core's slot bits are the presence; shuffle and repeat ride the transport).</summary>
    private static readonly RightSlot[] s_toolOrder =
    [
        RightSlot.Lyrics, RightSlot.Queue, RightSlot.Devices, RightSlot.Volume, RightSlot.VolumeSlider, RightSlot.Video, RightSlot.Mini, RightSlot.Expand, RightSlot.More,
    ];

    /// <summary>The title (a link to the album or the show), the artists (or, on a remote output, "Playing on …"; from Medium a third line).
    /// Each line is one slot of the column's width: a line that does not fit ends in an ellipsis with its full text in a tooltip, or, with
    /// the app's marquee setting on, the title and the artists are marquees of one group (the start at rest, a pass now and then, one line moving
    /// at a time). The artists line of the full bar ends in the Lossless mark ("Artist · Lossless") while a lossless stream plays, its holder
    /// captured by <paramref name="losslessRealized"/> (the badge tip's anchor).</summary>
    private static BoxEl MetaColumn(PlayerBarProps props, PlayerBarView v, bool mini, float metaW, Signal<bool> titleLinkHover, Ref<NodeHandle> metaNode,
                                    Marquee.Group marquees, Action<NodeHandle> losslessRealized)
    {
        const string titleKey = "np-title", artistsKey = "np-artists";
        Prop<ColorF> titleInk = Prop.Of(() => !mini && titleLinkHover.Value && props.TitleHasRoute() ? Tok.AccentTextPrimary : InkOf(props.TitleInk()));
        var titleRun = new TextEl(Prop.Of<string>(props.TitleText))
        {
            Size = PL.TitleSize, LineHeight = PL.TitleLine, Weight = PL.TitleWeight, Color = titleInk,
            Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
        };
        long face = ((long)v.Face.Kind << 32) | (uint)v.Face.Slot;   // the stated playable: a new one restarts the marquees' passes
        // A column of the slot's width (never wider: Shrink), so the run is cut by its own ellipsis, not by the column's clip.
        BoxEl title = v.Marquee
            ? new BoxEl
            {
                Key = titleKey, Height = PL.TitleLine, Direction = 0, AlignItems = FlexAlign.Center, Shrink = 1f, MinWidth = 0f,
                Children = [Marquee.Of(Prop.Of<string>(props.TitleText), MarqueeStyle(PL.TitleSize, PL.TitleWeight, titleInk), marquees, order: 0, identity: face)],
            }
            : new BoxEl { Key = titleKey, Direction = 1, Shrink = 1f, MinWidth = 0f, ClipToBounds = true, Children = [titleRun] };
        if (v.TitleNav && !mini)
            title = title with
            {
                Cursor = CursorId.Hand, OnClick = props.NavigateTitle, Role = AutomationRole.Hyperlink, Focusable = true,
                OnHoverMove = _ => { if (!titleLinkHover.Peek()) titleLinkHover.Value = true; },
                OnPointerExit = () => { if (titleLinkHover.Peek()) titleLinkHover.Value = false; },
            };

        // A scrolling title shows itself in full; a plain one carries its full text in a tooltip while it is cut.
        var kids = new List<Element>(3) { v.Marquee ? title : Controls.TrimTip(title, props.TitleText(), titleRun) with { Key = titleKey } };
        // The Mini bar's second line is the artists or, while the output plays on another device, "Playing on" in their place: the two cross-fade
        // in the one slot (PL.LineSwap), never a cut.
        if (mini && props.DeviceIsRemote())
            kids.Add(new BoxEl
            {
                Key = "remote-device-line", Direction = 1, MinWidth = 0f, Enter = PL.LineSwap, Exit = PL.LineSwap, Transition = PL.LineSwapMotion,
                Children = [Embed.Comp(new RemoteProps(props, Accent: true), static () => new WinUiRemoteLine())],
            });
        else if (v.ShowArtistLine)
        {
            // THE LOSSLESS MARK rides the line's end in the full bar ("Artist · Lossless"): the names come first, the mark right after them. It
            // moves nothing: the lines are the level's slot, so the heart and the column never follow the text, and the names give way inside the
            // slot as the line already does (the fitted line cut to the slot less the mark, the marquee shrunk to it and scrolling). Its holder is
            // in the Mini bar's line too, kept empty: one tree across the 641 crossing.
            BoxEl line = v.Marquee
                ? new BoxEl
                {
                    Key = artistsKey, Height = PL.SubLine, Direction = 0, AlignItems = FlexAlign.Center, MinWidth = 0f,
                    Children =
                    [
                        // The full bar's names hug their width (shrinking to the line less the mark), so the mark sits right after them.
                        Marquee.Content(Embed.Comp(new CreditsProps(props, Linked: !mini), static () => new WinUiCreditsRun()),
                                        Prop.Of(() => props.Credits().Line(PL.CreditSeparator)),
                                        MarqueeStyle(PL.SubSize, PL.SubWeight, Prop.Of(static () => Tok.TextSecondary)), marquees, order: 1, identity: face)
                            with { Key = "np-artists-line", Grow = mini ? 1f : 0f, Shrink = 1f },
                        Embed.Comp(new LosslessProps(props, losslessRealized, Shown: !mini), static () => new WinUiLosslessMark()) with { Key = LosslessKey },
                    ],
                }
                : new BoxEl
                {
                    Key = artistsKey, Direction = 1, ClipToBounds = true, MinWidth = 0f,
                    Children = [Embed.Comp(new CreditsProps(props, Linked: !mini, Lossless: losslessRealized, LosslessShown: !mini), static () => new WinUiCredits())],
                };
            // The Mini bar's line cross-fades with "Playing on" on the line itself: an exit with a set height (the marquee line's) fades where it
            // stands, it holds no space (FlexLayout's exit rule, audit B3bc), so no outer box of its own is needed.
            kids.Add(mini ? line with { Enter = PL.LineSwap, Exit = PL.LineSwap, Transition = PL.LineSwapMotion } : line);
        }
        if (!mini && v.RemoteLine)
            kids.Add(new BoxEl
            {
                Key = "remote-device-line", Direction = 1, Animate = PL.ItemMotion, MinWidth = 0f,
                Children = [Embed.Comp(new RemoteProps(props, Accent: false), static () => new WinUiRemoteLine())],
            });
        // AI DJ: the segment line ("DJ · Vibes") in the "playing on" line's place and look.
        else if (!mini && v.Dj is { } dj) kids.Add(DjLine(dj));

        // The full bar's lines are one slot of the level's width (`WinUiBarLook.MetaW`, narrower only where the window leaves less), never
        // the text's: a short title and a long one put the heart in the same place, so a skip moves nothing. The Mini bar's door takes the row.
        return new BoxEl
        {
            Key = "meta", Direction = 1, Width = mini ? float.NaN : metaW, Grow = mini ? 1f : 0f, Shrink = 1f, MinWidth = 0f, Justify = FlexJustify.Center,
            ClipToBounds = true,
            Animate = PL.MoveMotion, OnRealized = h => metaNode.Value = h,
            Children = kids.ToArray(),
        };
    }

    /// <summary>The bar's marquee look at WinUI's type: its pace and its cut edge's fade (the behaviour is the engine control's).</summary>
    static Marquee.Style MarqueeStyle(float size, ushort weight, Prop<ColorF> ink) => new()
    {
        FontSize = size, Weight = weight, Foreground = ink, Speed = PL.MarqueeSpeed, FadeBand = PL.MarqueeFade,
    };

    static ColorF InkOf(NowPlayingInk ink) => ink switch
    {
        NowPlayingInk.Secondary => Tok.TextSecondary,
        NowPlayingInk.Critical => Tok.SystemFillCritical,
        _ => Tok.TextPrimary,
    };

    /// <summary>The film badge over a video's cover (the bottom-right corner).</summary>
    private static Element FilmBadge() => new BoxEl
    {
        Direction = 0, Justify = FlexJustify.End, AlignItems = FlexAlign.End, HitTestVisible = false, Padding = Edges4.All(PL.FilmInset),
        Children =
        [
            new BoxEl
            {
                Width = PL.FilmBadge, Height = PL.FilmBadge, Shrink = 0f, Corners = CornerRadius4.All(PL.FilmCorner), Fill = PL.FilmFill,
                AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                Children = [new TextEl(Icons.Movie) { Size = PL.FilmGlyph, FontFamily = Tok.Definition.Fonts.Icon, Color = PL.FilmInk }],
            },
        ],
    };
}
