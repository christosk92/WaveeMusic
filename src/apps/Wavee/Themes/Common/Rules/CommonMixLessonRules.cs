// ── Themes/Common/Rules/CommonMixLessonRules.cs — the Learn Mix dialog's fixed numbers and its stage geometry (#48 Mix) ───────────────
//
// Each theme's look (`MixLessonLook`, built in its Rules) brings its type, its controls and its plates; these are the dialog's own measures
// (the concept's, learn-mix-v4/concept.dc.html) and the STAGE: where each plane sits in each chapter, in the concept's 1152 × 448 frame,
// scaled to the stage the dialog has, and the take-apart's turn in 3D.
//
// THE TURN. The concept turns the scene (rotateX 16°, rotateY −32°, scale 0.9, perspective 1700) and pushes each plane along depth. The
// take-apart's part planes are paths, drawn through the engine's camera (PathEl.Space: `Space`), so they are truly projected and glide
// in and out of depth. The mix's plane carries text and controls, which a projected path cannot: it takes the same camera's quad as a 2D
// affine (`Turn`: translate · rotate · scale · rotate on two nested boxes), which for one plane at this distance matches the projection.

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
        SegmentLabelGap = 6f, TitleGap = 2f, CloseSize = 40f, HeadH = 72f;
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
        MixHeadGap = 12f, WaveMarginX = 16f, RulerH = 22f, RulerTick = 14f, BarWidth = 3f, WaveSpare = 4f, MinHalf = 8f, MixHeadBlock = 44f,
        CutWidth = 1.5f, CutDash = 4f, CutLabelX = 8f, CutLabelY = 2f, PlayheadW = 2f, WashEdge = 1f, RulerLabelX = 4f, RulerLabelB = 2f;
    /// <summary>The waveform's outer bars' and the echo's opacity, the wash's and its edges', a lit chip's dot, an unlit one's.</summary>
    public const float OuterAlpha = 0.42f, EchoAlpha = 0.85f, WashAlpha = 0.035f, WashEdgeAlpha = 0.07f, ChipOff = 0.55f;
    /// <summary>A take-apart band: its head's paddings and dot, the band's margins, its fill's opacity, the centre line's.</summary>
    public const float BandHeadT = 10f, BandHeadX = 14f, BandDot = 9f, BandGap = 8f, BandMarginT = 4f, BandMarginB = 10f, BandFillAlpha = 0.9f,
        BandLineAlpha = 0.35f, BandEdgeAlpha = 0.4f, BandPlateAlpha = 0.42f, BandStroke = 1f, BandGain = 2.3f, BandHeadH = 20f, BandHalf = 0.48f;
    /// <summary>The focused lane: the handle, its inner dot, its hit box, the target ring, the tip; the nudge (ms, DIP).</summary>
    public const float Handle = 28f, HandleDot = 14f, HandleHit = 40f, Target = 38f, TipH = 26f, TipPadX = 10f, TipTimeDx = -34f, TipTimeDy = -54f,
        TipValueDx = 26f, TipValueDy = -13f, NudgeMs = 2600f, NudgeA = 6f, NudgeB = 4f, RingStroke = 2f, LaneAlpha = 0.03f, OffAlpha = 0.55f, HeldScale = 1.12f,
        TipW = 140f;
    /// <summary>The planes' motion (the concept's): their boxes, the 3D turn, their opacity; the lane's handle; the waveform's crossfade.</summary>
    public const float MoveMs = 900f, TurnMs = 1100f, SceneMs = 1200f, FadeMs = 600f, HandleMs = 450f, WaveMs = 450f;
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
        MixLessonStage.Apart when phase != MixLessonPhase.Flat => (238f, 140f, 760f, 196f, 210f),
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

    /// <summary>A take-apart band (k: 0 nearest): split, the cascade along depth; else folded onto the mix's plane, gone.</summary>
    public static (float Top, float Left, float W, float H, float Z, float Opacity, float DelayMs) BandBox(int k, bool split, MixLessonStage st, MixLessonPhase phase)
    {
        if (split) return (196f - k * 38f, 150f + k * 10f, 760f, 158f, 110f - k * 96f, 1f, 160f + k * 130f);
        var m = MixBox(st, phase);
        return (m.Top, m.Left, m.W, m.H, 0f, 0f, 0f);
    }

    /// <summary>The stage's box for a frame box: x scaled to the stage's width, y to its height.</summary>
    public static (float L, float T, float W, float H) Scale(float top, float left, float w, float h, float sw, float sh)
    {
        float kx = sw / FrameW, ky = sh / FrameH;
        return (left * kx, top * ky, w * kx, h * ky);
    }

    // ── the turn ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The concept's camera and scene: perspective 1700, the scene turned rotateX 16°, rotateY −32° and scaled 0.9.</summary>
    const float Perspective = 1700f, TurnX = 16f, TurnY = -32f, SceneScale = 0.9f;

    /// <summary>The stage's camera at rest (every point maps to itself), its origin the stage's centre.</summary>
    public static Space3D Camera(float sw, float sh) => new() { Perspective = Perspective, OriginX = sw / 2f, OriginY = sh / 2f };

    /// <summary>A plane's place in the scene: turned and pushed to depth <paramref name="z"/> while the mix is split, at rest otherwise.</summary>
    public static Space3D Space(bool split, float z, float sw, float sh)
        => split ? Camera(sw, sh) with { RotateX = TurnX, RotateY = TurnY, Scale = SceneScale, TranslateZ = z } : Camera(sw, sh);

    /// <summary>A box's turn as two poses about its centre (outer: translate · rotate · scale, inner: rotate), fitted to the quad the camera
    /// projects it to (the planes that carry text and controls, which a projected path cannot); at rest when flat.</summary>
    public static (MixPose Outer, MixPose Inner) Turn(float l, float t, float w, float h, float z, bool split, float sw, float sh, float opacity)
    {
        if (!split || w <= 1f || h <= 1f) return (MixPose.Rest with { Opacity = opacity }, MixPose.Rest);
        var sp = Space(true, z, sw, sh);
        var p0 = sp.Project(new Point2(l, t));
        var p1 = sp.Project(new Point2(l + w, t));
        var p2 = sp.Project(new Point2(l, t + h));
        // The linear part (column vectors) [[m00, m01], [m10, m11]] as R(α) · diag(s1, s2) · R(β), from its SVD.
        float m00 = (p1.X - p0.X) / w, m10 = (p1.Y - p0.Y) / w, m01 = (p2.X - p0.X) / h, m11 = (p2.Y - p0.Y) / h;
        float e = (m00 + m11) / 2f, f = (m00 - m11) / 2f, g = (m10 + m01) / 2f, hh = (m10 - m01) / 2f;
        float q = MathF.Sqrt(e * e + hh * hh), r = MathF.Sqrt(f * f + g * g);
        float a1 = MathF.Atan2(g, f), a2 = MathF.Atan2(hh, e);
        float alpha = (a2 + a1) / 2f, beta = (a2 - a1) / 2f;
        // The box's centre lands where the quad's centre is (the poses pivot on the box's own centre).
        float cx = p0.X + m00 * w / 2f + m01 * h / 2f, cy = p0.Y + m10 * w / 2f + m11 * h / 2f;
        float deg = 180f / MathF.PI;
        return (new MixPose(cx - (l + w / 2f), cy - (t + h / 2f), alpha * deg, q + r, q - r, opacity), new MixPose(0f, 0f, beta * deg, 1f, 1f, 1f));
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
