// ── Themes/Common/Rules/CommonShowEpisodesRules.cs — the numbers of the library's plain episode list (Library > Podcasts, a picked show) ───────────

namespace Wavee.Themes.Common;

/// <summary>The constants of <c>CommonShowEpisodes</c>. The row's plate and extent are the library navigator's own (<c>User.NavRowPlate</c>,
/// <c>User.NavRowExtent</c>): an episode row is a row of the list beside it.</summary>
internal static class CommonShowEpisodesRules
{
    /// <summary>The play glyph in its button, and the "…" glyph's.</summary>
    public const float PlayGlyph = 14f;

    /// <summary>The gap between the title and the meta line, and the progress bar: its thickness, the air over it, its longest run.</summary>
    public const float LineGap = 1f, BarH = 2f, BarTop = 4f, BarMaxW = 160f;

    /// <summary>The bar's track: the strong stroke at this alpha (the show page's ring track).</summary>
    public const float TrackAlpha = 0.35f;

    /// <summary>How close to the list's end its next page is asked for (rows).</summary>
    public const int LoadAhead = 12;

    /// <summary>The loading state's rows: the list itself over this many placeholder episodes.</summary>
    public const int SeedRows = 8;

    /// <summary>The number sign before an episode's number on its meta line ("#98 · 14 Nov · 1 hr 17 min"), as the show page's card writes it.</summary>
    public const string NumberSign = "#";

    /// <summary>What joins the meta line's parts.</summary>
    public const string Dot = " · ";
}
