// ── Themes/Common/CommonStageFront.cs — the front of the full-screen player ─────────────────────────────────
//
// Everything that stands over the picture, in one tree for every picture: the core mounts it after the app's video surface, because a playing video
// erases whatever was painted before it. Under it the stage's own ground takes the pointer: two clicks on whatever is no control leave the full screen.
//
// The parts come in on the stage's beats (`StageCtx.In`): the picture first (it is where the bar's cover lands), the title and the shades, the controls and
// the panel, the top row.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;

using P = Wavee.Themes.Common.CommonStageParts;
using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonStageFront
{
    public static Element Template(StageForegroundProps p, in ViewContext ctx)
    {
        var st = p.Stage;
        return Stage.Layer with
        {
            Key = "stage:front", Focusable = true, BlocksBackgroundScroll = true,
            OnRealized = p.OnRealized, OnPointerMoveWithin = p.OnHoverMove, OnPointerExit = p.OnPointerExit, OnPointerWheel = p.OnPointerWheel,
            OnKeyDown = p.OnKeyDown, OnFocusChanged = p.OnFocusChanged,
            Children =
            [
                Stage.Layer with { Key = "front:ground", HitTestPassThrough = false, OnPointerReleased = e => { if (e.ClickCount >= 2) st.Exit(); } },
                P.While(() => st.In(1) && st.Layout.Value.Shape == Stage.PictureShape.Full, "front:shades",
                    P.Fades(() => !P.Bare(st), Stage.Layer with { Key = "stage:shades", Children = [Embed.Comp(new Props(st), static () => new Shades())] })),
                P.While(() => st.In(1) && Stage.PictureRules.ShowsSpectrum(st.PictureNow.Value, st.SpectrumPref.Value) && st.PictureNow.Value == Stage.PictureKind.Artist, "front:strip",
                    Embed.Comp(new Props(st), static () => new PhotoStrip())),
                CommonStagePicture.Square(st),
                P.OnBeat(st, 1, "front:title", P.Fades(() => !P.Bare(st), Stage.Layer with { Key = "stage:title", Children = [CommonStageTitle.Block(p.Title)] })),
                P.OnBeat(st, 2, "front:panel", p.Pane()),
                Flow.Show(() => st.In(1) && st.CaptionOn.Value, Stage.Layer with
                {
                    // the line moves with the singing: its own slice, so nothing around it is drawn again
                    Key = "stage:caption", HitTestVisible = false, HitTestPassThrough = false, RepaintBoundary = true,
                    Enter = new EnterExit(Dy: S.CaptionRise, Opacity: 0f, Active: true), Exit = P.Faded, Transition = S.Swap, Children = [p.Caption()],
                }),
                P.While(() => st.In(1) && st.EndCard.Value, "front:endcard", p.EndCard()),
                P.OnBeat(st, 2, "front:dock", CommonStageDock.Controls(p)),
                Flow.Show(() => st.In(2) && P.Bare(st), P.Still("front:hair", new BoxEl
                {
                    AlignSelf = FlexAlign.End, JustifySelf = FlexAlign.Stretch, Direction = 0, HitTestVisible = false, TabSkip = true, Children = [p.Transport.SeekBar(st.Scrubbing, s_hair)],
                })),
                P.OnBeat(st, 3, "front:top", CommonStageTop.Row(p)),
            ],
        };
    }

    // what is left of the progress line under a video that has the screen
    static readonly Func<SeekRailProps, Element> s_hair = static r => Embed.Comp(new HairProps(r), static () => new Hair());

    sealed record HairProps(SeekRailProps Rail);

    sealed class Hair : Component
    {
        public override Element Render()
            => CommonPlayerRail.Edge(new PlayerSeekRequest(UseProps<HairProps>().Rail, UseContext(Stage.StageContext)!.Colours.Value, PlayerSeekForm.Edge));
    }

    sealed record Props(Stage.StageCtx Stage);

    /// <summary>What makes words readable on a picture that fills the screen: the ground rising from the foot, a little of it at the top, and under a panel
    /// as far as the panel stands. The photo's own setting makes them weaker or stronger.</summary>
    sealed class Shades : Component
    {
        Stage.Layout _l;          // the shades that leave keep the place and the strength they had
        float _strength = 1f;

        public override Element Render()
        {
            var st = UseProps<Props>().Stage;
            var l = st.Layout.Value;
            var c = st.Colours.Value;
            int dim = st.HeroDim.Value;
            var kind = st.PictureNow.Value;
            if (l.Shape == Stage.PictureShape.Full || _l.W <= 0f)
                (_l, _strength) = (l, kind == Stage.PictureKind.Artist ? Stage.HeroRules.FootAlpha(dim) / Stage.HeroRules.FootAlpha(Stage.HeroRules.DefaultDim) : 1f);
            float k = _strength;
            ColorF At(float a) => c.Ground with { A = MathF.Min(1f, a * k) };
            bool under = _l.Upright && _l.Panelled, beside = _l.Panelled && !_l.Upright;
            GradientSpec foot = under
                ? Ui.GradientDown(new GradientStop(0f, At(0f)), new GradientStop(1f - S.UprightClear, At(0f)), new GradientStop(1f - S.UprightMiddle, At(S.UprightMiddleA)), new GradientStop(1f - S.UprightFull, At(1f)), new GradientStop(1f, At(1f)))
                : Ui.GradientDown(new GradientStop(0f, At(0f)), new GradientStop(1f - S.FootClear, At(0f)), new GradientStop(1f - S.FootMiddle, At(S.FootMiddleA)), new GradientStop(1f, At(1f)));
            float from = MathF.Max(0f, _l.Panel.X - S.SideLead * _l.U) / _l.W, full = _l.Panel.X / _l.W;
            var fill = Stage.Layer with { HitTestPassThrough = false };
            return P.Still("shades",
                beside ? fill with { Key = "shade:side", Gradient = Ui.GradientRight(new GradientStop(0f, At(0f)), new GradientStop(from, At(0f)), new GradientStop(full, At(S.SideA)), new GradientStop(1f, At(S.SideA))), Enter = P.Faded, Exit = P.Faded, Transition = S.Swap }
                       : new BoxEl { Visible = false },
                fill with { Key = under ? "shade:foot:tall" : "shade:foot", Gradient = foot, Enter = P.Faded, Exit = P.Faded, Transition = S.Swap },
                fill with { Key = "shade:top", Gradient = Ui.GradientDown(new GradientStop(0f, At(S.TopA)), new GradientStop(S.TopClear, At(0f)), new GradientStop(1f, At(0f))) });
        }
    }

    /// <summary>The music's spectrum over the photo: it stands on the title, as wide as the picture's column.</summary>
    sealed class PhotoStrip : Component
    {
        Stage.Layout _l;

        public override Element Render()
        {
            var st = UseProps<Props>().Stage;
            var l = st.Layout.Value;
            if (st.PictureNow.Value == Stage.PictureKind.Artist || _l.W <= 0f) _l = l;
            var style = Stage.PictureRules.SpectrumOf(Stage.PictureKind.Artist, st.SpectrumPref.Value);
            var ink = st.Colours.Value.Ink;
            var room = _l.Subject;
            float left = MathF.Max(_l.Left, room.X), width = MathF.Max(1f, MathF.Min(_l.Right, room.Right) - left), height = MathF.Min(S.PhotoStrip * _l.H, room.H);
            return P.Still("strip", P.At(new Stage.Box(left, room.Bottom - height, width, height)) with
            {
                Key = "strip:" + (int)style + (_l.Panelled ? ":p" : ""), Enter = P.Faded, Exit = P.Faded, Transition = S.Swap,
                Children = [style == Stage.SpectrumStyle.Bars ? Visualizer.StripBars(st.Slab, width, height) : Visualizer.StripLine(st.Slab, width, height, ink)],
            });
        }
    }
}
