// ── Theming/Roles/LyricsInkRoles.cs — the lyrics surface's ink decisions (themes plan 5.4, T2b) ────────────────────────────
//
// The lyrics view mounts in the side pane, where it paints with the theme's own tokens, and in the two players, where it paints with the song's
// colours (`PlayerColours`). WHICH ink is the seam `Lyrics.Ink`; the two numbers it needs on a theme surface are the style's roles.

namespace Wavee.Theming.Roles;

/// <summary>The lyrics ink roles of a style. Every style defines all of them (themes plan S2). Equality is by value.</summary>
/// <param name="ThemePlateAlpha">The alpha of the reading surface's one plate (the resync pill, the video note) on a THEME surface.</param>
/// <param name="RingTrackThemeAlpha">The alpha of the resync ring's track on a THEME surface.</param>
public sealed record LyricsInkRoles(float ThemePlateAlpha, float RingTrackThemeAlpha);

/// <summary>The lyrics roles as the call syntax the lyrics ink reads (<c>R.Lyrics.ThemePlateAlpha</c>).</summary>
public readonly struct LyricsReads
{
    private readonly LyricsInkRoles _roles;

    internal LyricsReads(LyricsInkRoles roles) => _roles = roles;

    /// <summary>The role table behind these reads.</summary>
    public LyricsInkRoles Roles => _roles;

    /// <inheritdoc cref="LyricsInkRoles.ThemePlateAlpha"/>
    public float ThemePlateAlpha => _roles.ThemePlateAlpha;
    /// <inheritdoc cref="LyricsInkRoles.RingTrackThemeAlpha"/>
    public float RingTrackThemeAlpha => _roles.RingTrackThemeAlpha;
}
