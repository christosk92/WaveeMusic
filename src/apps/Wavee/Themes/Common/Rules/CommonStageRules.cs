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

    /// <summary>A visualizer takes another's place, and finds its middle again beside a panel.</summary>
    public const float FaceMs = 550f, FaceScale = 0.97f;

    /// <summary>The shades behind the words on a picture that fills the stage. At the foot: the ground rising to it, with a middle step, and
    /// clear at <see cref="FootClear"/> (shares of the height from the foot); taller where a panel stands under an upright picture. At the top: from its
    /// strength to clear.</summary>
    public const float FootMiddle = 0.20f, FootMiddleA = 0.74f, FootClear = 0.50f, TopA = 0.72f, TopClear = 0.17f;
    public const float UprightFull = 0.30f, UprightMiddle = 0.62f, UprightMiddleA = 0.80f, UprightClear = 0.80f;
    /// <summary>Under a panel beside such a picture: its strength at the panel, and how far before the panel it starts (units).</summary>
    public const float SideA = 0.78f, SideLead = 9f;

    /// <summary>The line being sung comes up from this far below.</summary>
    public const float CaptionRise = 12f;

    /// <summary>A video left alone: the height of the progress on the window's edge.</summary>
    public const float HairH = 3f;

    // ── the title ─────────────────────────────────────────────────────────────────�

    /// <summary>Between the name and the artists (units); the note after them ("No lyrics for this song"): its size and the air before it (em).</summary>
    public const float ArtistGap = 0.3f, NoteSize = 0.8f, NoteGap = 0.7f;
    public const int TitleLines = 2;
    /// <summary>A name longer than its two lines hold: characters to a line of the block, by the type's width (a share of its size).</summary>
    public const float GlyphShare = 0.52f;
    /// <summary>A name that scrolls (the marquee setting): its pace (ems a second) and the fade at its ends.</summary>
    public const float MarqueeEms = 1.6f, MarqueeFade = 24f;

    // ── the controls ────────────────────────────────────────────────────────────────

    /// <summary>Between the times and the line, between the five buttons in the middle and between the ones at the end (units; DIP on a narrow stage).</summary>
    public const float TimeGap = 1.1f, ClusterGap = 0.7f, EndGap = 0.5f, NarrowGap = 4f;
    /// <summary>The pictures in the middle buttons and on the play button.</summary>
    public static readonly StageSize ClusterGlyph = new(1.55f, 18f, 38f), PlayGlyph = new(1.9f, 20f, 46f);
    public const float PlayHover = 1.04f, PlayPress = 0.97f, PlayRingW = 2f;
    /// <summary>The device's name; the air around it and before it (em), and the most of the row it takes (units).</summary>
    public static readonly StageSize Device = new(1.05f, 14f, 24f);
    public const float DevicePad = 0.8f, DeviceGap = 0.6f, DeviceMax = 17f;
    public static readonly StageSize VolumeW = new(8f, 72f, 180f);
    /// <summary>A finger's reach: what a smaller target is widened to.</summary>
    public const float Reach = 40f;

    /// <summary>"Live": its dot and its word's frame.</summary>
    public const float LiveDot = 6f, LiveGap = 6f, LivePad = 6f;

    // ── the panels ──────────────────────────────────────────────────────────────────

    /// <summary>How far a list's plates reach past the text on both sides, a row's own air above and below, between a cover and its name, under a
    /// heading (list units).</summary>
    public const float RowBleed = 0.7f, RowPad = 0.5f, RowGap = 1.1f, HeadingGap = 0.7f;
    public static readonly StageSize RowCover = new(3.9f, 44f, 88f);
    /// <summary>A list's covers and the tiles of the pictures take this share of the picture's corner.</summary>
    public const float RowCoverCorner = 0.5f, TileCorner = 0.6f;
    /// <summary>The lyrics fade out toward the panel's two ends (shares of its height).</summary>
    public const float LyricsFadeTop = 0.11f, LyricsFadeFoot = 0.16f;

    /// <summary>The list of pictures: a tile's least width, the air between two, its shape, its name's distance (em), the outline of the chosen one and
    /// the still in the middle of it.</summary>
    public static readonly StageSize TileW = new(9.4f, 92f, 220f);
    public const float TileGap = 1f, TileRatio = 4f / 3f, TileNameGap = 0.4f, TileOutline = 2f, TileOutlineGap = 2f, TileStill = 0.76f;
    /// <summary>A tile under the pointer for this long moves; the air kept around one brought into view; in the middle of a tile, a Canvas's still (its
    /// shape) and the sign on a video.</summary>
    public const float TileRestMs = 120f, TileInView = 12f, TileCanvas = 9f / 16f, TileSign = 0.3f;

    /// <summary>The settings under the list, for the picture that is chosen: the air over them and between two (units), their type, a row's least height and
    /// width, a line's length. They stay in view under the scrolling list while it keeps this many rows of tiles; else they are its end.</summary>
    public const float SettingsTop = 1f, SettingsBetween = 2.4f, SettingsRow = 40f, SettingsLeast = 230f, SettingsKeep = 2.1f;
    public static readonly StageSize SettingsText = new(1.05f, 14f, 24f), SettingsLine = new(9f, 110f, 200f);

    // ── the menus ───────────────────────────────────────────────────────────────────

    /// <summary>A panel's settings: the sheet's width, its air, the air between it and its button, and a slider's length in it. Its rows are
    /// `CommonPlayerSettings`.</summary>
    public const float SheetW = 340f, SheetPad = 8f, SheetGap = 6f, SheetLine = 120f;
}
