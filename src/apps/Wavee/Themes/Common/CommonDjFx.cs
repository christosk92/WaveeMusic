// ── Themes/Common/CommonDjFx.cs — the DJ page's six effects, as engine animations on their own nodes ──────────────────────────────────
//
// Every moving part of the DJ page is an engine track seeded on an edge, never a render per frame or a closure per frame (Effects board):
//
//   Fx.Loop     a keyframed loop on one or two channels (the orb's breath, the aurora's blobs, the rings, the beam, the dot); it rests
//               when its run gate closes (the page parked or minimized, reduced motion)
//   Fx.Toward   one channel eased toward a value on a state edge, from wherever it is (the orb's swell and contraction, the lamp, a dissolve)
//   Fx.Drive    a channel driven by a source the engine polls once per frame (the output level: the orb's reach, its glow)
//   Fx.Once     a one-shot keyframe track on an edge (the sweep across the hero)
//
// Each Fx is a component whose own root box is the node it animates (`Context.HostNode`), so nested effects never fight over a channel.
// Loops change scale (at most 3 %) or opacity only, plus the beam's trim (its light travelling round the button's edge); the sweep is the
// one move across the page, once per pick. Reduced motion is a value: the loops rest, the edges become short cross-fades.

using System.Collections.Concurrent;
using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Render;
using D = Wavee.Themes.Common.CommonDjPageRules;

namespace Wavee.Themes.Common;

internal static class CommonDjFx
{
    enum Mode : byte { Loop, Toward, Drive, Once }

    sealed record Props(Element Root, Mode Mode, AnimChannel A, AnimChannel B, bool Both, Keyframe[] Keys, Keyframe[]? KeysB, float Ms, float Delay,
        float To, Func<float>? Source, bool Run, int Epoch);

    /// <summary>A loop of <paramref name="keys"/> over <paramref name="ms"/> on <paramref name="a"/> (and <paramref name="b"/> with
    /// <paramref name="keysB"/>, or the same keys) while <paramref name="run"/>; at rest the channels hold <paramref name="rest"/>.</summary>
    public static Element Loop(Element box, AnimChannel a, Keyframe[] keys, float ms, bool run, float rest, AnimChannel? b = null, Keyframe[]? keysB = null,
        float delay = 0f)
        => Embed.Comp(new Props(box, Mode.Loop, a, b ?? a, b is not null, keys, keysB, ms, delay, rest, null, run && !Motion.ReducedMotion, 0),
            static () => new Fx()) with { Key = box.Key };

    /// <summary><paramref name="a"/> (and <paramref name="b"/>) eased to <paramref name="to"/> over <paramref name="ms"/> from where it is; the
    /// first value lands without motion.</summary>
    public static Element Toward(BoxEl box, AnimChannel a, float to, float ms, AnimChannel? b = null, float delay = 0f)
        => Embed.Comp(new Props(box, Mode.Toward, a, b ?? a, b is not null, s_none, null, Motion.ReducedMotion ? D.ReducedMs : ms, Motion.ReducedMotion ? 0f : delay, to, null, true, 0),
            static () => new Fx()) with { Key = box.Key };

    /// <summary><paramref name="a"/> (and <paramref name="b"/>) follow <paramref name="source"/> (0..1) through <paramref name="keys"/> while
    /// <paramref name="run"/>; else they hold <paramref name="rest"/>.</summary>
    public static Element Drive(BoxEl box, AnimChannel a, Keyframe[] keys, Func<float> source, bool run, float rest, AnimChannel? b = null)
        => Embed.Comp(new Props(box, Mode.Drive, a, b ?? a, b is not null, keys, null, 0f, 0f, rest, source, run && !Motion.ReducedMotion, 0),
            static () => new Fx()) with { Key = box.Key };

    /// <summary>One pass of <paramref name="keys"/> on <paramref name="a"/> (and <paramref name="keysB"/> on <paramref name="b"/>) each time
    /// <paramref name="epoch"/> moves while <paramref name="run"/>; otherwise the channels hold <paramref name="rest"/>.</summary>
    public static Element Once(BoxEl box, AnimChannel a, Keyframe[] keys, float ms, bool run, int epoch, float rest, AnimChannel? b = null, Keyframe[]? keysB = null)
        => Embed.Comp(new Props(box, Mode.Once, a, b ?? a, b is not null, keys, keysB, ms, 0f, rest, null, run && !Motion.ReducedMotion, epoch),
            static () => new Fx()) with { Key = box.Key };

    static readonly Keyframe[] s_none = [];

    sealed class Fx : Component
    {
        Props? _p;
        bool _seeded;
        readonly Func<Action?> _apply;

        public Fx() => _apply = Apply;

        public override Element Render()
        {
            var p = UseProps<Props>();
            _p = p;
            UseLayoutEffect(_apply, DepKey.From((int)p.Mode, p.Run ? 1 : 0, p.Epoch, BitConverter.SingleToInt32Bits(p.To)));
            return p.Root;
        }

        Action? Apply()
        {
            Props? p = _p;
            AnimEngine? anim = Context.Anim;
            NodeHandle node = Context.HostNode;
            if (p is null || anim is null || node.IsNull) return null;
            bool first = !_seeded;
            _seeded = true;
            var hold = MotionTokenDef.Eased(first ? 1f : D.ReducedMs, Easing.FluentStandard, ReducedMotionPolicy.KeepFade);
            switch (p.Mode)
            {
                case Mode.Loop:
                    if (p.Run)
                    {
                        anim.Keyframes(node, p.A, p.Keys, p.Ms, loop: true, delayMs: p.Delay);
                        if (p.Both) anim.Keyframes(node, p.B, p.KeysB ?? p.Keys, p.Ms, loop: true, delayMs: p.Delay);
                    }
                    else Rest(anim, node, p, hold);
                    return null;
                case Mode.Toward:
                {
                    var motion = MotionTokenDef.Eased(p.Ms, Easing.FluentStandard, ReducedMotionPolicy.KeepFade);
                    anim.SeedValue(node, p.A, p.To, in motion, from: first ? p.To : null, delayMs: first ? 0f : p.Delay);
                    if (p.Both) anim.SeedValue(node, p.B, p.To, in motion, from: first ? p.To : null, delayMs: first ? 0f : p.Delay);
                    return null;
                }
                case Mode.Drive:
                {
                    if (!p.Run || p.Source is null) { Rest(anim, node, p, hold); return null; }
                    int src = anim.Clocks.Register(p.Source);
                    anim.Drive(node, p.A, p.Keys, src, 0f, 1f);
                    if (p.Both) anim.Drive(node, p.B, p.Keys, src, 0f, 1f);
                    return () => anim.Clocks.Unregister(src);
                }
                default:
                    if (p.Run && !first)
                    {
                        anim.Keyframes(node, p.A, p.Keys, p.Ms, loop: false);
                        if (p.Both) anim.Keyframes(node, p.B, p.KeysB ?? p.Keys, p.Ms, loop: false);
                    }
                    else Rest(anim, node, p, hold);
                    return null;
            }
        }

        static void Rest(AnimEngine anim, NodeHandle node, Props p, in MotionTokenDef hold)
        {
            anim.SeedValue(node, p.A, p.To, in hold);
            if (p.Both) anim.SeedValue(node, p.B, p.To, in hold);
        }
    }

    // ── keyframe tables (static: an equal props record re-renders nothing) ──

    public static readonly Keyframe[] Breath =
        [new(0f, D.BreathLow), new(0.5f, D.BreathHigh, Easing.EaseInOut), new(1f, D.BreathLow, Easing.EaseInOut)];
    public static readonly Keyframe[] Reach = [new(0f, 1f, Easing.Linear), new(1f, 1f + D.LevelReach, Easing.Linear)];
    public static readonly Keyframe[] GlowLevel = [new(0f, D.GlowLevelFloor, Easing.Linear), new(1f, 1f, Easing.Linear)];
    public static readonly Keyframe[] Ripple = [new(0f, 0f), new(0.3f, D.RipplePeak, Easing.EaseOut), new(1f, 0f, Easing.EaseIn)];
    public static readonly Keyframe[] Blob = [new(0f, D.BlobLow), new(0.5f, D.BlobHigh, Easing.EaseInOut), new(1f, D.BlobLow, Easing.EaseInOut)];
    public static readonly Keyframe[] Pulse = [new(0f, D.DotLow), new(0.5f, 1f, Easing.EaseInOut), new(1f, D.DotLow, Easing.EaseInOut)];
    public static readonly Keyframe[] Bar = [new(0f, D.BarLow), new(0.5f, 1f, Easing.EaseInOut), new(1f, D.BarLow, Easing.EaseInOut)];
    public static readonly Keyframe[] BeamStart = [new(0f, 0f, Easing.Linear), new(1f, 0.5f, Easing.Linear)];
    public static readonly Keyframe[] BeamEnd = [new(0f, D.BeamDash / 2f, Easing.Linear), new(1f, 0.5f + D.BeamDash / 2f, Easing.Linear)];
    public static readonly Keyframe[] SweepFade = [new(0f, 0f), new(0.25f, 1f, Easing.Linear), new(0.75f, 1f, Easing.Linear), new(1f, 0f, Easing.Linear)];

    /// <summary>The sweep's crossing for a hero <paramref name="width"/> wide (cached per width).</summary>
    public static Keyframe[] SweepTravel(float width)
        => s_sweeps.GetOrAdd(width, static w => [new(0f, -D.SweepTravel * w), new(1f, D.SweepTravel * w, Easing.FluentStandard)]);

    static readonly ConcurrentDictionary<float, Keyframe[]> s_sweeps = new();

    // ── the beam's path: the button's rounded rect traced twice, so a trim window that runs 0 → 0.5 laps it seamlessly ──

    /// <summary>A rounded rect <paramref name="w"/> × <paramref name="h"/> (corner <paramref name="r"/>) traced twice from its top edge's middle,
    /// one whole path (cached per size).</summary>
    public static PathData BeamPath(float w, float h, float r)
        => s_paths.GetOrAdd((w, h, r), static k => PathDataParser.Parse(TwiceRound(k.W, k.H, k.R), PathContentEpoch.Mint(), FillRule.NonZero));

    static readonly ConcurrentDictionary<(float W, float H, float R), PathData> s_paths = new();

    /// <summary>The lamp's cone: a trapezoid <paramref name="w"/> × <paramref name="h"/> whose top runs from 22 % to 78 % (cached per size).</summary>
    public static PathData ConePath(float w, float h)
        => s_paths.GetOrAdd((w, h, -1f), static k =>
        {
            string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            return PathDataParser.Parse("M" + F(k.W * 0.22f) + " 0H" + F(k.W * 0.78f) + "L" + F(k.W) + " " + F(k.H) + "H0Z", PathContentEpoch.Mint(), FillRule.NonZero);
        });

    static string TwiceRound(float w, float h, float r)
    {
        r = MathF.Min(r, MathF.Min(w, h) / 2f);
        string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        string lap = "H" + F(w - r) + "A" + F(r) + " " + F(r) + " 0 0 1 " + F(w) + " " + F(r)
            + "V" + F(h - r) + "A" + F(r) + " " + F(r) + " 0 0 1 " + F(w - r) + " " + F(h)
            + "H" + F(r) + "A" + F(r) + " " + F(r) + " 0 0 1 0 " + F(h - r)
            + "V" + F(r) + "A" + F(r) + " " + F(r) + " 0 0 1 " + F(r) + " 0H" + F(w / 2f);
        return "M" + F(w / 2f) + " 0" + lap + lap;
    }
}
