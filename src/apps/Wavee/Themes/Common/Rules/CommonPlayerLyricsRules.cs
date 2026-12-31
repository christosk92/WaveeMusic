// ── Themes/Common/Rules/CommonPlayerLyricsRules.cs — the numbers of the players' lyrics ─────────────────────────────────────
//
// The lyrics panel of the full screen and the drawer of the mini player draw one set of rows (`CommonPlayerLyrics`). Everything about a row is a
// share of its type, so a line keeps its proportions from the mini player's 21 to a wall's 92.

using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

/// <summary>A theme's hand on the players' lyric rows.</summary>
/// <param name="Weight">The line's weight.</param>
/// <param name="Leading">A line's height over its type.</param>
/// <param name="Pad">The air above and below a line, over its type.</param>
/// <param name="Tracking">The letters' spacing (1/1000 em).</param>
/// <param name="Flat">Zune: the words fill with the accent as they are sung, on lines that neither glow, rise nor blur. Else the sung words are the
/// full ink over soft ones, with the halo and the lift of the side pane's.</param>
internal sealed record CommonPlayerLyricsLook(ushort Weight, float Leading, float Pad, float Tracking, bool Flat = false);

/// <summary>The constants of the players' lyrics.</summary>
internal static class CommonPlayerLyricsRules
{
    /// <summary>Classic's and WinUI's rows, and Zune's.</summary>
    public static readonly CommonPlayerLyricsLook Fluent = new(Weight: 600, Leading: 1.2f, Pad: 0.27f, Tracking: -14f),
        Zune = new(Weight: 300, Leading: 1.2f, Pad: 0.2f, Tracking: -28f, Flat: true);

    /// <summary>The type at scale 1: what the full screen's and the mini player's scales are written over (<c>Stage.Layout.LyricsTypeScale</c>).</summary>
    public const float BaseType = 36f;

    /// <summary>A row is a target, so it is never shorter than a finger.</summary>
    public const float LeastRow = 40f;

    /// <summary>Where the sung line stands: this share of the panel's height from its top, so more of what comes is on screen than of what
    /// was.</summary>
    public const float Band = 0.36f;

    /// <summary>The far lines soften, one step a line from the second one on; the next line stays sharp. Shares of the type.</summary>
    const float BlurStep = 0.012f;
    const int BlurFrom = 1, BlurSteps = 3;

    /// <summary>The second line (a translation, a romanization): its type and line over the lyric's, and the air above it.</summary>
    public const float SecondType = 0.55f, SecondLeading = 1.35f, SecondGap = 0.08f;

    /// <summary>Lyrics without times are read, not followed: a step smaller, at this much of the ink.</summary>
    public const float PlainType = 0.8f, PlainInk = 0.88f;

    /// <summary>A state line ("Nothing playing"), over the lyric's type, and its least size.</summary>
    public const float NoteType = 0.42f, NoteLeast = 14f, NoteLeading = 1.45f;

    /// <summary>The offline voice wraps at this many times its type; the air between its parts and before its button.</summary>
    public const float NoteMeasure = 26f, NoteGap = 4f, NoteButtonGap = 12f;

    /// <summary>"Resync" at the foot of the page: how far above it, how far it rises as it comes; its ring, the air inside it and at its ends, over its type.</summary>
    public const float PillFoot = 12f, PillRise = 8f, PillRing = 1.15f, PillGap = 0.6f, PillPad = 1f, PillHover = 0.1f;

    /// <summary>The loading bars' height over the type and their corner.</summary>
    public const float BarHeight = 0.72f, BarCorner = 6f;

    /// <summary>The rows' type and rhythm at the player's scale.</summary>
    public static Lyrics.RowMetrics Metrics(CommonPlayerLyricsLook look, float scale)
    {
        float size = MathF.Round(BaseType * scale), line = MathF.Round(size * look.Leading);
        float pad = MathF.Max(MathF.Round(size * look.Pad), MathF.Ceiling((LeastRow - line) / 2f));
        return new Lyrics.RowMetrics(size, line, pad, 0f, look.Weight);
    }

    /// <summary>The blur of a line <paramref name="distance"/> rows from the sung one, at full strength.</summary>
    public static float Sigma(int distance) => BaseType * BlurStep * Math.Clamp(distance - BlurFrom, 0, BlurSteps);
}
