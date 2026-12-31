// ── Themes/Common/CommonMini.Options.cs — the mini player's options ──────────────────────────────────────────────────────────
//
// A window of its own beside the player, in the song's colours, for what the player's shape has no room for: every picture (the full screen's list), the four
// shapes, keep on top, the colour from the cover, where the music plays, and in the last row the controls of the tall column. It stays open while it is used, and
// the player beside it shows what each choice does; only a shape closes it, because the player it stands beside changes under it. A press beside it, Esc, the
// dots and a right-click close it. (The menu chrome is on purpose: it is the one the overlay host gives a window of its own, and this is taller than the player.)

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Theming.Contracts;

using M = Wavee.Themes.Common.CommonMiniRules;
using P = Wavee.Themes.Common.CommonStageParts;
using T = Wavee.Themes.Common.CommonPlayerTransport;

namespace Wavee.Themes.Common;

internal static partial class CommonMini
{
    /// <summary>What opens beside the window: the options and the player bar's own list of devices. Both leave the small window for a popup over the screen.</summary>
    sealed class Menus
    {
        public readonly Ref<NodeHandle> Window = new(default);
        /// <summary>The options are open.</summary>
        public readonly Signal<bool> Open = new(false);
        readonly Ref<OverlayHandle?> _devices = new(null);
        OverlayHandle? _options;
        IOverlayService? _overlay;
        MiniPlayerProps? _p;

        public void Bind(MiniPlayerProps p, IOverlayService overlay) => (_p, _overlay) = (p, overlay);

        public void ToggleOptions()
        {
            if (_options is { IsOpen: true } open) { open.Close(); return; }
            if (_overlay is not { } overlay || _p is not { } p) return;
            var style = StageStyle.Active;
            var colours = p.Stage.Colours.Peek();
            // over or under a low card; beside one that is about as tall as the options are
            var place = p.Place.Peek().Split ? FlyoutPlacement.TopEdgeAlignedRight : FlyoutPlacement.LeftEdgeAlignedBottom;
            var opened = overlay.Open(() => Window.Value, () => Ctx.Provide(Stage.StageContext, p.Stage, Embed.Comp(new WindowProps(p, this), static () => new Options())), place,
                new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss)
                {
                    ConstrainToRootBounds = false, PassThrough = () => Window.Value, PreserveFocusOnOpen = true,
                    // the options draw their own ground, which follows the song: this is only the shape under it
                    Plate = new PopupPlate { Fill = colours.Sheet, Acrylic = null, BorderWidth = 0f, Radius = style.SheetCorner, Padding = default },
                });
            Open.Value = true;
            p.OptionsOpen(true);
            opened.ClosedAction = () =>
            {
                if (_options is { } now && !ReferenceEquals(now, opened)) return;   // it was still fading out when the dots opened the next one
                _options = null;
                Open.Value = false;
                p.OptionsOpen(false);
            };
            _options = opened;
        }

        public void CloseOptions() => _options?.Close();

        /// <summary>The devices take the options' place.</summary>
        public void ToggleDevices()
        {
            CloseOptions();
            if (_overlay is { } overlay && _p is { } p) p.ToggleDevicePicker(overlay, Window, _devices);
        }
    }

    static readonly MiniShape[] s_shapes = [MiniShape.Strip, MiniShape.Wide, MiniShape.Square, MiniShape.Tall];

    static string NameOf(MiniShape shape) => Loc.Get(shape switch
    {
        MiniShape.Strip => Strings.Mini.Strip, MiniShape.Wide => Strings.Mini.Wide, MiniShape.Square => Strings.Mini.Square, _ => Strings.Mini.Tall,
    });

    sealed class Options : Component
    {
        CommonPlayerPictures.Source? _source;

        public override Element Render()
        {
            var (p, menus) = UseProps<WindowProps>();
            var st = p.Stage;
            var c = st.Colours.Value;
            var style = StageStyle.Active;
            var place = p.Place.Value;
            var face = new PlayerSettingsFace(st.Colours, M.RowText, M.RowH, M.RowPad, style.RowCorner, style.Sliders);
            _source ??= new CommonPlayerPictures.Source(() => p.Picture.Value, p.SetPicture, () => st.Art.Value);

            // the chosen picture has an outline: every tile keeps the room for it, and the pictures keep the window's edges
            const float ring = CommonPlayerPictures.Ring;
            float inner = M.OptionsW - 2f * M.OptionsPad, gap = MathF.Max(0f, M.TileGap - 2f * ring), tile = MathF.Floor((inner + 2f * ring - (M.Cols - 1) * gap) / M.Cols);
            float tiles = M.TilesH(CommonPlayerPictures.RowOf(tile, M.TileRowGap, M.OptionsU, style), place.Split ? p.MenuRoom(true) : 0f, p.MenuRoom(false),
                RowOf(in place, StageLook.Of(st)) == M.Row.Whole ? 0f : M.RowH);

            return new BoxEl
            {
                Key = "mini:options:window", Width = M.OptionsW, Direction = 1, Corners = CornerRadius4.All(style.SheetCorner), Fill = c.Sheet, BorderWidth = 1f, BorderColor = c.Wash,
                BrushTransitionMs = CommonStageRules.GroundMs, BlocksBackgroundScroll = true, Padding = new Edges4(0f, M.OptionsTop, 0f, M.OptionsFoot),
                Children =
                [
                    new BoxEl
                    {
                        Key = "options:head", Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.SpaceBetween, Height = M.HeadLine, Margin = new Edges4(M.OptionsPad, 0f, M.OptionsPad - M.Hang, M.HeadGap),
                        Children =
                        [
                            Head(in c, Loc.Get(Strings.Mini.Face)),
                            P.Button(StageLook.Of(st), Icons.ChromeClose, Loc.Get(Strings.Common.Close), menus.CloseOptions, new StageButton { Key = "options:close", Glyph = M.CloseGlyph, Soft = true }),
                        ],
                    },
                    new BoxEl
                    {
                        Key = "options:pictures", Height = tiles, Direction = 1, Shrink = 0f, Margin = new Edges4(0f, 0f, 0f, M.SectionGap),
                        Children =
                        [
                            Embed.Comp(new CommonPlayerPictures.GridProps(st, _source, PlayerPictures.List(video: false), PlayerPictures.Covers(video: false), M.Cols, tile, tile, gap, M.TileRowGap, M.OptionsPad - ring, M.OptionsU,
                                "minipictures", Open: true, End: null), static () => new CommonPlayerPictures.Grid()),
                        ],
                    },
                    new BoxEl { Key = "options:shape", Direction = 1, Margin = new Edges4(M.OptionsPad, 0f, M.OptionsPad, M.HeadGap), Children = [Head(in c, Loc.Get(Strings.Mini.Shape))] },
                    new BoxEl
                    {
                        Key = "options:shapes", Direction = 0, Gap = M.TileGap, Shrink = 0f, Margin = new Edges4(M.OptionsPad, 0f, M.OptionsPad, M.SectionGap - M.HeadGap),
                        Children = Array.ConvertAll(s_shapes, s => ShapeButton(in c, style, s, s == place.Shape, () => { menus.CloseOptions(); p.SetShape(s); })),
                    },
                    new BoxEl
                    {
                        Key = "options:rows", Direction = 1, Margin = new Edges4(M.OptionsPad - M.RowPad, 0f, M.OptionsPad - M.RowPad, 0f),
                        Children =
                        [
                            CommonPlayerSettings.Switch(face, "options:top", Loc.Get(Strings.Mini.OnTop), () => p.OnTop.Value, p.SetOnTop),
                            CommonPlayerSettings.Switch(face, "options:colour", Loc.Get(Strings.Mini.ArtColour), p.CoverColour, p.SetCoverColour),
                            Embed.Comp(new PlaceProps(p, menus, face), static () => new PlayingOn()) with { Key = "options:device" },
                        ],
                    },
                    Embed.Comp(new WindowProps(p, menus), static () => new LastRow()) with { Key = "options:last" },
                ],
            };
        }

        static Element Head(in PlayerColours c, string words) => new TextEl(words) { Size = M.HeadText, LineHeight = M.HeadLine, Weight = 600, Color = c.Ink };

        /// <summary>A shape drawn small, over its name.</summary>
        static Element ShapeButton(in PlayerColours c, StageStyle style, MiniShape shape, bool on, Action press)
        {
            var drawing = M.DrawingOf(shape);
            return new BoxEl
            {
                Key = "shape:" + shape, Grow = 1f, Basis = 0f, MinWidth = 0f, Height = M.ShapeH, Direction = 1, AlignItems = FlexAlign.Center, Justify = FlexJustify.End, Gap = M.ShapeNameGap,
                Padding = new Edges4(0f, 0f, 0f, M.ShapeFoot), Corners = CornerRadius4.All(style.RowCorner), Fill = c.Wash, HoverFill = c.Press, PressedFill = c.Press, BrushTransitionMs = CommonStageRules.AnswerMs,
                BorderWidth = M.ShapeOutline, BorderColor = on ? c.Accent : ColorF.Transparent,
                Role = AutomationRole.RadioButton, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand, OnClick = press,
                Children =
                [
                    new BoxEl { Width = drawing.Width, Height = drawing.Height, BorderWidth = M.ShapeLine, BorderColor = c.Ink, Corners = CornerRadius4.All(M.ShapeCorner), HitTestVisible = false },
                    style.Label.Set(NameOf(shape), M.OptionsU, c.Ink) with { Wrap = TextWrap.NoWrap },
                ],
            };
        }
    }

    sealed record PlaceProps(MiniPlayerProps P, Menus Menus, PlayerSettingsFace Face);

    /// <summary>Where the music plays, by name: a press opens the list of devices.</summary>
    sealed class PlayingOn : Component
    {
        public override Element Render()
        {
            var (p, menus, face) = UseProps<PlaceProps>();
            var rows = new List<Element>(2) { CommonPlayerSettings.Command(face, "device:row", Loc.Get(Strings.Mini.PlayOn), menus.ToggleDevices, p.Transport.Device().Name) };
            // the strip and the square have no room for the DJ's button
            if (p.Place.Value.Shape is MiniShape.Strip or MiniShape.Square && p.Bar.Host.Use(Context).Dj is { CanPick: true } dj)
                rows.Add(CommonPlayerSettings.Command(face, "device:dj", dj.Pick, dj.Jump));
            return new BoxEl { Direction = 1, Children = rows.ToArray() };
        }
    }

    /// <summary>The tall column's controls that the other shapes leave out; over them the buttons a narrow card has no room for.</summary>
    sealed class LastRow : Component
    {
        public override Element Render()
        {
            var (p, menus) = UseProps<WindowProps>();
            var v = p.Bar.Host.Use(Context);
            var verbs = p.Bar.Verbs;
            var m = new Look(p, StageLook.Of(p.Stage), MiniPlayerStyle.Active, p.Place.Value, v, menus);
            float volume = M.OptionsW - 2f * M.OptionsPad + M.Hang - 5f * m.K.L.B - M.VolumeStart + M.VolumeHang;
            var last = new BoxEl
            {
                Key = "last:tall", Direction = 0, AlignItems = FlexAlign.Center, Margin = new Edges4(M.OptionsPad - M.Hang, 0f, M.OptionsPad, 0f),
                Children =
                [
                    Button(in m, "mini:shuffle", Icons.Shuffle, v.ShuffleLock ?? Loc.Get(Strings.Player.Shuffle), v.CanTransport && v.ShuffleLock is null ? verbs.ToggleShuffle : null, v.Shuffle),
                    Button(in m, "mini:repeat", RepeatGlyph(v), v.RepeatLock ?? Loc.Get(Strings.Player.Repeat), v.CanTransport && v.RepeatLock is null ? verbs.CycleRepeat : null, v.RepeatOn),
                    PageButton(in m, MiniDrawer.Lyrics), PageButton(in m, MiniDrawer.Queue), T.Mute(p.Transport),
                    new BoxEl { Direction = 0, Shrink = 0f, Margin = new Edges4(M.VolumeStart, 0f, 0f, 0f), Children = [T.Volume(p.Transport, volume)] },
                ],
            };
            var row = RowOf(m.Place, m.K);
            if (row == M.Row.Whole) return last;
            var gone = new List<Element>(3);
            if (!row.Save) gone.Add(Save(in m));
            if (!row.Previous) gone.Add(Previous(in m));
            if (!row.Next) gone.Add(Next(in m));
            return new BoxEl
            {
                Direction = 1,
                Children = [new BoxEl { Key = "last:gone", Direction = 0, Margin = new Edges4(M.OptionsPad - M.Hang, 0f, M.OptionsPad, 0f), Children = gone.ToArray() }, last],
            };
        }
    }
}
