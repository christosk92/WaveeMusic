// ── Themes/Common/CommonStageTop.cs — the full-screen player's top row: what the picture is, what stands beside it, the window ────────
//
// Two groups of words that are always the same words in the same order: the picture (Cover, Visualizer, Video where the song has one, and the list of
// all of them) and the panel beside it (Lyrics, Up next, Artist, and its settings). A press on the panel's chosen word closes the panel. Then the
// window's two buttons, in the corner every window closes in. On an upright stage the panel's words stand in their own row over the panel.
//
// A song without lyrics keeps "Lyrics" chosen, faint, so the next song with lyrics shows them again.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using Wavee.Theming.Contracts;

using P = Wavee.Themes.Common.CommonStageParts;
using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonStageTop
{
    public const string Key = "stage:top";

    public static Element Row(StageForegroundProps p) => P.WithControls(p.Stage, Stage.Layer with
    {
        Key = Key,
        Children =
        [
            Embed.Comp(new Props(p), static () => new PictureWords()) with { Key = "top:picture" },
            Embed.Comp(new Props(p), static () => new PanelWords()) with { Key = "top:panel" },
            Embed.Comp(new Props(p), static () => new WindowButtons()) with { Key = "top:window" },
        ],
    });

    sealed record Props(StageForegroundProps P);

    /// <summary>A group of the row between <paramref name="left"/> and <paramref name="right"/> of the stage, standing at <paramref name="at"/>.</summary>
    static Element Group(in StageLook k, float top, float left, float right, FlexJustify at, float gap, params Element[] parts) => Stage.Layer with
    {
        Children =
        [
            new BoxEl
            {
                AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.Stretch, Height = k.L.B, Margin = new Edges4(left, top, k.L.W - right, 0f),
                Direction = 0, AlignItems = FlexAlign.Center, Justify = at, HitTestPassThrough = true,
                Children = [P.Held(k.St, gap, parts)],
            },
        ],
    };

    static float WordAir(in StageLook k) => k.Style.WordPad * k.Style.Word.Size.At(k.U);

    static float WordGap(in StageLook k) => k.L.Narrow ? 0f : S.WordGap * k.U;

    sealed class PictureWords : Component
    {
        public override Element Render()
        {
            var st = UseProps<Props>().P.Stage;
            var k = StageLook.Of(st);
            var group = Stage.PictureRules.GroupOf(st.PictureNow.Value);
            var row = new List<Element>(4)
            {
                Word(in k, "top:cover", Strings.Player.Style.Cover, group == Stage.PictureGroup.Cover, () => st.SetGroup(Stage.PictureGroup.Cover)),
                Word(in k, "top:visualizer", Strings.Stage.Mode.Visualizer, group == Stage.PictureGroup.Visualizer, () => st.SetGroup(Stage.PictureGroup.Visualizer)),
            };
            if (st.HasVideo.Value) row.Add(Word(in k, "top:video", Strings.Stage.Mode.Video, group == Stage.PictureGroup.Video, () => st.SetGroup(Stage.PictureGroup.Video)));
            row.Add(P.Button(in k, Icons.ViewGrid, Loc.Get(Strings.Stage.Pictures.AllTip), st.TogglePictures, new StageButton
            {
                Soft = true, On = st.PicturesOpen.Value, Realized = h => st.PicturesButton.Value = h,
            }) with { Key = "top:all", Layout = s_shift });
            return Group(in k, k.L.Top, k.L.Left - WordAir(in k), k.L.W, FlexJustify.Start, WordGap(in k), row.ToArray());
        }
    }

    /// <summary>"Video" comes and goes with the song: the button after it slides to its new place.</summary>
    static readonly LayoutTransition s_shift = new(TransitionChannels.Position, TransitionDynamics.Tween(S.GlideMs, S.Glide));

    sealed class PanelWords : Component
    {
        public override Element Render()
        {
            var st = UseProps<Props>().P.Stage;
            var k = StageLook.Of(st);
            var chosen = st.PicturesOpen.Value ? Stage.PaneKind.None : st.PictureNow.Value == Stage.PictureKind.Video ? st.VideoPanelPicked.Value : st.PanelPicked.Value;
            var words = st.Words.Value;
            bool song = st.SongPlays();
            bool Faint(Stage.PaneKind pane) => Stage.PaneRules.IsEmpty(pane, words, song);
            // up to the window's buttons; on an upright stage in a row of their own, under a cover that has the stage to itself in its middle
            bool own = k.L.Upright, middle = own && !k.L.Panelled && k.L.TitleCentred && k.L.Shape != Stage.PictureShape.Full;
            return Group(in k, k.L.PanelWordsTop, middle ? 0f : k.L.Left - WordAir(in k), own ? k.L.W : k.L.PanelWordsRight,
                middle ? FlexJustify.Center : own ? FlexJustify.Start : FlexJustify.End, WordGap(in k),
                Word(in k, "top:lyrics", Strings.Stage.Mode.Lyrics, chosen == Stage.PaneKind.Lyrics, () => st.TogglePanel(Stage.PaneKind.Lyrics), Faint(Stage.PaneKind.Lyrics)),
                Word(in k, "top:queue", Strings.Stage.Mode.Queue, chosen == Stage.PaneKind.Queue, () => st.TogglePanel(Stage.PaneKind.Queue)),
                Word(in k, "top:artist", Strings.Stage.Mode.Artist, chosen == Stage.PaneKind.Artist, () => st.TogglePanel(Stage.PaneKind.Artist), Faint(Stage.PaneKind.Artist)),
                CommonStageSheet.Button(UseProps<Props>().P));
        }
    }

    sealed class WindowButtons : Component
    {
        public override Element Render()
        {
            var st = UseProps<Props>().P.Stage;
            var k = StageLook.Of(st);
            return Group(in k, k.L.Top, 0f, k.L.WindowRight, FlexJustify.End, 0f,
                P.Button(in k, SegoeGlyphs.MiniPlayer, Loc.Get(Strings.Stage.MiniTip), st.OpenMini, new StageButton { Key = "top:mini" }),
                P.Button(in k, Icons.BackToWindow, Loc.Get(Strings.Stage.ExitTip), st.Exit, new StageButton { Key = "top:exit" }));
        }
    }

    /// <summary>A word of the row. The chosen one is the full ink with a line under it in the accent; in a theme without the line the others step back a
    /// little more. <paramref name="faint"/>: chosen, but there is nothing to show.</summary>
    static Element Word(in StageLook k, string key, string label, bool on, Action press, bool faint = false)
    {
        var c = k.C;
        var voice = k.Style.Word;
        float em = voice.Size.At(k.U), air = WordAir(in k);
        ColorF rest = faint ? c.Dim : on ? c.Ink : k.Style.WordUnderline ? c.Soft : c.Dim;
        var text = voice.Set(Loc.Get(label), k.U, rest) with { HoverColor = c.Ink, BrushTransitionMs = S.AnswerMs, Wrap = TextWrap.NoWrap, MaxLines = 1, AlignSelf = FlexAlign.Center };
        return new BoxEl
        {
            Key = key, Height = k.L.B, Shrink = 0f, ZStack = true, Padding = new Edges4(air, 0f, air, 0f), Corners = CornerRadius4.All(k.Style.ButtonCorner(k.L.B)),
            Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent,
            Role = AutomationRole.ToggleButton, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand, OnClick = press,
            Children = k.Style.WordUnderline
                ? [text, new BoxEl { Direction = 1, AlignSelf = FlexAlign.Center, HitTestVisible = false, Children = [Embed.Comp(new Underline.Props(c.Accent, S.UnderlineBelow * em - 0.5f * S.UnderlineH, on), static () => new Underline())] }]
                : [text],
        };
    }

    /// <summary>The line under the chosen word: it runs out from the word's middle.</summary>
    sealed class Underline : Component
    {
        public sealed record Props(ColorF Ink, float Drop, bool On);

        bool _seen;

        public override Element Render()
        {
            var p = UseProps<Props>();
            float to = p.On ? 1f : 0f, from = _seen ? 1f - to : to;
            _seen = true;
            UseTransition(AnimChannel.ScaleX, from, to, S.UnderlineMs, Easing.FluentDecelerate, DepKey.From(p.On));
            return new BoxEl
            {
                Height = S.UnderlineH, Corners = CornerRadius4.All(S.UnderlineCorner), Fill = p.Ink, OffsetY = p.Drop, HitTestVisible = false,
                ScaleX = to, TransformOriginX = 0.5f, BrushTransitionMs = S.GroundMs,   // the rest value: the next song's colours draw it again
            };
        }
    }
}
