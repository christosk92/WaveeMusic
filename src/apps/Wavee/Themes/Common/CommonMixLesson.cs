// ── Themes/Common/CommonMixLesson.cs — the Learn Mix dialog, in each theme's voice (#48 Mix, owner 2026-11-28) ──────────────────────
//
// One layout, three voices. Each theme registers ViewKeys.MixLesson with its own template, which hands this file its LOOK (a
// `MixLessonLook` built in its Rules: its type roles, its controls, its plates, its corners). The core's modal popup holds the card.
//
//   ┌ Learn Mix                ▬▬ ▬▬ ▬▬ ▬▬ ▬▬ ▬▬ ▬▬ ▬▬ ▬▬ ▬▬ ▬▬                                       ✕ ┐   the head: the progress jumps
//   │ Night Drive → Sunrise    Mix Songs Take apart Volume Bass Filter Echo Tempo Overlap Presets Done │
//   │ ┌ Your mix  2 of 5 layers in                          ● Volume ● Bass ○ Filter ○ Echo ○ Tempo ┐   │   the stage: the mix's plane
//   │ │ ▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌▍▌ (the overlap washed, a hard cut dashed)       │   │   always; the layer planes (a
//   │ └ bar 4    5     6     7     8     9     10    11                                            ┘   │   row each in the take-apart,
//   │ ┌ ③ Filter                                                                 Closes to 500 Hz ┐   │   the focused lane, the deck);
//   │ │ ‾‾‾‾‾‾‾‾‾‾‾‾╲                                    ● ◌ Drag here                            │   │   the take-apart's bands; the
//   │ └──────────────────────────────────────────────────────────────────────────────────────────┘   │   chapter's panel
//   │ ▭ ④ Echo   Up next ▭ ⑤ Tempo                                                                │
//   ├──────────────────────────────────────────────────────────────────────────────────────────────┤
//   │ ● LAYER 3 OF 5 · FILTER                                    [Without filter|With filter] ▶ Play │   the foot: the words, the one
//   │ Push Night Drive into the distance                                          [Next: Echo →]   │   comparison, Play, the one
//   │ …                                                       Skipping? We'll set it for you.     │   primary action
//   └──────────────────────────────────────────────────────────────────────────────────────────────┘
//
// MOTION. Every plane's box glides between chapters (a FLIP of its place and size, the concept's 0.9 s) and its pose on top (scale, opacity)
// eases with the concept's delays. The take-apart is a 3D scene: its planes are paths drawn through one perspective camera (PathEl.Space;
// Rules, "The take-apart"). The whole scene makes ONE eased move out of the mix and one back: every plane's turn, depth and box on one
// clock, so at every frame they share one camera; while apart nothing moves but the peel's one change. The parts' names sit in a gutter
// on their planes' left and ride their projected left edges (a track sampled from the plane's own path). The waveform's six paths, the bands'
// envelopes and the lane's curves keep a fixed verb stream and morph to each new picture (PathEl.Morph); the lane follows the pointer at
// once while held.

using System.Collections.Immutable;
using System.Globalization;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Render;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using L = Wavee.Themes.Common.CommonMixLessonRules;

namespace Wavee.Themes.Common;

/// <summary>How a theme draws the lesson (built in its Rules from its own roles and controls).</summary>
public sealed record MixLessonLook
{
    /// <summary>The card: its plate and edge (null: none), its corner; the planes' plates and corner; the mix's plate; the lane's ground.</summary>
    public required ColorF Card { get; init; }
    public ColorF? CardStroke { get; init; }
    public required float Corner { get; init; }
    public required ColorF Plane { get; init; }
    public required ColorF PlaneFocus { get; init; }
    public required ColorF PlaneStroke { get; init; }
    public required ColorF MixPlane { get; init; }
    public required float PlaneCorner { get; init; }
    /// <summary>The panels' cards (songs, overlap, presets) and the pills.</summary>
    public required ColorF PanelCard { get; init; }
    public ColorF? PanelStroke { get; init; }
    public required ColorF Pill { get; init; }
    public required ColorF Well { get; init; }
    /// <summary>Null: round dots, badges and handles. A value: squares with this corner (Zune).</summary>
    public float? Square { get; init; }
    public required ColorF Accent { get; init; }
    public required ColorF Success { get; init; }
    public required ColorF Critical { get; init; }
    /// <summary>The ink of a layer that is off, the dividers, a future progress segment.</summary>
    public required ColorF Quiet { get; init; }
    public required ColorF Rule { get; init; }
    public required ColorF Track { get; init; }
    /// <summary>The handle's plate and the tip's.</summary>
    public required ColorF HandlePlate { get; init; }
    public required ColorF TipPlate { get; init; }
    /// <summary>The room the foot takes under the stage (the words in this theme's type).</summary>
    public required float FootReserve { get; init; }

    public required Func<string, TextEl> Title { get; init; }
    public required Func<string, TextEl> Sub { get; init; }
    public required Func<string, TextEl> Segment { get; init; }
    public required Func<string, TextEl> PlaneName { get; init; }
    public required Func<string, TextEl> Meta { get; init; }
    public required Func<string, TextEl> Readout { get; init; }
    public required Func<string, TextEl> Small { get; init; }
    public required Func<string, TextEl> Ruler { get; init; }
    public required Func<string, TextEl> Eyebrow { get; init; }
    public required Func<string, TextEl> CopyTitle { get; init; }
    public required Func<string, TextEl> Body { get; init; }
    public required Func<string, TextEl> Strong { get; init; }
    public required Func<string, TextEl> Caption { get; init; }
    public required Func<string, TextEl> Big { get; init; }

    /// <summary>The one primary action (its forward glyph after the label): key, label, action.</summary>
    public required Func<string, string, Action, Element> Primary { get; init; }
    /// <summary>A secondary button with a leading glyph (Play / Stop): key, label, glyph, action.</summary>
    public required Func<string, string, string, Action, Element> Secondary { get; init; }
    /// <summary>A glyph button (close, ⓘ): key, glyph, action, its name.</summary>
    public required Func<string, string, Action, string, Element> Glyph { get; init; }
    /// <summary>Two choices (Without | With): key, labels, the first selected, pick (true: the first).</summary>
    public required Func<string, string, string, bool, Action<bool>, Element> Segmented { get; init; }
    /// <summary>A small square command (−, +, ‹, ›): key, glyph, action, name, enabled.</summary>
    public required Func<string, string, Action, string, bool, Element> SquareButton { get; init; }
    /// <summary>A choice chip (a preset): key, label, on, pick.</summary>
    public required Func<string, string, bool, Action, Element> Chip { get; init; }
    /// <summary>A command button with words (Switch major / minor): key, label, action.</summary>
    public required Func<string, string, Action, Element> Command { get; init; }
    /// <summary>A toggle (Beatmatching): key, on, set.</summary>
    public required Func<string, bool, Action<bool>, Element> Toggle { get; init; }
    /// <summary>Two tabs: key, labels, selected, pick.</summary>
    public required Func<string, string, string, int, Action<int>, Element> Tabs { get; init; }
}

public static class CommonMixLesson
{
    static ColorF Hue(uint argb) => R.Ink.DataDot(argb);
    static ColorF Ink(uint argb, MixLessonLook look) => argb == 0 ? look.Quiet : R.Ink.DataDot(argb);
    static ColorF Mul(ColorF c, float a) => c with { A = c.A * a };
    static CornerRadius4 Round(float d, MixLessonLook look) => CornerRadius4.All(look.Square ?? d / 2f);
    static string N(int i) => i.ToString(CultureInfo.InvariantCulture);

    /// <summary>The card's size in a window of <paramref name="vp"/>: the concept's at most, the window less its inset.</summary>
    public static (float W, float H) CardSize(Size2 vp)
        => (MathF.Max(1f, MathF.Min(L.MaxWidth, vp.Width - 2f * L.Inset)), MathF.Max(1f, MathF.Min(L.MaxHeight, vp.Height - 2f * L.Inset)));

    /// <summary>The dialog in <paramref name="look"/>.</summary>
    public static Element Dialog(MixLessonProps p, MixLessonLook look, in ViewContext ctx)
    {
        var vp = ctx.Hooks.UseContext(Viewport.Size);
        var (w, h) = CardSize(vp);
        float sw = MathF.Max(1f, w - 2f * L.FootPadX);
        float sh = MathF.Max(L.MinStageH, MathF.Min(L.FrameH, h - L.HeadH - L.StageFoot - look.FootReserve));
        return new BoxEl
        {
            Key = "mix:lesson", Direction = 1, Width = w, Height = h, Shrink = 0f, ClipToBounds = true, Corners = CornerRadius4.All(look.Corner),
            Fill = look.Card, BorderColor = look.CardStroke ?? ColorF.Transparent, BorderWidth = look.CardStroke is null ? 0f : 1f, Shadow = Elevation.Dialog,
            BlocksBackgroundScroll = true,
            Children =
            [
                Head(p, look),
                new BoxEl
                {
                    Key = "mix:lesson:stage-row", Direction = 0, Height = sh, Shrink = 0f, Padding = new Edges4(L.FootPadX, 0f, L.FootPadX, 0f),
                    Children = [Stage(p, look, sw, sh)],
                },
                new BoxEl { Height = L.StageFoot, Shrink = 0f },
                new BoxEl { Height = 1f, Shrink = 0f, Fill = look.Rule },
                Foot(p, look),
            ],
        };
    }

    // ── the head ─────────────────────────────────────────────────────────────────────────────────────────────────────

    static Element Head(MixLessonProps p, MixLessonLook look)
    {
        var segs = new Element[p.Segments.Length];
        for (int i = 0; i < segs.Length; i++)
        {
            var s = p.Segments[i];
            ColorF bar = s.Current ? look.Accent : s.Passed ? (s.Hue == 0 ? look.Accent : Hue(s.Hue)) : look.Track;
            ColorF ink = s.Current ? Tok.TextPrimary : Tok.TextSecondary;
            segs[i] = new BoxEl
            {
                Key = s.Key, Direction = 1, Gap = L.SegmentLabelGap, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = L.SegmentTarget, Role = AutomationRole.Button, Focusable = true,
                Cursor = CursorId.Hand, OnClick = s.Go, Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent,
                Children =
                [
                    new BoxEl { Height = L.SegmentBar, Shrink = 0f, Corners = CornerRadius4.All(look.Square ?? L.SegmentBar / 2f), Fill = bar, BrushTransitionMs = L.BrushMs },
                    look.Segment(s.Label) with { Color = ink, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f, BrushTransitionMs = L.BrushMs },
                ],
            };
        }
        return new BoxEl
        {
            Key = "mix:lesson:head", Direction = 0, AlignItems = FlexAlign.Center, Gap = L.HeadGap, Height = L.HeadH, Shrink = 0f,
            Padding = new Edges4(L.HeadPadL, L.HeadPadT, L.HeadPadR, L.HeadPadB),
            Children =
            [
                new BoxEl
                {
                    Direction = 1, Gap = L.TitleGap, Width = L.TitleColumn, Shrink = 0f, MinWidth = 0f,
                    Children =
                    [
                        look.Title(p.Title) with { Key = "mix:lesson:title", MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
                        look.Sub(p.Sub) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f },
                    ],
                },
                new BoxEl { Key = "mix:lesson:progress", Direction = 0, Gap = L.SegmentGap, Grow = 1f, Basis = 0f, MinWidth = 0f, Children = segs },
                look.Glyph("mix:lesson:close", Icons.ChromeClose, p.Close, p.CloseLabel),
            ],
        };
    }

    // ── the foot ─────────────────────────────────────────────────────────────────────────────────────────────────────

    static Element Foot(MixLessonProps p, MixLessonLook look)
    {
        var c = p.Copy;
        ColorF eyebrowInk = c.Success ? look.Success : c.Hue == 0 ? look.Accent : Hue(c.Hue);
        var copy = new List<Element>(4)
        {
            new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = L.CopyGap, MinWidth = 0f,
                Children =
                [
                    new BoxEl { Width = L.DotSize, Height = L.DotSize, Shrink = 0f, Corners = Round(L.DotSize, look), Fill = eyebrowInk, BrushTransitionMs = L.BrushMs },
                    look.Eyebrow(c.Eyebrow) with { Color = eyebrowInk, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f },
                ],
            },
            look.CopyTitle(c.Title) with { Key = "mix:lesson:copy:title", Wrap = TextWrap.Wrap, MinWidth = 0f },
            look.Body(c.Body) with { Key = "mix:lesson:copy:body", Wrap = TextWrap.Wrap, MaxWidth = L.CopyMax, MinWidth = 0f, Color = Tok.TextSecondary },
        };
        if (c.Task is { } t)
            copy.Add(new BoxEl
            {
                Key = "mix:lesson:task", Direction = 0, AlignItems = FlexAlign.Center, Gap = L.TaskGap, MinWidth = 0f, Margin = new Edges4(0f, L.TaskTop, 0f, 0f),
                Children =
                [
                    new BoxEl
                    {
                        Width = L.TaskRing, Height = L.TaskRing, Shrink = 0f, Corners = Round(L.TaskRing, look), AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                        Fill = t.Done ? look.Success : ColorF.Transparent, BorderColor = t.Done ? look.Success : CommonMixLessonRules.Hint(p.TargetHue), BorderWidth = t.Done ? 0f : L.RingStroke,
                        BrushTransitionMs = L.BrushMs,
                        Children = t.Done ? [Ui.Icon(Icons.Accept, L.TaskCheck, Tok.TextOnAccentPrimary)] : [],
                    },
                    look.Body(t.Words) with { Color = Tok.TextPrimary, MaxLines = 2, Wrap = TextWrap.Wrap, Shrink = 1f, MinWidth = 0f },
                    look.Body(t.Value) with { Key = "mix:lesson:task:value", Color = Tok.TextSecondary, MaxLines = 1, Shrink = 0f },
                ],
            });
        var top = new List<Element>(2);
        if (p.Compare is { } cmp) top.Add(look.Segmented("mix:lesson:compare", cmp.BeforeLabel, cmp.AfterLabel, cmp.Before, cmp.Pick));
        top.Add(look.Secondary("mix:lesson:play", p.PlayLabel, p.Playing ? Icons.Stop : Icons.Play, p.TogglePlay));
        return new BoxEl
        {
            Key = "mix:lesson:foot", Direction = 0, Gap = L.FootGap, Grow = 1f, Basis = 0f, MinHeight = 0f, MinWidth = 0f,
            Padding = new Edges4(L.FootPadX, L.FootPadT, L.FootPadX, L.FootPadB),
            Children =
            [
                new BoxEl
                {
                    Key = "mix:lesson:copy", Direction = 1, Gap = L.CopyGap, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, ClipToBounds = true,
                    Children = [new BoxEl
                    {
                        Key = "mix:lesson:copy:" + (int)p.Stage + ":" + (int)p.Phase + ":" + p.Step, Direction = 1, Gap = L.CopyGap, MinWidth = 0f,
                        Enter = new EnterExit(Opacity: 0f, Active: true), Transition = MotionTokenDef.Eased(L.WaveMs, Easing.FluentDecelerate, ReducedMotionPolicy.SnapEnd),
                        Children = copy.ToArray(),
                    }],
                },
                new BoxEl
                {
                    Direction = 1, Justify = FlexJustify.SpaceBetween, AlignItems = FlexAlign.End, Shrink = 0f,
                    Children =
                    [
                        new BoxEl { Key = "mix:lesson:controls", Direction = 0, AlignItems = FlexAlign.Center, Gap = L.ControlGap, Children = top.ToArray() },
                        new BoxEl
                        {
                            Direction = 1, AlignItems = FlexAlign.End, Gap = L.CtaGap,
                            Children =
                            [
                                look.Primary("mix:lesson:next", p.CtaLabel, p.Next),
                                new BoxEl
                                {
                                    Height = L.HintHeight, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center,
                                    Children = [look.Caption(p.CtaHint) with { Key = "mix:lesson:hint", MaxLines = 1 }],
                                },
                            ],
                        },
                    ],
                },
            ],
        };
    }

    // ── the stage ────────────────────────────────────────────────────────────────────────────────────────────────────

    static readonly LayoutTransition Glide = new(TransitionChannels.Position | TransitionChannels.Size,
        TransitionDynamics.Tween(L.MoveMs, Easing.FluentDecelerate), Size: SizeMode.Reveal);

    static Element Stage(MixLessonProps p, MixLessonLook look, float sw, float sh)
    {
        bool split = p.Stage == MixLessonStage.Apart && p.Phase != MixLessonPhase.Flat;
        var layers = new List<Element>(14);
        // Back to front: the layer planes, the take-apart's scene (projected paths; whole on the mix and invisible outside the take-apart; over
        // the planes, so the sum folding back passes in front of the rows arriving under it, never behind them), the mix in front (it steps
        // back in over the folded sum).
        for (int j = p.Planes.Length - 1; j >= 0; j--) layers.Add(PlaneSlot(p.Planes[j], j, look, p, split, sw, sh));
        layers.Add(Embed.Comp(new BandsProps(p, look, split, p.Stage == MixLessonStage.Apart, sw, sh), static () => new MixBands()) with { Key = "mix:lesson:bands" });
        layers.Add(MixSlot(p, look, split, sw, sh));
        if (p.Songs is { } songs) layers.Add(Panel("mix:lesson:panel:songs", CommonMixLessonPanels.Songs(songs, look, sw), L.PanelTopSongs * sh / L.FrameH, sh));
        if (p.Overlap is { } ov) layers.Add(Panel("mix:lesson:panel:overlap", CommonMixLessonPanels.Overlap(ov, look, sw), L.PanelTopOverlap * sh / L.FrameH, sh));
        if (p.Presets is { } pr) layers.Add(Panel("mix:lesson:panel:presets", CommonMixLessonPanels.Presets(pr, look), L.PanelTopSongs * sh / L.FrameH, sh));
        return new BoxEl { Key = "mix:lesson:stage", Width = sw, Height = sh, Shrink = 0f, ZStack = true, Children = layers.ToArray() };
    }

    /// <summary>A chapter's panel under the mix: it rises in, and fades away when the chapter changes.</summary>
    static Element Panel(string key, Element body, float top, float sh) => new BoxEl
    {
        Key = key, JustifySelf = FlexAlign.Stretch, AlignSelf = FlexAlign.Start, Margin = new Edges4(0f, top, 0f, 0f), Height = MathF.Max(1f, sh - top),
        Direction = 1, Enter = new EnterExit(Opacity: 0f, Dy: L.PanelRise, Active: true), Exit = new EnterExit(Opacity: 0f, Active: true),
        Transition = MotionTokenDef.Eased(L.PanelMs, Easing.FluentDecelerate, ReducedMotionPolicy.SnapEnd), Children = [body],
    };

    /// <summary>A box placed in the stage at (l, t), its place and size gliding between chapters.</summary>
    static BoxEl Place(string key, float l, float t, float w, float h, float delay, Element body) => new()
    {
        Key = key, JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(l, t, 0f, 0f), Width = MathF.Max(1f, w), Height = MathF.Max(1f, h),
        Shrink = 0f, Direction = 1, Layout = Glide with { DelayMs = delay }, Children = [body],
    };

    /// <summary><paramref name="body"/> under a pose that eases to each new value (the first lands at rest).</summary>
    static Element Pose(string key, BoxEl body, MixPose pose, float ms, float delay, float fadeMs = L.FadeMs)
        => Embed.Comp(new PoseProps(body, pose, ms, delay, fadeMs), static () => new MixPoseBox()) with { Key = key };

    static MotionTokenDef MorphMotion => MotionTokenDef.Eased(L.WaveMs, Easing.FluentDecelerate, ReducedMotionPolicy.SnapEnd);
    static MotionTokenDef CardMotion => MotionTokenDef.Eased(L.CardMs, L.TurnEase, ReducedMotionPolicy.SnapEnd);

    /// <summary>A part's plane: turned into the deck while apart; else flat on the mix (the camera at rest), a strip on the folded sum's band
    /// in the same proportion as in the deck, so the turn takes it out of the band and the turn back lays it on the band again. Its plate,
    /// its envelope's left and width (the sum's waveform: one time axis), its space and the deck's scale.</summary>
    readonly record struct PartFrame(float L, float T, float W, float H, float X0, float Ww, Space3D Space, float K);

    static PartFrame PartAt(int k, bool apart, MixLessonProps p, float sw, float sh)
    {
        if (apart)
        {
            var a = L.Apart(k, sw, sh);
            float s = L.Fit(sw, sh).K, inset = L.SumWaveX * s;
            return new PartFrame(a.L, a.T, a.W, a.H, a.L + inset, MathF.Max(1f, a.W - 2f * inset), a.Space, s);
        }
        var f = SumAt(p, false, sw, sh);
        float band = MathF.Max(1f, f.Bottom - f.Top), h = band * L.PartH / (L.SumH - L.SumBandT - L.SumRulerH);
        return new PartFrame(f.L, (f.Top + f.Bottom) / 2f - h / 2f, f.W, h, f.X0, f.Ww, f.Space, f.K);
    }

    /// <summary>A part of the take-apart as a pane of tinted glass: a translucent plate edged in its hue with a sheen along its top edge, its
    /// centre line, and its waveform as a filled mirrored envelope on the sum's time axis, under a white rim and a soft glow. The rim and the
    /// glow are fills grown from the envelope (never strokes), so a silent stretch draws nothing but the centre line. A deeper pane keeps less
    /// contrast (Rules, Depth). Its box, turn and depth move on the scene's one clock (<see cref="CardMotion"/>).</summary>
    static Element Band(MixLessonBand b, int k, MixLessonProps p, MixLessonLook look, bool apart, float sw, float sh)
    {
        var c = PartAt(k, apart, p, sw, sh);
        ColorF hue = Hue(b.Hue);
        float dim = L.Depth(k), top = c.T + L.CardEnvPadY * c.K, ah = MathF.Max(1f, c.H - 2f * L.CardEnvPadY * c.K), corner = look.PlaneCorner * c.K;
        var motion = CardMotion;
        // The peel recolours a part (the basses' clash): its hue cross-fades like the name's dot, never a one-frame swap.
        PathEl Projected(string part, PathData geo) => new()
        {
            Key = "mix:lesson:band:" + b.Key + ":" + part, Geometry = geo, Width = sw, Height = sh, JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start,
            Morph = motion, Space = c.Space, SpaceMotion = motion, BrushTransitionMs = L.BrushMs,
        };
        var card = new BoxEl
        {
            Width = sw, Height = sh, ZStack = true, HitTestVisible = false,
            Children =
            [
                Projected("plate", L.Plate(c.L, c.T, c.W, c.H, corner)) with { Fill = Mul(look.Plane, L.CardFillAlpha), StrokeColor = Mul(hue, L.CardEdgeAlpha * dim),
                    Stroke = new StrokeStyle(L.BandStroke) },
                Projected("sheen", HLine(c.L + corner, c.L + c.W - corner, c.T)) with { StrokeColor = Tok.TextPrimary with { A = L.CardSheenAlpha * dim }, Stroke = new StrokeStyle(L.BandStroke) },
                Projected("line", HLine(c.X0, c.X0 + c.Ww, top + ah / 2f)) with { StrokeColor = Mul(hue, L.BandLineAlpha * dim), Stroke = new StrokeStyle(L.BandStroke) },
                Projected("glow", Envelope(b.Levels, c.X0, top, c.Ww, ah, L.CardEnvGlow * c.K)) with { Fill = Mul(hue, L.CardEnvGlowAlpha * dim) },
                Projected("rim", Envelope(b.Levels, c.X0, top, c.Ww, ah, L.CardEnvRim * c.K)) with { Fill = Tok.TextPrimary with { A = L.CardEnvEdge * dim } },
                Projected("env", Envelope(b.Levels, c.X0, top, c.Ww, ah, 0f)) with { Fill = Mul(hue, L.CardEnvAlpha * dim) },
            ],
        };
        return Pose("mix:lesson:band:" + b.Key, card, MixPose.Rest with { Opacity = apart ? 1f : 0f }, L.FadeMs, 0f);
    }

    /// <summary>The explode axis: four faint rails from the sum's band corners straight back to the deepest pane's, through every pane's
    /// corners (lines in depth converge, so they show the scene's vanishing point). Projected here (a rail crosses depths, so no one plane's
    /// space can draw it); they fade in once the deck has landed and out at once when it folds, so they never travel.</summary>
    static Element Rails(bool apart, float sw, float sh)
    {
        var front = L.Apart(-1, sw, sh).Space;
        var back = L.Apart(L.Parts - 1, sw, sh);
        var b = new PathBuilder();
        for (int i = 0; i < 4; i++)
        {
            var corner = new Point2(back.L + (i is 1 or 2 ? back.W : 0f), back.T + (i >= 2 ? back.H : 0f));
            Point2 near = front.Project(corner), far = back.Space.Project(corner);
            b.MoveTo(near.X, near.Y);
            b.LineTo(far.X, far.Y);
        }
        var rails = new BoxEl
        {
            Width = sw, Height = sh, ZStack = true, HitTestVisible = false,
            Children =
            [
                new PathEl
                {
                    Key = "mix:lesson:rails:path", Geometry = b.Finish(PathContentEpoch.Mint(), FillRule.NonZero), Width = sw, Height = sh, JustifySelf = FlexAlign.Start,
                    AlignSelf = FlexAlign.Start, StrokeColor = Tok.TextPrimary with { A = L.RailAlpha }, Stroke = new StrokeStyle(L.BandStroke), Morph = CardMotion,
                },
            ],
        };
        return Pose("mix:lesson:rails", rails, MixPose.Rest with { Opacity = apart ? 1f : 0f }, L.FadeMs, apart ? L.CardMs : 0f, apart ? L.RailInMs : L.RailOutMs);
    }

    /// <summary>A part's name in the gutter on its pane's left: the dot and the name right-aligned to the pane's projected left edge, centred
    /// on it, and (the peel's echo) a note on the line above it. A 2D label that follows the pane's projected point, shrunk and dimmed with
    /// its depth (Rules, LabelScale and Depth); it shows once its pane is nearly home and is gone early on the way back.</summary>
    static Element BandLabel(MixLessonBand b, int k, MixLessonProps p, MixLessonLook look, bool apart, float sw, float sh)
    {
        var c = PartAt(k, apart, p, sw, sh);
        var name = new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.End, Gap = L.BandGap, Width = L.LabelColumn, Height = L.LabelH, Shrink = 0f,
            HitTestVisible = false,
            Children =
            [
                new BoxEl { Width = L.BandDot, Height = L.BandDot, Shrink = 0f, Corners = Round(L.BandDot, look), Fill = Hue(b.Hue), BrushTransitionMs = L.BrushMs },
                look.Strong(b.Name) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f },
            ],
        };
        // The note (the peel's echo) on the line ABOVE the name: a deeper card starts further right, so that corner is clear, while the card
        // below reaches further left. Its slot is always there, so a note coming or going never moves the name.
        var note = new BoxEl
        {
            Key = "mix:lesson:band:" + b.Key + ":note", Direction = 0, AlignItems = FlexAlign.End, Justify = FlexJustify.End, Width = L.LabelColumn, Height = L.NoteH,
            Shrink = 0f, HitTestVisible = false,
            Children = b.Note.Length == 0 ? [] :
            [
                new BoxEl
                {
                    Key = "mix:lesson:band:" + b.Key + ":note:text", Shrink = 1f, MinWidth = 0f, HitTestVisible = false,
                    Enter = new EnterExit(Opacity: 0f, Active: true), Exit = new EnterExit(Opacity: 0f, Active: true),
                    Transition = MotionTokenDef.Eased(L.FadeMs, Easing.FluentDecelerate, ReducedMotionPolicy.SnapEnd),
                    Children = [look.Meta(b.Note) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f }],
                },
            ],
        };
        // The name's centre on the pane's left edge; it shrinks about that point (the column's right edge, the name's centre line).
        var column = new BoxEl
        {
            Direction = 1, Width = L.LabelColumn, HitTestVisible = false, TransformOriginX = 1f, TransformOriginY = (L.NoteH + L.LabelH / 2f) / (L.NoteH + L.LabelH),
            Children = [note, name],
        };
        float scale = L.LabelScale(k), fade = 1f - (1f - L.Depth(k)) * L.LabelDepthShare;
        return Track("mix:lesson:band:" + b.Key + ":label", new Point2(c.L, c.T + c.H / 2f), c.Space,
            Pose("mix:lesson:band:" + b.Key + ":label:pose", column, MixPose.Rest with { Opacity = apart ? fade : 0f, Sx = scale, Sy = scale }, L.FadeMs,
                apart ? L.LabelInDelayMs : 0f, apart ? L.LabelInMs : L.LabelOutMs),
            new Point2(-L.LabelColumn - L.LabelGap, -L.NoteH - L.LabelH / 2f));
    }

    static BoxEl Wrap(Element e) => new() { Direction = 1, Grow = 1f, Children = [e] };

    /// <summary><paramref name="body"/> pinned to the projected point <paramref name="at"/> of <paramref name="space"/> (its top left there,
    /// moved by <paramref name="offset"/> on screen), following it through each card move.</summary>
    static Element Track(string key, Point2 at, Space3D space, Element body, Point2 offset = default)
        => Embed.Comp(new TrackProps(key + ":at", body, at, space, offset), static () => new MixTrack()) with { Key = key };

    /// <summary>The take-apart, far to near: the rails, the parts (the deepest first, each name right after its pane), then the sum in front.
    /// The whole scene is apart or whole together: one camera.</summary>
    internal static Element[] Bands(MixLessonProps p, MixLessonLook look, bool apart, bool shown, float sw, float sh)
    {
        var kids = new List<Element>(p.Bands.Length * 2 + 6 + p.Mix.Ruler.Length);
        kids.Add(Rails(apart, sw, sh));
        for (int k = p.Bands.Length - 1; k >= 0; k--)
        {
            kids.Add(Band(p.Bands[k], k, p, look, apart, sw, sh));
            kids.Add(BandLabel(p.Bands[k], k, p, look, apart, sw, sh));
        }
        var f = SumAt(p, apart, sw, sh);
        kids.Add(Sum(p, look, f, shown));
        SumWords(kids, p, look, f, shown);
        return kids.ToArray();
    }

    /// <summary>The sum's frame: its plate and space, and inside it the waveform's left and width, its top, its band's bottom and the
    /// ruler's baseline, and its head's place. Folded (the camera at rest), these are exactly the mix plane's own (its box, its head, its
    /// margins, its ruler); apart, the deck's front plane, scaled (its words sit under it: the caption).</summary>
    readonly record struct SumFrame(float L, float T, float W, float H, Space3D Space, float K, bool Apart, float X0, float Ww, float Top, float Bottom,
        float Base, float HeadX, float HeadT, float Spare, float Sw, float Sh);

    static SumFrame SumAt(MixLessonProps p, bool apart, float sw, float sh)
    {
        float s = L.Fit(sw, sh).K;
        if (apart)
        {
            var (l, t, w, h, space) = L.Apart(-1, sw, sh);
            return new SumFrame(l, t, w, h, space, s, true, l + L.SumWaveX * s, MathF.Max(1f, w - 2f * L.SumWaveX * s), t + L.SumBandT * s,
                t + h - L.SumRulerH * s, t + h - L.RulerLabelB * s, l + L.MixHeadX * s, t + L.MixHeadT * s, L.SumSpare * s, sw, sh);
        }
        var m = L.MixBox(p.Stage, p.Phase);
        var (fl, ft, fw, fh) = L.Scale(m.Top, m.Left, m.W, m.H, sw, sh);
        float head = L.MixHeadT + L.MixHeadH + L.MixHeadB;
        return new SumFrame(fl, ft, fw, fh, L.Rest(sw, sh), s, false, fl + L.WaveMarginX, MathF.Max(1f, fw - 2f * L.WaveMarginX), ft + head,
            ft + fh - L.MixHeadBlock - L.RulerH + head, ft + fh - L.MixHeadBlock + head - L.RulerLabelB, fl + L.MixHeadX, ft + L.MixHeadT, L.WaveSpare, sw, sh);
    }

    /// <summary>The sum, the card in front: the mix's plate, its overlap wash, its waveform, its hard cut and its ruler, drawn through the
    /// camera. Folded it lies exactly under the mix's own plane (the same plate, wash, bars and ruler), so the plane can step aside for it and
    /// back without a seam; it shows only in the take-apart.</summary>
    static Element Sum(MixLessonProps p, MixLessonLook look, SumFrame f, bool shown)
    {
        var m = p.Mix;
        float bandH = MathF.Max(1f, f.Bottom - f.Top), half = MathF.Max(L.MinHalf, bandH / 2f - f.Spare), mid = f.Top + bandH / 2f, scale = 2f * half;
        var motion = CardMotion;
        PathEl Projected(string part, PathData geo) => new()
        {
            Key = "mix:lesson:sum:" + part, Geometry = geo, Width = f.Sw, Height = f.Sh, JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start,
            Morph = motion, Space = f.Space, SpaceMotion = motion,
        };
        var wv = m.Wave;
        float x0 = f.X0, ww = f.Ww;
        // The ruler's ticks: one contour per mark (the marks hold still through the take-apart, so the verb stream does).
        var ticks = new PathBuilder();
        for (int i = 0; i < m.Ruler.Length; i++)
        {
            float x = x0 + m.Ruler[i].At * ww;
            ticks.MoveTo(x, f.Base - L.RulerTick * (f.Apart ? f.K : 1f));
            ticks.LineTo(x, f.Base);
        }
        float cutX = x0 + m.CutAt * ww, corner = look.PlaneCorner * (f.Apart ? f.K : 1f);
        var cut = new PathBuilder();
        cut.MoveTo(cutX, f.Top);
        cut.LineTo(cutX, f.Bottom);
        var kids = new List<Element>(11)
        {
            Projected("plate", L.Plate(f.L, f.T, f.W, f.H, corner)) with { Fill = look.MixPlane, StrokeColor = look.PlaneStroke, Stroke = new StrokeStyle(L.BandStroke) },
            Projected("sheen", HLine(f.L + corner, f.L + f.W - corner, f.T)) with { StrokeColor = Tok.TextPrimary with { A = f.Apart ? L.CardSheenAlpha : 0f },
                Stroke = new StrokeStyle(L.BandStroke), BrushTransitionMs = L.CardMs },
            Projected("wash", L.Plate(x0 + m.WashFrom * ww, f.Top, MathF.Max(1f, (m.WashTo - m.WashFrom) * ww), bandH, 0f)) with
            {
                Fill = Tok.TextPrimary with { A = L.WashAlpha }, StrokeColor = Tok.TextPrimary with { A = L.WashEdgeAlpha }, Stroke = new StrokeStyle(L.WashEdge),
            },
            Projected("outer-a", BarsAt(wv.OuterA, x0, ww, mid, scale)) with { Fill = Mul(Hue(MixLessonRules.HueA), L.OuterAlpha) },
            Projected("core-a", BarsAt(wv.CoreA, x0, ww, mid, scale)) with { Fill = Hue(MixLessonRules.HueA) },
            Projected("outer-b", BarsAt(wv.OuterB, x0, ww, mid, scale)) with { Fill = Mul(Hue(MixLessonRules.HueB), L.OuterAlpha) },
            Projected("core-b", BarsAt(wv.CoreB, x0, ww, mid, scale)) with { Fill = Hue(MixLessonRules.HueB) },
            Projected("clash-b", BarsAt(wv.ClashB, x0, ww, mid, scale)) with { Fill = Hue(MixLessonRules.HueClash) },
            Projected("echo", BarsAt(wv.Echo, x0, ww, mid, scale)) with { Fill = Mul(Hue(MixLessonRules.HueEcho), L.EchoAlpha) },
        };
        if (m.Ruler.Length > 0)
            kids.Add(Projected("ruler", ticks.Finish(PathContentEpoch.Mint(), FillRule.NonZero)) with { StrokeColor = look.PlaneStroke, Stroke = new StrokeStyle(1f) });
        var card = new BoxEl { Width = f.Sw, Height = f.Sh, ZStack = true, HitTestVisible = false, Children = kids.ToArray() };
        // The hard cut, dashed: it fades in and out (the peel's one change), its own box so its fade is its own.
        var cutBox = new BoxEl
        {
            Width = f.Sw, Height = f.Sh, ZStack = true, HitTestVisible = false,
            Children =
            [
                Projected("cut", cut.Finish(PathContentEpoch.Mint(), FillRule.NonZero)) with
                {
                    StrokeColor = Tok.TextPrimary, Stroke = new StrokeStyle(L.CutWidth, LineCap.Butt, LineJoin.Miter, 4f, L.CutDash, L.CutDash),
                },
            ],
        };
        return new BoxEl
        {
            Width = f.Sw, Height = f.Sh, ZStack = true, HitTestVisible = false,
            Children =
            [
                // Leaving the take-apart (either way), the sum stays as it folds and goes only once the mix's own plane is back over it: the
                // turn back visibly puts the mix together.
                Pose("mix:lesson:sum", card, MixPose.Rest with { Opacity = shown ? 1f : 0f }, L.FadeMs, shown ? 0f : L.StepBackDelayMs + L.StepBackMs,
                    shown ? L.FadeMs : L.StepAsideMs),
                Pose("mix:lesson:sum:cut", cutBox, MixPose.Rest with { Opacity = shown && m.ShowCut ? 1f : 0f }, L.FadeMs, 0f),
            ],
        };
    }

    /// <summary>The sum's words, each pinned to a point of its plane: its name and the pair (folded, exactly where the mix's own plane writes
    /// them; apart, as the caption under the plate, since a flat line of words cannot lie along a turned plate's edge), the hard cut's name
    /// (folded, where the plane writes it; apart, standing on the plate's top edge over the cut, clear of the bars), the ruler's bars (folded,
    /// in the plane's ruler; apart, hanging under the plate's bottom edge, each at its tick: the edge climbs away to the right, so each
    /// number stays clear of it).</summary>
    static void SumWords(List<Element> into, MixLessonProps p, MixLessonLook look, SumFrame f, bool shown)
    {
        var m = p.Mix;
        float on = shown ? 1f : 0f;
        BoxEl Row(string key) => new()
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = L.MixHeadGap, Width = L.LabelRowW, Height = L.MixHeadH, HitTestVisible = false,
            Children =
            [
                look.Strong(m.Label) with { Key = key, MaxLines = 1, Shrink = 0f },
                new BoxEl { HitTestVisible = false, Children = [look.Meta(m.Sub) with { MaxLines = 1, Shrink = 0f }] },
            ],
        };
        // The head hands over to the mix's own plane: gone as the scene starts to turn, back as the sum lands.
        into.Add(Track("mix:lesson:sum:label", new Point2(f.HeadX, f.HeadT), f.Space, Pose("mix:lesson:sum:label:pose", Row("mix:lesson:sum:label:text"),
            MixPose.Rest with { Opacity = shown && !f.Apart ? 1f : 0f }, L.FadeMs, f.Apart ? 0f : L.HeadBackDelayMs, f.Apart ? L.StepAsideMs : L.StepBackMs)));
        into.Add(Track("mix:lesson:sum:caption", new Point2(f.L, f.T + f.H), f.Space, Pose("mix:lesson:sum:caption:pose", Row("mix:lesson:sum:caption:text"),
            MixPose.Rest with { Opacity = shown && f.Apart ? 1f : 0f }, L.FadeMs, f.Apart ? L.LabelInDelayMs : 0f, f.Apart ? L.LabelInMs : L.LabelOutMs),
            new Point2(0f, L.CaptionGap)));
        var cut = new BoxEl { Height = L.MixHeadH, HitTestVisible = false, Children = [look.Strong(m.CutLabel) with { MaxLines = 1 }] };
        float cutX = f.X0 + m.CutAt * f.Ww;
        into.Add(Track("mix:lesson:sum:cut:label", new Point2(cutX + L.CutLabelX, f.Apart ? f.T - L.MixHeadH - L.CutLabelY : f.Top + L.CutLabelY), f.Space,
            Pose("mix:lesson:sum:cut:label:pose", cut, MixPose.Rest with { Opacity = shown && m.ShowCut ? 1f : 0f }, L.FadeMs, 0f)));
        float tick = L.RulerTick * (f.Apart ? f.K : 1f);
        for (int i = 0; i < m.Ruler.Length; i++)
        {
            var r = m.Ruler[i];
            // Hanging off the plate they stand on the dialog's own ground, so they take the secondary ink the caption's pair reads in (the
            // ruler's quieter ink is made for the plate).
            var ink = look.Ruler(r.Label);
            var mark = new BoxEl
            {
                Height = L.RulerTick, AlignItems = FlexAlign.Center, Direction = 0, HitTestVisible = false,
                Children = [ink with { MaxLines = 1, Color = f.Apart ? Tok.TextSecondary : ink.Color, BrushTransitionMs = L.BrushMs }],
            };
            float x = f.X0 + r.At * f.Ww + L.RulerLabelX;
            into.Add(Track("mix:lesson:sum:ruler:" + N(i), new Point2(x, f.Apart ? f.T + f.H + L.RulerDrop : f.Base - tick / 2f - L.RulerTick / 2f), f.Space,
                Pose("mix:lesson:sum:ruler:" + N(i) + ":pose", mark, MixPose.Rest with { Opacity = on }, L.FadeMs, 0f)));
        }
    }

    // ── the mix's plane ──────────────────────────────────────────────────────────────────────────────────────────────

    static Element MixSlot(MixLessonProps p, MixLessonLook look, bool split, float sw, float sh)
    {
        var box = L.MixBox(p.Stage, p.Phase);
        var (l, t, w, h) = L.Scale(box.Top, box.Left, box.W, box.H, sw, sh);
        // Taken apart, the mix's plane steps aside for the sum lying exactly under it (the same plate and bars, drawn through the camera), and
        // steps back once the sum is home.
        return Place("mix:lesson:mix", l, t, w, h, 0f, Wrap(Pose("mix:lesson:mix:pose", MixPlane(p.Mix, look, w, h), MixPose.Rest with { Opacity = split ? 0f : 1f },
            L.FadeMs, split ? 0f : L.StepBackDelayMs, split ? L.StepAsideMs : L.StepBackMs)));
    }

    static BoxEl MixPlane(MixLessonMixPlane m, MixLessonLook look, float w, float h)
    {
        var chips = new Element[m.Chips.Length];
        for (int i = 0; i < chips.Length; i++)
        {
            var c = m.Chips[i];
            ColorF dot = c.Lit ? Hue(c.Hue) : look.Quiet;
            chips[i] = new BoxEl
            {
                Key = "mix:lesson:chip:" + N(i), Direction = 0, AlignItems = FlexAlign.Center, Gap = L.ChipGap, Shrink = 0f,
                Padding = new Edges4(L.ChipPadL, L.ChipPadY, L.ChipPadR, L.ChipPadY), Corners = CornerRadius4.All(look.Square ?? L.MixHeadH),
                BorderColor = c.Current ? Hue(c.Hue) : look.PlaneStroke, BorderWidth = 1f, BrushTransitionMs = L.BrushMs,
                Children =
                [
                    new BoxEl { Width = L.ChipDot, Height = L.ChipDot, Corners = Round(L.ChipDot, look), Fill = dot, BrushTransitionMs = L.BrushMs },
                    look.Small(c.Name) with { Color = c.Lit ? Tok.TextPrimary : Tok.TextSecondary, MaxLines = 1, BrushTransitionMs = L.BrushMs },
                ],
            };
        }
        var head = new BoxEl
        {
            Key = "mix:lesson:mix:head", Direction = 0, AlignItems = FlexAlign.Center, Gap = L.MixHeadGap, Height = L.MixHeadH, Shrink = 0f, MinWidth = 0f,
            Margin = new Edges4(L.MixHeadX, L.MixHeadT, L.MixHeadX, L.MixHeadB),
            Children =
            [
                look.Strong(m.Label) with { Key = "mix:lesson:mix:label", MaxLines = 1, Shrink = 0f },
                look.Meta(m.Sub) with { MaxLines = 1, Shrink = 1f, MinWidth = 0f, Trim = TextTrim.CharacterEllipsis },
                new BoxEl { Grow = 1f, MinWidth = 0f },
                new BoxEl { Direction = 0, Gap = L.ChipGap, Shrink = 0f, Children = chips },
            ],
        };
        float aw = MathF.Max(1f, w - 2f * L.WaveMarginX), ah = MathF.Max(1f, h - L.MixHeadBlock);
        float bandH = MathF.Max(1f, ah - L.RulerH);
        float half = MathF.Max(L.MinHalf, bandH / 2f - L.WaveSpare);
        var kids = new List<Element>(8)
        {
            // The overlap's wash (it glides when the overlap changes).
            new BoxEl
            {
                Key = "mix:lesson:wash", JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(m.WashFrom * aw, 0f, 0f, 0f),
                Width = MathF.Max(1f, (m.WashTo - m.WashFrom) * aw), Height = bandH, Fill = Tok.TextPrimary with { A = L.WashAlpha },
                BorderColor = Tok.TextPrimary with { A = L.WashEdgeAlpha }, BorderWidth = L.WashEdge, HitTestVisible = false, Layout = Glide,
            },
            WaveLayer(m, look, aw, bandH, half),
        };
        if (m.ShowCut)
            kids.Add(new BoxEl
            {
                Key = "mix:lesson:cut", JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(m.CutAt * aw, 0f, 0f, 0f), Width = aw * (1f - m.CutAt),
                Height = bandH, ZStack = true, HitTestVisible = false, Enter = new EnterExit(Opacity: 0f, Active: true), Exit = new EnterExit(Opacity: 0f, Active: true),
                Transition = MotionTokenDef.Eased(L.WaveMs, Easing.FluentDecelerate, ReducedMotionPolicy.SnapEnd),
                Children =
                [
                    new PathEl { Geometry = VLine(bandH), Width = L.CutWidth * 2f, Height = bandH, JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start,
                        StrokeColor = Tok.TextPrimary, Stroke = new StrokeStyle(L.CutWidth, LineCap.Butt, LineJoin.Miter, 4f, L.CutDash, L.CutDash) },
                    look.Strong(m.CutLabel) with { JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(L.CutLabelX, L.CutLabelY, 0f, 0f), MaxLines = 1 },
                ],
            });
        // The playhead: bound, so it moves without a re-render.
        var ph = m.Playhead;
        float from = m.ViewFromMs, span = MathF.Max(1f, m.ViewToMs - m.ViewFromMs);
        kids.Add(new BoxEl
        {
            Key = "mix:lesson:playhead", JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Width = L.PlayheadW, Height = bandH, Fill = look.Accent,
            HitTestVisible = false, Transform = Prop.Of(() => Affine2D.Translation(float.IsNaN(ph.Value) ? -10f : (ph.Value - from) / span * aw, 0f)),
            Opacity = Prop.Of(() => float.IsNaN(ph.Value) ? 0f : 1f),
        });
        // The ruler.
        var marks = new Element[m.Ruler.Length];
        for (int i = 0; i < marks.Length; i++)
        {
            var r = m.Ruler[i];
            marks[i] = new BoxEl
            {
                JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.End, Margin = new Edges4(r.At * aw, 0f, 0f, L.RulerLabelB), Height = L.RulerTick, Direction = 0,
                AlignItems = FlexAlign.Center, Gap = L.RulerLabelX,
                Children = [new BoxEl { Width = 1f, Shrink = 0f, AlignSelf = FlexAlign.Stretch, Fill = look.PlaneStroke }, look.Ruler(r.Label) with { MaxLines = 1 }],
            };
        }
        kids.Add(new BoxEl { Key = "mix:lesson:ruler", JustifySelf = FlexAlign.Stretch, AlignSelf = FlexAlign.End, Height = L.RulerH, ZStack = true, Children = marks });
        var area = new BoxEl { Key = "mix:lesson:wave", Width = aw, Height = ah, Shrink = 0f, ZStack = true, Margin = new Edges4(L.WaveMarginX, 0f, L.WaveMarginX, 0f), Children = kids.ToArray() };
        return new BoxEl
        {
            Key = "mix:lesson:mix:plate", Direction = 1, Width = MathF.Max(1f, w), Height = MathF.Max(1f, h), ClipToBounds = true, Corners = CornerRadius4.All(look.PlaneCorner),
            Fill = look.MixPlane, BorderColor = m.Done ? Mul(look.Success, 0.55f) : look.PlaneStroke, BorderWidth = 1f, BrushTransitionMs = L.BrushMs, Shadow = Elevation.Card,
            Children = [head, area],
        };
    }

    /// <summary>The waveform: six paths (each song's whole sound and its lows, Sunrise's clash, the echo), each a fixed verb stream (a bar
    /// per column) that morphs to every new picture.</summary>
    static Element WaveLayer(MixLessonMixPlane m, MixLessonLook look, float aw, float bandH, float half)
    {
        var wv = m.Wave;
        float mid = bandH / 2f, scale = 2f * half;
        return new BoxEl
        {
            Key = "mix:lesson:wave:bars", JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Width = aw, Height = bandH, ZStack = true, HitTestVisible = false,
            Children =
            [
                Bars("outer-a", wv.OuterA, aw, bandH, mid, scale, Mul(Hue(MixLessonRules.HueA), L.OuterAlpha)),
                Bars("core-a", wv.CoreA, aw, bandH, mid, scale, Hue(MixLessonRules.HueA)),
                Bars("outer-b", wv.OuterB, aw, bandH, mid, scale, Mul(Hue(MixLessonRules.HueB), L.OuterAlpha)),
                Bars("core-b", wv.CoreB, aw, bandH, mid, scale, Hue(MixLessonRules.HueB)),
                Bars("clash-b", wv.ClashB, aw, bandH, mid, scale, Hue(MixLessonRules.HueClash)),
                Bars("echo", wv.Echo, aw, bandH, mid, scale, Mul(Hue(MixLessonRules.HueEcho), L.EchoAlpha)),
            ],
        };
    }

    /// <summary>One part of the waveform: a bar per column, centred, its height the level × <paramref name="scale"/> (a fixed verb stream).</summary>
    static PathEl Bars(string key, float[] levels, float aw, float bandH, float mid, float scale, ColorF fill)
    {
        var b = new PathBuilder();
        int n = levels.Length;
        float cw = aw / Math.Max(1, n);
        for (int i = 0; i < n; i++)
        {
            float hh = MathF.Round(levels[i] * scale) / 2f;
            // A silent column keeps its four points (the verb stream never changes) folded onto one: nothing to draw, nothing to anti-alias.
            float bw = hh > 0f ? L.BarWidth : 0f, x = (i + 0.5f) * cw - bw / 2f;
            b.MoveTo(x, mid - hh);
            b.LineTo(x + bw, mid - hh);
            b.LineTo(x + bw, mid + hh);
            b.LineTo(x, mid + hh);
            b.Close();
        }
        return new PathEl { Key = "mix:lesson:wave:" + key, Geometry = b.Finish(PathContentEpoch.Mint(), FillRule.NonZero), Width = aw, Height = bandH, Fill = fill, Morph = MorphMotion };
    }

    /// <summary>One part of the waveform in the stage (the sum): a bar per column across <paramref name="w"/> from <paramref name="x0"/>,
    /// centred on <paramref name="mid"/>, its height the level × <paramref name="scale"/> (the same verb stream as the mix's own bars).</summary>
    static PathData BarsAt(float[] levels, float x0, float w, float mid, float scale)
    {
        var b = new PathBuilder();
        int n = levels.Length;
        float cw = w / Math.Max(1, n), bar = MathF.Min(L.BarWidth, cw * L.BarShare);
        for (int i = 0; i < n; i++)
        {
            float hh = levels[i] * scale / 2f, bw = hh > 0f ? bar : 0f, x = x0 + (i + 0.5f) * cw - bw / 2f;
            b.MoveTo(x, mid - hh);
            b.LineTo(x + bw, mid - hh);
            b.LineTo(x + bw, mid + hh);
            b.LineTo(x, mid + hh);
            b.Close();
        }
        return b.Finish(PathContentEpoch.Mint(), FillRule.NonZero);
    }

    /// <summary>A band's level as a mirrored envelope in the box at (l, t, w, h) (the concept's: half the area at most), grown by
    /// <paramref name="grow"/> where it sounds (a rim or a glow drawn as a fill): the growth eases in with the level, so silence stays a
    /// zero-width contour that draws nothing. The verb stream depends only on the level count, so every envelope morphs into the next.</summary>
    static PathData Envelope(float[] levels, float l, float t, float w, float h, float grow)
    {
        var b = new PathBuilder();
        int n = levels.Length;
        float mid = t + h / 2f;
        for (int i = 0; i < n; i++)
        {
            float x = l + (n > 1 ? i / (float)(n - 1) * w : 0f), d = Half(levels[i], h, grow);
            if (i == 0) b.MoveTo(x, mid - d); else b.LineTo(x, mid - d);
        }
        for (int i = n - 1; i >= 0; i--)
        {
            float x = l + (n > 1 ? i / (float)(n - 1) * w : 0f), d = Half(levels[i], h, grow);
            b.LineTo(x, mid + d);
        }
        b.Close();
        return b.Finish(PathContentEpoch.Mint(), FillRule.NonZero);
    }

    static float Half(float level, float h, float grow)
    {
        float d = MathF.Min(L.BandHalf, level * L.BandGain * L.BandHalf) * h;
        return grow > 0f ? d + grow * MathF.Min(1f, d / grow) : d;
    }

    static PathData HLine(float x0, float x1, float y)
    {
        var b = new PathBuilder();
        b.MoveTo(x0, y);
        b.LineTo(x1, y);
        return b.Finish(PathContentEpoch.Mint(), FillRule.NonZero);
    }

    static PathData VLine(float h)
    {
        var b = new PathBuilder();
        b.MoveTo(L.CutWidth / 2f, 0f);
        b.LineTo(L.CutWidth / 2f, h);
        return b.Finish(PathContentEpoch.Mint(), FillRule.NonZero);
    }

    // ── a layer's plane ──────────────────────────────────────────────────────────────────────────────────────────────

    static Element PlaneSlot(MixLessonPlane pl, int j, MixLessonLook look, MixLessonProps p, bool split, float sw, float sh)
    {
        var box = L.PlaneBox(pl.Role, j, pl.DeckIndex, split);
        var (l, t, w, h) = L.Scale(box.Top, box.Left, box.W, box.H, sw, sh);
        var pose = new MixPose(0f, 0f, 0f, box.Scale, box.Scale, box.Opacity);
        return Place(pl.Key, l, t, w, h, box.DelayMs, Wrap(Pose(pl.Key + ":pose", Plane(pl, p, look, w, h), pose, L.TurnMs, box.DelayMs)));
    }

    static BoxEl Plane(MixLessonPlane pl, MixLessonProps p, MixLessonLook look, float w, float h)
    {
        bool focus = pl.Role == MixLessonPlaneRole.Focus;
        ColorF hue = Hue(pl.Hue);
        var badge = new BoxEl
        {
            Width = L.Badge, Height = L.Badge, Shrink = 0f, Corners = Round(L.Badge, look), AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Fill = pl.On ? hue : ColorF.Transparent, BorderColor = hue, BorderWidth = 1f, BrushTransitionMs = L.BrushMs,
            Children = [look.Small(N(pl.Number)) with { Color = pl.On ? Tok.TextOnAccentPrimary : Tok.TextSecondary, MaxLines = 1, BrushTransitionMs = L.BrushMs }],
        };
        var head = new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = L.PlaneGap, Height = L.PlaneHeadH, Shrink = 0f, MinWidth = 0f,
            Margin = new Edges4(L.PlaneHeadL, L.PlaneHeadT, L.PlaneHeadR, L.PlaneHeadB),
            Children =
            [
                badge,
                look.PlaneName(pl.Name) with { MaxLines = 1, Shrink = 0f },
                look.Meta(pl.Tag) with { MaxLines = 1, Shrink = 1f, MinWidth = 0f, Trim = TextTrim.CharacterEllipsis },
                new BoxEl { Grow = 1f, MinWidth = 0f },
                look.Readout(pl.Readout) with { Key = pl.Key + ":readout", MaxLines = 1, Shrink = 0f },
            ],
        };
        var kids = new List<Element>(2) { head };
        if (focus && pl.Art is { } art)
        {
            float aw = MathF.Max(1f, w - 2f * L.LaneMarginX), ah = MathF.Max(1f, h - L.PlaneHeadT - L.PlaneHeadH - L.PlaneHeadB - L.LaneMarginT - L.LaneMarginB);
            kids.Add(Lane(pl, art, p, look, aw, ah));
        }
        return new BoxEl
        {
            Key = pl.Key + ":plate", Direction = 1, Width = MathF.Max(1f, w), Height = MathF.Max(1f, h), ClipToBounds = true, Corners = CornerRadius4.All(look.PlaneCorner),
            Fill = focus ? look.PlaneFocus : look.Plane, BorderColor = focus ? Mul(hue, 0.6f) : look.PlaneStroke, BorderWidth = 1f, BrushTransitionMs = L.BrushMs,
            Shadow = focus ? Elevation.Card : null, Children = kids.ToArray(),
        };
    }

    /// <summary>The focused lane: its art, its target (the beacon, the tip), its handle; the lane itself is the drag surface.</summary>
    static Element Lane(MixLessonPlane pl, MixLessonArt art, MixLessonProps p, MixLessonLook look, float aw, float ah)
    {
        var kids = new List<Element>(16);
        foreach (var bl in art.Blocks)
            kids.Add(new BoxEl
            {
                JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(bl.L / 100f * aw, bl.T / 100f * ah, 0f, 0f),
                Width = MathF.Max(1f, bl.W / 100f * aw), Height = MathF.Max(1f, bl.H / 100f * ah), Fill = Mul(Ink(bl.Hue, look), bl.Opacity),
                Corners = CornerRadius4.All(look.Square ?? L.RingStroke), HitTestVisible = false,
            });
        ColorF hint = CommonMixLessonRules.Hint(p.TargetHue);
        // Each curve keeps its place in the list and its point count whatever the value, so a new value glides (the engine's morph); while
        // the handle is held the curves follow the pointer at once.
        MotionTokenDef? morph = pl.Held ? null : MorphMotion;
        for (int i = 0; i < art.Paths.Length; i++)
        {
            var path = art.Paths[i];
            ColorF ink = path.Ghost ? hint : Ink(path.Hue, look);
            var geo = Polyline(path.Points, aw, ah, path.Area);
            string key = pl.Key + ":path:" + N(i);
            kids.Add(path.Area
                ? new PathEl { Key = key, Geometry = geo, Width = aw, Height = ah, Fill = Mul(ink, path.Opacity), Morph = morph }
                : new PathEl { Key = key, Geometry = geo, Width = aw, Height = ah, StrokeColor = Mul(ink, path.Opacity), Morph = morph,
                    Stroke = new StrokeStyle(path.Width, path.Dash > 0f ? LineCap.Butt : LineCap.Round, LineJoin.Round, 4f, path.Dash, path.Dash) });
        }
        for (int i = 0; i < art.Rings.Length; i++)
        {
            var r = art.Rings[i];
            kids.Add(new BoxEl
            {
                Key = pl.Key + ":ring:" + N(i), JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start,
                Margin = new Edges4(r.L / 100f * aw - r.Size / 2f, ah / 2f - r.Size / 2f, 0f, 0f), Width = r.Size, Height = r.Size,
                Corners = Round(r.Size, look), BorderColor = Hue(MixLessonRules.HueEcho), BorderWidth = L.RingStroke, Opacity = r.Opacity, HitTestVisible = false,
                Layout = new LayoutTransition(TransitionChannels.Position, TransitionDynamics.Tween(L.HandleMs, Easing.FluentDecelerate)),
            });
        }
        // The target: the beacon (pulsing while open, the success disc once reached) and the tip beside it.
        float tx = art.Tx / 100f * aw, ty = art.Ty / 100f * ah;
        kids.Add(new BoxEl
        {
            Key = pl.Key + ":target", JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(tx - L.Target / 2f, ty - L.Target / 2f, 0f, 0f),
            Width = L.Target, Height = L.Target, HitTestVisible = false,
            Children = [Beacon.Create(new Beacon.Style { Color = hint, Done = look.Success, OnDone = Tok.TextOnAccentPrimary, Size = L.Target, Corner = look.Square }, pl.Hit)],
        });
        float tipX = tx + (art.Vertical ? L.TipValueDx : L.TipTimeDx), tipY = ty + (art.Vertical ? L.TipValueDy : L.TipTimeDy);
        // The tip: a row across the lane whose lead spacer places the pill (a layer of a stack fills it unless it hugs: the row hugs nothing).
        kids.Add(new BoxEl
        {
            Key = pl.Key + ":tiprow", JustifySelf = FlexAlign.Stretch, AlignSelf = FlexAlign.Start, Margin = new Edges4(0f, tipY, 0f, 0f), Height = L.TipH,
            Direction = 0, HitTestVisible = false,
            Children =
            [
                new BoxEl { Width = MathF.Max(0f, MathF.Min(tipX, aw - L.TipW)), Shrink = 0f, Layout = new LayoutTransition(TransitionChannels.Size, TransitionDynamics.Tween(L.HandleMs, Easing.FluentDecelerate), Size: SizeMode.Reflow) },
                new BoxEl
                {
                    Key = pl.Key + ":tip", Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f, Padding = new Edges4(L.TipPadX, 0f, L.TipPadX, 0f),
                    Corners = CornerRadius4.All(look.Square ?? L.TipH / 4f), Fill = look.TipPlate, BorderColor = look.PlaneStroke, BorderWidth = 1f, Shadow = Elevation.Flyout,
                    Children = [look.Small(pl.TipText) with { Key = pl.Key + ":tip:text", Color = pl.Hit ? look.Success : Tok.TextPrimary, MaxLines = 1, BrushTransitionMs = L.BrushMs }],
                },
            ],
        });
        // The handle: a slider thumb in the layer's hue; it follows the pointer at once while held and glides otherwise.
        float hx = art.Hx / 100f * aw, hy = art.Hy / 100f * ah;
        var thumb = Embed.Comp(new ThumbProps(Hue(pl.Hue), look.HandlePlate, look.Square, pl.Nudge, art.Vertical, pl.Held), static () => new MixThumb());
        var drag = pl.Drag;
        var release = pl.Release;
        var step = pl.Step;
        kids.Add(new BoxEl
        {
            Key = pl.Key + ":handle", JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(hx - L.HandleHit / 2f, hy - L.HandleHit / 2f, 0f, 0f),
            Width = L.HandleHit, Height = L.HandleHit, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Role = AutomationRole.Slider, Focusable = true,
            AutomationName = pl.Name + ", " + pl.Readout,
            // The pointer passes through to the lane under it (its coordinates hold still while the handle follows the value).
            HitTestVisible = false,
            Layout = pl.Held ? null : new LayoutTransition(TransitionChannels.Position, TransitionDynamics.Tween(L.HandleMs, Easing.FluentDecelerate)),
            OnKeyDown = step is null ? null : e => Key(art, step, e),
            Children = [thumb],
        });
        // The lane: the drag surface under everything (a press anywhere picks the value under it).
        return new BoxEl
        {
            Key = pl.Key + ":lane", Width = aw, Height = ah, Shrink = 0f, ZStack = true, Margin = new Edges4(L.LaneMarginX, L.LaneMarginT, L.LaneMarginX, L.LaneMarginB),
            Corners = CornerRadius4.All(look.Square ?? L.LaneCorner), Fill = Tok.TextPrimary with { A = L.LaneAlpha },
            HoverFill = Tok.TextPrimary with { A = L.LaneAlpha }, PressedFill = Tok.TextPrimary with { A = L.LaneAlpha },
            Cursor = art.Vertical ? CursorId.SizeNS : CursorId.SizeWE,
            OnPointerDown = drag is null ? null : pt => drag(pt.X / aw, pt.Y / ah),
            OnDrag = drag is null ? null : pt => drag(pt.X / aw, pt.Y / ah),
            OnPointerReleased = release is null ? null : _ => release(),
            OnDragCanceled = release,
            Children = kids.ToArray(),
        };
    }

    static void Key(MixLessonArt art, Action<int> step, KeyEventArgs e)
    {
        // Arrows move the handle the way they point: right / down raise the value unless the lane runs the other way.
        int dir = art.Vertical
            ? e.KeyCode switch { 0x28 => 1, 0x26 => -1, _ => 0 }
            : e.KeyCode switch { 0x27 => 1, 0x25 => -1, _ => 0 };
        if (dir == 0) return;
        e.Handled = true;
        step(art.Inverted ? -dir : dir);
    }

    /// <summary>A lane polyline (the concept's 1000 × 100 box) in the lane's DIP; an area closes it down to the lane's floor.</summary>
    static PathData Polyline(float[] pts, float aw, float ah, bool area)
    {
        var b = new PathBuilder();
        int n = pts.Length / 2;
        for (int i = 0; i < n; i++)
        {
            float x = pts[2 * i] / 1000f * aw, y = pts[2 * i + 1] / 100f * ah;
            if (i == 0) b.MoveTo(x, y); else b.LineTo(x, y);
        }
        if (area && n > 0)
        {
            b.LineTo(pts[2 * (n - 1)] / 1000f * aw, ah);
            b.LineTo(pts[0] / 1000f * aw, ah);
            b.Close();
        }
        return b.Finish(PathContentEpoch.Mint(), FillRule.NonZero);
    }
}

internal sealed record BandsProps(MixLessonProps P, MixLessonLook Look, bool Split, bool Shown, float Sw, float Sh);

/// <summary>The take-apart's scene. It turns apart on one clock (the camera turning while the parts slide back) and back together the same
/// way. The first frame lies whole (a dialog opened straight into the take-apart turns it apart).</summary>
internal sealed class MixBands : Component
{
    public override Element Render()
    {
        var p = UseProps<BandsProps>();
        var ready = UseSignal(false);
        UseEffect(() => { ready.Value = true; }, DepKey.Empty);
        return new BoxEl
        {
            Width = p.Sw, Height = p.Sh, ZStack = true, HitTestVisible = false,
            Children = CommonMixLesson.Bands(p.P, p.Look, p.Split && ready.Value, p.Shown, p.Sw, p.Sh),
        };
    }
}

internal sealed record TrackProps(string Key, Element Body, Point2 At, Space3D Space, Point2 Offset);

/// <summary>A 2D label pinned to a projected point of a card. When the card moves (its point and its space on the card's clock) the label
/// follows the card's own path, sampled into a track: one move, no drift off its card. Interrupted mid-move, it sets off from where it is.
/// </summary>
internal sealed class MixTrack : Component
{
    public override Element Render()
    {
        var p = UseProps<TrackProps>();
        var was = UseRef<(Point2 At, Space3D Space)?>(null);
        var at = p.Space.Project(p.At);
        UseLayoutEffect(() =>
        {
            var prev = was.Value;
            was.Value = (p.At, p.Space);
            var anim = Context.Anim;
            var scene = Context.Scene;
            var host = Context.HostNode;
            if (prev is not { } from || anim is null || scene is null || host.IsNull || !scene.IsLive(host)) return;
            if (Motion.ReducedMotion) { anim.CancelToRest(host, AnimChannel.TranslateX); anim.CancelToRest(host, AnimChannel.TranslateY); return; }
            var start = from.Space.Project(from.At);
            // Where the label stands now (a running track), against where the card's path starts: that gap closes over the move.
            float gx = anim.TryGetTrackValue(host, AnimChannel.TranslateX, out float lx) ? lx - (start.X - at.X) : 0f;
            float gy = anim.TryGetTrackValue(host, AnimChannel.TranslateY, out float ly) ? ly - (start.Y - at.Y) : 0f;
            int n = (int)CommonMixLessonRules.TrackSamples;
            var kx = new Keyframe[n + 1];
            var ky = new Keyframe[n + 1];
            for (int i = 0; i <= n; i++)
            {
                float tau = i / (float)n, u = Easings.Ease(CommonMixLessonRules.TurnEase, tau);
                var g = new Point2(from.At.X + (p.At.X - from.At.X) * u, from.At.Y + (p.At.Y - from.At.Y) * u);
                var q = Space3D.Lerp(from.Space, p.Space, u).Project(g);
                kx[i] = new Keyframe(tau, q.X - at.X + gx * (1f - u), Easing.Linear);
                ky[i] = new Keyframe(tau, q.Y - at.Y + gy * (1f - u), Easing.Linear);
            }
            anim.Keyframes(host, AnimChannel.TranslateX, kx, CommonMixLessonRules.CardMs);
            anim.Keyframes(host, AnimChannel.TranslateY, ky, CommonMixLessonRules.CardMs);
        }, DepKey.From(HashCode.Combine(p.At, p.Space)));
        return new BoxEl
        {
            Key = p.Key, JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(at.X + p.Offset.X, at.Y + p.Offset.Y, 0f, 0f),
            HitTestVisible = false, Children = [p.Body],
        };
    }
}

internal sealed record PoseProps(BoxEl Body, MixPose Pose, float Ms, float DelayMs, float FadeMs);

/// <summary>A box under a pose (translate, rotate, scale, opacity about its centre) that eases to each new pose; its first render lands at
/// rest. The end values are authored as the box's own, so a re-render keeps them.</summary>
internal sealed class MixPoseBox : Component
{
    public override Element Render()
    {
        var p = UseProps<PoseProps>();
        var was = UseRef<MixPose?>(null);
        var pose = p.Pose;
        UseLayoutEffect(() =>
        {
            var anim = Context.Anim;
            var scene = Context.Scene;
            var host = Context.HostNode;
            if (anim is null || scene is null || host.IsNull || !scene.IsLive(host)) return;
            var from = was.Value ?? pose;
            bool first = was.Value is null;
            was.Value = pose;
            var motion = MotionTokenDef.Eased(first ? 1f : p.Ms, Easing.FluentDecelerate, ReducedMotionPolicy.SnapEnd);
            float delay = first ? 0f : p.DelayMs;
            anim.SeedValue(host, AnimChannel.TranslateX, pose.Tx, motion, from: from.Tx, delayMs: delay);
            anim.SeedValue(host, AnimChannel.TranslateY, pose.Ty, motion, from: from.Ty, delayMs: delay);
            anim.SeedValue(host, AnimChannel.Rotation, pose.Rot, motion, from: from.Rot, delayMs: delay);
            anim.SeedValue(host, AnimChannel.ScaleX, pose.Sx, motion, from: from.Sx, delayMs: delay);
            anim.SeedValue(host, AnimChannel.ScaleY, pose.Sy, motion, from: from.Sy, delayMs: delay);
            anim.SeedValue(host, AnimChannel.Opacity, pose.Opacity, MotionTokenDef.Eased(first ? 1f : p.FadeMs, Easing.FluentDecelerate,
                ReducedMotionPolicy.SnapEnd), from: from.Opacity, delayMs: delay);
        }, DepKey.From(HashCode.Combine(pose.Tx, pose.Ty, pose.Rot, pose.Sx), HashCode.Combine(pose.Sy, pose.Opacity)));
        return p.Body with { Opacity = pose.Opacity, HitTestVisible = pose.Opacity > 0.01f };
    }
}

internal sealed record ThumbProps(ColorF Ink, ColorF Plate, float? Square, bool Nudge, bool Vertical, bool Held);

/// <summary>A layer's thumb: a plate with its hue inside; while untouched it nudges along its axis every few seconds ("drag me").</summary>
internal sealed class MixThumb : Component
{
    public override Element Render()
    {
        var p = UseProps<ThumbProps>();
        bool nudge = p.Nudge;
        var channel = p.Vertical ? AnimChannel.TranslateY : AnimChannel.TranslateX;
        float sign = p.Vertical ? 1f : -1f;
        UseLayoutEffect(() =>
        {
            var anim = Context.Anim;
            var scene = Context.Scene;
            var host = Context.HostNode;
            if (anim is null || scene is null || host.IsNull || !scene.IsLive(host)) return;
            if (!nudge || Motion.ReducedMotion) { anim.CancelToRest(host, AnimChannel.TranslateX); anim.CancelToRest(host, AnimChannel.TranslateY); return; }
            anim.Keyframes(host, channel,
            [
                new(0f, 0f, Easing.Linear), new(0.7f, 0f, Easing.Linear), new(0.78f, CommonMixLessonRules.NudgeA * sign, Easing.FluentDecelerate),
                new(0.86f, -CommonMixLessonRules.NudgeB * sign, Easing.FluentDecelerate), new(1f, 0f, Easing.FluentDecelerate),
            ], CommonMixLessonRules.NudgeMs, loop: true);
        }, DepKey.From(nudge ? 1 : 0, p.Vertical ? 1 : 0));
        float size = CommonMixLessonRules.Handle, dot = CommonMixLessonRules.HandleDot;
        float scale = p.Held ? CommonMixLessonRules.HeldScale : 1f;
        // The nudge moves this box; the plate inside it grows while held (one transform owner per node).
        return new BoxEl
        {
            Width = size, Height = size, HitTestVisible = false,
            Children =
            [
                new BoxEl
                {
                    Width = size, Height = size, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, HitTestVisible = false, ScaleX = scale, ScaleY = scale,
                    Corners = CornerRadius4.All(p.Square ?? size / 2f), Fill = p.Plate, BorderColor = Tok.StrokeControlDefault, BorderWidth = 1f, Shadow = Elevation.Flyout,
                    Children = [new BoxEl { Width = dot, Height = dot, Corners = CornerRadius4.All(p.Square ?? dot / 2f), Fill = p.Ink }],
                },
            ],
        };
    }
}
