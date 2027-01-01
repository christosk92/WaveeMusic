// ── Themes/Common/CommonMini.cs — the mini player: what every theme registers, its window and its drawer (#197) ───────────────
//
// ONE mini player for every theme, made of the full screen's parts. A theme brings its look (`MiniPlayerStyle` beside its `StageStyle`) and nothing else.
//
//   CommonMini.cs          the window: the ground, the layers, the wheel, the volume's mark, the drawer
//   CommonMini.Shapes.cs   the card in its four shapes
//   CommonMini.Parts.cs    what the shapes are made of: the picture, the names, the buttons
//   CommonMini.Options.cs  the options, a window of their own beside this one
//
//   Strip   ▣ name ♥ ◁ ▶ ▷ … ⤢              Square  ♥            … ⤢      Tall   picture  … ⤢
//           ─────────                                picture                       name         ♥
//   Wide    ┌───┐ name          … ⤢                  name        ◁ ▶ ▷             0:00 ──────
//           │   │ 0:00 ──── −2:10                    ────                          ⇄ ◁ ▶ ▷ ↻
//           └───┘ ♥ ◁ ▶ ▷ lyrics next                                              lyrics next 🔊 ── 🎧
//
// EVERYTHING STAYS IN SIGHT. No control waits for the pointer, so nothing moves or changes under it; what a shape has no room for is behind the dots. The
// lyrics and Up next open in the drawer: room of its own under a low card, a page over the picture in the other two (`MiniPlace`).
//
// The window drags by whatever is not a control (the picture and the names take no press), a right-click opens the options, a wheel is the volume, and
// over an open page it scrolls the page.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Input;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;

using LR = Wavee.Themes.Common.CommonPlayerLyricsRules;
using M = Wavee.Themes.Common.CommonMiniRules;
using P = Wavee.Themes.Common.CommonStageParts;
using S = Wavee.Themes.Common.CommonStageRules;
using T = Wavee.Themes.Common.CommonPlayerTransport;

namespace Wavee.Themes.Common;

internal static partial class CommonMini
{
    /// <summary>A theme's mini player in <paramref name="style"/>'s look; <paramref name="id"/> names its template.</summary>
    public static void Register(ViewRegistryBuilder views, string id, MiniPlayerStyle style)
    {
        views.AddStyle(StyleKeys.MiniPlayer, style);
        views.Add(ViewKeys.MiniPlayer, Template, id);
    }

    static Element Template(MiniPlayerProps props, in ViewContext ctx) => Embed.Comp(props, static () => new Window());

    // ══ THE WINDOW ═══════════════════════════════════════════════════════════════════════════════════════════════════════

    sealed record WindowProps(MiniPlayerProps P, Menus Menus);

    sealed class Window : Component
    {
        readonly Menus _menus = new();
        readonly Action<WheelEventArgs> _wheel, _pageWheel;
        readonly Action<NodeHandle> _realized;
        MiniPlayerProps _p = null!;
        bool _onPage;   // the step went to the open page: its list or its lyrics scroll

        public Window()
        {
            _pageWheel = _ => _onPage = true;   // the page is deeper than the window, so it hears the step first
            _wheel = e =>
            {
                bool page = _onPage;
                _onPage = false;
                if (!page) _p.WheelVolume(e.Steps);
            };
            _realized = h =>
            {
                _menus.Window.Value = h;
                _p.OnRealized(h);
            };
        }

        public override Element Render()
        {
            var p = _p = UseProps<MiniPlayerProps>();
            var look = MiniPlayerStyle.Active;
            _menus.Bind(p, UseContext(Overlay.Service));
            bool light = R.IsLight;
            UseLayoutEffect(() => p.UseMaterial(light ? look.MaterialLight : look.MaterialDark, !light), DepKey.From(light ? 1 : 0, (int)look.MaterialLight, (int)look.MaterialDark, 0));
            var parts = new WindowProps(p, _menus);
            var ground = look.Ground(p.Stage.Colours.Value);
            return new BoxEl
            {
                Key = "mini:root", Grow = 1f, AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch, ZStack = true, ClipToBounds = true, Focusable = true, FocusVisualMargin = Edges4.All(M.PlayAir),
                OnRealized = _realized, OnKeyDown = p.OnKeyDown, OnFocusChanged = p.OnFocusChanged,
                OnPointerWheel = _wheel, OnContextRequested = _ => _menus.ToggleOptions(),
                Children =
                [
                    new BoxEl
                    {
                        Key = "mini:ground", AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch, ZStack = true,
                        Fill = ground with { A = ground.A * look.GroundAlpha }, BrushTransitionMs = S.GroundMs,
                        // it lies under everything, so the window moves by whatever takes no press, and a right-click there comes to us, not to Windows' own
                        // menu. Not at the top edge: a part that drags wins over the window's own sizing there
                        Children = [new BoxEl { Key = "mini:grip", AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch, Margin = new Edges4(0f, M.TopEdge, 0f, 0f), WindowDrag = WindowDragRole.Drag }],
                    },
                    Embed.Comp(parts, static () => new Card()) with { Key = "mini:card" },
                    Flow.Show(() => p.Drawer.Value != MiniDrawer.None || p.Place.Value is { Split: true, Drawer.H: > 0f },
                        Stage.Layer with { Key = "mini:drawer", Exit = P.Faded, Transition = M.Swap, Children = [Embed.Comp(new DrawerProps(p, _pageWheel), static () => new Drawer())] }),
                    Embed.Comp(parts, static () => new Over()) with { Key = "mini:over" },
                    Embed.Comp(p, static () => new VolumeMark()) with { Key = "mini:volume" },
                ],
            };
        }
    }

    /// <summary>The volume while the wheel turns it, in the middle of the player, for a moment.</summary>
    sealed class VolumeMark : Component
    {
        readonly Signal<bool> _on = new(false);
        int _seen = -1;

        public override Element Render()
        {
            var p = UseProps<MiniPlayerProps>();
            var off = UseTimeout(() => _on.SetIfChanged(false), M.HudMs, DepKey.Empty);
            UseSignalEffect(() =>
            {
                int step = p.VolumeHud.Value;
                if (step == _seen) return;
                bool first = _seen < 0;   // a step from before this window opened shows nothing
                _seen = step;
                if (first) return;
                _on.SetIfChanged(true);
                off.RestartIn(M.HudMs);
            });
            var t = p.Transport;
            var ink = M.OnPlate;
            return Flow.Show(() => _on.Value, P.Still("volume:mark", new BoxEl
            {
                AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center, Direction = 0, AlignItems = FlexAlign.Center, Gap = M.HudGap, Padding = new Edges4(M.HudPadX, M.HudPadY, M.HudPadX, M.HudPadY),
                Corners = CornerRadius4.All(StageStyle.Active.ButtonCorner(M.HudText + 2f * M.HudPadY)), Fill = M.PlateInk with { A = M.HudA },
                Children =
                [
                    P.GlyphOf("", M.HudGlyph, ink) with { Text = Prop.Of(() => t.Muted() || t.Volume() <= 0f ? Icons.Mute : Icons.Volume) },
                    StageStyle.Active.RowMeta.Face("") with
                    {
                        Text = Prop.Of(() => T.Percent(t.Muted() ? 0f : t.Volume())), Size = M.HudText, Weight = 600, MinSize = 0f, Color = ink, FontFeatures = FontFeatures.TabularFigures,
                    },
                ],
            }));
        }
    }

    // ══ THE DRAWER ═══════════════════════════════════════════════════════════════════════════════════════════════════════

    sealed record DrawerProps(MiniPlayerProps P, Action<WheelEventArgs> Wheel);

    /// <summary>The page of lyrics or of what plays next. It is one part whatever the shape, placed by numbers: a window dragged from one shape into another
    /// keeps the page and where it stood. Beside a low card it is the card going on; over a picture it has the song's darker ground.</summary>
    sealed class Drawer : Component
    {
        bool _split;

        public override Element Render()
        {
            var d = UseProps<DrawerProps>();
            var p = d.P;
            var place = p.Place.Value;
            var box = place.Drawer;
            float page = place.Page;
            var c = p.Stage.Colours.Value;
            bool stays = _split == place.Split;   // its ground follows the song's colours; into another shape it goes at once, or the picture would show through
            _split = place.Split;
            return Stage.Layer with
            {
                Children =
                [
                    P.At(box) with
                    {
                        // over a picture it fades in; beside a card the growing window uncovers it
                        Key = "drawer:place", ZStack = true, ClipToBounds = true, HitTestPassThrough = place.Split, OnPointerWheel = d.Wheel, Enter = place.Split ? null : P.Faded, Transition = M.Swap,
                        Fill = place.Split ? ColorF.Transparent : c.Ground, BrushTransitionMs = stays ? S.GroundMs : 0f,
                        Children =
                        [
                            // the page has its full height from the start: the window that grows uncovers it
                            P.At(new Stage.Box(0f, 0f, box.W, page)) with { Key = "drawer:page", ZStack = true, Children = [Embed.Comp(p, static () => new Page())] },
                        ],
                    },
                ],
            };
        }
    }

    sealed class Page : Component
    {
        MiniDrawer _drawn;   // the page that was drawn last: another one takes its place in a fade, the first one is simply there

        public override Element Render()
        {
            var p = UseProps<MiniPlayerProps>();
            var st = p.Stage;
            var place = p.Place.Value;
            var c = st.Colours.Value;
            var style = StageStyle.Active;
            float top = place.Split ? 0f : M.PageTop, h = MathF.Max(1f, place.Page - top), bleed = CommonStagePanel.Bleed(st.Layout.Value);
            var drawn = p.Drawn.Value;
            bool swaps = _drawn != MiniDrawer.None && _drawn != drawn;
            _drawn = drawn;
            Element body;
            if (drawn == MiniDrawer.Queue)
                body = new BoxEl { Grow = 1f, MinHeight = 0f, Direction = 1, Padding = new Edges4(M.Pad - bleed, M.ListTop, M.Pad - bleed, 0f), Children = [p.QueueView()] };
            else if (st.Words.Value == Stage.LyricState.None)
                body = new BoxEl { Direction = 1, Padding = new Edges4(M.Pad, M.Pad, M.Pad, 0f), Children = [style.RowMeta.Set(Loc.Get(Strings.Stage.Panel.NoLyrics), st.Layout.Value.U, c.Soft)] };
            else
                body = Ctx.Provide(LyricsBox.Context,
                    new LyricsBox(new EdgeFadeSpec(EdgeMask.Top | EdgeMask.Bottom, 0f, MathF.Round(M.LyricsFadeTop * h), 0f, MathF.Round(M.LyricsFadeFoot * h)), M.Pad, Compact: true),
                    p.LyricsView(new MiniLyricsView(c, MiniPlayerStyle.Active.Lyrics / LR.BaseType, M.LyricsBand, M.Pad)));
            return Stage.Layer with
            {
                Children =
                [
                    Stage.Layer with
                    {
                        Key = "page:" + drawn, ZStack = false, Direction = 1, Padding = new Edges4(0f, top, 0f, 0f), Enter = swaps ? P.Faded : null, Exit = P.Faded, Transition = M.Swap, Children = [body],
                    },
                ],
            };
        }
    }
}
