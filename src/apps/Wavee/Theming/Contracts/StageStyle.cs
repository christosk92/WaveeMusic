// ── Theming/Contracts/StageStyle.cs — what a theme states about the full-screen player's look ──────────────────────────────
//
// The full-screen player is ONE set of views (Themes\Common\CommonStage*.cs) for every theme: the same parts in the same places, the same names.
// Where the parts stand is the theme's plan (`StagePlan`, a policy); what they look like is this record: the colours it makes of a cover, its
// corners, its voices of type and its progress line. A theme states nothing else, so a part can never be fixed in one theme and forgotten in
// another.
//
// SIZES FOLLOW THE STAGE. A voice's size is a `StageSize` in units of the stage (`Stage.Layout.U`), with a floor for the smallest window and a
// ceiling for a wall: no breakpoint, no step, and never an auto-fit (`MinSize`), so the type is as large as the theme says whatever the words.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;

namespace Wavee.Theming.Contracts;

/// <summary>One voice of the players' type: a role of the style, at a size that follows the stage.</summary>
public sealed record StageText
{
    /// <summary>The style's role it starts from (<c>R.Type</c>), asked on every build so a theme switch reaches it.</summary>
    public required Func<string, TextEl> Face { get; init; }

    public required StageSize Size { get; init; }

    /// <summary>The line's height over the size, the letter spacing (1/1000 em) and the weight.</summary>
    public float Leading { get; init; } = 1.3f;
    public float Tracking { get; init; }
    public ushort Weight { get; init; } = 400;

    /// <summary>The theme sets this voice in lower case.</summary>
    public bool Lower { get; init; }

    /// <summary>The line's height at the stage's <paramref name="unit"/>.</summary>
    public float LineAt(float unit, float scale = 1f) => MathF.Round(Size.At(unit) * scale) * Leading;

    /// <summary><paramref name="text"/> in this voice at the stage's <paramref name="unit"/>.</summary>
    public TextEl Set(string text, float unit, ColorF ink, float scale = 1f)
    {
        float size = MathF.Round(Size.At(unit) * scale);
        return Face(text) with
        {
            Size = size, LineHeight = size * Leading, LineStacking = LineStacking.BlockLineHeight, CharSpacing = Tracking, Weight = Weight, MinSize = 0f, Color = ink,
            Case = Lower ? TextCase.Lower : TextCase.AsWritten,
        };
    }

    /// <summary>The same on one line that ends in an ellipsis where its row has no more room.</summary>
    public TextEl One(string text, float unit, ColorF ink, float scale = 1f) => Set(text, unit, ink, scale) with
    {
        Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
    };
}

/// <summary>A theme's look of the full-screen player, and the colours of both players (<see cref="StyleKeys.Stage"/>).</summary>
public sealed record StageStyle
{
    /// <summary>The active theme's.</summary>
    public static StageStyle Active => ThemeHost.Registry.TryGetStyle(StyleKeys.Stage, out var style)
        ? style! : throw new InvalidOperationException("The active theme registers no StageStyle (StyleKeys.Stage)");

    // ── colours ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What the theme makes of a cover's set (null: the switch is off, or the cover has no grading) on a dark or a light player.</summary>
    public required Func<PlayerColours?, bool, PlayerColours> Colours { get; init; }

    /// <summary>The theme's own accent on a dark or a light player: where a cover has none that reads.</summary>
    public required Func<bool, ColorF> SystemAccent { get; init; }

    /// <summary>The ground is lit around the picture (<see cref="PlayerColours.Lit"/>); else it is flat.</summary>
    public bool Wash { get; init; } = true;

    /// <summary>A square picture casts a shadow.</summary>
    public bool Shadow { get; init; } = true;

    // ── corners (DIP) ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The picture's; a list's covers and the picture tiles take a share of it.</summary>
    public required float PictureCorner { get; init; }

    /// <summary>A button's, from the edge of its box (half of it is a round button).</summary>
    public required Func<float, float> ButtonCorner { get; init; }

    /// <summary>A list row's plate, and a panel's settings sheet.</summary>
    public required float RowCorner { get; init; }
    public required float SheetCorner { get; init; }

    /// <summary>A list's rows show their covers (a theme may let its reader hide them).</summary>
    public Func<bool> RowArt { get; init; } = static () => true;

    /// <summary>Up next ends with what was played before this song; a press plays it again.</summary>
    public bool PlayedBefore { get; init; }

    // ── type ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The words of the top row; the air on both sides of a word (em); the chosen one is underlined in the accent, else its ink alone
    /// tells it.</summary>
    public required StageText Word { get; init; }
    public required float WordPad { get; init; }
    public bool WordUnderline { get; init; } = true;

    /// <summary>The song's name: a voice for the name's own length (a short name stands larger).</summary>
    public required Func<string, StageText> Title { get; init; }

    /// <summary>The name runs on one line, off the edge of the screen; else it takes two lines at most and ends in an ellipsis.</summary>
    public bool TitleBleeds { get; init; }

    /// <summary>The artists' line, and where it stands: over the name in the accent, or under it.</summary>
    public required StageText Artist { get; init; }
    public bool ArtistAbove { get; init; }

    /// <summary>A panel's heading, the artist's name on top of the Artist panel, a list row's two lines, reading text and notes, the labels of the
    /// settings and the picture tiles.</summary>
    public required StageText Heading { get; init; }
    public required StageText Name { get; init; }
    public required StageText RowTitle { get; init; }
    public required StageText RowMeta { get; init; }
    public required StageText Text { get; init; }
    public required StageText Label { get; init; }

    // ── the controls ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The play button is a ring in the accent that fills under the pointer; else a filled disc.</summary>
    public bool PlayRing { get; init; }

    /// <summary>The progress line, and the sliders of both players (the volume, a picture's settings) in the same track and thumb.</summary>
    public required Func<PlayerSeekRequest, Element> SeekRail { get; init; }
    public required Func<PlayerColours, PlayerSliderLook> Sliders { get; init; }
}

/// <summary>The stock slider in a player's look: its colours and measures, and a handle of the theme's own shape where that is no disc.</summary>
public readonly record struct PlayerSliderLook(Slider.Style Style, TemplateParts? Parts = null);
