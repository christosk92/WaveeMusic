// ── Entities/Mix.Lesson.Picture.cs — #48 Mix, what the lesson draws: the mix's parts, its waveform and each layer's lane ─────────────
//
// The concept's own maths (learn-mix-v4/concept.dc.html: gains, parts, mixColumns, envelope, layerArt, pick), so the dialog draws what the
// owner approved:
//
//   parts      per column of the view (bar 4 to 11.3): each song's lows and highs and the echo, after every layer that is on; their sum is
//              the waveform (the outer bars are a song's whole sound, the inner its lows; Sunrise's lows turn red where both basses pile up)
//   envelope   one part as a mirrored band (the take-apart's planes)
//   art        a layer's lane in the concept's 1000 × 100 box: its curves, its blocks, its rings, its handle and its target (a dashed ghost
//              of the target curve while it is the step's layer)
//   pick       the value under a pointer in the focused lane, snapped (a beat, a twentieth of the filter, a repeat, half a BPM)
//
// Every array here keeps its length whatever the values (COLS columns, 41 points a curve), so a path drawn from it keeps its verb stream
// and can glide to new points (the engine's path morph).

using System.Collections.Immutable;
using Wavee.Theming.Contracts;

namespace Wavee;

/// <summary>The lesson's fixed numbers: its data hues (ARGB, painted through each theme's data-hue ink) and its audio settings.</summary>
public static class MixLessonRules
{
    /// <summary>The songs' hues: Night Drive blue, Sunrise orange; their lighter highs in the take-apart.</summary>
    public const uint HueA = 0xFF8F9FE3, HueB = 0xFFE9A57A, HueAHigh = 0xFFC3CBF2, HueBHigh = 0xFFF5D0B2;
    /// <summary>Each layer's hue: colour means a layer and nothing else.</summary>
    public const uint HueVolume = 0xFFD0D0D0, HueBass = 0xFFE6C04F, HueFilter = 0xFFB59AF0, HueEcho = 0xFF4FC9B0, HueTempo = 0xFFEF8A7A;
    /// <summary>The hint colour: a target and its ghost (no song, layer or accent uses it).</summary>
    public const uint HueTarget = 0xFFFF5CC8;
    /// <summary>Two basses piling up.</summary>
    public const uint HueClash = 0xFFFF6E6E;
    /// <summary>The Looping row (no lesson layer).</summary>
    public const uint HueLoop = 0xFF6B7385;
    /// <summary>The typical-tempo ranges' hues (the tempo and key sheet).</summary>
    public const uint HueHipHop = 0xFFB59AF0, HuePop = 0xFF4FC9B0, HueHouse = 0xFFE6C04F, HueTechno = 0xFFEF8A7A, HueDnb = 0xFF8FDCFF;

    public static uint Hue(int l) => l switch { 0 => HueVolume, 1 => HueBass, 2 => HueFilter, 3 => HueEcho, _ => HueTempo };

    /// <summary>The take-apart's beats (ms from the chapter's start): the layers peel off, then the planes fold back.</summary>
    public const int PeelAtMs = 2300, FlatAtMs = 4100;
    /// <summary>The dialog's ticker while the sound plays (ms).</summary>
    public const int TickMs = 33;

    /// <summary>The comparison's switch at the playhead (ms).</summary>
    public const float CompareCrossfadeMs = 50f;
    /// <summary>Takes kept (a view's audio, re-used when the learner plays it again).</summary>
    public const int CachedTakes = 16;
    /// <summary>The gain, EQ, filter and echo tables' points.</summary>
    public const int TablePoints = 4097;
    /// <summary>Sunrise's glide back to its own tempo after the overlap, in this many steps.</summary>
    public const int GlideSteps = 16;
    public const float FilterQ = 0.9f;
    /// <summary>The echo's repeats fall to this level after the chosen number of them; each repeat is darker (its high cut).</summary>
    public const double EchoFloor = 0.05;
    public const float EchoHighCutHz = 3400f;
    public const float MasterGain = 0.85f;
    /// <summary>A take starts this long before bar 4, so its filters and echo are settled.</summary>
    public const double PreRoll = 1.0;
    /// <summary>The EQ's crossover slope (dB/oct).</summary>
    public const int EqSlope = 24;
}

/// <summary>The mix's parts in one column (0..1): each song's lows and highs, the echo; <see cref="Clash"/>: both basses play there.</summary>
public readonly record struct MixLessonPart(float ALow, float AHigh, float BLow, float BHigh, float Echo, bool Clash);

/// <summary>The lesson's picture (see the file header). Pure functions.</summary>
public static class MixLessonPicture
{
    /// <summary>The waveform's columns.</summary>
    public const int Columns = 150;
    /// <summary>A take-apart band's points.</summary>
    public const int BandPoints = 110;
    /// <summary>A lane curve's segments (41 points).</summary>
    public const int CurveSegments = 40;

    const double Span = MixLesson.Span;

    /// <summary>A bar's place across the view (0..1).</summary>
    public static double U(double bar) => (bar - MixLesson.FirstBar) / Span;
    static float X(double bar) => (float)(U(bar) * 1000);
    static double Frac(double x) => x - Math.Floor(x);

    /// <summary>Both songs' levels at bar <paramref name="t"/>: the fade <paramref name="wv"/> (0: a hard cut on bar 7; 1: across the whole
    /// overlap) inside an overlap of <paramref name="bars"/>.</summary>
    public static (float A, float B) Gains(double wv, double t, double bars)
    {
        double s = 7 - bars / 2 * wv, e = 7 + bars / 2 * wv;
        double ga, gb;
        if (e - s < 0.05) { ga = t < 7 ? 1 : 0; gb = t >= 7 ? 1 : 0; }
        else if (t <= s) { ga = 1; gb = 0; }
        else if (t >= e) { ga = 0; gb = 1; }
        else { double k = (t - s) / (e - s); ga = 0.5 + 0.5 * Math.Cos(Math.PI * k); gb = 1 - ga; }
        if (t >= 7 + bars / 2) ga = 0;
        if (t < 7 - bars / 2) gb = 0;
        return ((float)ga, (float)gb);
    }

    /// <summary>The fade's levels at <paramref name="u"/> of the overlap (0..1): what a recipe's volume curve is fitted to.</summary>
    public static (float A, float B) GainsAt(float wv, double u) => Gains(wv, 7 - 2 + 4 * u, 4);

    /// <summary>The parts of <paramref name="m"/> in <paramref name="into"/>.Length columns.</summary>
    public static void Parts(in MixLessonMix m, Span<MixLessonPart> into)
    {
        int n = into.Length;
        double len = m.Bars, ov0 = 7 - len / 2, ov1 = 7 + len / 2;
        double wv = m.Eff(0), wf = m.Eff(2), wt = m.Eff(4);
        bool bassOn = m.Has(1), echoOn = m.Has(3);
        double sw = ov1 - len / 2 * m.Vals.V1;
        int reps = MixLesson.Repeats(m.Vals.V3);
        for (int c = 0; c < n; c++)
        {
            double t = MixLesson.FirstBar + (c + 0.5) / n * Span, q = (double)c * Columns / n;
            var (ga, gb) = Gains(wv, t, len);
            double kA = Math.Exp(-Frac((t - 1) * 4) * 4.2);
            double ampA = 0.28 + 0.6 * kA + 0.06 * Math.Sin(q * 1.9), coreA = 0.18 + 0.5 * kA;
            double kB = Math.Exp(-Frac((t - ov0) * 4 * (1 + (1 - wt) * 0.09) + (1 - wt) * 0.45) * 4.2);
            double ampB = 0.3 + 0.58 * kB + 0.07 * Math.Sin(q * 2.3 + 1), coreB = 0.2 + 0.48 * kB;
            double keepA = 1, keepB = 1;
            bool clash = false;
            if (bassOn) { keepA = t < sw ? 1 : 0; keepB = t >= sw ? 1 : 0; }
            else if (t >= ov0 && t < ov1 && ga > 0.05 && gb > 0.05) clash = true;
            double open = t <= ov0 ? 1 : 1 - wf * 0.82 * Math.Pow(Math.Min(1, (t - ov0) / len), 1.2);
            double e = 0;
            if (echoOn)
                for (int k = 1; k <= reps; k++)
                {
                    double d = (t - (ov1 + (k - 1) * 0.1875)) / 0.035;
                    e = Math.Max(e, 0.78 * (1 - (k - 1) / (reps + 0.6)) * Math.Exp(-d * d));
                }
            into[c] = new MixLessonPart((float)(coreA * keepA * ga), (float)((ampA - coreA) * open * ga), (float)(coreB * keepB * gb),
                (float)((ampB - coreB) * gb), (float)e, clash);
        }
    }

    /// <summary>The waveform of <paramref name="m"/>: each bar's height as a share of the area (0..1, centred).</summary>
    public static MixLessonWave Wave(in MixLessonMix m)
    {
        Span<MixLessonPart> ps = stackalloc MixLessonPart[Columns];
        Parts(in m, ps);
        float[] ao = new float[Columns], ac = new float[Columns], bo = new float[Columns], bc = new float[Columns], bx = new float[Columns], e = new float[Columns];
        for (int i = 0; i < Columns; i++)
        {
            var p = ps[i];
            ao[i] = p.ALow + p.AHigh;
            ac[i] = p.ALow;
            bo[i] = p.BLow + p.BHigh;
            // Sunrise's lows: in its hue, or (where both basses pile up) in the clash red: two paths of the same length, one of them 0 per column.
            bc[i] = p.Clash ? 0f : p.BLow;
            bx[i] = p.Clash ? p.BLow : 0f;
            e[i] = p.Echo;
        }
        return new MixLessonWave(ao, ac, bo, bc, bx, e);
    }

    /// <summary>The take-apart's five bands of <paramref name="m"/>: each part's level over <see cref="BandPoints"/> points (0..1).</summary>
    public static float[][] Bands(in MixLessonMix m)
    {
        Span<MixLessonPart> ps = stackalloc MixLessonPart[BandPoints];
        Parts(in m, ps);
        var bands = new float[5][];
        for (int k = 0; k < 5; k++) bands[k] = new float[BandPoints];
        for (int i = 0; i < BandPoints; i++)
        {
            bands[0][i] = ps[i].ALow;
            bands[1][i] = ps[i].AHigh;
            bands[2][i] = ps[i].BLow;
            bands[3][i] = ps[i].BHigh;
            bands[4][i] = ps[i].Echo;
        }
        return bands;
    }

    // ── a layer's lane ───────────────────────────────────────────────────────────────────────────────────────────────

    static float[] Curve(double from, double to, Func<double, double> fy)
    {
        var pts = new float[(CurveSegments + 1) * 2];
        for (int i = 0; i <= CurveSegments; i++)
        {
            double b = from + (to - from) * i / CurveSegments;
            pts[2 * i] = X(b);
            pts[2 * i + 1] = (float)fy(b);
        }
        return pts;
    }

    static float[] Line(double b0, float y0, double b1, float y1) => [X(b0), y0, X(b1), y1];

    /// <summary>Layer <paramref name="j"/>'s lane at value <paramref name="v"/>: on (its picture in its hue) or off (the quiet picture of what
    /// it would leave alone); <paramref name="focus"/>: the step's layer, with its handle, its target and the target's ghost.</summary>
    public static MixLessonArt Art(int j, bool on, float v, bool focus, double bars)
    {
        var paths = ImmutableArray.CreateBuilder<MixArtPath>(4);
        var blocks = ImmutableArray.CreateBuilder<MixArtBlock>(1);
        var rings = ImmutableArray.CreateBuilder<MixArtRing>(6);
        uint hue = MixLessonRules.Hue(j), ink = on ? hue : 0u;
        float dim = on ? 1f : 0.55f;
        float hx, hy = 50f, tx, ty = 50f;
        bool vertical = false;
        double ov0 = 7 - bars / 2, ov1 = 7 + bars / 2, end = MixLesson.FirstBar + Span;
        switch (j)
        {
            case 0:
            {
                double wv = on ? v : 0;
                paths.Add(new(Curve(MixLesson.FirstBar, ov1, b => 10 + (1 - Gains(wv, b, bars).A) * 80), on ? MixLessonRules.HueA : 0u, 3f, 0f, dim));
                paths.Add(new(Curve(ov0, end, b => 10 + (1 - Gains(wv, b, bars).B) * 80), on ? MixLessonRules.HueB : 0u, 3f, 0f, dim));
                if (focus) paths.Add(new(Curve(MixLesson.FirstBar, ov1, b => 10 + (1 - Gains(1, b, bars).A) * 80), MixLessonRules.HueTarget, 1.5f, 5f, 0.8f, Ghost: true));
                hx = (float)(U(7 - bars / 2 * v) * 100); hy = 10f; tx = (float)(U(ov0) * 100); ty = 10f;
                break;
            }
            case 1:
            {
                double sw = on ? ov1 - bars / 2 * v : ov1;
                if (on)
                {
                    paths.Add(new(Line(MixLesson.FirstBar, 35f, Math.Min(sw, ov1), 35f), MixLessonRules.HueA, 8f, 0f, 1f));
                    paths.Add(new(Line(Math.Max(sw, ov0), 65f, end, 65f), MixLessonRules.HueB, 8f, 0f, 1f));
                    paths.Add(new(Line(sw, 8f, sw, 92f), hue, 3f, 0f, 1f));
                }
                else
                {
                    blocks.Add(new((float)(U(ov0) * 100), 10f, (float)((U(ov1) - U(ov0)) * 100), 80f, MixLessonRules.HueClash, 0.16f));
                    paths.Add(new(Line(MixLesson.FirstBar, 35f, ov1, 35f), 0u, 8f, 0f, dim));
                    paths.Add(new(Line(ov0, 65f, end, 65f), 0u, 8f, 0f, dim));
                    paths.Add(new(Line(ov1, 50f, ov1, 50f), 0u, 0f, 0f, 0f));
                }
                if (focus) paths.Add(new(Line(7, 4f, 7, 96f), MixLessonRules.HueTarget, 1.5f, 5f, 0.8f, Ghost: true));
                hx = (float)(U(sw) * 100); tx = (float)(U(7) * 100);
                break;
            }
            case 2:
            {
                double wf = on ? v : 0;
                Func<double, double> fy(double w) => b => 12 + 76 * w * Math.Pow(Math.Max(0, (b - ov0) / bars), 1.3);
                var line = Curve(MixLesson.FirstBar, ov1, fy(wf));
                paths.Add(new(line, ink, 0f, 0f, on ? 0.14f : 0.06f, Area: true));
                paths.Add(new(line, ink, 3f, 0f, dim));
                if (focus) paths.Add(new(Curve(MixLesson.FirstBar, ov1, fy(1)), MixLessonRules.HueTarget, 1.5f, 5f, 0.8f, Ghost: true));
                hx = (float)(U(ov1) * 100); hy = (float)(12 + 76 * wf); tx = hx; ty = 88f; vertical = true;
                break;
            }
            case 3:
            {
                int reps = on ? MixLesson.Repeats(v) : 0;
                blocks.Add(new((float)(U(ov1 - 0.25) * 100), 22f, (float)((U(ov1) - U(ov1 - 0.25)) * 100), 56f, ink, on ? 0.55f : 0.25f));
                for (int k = 1; k <= 6; k++)
                {
                    float sz = MathF.Round(40f * (1f - (k - 1) / 7.5f));
                    rings.Add(new((float)(U(ov1 + (k - 1) * 0.1875 + 0.09) * 100), sz, k <= reps ? 1f - (k - 1) * 0.13f : 0f));
                }
                paths.Add(on ? new(Line(ov1, 50f, ov1, 50f), ink, 0f, 0f, 0f) : new(Line(ov1, 50f, end, 50f), 0u, 1.5f, 3f, 0.7f));
                hx = (float)(U(ov1 + Math.Max(1, reps) * 0.1875 + 0.09) * 100); tx = (float)(U(ov1 + 6 * 0.1875 + 0.09) * 100);
                break;
            }
            default:
            {
                double wt = on ? v : 0;
                Func<double, double> by(double w) => b =>
                {
                    double y = 20 + 60 * w;
                    if (b <= ov1) return y;
                    if (b >= ov1 + 2) return 20;
                    return y + (20 - y) * (b - ov1) / 2;
                };
                paths.Add(new(Line(MixLesson.FirstBar, 80f, ov1, 80f), MixLessonRules.HueA, 2f, 6f, 0.9f));
                paths.Add(new(Curve(ov0, end, by(wt)), on ? MixLessonRules.HueB : 0u, 3f, 0f, dim));
                if (focus) paths.Add(new(Curve(ov0, end, by(1)), MixLessonRules.HueTarget, 1.5f, 5f, 0.8f, Ghost: true));
                hx = (float)(U(7) * 100); hy = (float)(20 + 60 * wt); tx = hx; ty = 80f; vertical = true;
                break;
            }
        }
        return new MixLessonArt(paths.ToImmutable(), blocks.ToImmutable(), rings.ToImmutable(), hx, hy, tx, ty, vertical, Inverted: j is 0 or 1);
    }

    // ── the drag ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The value under a pointer at (<paramref name="fx"/>, <paramref name="fy"/>) of layer <paramref name="j"/>'s lane (0..1 each).</summary>
    public static float Pick(int j, float fx, float fy)
    {
        fx = Math.Clamp(fx, 0f, 1f);
        fy = Math.Clamp(fy, 0f, 1f);
        double bar = MixLesson.FirstBar + fx * Span, y = fy * 100;
        double v = j switch
        {
            0 => Math.Clamp((7 - bar) / 2, 0, 1),
            1 => Math.Clamp((9 - bar) / 2, 0, 1),
            2 => Math.Clamp((y - 12) / 76, 0, 1),
            3 => (Math.Clamp(Math.Round((bar - 9.09) / 0.1875), 1, 6) - 1) / 5,
            _ => Math.Clamp((y - 20) / 60, 0, 1),
        };
        return Snap(j, (float)v);
    }

    /// <summary>A layer's snap step (a beat, a twentieth of the filter, a repeat, half a BPM).</summary>
    public static float StepOf(int j) => j switch { 2 => 1f / 20, 3 => 1f / 5, _ => 1f / 8 };

    /// <summary>A value snapped to its layer's step; close to the target is the target.</summary>
    public static float Snap(int j, float v)
    {
        float step = StepOf(j);
        v = Math.Clamp(MathF.Round(Math.Clamp(v, 0f, 1f) / step) * step, 0f, 1f);
        return v > 0.93f ? 1f : v;
    }
}
