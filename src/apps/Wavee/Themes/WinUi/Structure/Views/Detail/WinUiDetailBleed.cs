// ── Themes/WinUi/Structure/Views/Detail/WinUiDetailBleed.cs — the Compact hero's cover: edge to edge behind the words, melting into the page ──────────────
//
// The sizes, the colour and the zoom are `WinUiCoverBleed`'s (with the owner's words and a drawing). What stands here, behind the head and its bar, is one picture of two layers:
//
//   the colour    the cover's hue, whole down to the words, then eased away under them; a cover that was not graded yet fades its colour in
//   the picture   the page's own cover (a slot) or the artwork, a square, faded out along its foot, where the colour shows
//
// The picture is cut in two at the words, for the cover that flies in from a card. The flying one is drawn over the whole page: so it lands on what stands over the words and
// melts into that, and what lies behind the words is a part of the page from its first frame. The two parts show the same rows where they meet and fade as one picture, and both
// follow the hero's height while it glides, so the cut never shows.
//
// It goes up with the page and has faded before the words dock (`ShyStage.Photo`). The pinned bar's small cover is not this one shrunk: it fades in there, on a thin ground of the
// same colour (`WinUiShyBar`). The words lie over the picture and let the pointer through beside them, so the cover keeps its click, its drag and what the page puts on it.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Scroll.Effects;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using VerticalLayout = Wavee.Detail.VerticalLayout;

namespace Wavee.Themes.WinUi;

internal static partial class WinUiDetailFrame
{
    /// <summary>What <paramref name="draw"/> paints in the colour the cover of <paramref name="id"/> melts into (null: it has none, or is not graded yet). The colour often lands while
    /// the head is on its way, on a page that comes in or in a window that became narrow, and a head that is drawn again then stops in its tracks: so what is painted in it is
    /// drawn by itself. <c>again</c>: this was drawn before, a colour that lands now fades in.</summary>
    static Element InTint(Detail.Identity id, Func<ColorF?, bool, Element> draw) => Embed.Comp(new TintProps(id, draw), static () => new Tinted());

    sealed record TintProps(Detail.Identity Id, Func<ColorF?, bool, Element> Draw);

    sealed class Tinted : Component
    {
        public override Element Render()
        {
            var p = UseProps<TintProps>();
            bool again = WinUiDetailRules.Rendered(Context);
            return p.Draw(TintOf(p.Id), again);
        }
    }

    /// <summary>What the cover of <paramref name="id"/> melts into; null while it is not graded, and for one without a hue. A list without a picture of its own has the colour its
    /// payload names. Read in a render: it follows the grading and the theme.</summary>
    static ColorF? TintOf(Detail.Identity id)
    {
        bool light = R.IsLight;
        ColorF hue;
        if ((id.PaletteUrl ?? id.CoverUrl) is { Length: > 0 } url)
        {
            _ = Palette.Watch(url).Value;
            if (Palette.TryScheme(url, light, out Scheme scheme)) hue = ColorScience.Accent(in scheme);
            else if (Palette.CanGrade(url) && !Palette.HasFreshNegative(url)) return null;   // on its way
            else if (id.CardAccent != 0) hue = ColorScience.ToColor(id.CardAccent);
            else return null;
        }
        else if (id.CardAccent != 0) hue = ColorScience.ToColor(id.CardAccent);
        else return null;
        return WinUiCoverBleed.TintOf(hue, light, WinUiCoverBleed.Ink(light), Tok.AccentTextPrimary);
    }

    /// <summary>The cover behind the head of a page <paramref name="width"/> wide whose words start at <paramref name="room"/> (the file header).</summary>
    /// <param name="rendered">The hero has been drawn before: a cover that comes now (a window that became narrow) fades in; the page's own entrance has the first one.</param>
    /// <param name="span">How far the hero collapses: without a travelling head the cover goes up with the hero, as it does.</param>
    /// <param name="reopen">A Tab onto something on the cover once it has gone: the page glides back to its top.</param>
    static Element Bleed(Detail.Identity id, Detail.FrameSlots slots, Detail.FrameActions acts, float width, float room, bool rendered, float span, Action<bool> reopen, ShyStage stage)
    {
        float foot = WinUiCoverBleed.FootOf(room);
        BoxEl way = stage.Photo("hero-bleed:way", new BoxEl
        {
            ZStack = true, Grow = 1f, MinWidth = 0f,
            Children =
            [
                InTint(id, (tint, again) => Melt(tint, room, again)),
                new BoxEl { Key = "hero-bleed:front", Direction = 1, MinWidth = 0f, Children = [Picture(id, slots, acts, width, room)] },
            ],
        }) with
        {
            Height = foot, Shrink = 0f, Animate = HeroHeightMotion,
            // The two layers fade as one: the colour would show through a picture that fades by itself.
            OpacityGroup = true, HitTestVisible = Prop.Of(() => !stage.Gone.Value), OnFocusChanged = reopen,
        };
        if (stage.Travel is null) way = way.Parallax(0.0, span, 0f, -span).Fade(VerticalLayout.ExpandedFadeStart(span), span, 1f, 0f);
        return new BoxEl
        {
            // It gives the head no height (a layer counts with its margin): the head is as tall as its rows, also in the first frame of a window that became narrow, when they are
            // still on their way to where they stand over a cover.
            Key = "hero-bleed", Direction = 1, MinWidth = 0f, Margin = new Edges4(0f, 0f, 0f, -foot),
            Layout = new LayoutTransition(TransitionChannels.Opacity, MotionTok.ControlFast.ToDynamics(), ExitDynamics: WinUiDetailRules.CoverLeaves),
            Enter = WinUiDetailRules.CoverEnter(rendered), Exit = WinUiDetailRules.FormSwap, Children = [way],
        };
    }

    /// <summary>The colour under the picture. Another colour (the cover changed in place, or has just been graded) fades in over the one before it.</summary>
    static Element Melt(ColorF? tint, float room, bool again) => new BoxEl
    {
        Key = "hero-bleed:melt", ZStack = true, Grow = 1f, MinWidth = 0f, HitTestVisible = false,
        Children = tint is not { } colour ? [] :
        [
            new BoxEl
            {
                Key = "hero-bleed:tint:" + colour.ToHex(), Direction = 1, MinWidth = 0f,
                Enter = WinUiDetailRules.SwapEnter(again), Exit = WinUiDetailRules.FormSwap, Transition = MotionTok.ControlNormal,
                Children =
                [
                    new BoxEl { Key = "whole", Height = room - WinUiCoverBleed.HoldAir, Shrink = 0f, Fill = colour, Animate = HeroHeightMotion },
                    new BoxEl { Key = "eased", Grow = 1f, Margin = new Edges4(0f, -WinUiCoverBleed.Seam, 0f, 0f), Gradient = WinUiCoverBleed.EaseOf(colour) },
                ],
            },
        ],
    };

    /// <summary>The picture, as wide as the page, with the click, the drag and the flight's landing place the cover beside the words has in a wider window (<see cref="Cover"/>):
    /// what stands over the words, then what goes on under them (the file header).</summary>
    static BoxEl Picture(Detail.Identity id, Detail.FrameSlots slots, Detail.FrameActions acts, float width, float room)
    {
        float height = WinUiCoverBleed.HeightOf(room), lift = slots.Cover is null ? 0f : WinUiCoverBleed.LiftOf(width, room);
        int decode = WinUiDetailRules.CoverDecode(width);
        string? flight = Design.MorphKeys.ForGenerated(id.Subject.Text);
        // What the flight carries: the picture as it is cropped and coloured here (a generated cover flies whole). It lies under the cover, which is the same picture.
        Element? landing = flight is null || id.CoverGenerated || id.CoverUrl is not { Length: > 0 } url ? null
            : Landing(url, decode, WinUiCoverBleed.CropOf(width, lift), slots.Cover is null ? 1f : WinUiDetailRules.ListCoverSaturation);
        var seen = new Detail.CoverWindow(lift, room);
        Element top = Ctx.Provide(Detail.CoverSeen, seen, slots.Cover?.Invoke(width) ?? Art());
        Element foot = Ctx.Provide(Detail.CoverSeen, seen, slots.Cover is null ? Art() : slots.CompactCover?.Invoke(width) ?? Art());
        BoxEl picture = new()
        {
            Key = "hero-bleed:cover", Direction = 1, Width = width, Height = height, Shrink = 0f, EdgeFade = WinUiCoverBleed.FadeOf(height), Animate = HeroHeightMotion,
            Draggable = acts.CoverDrag is { } drag ? Drag.Source(drag) : null,
            Children =
            [
                new BoxEl
                {
                    // The page's own cover carries a flight tag of its own: of the two the engine lands on the larger one, and this is a hairline taller than what is seen of that.
                    Key = "hero-bleed:over", MorphId = id.CoverGenerated ? Design.MorphKeys.Whole(flight) : flight, Direction = 1, Grow = 1f, Shrink = 1f, MinHeight = 0f,
                    Margin = new Edges4(0f, 0f, 0f, -2f * WinUiCoverBleed.Seam),
                    Children =
                    [
                        new BoxEl
                        {
                            Key = "seen", ZStack = true, Grow = 1f, Shrink = 1f, MinHeight = 0f, Margin = new Edges4(0f, 0f, 0f, WinUiCoverBleed.Seam), ClipToBounds = true,
                            Children = landing is null ? [Square(top)] : [landing, Square(top)],
                        },
                    ],
                },
                new BoxEl
                {
                    // The picture hangs from this strip's foot, which is its own: it shows the rows that follow at every height the hero glides through.
                    Key = "hero-bleed:under", Direction = 0, AlignItems = FlexAlign.End, Height = WinUiCoverBleed.Under, Shrink = 0f, ClipToBounds = true, HitTestVisible = false,
                    Children = [new BoxEl { Key = "whole", ZStack = true, Width = width, Height = height, Shrink = 0f, Animate = HeroHeightMotion, Children = [Square(foot)] }],
                },
            ],
        };
        return Clicks(picture, acts);

        Element Art() => id.CoverUrl is { Length: > 0 } ? Controls.Artwork(id.CoverUrl, width, width, 0f, decodePx: decode) : BlankCover(width, seen);

        // The whole square, standing `lift` above the page's top.
        BoxEl Square(Element cover) => new()
        {
            Key = "square", Direction = 1, Width = width, Height = width, Shrink = 0f, Margin = new Edges4(0f, -lift, 0f, 0f), Animate = HeroPlaceMotion,
            Children = [Embed.Comp(new ZoomProps(id.CoverUrl ?? "", cover), static () => new CoverZoom())],
        };
    }

    static Element Landing(string url, int decode, MediaScrim.Crop crop, float saturation) => Ui.Image(url, ImageFit.Cover, 1f, decode, 0f, ColorF.Transparent) with
    {
        Key = "landing", FocusX = crop.FocusX, FocusY = crop.FocusY, FocusFrameX = crop.FrameX, FocusFrameY = crop.FrameY, Saturation = saturation,
    };

    /// <summary>A cover without a picture, of which only a part is <paramref name="seen"/>: the plate every empty cover has, and its note in the middle of that part, as large as that
    /// asks for (in the middle of the whole square it would be huge, and half under the words).</summary>
    internal static BoxEl BlankCover(float size, Detail.CoverWindow seen) => new()
    {
        Key = "cover:blank", ZStack = true, Width = size, Height = size, Shrink = 0f,
        Children = Controls.NoArtMark(size, seen.Height) is { } note
            ? [Controls.CoverTile(null, size, size, 0f), note with { Margin = new Edges4(0f, seen.Top, 0f, 0f) }]
            : [Controls.CoverTile(null, size, size, 0f)],
    };

    sealed record ZoomProps(string Url, Element Cover);

    /// <summary>The square cover, as much larger (about its middle: the same off every side) as takes a border printed round it out of the picture. One that has been measured (any
    /// visit but the first) stands at its size at once; one that is measured on the page eases to it.</summary>
    sealed class CoverZoom : Component
    {
        string? _url;
        float _zoom = 1f;

        public override Element Render()
        {
            var p = UseProps<ZoomProps>();
            bool another = !string.Equals(_url, p.Url, StringComparison.Ordinal);
            float zoom = Palette.Tone(p.Url) is { } map ? WinUiCoverBleed.ZoomOf(map) : another ? 1f : _zoom, from = another ? zoom : _zoom;
            (_url, _zoom) = (p.Url, zoom);
            DepKey to = DepKey.From(zoom);
            UseTransition(AnimChannel.ScaleX, from, zoom, WinUiCoverBleed.ZoomMs, Easing.SmoothOut, to);
            UseTransition(AnimChannel.ScaleY, from, zoom, WinUiCoverBleed.ZoomMs, Easing.SmoothOut, to);
            return new BoxEl
            {
                Direction = 1, Grow = 1f, MinWidth = 0f, ScaleX = zoom, ScaleY = zoom, TransformOriginX = 0.5f, TransformOriginY = 0.5f, Children = [p.Cover],
            };
        }
    }
}
