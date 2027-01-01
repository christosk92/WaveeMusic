// ── Themes/WinUi/Structure/Rules/WinUiLibraryPaneRules.cs — the numbers of the library's podcast and book column ("album head", owner 2026-12-30) ──
//
// Library > Podcasts and Audiobooks with a subject picked: the column beside the list is headed as a library album is (the cover, the name, the way to
// the page), says what is next and lists the episodes or chapters under it. Your Episodes is the same rows, grouped, across the whole page.
// `Views\Library\WinUiLibrary*.cs` read their numbers here (WVTH003); what depends on the tier is `WinUiLibraryPaneLayout` (`Tiers.Library.cs`).
//
// ONE LINE DOWN THE COLUMN: the cover, the play button and every row's disc stand on the column's lead; every plate (the head's, a row's) reaches Hang
// past it on both sides, and what ends a line (the "...", the link's plate) ends on the page's trail, where the album pane's "Open album" ends.

using FluentGpu.Foundation;

namespace Wavee.Themes.WinUi;

/// <summary>The fixed numbers of the library's podcast and book column.</summary>
internal static class WinUiLibraryPaneRules
{
    // ── the column ──
    /// <summary>The line the column stands on, in from the column's own edge: the album pane's (16; 8 at Small, where the divider's air is part of it),
    /// so the cover keeps its place as the kinds change.</summary>
    public const float Lead = 16f, SmallLead = 8f;
    /// <summary>How far a hover plate reaches past the line its content stands on.</summary>
    public const float Hang = 8f;

    // ── the head: one plate that opens the page ──
    public const float HeadPadY = 8f, CoverRadius = 8f, MetaTop = 3f, MetaSize = 12.5f, MetaLine = 16f;
    public const int CoverDecode = 256;

    // ── the command row: the play button, what it plays, "...", the way to the page ──
    /// <summary>The gap between its parts, and the air over them (part of the row's stated height).</summary>
    public const float CommandGap = 12f, CommandTop = 4f;
    /// <summary>The line under the row where what is next stands in a narrow column.</summary>
    public const float NextLineH = 44f;
    /// <summary>The play button's least width; the stock Button's padding, glyph and the gap to its word, which the longest of a button's words stands
    /// between: Pause never makes it narrower, so what stands beside it keeps its place.</summary>
    public const float PlayMinW = 104f, ButtonChrome = 48f;
    /// <summary>What is next: its bar 96 wide and 3 tall, 8 from its words.</summary>
    public const float UpBarW = 96f, UpBarH = 3f, UpBarGap = 8f;
    /// <summary>The bar's track: the strong control stroke at the kit's ring track.</summary>
    public const float TrackAlpha = WinUiPodcastKitRules.RingTrackAlpha;
    /// <summary>"Open show": its words, the glyph 14 after them, its plate 8 past both (the album pane's "Open album").</summary>
    public const float DoorGap = 6f, DoorGlyph = 14f, DoorPadX = 8f;

    // ── a row ──
    /// <summary>A row's plate and the air over and under it: one row every 60, as the list beside it.</summary>
    public const float RowH = 56f, RowAir = 2f, RowPitch = RowH + 2f * RowAir;
    /// <summary>The gap between its columns; the wide row's date and length columns.</summary>
    public const float RowGap = 12f, DateW = 76f, LengthW = 104f;
    /// <summary>The disc's glyph.</summary>
    public const float DiscGlyph = 12f;
    /// <summary>The marks of the line under the title (the "E" before it, the transcript's document after it): their gap and the document's size.</summary>
    public const float MarkGap = 6f, MarkGlyph = 12f;
    /// <summary>The least of a show's name a narrow row shows (a few letters); with less room the line leaves it to the cover.</summary>
    public const float NameLeast = 32f;
    /// <summary>A book's played chapters fold into one row from this many; the fold's chevron, in the place of a row's "...".</summary>
    public const int FoldFrom = 2;
    public const float FoldGlyph = 12f;

    // ── Your Episodes: the filter and the order over the list, the groups in it ──
    /// <summary>The air over the filter (the pivot above brings its own) and under it; the gap from it to the order; the filter's rim around its cells, and the
    /// air either side of a word (less of it where the words would not fit).</summary>
    public const float ToolsTop = 4f, ToolsFoot = 12f, ToolsGap = 8f, FilterPad = 1f, FilterPadX = 12f, FilterPadTight = 8f;
    /// <summary>A group's head: its height, most of its air over its line, the rest under it, and the gap to its count.</summary>
    public const float GroupH = 40f, GroupTop = 14f, GroupFoot = 6f, GroupGap = 8f;
    /// <summary>The episode's cover, between the disc and the title.</summary>
    public const float RowCover = 40f, RowCoverRadius = 4f;
    public const int RowCoverDecode = 96;
    /// <summary>The loading state's rows, and the widths of its two controls.</summary>
    public const int SeedEpisodes = 12;
    public const float SeedFilterW = 288f, SeedOrderW = 128f;
    /// <summary>A row glides to or from a place this far past the screen's edge (two rows, inside what the list keeps built there); from further away it fades
    /// instead. An offset up to <see cref="AtTop"/> is the top, a move up to <see cref="Still"/> is none.</summary>
    public const float GlideReach = 2f * RowPitch, AtTop = 0.5f, Still = 0.5f;
    /// <summary>The faded edge of the list of Your Episodes with more past it: a row that a key reaches stands clear of it.</summary>
    public const float EdgeBand = ScrollEdgeCueResolver.DefaultBandDip;

    // ── the list beside the column: its marks ──
    /// <summary>The dot of a podcast with a new episode, and the air between a book's author and how far the book is.</summary>
    public const float NewDot = 7f, BookMarkGap = 8f;

    // ── the bar the head goes into as the list scrolls (WinUI's: `WinUiShyBar`) ──
    /// <summary>Its height: the rows end at its foot.</summary>
    public const float BarH = WinUiDetailRules.BandHeight;
    /// <summary>What it keeps for the name beside a disc and the link: with less, the link goes without its word.</summary>
    public const float BarName = 120f;
    /// <summary>The hover plate while it is pressed, as a share of itself (the subtle ramp's step from hover to pressed).</summary>
    public const float PlatePressed = 0.7f;

    // ── the list ──
    /// <summary>The air under the last row (the next page's ring stands in it), the empty line's height, the ring.</summary>
    public const float FootH = 28f, EmptyH = 220f, FootRing = 16f;
    /// <summary>How many rows before the end the next page is asked for; the loading state's rows.</summary>
    public const int LoadAhead = 12, SeedRows = 8;

    /// <summary>What joins the parts of a line, the sign before an episode's number and the one before a rating.</summary>
    public const string Dot = " · ", NumberSign = WinUiPodcastKitRules.NumberSign, Star = "★ ";
    /// <summary>A line whose words are on their way: one U+2007 FIGURE SPACE (it measures and draws nothing), so what is above it does not move when they land.</summary>
    public const string HeldLine = "\u2007";

    /// <summary>A title's weight: semibold until the episode is played.</summary>
    public const ushort Strong = 600, Quiet = 400;
}
