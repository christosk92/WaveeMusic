// ── Themes/Common/CommonStage.cs — the full-screen player: what every theme registers, and its back ──────────────────────────
//
// ONE full screen for every theme. The parts, their places and their words are these files; a theme brings its plan (`StagePolicy.Plan`), its look
// (`StageStyle`) and the look of its lyrics, and nothing else.
//
//   CommonStage          the back: the ground and the pictures that fill the screen, under the video
//   CommonStageFront     everything over them, under the app's menus
//   CommonStageTop       the words of the picture and of the panel, the window's two buttons
//   CommonStagePicture   the square picture            CommonStagePhoto    the artist's photo
//   CommonStageTitle     the song's name and artists   CommonStageDock     the progress line and the buttons
//   CommonStagePanel     the panel's region            CommonStageSheet    its settings and the "…" menu
//   CommonStageQueue, CommonStageArtist, CommonStagePictures   three of the panels (the lyrics are `CommonPlayerLyrics`)
//   CommonStageCaption   the line being sung           CommonStageEndCard  "Up next in 5"
//
// THE BACK. The ground is still: the song's colour, a little lighter around the picture. Over it stands the picture that fills the screen, if it is one
// of those. A video is not drawn here: its place is kept hollow and the app's one video surface lies down in it, so nothing of the back may be painted
// over it and nothing above it in this tree may fade or move (`StageRootView.PictureRealized`).

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;

using P = Wavee.Themes.Common.CommonStageParts;
using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonStage
{
    /// <summary>A theme's full-screen player: <paramref name="style"/> is its look, <paramref name="lyrics"/> the look of its lyrics in both players.
    /// <paramref name="id"/> starts the names of its templates.</summary>
    public static void Register(ViewRegistryBuilder views, string id, StageStyle style, CommonPlayerLyricsLook lyrics)
    {
        views.AddStyle(StyleKeys.Stage, style);
        views.AddStyle(StyleKeys.PlayerLyrics, CommonPlayerLyrics.Style(lyrics));
        views.Add(ViewKeys.StageRoot, Back, id + ".back");
        views.Add(ViewKeys.StageForeground, CommonStageFront.Template, id + ".front");
        views.Add(ViewKeys.StagePane, CommonStagePanel.Template, id + ".panel");
        views.Add(ViewKeys.StageGallery, CommonStagePictures.Template, id + ".pictures");
        views.Add(ViewKeys.QueueStagePane, CommonStageQueue.Template, id + ".queue");
        views.Add(ViewKeys.StageArtistPane, CommonStageArtist.Template, id + ".artist");
        views.Add(ViewKeys.StageCaption, CommonStageCaption.Template, id + ".caption");
        views.Add(ViewKeys.StageEndCard, CommonStageEndCard.Template, id + ".endcard");
    }

    static Element Back(StageRootProps props, in ViewContext ctx) => props.Mount(Draw);

    /// <summary>Runs inside the surface's render: it reads no signal, each part does.</summary>
    static Element Draw(StageRootView v)
    {
        var st = v.Stage;
        return new BoxEl
        {
            Key = "stage:back", Width = v.Width, Height = v.Height, ZStack = true, ClipToBounds = true,
            Children =
            [
                Embed.Comp(new Props(st), static () => new Ground()) with { Key = "back:ground" },
                P.While(() => st.PictureNow.Value == Stage.PictureKind.Artist, "stage:photo", Embed.Comp(new CommonStagePhoto.Props(v.Photo, Photo: true), static () => new CommonStagePhoto())),
                P.While(() => st.PictureNow.Value == Stage.PictureKind.Canvas, "stage:canvas:still", Embed.Comp(new CommonStagePhoto.Props(v.Photo, Photo: false), static () => new CommonStagePhoto())),
                Embed.Comp(new Props(st), static () => new Canvas()) with { Key = "back:canvas" },
                P.While(() => st.PictureNow.Value == Stage.PictureKind.Visualizer, "stage:visualizer", Embed.Comp(new Props(st), static () => new Face())),
                Flow.Show(() => st.PictureNow.Value == Stage.PictureKind.Video, Stage.Layer with { Key = "stage:video", Children = [Embed.Comp(new VideoProps(v), static () => new VideoPlace())] }),
            ],
        };
    }

    sealed record Props(Stage.StageCtx Stage);

    /// <summary>The ground: the song's colour, lit around the picture. The next song's colour comes over it.</summary>
    sealed class Ground : Component
    {
        static readonly MotionTokenDef s_change = MotionTokenDef.Eased(S.GroundMs, Easing.FluentStandard, ReducedMotionPolicy.KeepFade);

        public override Element Render()
        {
            var c = UseProps<Props>().Stage.Colours.Value;
            var flat = new BoxEl { Key = "ground:flat", AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch, Fill = c.Ground, BrushTransitionMs = S.GroundMs };
            if (!StageStyle.Active.Wash) return Stage.Layer with { Children = [flat] };
            var clear = c.Lit with { A = 0f };
            return Stage.Layer with
            {
                Children =
                [
                    flat,
                    new BoxEl
                    {
                        Key = "ground:lit:" + c.Lit.GetHashCode(), AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch, Enter = P.Faded, Exit = P.Faded, Transition = s_change,
                        Gradient = new GradientSpec(GradientShape.Radial, 0f, [new GradientStop(0f, c.Lit), new GradientStop(S.WashEnd, clear), new GradientStop(1f, clear)])
                        {
                            RadialCenter = new Point2(S.WashX, S.WashY), RadialRadius = new Point2(S.WashReachX, S.WashReachY),
                        },
                    },
                ],
            };
        }
    }

    /// <summary>Spotify's Canvas. Its layer stays mounted and is told whether it is the picture: a playing canvas cannot fade, so it leaves through its own
    /// still (<c>CanvasVideo</c>).</summary>
    sealed class Canvas : Component
    {
        public override Element Render() => CanvasVideo.StageLayer(UseProps<Props>().Stage.PictureNow.Value == Stage.PictureKind.Canvas);
    }

    /// <summary>The visualizer. Another one, and the same one beside a panel, comes in over the last: a visualizer finds its middle when it is built
    /// (<c>Stage.Layout.Subject</c>). One with edges of its own (<c>Visualizer.Catalog.IsFramed</c>) is drawn in that place, so it never runs behind the song's
    /// name and the buttons; the others have the whole stage. A resize lays the same one out again; the live palette re-renders it once per change, never per
    /// tick.</summary>
    sealed class Face : Component
    {
        static readonly LayoutTransition s_swap = new(TransitionChannels.Bounds, TransitionDynamics.Tween(S.FaceMs, Easing.FluentDecelerate),
            Enter: new EnterExit(Sx: S.FaceScale, Sy: S.FaceScale, Opacity: 0f, Active: true), Exit: P.Faded);

        Stage.Layout _l;

        public override Element Render()
        {
            var st = UseProps<Props>().Stage;
            var l = st.Layout.Value;
            if (st.PictureNow.Value == Stage.PictureKind.Visualizer || _l.W <= 0f) _l = l;
            var kind = st.Kind.Value;
            var palette = st.Palette.Value;
            string url = st.Art.Value;
            var place = _l.Subject;
            bool framed = Visualizer.Catalog.IsFramed(kind);
            var box = framed ? place : new Stage.Box(0f, 0f, _l.W, _l.H);
            var spec = framed ? new Visualizer.FaceSpec(box.W, box.H, Preview: false, CoverUrl: url.Length > 0 ? url : null)
                : new Visualizer.FaceSpec(box.W, box.H, Preview: false, CoverUrl: url.Length > 0 ? url : null,
                    SafeLeft: place.X, SafeTop: place.Y, SafeRight: place.Right, SafeBottom: place.Bottom, Dark: Visualizer.Catalog.IsPhotos(kind));
            Visualizer.UseScopeReader(Context, st.Slab, Visualizer.Catalog.UsesScope(kind));
            return Stage.Layer with
            {
                HitTestVisible = false, HitTestPassThrough = false,
                Children =
                [
                    P.At(box) with
                    {
                        Key = "viz:" + (int)kind + (_l.Panelled ? ":p" : ""), Layout = s_swap, EdgeFade = framed ? new EdgeFadeSpec(_l.Panelled ? EdgeMask.All : EdgeMask.Vertical, S.FaceEdge * _l.U) : null,
                        Children = [Visualizer.Face(kind, st.Slab, in palette, in spec)],
                    },
                ],
            };
        }
    }

    sealed record VideoProps(StageRootView View);

    /// <summary>The music video's place. The box that moves is hollow (the video follows it, and a moving box that paints would draw every tile it crosses
    /// again on every frame); the black a film stands on is a still box under it: the whole screen, or the frame beside a panel. As a panel closes the
    /// black comes back once the growing picture has reached the edges; until then the ground shows around it, as it does while the picture shrinks.</summary>
    sealed class VideoPlace : Component
    {
        static readonly LayoutTransition s_glide = new(TransitionChannels.Bounds, TransitionDynamics.Tween(S.GlideMs, S.Glide), SizeMode.Reflow);

        Stage.Layout _l;
        bool _beside;

        public override Element Render()
        {
            var v = UseProps<VideoProps>().View;
            var st = v.Stage;
            var l = st.Layout.Value;
            if (st.PictureNow.Value == Stage.PictureKind.Video || _l.W <= 0f) _l = l;
            bool beside = _l.Shape == Stage.PictureShape.Wide, wasBeside = _beside;
            _beside = beside;
            var place = P.At(_l.Picture) with { HitTestVisible = false, HitTestPassThrough = false, Layout = s_glide };
            return Stage.Layer with
            {
                HitTestVisible = false, HitTestPassThrough = false,
                Children =
                [
                    beside ? new BoxEl { Visible = false } : new BoxEl
                    {
                        Key = "stage:picture:ground", AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch, Fill = Tok.MediaLetterbox,
                        Enter = wasBeside ? P.Faded with { DelayMs = S.GlideMs } : default, Transition = S.Swap,
                    },
                    beside && st.In(1) ? place with
                    {
                        Key = "stage:picture:letterbox", Fill = Tok.MediaLetterbox, Corners = CornerRadius4.All(StageStyle.Active.PictureCorner),
                        Enter = P.Faded, Exit = P.Faded, Transition = S.Swap,
                    } : new BoxEl { Visible = false },
                    place with { Key = "stage:picture:box", OnRealized = v.PictureRealized },
                ],
            };
        }
    }
}
