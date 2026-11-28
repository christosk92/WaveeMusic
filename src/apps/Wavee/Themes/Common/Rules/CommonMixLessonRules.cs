// ── Themes/Common/Rules/CommonMixLessonRules.cs — the Learn Mix dialog's fixed numbers and its stage geometry (#48 Mix) ───────────────
//
// Each theme's look (`MixLessonLook`, built in its Rules) brings its type, its controls and its plates; these are the dialog's own measures
// (the concept's, learn-mix-v4/concept.dc.html) and the STAGE: where each plane sits in each chapter, in the concept's 1152 × 448 frame,
// scaled to the stage the dialog has, and the take-apart's turn in 3D.
//
// THE TAKE-APART. The concept turns its scene (perspective 1700 from 50% 30%; rotateX 16°, rotateY −32°, translateX −20, scale 0.9 about
// the stage's centre): the sum in front (238, 140, 760 × 196, z 210), the five parts behind it as one cascading deck on the scene's own
// plane (196 − 38k, 150 + 10k, 760 × 158, z 0). The approved page drew the parts inside a plain wrapper, which flattens their own depths
// (110 − 96k in its markup) onto the wrapper's plane: that flat deck of broad cards, each name showing above the card in front, is what the
// owner approved, so the parts share depth 0 and are painted in that markup's order (Rules: PartsHighestOnTop). Those cards are paths drawn through the engine's camera (PathEl.Space), the whole
// scene scaled uniformly to the stage (never a squashed card). The engine's camera has one origin for its perspective and its turn, so the
// concept's two (50% 30% and the centre) become a fixed shift of the cards and of their depth (`Apart`), exact to the pixel. Their names are
// 2D labels that follow each card's projected corner frame by frame. The mix's own plane (words and controls) steps aside for the sum.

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
    /// <summary>A take-apart card: its head's paddings and dot, the envelope's margins, the centre line's opacity, the stroke, the gain, the glow.</summary>
    public const float BandHeadT = 10f, BandHeadX = 14f, BandDot = 9f, BandGap = 8f, BandMarginT = 4f, BandMarginB = 10f,
        BandLineAlpha = 0.35f, BandStroke = 1f, BandGain = 2.3f, BandHeadH = 20f, BandHalf = 0.48f,
        BandGlow = 6f, BandGlowAlpha = 0.12f;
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

    /// <summary>The concept's camera and scene: perspective 1700 seen from 50% 30%; the scene turned rotateX 16°, rotateY −32°, shifted
    /// −20 along x and scaled 0.9 about its centre.</summary>
    const float Perspective = 1700f, ViewY = 0.3f, TurnX = 16f, TurnY = -32f, TurnShiftX = -20f, SceneScale = 0.9f;
    /// <summary>The take-apart's cards (the frame's numbers): the sum's box and depth; the parts' first box, their steps up and right, their
    /// size and their one shared depth (the scene's plane).</summary>
    public const float SumTop = 238f, SumLeft = 140f, SumW = 760f, SumH = 196f, SumZ = 210f, CardTop = 196f, CardStepY = 38f, CardLeft = 150f,
        CardStepX = 10f, CardW = 760f, CardH = 158f, CardZ = 0f;
    /// <summary>A card's one move (out and back), the stagger between cards, the mix plane stepping aside for the sum and stepping back in,
    /// and the samples a label's track takes of its card's path.</summary>
    public const float CardMs = 1150f, CardStaggerMs = 130f, StepAsideMs = 120f, StepBackMs = 240f, TrackSamples = 24f;
    /// <summary>The mix plane steps back in once the last card is home: the stagger of the five parts, then the sum's move.</summary>
    public const float StepBackDelayMs = 5f * CardStaggerMs + CardMs - StepBackMs;
    /// <summary>A card's plate: its fill's opacity (the concept's rgba(38,46,66,0.42)) and its hue edge's; its envelope's fill, its white edge, and its inset from the card's sides (the glow stays on the card).</summary>
    public const float CardFillAlpha = 0.42f, CardEdgeAlpha = 0.4f, CardEnvAlpha = 0.9f, CardEnvEdge = 0.35f, CardEnvInset = 4f;
    /// <summary>The sum's insides (frame units): its head's paddings and height, its waveform's side margins and the ruler under it.</summary>
    public const float SumHeadT = 12f, SumHeadX = 16f, SumHeadB = 6f, SumWaveX = 16f, SumRulerH = 22f, SumSpare = 4f;
    /// <summary>The parts' paint order on their one plane: true paints the highest (the echo) last, as the approved page's markup order did
    /// (each lower name shows through the translucent card above it); false would paint it first (every name in the clear).</summary>
    public const bool PartsHighestOnTop = true;
    /// <summary>A label row's width (fixed, so a note appearing never resizes it).</summary>
    public const float LabelRowW = 420f;
    /// <summary>The scene's least scale at which the sum's head still carries the pair after its name.</summary>
    public const float SumSubMinScale = 0.9f;

    /// <summary>The scene's uniform scale and its offset in a stage of <paramref name="sw"/> × <paramref name="sh"/>: the frame fitted and
    /// centred.</summary>
    public static (float K, float X, float Y) Fit(float sw, float sh)
    {
        float k = MathF.Min(sw / FrameW, sh / FrameH);
        return (k, (sw - FrameW * k) / 2f, (sh - FrameH * k) / 2f);
    }

    /// <summary>A take-apart card (frame units): <paramref name="k"/> −1 the sum, 0..4 the parts, the lowest first (all on one plane).</summary>
    public static (float Top, float Left, float W, float H, float Z) Card(int k) => k < 0
        ? (SumTop, SumLeft, SumW, SumH, SumZ)
        : (CardTop - CardStepY * k, CardLeft + CardStepX * k, CardW, CardH, CardZ);

    /// <summary>The camera at rest (every point maps to itself) with the take-apart's perspective and origin, so a card glides from it.</summary>
    public static Space3D Rest(float sw, float sh)
    {
        var (k, ox, oy) = Fit(sw, sh);
        return new Space3D { Perspective = Perspective * k, OriginX = ox + FrameW / 2f * k, OriginY = oy + FrameH * ViewY * k };
    }

    /// <summary>A card turned into the scene: its box in the stage (shifted so the engine's one origin draws the concept's two) and its
    /// space. Exact: the concept's perspective-origin (50% 30%) and transform-origin (the centre) differ by d = (0, 0.2 · 448); the engine
    /// turns about the perspective origin, so the turn's pre-image of d (and the −20 shift) moves the box and its depth.</summary>
    public static (float L, float T, float W, float H, Space3D Space) Apart(int card, float sw, float sh)
    {
        var (top, left, w, h, z) = Card(card);
        var (k, ox, oy) = Fit(sw, sh);
        float d = (0.5f - ViewY) * FrameH * k;
        float rx = TurnX * (MathF.PI / 180f), ry = TurnY * (MathF.PI / 180f);
        float sx = MathF.Sin(rx), cx = MathF.Cos(rx), sy = MathF.Sin(ry), cy = MathF.Cos(ry);
        // (RX · RY)⁻¹ (0, d, 0): undo rotateX, then rotateY.
        float wx = sy * sx * d, wy = cx * d, wz = -cy * sx * d;
        float dx = (TurnShiftX * k + wx) / SceneScale, dy = -d + wy / SceneScale;
        var space = Rest(sw, sh) with { RotateX = TurnX, RotateY = TurnY, Scale = SceneScale, TranslateZ = z * k + wz };
        return (ox + left * k + dx, oy + top * k + dy, w * k, h * k, space);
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
