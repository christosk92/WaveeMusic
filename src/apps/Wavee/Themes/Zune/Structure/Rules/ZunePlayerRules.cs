// ── Themes/Zune/Structure/Rules/ZunePlayerRules.cs — Zune's hand on the full-screen and the mini player ─────────────────────────────
//
// The same parts as in the other themes in Zune's own look: black or white, one pink, thin lowercase type, no corners. The song's name is the poster: it
// runs off the edge of the screen and is never made smaller to fit, and the artist stands over it in the accent. A cover colours the accent alone, and only
// while its switch is on.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.Zune;

internal static class ZunePlayerRules
{
    /// <summary>A hairline; its thumb is there under the pointer, while it is dragged and with the keyboard's focus.</summary>
    static readonly PlayerRailLook s_rail = new() { Track = 2f, Corner = 0f, Thumb = 10f, ThumbFill = static colours => colours.Ink, ThumbOnHot = true };

    /// <summary>The song's name, whatever its length.</summary>
    static readonly StageText s_title = Light(11.6f, 60f, 330f, -55f) with { Leading = 1.06f };

    public static readonly StageStyle Stage = new()
    {
        Colours = static (cover, dark) => cover is { } song ? Plain(dark).With(song.Accent) : Plain(dark),
        SystemAccent = CommonPlayerLook.Accent,
        Wash = false, Shadow = false,
        PictureCorner = 0f, ButtonCorner = static _ => 0f, RowCorner = 0f, SheetCorner = 0f,
        PlayRing = true,
        SeekRail = static request => CommonPlayerRail.Draw(request, s_rail),
        Sliders = static colours => CommonPlayerControls.Slide(in colours, s_rail with { ThumbOnHot = false }),

        Word = Light(2.15f, 19f, 52f, -20f), WordPad = 0.38f, WordUnderline = false,
        Title = static _ => s_title, TitleBleeds = true, PlayedBefore = true,
        Artist = new StageText { Face = Body, Size = new(1.45f, 15f, 36f), Weight = 600 }, ArtistAbove = true,
        Heading = Light(1.7f, 18f, 40f, -35f),
        Name = Light(4.2f, 30f, 120f, -35f) with { Leading = 1.08f },
        RowTitle = new StageText { Face = Body, Size = new(1.24f, 15f, 30f) },
        RowMeta = new StageText { Face = Body, Size = new(1.02f, 13f, 24f) },
        Text = new StageText { Face = Body, Size = new(1.15f, 14f, 28f), Leading = 1.5f },
        Label = new StageText { Face = Body, Size = new(1.02f, 13f, 24f), Lower = true },
    };

    /// <summary>The song's name in the mini player's four shapes (its size and its line, DIP).</summary>
    static readonly StageText s_miniStrip = Name(26f, 29f, -40f), s_miniWide = Name(34f, 37f, -40f), s_miniSquare = Name(28f, 31f, -40f), s_miniTall = Name(46f, 51f, -55f);

    /// <summary>The mini player: covers to the edge of the window, a large thin name that runs off the tall column, the artist in the accent.</summary>
    public static readonly MiniPlayerStyle Mini = new()
    {
        Ground = static colours => colours.Dark ? ColorF.FromRgba(12, 12, 12) : ColorF.FromRgba(255, 255, 255),
        PictureGround = static colours => colours.Dark ? ColorF.FromRgba(28, 28, 28) : ColorF.FromRgba(237, 237, 237),
        Flush = true, Foot = 72f,
        Title = static shape => shape switch { MiniShape.Strip => s_miniStrip, MiniShape.Wide => s_miniWide, MiniShape.Square => s_miniSquare, _ => s_miniTall }, TitleBleeds = true,
        Artist = new StageText { Face = Body, Size = new(0f, 13f, 13f), Leading = 18f / 13f, Weight = 600 }, ArtistAccent = true,
        Lyrics = 25f,
        ArtColourSlot = 2, ArtColourDefault = false,
    };

    static StageText Name(float size, float line, float tracking) => Light(0f, size, size, tracking) with { Leading = line / size };

    /// <summary>Black or white and the one accent; the tiles of pictures are the grey between them.</summary>
    static PlayerColours Plain(bool dark) => CommonPlayerLook.Plain(dark) with
    {
        Ground = dark ? ColorF.FromRgba(0, 0, 0) : ColorF.FromRgba(255, 255, 255), Lit = dark ? ColorF.FromRgba(46, 46, 46) : ColorF.FromRgba(224, 224, 224),
    };

    /// <summary>The display face at 300 in lower case.</summary>
    static StageText Light(float units, float least, float most, float tracking) => new()
    {
        Face = static text => R.Type.NowPlayingDisplay(text), Size = new(units, least, most), Leading = 1.2f, Weight = 300, Tracking = tracking, Lower = true,
    };

    static TextEl Body(string text) => R.Type.TrackTitle(text);
}
