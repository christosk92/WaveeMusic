// ── Themes/Common/Rules/CommonPlayerLook.cs — the look Classic and WinUI share in the full screen and the mini player ───────────────────
//
// Classic and WinUI wear ONE look in both players: the same parts, sizes, voices and colours. What is their own is what they hand in: their corners and
// their progress line (Classic's wave, WinUI's ring). Zune states a look of its own (`ZunePlayerRules`) for the same parts.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming.Contracts;

using AccentRamp = FluentGpu.Dsl.AccentRamp;

namespace Wavee.Themes.Common;

internal static class CommonPlayerLook
{
    /// <summary>The look, with a theme's corners (a picture's; a button's from its box; a list row's; a menu's) and its progress line.</summary>
    /// <param name="sliders">The volume and the settings' sliders take the track and the thumb of this.</param>
    public static StageStyle Fluent(float picture, Func<float, float> button, float row, float sheet, Func<PlayerSeekRequest, Element> rail, PlayerRailLook sliders) => new()
    {
        Colours = static (cover, dark) => cover ?? Plain(dark),
        SystemAccent = Accent,
        PictureCorner = picture, ButtonCorner = button, RowCorner = row, SheetCorner = sheet,
        SeekRail = rail,
        Sliders = colours => CommonPlayerControls.Slide(in colours, sliders),

        Word = new StageText { Face = Body, Size = new(1.18f, 15f, 28f), Weight = 600 },
        WordPad = 0.7f,
        Title = static name => name.Length < ShortName ? s_short : name.Length < LongName ? s_middle : s_long,
        Artist = new StageText { Face = Body, Size = new(1.45f, 15f, 36f) },
        Heading = new StageText { Face = Display, Size = new(1.7f, 18f, 40f), Leading = 1.2f, Weight = 600, Tracking = -10f },
        Name = new StageText { Face = Display, Size = new(2.9f, 24f, 76f), Leading = 1.08f, Weight = 600, Tracking = -20f },
        RowTitle = new StageText { Face = Body, Size = new(1.24f, 15f, 30f), Weight = 600 },
        RowMeta = new StageText { Face = Body, Size = new(1.02f, 13f, 24f) },
        Text = new StageText { Face = Body, Size = new(1.15f, 14f, 28f), Leading = 1.5f },
        Label = new StageText { Face = Body, Size = new(1.02f, 13f, 24f) },
    };

    /// <summary>The mini player's look, the same in both themes but for the picture's corner. A theme that lets its window's backdrop through says how much.</summary>
    /// <param name="slot">The theme's slot in the stored choices of "Colour from the cover": on until the user turns it off.</param>
    public static MiniPlayerStyle FluentMini(float picture, int slot) => new()
    {
        PictureCorner = picture, Foot = 68f, FootAlpha = 0.94f, PlateCorner = 17f,
        Title = static shape => shape == MiniShape.Tall ? s_miniTall : s_mini, Artist = s_miniArtist, Lyrics = 21f,
        ArtColourSlot = slot, ArtColourDefault = true,
    };

    static readonly StageText s_mini = Fixed(15f, 20f, 600), s_miniTall = Fixed(17f, 23f, 600), s_miniArtist = Fixed(13f, 18f, 400);

    /// <summary>A voice of one size: the mini player's type does not follow its window.</summary>
    static StageText Fixed(float size, float line, ushort weight) => new() { Face = Body, Size = new(0f, size, size), Leading = line / size, Weight = weight };

    // ── type ─────────────────────────────────────────────────────────────

    /// <summary>A name shorter than this stands largest, one shorter than that a step smaller, a longer one smaller again.</summary>
    const int ShortName = 13, LongName = 20;

    static readonly StageText s_short = Name(3.9f), s_middle = Name(3.2f), s_long = Name(2.6f);

    static StageText Name(float units) => new() { Face = Display, Size = new(units, 23f, 110f), Leading = 1.08f, Weight = 600, Tracking = -22f };

    static TextEl Display(string text) => R.Type.NowPlayingDisplay(text);
    static TextEl Body(string text) => R.Type.TrackTitle(text);

    // ── colours ───────────────────────────────────────────────────────────

    /// <summary>The set without a cover: the theme's own ground, ink and accent on that side (so a palette the user chose for the theme holds here
    /// too).</summary>
    public static PlayerColours Plain(bool dark)
    {
        var tokens = dark ? Tok.Definition.Dark : Tok.Definition.Light;
        ColorF ground = tokens.FillSolidBase with { A = 1f }, accent = Accent(dark);
        return new PlayerColours(ground, tokens.FillSolidTertiary with { A = 1f }, ColorContrast.Over(tokens.TextPrimary, ground), accent, ColorContrast.PickContrast(accent), dark);
    }

    /// <summary>The theme's accent on a dark or a light ground, whichever of the two the app shows: a video makes the full screen dark in a light app.</summary>
    public static ColorF Accent(bool dark)
    {
        if (dark == !R.IsLight) return Tok.AccentDefault;
        var theme = Tok.Definition;
        return theme.Accent == AccentRamp.FluentDefault ? (dark ? theme.Dark : theme.Light).AccentDefault : dark ? theme.Accent.Light2 : theme.Accent.Dark1;
    }
}
