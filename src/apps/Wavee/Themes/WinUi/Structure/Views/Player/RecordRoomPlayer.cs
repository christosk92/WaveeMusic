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
using RR = Wavee.Themes.WinUi.RecordRoomRules;

namespace Wavee.Themes.WinUi;

/// <summary>The sidebar's expanded face. The panel host owns each mode, so shortcuts, playback changes
/// and a resize into the compact player all see the same queue, lyrics and picker state.</summary>
internal sealed class RecordRoomPlayer : Component
{
    Func<Element>? _cover;
    readonly Signal<bool> _sleeve = new(true);

    public override Element Render()
    {
        var shell = UseProps<ShellFrameProps>();
        var bar = shell.PlayerBar;
        var panel = shell.Panel;
        var np = panel.NowPlaying;
        var v = bar.Host.Use(Context);
        var state = panel.Read();
        var mode = state.Open && RR.InPlayer(state) ? state.Body : PanelMode.NowPlaying;
        bool list = mode is PanelMode.Queue or PanelMode.Lyrics;
        bool picking = !list && np.Picking();
        var track = np.NowTrack();
        int slot = track.Slot, artist = Rail.NowPlayingArtist(track).Slot;
        UseEffect(() => np.DemandNowPlaying(slot, artist), DepKey.From(slot, artist));
        np.SubscribeEntities();
        var overlay = UseContext(Overlay.Service);
        var like = UseRef<NodeHandle>(default);
        var input = UseContext(InputHooks.Current);
        var transport = UseRef<NodeHandle>(default);
        var begin = UseContext(SharedTransition.Begin);
        var previous = UseRef((0, false));
        int playingSlot = v.Face.IsNone ? 0 : v.Face.Slot;
        UseLayoutEffect(() =>
        {
            var (oldSlot, wasLiked) = previous.Value;
            previous.Value = (playingSlot, v.Liked);
            if (bar.LikePops(oldSlot, wasLiked, playingSlot, v.Liked) && v.LikeLit
                && !like.Value.IsNull && Context.Anim is { } anim) anim.IconSwapIn(like.Value);
        }, DepKey.From(playingSlot, v.Liked ? 1 : 0));
        var height = shell.Viewport.Value.Height;
        var width = shell.SidebarPresentedWidth.Value;
        var shown = np.ShownStyle();
        bool cover = shown == Rail.PlayerCatalog.Cover;
        bool saved = ThemeHost.Options.Get(RecordRoomStructure.Sleeve.Key);
        if (!picking) _sleeve.SetIfChanged(saved);
        var jacket = cover && _sleeve.Value ? Loc.Get(Strings.Theme.Recordroom.Jacket) : null;
        void Done()
        {
            if (np.ShownStyle() == Rail.PlayerCatalog.Cover && saved != _sleeve.Peek())
                ThemeHost.Request(RecordRoomStructure.Sleeve.Id, _sleeve.Peek());
            np.Style.Done();
        }
        var top = list
            ? new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Padding = RR.Inset, Shrink = 0f,
                Children =
                [
                    R.Type.Heading(WinUiPanel.Word(mode)) with { Grow = 1f },
                    ToolTip.Wrap(WinUiPlayerBar.Button(Icons.ChromeClose, panel.Close, true, false, PL.ToolBox, PL.ToolBox, PL.Glyph)
                        with { Key = "room.close" }, WinUiPanel.Word(PanelMode.NowPlaying)),
                ],
            }
            : new BoxEl
            {
                Direction = 1, Padding = RR.Inset, Shrink = 0f,
                Children = [WinUiNowPlayingHero.Head(np.Style, picking, shown, bleeds: false, jacket, Done)],
            };

        Element face;
        if (list)
        {
            face = WinUiPanel.Body(panel, state, mode, sheet: false);
        }
        else
        {
            _cover ??= () => Embed.Comp(new CoverProps(np, _sleeve), static () => new RoomCover());
            float side = RR.StageWidth(width, height, picking);
            bool artLink = !picking && cover && v.ArtNav;
            var stage = new BoxEl
            {
                Key = "room.art", Direction = 1, Width = side, AlignSelf = FlexAlign.Center, Shrink = 0f,
                OnClick = artLink ? bar.NavigateArt : null, Cursor = artLink ? CursorId.Hand : null,
                Focusable = artLink, Role = artLink ? AutomationRole.Hyperlink : AutomationRole.None,
                Children = [np.Stage(RR.Pad * 2f, _cover, R.Shape.All(ShapeRole.Cover))],
            };
            Element? choice = picking && cover ? new BoxEl
            {
                Key = "room.sleeve", Direction = 0, Justify = FlexJustify.Center, MinWidth = 0f,
                Children = [CheckBox.Create(Loc.Get(Strings.Theme.Recordroom.Sleeve), _sleeve)],
            } : null;
            face = new BoxEl
            {
                Direction = 1, Grow = 1f, MinHeight = 0f, Justify = FlexJustify.Center, Gap = RR.Gap,
                Children = picking
                    ? [stage, new BoxEl { Direction = 1, Padding = RR.Sides, Children = [WinUiNowPlayingHero.Strip(np.Style, shown, np.NowArtUrl, jacket, choice)] }]
                    : [stage.WithContextMenu(overlay, () => bar.Verbs.NowPlayingMenu())],
            };
        }

        var middle = new BoxEl
        {
            Key = "room.body." + mode, Direction = 1, Grow = 1f, Shrink = 1f, MinHeight = 0f, ClipToBounds = true,
            Enter = Design.Reduced ? null : WinUiScreenMotion.SwapFade,
            Transition = WinUiScreenMotion.SwapFadeMotion, Children = [face],
        };
        var controls = new List<Element>();
        if (!picking)
        {
            controls.Add(Identity(bar, v, np, list, jacket is not null).WithContextMenu(overlay, () => bar.Verbs.NowPlayingMenu()));
            if (!list && np.Source() is { HasSource: true } source)
                controls.Add(Source(source));
        }
        if (v.OwnsTransport)
        {
            controls.Add(new BoxEl
            {
                Key = "room.seek", Direction = 0, AlignItems = FlexAlign.Center, Gap = PL.SeekGap, Height = WinUiTransportLayout.SeekHitHeight,
                Children = [bar.TimeText(false), new BoxEl { Direction = 0, Grow = 1f, MinWidth = 0f, Children = [bar.SeekBar()] }, bar.TimeText(true)],
            });
            controls.Add(WinUiPlayerBar.RoomTransport(bar, v, like));
        }
        var body = new BoxEl
        {
            Direction = 1, Grow = 1f, MinHeight = 0f, Justify = FlexJustify.Center, ClipToBounds = true,
            Children =
            [
                middle with { Grow = list || picking ? 1f : 0f },
                new BoxEl
                {
                    Key = "room.controls", Direction = 1, Padding = RR.Inset, Shrink = 0f, Gap = RR.Gap,
                    Focusable = true, OnRealized = h => transport.Value = h, OnPointerPressed = static _ => { },
                    OnKeyDown = e => bar.OnKey(e, input.GetFocus?.Invoke() == transport.Value),
                    Children = controls.ToArray(),
                },
            ],
        };
        return new BoxEl
        {
            Key = "room.player", Direction = 1, Grow = 1f, MinHeight = 0f, MinWidth = 0f, ClipToBounds = true,
            DropTarget = bar.Verbs.OsDrop, Gradient = RR.Wash(np.NowArtUrl()),
            Children =
            [
                top, body,
                new BoxEl
                {
                    Direction = 1, Padding = RR.Inset, Shrink = 0f,
                    Children = [WinUiPlayerBar.RoomTools(bar, v, begin)],
                },
            ],
        };
    }

    private static BoxEl Identity(PlayerBarProps bar, PlayerBarView v, NowPlayingHeroProps np, bool compact, bool jacket)
    {
        var title = bar.TitleText();
        var name = new BoxEl
        {
            Key = "room.track", Direction = 1, MinWidth = 0f, Cursor = v.TitleNav ? CursorId.Hand : null,
            Role = v.TitleNav ? AutomationRole.Hyperlink : AutomationRole.None, Focusable = v.TitleNav,
            OnClick = v.TitleNav ? bar.NavigateTitle : null,
            Children = [new TextEl(title)
            {
                Size = compact ? WinUiPanelBodies.HeroTitleSize : RR.Title,
                LineHeight = compact ? WinUiPanelBodies.HeroTitleLine : RR.TitleLine,
                TextAlign = compact ? TextAlign.Start : TextAlign.Center,
                MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Wrap = TextWrap.NoWrap,
                Weight = WinUiPanelBodies.HeroTitleWeight, Color = WinUiPlayerBar.InkOf(bar.TitleInk()), MinWidth = 0f,
            }],
        };
        var lines = new BoxEl
        {
            Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Gap = WinUiPanelBodies.HeroMetaGap,
            Children =
            [
                name,
                Credits(bar, np, compact),
            ],
        };
        if (!compact)
            return new BoxEl
            {
                Direction = 0, MinWidth = 0f, Draggable = v.Draggable ? Drag.Source(bar.DragPayload) : null,
                Children = [lines],
            };
        bool disc = jacket && !string.IsNullOrEmpty(v.ArtUrl);
        var thumb = Controls.Artwork(v.ArtUrl, RR.Thumb, RR.Thumb, PL.ArtCorner) with { Key = v.ArtKey };
        return new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = PL.IdGap, MinWidth = 0f,
            Draggable = v.Draggable ? Drag.Source(bar.DragPayload) : null,
            Children = [new BoxEl
            {
                Key = "room.thumb", Width = disc ? RR.Thumb * RR.CoverRatio : RR.Thumb, Height = RR.Thumb, Shrink = 0f,
                OnClick = bar.OpenNowPlaying, Cursor = CursorId.Hand, Role = AutomationRole.Button, Focusable = true,
                ZStack = true, Children = disc
                    ? [RR.Disc(RR.Thumb * RR.DiscRatio), new BoxEl { JustifySelf = FlexAlign.Start, Width = RR.Thumb, Children = [thumb] }]
                    : [thumb],
            }, lines],
        };
    }

    private static Element Credits(PlayerBarProps bar, NowPlayingHeroProps np, bool compact)
    {
        var track = np.NowTrack();
        if (!track.IsValid || Track.CreditSpans(track, np.GoTo, Tok.TextSecondary) is not { } spans)
            return Embed.Comp(new WinUiPlayerBar.CreditsProps(bar, Linked: true), static () => new WinUiCredits());
        var album = track.Album;
        if (album.IsValid && album.Title.Length > 0)
        {
            string title = album.Title;
            var uri = album.Uri;
            spans = [.. spans, new TextSpan(" · ", Color: Tok.TextTertiary),
                new TextSpan(title, OnClick: () => np.GoTo(uri, title))];
        }
        return new SpanTextEl(spans)
        {
            Key = "room.credits", Size = WinUiPanelBodies.HeroArtistSize, LineHeight = WinUiPanelBodies.HeroArtistLine,
            Color = Tok.TextSecondary, TextAlign = compact ? TextAlign.Start : TextAlign.Center,
            Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
        };
    }

    private static BoxEl Source(PanelSourceFacts source) => new()
    {
        Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Gap = RR.Gap, MinWidth = 0f,
        Children =
        [
            new TextEl(source.PlayingFrom) { Color = Tok.TextSecondary, Size = PL.SubSize, MaxLines = 1, Shrink = 0f },
            new SpanTextEl([new TextSpan(source.Name, OnClick: source.Open)])
            {
                Size = PL.SubSize, Color = Tok.AccentTextPrimary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
            },
        ],
    };
}

internal static partial class WinUiPlayerBar
{
    private static readonly OverflowCommand[] RoomCommands = [OverflowCommand.Mini, OverflowCommand.FullScreen, OverflowCommand.Mute];
    private static readonly OverflowCommand[] RoomVideoCommands = [.. RoomCommands, OverflowCommand.Video];

    internal static Element RoomTransport(PlayerBarProps bar, PlayerBarView v, Ref<NodeHandle> like)
    {
        var verbs = bar.Verbs;
        var more = new MoreProps(bar, v.HasVideo ? RoomVideoCommands : RoomCommands, false, false, v.PrevEnabled);
        return new BoxEl
        {
            Key = "room.transport", Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.SpaceBetween,
            Children =
            [
                HeartSlot(bar, v, like),
                v.Episode ? StepButton(bar, -PL.SeekStepMs, v.SeekStepEnabled, PL.ToolBox)
                    : v.Dj is { } dj ? DjPick(dj)
                    : ToolTip.Wrap(Button(Icons.Shuffle, () => verbs.ToggleShuffle(), v.CanTransport && v.ShuffleLock is null,
                        v.Shuffle, PL.ToolBox, PL.ToolBox, PL.Glyph), v.ShuffleLock ?? Loc.Get(Strings.Player.Shuffle)),
                ToolTip.Wrap(Button(Icons.Previous, () => verbs.Previous(), v.PrevEnabled, false, PL.ToolBox, PL.ToolBox, PL.Glyph),
                    Loc.Get(Strings.Player.Previous)),
                PlayCircle(bar, v, RR.Play) with { Key = PL.PlayKey },
                v.Episode ? StepButton(bar, PL.SeekStepMs, v.SeekStepEnabled, PL.ToolBox)
                    : ToolTip.Wrap(Button(Icons.Next, () => verbs.Next(), v.NextEnabled, false, PL.ToolBox, PL.ToolBox, PL.Glyph),
                        Loc.Get(Strings.Player.Next)),
                v.Episode ? Embed.Comp(bar, static () => new WinUiEpisodeSpeed())
                    : ToolTip.Wrap(Button(v.RepeatGlyph, () => verbs.CycleRepeat(), v.CanTransport && v.RepeatLock is null, v.RepeatOn,
                        PL.ToolBox, PL.ToolBox, PL.Glyph), v.RepeatLock ?? Loc.Get(Strings.Player.Repeat)),
                Embed.Comp(more, static () => new WinUiMoreMenu()),
            ],
        };
    }

    internal static Element RoomTools(PlayerBarProps bar, PlayerBarView v, Action<string>? begin) => new BoxEl
    {
        Key = "room.tools", Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Gap = PL.ToolGap,
        Children =
        [
            FluentGpu.Controls.Button.Subtle(Loc.Get(v.Episode ? Strings.Podcast.Reader.Transcript : Strings.Player.Lyrics), bar.OpenLyrics)
                with { Key = PL.LyricsKey, IsEnabled = (v.Lit & RightSlot.Lyrics) != 0, Fill = v.LyricsOpen ? Tok.FillSubtleSecondary : ColorF.Transparent },
            FluentGpu.Controls.Button.Subtle(Loc.Get(Strings.Player.Queue), bar.OpenQueue)
                with { Key = PL.QueueKey, Fill = v.QueueOpen ? Tok.FillSubtleSecondary : ColorF.Transparent },
            new BoxEl { Grow = 1f },
            Embed.Comp(new DevicesProps(bar, false), static () => new WinUiDevicesButton()),
            Embed.Comp(new VolumeProps(bar, true), static () => new WinUiVolumeButton()),
            Tool(bar, v, RightSlot.Expand, begin),
        ],
    };
}

internal sealed record CoverProps(NowPlayingHeroProps NowPlaying, IReadSignal<bool> Sleeve);

internal sealed class RoomCover : Component
{
    public override Element Render()
    {
        var props = UseProps<CoverProps>();
        var np = props.NowPlaying;
        float side = UseMeasuredWidth().Value;
        bool sleeve = props.Sleeve.Value && np.ShownStyle() == Rail.PlayerCatalog.Cover && !string.IsNullOrEmpty(np.NowArtUrl());
        var art = new ImageEl
        {
            Source = Prop.Of(() => np.NowArtUrl() ?? ""), Fit = ImageFit.Cover,
            DecodePx = WinUiPanelBodies.HeroDecodePx, AspectRatio = 1f, AlignSelf = FlexAlign.Stretch,
            Corners = R.Shape.All(ShapeRole.Cover), Placeholder = Prop.Of(() => WinUiHeroWash.Of(np.NowArtUrl())),
        };
        if (!sleeve || !float.IsFinite(side) || side <= 0f)
            return new BoxEl { Direction = 1, AspectRatio = 1f, AlignSelf = FlexAlign.Stretch, Children = [art] };

        float size = MathF.Floor(side / RR.CoverRatio);
        return new BoxEl
        {
            Direction = 1, AspectRatio = 1f, AlignSelf = FlexAlign.Stretch, Justify = FlexJustify.Center,
            Children = [new BoxEl
            {
                ZStack = true, Height = size, Shrink = 0f,
                Children =
                [
                    RR.Disc(size * RR.DiscRatio),
                    new BoxEl
                    {
                        Width = size, Height = size, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Start,
                        Direction = 1, Corners = R.Shape.All(ShapeRole.Cover), Shadow = RR.PaperShadow, Children = [art],
                    },
                ],
            }],
        };
    }
}
