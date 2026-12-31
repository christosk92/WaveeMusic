// ── Themes/Common/CommonStagePicture.cs — the full-screen player's square picture ─────────────────────────────────────
//
// The cover, a cover with the music's spectrum, or one of the players the cover can stand in (a record, a CD, a cassette, a reel): whatever it is, it
// takes the ONE place `Stage.Layout.Picture` gives a square, so picking another moves nothing. As a panel opens or closes the square glides to its new
// place and size; a new song cross-fades inside it (`Stage.CoverSwap`). It is where the bar's cover lands as the full screen opens.
//
// The pictures that fill the stage (a visualizer, the artist's photo, a Canvas, a video) stand under everything: `CommonStage`.

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using Wavee.Theming.Contracts;

using P = Wavee.Themes.Common.CommonStageParts;
using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonStagePicture
{
    public const string Key = "stage:cover";

    /// <summary>The square glides as one picture: scaled, never laid out again on the way.</summary>
    static readonly LayoutTransition s_glide = new(TransitionChannels.Bounds, TransitionDynamics.Tween(S.GlideMs, S.Glide), SizeMode.ScaleCorrect);

    public static Element Square(Stage.StageCtx st)
        => P.While(() => st.Layout.Value.Shape == Stage.PictureShape.Square, "stage:square", Embed.Comp(new Props(st), static () => new Picture()));

    sealed record Props(Stage.StageCtx Stage);

    sealed class Picture : Component
    {
        Stage.Layout _l;            // what leaves keeps the place and the picture it had
        Stage.PictureKind _kind;

        public override Element Render()
        {
            var st = UseProps<Props>().Stage;
            var k = StageLook.Of(st);
            var kind = st.PictureNow.Value;
            if (k.L.Shape == Stage.PictureShape.Square || _l.W <= 0f) (_l, _kind) = (k.L, kind);
            var spectrum = _kind == Stage.PictureKind.Cover ? Stage.PictureRules.SpectrumOf(_kind, st.SpectrumPref.Value) : Stage.SpectrumStyle.Off;
            var track = st.RowValue();
            string url = track.IsValid ? Controls.ArtUrl(track.ImageId) ?? "" : "";
            return Stage.Layer with
            {
                HitTestVisible = false, HitTestPassThrough = false,
                Children =
                [
                    P.At(_l.Picture) with
                    {
                        Key = Key, ZStack = true, Layout = s_glide,
                        Children =
                        [
                            new BoxEl
                            {
                                Key = "picture:" + (int)_kind + ":" + (int)spectrum, Width = _l.Picture.W, Height = _l.Picture.H, Enter = P.Faded, Exit = P.Faded, Transition = S.Swap,
                                Children = [Stage.PictureRules.IsDeck(_kind) ? Stage.DeckPicture(st, _kind, _l.Picture.W) : Cover(in k, _l, spectrum, url, st.Slab)],
                            },
                        ],
                    },
                ],
            };
        }
    }

    /// <summary>The cover alone, on a strip of the spectrum as wide as itself, or round in the spectrum's ring.</summary>
    static Element Cover(in StageLook k, in Stage.Layout l, Stage.SpectrumStyle spectrum, string url, Visualizer.Slab slab)
    {
        float side = l.Picture.W;
        switch (spectrum)
        {
            case Stage.SpectrumStyle.Bars or Stage.SpectrumStyle.Line:
            {
                float art = MathF.Floor(side * (1f - S.SpectrumStrip - S.SpectrumGap)), strip = MathF.Floor(side * S.SpectrumStrip);
                return new BoxEl
                {
                    Width = side, Height = side, Direction = 1, Justify = FlexJustify.SpaceBetween, AlignItems = l.TitleCentred ? FlexAlign.Center : FlexAlign.Start,
                    Children =
                    [
                        Art(in k, url, art, k.Style.PictureCorner),
                        spectrum == Stage.SpectrumStyle.Bars ? Visualizer.StripBars(slab, art, strip) : Visualizer.StripLine(slab, art, strip, k.C.Ink),
                    ],
                };
            }
            case Stage.SpectrumStyle.Ring:
            {
                float art = MathF.Floor(side / Stage.Ring.BoxRatio);
                return new BoxEl
                {
                    Width = side, Height = side, ZStack = true,
                    Children =
                    [
                        new BoxEl { AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center, Children = [Visualizer.RingAround(slab, art)] },
                        new BoxEl { AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center, Children = [Art(in k, url, art, 0.5f * art)] },
                    ],
                };
            }
            default:
                return Art(in k, url, side, k.Style.PictureCorner);
        }
    }

    static Element Art(in StageLook k, string url, float side, float corner) => new BoxEl
    {
        Width = side, Height = side, Shrink = 0f, Corners = CornerRadius4.All(corner),
        Shadow = k.Style.Shadow ? new ShadowSpec(S.ShadowBlur * k.U, S.ShadowDrop * k.U, 0f, S.ShadowInk with { A = k.C.Dark ? S.ShadowDark : S.ShadowLight }) : default,
        Children = [Stage.CoverSwap(url, side, corner, side > S.SmallPicture ? S.DecodeLarge : S.DecodeSmall, Stage.Entry.MorphKey)],
    };
}
