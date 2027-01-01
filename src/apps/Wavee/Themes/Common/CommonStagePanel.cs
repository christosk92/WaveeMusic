// ── Themes/Common/CommonStagePanel.cs — the panel beside the full-screen player's picture ──────────────────────────────────
//
// One place for the lyrics, what plays next, the artist and the list of all pictures (`Stage.Layout.Panel`). It fades in where it stands as the picture
// makes room, and out again; one panel takes another's place by a cross-fade. The core keeps each panel's body and its scroll position while another shows.
//
// The region is a little wider than its text on both sides (`Bleed`): a row's plate and a focused button's ring reach past the text's edge, and every
// panel's text starts on the same line.

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;

using P = Wavee.Themes.Common.CommonStageParts;
using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonStagePanel
{
    /// <summary>How far the region reaches past its text on both sides.</summary>
    public static float Bleed(in Stage.Layout l) => MathF.Round(S.RowBleed * l.ListU);

    /// <summary>The layout a panel's body is measured by: the last one that had a panel, so a body that fades out, or waits unseen, keeps its measure.
    /// <paramref name="held"/> is the body's own field.</summary>
    public static Stage.Layout Standing(Stage.StageCtx st, ref Stage.Layout held)
    {
        var now = st.Layout.Value;
        if (now.Panelled || held.W <= 0f) held = now;
        return held;
    }

    public static Element Template(StagePaneProps props, in ViewContext ctx) => Embed.Comp(props, static () => new Panel());

    sealed class Panel : Component
    {
        static readonly LayoutTransition s_glide = new(TransitionChannels.Position, TransitionDynamics.Tween(S.GlideMs, S.Glide));

        Stage.Layout _l;     // a panel that closes keeps its place while it fades
        bool _open;

        public override Element Render()
        {
            var p = UseProps<StagePaneProps>();
            var st = p.Stage;
            bool open = st.Layout.Value.Panelled, glides = _open && open;   // it was open: a video taking the picture's place moves it
            _open = open;
            var place = Standing(st, ref _l).Panel;
            float bleed = Bleed(in _l);
            return P.Fades(() => st.Layout.Value.Panelled, Stage.Layer with
            {
                Key = "stage:panel",
                Children =
                [
                    P.At(new Stage.Box(place.X - bleed, place.Y, place.W + 2f * bleed, place.H)) with
                    {
                        Key = "panel:place", Direction = 1, Layout = glides ? s_glide : null,
                        Children =
                        [
                            Ctx.Provide(LyricsBox.Context, new LyricsBox(new EdgeFadeSpec(EdgeMask.Top | EdgeMask.Bottom, 0f, MathF.Round(S.LyricsFadeTop * place.H), 0f, MathF.Round(S.LyricsFadeFoot * place.H)), bleed),
                                p.Panes(Frame, Nothing)),
                        ],
                    },
                ],
            });
        }

        static Element Frame(Element body) => Stage.Layer with { ZStack = false, Direction = 1, Enter = P.Faded, Exit = P.Faded, Transition = S.Swap, Children = [body] };

        static Element Nothing() => new BoxEl { HitTestVisible = false };
    }
}
