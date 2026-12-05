// ── Themes/WinUi/Structure/Rules/WinUiDiscographyRules.cs — the numbers of WinUI's discography (themes plan 6.1, T10b2) ─────
//
// What `Entities\Artist.Discography.cs` wrote as literals beside the facet section, the grid, the cards, the album drawer and the standalone page, moved
// verbatim with their pictures (`Lists\WinUiDiscography.cs`, `Views\Pages\WinUiDiscographyPage.cs`). They are data, not decisions: the drawer's
// verdict (`Album.DrawerVerdict`: the gaps, the per-column cap, the heights) stays core and sizes the tier's geometry the artist records name
// (`ClassicArtistLayout.Drawer`: the columns, the pitch, the head), and the views read them.

using FluentGpu.Dsl;
using FluentGpu.Foundation;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's discography numbers.</summary>
internal static class WinUiDiscographyRules
{
    // ── the facet section ──
    /// <summary>The facet header row's own height; with the band above it, the grid's sticky clip inset.</summary>
    public const float FacetHeaderRowH = 40f;

    /// <summary>The header's accent spine: its width and its minimum height.</summary>
    public const float SpineW = 3f, SpineMinH = 22f;

    /// <summary>The expander's chevron box.</summary>
    public const float ChevronBox = 28f;

    // ── the grid ──
    /// <summary>The grid's column minimum.</summary>
    public const float MinColumn = 168f;

    /// <summary>About how many columns the Huge grid holds: its column floor is the content width over this, never below <see cref="MinColumn"/>.</summary>
    public const float HugeColumns = 12f;

    /// <summary>The grid's gap (the artist page's skeleton row of seeds uses it too).</summary>
    public const float Gap = 16f;

    /// <summary>The grid surface's height is the cell width + 50 (the square cover is the cell less its 2 × 8 padding, over the 8 gap, the title +
    /// caption lines and the 12 bottom pad): one uniform card height, so the drawer's hug spacing is exact; the seed face pinned to it is exactly as tall.
    /// RowGap is the vertical gutter, folded into the LazyGrid row extra.</summary>
    public const float CardChrome = 50f, RowGap = 20f;

    /// <summary>The card subtitle's gap after the meta, before the disclosure button.</summary>
    public const float SubtitleGap = 4f;

    /// <summary>The disclosure button after the card's meta line (it opens the inline drawer; the card opens the album): a 24 plate with a 12 chevron,
    /// 4 of hit slop each side (a 32 target, the target floor above Compact; Compact's touch floor makes it 40), and 4 bled out of the 16 meta line
    /// above and below, so the line, and the card's 50 chrome, keep their height.</summary>
    public const float DisclosurePlate = 24f, DisclosureGlyph = 12f, DisclosureSlop = 4f, DisclosureBleed = 4f;

    // ── the drawer ──
    /// <summary>The caret under the opened card: its width, its height, the 1 DIP it sinks to hide the panel's top stroke, and its stroke.</summary>
    public const float CaretW = 16f, CaretH = 8f, CaretOverlap = 1f, CaretStroke = 1f;

    /// <summary>The panel's padding (horizontal, vertical) and its border.</summary>
    public const float PanelPadX = 12f, PanelPadY = 6f, PanelBorder = 1f;

    /// <summary>The head row's play button, the cover and its decode, the open button and its roundness (a circle), and its glyph (the row's height and
    /// the Compact 40 buttons are the artist records': `ClassicArtistLayout.DrawerHead`, `.Target`).</summary>
    public const float HeadCover = 80f, HeadCoverRadius = 8f, HeadRow = 96f, HeadRowCompact = 104f;
    public const int HeadCoverDecode = 192;

    /// <summary>The drawer's row pitch at Compact (the 40 target), the compact and the regular hit target, the gap under the facet title, the standalone page's head gap and its Compact tab height.</summary>
    public const float DrawerPitchCompact = 40f, DrawerPitch = 36f, DrawerHeadPad = 4f, CompactMinColumn = 150f, CompactGap = 12f, CompactTarget = 40f, Target = 32f, FacetGap = 12f, HeadGap = 8f, CompactTab = 44f;

    /// <summary>What joins the head's kind to its date and count.</summary>
    public const string MetaLead = " · ";

    /// <summary>The rows' columns: # 26 · heart · title ★ · time 44 · … 32 at the tuned pitch; C-Discography-Compact's # 24 · time 40 · … 40; the air the pitch
    /// keeps over a row's content (28 in 32).</summary>
    public const float RankCol = 26f, TimeCol = 44f, MoreCol = 32f, RankColCompact = 24f, TimeColCompact = 40f, MoreColCompact = 40f, RowAir = 4f;

    /// <summary>The shimmer row's bars: the rank, the title (and its cap), the time, the trailing air; their height and corner.</summary>
    public const float ShimmerRank = 16f, ShimmerTitleMax = 240f, ShimmerTime = 30f, ShimmerTrail = 32f, ShimmerBarH = 11f, ShimmerRadius = 4f;

    /// <summary>The check lane's leading margin in a row.</summary>
    public const float CheckLead = 4f;

    /// <summary>The single-selection pill: 3 x 16, a 1.5 radius, 2 DIP in from the slot's leading edge.</summary>
    public const float PillW = 3f, PillH = 16f, PillRadius = 1.5f, PillLead = 2f;

    /// <summary>The cells slide over when the check lane arrives (the track table's own tween).</summary>
    public static readonly LayoutTransition CheckShift = new(
        TransitionChannels.Position, TransitionDynamics.Tween(333f, Easing.FluentDecelerate));

    // ── the page ──
    /// <summary>The standalone page's grid reveal inset: there is no sticky facet band on that page.</summary>
    public const float PageTopInset = 28f;
}
