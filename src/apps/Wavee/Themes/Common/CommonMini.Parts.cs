// ── Themes/Common/CommonMini.Parts.cs — what the mini player's shapes are made of ───────────────────────────────────────────
//
// The picture, the names, the times, the buttons. The controls are the full screen's own (`CommonPlayerTransport`, `CommonStageParts.Plain`): same drawings, same
// answers to the pointer, same words; a press leaves the keyboard on the window, so Space stays play and pause.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using Wavee.Theming;
using Wavee.Theming.Contracts;

using Ink = Wavee.Theming.Roles.StageInk;
using M = Wavee.Themes.Common.CommonMiniRules;
using P = Wavee.Themes.Common.CommonStageParts;
using R0 = Wavee.Themes.Common.CommonPlayerRailRules;
using S = Wavee.Themes.Common.CommonStageRules;
using T = Wavee.Themes.Common.CommonPlayerTransport;

namespace Wavee.Themes.Common;

internal static partial class CommonMini
{
    // ══ THE PICTURE ══════════════════════════════════════════════════════════════════════════════════════════════════════

    static Element Picture(in Look m)
    {
        var box = m.Place.Picture;
        if (box.IsEmpty) return new BoxEl { Visible = false };
        // the square's foot stands over a photograph, and under everything else
        float clear = m.Shape == MiniShape.Square ? box.H - m.Style.Foot : box.H, corner = m.Style.Flush || !m.Place.Split ? 0f : m.Style.PictureCorner;
        return P.At(box) with
        {
            Key = "mini:picture", ZStack = true, Children = [Embed.Comp(new PictureProps(m.P, m.Shape, box.W, box.H, clear, corner), static () => new PictureView())],
        };
    }

    sealed record PictureProps(MiniPlayerProps P, MiniShape Shape, float W, float H, float Clear, float Corner);

    /// <summary>The picture this song shows (<c>Stage.PictureNow</c>). Another one comes over it; a new song's cover fades in over the last. It takes no press, so
    /// the window drags by it. A strip's is a thumbnail: a Canvas is its cover there.</summary>
    sealed class PictureView : Component
    {
        public override Element Render()
        {
            var p = UseProps<PictureProps>();
            var st = p.P.Stage;
            bool strip = p.Shape == MiniShape.Strip;
            var kind = st.PictureNow.Value;
            bool canvas = kind == Stage.PictureKind.Canvas && !strip;
            var face = st.Kind.Value;
            var palette = st.Palette.Value;
            string url = p.P.ArtUrl() ?? "";
            Visualizer.UseScopeReader(Context, st.Slab, kind == Stage.PictureKind.Visualizer && Visualizer.Catalog.UsesScope(face));

            string key;
            Element drawn;
            switch (kind)
            {
                case Stage.PictureKind.Visualizer:
                {
                    float w = M.FaceEdge(p.W), h = M.FaceEdge(p.Clear);
                    key = "face:" + (int)face;
                    drawn = P.At(new Stage.Box((p.W - w) / 2f, (p.Clear - h) / 2f, w, h)) with { Children = [Visualizer.Face(face, st.Slab, in palette, new Visualizer.FaceSpec(w, h, Preview: M.FaceSmall(p.W), CoverUrl: url))] };
                    break;
                }
                case Stage.PictureKind.Vinyl or Stage.PictureKind.Cd or Stage.PictureKind.Cassette or Stage.PictureKind.Reel:
                {
                    var (side, top) = M.ObjectIn(p.Shape is MiniShape.Square or MiniShape.Tall, p.W, p.Clear);
                    key = "deck:" + (int)kind;
                    drawn = P.At(new Stage.Box((p.W - side) / 2f, top, side, side)) with { Children = [Stage.DeckPicture(st, kind, side)] };
                    break;
                }
                case Stage.PictureKind.Artist when Stage.ArtistPhoto(st.RowValue()) is { Length: > 0 } photo:
                    key = "artist";
                    drawn = MiniPlayer.Cover(photo, p.W, p.H, p.Corner);
                    break;
                default:
                    key = "cover";
                    drawn = MiniPlayer.Cover(url, p.W, p.H, p.Corner);
                    break;
            }
            return Stage.Layer with
            {
                HitTestVisible = false, HitTestPassThrough = false, ClipToBounds = true, Corners = CornerRadius4.All(p.Corner),
                Children =
                [
                    new BoxEl
                    {
                        Key = "picture:" + key, Width = p.W, Height = p.H, ZStack = true, Enter = P.Faded, Exit = P.Faded, Transition = S.Swap,
                        Fill = kind == Stage.PictureKind.Visualizer ? MiniPlayerStyle.Active.PictureGround(st.Colours.Value) : ColorF.Transparent, BrushTransitionMs = S.GroundMs, Children = [drawn],
                    },
                    CanvasVideo.Layer(CanvasVideo.Surface.Mini, CornerRadius4.All(p.Corner), on: canvas),
                ],
            };
        }
    }

    // ══ THE NAMES ════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The song's name over its artists, in what the row leaves.</summary>
    static BoxEl Named(in Look m, bool fades = true) => new()
    {
        Key = "mini:names", Grow = 1f, Shrink = 1f, MinWidth = 0f, Direction = 1,
        Children = [Embed.Comp(new NamesProps(m.P, m.Shape, fades, m.V.Marquee), static () => new Names())],
    };

    sealed record NamesProps(MiniPlayerProps P, MiniShape Shape, bool Fades, bool Marquee);

    /// <summary>The two lines. A line longer than its place runs out under a fade (the name scrolls where the app's titles do); a poster's name runs on, off the
    /// window. The second line says where the music plays while that is another device, and what the DJ says while it talks.</summary>
    sealed class Names : Component
    {
        public override Element Render()
        {
            var n = UseProps<NamesProps>();
            var p = n.P;
            var st = p.Stage;
            var c = st.Colours.Value;
            var look = MiniPlayerStyle.Active;
            float u = st.Layout.Value.U;
            string name = p.Bar.TitleText(), spoken = p.SpokenText();
            // the tall column has the device's own button
            bool away = n.Shape != MiniShape.Tall && p.Bar.DeviceIsRemote();
            string under = away ? Strings.Player.PlayingOn(p.Bar.RemoteDeviceName() ?? "") : spoken.Length > 0 ? spoken : p.ArtistText();
            var voice = look.Title(n.Shape);
            var title = voice.Set(name, u, c.Ink) with { Wrap = TextWrap.NoWrap, MaxLines = 1, Shrink = 0f };
            float size = voice.Size.At(u);
            Element first = !n.Fades ? title
                : !n.Marquee ? Cut(title)
                : Marquee.Of(voice.Lower ? name.ToLowerInvariant() : name, new Marquee.Style
                {
                    FontSize = size, LineHeight = size * voice.Leading, Weight = voice.Weight, FontFamily = title.FontFamily, CharSpacing = voice.Tracking, Foreground = c.Ink,
                    Speed = S.MarqueeEms * size, FadeBand = M.NameFade,
                });
            var second = look.Artist.Set(under, u, away || look.ArtistAccent ? c.Accent : c.Soft) with { Wrap = TextWrap.NoWrap, MaxLines = 1, Shrink = 0f };
            return Stage.TrackSwap(Stage.SwapKey(st.RowValue()), new BoxEl { Direction = 1, MinWidth = 0f, Children = [first, Cut(second)] });
        }

        static Element Cut(TextEl line) => new BoxEl { Direction = 0, MinWidth = 0f, ClipToBounds = true, EdgeFade = new EdgeFadeSpec(EdgeMask.Right, M.NameFade), Children = [line] };
    }

    // ══ THE PROGRESS ═════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The line between its two times.</summary>
    static Element Times(in Look m)
    {
        var (t, st) = (m.P.Transport, m.P.Stage);
        return new BoxEl
        {
            Key = "mini:times", Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, Gap = M.TimeGap,
            Children =
            [
                new BoxEl { Key = "times:elapsed", Direction = 0, Shrink = 0f, Children = [t.TimeText(false, T.TimeLabel)] },
                new BoxEl { Key = "times:line", Grow = 1f, Shrink = 1f, MinWidth = 0f, Direction = 0, AlignItems = FlexAlign.Center, Children = [t.SeekBar(st.Scrubbing, T.RowLine)] },
                new BoxEl { Key = "times:remaining", Direction = 0, Shrink = 0f, Children = [t.TimeText(true, T.TimeLabel)] },
            ],
        };
    }

    /// <summary>The line along the card's foot.</summary>
    static Element Edge(in Look m) => new BoxEl
    {
        Key = "mini:edge", AlignSelf = FlexAlign.End, JustifySelf = FlexAlign.Stretch, Height = R0.EdgeBand, Direction = 0,
        Children = [m.P.Transport.SeekBar(m.P.Stage.Scrubbing, T.EdgeLine)],
    };

    // ══ THE BUTTONS ══════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>A button of the card; null does nothing, and looks it. One that is narrower than a finger still answers to a finger's reach.</summary>
    static Element Button(in Look m, string key, string glyph, string tip, Action? press, bool on = false, float width = 0f, string? font = null, StageSize? size = null)
    {
        var button = P.Plain(m.K, glyph, press, new StageButton { Key = key, Glyph = size ?? M.Glyph, Font = font, On = on, Enabled = press is not null });
        float box = m.K.L.B, slop = 0.5f * (box - width);
        return ToolTip.Wrap(width > 0f && width < box ? button with { Width = width, HitSlop = new Edges4(slop, 0f, slop, 0f) } : button, tip);
    }

    /// <summary>The heart; an episode is kept with a plus and a tick, as everywhere.</summary>
    static string SaveGlyph(PlayerBarView v) => ActionIcons.Resolve(v.FaceIsEpisode ? ActionIcons.Save : ActionIcons.Heart, v.Liked).Glyph ?? Icons.Heart;

    static Element Save(in Look m, float width = 0f)
        => Button(in m, "mini:save", SaveGlyph(m.V), T.HeartTip(m.V.Liked), m.P.CanSave() ? m.P.Bar.Verbs.ToggleLike : null, m.V.Liked, width);

    static Element Previous(in Look m, float width = 0f)
        => Button(in m, "mini:previous", SegoeGlyphs.PreviousSolid, Loc.Get(Strings.Player.Previous), m.V.PrevEnabled && m.V.CanTransport ? m.P.Bar.Verbs.Previous : null, width: width, size: M.SkipGlyph);

    static Element Next(in Look m, float width = 0f)
        => Button(in m, "mini:next", SegoeGlyphs.NextSolid, Loc.Get(Strings.Player.Next), m.V.NextEnabled && m.V.CanTransport ? m.P.Bar.Verbs.Next : null, width: width, size: M.SkipGlyph);

    /// <summary>Play and pause; after a failure it tries again.</summary>
    static Element PlayButton(in Look m, float air = 0f)
    {
        var (primary, verbs) = (m.V.Primary, m.P.Bar.Verbs);
        return T.Play(m.K, "mini:play", m.Shape == MiniShape.Tall ? M.TallPlayGlyph : M.PlayGlyph, m.V.PauseGlyph, primary != PrimaryVerb.None,
            () => { if (primary == PrimaryVerb.Retry) verbs.Retry(); else verbs.TogglePlay("mini"); }) with { Margin = new Edges4(air, 0f, air, 0f) };
    }

    static string RepeatGlyph(PlayerBarView v) => v.RepeatGlyph.Length > 0 ? v.RepeatGlyph : Icons.RepeatAll;

    /// <summary>The lyrics, or what plays next: opens its page in the drawer, and closes it.</summary>
    static Element PageButton(in Look m, MiniDrawer page, float width = 0f)
    {
        var toggle = m.P.ToggleDrawer;
        bool on = m.P.Drawer.Value == page, lyrics = page == MiniDrawer.Lyrics;
        return Button(in m, lyrics ? "mini:lyrics" : "mini:queue", lyrics ? WaveeIcons.Lyrics : SegoeGlyphs.Queue, Loc.Get(lyrics ? Strings.Mini.LyricsTip : Strings.Mini.QueueTip), () => toggle(page), on, width,
            lyrics ? WaveeIcons.Font : null);
    }

    static Element Dots(in Look m) => Button(in m, "mini:options", Icons.More, Loc.Get(Strings.Mini.Options), m.Menus.ToggleOptions, m.Menus.Open.Value);

    static Element Back(in Look m) => Button(in m, "mini:back", Icons.FullScreen, Loc.Get(Strings.Mini.BackTip), m.P.BackToWavee);

    /// <summary>A button in a corner of the picture. On its plate it is white and the heart has the song's accent for a dark ground, whatever the theme's side.</summary>
    static Element OverButton(in Look m, string key, string glyph, string tip, Action? press, bool on, bool plate)
    {
        var c = m.C;
        ColorF accent = !plate || c.Dark ? c.Accent : PlayerPalette.Of(m.P.ArtUrl() ?? "", dark: true).Accent;
        ColorF ink = on ? accent : plate ? M.OnPlate : c.Ink;
        ColorF hot = plate ? M.PlateInk with { A = M.PlateHotA } : c.Wash;
        return ToolTip.Wrap(new BoxEl
        {
            Key = key, Width = M.Plate, Height = M.Plate, Shrink = 0f, HitSlop = Edges4.All(0.5f * (m.K.L.B - M.Plate)), AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Corners = CornerRadius4.All(m.Style.PlateCorner), Fill = plate ? M.PlateInk with { A = M.PlateA } : ColorF.Transparent, HoverFill = hot, PressedFill = hot, BrushTransitionMs = S.AnswerMs,
            Role = AutomationRole.Button, Focusable = press is not null, IsEnabled = press is not null, AllowFocusOnInteraction = false, Cursor = press is null ? null : CursorId.Hand, OnClick = press,
            Children = [P.GlyphOf(glyph, M.Glyph.At(m.K.U), press is null ? ink with { A = S.DisabledAlpha } : ink)],
        }, tip);
    }

    /// <summary>Where the music comes out: the device's picture, in the accent while it is another one than this PC, and the list of devices behind it.</summary>
    sealed class Device : Component
    {
        public override Element Render()
        {
            var (p, menus) = UseProps<WindowProps>();
            var k = StageLook.Of(p.Stage);
            var device = p.Transport.Device();
            return P.Button(in k, device.Glyph, Strings.Player.PlayingOn(device.Name), menus.ToggleDevices, new StageButton { Glyph = M.Glyph, On = p.Bar.DeviceIsRemote() });
        }
    }
}
