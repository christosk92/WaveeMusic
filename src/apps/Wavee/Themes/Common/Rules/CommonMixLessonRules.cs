// ── Themes/Common/Rules/CommonMixLessonRules.cs — the Learn Mix dialog's fixed numbers and its stage geometry (#48 Mix) ───────────────
//
// Each theme's look (`MixLessonLook`, built in its Rules) brings its type, its controls and its plates; these are the dialog's own measures
// (the concept's, learn-mix-v4/concept.dc.html) and the STAGE: where each plane sits in each chapter, in the concept's 1152 × 448 frame,
// scaled to the stage the dialog has, and the take-apart's turn in 3D.
//
// THE TAKE-APART. A real 3D scene, as a Fourier picture draws a signal and its parts: the finished mix (the sum) is the front plane and
// the five parts (Night Drive's lows and highs, Sunrise's lows and highs, the echo) are panes of glass on the same band centre, the same
// width and the same time axis, stacked straight back behind it in depth (z) and nowhere else. ONE camera sees the whole scene: a 1500
// deck-unit perspective (about a 42 degree field of view across the deck) turned 24 degrees down and 30 degrees round about the band's
// centre, so the panes climb away to the upper left, every receding edge converges on one vanishing point and the deepest pane comes out
// about 0.7 of the sum's size. The depth between panes and the empty steps before the first keep every band clear of the next through
// that camera. Depth also dims: a deeper pane's edge, envelope and name keep less contrast, its name shrinks with it, and nearer panes are
// drawn over farther ones. The take-apart is the camera turning from rest (every plane flat on the mix) while the panes slide back, all on
// one clock; the turn back puts the sum together. Names sit in a gutter on each pane's left, right-aligned to its projected left edge; the
// sum's caption sits under it. The whole deck (its projected bounds, the gutter, the caption) is scaled uniformly to the stage and centred
// inside a margin; the camera scales with it, so the picture is the same at every stage size. The mix's own plane (words and controls)
// steps aside for the sum.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

/// <summary>A pose of a box about its centre: a translation, a rotation (degrees), a scale, an opacity.</summary>
public readonly record struct MixPose(float Tx, float Ty, float Rot, float Sx, float Sy, float Opacity)
{
    public static MixPose Rest => new(0f, 0f, 0f, 1f, 1f, 1f);
}

public static class CommonMixLessonRules
{
    /// <summary>The hint colour when the accent is too close to the lesson's own (a pink or magenta accent, Zune's default): an electric
    /// cyan, which no song, layer or accent of the lesson uses.</summary>
    public const uint AltHint = 0xFF00D8FF;
    /// <summary>How close two hues may be (degrees) before the hint steps aside for the accent.</summary>
    public const float HintClearance = 40f;

    /// <summary>The hint colour (a target and its ghost) for <paramref name="hue"/>: that data hue, unless the theme's accent sits next to
    /// it, then <see cref="AltHint"/>. A hint must never look like the accent ("you are here" / "do this").</summary>
    public static ColorF Hint(uint hue)
    {
        ColorF c = R.Ink.DataDot(hue);
        var (ha, sa, _) = Tok.AccentDefault.ToHsv();
        var (hc, _, _) = c.ToHsv();
        float d = MathF.Abs(ha - hc) % 360f;
        if (d > 180f) d = 360f - d;
        return sa > 0.25f && d < HintClearance ? R.Ink.DataDot(AltHint) : c;
    }

    // ── the dialog ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The card at most (the concept's 1200 × 788) and its inset from the window's edge.</summary>
    public const float MaxWidth = 1200f, MaxHeight = 788f, Inset = 16f;
    /// <summary>The stage's design frame (the concept's) and its least height.</summary>
    public const float FrameW = 1152f, FrameH = 448f, MinStageH = 300f;
    /// <summary>The head: its paddings, the title column, the gap between its parts and between the progress segments.</summary>
    public const float HeadPadL = 24f, HeadPadT = 18f, HeadPadR = 20f, HeadPadB = 14f, TitleColumn = 220f, HeadGap = 24f, SegmentGap = 6f, SegmentBar = 4f,
        SegmentLabelGap = 6f, TitleGap = 2f, CloseSize = 40f, HeadH = 72f, SegmentTarget = 40f;
    /// <summary>The foot: its paddings, the gap after the stage, the gap between the words and the controls, the words' measure.</summary>
    public const float FootPadX = 24f, FootPadT = 20f, FootPadB = 22f, StageFoot = 14f, FootGap = 32f, CopyMax = 640f, CopyGap = 8f, ControlGap = 10f,
        CtaGap = 6f, HintHeight = 16f, TaskGap = 10f, TaskRing = 18f, TaskTop = 6f, DotSize = 8f, TaskCheck = 10f;
    /// <summary>A colour change eases over this long (a chip lighting up, a segment, a badge).</summary>
    public const float BrushMs = 400f;

    // ── the planes ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A layer plane's head: its height and paddings, the badge, the gap; the lane's margins under it.</summary>
    public const float PlaneHeadH = 24f, PlaneHeadT = 10f, PlaneHeadL = 12f, PlaneHeadR = 14f, PlaneHeadB = 4f, Badge = 22f, PlaneGap = 10f,
        LaneMarginX = 16f, LaneMarginT = 4f, LaneMarginB = 12f, LaneCorner = 6f;
    /// <summary>The mix's head: its height and paddings, the chips' gap and their dot; the waveform's margins, its ruler, a bar's width.</summary>
    public const float MixHeadH = 22f, MixHeadT = 12f, MixHeadX = 16f, MixHeadB = 6f, ChipGap = 6f, ChipDot = 8f, ChipPadL = 7f, ChipPadR = 9f, ChipPadY = 3f,
        MixHeadGap = 12f, WaveMarginX = 16f, RulerH = 22f, RulerTick = 14f, BarWidth = 3f, BarShare = 0.6f, WaveSpare = 4f, MinHalf = 8f, MixHeadBlock = 44f,
        CutWidth = 1.5f, CutDash = 4f, CutLabelX = 8f, CutLabelY = 2f, PlayheadW = 2f, WashEdge = 1f, RulerLabelX = 4f, RulerLabelB = 2f;
    /// <summary>The waveform's outer bars' and the echo's opacity, the wash's and its edges'.</summary>
    public const float OuterAlpha = 0.42f, EchoAlpha = 0.85f, WashAlpha = 0.035f, WashEdgeAlpha = 0.07f;
    /// <summary>A take-apart part: its name's dot and gap, the centre line's opacity, the stroke, the envelope's gain and its half at most.</summary>
    public const float BandDot = 9f, BandGap = 8f, BandLineAlpha = 0.35f, BandStroke = 1f, BandGain = 2.3f, BandHalf = 0.48f;
    /// <summary>The focused lane: the handle, its inner dot, its hit box, the target ring, the tip; the nudge (ms, DIP).</summary>
    public const float Handle = 28f, HandleDot = 14f, HandleHit = 40f, Target = 38f, TipH = 26f, TipPadX = 10f, TipTimeDx = -34f, TipTimeDy = -54f,
        TipValueDx = 26f, TipValueDy = -13f, NudgeMs = 2600f, NudgeA = 6f, NudgeB = 4f, RingStroke = 2f, LaneAlpha = 0.03f, OffAlpha = 0.55f, HeldScale = 1.12f,
        TipW = 140f;
    /// <summary>The planes' motion (the concept's): their boxes, the 3D turn, their opacity; the lane's handle; the waveform's crossfade.</summary>
    public const float MoveMs = 900f, TurnMs = 1100f, FadeMs = 600f, HandleMs = 450f, WaveMs = 450f;
    /// <summary>The panels (songs, overlap, presets): their rise, the cards' gap, padding and inner gap, the wheel, the rows.</summary>
    public const float PanelRise = 10f, PanelMs = 550f, CardGap = 14f, CardPadX = 16f, CardPadY = 14f, CardInnerGap = 10f, WheelColumn = 286f,
        WheelSize = 252f, WheelPad = 8f, OverlapColumn = 360f, TickHeight = 14f, TickWidth = 2f, PillPadX = 8f, PillPadY = 2f, SquareSize = 32f,
        RowHeight = 38f, LastRowHeight = 46f, RowDot = 8f, RowName = 70f, ChipRowGap = 8f, OverlapValue = 140f, PanelTopSongs = 176f, PanelTopOverlap = 266f,
        PillMin = 64f, RowPadX = 16f, RowPadY = 6f, OverlapGap = 14f, WedgeGap = 0.012f, WheelOuter = 140f, WheelMid = 98f, WheelInner = 96f,
        WheelCore = 54f, WheelBox = 300f, WedgeStroke = 1.5f, WedgeLabel = 11f, WedgeTint = 0.28f, WedgeClash = 0.06f,
        WheelShare = 0.25f, OverlapShare = 0.32f;

    // ── the stage in each chapter (the concept's planeBox / mixBox, in its 1152 × 448 frame) ─────────────────────────────

    /// <summary>Where the mix's plane is, and its depth.</summary>
    public static (float Top, float Left, float W, float H, float Z) MixBox(MixLessonStage st, MixLessonPhase phase) => st switch
    {
        MixLessonStage.Apart or MixLessonStage.Build or MixLessonStage.Songs or MixLessonStage.Presets => (0f, 0f, FrameW, 160f, 0f),
        MixLessonStage.Overlap => (0f, 0f, FrameW, 250f, 0f),
        _ => (30f, 0f, FrameW, 330f, 0f),
    };

    /// <summary>Where a layer plane is in its role (deck <paramref name="d"/> places further back), its depth, opacity, scale and delay.</summary>
    public static (float Top, float Left, float W, float H, float Z, float Opacity, float Scale, float DelayMs) PlaneBox(MixLessonPlaneRole role, int j, int d, bool split)
        => role switch
        {
            MixLessonPlaneRole.Row => (178f + j * 54f, 0f, FrameW, 46f, 0f, 1f, 1f, j * 50f),
            MixLessonPlaneRole.Focus => (176f, 0f, FrameW, 214f, 0f, 1f, 1f, 0f),
            MixLessonPlaneRole.Deck => (404f - d * 9f, 18f * d, FrameW - 36f * d, 42f, 0f, 1f - d * 0.3f, 1f, 0f),
            MixLessonPlaneRole.Merged => (0f, 0f, FrameW, 160f, 0f, 0f, 0.97f, 0f),
            _ when split => (178f + j * 54f, 0f, FrameW, 46f, -400f, 0f, 1f, 0f),
            _ => (30f, 0f, FrameW, 300f, 0f, 0f, 0.97f, 0f),
        };

    /// <summary>The stage's box for a frame box: x scaled to the stage's width, y to its height.</summary>
    public static (float L, float T, float W, float H) Scale(float top, float left, float w, float h, float sw, float sh)
    {
        float kx = sw / FrameW, ky = sh / FrameH;
        return (left * kx, top * ky, w * kx, h * ky);
    }

    // ── the take-apart ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The deck's camera (deck units): its perspective distance (about a 42 degree field of view across the deck's frame) and the
    /// scene's turn (degrees): seen from above (rotateX) and from the left (rotateY), so the parts behind the sum climb away to the upper
    /// left and every receding edge converges.</summary>
    const float DeckPerspective = 1500f, TurnX = -24f, TurnY = 30f;
    /// <summary>The take-apart's planes (deck units): the sum's plate (its band under a top pad, the ruler under the band); a part's plate
    /// (a strip on the sum's band centre, the same width and time axis), the depth between parts, and the empty steps between the sum and
    /// the first part (the room the sum's cut name and the first part's waveform need).</summary>
    public const float SumW = 760f, SumH = 136f, SumBandT = 14f, SumRulerH = 22f, PartH = 60f, PartStepZ = 150f, PartGapSteps = 2f;
    /// <summary>The pivot: the band's centre on the sum (every part's centre line), so the mix turns on its side about its waveform.</summary>
    const float DeckOriginX = SumW / 2f, DeckOriginY = SumBandT + (SumH - SumBandT - SumRulerH) / 2f;
    /// <summary>The deck's margin in the stage, the names' gutter (DIP, unscaled: the names are words) and its gap to the card; the ruler's
    /// bar numbers' drop under the sum's bottom edge (they hang below it as an axis: a flat line of words cannot follow a turned edge, so
    /// inside the plate they would cross it) and the caption's gap under the sum, clear of them (DIP).</summary>
    public const float DeckMargin = 16f, LabelColumn = 190f, LabelGap = 10f, RulerDrop = 2f, CaptionGap = 26f;
    /// <summary>The take-apart's one move (the camera turning and the parts sliding back on one clock, out and back), the mix plane stepping
    /// aside for the sum and stepping back in, and the samples a label's track takes of its card's path.</summary>
    public const float CardMs = 1200f, StepAsideMs = 120f, StepBackMs = 240f, TrackSamples = 24f;
    /// <summary>The move's curve: a gentle ease-out (quadratic), so the camera sets off at once and settles softly. The Fluent decelerate
    /// curve does most of a turn in its first few frames and the Fluent standard curve in a few frames mid-way, and an even ease-in-out
    /// holds the scene flat for half the move: each reads as a snap or a stall. No overshoot.</summary>
    public const Easing TurnEase = Easing.EaseOut;
    /// <summary>The mix plane steps back in once the sum is home; the sum's head comes back as it lands (the ease-out has it most of the way
    /// home by half the move).</summary>
    public const float StepBackDelayMs = CardMs - StepBackMs, HeadBackDelayMs = CardMs / 2f;
    /// <summary>A part's plate, a pane of tinted glass: its fill's opacity (the concept's rgba(38,46,66,0.42)), its hue edge's and its top
    /// edge's sheen; its envelope's fill, its white edge (a 1 DIP rim) and its glow (a 3 DIP halo), both drawn as fills so a silent stretch
    /// draws nothing; the envelope's inset from the plate's top and bottom (its sides are the sum's waveform margin: one time axis).</summary>
    public const float CardFillAlpha = 0.42f, CardEdgeAlpha = 0.55f, CardSheenAlpha = 0.22f, CardEnvAlpha = 0.9f, CardEnvEdge = 0.35f, CardEnvRim = 1f,
        CardEnvGlow = 3f, CardEnvGlowAlpha = 0.14f, CardEnvPadY = 4f;
    /// <summary>Depth cues: the deepest part's loss of contrast against the nearest one's (its edge and envelope dim linearly with depth;
    /// its name by a share of that, so it stays easy to read), the least a name shrinks with its plate (its projected scale against the
    /// nearest part's), and the rails (the explode axis drawn from the sum's band corners back to the deepest part's): their opacity, faded in once
    /// the deck has landed and out at once when it folds.</summary>
    public const float DepthFade = 0.45f, LabelDepthShare = 0.6f, LabelMinScale = 0.85f, RailAlpha = 0.12f, RailInMs = 500f, RailOutMs = 150f;
    /// <summary>A part's name: its row's height and the note's line above it; it fades in once its card is most of the way out (a delay
    /// into the card's decelerating move, then a fade) and out quickly when the card folds.</summary>
    public const float LabelH = 20f, NoteH = 16f, LabelInDelayMs = 650f, LabelInMs = 420f, LabelOutMs = 220f;
    /// <summary>The sum's insides (deck units): its waveform's side margins and its spare above and below the bars.</summary>
    public const float SumWaveX = 16f, SumSpare = 4f;
    /// <summary>A label row's width (fixed, so a note appearing never resizes it).</summary>
    public const float LabelRowW = 420f;
    /// <summary>The parts.</summary>
    public const int Parts = 5;

    /// <summary>A take-apart plane (deck units): <paramref name="k"/> -1 the sum, 0..4 the parts, the nearest first. Every part lies on the
    /// sum's band centre line; only its depth differs, so the turn alone takes the mix apart and the turn back puts it together.</summary>
    public static (float Top, float Left, float W, float H, float Z) Card(int k) => k < 0
        ? (0f, 0f, SumW, SumH, 0f)
        : (DeckOriginY - PartH / 2f, 0f, SumW, PartH, -(PartGapSteps + k) * PartStepZ);

    /// <summary>How much of the nearest part's contrast a part keeps (1 for the nearest and the sum, 1 - <see cref="DepthFade"/> for the
    /// deepest).</summary>
    public static float Depth(int k) => k <= 0 ? 1f : 1f - DepthFade * k / (Parts - 1);

    /// <summary>The deck's camera for a plane at depth <paramref name="z"/>, at scale <paramref name="k"/> and offset (x, y): turned, or at
    /// rest (every point maps to itself through the same camera, so the whole scene turns between the two on one clock).</summary>
    static Space3D Camera(float k, float x, float y, float z, bool turned) => new()
    {
        Perspective = DeckPerspective * k, OriginX = x + DeckOriginX * k, OriginY = y + DeckOriginY * k,
        RotateX = turned ? TurnX : 0f, RotateY = turned ? TurnY : 0f, TranslateZ = turned ? z * k : 0f,
    };

    /// <summary>The deck's projected bounds at unit scale (every plane's corners) and the leftmost of the parts' left edges (where the gutter
    /// hangs); each part's name scale. Computed once: the camera is fixed.</summary>
    static readonly (float L, float T, float R, float B, float Gutter) s_bounds = Bounds();
    static readonly float[] s_labelScale = LabelScales();

    static (float L, float T, float R, float B, float Gutter) Bounds()
    {
        float l = float.MaxValue, t = float.MaxValue, r = float.MinValue, b = float.MinValue, g = float.MaxValue;
        for (int c = -1; c < Parts; c++)
        {
            var (top, left, w, h, z) = Card(c);
            var cam = Camera(1f, 0f, 0f, z, true);
            for (int i = 0; i < 4; i++)
            {
                var q = cam.Project(new Point2(left + (i is 1 or 2 ? w : 0f), top + (i >= 2 ? h : 0f)));
                l = MathF.Min(l, q.X); t = MathF.Min(t, q.Y); r = MathF.Max(r, q.X); b = MathF.Max(b, q.Y);
            }
            if (c >= 0) g = MathF.Min(g, cam.Project(new Point2(left, top + h / 2f)).X);
        }
        return (l, t, r, b, g);
    }

    /// <summary>The perspective divide d / (d - z) at a plane's left edge centre: how large that edge comes out.</summary>
    static float EdgeScale(int c)
    {
        var (top, left, _, h, z) = Card(c);
        var (_, _, sz) = Camera(1f, 0f, 0f, z, true).ToScene(new Point2(left, top + h / 2f));
        return DeckPerspective / (DeckPerspective - sz);
    }

    static float[] LabelScales()
    {
        var s = new float[Parts];
        float nearest = EdgeScale(0);
        for (int k = 0; k < Parts; k++) s[k] = MathF.Max(LabelMinScale, MathF.Min(1f, EdgeScale(k) / nearest));
        return s;
    }

    /// <summary>A part's name scale: the nearest part's name at full size, a deeper one shrinking with its plate, never below
    /// <see cref="LabelMinScale"/>.</summary>
    public static float LabelScale(int k) => k < 0 ? 1f : s_labelScale[Math.Min(k, Parts - 1)];

    /// <summary>The deck's uniform scale and its offset in a stage of <paramref name="sw"/> x <paramref name="sh"/>: the projected deck, the
    /// names' gutter and the sum's caption under it, fitted inside the margin and centred.</summary>
    public static (float K, float X, float Y) Fit(float sw, float sh)
    {
        var (l, t, r, b, g) = s_bounds;
        float side = LabelColumn + LabelGap, foot = CaptionGap + MixHeadH;
        float k = MathF.Min((sw - 2f * DeckMargin - side) / MathF.Max(1f, r - g), (sh - 2f * DeckMargin - foot) / MathF.Max(1f, b - t));
        k = MathF.Max(0.1f, MathF.Min(k, (sw - 2f * DeckMargin) / MathF.Max(1f, r - l)));
        float lead = MathF.Min(k * g - side, k * l);
        return (k, (sw - (k * r - lead)) / 2f - lead, (sh - foot - k * (b - t)) / 2f - k * t);
    }

    /// <summary>The camera at rest (every point maps to itself) with the take-apart's perspective and origin: where every plane lies while
    /// the mix is whole (the sum exactly under the mix's own plane, each part on its band), so the scene turns from it.</summary>
    public static Space3D Rest(float sw, float sh)
    {
        var (k, x, y) = Fit(sw, sh);
        return Camera(k, x, y, 0f, false);
    }

    /// <summary>A plane turned into the deck: its box in the stage and its space.</summary>
    public static (float L, float T, float W, float H, Space3D Space) Apart(int card, float sw, float sh)
    {
        var (top, left, w, h, z) = Card(card);
        var (k, x, y) = Fit(sw, sh);
        return (x + left * k, y + top * k, w * k, h * k, Camera(k, x, y, z, true));
    }

    /// <summary>A rounded rectangle as a path with a fixed verb stream (four lines, four cubics), so a plate can glide between boxes.</summary>
    public static PathData Plate(float l, float t, float w, float h, float r)
    {
        r = MathF.Max(0f, MathF.Min(r, MathF.Min(w, h) / 2f));
        float k = r * 0.5523f;
        var b = new FluentGpu.Render.PathBuilder();
        b.MoveTo(l + r, t);
        b.LineTo(l + w - r, t);
        b.CubicTo(l + w - r + k, t, l + w, t + r - k, l + w, t + r);
        b.LineTo(l + w, t + h - r);
        b.CubicTo(l + w, t + h - r + k, l + w - r + k, t + h, l + w - r, t + h);
        b.LineTo(l + r, t + h);
        b.CubicTo(l + r - k, t + h, l, t + h - r + k, l, t + h - r);
        b.LineTo(l, t + r);
        b.CubicTo(l, t + r - k, l + r - k, t, l + r, t);
        b.Close();
        return b.Finish(PathContentEpoch.Mint(), FillRule.NonZero);
    }
}
