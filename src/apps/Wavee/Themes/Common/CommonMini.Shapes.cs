// ── Themes/Common/CommonMini.Shapes.cs — the mini player's card in its four shapes ────────────────────────────────────────
//
// Each shape is one row or one column of the same parts (`CommonMini.Parts.cs`) in the card's box (`MiniPlace.Card`). What a narrow window has no room for goes
// in a fixed order (`RowOf`) and is behind the dots; nothing is squeezed.
//
// In the square and the tall column the buttons in the picture's corners are a layer of their own (`Over`): they stand over the drawer's page too, so the
// way back and the dots never leave their place.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using Wavee.Theming;
using Wavee.Theming.Contracts;

using M = Wavee.Themes.Common.CommonMiniRules;
using P = Wavee.Themes.Common.CommonStageParts;
using R0 = Wavee.Themes.Common.CommonPlayerRailRules;
using T = Wavee.Themes.Common.CommonPlayerTransport;

namespace Wavee.Themes.Common;

internal static partial class CommonMini
{
    /// <summary>What a shape is drawn from: the window's props, the song's colours and the theme's looks, where things stand, and the player bar's facts (they
    /// know episodes and a stream as well as songs).</summary>
    readonly record struct Look(MiniPlayerProps P, StageLook K, MiniPlayerStyle Style, MiniPlace Place, PlayerBarView V, Menus Menus)
    {
        public PlayerColours C => K.C;
        public MiniShape Shape => Place.Shape;
    }

    sealed class Card : Component
    {
        public override Element Render()
        {
            var (p, menus) = UseProps<WindowProps>();
            var m = new Look(p, StageLook.Of(p.Stage), MiniPlayerStyle.Active, p.Place.Value, p.Bar.Host.Use(Context), menus);
            var card = m.Place.Card;
            return Stage.Layer with
            {
                Children =
                [
                    P.At(card) with
                    {
                        Key = "card:place", ZStack = true,
                        Children =
                        [
                            new BoxEl
                            {
                                Key = "mini:shape:" + m.Shape, Width = card.W, Height = card.H, ZStack = true, ClipToBounds = true, Enter = M.ShapeSwap, Exit = M.ShapeSwap, Transition = M.Swap,
                                Children = m.Shape switch
                                {
                                    MiniShape.Strip => Strip(in m), MiniShape.Wide => Wide(in m), MiniShape.Square => Square(in m), _ => Tall(in m),
                                },
                            },
                        ],
                    },
                ],
            };
        }
    }

    /// <summary>The width of a wide card's row of buttons.</summary>
    static float WideRow(in MiniPlace place) => place.Card.W - place.Picture.Right - M.Gap - M.Pad + 2f * M.Hang;

    /// <summary>What the card has room for: the options have the rest.</summary>
    static M.Row RowOf(in MiniPlace place, StageLook k) => place.Shape switch
    {
        MiniShape.Strip => M.StripOf(place.Card.W), MiniShape.Wide => M.WideOf(WideRow(in place), k.L.PlaySize, k.L.B), MiniShape.Square => M.SquareOf(place.Card.W), _ => M.Row.Whole,
    };

    // ══ STRIP ════════════════════════════════════════════════════════════════════════════════════════════════════════════

    static Element[] Strip(in Look m)
    {
        var (card, picture) = (m.Place.Card, m.Place.Picture);
        var row = RowOf(m.Place, m.K);
        var buttons = new List<Element>(6);
        if (row.Save) buttons.Add(Save(in m));
        if (row.Previous) buttons.Add(Previous(in m));
        buttons.Add(PlayButton(in m, M.PlayAir));
        if (row.Next) buttons.Add(Next(in m));
        buttons.Add(Dots(in m));
        buttons.Add(Back(in m));
        return
        [
            Picture(in m),
            new BoxEl
            {
                Key = "strip:row", Width = card.W, Height = card.H, Direction = 0, AlignItems = FlexAlign.Center, Gap = M.StripGap,
                Padding = new Edges4(picture.IsEmpty ? M.Pad : picture.Right + M.StripGap, 0f, M.StripEnd, R0.EdgeRest),
                Children = [Named(in m), new BoxEl { Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, Children = buttons.ToArray() }],
            },
            Edge(in m),
        ];
    }

    // ══ WIDE ═════════════════════════════════════════════════════════════════════════════════════════════════════════════

    static Element[] Wide(in Look m)
    {
        var card = m.Place.Card;
        var row = RowOf(m.Place, m.K);
        bool flush = m.Style.Flush;
        float left = m.Place.Picture.Right + M.Gap, top = flush ? M.WideFlushTop : M.WideTop, foot = flush ? M.WideFlushFoot : M.WideFoot;
        float fixedH = m.Style.Title(MiniShape.Wide).LineAt(m.K.U) + m.Style.Artist.LineAt(m.K.U) + m.K.L.PlaySize;
        // beside a picture that is lower than the card, the rows start and end with the picture
        float air = MathF.Floor(0.5f * (card.H - MathF.Max(m.Place.Picture.H, fixedH + M.WideTimes)));
        (top, foot) = (MathF.Max(top, air), MathF.Max(foot, air - (top - foot)));
        float room = card.H - top - fixedH - foot;
        bool times = room >= M.WideTimes;
        var window = new List<Element>(3);
        if (m.V.Dj is { } dj) window.Add(T.DjPick(m.K, dj));
        window.Add(Dots(in m));
        window.Add(Back(in m));
        var buttons = new List<Element>(6);
        if (row.Save) buttons.Add(Save(in m));
        if (row.Previous) buttons.Add(Previous(in m));
        buttons.Add(PlayButton(in m));
        buttons.Add(Next(in m));
        buttons.Add(PageButton(in m, MiniDrawer.Lyrics));
        buttons.Add(PageButton(in m, MiniDrawer.Queue));
        return
        [
            Picture(in m),
            new BoxEl
            {
                Key = "wide:column", Width = card.W, Height = card.H, Direction = 1, Padding = new Edges4(left, top, M.Pad, foot),
                Children =
                [
                    // the names end before the window's buttons
                    new BoxEl { Direction = 0, Shrink = 0f, Margin = new Edges4(0f, 0f, window.Count * m.K.L.B - M.Hang, 0f), Children = [Named(in m)] },
                    new BoxEl
                    {
                        Key = "wide:times", Grow = 1f, MinHeight = 0f, Direction = 1, Justify = FlexJustify.End, Padding = new Edges4(0f, 0f, 0f, times ? M.WideUnderTimes(room) : 0f),
                        Children = times ? [Swapped(Times(in m))] : [],
                    },
                    new BoxEl
                    {
                        Key = "wide:buttons", Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.SpaceBetween, Margin = new Edges4(-M.Hang, 0f, -M.Hang, 0f),
                        Children = buttons.ToArray(),
                    },
                ],
            },
            new BoxEl
            {
                Key = "wide:window", AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.End, Direction = 0, Height = m.K.L.B, Margin = new Edges4(0f, M.WideButtonsTop, M.Pad - M.Hang, 0f),
                Children = window.ToArray(),
            },
            times ? new BoxEl { Visible = false } : Swapped(Edge(in m)),
        ];
    }

    /// <summary>A part that has another form in the same shape gives way to it as a shape does to the next.</summary>
    static BoxEl Swapped(BoxEl part) => part with { Enter = M.ShapeSwap, Exit = M.ShapeSwap, Transition = M.Swap };

    // ══ SQUARE ═══════════════════════════════════════════════════════════════════════════════════════════════════════════

    static Element[] Square(in Look m)
    {
        var card = m.Place.Card;
        var buttons = new List<Element>(3);
        if (RowOf(m.Place, m.K).Previous) buttons.Add(Previous(in m));
        buttons.Add(PlayButton(in m, M.PlayAir));
        buttons.Add(Next(in m));
        return
        [
            Picture(in m),
            P.At(new Stage.Box(0f, card.H - m.Style.Foot, card.W, m.Style.Foot)) with
            {
                Key = "square:foot", Direction = 0, AlignItems = FlexAlign.Center, Gap = M.FootGap, Padding = new Edges4(M.Pad, 0f, M.FootEnd, R0.EdgeRest),
                Fill = m.C.Ground with { A = m.Style.FootAlpha }, BrushTransitionMs = CommonStageRules.GroundMs,
                Children = [Named(in m), new BoxEl { Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, Children = buttons.ToArray() }],
            },
            Edge(in m),
        ];
    }

    // ══ TALL ═════════════════════════════════════════════════════════════════════════════════════════════════════════════

    static Element[] Tall(in Look m)
    {
        var card = m.Place.Card;
        var (v, verbs, t) = (m.V, m.P.Bar.Verbs, m.P.Transport);
        float row = card.W - 2f * (M.Pad - M.Hang), volume = row - 4f * m.K.L.B - M.VolumeStart - M.VolumeEnd;
        return
        [
            Picture(in m),
            new BoxEl
            {
                Key = "tall:rows", Width = card.W, Height = card.H, Direction = 1, Justify = FlexJustify.SpaceBetween,
                Padding = new Edges4(M.Pad, m.Place.Picture.H + (m.Style.TitleBleeds ? M.TallBleedTop : M.TallTop), M.Pad, M.TallFoot),
                Children =
                [
                    TallNames(in m),
                    Times(in m),
                    new BoxEl
                    {
                        Key = "tall:buttons", Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.SpaceBetween, Margin = new Edges4(-M.Hang, 0f, -M.Hang, 0f),
                        Children =
                        [
                            Button(in m, "mini:shuffle", Icons.Shuffle, v.ShuffleLock ?? Loc.Get(Strings.Player.Shuffle), v.CanTransport && v.ShuffleLock is null ? verbs.ToggleShuffle : null, v.Shuffle),
                            Previous(in m), PlayButton(in m), Next(in m),
                            Button(in m, "mini:repeat", RepeatGlyph(v), v.RepeatLock ?? Loc.Get(Strings.Player.Repeat), v.CanTransport && v.RepeatLock is null ? verbs.CycleRepeat : null, v.RepeatOn),
                        ],
                    },
                    new BoxEl
                    {
                        Key = "tall:last", Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, Margin = new Edges4(-M.Hang, 0f, -M.Hang, 0f),
                        Children =
                        [
                            PageButton(in m, MiniDrawer.Lyrics), PageButton(in m, MiniDrawer.Queue), T.Mute(t),
                            new BoxEl { Direction = 0, Shrink = 0f, Margin = new Edges4(M.VolumeStart, 0f, M.VolumeEnd, 0f), Children = [T.Volume(t, volume)] },
                            Embed.Comp(new WindowProps(m.P, m.Menus), static () => new Device()) with { Key = "mini:device" },
                        ],
                    },
                ],
            },
        ];
    }

    /// <summary>The names, and the heart on the name's line. In a theme whose name is a poster it runs off the window's edge, and goes under the heart in a
    /// fade.</summary>
    static Element TallNames(in Look m)
    {
        var end = new List<Element>(2);
        if (m.V.Dj is { } dj) end.Add(T.DjPick(m.K, dj));
        end.Add(Save(in m));
        float u = m.K.U, line = m.Style.Title(MiniShape.Tall).LineAt(u), box = m.K.L.B, rise = MathF.Round(0.5f * (line - box));
        if (!m.Style.TitleBleeds)
            return new BoxEl
            {
                Key = "tall:names", Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Start, Gap = M.TallNameGap, Margin = new Edges4(0f, 0f, -M.Hang, 0f),
                Children = [Named(in m), new BoxEl { Direction = 0, Shrink = 0f, Height = box, Margin = new Edges4(0f, rise, 0f, 0f), Children = end.ToArray() }],
            };
        var ground = m.Style.Ground(m.C);
        float width = M.BleedFade + end.Count * box + M.BleedHeart;
        return new BoxEl
        {
            Key = "tall:names", ZStack = true, Shrink = 0f, ClipToBounds = true, Margin = new Edges4(0f, 0f, -M.Pad, 0f),
            Children =
            [
                Named(in m, fades: false),
                new BoxEl
                {
                    AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.End, Width = width, Height = line, Direction = 0, Padding = new Edges4(M.BleedFade, rise, M.BleedHeart, 0f),
                    Gradient = Ui.GradientRight(new GradientStop(0f, ground with { A = 0f }), new GradientStop(M.BleedFade / width, ground), new GradientStop(1f, ground)),
                    Children = end.ToArray(),
                },
            ],
        };
    }

    // ══ OVER THE PICTURE ═════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The buttons in the corners of a picture that has the card's width: on dark plates over a photograph, as plain as the card's others where a page or
    /// the card's own ground is behind them.</summary>
    sealed class Over : Component
    {
        public override Element Render()
        {
            var (p, menus) = UseProps<WindowProps>();
            var st = p.Stage;
            var place = p.Place.Value;
            var v = p.Bar.Host.Use(Context);
            if (place.Split) return Stage.Layer with { Children = [] };
            var m = new Look(p, StageLook.Of(st), MiniPlayerStyle.Active, place, v, menus);
            bool plates = p.Drawer.Value == MiniDrawer.None && st.PictureNow.Value is Stage.PictureKind.Cover or Stage.PictureKind.Canvas or Stage.PictureKind.Artist;
            Element Corner(string key, string glyph, string tip, Action? press, bool on) => OverButton(in m, key, glyph, tip, press, on, plates);
            return Stage.Layer with
            {
                Children =
                [
                    Stage.Layer with
                    {
                        Key = "over:" + place.Shape, Enter = M.ShapeSwap, Exit = M.ShapeSwap, Transition = M.Swap,
                        Children =
                        [
                            P.At(new Stage.Box(0f, 0f, place.Card.W, M.Plate + M.PlateInset)) with
                            {
                                Direction = 0, Gap = M.PlateGap, Padding = new Edges4(M.PlateInset, M.PlateInset, M.PlateInset, 0f),
                                Children =
                                [
                                    place.Shape == MiniShape.Square
                                        ? Corner("mini:save", SaveGlyph(v), T.HeartTip(v.Liked), p.CanSave() ? p.Bar.Verbs.ToggleLike : null, v.Liked)
                                        : new BoxEl { Visible = false },
                                    new BoxEl { Grow = 1f, HitTestPassThrough = true },
                                    Corner("mini:options", Icons.More, Loc.Get(Strings.Mini.Options), menus.ToggleOptions, menus.Open.Value),
                                    Corner("mini:back", Icons.FullScreen, Loc.Get(Strings.Mini.BackTip), p.BackToWavee, false),
                                ],
                            },
                        ],
                    },
                ],
            };
        }
    }
}
