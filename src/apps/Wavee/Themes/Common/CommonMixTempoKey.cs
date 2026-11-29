// ── Themes/Common/CommonMixTempoKey.cs — the tempo and key sheet, in each theme's voice (#48 Mix, owner 2026-11-28) ─────────────────
//
//   ┌ Tempo and key                         [Tempo (BPM) | Key]  ✕ ┐   a card in the core's modal popup, over the lesson or the editor
//   │ A beat is a pulse        (●) Night Drive  (●) Sunrise         │   Tempo: the pulses (each at its song's tempo: keyframes, nothing
//   │ BPM counts the beats     ▏ ▏ ▏ ▏ ▏ ▏ ▏ ▏ over four seconds     │   per frame), four seconds of beats and the drift, the typical
//   │ Typical tempos           ▬ Hip-hop ▬ Pop ▬ House ▬ Techno …    │   ranges, half and double time, what it means for a mix
//   │ …                                                             │   Key: an octave with both keys' notes, the steps and major /
//   └───────────────────────────────────────────────────────────────┘   minor, the Camelot rules, what it means for a mix
//
// The body scrolls inside the card; the head stays.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using L = Wavee.Themes.Common.CommonMixLessonRules;
using S = Wavee.Themes.Common.CommonMixTempoKeyRules;

namespace Wavee.Themes.Common;

public static class CommonMixTempoKey
{
    static ColorF Hue(uint argb) => R.Ink.DataDot(argb);
    static CornerRadius4 Round(float d, MixLessonLook look) => CornerRadius4.All(look.Square ?? d / 2f);
    static string N(int i) => i.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The sheet in <paramref name="look"/>.</summary>
    public static Element Sheet(MixTempoKeyProps p, MixLessonLook look, in ViewContext ctx)
    {
        var vp = ctx.Hooks.UseContext(Viewport.Size);
        float w = MathF.Max(1f, MathF.Min(S.Width, vp.Width - 2f * L.Inset)), h = MathF.Max(1f, MathF.Min(S.Height, vp.Height - 2f * L.Inset));
        float chart = MathF.Max(1f, MathF.Min(S.Chart, w - 2f * S.PadX - S.ScrollGutter));
        var head = new BoxEl
        {
            Key = "mix:sheet:head", Direction = 0, AlignItems = FlexAlign.Center, Gap = S.HeadGap, Shrink = 0f, MinWidth = 0f,
            Padding = new Edges4(S.PadX, S.HeadPadT, S.HeadPadR, S.HeadPadB),
            Children =
            [
                look.CopyTitle(p.Title) with { Key = "mix:sheet:title", MaxLines = 1, Shrink = 1f, MinWidth = 0f, Trim = TextTrim.CharacterEllipsis },
                new BoxEl { Grow = 1f, MinWidth = 0f },
                look.Tabs("mix:sheet:tabs", p.TempoTab, p.KeyTab, p.Tab, p.SelectTab),
                look.Glyph("mix:sheet:close", Icons.ChromeClose, p.Close, p.CloseLabel),
            ],
        };
        var body = p.Tab == 0 ? Tempo(p, look, chart) : Key(p, look, chart);
        return new BoxEl
        {
            Key = "mix:sheet", Direction = 1, Width = w, Height = h, Shrink = 0f, ClipToBounds = true, Corners = CornerRadius4.All(look.Corner), Fill = look.Card,
            BorderColor = look.CardStroke ?? ColorF.Transparent, BorderWidth = look.CardStroke is null ? 0f : 1f, Shadow = Elevation.Dialog, BlocksBackgroundScroll = true,
            Children =
            [
                head,
                new BoxEl { Height = 1f, Shrink = 0f, Fill = look.Rule },
                Ui.ScrollView(new BoxEl
                {
                    Key = "mix:sheet:body:" + N(p.Tab), Direction = 1, MinWidth = 0f, Padding = new Edges4(S.PadX, 0f, S.PadX, S.PadB),
                    Enter = new EnterExit(Opacity: 0f, Active: true), Transition = MotionTokenDef.Eased(L.WaveMs, Easing.FluentDecelerate, ReducedMotionPolicy.SnapEnd),
                    Children = body,
                }) with { Key = "mix:sheet:scroll", Grow = 1f, MinHeight = 0f },
            ],
        };
    }

    static BoxEl Section(string key, MixSheetSection s, MixLessonLook look, bool last, params Element[] extra)
    {
        var kids = new List<Element>(2 + extra.Length)
        {
            look.Strong(s.Title) with { Wrap = TextWrap.Wrap, MinWidth = 0f },
            look.Body(s.Body) with { Key = key + ":body", Color = Tok.TextSecondary, Wrap = TextWrap.Wrap, MaxWidth = S.Measure, MinWidth = 0f },
        };
        kids.AddRange(extra);
        return new BoxEl
        {
            Key = key, Direction = 1, Gap = S.SectionGap, MinWidth = 0f, Padding = new Edges4(0f, S.SectionPadY, 0f, S.SectionPadY),
            BorderColor = last ? ColorF.Transparent : look.Rule, BorderWidth = 0f, Children = kids.ToArray(),
        };
    }

    static Element Rule(MixLessonLook look) => new BoxEl { Height = 1f, Shrink = 0f, Fill = look.Rule };

    // ── tempo ────────────────────────────────────────────────────────────────────────────────────────────────────────

    static Element[] Tempo(MixTempoKeyProps p, MixLessonLook look, float chart)
    {
        Element Song(string key, uint hue, float beatMs, string name, string line) => new BoxEl
        {
            Key = key, Direction = 0, AlignItems = FlexAlign.Center, Gap = S.PulseGap, Shrink = 0f,
            Children =
            [
                new BoxEl
                {
                    Width = S.Pulse, Height = S.Pulse, Shrink = 0f,
                    Children = [Embed.Comp(new PulseProps(Hue(hue), beatMs, look.Square), static () => new MixPulse()) with { Key = key + ":pulse" }],
                },
                new BoxEl
                {
                    Direction = 1, MinWidth = 0f,
                    Children = [look.Strong(name) with { MaxLines = 1 }, look.Meta(line) with { Key = key + ":line", MaxLines = 1 }],
                },
            ],
        };
        var pulses = new BoxEl
        {
            Direction = 0, Wrap = true, Gap = S.PulseRowGap, AlignItems = FlexAlign.Center, MinWidth = 0f, Padding = new Edges4(0f, S.PulsePadY, 0f, S.PulsePadY),
            Children = [Song("mix:sheet:pulse:a", p.HueA, p.BeatMsA, p.SongA, p.PulseLineA), Song("mix:sheet:pulse:b", p.HueB, p.BeatMsB, p.SongB, p.PulseLineB)],
        };

        // Four seconds of beats: the seconds, each song's row of ticks, the drift between their last beats.
        var ruler = new List<Element>(32);
        for (int i = 0; i < p.SecondMarks.Length; i++)
        {
            float x = p.SecondMarks[i].At * (chart - S.Label);
            ruler.Add(new BoxEl { JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Stretch, Width = 1f, Margin = new Edges4(x, 0f, 0f, 0f), Fill = look.Rule });
            ruler.Add(look.Ruler(p.SecondLabels[i]) with { JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.End, Margin = new Edges4(x + S.TickLabelX, 0f, 0f, 0f), MaxLines = 1 });
        }
        Ticks(ruler, "mix:sheet:ticks:a", p.TicksA, p.HueA, S.RowA, chart - S.Label, S.TickH);
        Ticks(ruler, "mix:sheet:ticks:b", p.TicksB, p.HueB, S.RowB, chart - S.Label, S.TickH);
        if (MathF.Abs(p.DriftTo - p.DriftFrom) > 1e-3f)
        {
            float x0 = MathF.Min(p.DriftFrom, p.DriftTo) * (chart - S.Label), x1 = MathF.Max(p.DriftFrom, p.DriftTo) * (chart - S.Label);
            ruler.Add(new BoxEl
            {
                Key = "mix:sheet:drift", JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(x0, S.DriftY, 0f, 0f), Width = MathF.Max(S.TickW, x1 - x0 + S.TickW),
                Height = S.DriftH, Fill = CommonMixLessonRules.Hint(MixLessonRules.HueTarget), Corners = CornerRadius4.All(S.DriftH / 2f),
            });
        }
        var beats = new BoxEl { Key = "mix:sheet:beats", Width = chart, Height = S.RulerH, Shrink = 0f, ZStack = true, Children = ruler.ToArray() };

        // The typical tempo ranges, both songs marked.
        var ranges = new List<Element>(16);
        foreach (var r in p.TempoRanges)
            ranges.Add(new BoxEl
            {
                JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(r.From * chart, S.RangeTop + r.Row * S.RangeRow, 0f, 0f),
                Width = MathF.Max(1f, (r.To - r.From) * chart), Height = S.RangeH, Direction = 0, AlignItems = FlexAlign.Center, Padding = new Edges4(S.TickLabelX * 2f, 0f, 0f, 0f),
                Corners = CornerRadius4.All(look.Square ?? S.RangeH / 4f), Fill = Hue(r.Hue),
                Children = [look.Small(r.Name) with { Color = Tok.TextOnAccentPrimary, MaxLines = 1 }],
            });
        ranges.Add(Mark("mix:sheet:mark:a", p.MarkA * chart, p.HueA));
        ranges.Add(Mark("mix:sheet:mark:b", p.MarkB * chart, p.HueB));
        for (int i = 0; i < p.ScaleMarks.Length; i++)
            ranges.Add(new BoxEl
            {
                JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.End, Width = S.Label, Margin = new Edges4(p.ScaleMarks[i].At * chart - S.Label / 2f, 0f, 0f, 0f),
                Direction = 0, Justify = FlexJustify.Center, Children = [look.Ruler(p.ScaleLabels[i]) with { MaxLines = 1 }],
            });
        var chartBox = new BoxEl { Key = "mix:sheet:ranges", Width = chart, Height = S.RangesH, Shrink = 0f, ZStack = true, Children = ranges.ToArray() };

        var half = new List<Element>(20);
        Ticks(half, "mix:sheet:half", p.HalfTicks, p.HueA, 0f, chart, S.HalfTickH);
        Ticks(half, "mix:sheet:double", p.DoubleTicks, p.HueB, S.HalfRowB, chart, S.HalfTickH);
        var halfBox = new BoxEl { Key = "mix:sheet:halfdouble", Width = chart, Height = S.HalfH, Shrink = 0f, ZStack = true, Children = half.ToArray() };

        return
        [
            Section("mix:sheet:pulse", p.Pulse, look, false, pulses), Rule(look),
            Section("mix:sheet:counts", p.Counts, look, false, beats), Rule(look),
            Section("mix:sheet:ranges-sec", p.Ranges, look, false, chartBox), Rule(look),
            Section("mix:sheet:half-sec", p.Half, look, false, halfBox), Rule(look),
            Section("mix:sheet:meaning", p.TempoMeaning, look, true),
        ];
    }

    static void Ticks(List<Element> into, string key, System.Collections.Immutable.ImmutableArray<MixTick> ticks, uint hue, float top, float w, float h)
    {
        for (int i = 0; i < ticks.Length; i++)
            into.Add(new BoxEl
            {
                Key = key + ":" + N(i), JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(ticks[i].At * w, top, 0f, 0f), Width = S.TickW, Height = h,
                Fill = Hue(hue), Opacity = ticks[i].Opacity, Corners = CornerRadius4.All(S.TickW / 2f),
                Layout = new LayoutTransition(TransitionChannels.Position, TransitionDynamics.Tween(L.HandleMs, Easing.FluentDecelerate)),
            });
    }

    static Element Mark(string key, float x, uint hue) => new BoxEl
    {
        Key = key, JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(x, 0f, 0f, 0f), Width = S.MarkW, Height = S.RangesH - S.ScaleH,
        Fill = Hue(hue), Layout = new LayoutTransition(TransitionChannels.Position, TransitionDynamics.Tween(L.HandleMs, Easing.FluentDecelerate)),
    };

    // ── key ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    static readonly int[] s_white = [0, 2, 4, 5, 7, 9, 11];
    static readonly int[] s_black = [1, 3, 6, 8, 10];
    static readonly float[] s_blackX = [42f, 102f, 222f, 282f, 342f];

    static Element[] Key(MixTempoKeyProps p, MixLessonLook look, float chart)
    {
        // One octave: seven white keys and five black, each with a dot for each song whose key holds that note.
        var keys = new List<Element>(40);
        for (int i = 0; i < s_white.Length; i++)
        {
            int note = s_white[i];
            float x = i * S.WhiteStep + 1f;
            keys.Add(new BoxEl
            {
                JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(x, 0f, 0f, 0f), Width = S.WhiteW, Height = S.WhiteH,
                Corners = CornerRadius4.All(look.Square ?? S.KeyCorner), Fill = S.WhiteKey, Direction = 1, AlignItems = FlexAlign.Center, Justify = FlexJustify.End,
                Padding = new Edges4(0f, 0f, 0f, S.KeyLabelB),
                Children =
                [
                    NoteDot(p.InA[note], p.HueA, look), new BoxEl { Height = S.DotGap, Shrink = 0f }, NoteDot(p.InB[note], p.HueB, look),
                    new BoxEl { Height = S.DotGap, Shrink = 0f },
                    new TextEl(p.WhiteNames[i]) { Size = S.KeyLabel, Weight = 600, Color = S.WhiteInk, MaxLines = 1 },
                ],
            });
        }
        for (int i = 0; i < s_black.Length; i++)
        {
            int note = s_black[i];
            keys.Add(new BoxEl
            {
                JustifySelf = FlexAlign.Start, AlignSelf = FlexAlign.Start, Margin = new Edges4(s_blackX[i], 0f, 0f, 0f), Width = S.BlackW, Height = S.BlackH,
                Corners = CornerRadius4.All(look.Square ?? S.KeyCorner), Fill = S.BlackKey, BorderColor = S.BlackEdge, BorderWidth = 1f, Direction = 1,
                AlignItems = FlexAlign.Center, Justify = FlexJustify.End, Padding = new Edges4(0f, 0f, 0f, S.BlackDotB),
                Children = [NoteDot(p.InA[note], p.HueA, look), new BoxEl { Height = S.DotGap, Shrink = 0f }, NoteDot(p.InB[note], p.HueB, look)],
            });
        }
        var piano = new BoxEl { Key = "mix:sheet:piano", Width = S.PianoW, Height = S.PianoH, Shrink = 0f, ZStack = true, Children = keys.ToArray() };
        Element Line(string key, uint hue, string text) => new BoxEl
        {
            Key = key, Direction = 0, AlignItems = FlexAlign.Center, Gap = S.PulseGap / 2f, MinWidth = 0f,
            Children = [new BoxEl { Width = S.Dot, Height = S.Dot, Shrink = 0f, Corners = Round(S.Dot, look), Fill = Hue(hue) },
                look.Body(text) with { Color = Tok.TextPrimary, MaxLines = 1, Shrink = 1f, MinWidth = 0f, Trim = TextTrim.CharacterEllipsis }],
        };
        var side = new BoxEl
        {
            Direction = 1, Gap = S.SectionGap, Grow = 1f, Basis = 0f, MinWidth = 0f,
            Children =
            [
                Line("mix:sheet:key:a", p.HueA, p.KeyLineA), Line("mix:sheet:key:b", p.HueB, p.KeyLineB),
                look.Big(p.ShareLine) with { Key = "mix:sheet:share", Color = CommonMixLessonPanels.ToneInk(p.ShareTone, look), Wrap = TextWrap.Wrap, MinWidth = 0f, BrushTransitionMs = L.BrushMs },
                new BoxEl
                {
                    Direction = 0, Wrap = true, Gap = S.ButtonGap, AlignItems = FlexAlign.Center, MinWidth = 0f,
                    Children =
                    [
                        look.SquareButton("mix:sheet:step-down", Icons.ChevronLeft, p.StepDown, p.StepDownLabel, true),
                        look.SquareButton("mix:sheet:step-up", Icons.ChevronRight, p.StepUp, p.StepUpLabel, true),
                        look.Command("mix:sheet:flip", p.FlipLabel, p.Flip),
                    ],
                },
            ],
        };
        var home = new BoxEl { Direction = 0, Wrap = true, Gap = S.HomeGap, AlignItems = FlexAlign.Center, MinWidth = 0f, Children = [piano, side] };
        var rules = new Element[p.Rules.Length];
        for (int i = 0; i < rules.Length; i++)
        {
            var r = p.Rules[i];
            rules[i] = CommonMixLessonPanels.Card("mix:sheet:rule:" + N(i), look,
                look.Meta(r.Move) with { Wrap = TextWrap.Wrap, MinWidth = 0f },
                look.Big(r.Shared) with { Color = CommonMixLessonPanels.ToneInk(r.Tone, look), Wrap = TextWrap.Wrap, MinWidth = 0f },
                look.Caption(r.Verdict) with { Color = Tok.TextSecondary, Wrap = TextWrap.Wrap, MinWidth = 0f }) with { Grow = 1f, Basis = 0f, Gap = S.RuleGap };
        }
        var ruleRow = new BoxEl { Key = "mix:sheet:rules", Direction = 0, Gap = S.ButtonGap, Width = chart, MinWidth = 0f, Children = rules };
        return
        [
            Section("mix:sheet:home", p.Home, look, false, home), Rule(look),
            Section("mix:sheet:majorminor", p.MajorMinor, look, false), Rule(look),
            Section("mix:sheet:wheel", p.Wheel, look, false, ruleRow), Rule(look),
            Section("mix:sheet:key-meaning", p.KeyMeaning, look, true),
        ];
    }

    static Element NoteDot(bool on, uint hue, MixLessonLook look) => new BoxEl
    {
        Width = S.NoteDot, Height = S.NoteDot, Shrink = 0f, Corners = Round(S.NoteDot, look), Fill = Hue(hue), Opacity = on ? 1f : 0f, BrushTransitionMs = L.BrushMs,
    };
}

internal sealed record PulseProps(ColorF Ink, float BeatMs, float? Square);

/// <summary>A beat disc that pulses once a beat (keyframes on its scale and opacity, looping at its tempo: nothing per frame).</summary>
internal sealed class MixPulse : Component
{
    public override Element Render()
    {
        var p = UseProps<PulseProps>();
        float beat = p.BeatMs;
        UseLayoutEffect(() =>
        {
            var anim = Context.Anim;
            var scene = Context.Scene;
            var host = Context.HostNode;
            if (anim is null || scene is null || host.IsNull || !scene.IsLive(host)) return;
            if (Motion.ReducedMotion)
            {
                anim.CancelToRest(host, AnimChannel.ScaleX); anim.CancelToRest(host, AnimChannel.ScaleY); anim.CancelToRest(host, AnimChannel.Opacity);
                return;
            }
            float big = CommonMixTempoKeyRules.PulseBig, small = CommonMixTempoKeyRules.PulseSmall, dim = CommonMixTempoKeyRules.PulseDim;
            Keyframe[] Scale() => [new(0f, big, Easing.Linear), new(0.6f, small, Easing.FluentDecelerate), new(1f, small, Easing.Linear)];
            anim.Keyframes(host, AnimChannel.ScaleX, Scale(), beat, loop: true);
            anim.Keyframes(host, AnimChannel.ScaleY, Scale(), beat, loop: true);
            anim.Keyframes(host, AnimChannel.Opacity, [new(0f, 1f, Easing.Linear), new(0.6f, dim, Easing.FluentDecelerate), new(1f, dim, Easing.Linear)], beat, loop: true);
        }, DepKey.From(beat));
        float d = CommonMixTempoKeyRules.Pulse;
        return new BoxEl { Width = d, Height = d, Corners = CornerRadius4.All(p.Square ?? d / 2f), Fill = p.Ink, HitTestVisible = false };
    }
}
