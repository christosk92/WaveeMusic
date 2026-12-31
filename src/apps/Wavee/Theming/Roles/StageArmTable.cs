// ── Theming/Roles/StageArmTable.cs — the visualizers' polarity as a role table (themes plan 5.4, T2b) ─────────────
//
// The one place that knows which POLARITY the full screen's pictures are drawn in, as a PURE value over `ThemeKind`: a visualizer reads `Ink.Ink` and
// `Ink.Veil` and never asks which theme it is in. The players themselves are drawn in the song's own colours (`PlayerColours`), which take the same side.
// The dark arm of Classic's table delegates to the on-media ladder VERBATIM and keeps that ladder theme-INVARIANT: it must NOT become theme-aware, because
// on a cover thumbnail white-on-scrim is right in both themes.
//
// A style gives every member for BOTH kinds (`ColorRole.By(kind => …)`); `For(kind)` answers a pure per-kind view (the wall of covers and the artist's photos
// take the dark arm in every theme: `Visualizer.FaceSpec.Arm`) and `StageInk` is the live view (the kind read at the point of consumption, because a ColorF
// frozen into a component's constructor does not follow a live theme flip: props freeze at mount).

using FluentGpu.Dsl;
using FluentGpu.Animation;
using FluentGpu.Foundation;

namespace Wavee.Theming.Roles;

/// <summary>The stage-arm roles of a style. Every style defines all of them (themes plan S2). Equality is by value.</summary>
/// <param name="IsDark">The stage's POLARITY for a theme kind, for the handful of decisions that are a polarity rather than a colour (a visualizer palette's direction).
/// Everything else takes a rung instead of asking this.</param>
/// <param name="Veil">The colour every scrim alpha is mixed FROM, and the opaque floor under the backdrop.</param>
/// <param name="Ink">The loudest thing on the surface: the title, a sung glyph, the active line.</param>
/// <param name="InkSecondary">Secondary stage ink.</param>
/// <param name="InkTertiary">Tertiary stage ink.</param>
/// <param name="GlassPlate">The resting ground of the one control that must be found (the way out).</param>
/// <param name="GlassPlateHover">The ink plate's hover.</param>
/// <param name="GlassPlatePressed">The ink plate's press.</param>
/// <param name="Stroke">The hairline that rings a plate. It inverts WITH the ink: a white hairline on a light plate is an absent one.</param>
public sealed record StageArmTable(
    Func<ThemeKind, bool> IsDark,
    ColorRole Veil,
    ColorRole Ink, ColorRole InkSecondary, ColorRole InkTertiary,
    ColorRole GlassPlate, ColorRole GlassPlateHover, ColorRole GlassPlatePressed, ColorRole Stroke)
{
    /// <summary>The arm for <paramref name="kind"/>: a pure entry point (no global read).</summary>
    public StageArmView For(ThemeKind kind) => new(this, kind);
}

/// <summary>One arm of a <see cref="StageArmTable"/>: the table at a theme kind. A readonly view over the roles, so it allocates nothing.</summary>
public readonly struct StageArmView
{
    private readonly StageArmTable _table;
    private readonly ThemeKind _kind;

    internal StageArmView(StageArmTable table, ThemeKind kind)
    {
        _table = table;
        _kind = kind;
    }

    /// <summary>The kind this arm answers for.</summary>
    public ThemeKind Kind => _kind;

    /// <inheritdoc cref="StageArmTable.IsDark"/>
    public bool Dark => _table.IsDark(_kind);

    /// <inheritdoc cref="StageArmTable.Veil"/>
    public ColorF Veil => _table.Veil.Resolve(_kind);
    /// <inheritdoc cref="StageArmTable.Ink"/>
    public ColorF Ink => _table.Ink.Resolve(_kind);
    /// <inheritdoc cref="StageArmTable.InkSecondary"/>
    public ColorF InkSecondary => _table.InkSecondary.Resolve(_kind);
    /// <inheritdoc cref="StageArmTable.InkTertiary"/>
    public ColorF InkTertiary => _table.InkTertiary.Resolve(_kind);
    /// <inheritdoc cref="StageArmTable.GlassPlate"/>
    public ColorF GlassPlate => _table.GlassPlate.Resolve(_kind);
    /// <inheritdoc cref="StageArmTable.GlassPlateHover"/>
    public ColorF GlassPlateHover => _table.GlassPlateHover.Resolve(_kind);
    /// <inheritdoc cref="StageArmTable.GlassPlatePressed"/>
    public ColorF GlassPlatePressed => _table.GlassPlatePressed.Resolve(_kind);
    /// <inheritdoc cref="StageArmTable.Stroke"/>
    public ColorF Stroke => _table.Stroke.Resolve(_kind);
}

/// <summary>The LIVE facade over the active style's <see cref="StageArmTable"/>. <see cref="Arm"/> is the pure entry point;
/// everything else re-reads the active theme AT THE POINT OF CONSUMPTION, which is the whole contract: a <c>ColorF</c> frozen into a
/// component's constructor does not follow a live theme flip, because component props freeze at mount. The shell's UI files
/// alias it (<c>using Ink = Wavee.Theming.Roles.StageInk;</c>) so a face reads <c>Ink.Ink</c>.</summary>
public static class StageInk
{
    /// <summary>The arm for <paramref name="kind"/> of the active style (a pure entry point).</summary>
    public static StageArmView Arm(ThemeKind kind) => R.StageArm.For(kind);

    /// <summary>The arm for the ACTIVE theme kind. This, and only this, is the stage's theme branch.</summary>
    private static StageArmView Live => R.StageArm.For(Tok.Theme);

    /// <summary>Which arm is live, for the handful of decisions that are a POLARITY rather than a colour (the lyrics bloom's
    /// direction, a visualizer palette's lightness). Everything else takes a rung instead of asking this.</summary>
    public static bool IsDark => Live.Dark;

    public static ColorF Veil => Live.Veil;
    public static ColorF Ink => Live.Ink;
    public static ColorF InkSecondary => Live.InkSecondary;
    public static ColorF InkTertiary => Live.InkTertiary;
    public static ColorF GlassPlate => Live.GlassPlate;
    public static ColorF GlassPlateHover => Live.GlassPlateHover;
    public static ColorF GlassPlatePressed => Live.GlassPlatePressed;
    public static ColorF Stroke => Live.Stroke;

    /// <summary>The backdrop's stand-in while the cover is missing or still decoding, in the STAGE's polarity rather than the page's. The cover
    /// TINT survives (it is what stops the slot reading as a hole); only the neutral it is blended toward follows the stage. With "Now playing
    /// colours" off the stand-in is the neutral tile.</summary>
    public static ColorF ArtStandIn(ReadOnlySpan<char> url) => Design.PlaceholderFor(NowPlayingColors ? url : default, light: !IsDark);

    /// <summary>The now-playing surfaces take the playing cover's colour (the active structure's <see cref="ArtworkColorPolicy.NowPlayingColors"/>). Tracked.</summary>
    public static bool NowPlayingColors => ThemeHost.Policies.Value.Artwork.NowPlayingColors;
}
