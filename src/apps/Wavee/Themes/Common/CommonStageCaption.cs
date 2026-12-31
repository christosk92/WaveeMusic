// ── Themes/Common/CommonStageCaption.cs — the line being sung, over a visualizer ────────────────────────────────────────
//
// The line before it, the line being sung and the line after it (or, in a long break, three dots that breathe), centred over the picture's foot. The core
// (`Stage.CaptionHost`) keeps the time and moves the wipe; this draws what one of its renders decided (`StageCaptionProps`).
//
//   • The sung part of the line fills as the lyrics do, and a soft glow in the accent follows the voice. A line that is only timed as a whole comes in lit.
//   • Every line is keyed by its place in the song, so a hand-over is a leaving line and an arriving one, one after the other (`Stage.CaptionSlot`).
//   • A VEIL in the ground's colour lies exactly under the lines and fades out around them, as strong as it must be for the weakest of them to read on the
//     visualizer's own colours: never a plate.

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;

using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonStageCaption
{
    public static Element Template(StageCaptionProps props, in ViewContext ctx)
    {
        if (ctx.Hooks.UseContext(Stage.StageContext) is not { } st) return Stage.Layer;
        var c = st.Colours.Value;
        string gen = props.Generation;
        var lines = new List<Element>(3);
        if (props.PreviousText is { } previous) lines.Add(Around(previous, "cap:p:" + gen + ":" + props.PreviousIndex, props, in c));
        if (props.Dots) lines.Add(Dots("cap:d:" + gen + ":" + props.Anchor, props, in c));
        else if (props.ActiveText is { } active) lines.Add(Sung(active, "cap:a:" + gen + ":" + props.ActiveIndex, props, in c));
        if (props.NextText is { } next) lines.Add(Around(next, "cap:n:" + gen + ":" + props.NextIndex, props, in c));

        return Stage.Layer with
        {
            HitTestVisible = false, HitTestPassThrough = false,
            Children =
            [
                new BoxEl
                {
                    Key = "cap:block", Width = props.Width, AlignSelf = FlexAlign.End, JustifySelf = FlexAlign.Start, Margin = new Edges4(props.X, 0f, 0f, props.Bottom),
                    Direction = 1, AlignItems = FlexAlign.Center, HitTestVisible = false,
                    Children =
                    [
                        new BoxEl
                        {
                            ZStack = true, HitTestVisible = false,
                            Children =
                            [
                                Veil(c.Ground, VeilStrength(in c, st.Palette.Value)),
                                new BoxEl { Direction = 1, AlignItems = FlexAlign.Center, Gap = Stage.Layout.CaptionLineGap, HitTestVisible = false, Children = lines.ToArray() },
                            ],
                        },
                    ],
                },
                .. props.Ticker,
            ],
        };
    }

    // ── the lines ──────────────────────────────────────────────────────────────

    /// <summary>In the voice of the panels' headings, in the song's own letters.</summary>
    static TextEl Line(string text, float size, float line, ColorF ink, int lines) => StageStyle.Active.Heading.Face(text) with
    {
        Size = size, LineHeight = line, MinSize = 0f, Weight = StageStyle.Active.Heading.Weight, CharSpacing = StageStyle.Active.Heading.Tracking, Case = TextCase.AsWritten, Color = ink,
        Wrap = TextWrap.Wrap, TextAlign = TextAlign.Center, MaxLines = lines, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
    };

    static BoxEl Slot(string key, StageCaptionProps p) => new()
    {
        Key = key, Direction = 1, AlignItems = FlexAlign.Center, MaxWidth = p.Width, HitTestVisible = false,
        Enter = Stage.CaptionSlot.Enter, Exit = Stage.CaptionSlot.Exit, Layout = Stage.CaptionSlot.Motion,
    };

    static Element Around(string text, string key, StageCaptionProps p, in PlayerColours c) => Slot(key, p) with { Children = [Line(text, p.ContextSize, p.ContextLineHeight, c.Soft, 1)] };

    static Element Sung(string text, string key, StageCaptionProps p, in PlayerColours c)
    {
        ColorF ink = c.Ink, bloom = p.Bloom;
        TextEl main = Line(text, p.ActiveSize, p.ActiveLineHeight, ink, Stage.Layout.CaptionActiveMaxLines), glow = main with { Color = bloom };
        if (p.Wipe is { } w)
        {
            main = main with { Wipe = new GlyphWipe(ink, ink with { A = Stage.Tone.CaptionUnsungA }, w.Split, w.Softness, w.Lift) { Run = w.Run }, OnRealized = p.OnMain };
            glow = glow with { Wipe = new GlyphWipe(bloom, bloom with { A = 0f }, w.Split, w.Softness, w.Lift) { Run = w.Run }, OnRealized = p.OnGlow };
        }
        Element line = new BoxEl
        {
            ZStack = true, HitTestVisible = false,
            Children = [new BoxEl { Direction = 1, Blur = Stage.Tone.CaptionBloomSigma, Opacity = Stage.Tone.CaptionBloomA, HitTestVisible = false, Children = [glow] }, main],
        };
        return Slot(key, p) with
        {
            Gap = S.CaptionUnderGap, Children = p.Secondary is { Length: > 0 } under ? [line, Line(under, p.ContextSize, p.ContextLineHeight, c.Soft, S.CaptionUnderLines)] : [line],
        };
    }

    /// <summary>A break: as tall as the line it stands for. The inner row is what breathes, so nothing here moves it.</summary>
    static Element Dots(string key, StageCaptionProps p, in PlayerColours c)
    {
        float d = Lyrics.Interlude.DotSize(large: true);
        ColorF ink = c.Ink;
        Element Dot(FloatSignal level) => new BoxEl { Width = d, Height = d, Shrink = 0f, Corners = Radii.Circle(d), Fill = ink, Opacity = (Prop<float>)level };
        var levels = p.DotAlpha;
        return Slot(key, p) with
        {
            Height = p.ActiveLineHeight, Direction = 0, Justify = FlexJustify.Center,
            Children =
            [
                new BoxEl
                {
                    Direction = 0, Shrink = 0f, Gap = Lyrics.Interlude.DotGap(large: true), AlignItems = FlexAlign.Center, OnRealized = p.OnDots, Children = [Dot(levels[0]), Dot(levels[1]), Dot(levels[2])],
                },
            ],
        };
    }

    // ── the veil ──────────────────────────────────────────────────────────────

    /// <summary>The first layer under the lines: it grows past them by its fade, and moves with them when a hand-over changes their size.</summary>
    static Element Veil(ColorF veil, float alpha) => new BoxEl
    {
        Key = "cap:veil", HitTestVisible = false, Direction = 1, Margin = new Edges4(-S.VeilX, -S.VeilY, -S.VeilX, -S.VeilY),
        Layout = new LayoutTransition(TransitionChannels.Bounds, MotionTok.StandardEnter.ToDynamics(), SizeMode.Relayout), EdgeFade = new EdgeFadeSpec(EdgeMask.Horizontal, S.VeilX, 0f, S.VeilX, 0f),
        Children =
        [
            new BoxEl { Height = S.VeilY, HitTestVisible = false, Gradient = Ui.GradientDown(Ramp(veil, alpha, rising: true)) },
            new BoxEl { Grow = 1f, HitTestVisible = false, Fill = veil with { A = alpha } },
            new BoxEl { Height = S.VeilY, HitTestVisible = false, Gradient = Ui.GradientDown(Ramp(veil, alpha, rising: false)) },
        ],
    };

    /// <summary>From clear to <paramref name="alpha"/> or back, without an edge at either end (a smoothstep).</summary>
    static GradientStop[] Ramp(ColorF veil, float alpha, bool rising)
    {
        var stops = new GradientStop[S.VeilStops];
        for (int i = 0; i < stops.Length; i++)
        {
            float t = i / (float)(stops.Length - 1), s = t * t * (3f - 2f * t);
            stops[i] = new GradientStop(t, veil with { A = alpha * (rising ? s : 1f - s) });
        }
        return stops;
    }

    /// <summary>The least the veil needs for the soft ink to read on the ground and on the four colours the visualizers paint with.</summary>
    static float VeilStrength(in PlayerColours c, in Visualizer.Palette paint)
    {
        ReadOnlySpan<ColorF> grounds = [c.Ground, paint.A with { A = 1f }, paint.B with { A = 1f }, paint.C with { A = 1f }, paint.Deep with { A = 1f }];
        return ColorScience.ScrimAlpha(c.Soft, c.Ground, grounds, ColorScience.TextContrast, Stage.Tone.CaptionVeilA);
    }
}
