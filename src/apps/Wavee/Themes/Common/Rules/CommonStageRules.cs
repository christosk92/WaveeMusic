// ── Themes/Common/Rules/CommonStageRules.cs — the numbers of the full-screen player's views ───────────────────────────
//
// Where the parts stand is `Stage.Layout`; what a theme says about them is its `StageStyle`; this is the rest: the sizes of what stands inside a
// part. A length named "units" is a multiple of the stage's unit (`Stage.Layout.U`), one named "em" of the type beside it, the rest is DIP.

using FluentGpu.Animation;
using FluentGpu.Foundation;
using Wavee.Theming;

namespace Wavee.Themes.Common;

internal static class CommonStageRules
{
    // ── motion ──────────────────────────────────────────────────────────────────�

    /// <summary>The controls go and come back (<see cref="Fade"/>), where they stand.</summary>
    public static readonly MotionTokenDef Fade = MotionTokenDef.Eased(350f, Easing.FluentStandard, ReducedMotionPolicy.KeepFade);

    /// <summary>A part comes or goes (a panel, a picture taking another's place).</summary>
    public static readonly MotionTokenDef Swap = MotionTokenDef.Eased(250f, Easing.FluentStandard, ReducedMotionPolicy.KeepFade);
    /// <summary>The dots stand at the row's other end on a narrow stage: they fade there (a declared swap), they do not run across the row.</summary>
    public static readonly EnterExit SideSwap = SwapFamilies.Declare("stage.side", CommonStageParts.Faded);

    /// <summary>The picture, the title and the panel go to their new places as a panel opens or closes.</summary>
    public const float GlideMs = 380f;
    public static readonly EasingSpec Glide = EasingSpec.CubicBezier(0.2f, 0.8f, 0.2f, 1f);

    /// <summary>A button answers the pointer; the underline runs out under a word; the ground takes the next cover's colour.</summary>
    public const float AnswerMs = 120f, UnderlineMs = 200f, GroundMs = 600f;

    // ── buttons and words ────────────────────────────────────────────────────────────�

    /// <summary>The picture in a button, and a disabled button's strength.</summary>
    public static readonly StageSize Glyph = new(1.3f, 16f, 32f);
    public const float DisabledAlpha = 0.36f;

    /// <summary>Between two words (units); the line under the chosen one: its height and corner, and how far its foot stands under the word's middle (em).</summary>
    public const float WordGap = 0.35f, UnderlineH = 3f, UnderlineCorner = 2f, UnderlineBelow = 1.05f;

    // ── the ground ─────────────────────────────────────────────────────────────────�

    /// <summary>The lit side: its middle and its reach (shares of the stage), and where it has gone out.</summary>
    public const float WashX = 0.28f, WashY = 0.34f, WashReachX = 0.95f, WashReachY = 1.10f, WashEnd = 0.78f;

    // ── the picture ─────────────────────────────────────────────────────────────────

    /// <summary>The shadow under a square picture (units) on a dark and on a light stage.</summary>
    public const float ShadowDrop = 1.6f, ShadowBlur = 4.4f, ShadowDark = 0.42f, ShadowLight = 0.22f;
    public static readonly ColorF ShadowInk = ColorF.FromRgba(0, 0, 0);

    /// <summary>A picture this small decodes its cover at half the size.</summary>
    public const float SmallPicture = 400f;
    public const int DecodeSmall = 512, DecodeLarge = 1024;

    /// <summary>A spectrum with the cover: the strip on its foot and the air over it (shares of the square). Over a photo it stands on the title: its
    /// height (a share of the stage's).</summary>
    public const float SpectrumStrip = 0.16f, SpectrumGap = 0.035f, PhotoStrip = 0.13f;

    /// <summary>An artist's photo: the shape Spotify's headers have, how far down its height the stage looks where it must cut (faces stand high), and
    /// the blur of the cover that stands in while the photo is looked up (sigma, and the size it is baked at).</summary>
    public const float PhotoRatio = 7f / 3f, PhotoFocusY = 0.3f, BehindBlur = 40f, BehindScale = 0.5f;

    /// <summary>A visualizer takes another's place, and finds its middle again beside a panel; one that has a place of its own runs out at its edges over this many
    /// units.</summary>
    public const float FaceMs = 550f, FaceScale = 0.97f, FaceEdge = 3f;

    /// <summary>The shades behind the words on a picture that fills the stage. At the foot: the ground rising to it, with a middle step, and
    /// clear at <see cref="FootClear"/> (shares of the height from the foot); taller where a panel stands under an upright picture. At the top: from its
    /// strength to clear.</summary>
    public const float FootMiddle = 0.20f, FootMiddleA = 0.74f, FootClear = 0.50f, TopA = 0.72f, TopClear = 0.17f;
    public const float UprightFull = 0.30f, UprightMiddle = 0.62f, UprightMiddleA = 0.80f, UprightClear = 0.80f;
    /// <summary>Under a panel beside such a picture: its strength at the panel, and how far before the panel it starts (units).</summary>
    public const float SideA = 0.78f, SideLead = 9f;

    /// <summary>The line being sung comes up from this far below; a translation under it: its distance and most lines; the veil under the lines reaches this far
    /// past them, all of it a fade (to the sides, where the title stands, less than one of its letters).</summary>
    public const float CaptionRise = 12f, CaptionUnderGap = 4f, VeilX = 110f, VeilY = 84f;
    public const int CaptionUnderLines = 2;

    // ── the title ─────────────────────────────────────────────────────────────────�

    /// <summary>Between the name and the artists (units); the note after them ("No lyrics for this song"): its size and the air before it (em).</summary>
    public const float ArtistGap = 0.3f, NoteSize = 0.8f, NoteGap = 0.7f;
    public const int TitleLines = 2;
    /// <summary>A name longer than its two lines hold: characters to a line of the block, by the type's width (a share of its size).</summary>
    public const float GlyphShare = 0.52f;
    /// <summary>A name that scrolls (the marquee setting): its pace (ems a second), the fade at its ends, and the room above and under a tight line for the letters that
    /// hang out of it (em).</summary>
    public const float MarqueeEms = 1.6f, MarqueeFade = 24f, LineOver = 0.16f;

    // ── the controls ────────────────────────────────────────────────────────────────

    /// <summary>Between the times and the line, between the five buttons in the middle and between the ones at the end (units; DIP on a narrow stage).</summary>
    public const float TimeGap = 1.1f, ClusterGap = 0.7f, EndGap = 0.5f, NarrowGap = 4f;
    /// <summary>The pictures in the middle buttons and on the play button.</summary>
    public static readonly StageSize ClusterGlyph = new(1.55f, 18f, 38f), PlayGlyph = new(1.9f, 20f, 46f);
    public const float PlayHover = 1.04f, PlayPress = 0.97f, PlayRingW = 2f;
    /// <summary>The device's name; the air around it and before it (em), and the most of the row it takes (units).</summary>
    public static readonly StageSize Device = new(1.05f, 14f, 24f);
    public const float DevicePad = 0.8f, DeviceGap = 0.6f, DeviceMax = 17f;
    /// <summary>The volume's line; it gives way where the row is tight, down to its least.</summary>
    public static readonly StageSize VolumeW = new(8f, 72f, 180f);
    public const float VolumeLeast = 36f;
    /// <summary>What the end of the row has left for that line, with <paramref name="beside"/> buttons before it: the play button keeps the middle.</summary>
    public static float VolumeRoom(Stage.Layout l, int beside) => (l.Dock.W - 4f * (l.B + ClusterGap * l.U) - l.PlaySize) / 2f - beside * (l.B + EndGap * l.U);
    /// <summary>A finger's reach: what a smaller target is widened to, and how far the time at the line's end reaches past its digits.</summary>
    public const float Reach = 40f, TimeReach = 5f;

    /// <summary>"Live": its dot and its word's frame.</summary>
    public const float LiveDot = 6f, LiveGap = 6f, LivePad = 6f;

    // ── the panels ──────────────────────────────────────────────────────────────────

    /// <summary>How far a list's plates reach past the text on both sides, a row's own air above and below, between a cover and its name, under a
    /// heading (list units).</summary>
    public const float RowBleed = 0.7f, RowPad = 0.5f, RowGap = 1.1f, HeadingGap = 0.7f;

    /// <summary>A list reaches this much further on the right: its scroll bar, once the pointer widens it, stands beside the rows' times, not on them.</summary>
    public const float BarLane = 4f;

    /// <summary>The heading inside the list of pictures and over its settings, as a share of a panel's.</summary>
    public const float GroupHead = 0.8f;
    public static readonly StageSize RowCover = new(3.9f, 40f, 88f);
    /// <summary>A list's covers and the tiles of the pictures take this share of the picture's corner.</summary>
    public const float RowCoverCorner = 0.5f, TileCorner = 0.6f;
    /// <summary>The lyrics fade out toward the panel's two ends (shares of its height).</summary>
    public const float LyricsFadeTop = 0.11f, LyricsFadeFoot = 0.16f;

    /// <summary>What plays next: a heading stands clear of the rows over it, the air around what is left and its line (units), between the words at its two ends;
    /// the row that brings more; the grip; the signs beside a name (a share of the second line's size); a name that is not known yet: its bars (units).</summary>
    public const float SectionGap = 1.2f, TailAir = 1f, TailRule = 1f, TailGap = 16f, MoreRow = 40f, Grip = 12f, RowSign = 0.95f;
    public const float UnknownH = 0.7f, UnknownName = 12f, UnknownArtist = 7f;
    /// <summary>A row comes in from below and leaves upward.</summary>
    public static readonly EnterExit RowEnter = new(Dy: 6f, Opacity: 0f, Active: true), RowExit = new(Dy: -4f, Opacity: 0f, Active: true);

    /// <summary>The artist: the air over a part, over its buttons and between two lines of it, beside a sign (units); the reading measure (em) and the lines' height;
    /// between two facts (em); the least height of a credit's row (list units); the least number of photos their size is counted by.</summary>
    public const float SectionTop = 1.8f, ActionTop = 1.1f, TextGap = 0.5f, SignGap = 0.6f, TextMeasure = 32f, TextLeading = 1.5f, FactGap = 1.4f, CreditRow = 2.4f;
    public const int NameLines = 2, PhotosLeast = 3;
    /// <summary>The disc of a verified artist (a share of the name's type) and the tick on it (a share of the disc).</summary>
    public const float BadgeSize = 0.44f, BadgeGlyph = 0.62f;
    /// <summary>Its buttons: height, type and the air at both ends (em); a city's line and its least share; another artist's picture.</summary>
    public static readonly StageSize ActionH = new(2.6f, 40f, 60f), ActionText = new(1.1f, 14f, 26f), FanSide = new(6f, 64f, 132f);
    public const float ActionPad = 1.1f, ShareBar = 4f, ShareLeast = 0.02f;

    /// <summary>The list of pictures: a tile's least width, the air between two and under a row's names (units), its shape, the outline of the chosen one (which
    /// also keeps the name off the picture) and the still in the middle of it.</summary>
    public static readonly StageSize TileW = new(9.4f, 92f, 220f);
    public const float TileGap = 1f, TileRowGap = 0.85f, TileRatio = 4f / 3f, TileOutline = 2f, TileOutlineGap = 2f, TileStill = 0.76f;
    /// <summary>A tile under the pointer for this long moves; the air kept around one brought into view; in the middle of a tile, a Canvas's still (its
    /// shape) and the sign on a video.</summary>
    public const float TileRestMs = 120f, TileInView = 12f, TileCanvas = 9f / 16f, TileSign = 0.3f;

    /// <summary>The settings under the list, for the picture that is chosen: the air over them and between two (units), their type, a row's least height and
    /// width, a line's length. They stay in view under the scrolling list while it keeps this many rows of tiles; else they are its end.</summary>
    public const float SettingsTop = 1f, SettingsBetween = 2.4f, SettingsRow = 40f, SettingsLeast = 230f, SettingsKeep = 2.1f;
    public static readonly StageSize SettingsText = new(1.05f, 14f, 24f), SettingsLine = new(9f, 110f, 200f);

    // ── the end of a video ───────────────────────────────────────────────────────────

    /// <summary>What comes next, over the last frame: how dark that is, the air around the card, between its picture and its words and over its buttons (units), the
    /// picture's size, its most of the room, its shape, the words' width (units), the line that runs out and the button's answer to the pointer.</summary>
    public const float EndVeil = 0.62f, EndPad = 1.2f, EndBetween = 1.6f, EndButtonsTop = 0.6f, EndShare = 0.44f, EndRatio = 16f / 9f, EndWords = 24f, EndLine = 4f, EndHover = 0.12f;
    public static readonly StageSize EndPicture = new(26f, 160f, 520f);

    // ── the menus ───────────────────────────────────────────────────────────────────

    /// <summary>A panel's settings: the sheet's width, its air, the air between it and its button, and a slider's length in it. Its rows are
    /// `CommonPlayerSettings`.</summary>
    public const float SheetW = 340f, SheetPad = 8f, SheetGap = 6f, SheetLine = 120f;
}
