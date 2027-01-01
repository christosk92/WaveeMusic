// ── Themes/Common/Rules/CommonMiniRules.cs — the numbers of the mini player's views ──────────────────────────────────────
//
// Where the card, the picture and the drawer stand is the core's (`MiniPlayer.Rules`); what a theme says is its `MiniPlayerStyle` and its `StageStyle`; the
// controls and the lists both players have are set in the full screen's numbers (`CommonStageRules`) at the mini player's own unit. This is the rest, in DIP.

using FluentGpu.Animation;
using FluentGpu.Foundation;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

internal static class CommonMiniRules
{
    // ── motion ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One shape's parts give way to the next one's (a declared swap: they are rebuilt on purpose); the drawer comes over the picture.</summary>
    public static readonly EnterExit ShapeSwap = SwapFamilies.Declare("mini.shape", CommonStageParts.Faded);
    public static readonly MotionTokenDef Swap = MotionTokenDef.Eased(200f, Easing.FluentStandard, ReducedMotionPolicy.KeepFade);

    // ── the card ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The window's top edge, which sizes it: as high as Windows makes a sizing edge.</summary>
    public const float TopEdge = 8f;

    /// <summary>The air at the card's sides; between the picture and the column beside it, tighter in a strip; after a strip's last button.</summary>
    public const float Pad = 14f, Gap = 16f, StripGap = 12f, StripEnd = 4f;

    /// <summary>The picture in a button, on previous and next (heavy signs, so a size smaller), on the play button and on the tall column's larger one, and the
    /// cross that closes the options.</summary>
    public static readonly StageSize Glyph = new(0f, 16f, 16f), SkipGlyph = new(0f, 14f, 14f), PlayGlyph = new(0f, 18f, 18f), TallPlayGlyph = new(0f, 20f, 20f), CloseGlyph = new(0f, 12f, 12f);

    /// <summary>How far a row of buttons reaches past the text beside it, so the pictures in its end buttons, not their boxes, stand on the text's edges.</summary>
    public const float Hang = 12f;

    /// <summary>The air around the play button in the rows that are packed (the strip, the square).</summary>
    public const float PlayAir = 2f;

    /// <summary>A line of the names runs out under a fade this wide; between the times and the line.</summary>
    public const float NameFade = 18f, TimeGap = 10f;

    /// <summary>Which of the three buttons that can go a card has room for. As it gets narrow the previous button goes, then the heart, then next (and at last a
    /// strip's picture: <c>MiniPlayer.Rules</c>); the others always stay, and the options have what went.</summary>
    public readonly record struct Row(bool Save, bool Previous, bool Next)
    {
        public static readonly Row Whole = new(true, true, true);
    }

    public static Row StripOf(float width) => new(width >= 392f, width >= 440f, width >= 340f);

    /// <summary>A wide card's, by the width its row of buttons has.</summary>
    public static Row WideOf(float row, float play, float box) => new(row >= play + 4f * box, row >= play + 5f * box, true);

    /// <summary>The square's foot; its heart is on the picture.</summary>
    public static Row SquareOf(float width) => new(true, width >= 264f, true);

    /// <summary>The wide card: its names from the top and its row of buttons from the foot (in a theme whose picture has the card's height, by its larger type); the
    /// window's two buttons in the corner, on the name's line.</summary>
    public const float WideTop = 14f, WideFoot = 9f, WideFlushTop = 11f, WideFlushFoot = 8f, WideButtonsTop = 5f;

    /// <summary>The times stand between the names and the buttons where there is this much room; in a lower card the line runs along the card's foot instead, as a
    /// strip's does. In a higher one they stay near the buttons.</summary>
    public const float WideTimes = 36f;
    const float TimesLine = 22f, WideTimesAir = 19f;
    public static float WideUnderTimes(float room) => MathF.Min(MathF.Floor(0.5f * (room - TimesLine)), WideTimesAir);

    /// <summary>The square's foot: after its last button, between its names and its buttons.</summary>
    public const float FootEnd = 6f, FootGap = 8f;

    /// <summary>The tall column's rows: the air over and under them, between the names and the heart, the volume's air at both ends and what its handle keeps of it.
    /// A name in the poster's size stands closer to the picture.</summary>
    public const float TallTop = 12f, TallFoot = 8f, TallNameGap = 8f, VolumeStart = 2f, VolumeEnd = 8f, VolumeHang = 7f, TallBleedTop = 2f;

    // ── over the picture ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A button over the picture: its plate and the air to the next one (together a finger's reach), the first one's distance from the corner; the plate
    /// at rest (a saved song's heart reads on it over a white cover) and under the pointer, and what is written on it.</summary>
    public const float Plate = 34f, PlateGap = 6f, PlateInset = 7f, PlateA = 0.76f, PlateHotA = 0.88f;
    public static readonly ColorF PlateInk = ColorF.FromRgba(0, 0, 0), OnPlate = ColorF.FromRgba(255, 255, 255);

    /// <summary>A record player, a disc or a tape on a picture's box that has buttons in its corners: it stands under them, with this air at its sides and its foot
    /// (its own drawing leaves a little for its shadow).</summary>
    const float ObjectTop = 34f, ObjectSide = 10f, ObjectFoot = 2f;

    /// <summary>The side of an object in a picture's box, and how far from the box's top it stands.</summary>
    public static (float Side, float Top) ObjectIn(bool corners, float width, float height)
    {
        var (side, top, foot) = corners ? (ObjectSide, ObjectTop, ObjectFoot) : (0f, 0f, 0f);
        float s = MathF.Floor(MathF.Max(1f, MathF.Min(width - 2f * side, height - top - foot)));
        return (s, top + MathF.Floor((height - top - foot - s) / 2f));
    }

    /// <summary>A visualizer is laid out in steps of this and cut to its box, so a window that is dragged larger lays it out a few times, not once a step; in a box
    /// narrower than the second number it is drawn as on its tile in the list, with fewer parts.</summary>
    const float FaceStep = 24f, FaceFull = 200f;
    public static float FaceEdge(float edge) => MathF.Ceiling(edge / FaceStep) * FaceStep;
    public static bool FaceSmall(float width) => width < FaceFull;

    // ── the drawer ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Where the sung line stands (a share of the page) and the lyrics' fades at the page's two ends.</summary>
    public const float LyricsBand = 0.3f, LyricsFadeTop = 0.11f, LyricsFadeFoot = 0.16f;

    /// <summary>Over a picture the page starts under the buttons that stand there; the list's air under a card.</summary>
    public const float PageTop = 42f, ListTop = 2f;

    // ── the volume's mark ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>How long it stays after the last step, its air, its corner and its type.</summary>
    public const float HudMs = 900f, HudPadX = 14f, HudPadY = 8f, HudGap = 8f, HudText = 15f, HudGlyph = 16f, HudA = 0.72f;

    // ── the options ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The window of the options: its width and its air; the unit its words are set in; between two of its parts.</summary>
    public const float OptionsW = 336f, OptionsPad = 16f, OptionsTop = 14f, OptionsFoot = 12f, OptionsU = 9f, SectionGap = 14f, HeadGap = 8f;

    /// <summary>A heading's type and line; a label's.</summary>
    public const float HeadText = 14f, HeadLine = 20f, LabelText = 13f;

    /// <summary>Four pictures to a row, this far apart, and the air under a row's names; how many rows are in sight before the rest is scrolled to, and the least
    /// where the screen is low.</summary>
    public const int Cols = 4;
    public const float TileGap = 8f, TileRowGap = 8f, TileRows = 2.45f, TileRowsLeast = 1.3f;

    /// <summary>The switches' and the device's rows: their type, height and air.</summary>
    public const float RowText = 14f, RowH = 40f, RowPad = 10f;

    /// <summary>A shape's button: its height, the air under its name and between the drawing and the name; the drawing's line and corner, and the outline of the one
    /// the window has.</summary>
    public const float ShapeH = 62f, ShapeFoot = 6f, ShapeNameGap = 6f, ShapeLine = 1.6f, ShapeCorner = 2f, ShapeOutline = 2f;

    /// <summary>The four shapes drawn small.</summary>
    public static Size2 DrawingOf(MiniShape shape) => shape switch
    {
        MiniShape.Strip => new(34f, 8f), MiniShape.Wide => new(34f, 14f), MiniShape.Square => new(22f, 22f), _ => new(18f, 28f),
    };

    /// <summary>What the options take of a screen without their pictures, and the air they keep to its edges.</summary>
    public const float OptionsRest = 352f, ScreenAir = 24f;

    /// <summary>The height of the pictures' part: <see cref="TileRows"/> rows of <paramref name="row"/>. Fewer where the options have <paramref name="more"/> to
    /// show or little room: <paramref name="over"/> or under a low card (0 = they stand beside it), and beside the card, the <paramref name="screen"/>'s height,
    /// where that is too little for them.</summary>
    public static float TilesH(float row, float over, float screen, float more)
    {
        float rest = OptionsRest + more + ScreenAir, least = TileRowsLeast * row;
        float room = over >= rest + least ? over : screen;
        return MathF.Round(room <= 0f ? TileRows * row : Math.Clamp(room - rest, least, TileRows * row));
    }
}
