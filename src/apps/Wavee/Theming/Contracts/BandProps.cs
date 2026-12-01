// ── Theming/Contracts/BandProps.cs — the data a band-style navigation pane draws from (themes plan 6.3, P5 ZK) ─────────────────
//
// A structure whose `Shell.NavPane` is a BAND (Zune: two rows over the page column, pivots and pins in row 1, the page's own words in
// row 2) does not mount the core sidebar pane; it draws the band from this record, which the core hands it on `NavPaneProps.Band`.
// Everything here is core state the band must not reach for itself (WVTH002: a template never names Shell or the nav model):
//   · ROW 1: the destinations (home, browse, library, recents) and which one is lit for the route on screen;
//   · PINS: the user's pins, capped by the active structure's `ShellCapabilities.MaxBandPins`, each with its open and play verbs and
//     its playing fact and its context menu (1.91), and the drag-to-pin target the band puts on them (`PinDrop`, 1.91);
//   · ROW 2: the current page's `PageChrome` (its views, actions and backdrop), as a signal;
//   · COLLAPSE: the current page's scroll (offset and direction), so a band can collapse to row 1 while the page scrolls down;
//   · THE HUB LIST: the destinations a narrow band's lead word opens as a list (row 1 plus profile and settings);
//   · THE PLAYLISTS (the playlists pivot, `Playlists`): the user's playlists for a band that offers them as a pivot of their own (Zune's
//     "playlists" pivot): their order (pinned, recent, the user's own), which one the page on screen is, the open, play, pin and drop verbs,
//     the jump layer that lists them all (the palette's playlists scope) and the words of the key that opens it.
// Whether the pins show at a window tier, how the band collapses and how its words overflow are the structure's decisions.
//
// The record is one static instance (equal across re-pushes); every live value is a signal or a Func read by the template.

using FluentGpu.Controls;
using FluentGpu.Foundation;
using FluentGpu.Signals;

namespace Wavee.Theming.Contracts;

/// <summary>One destination of the band's row 1 or of the hub list.</summary>
/// <param name="Id">A stable id ("home", "browse", "library", "recents", "profile", "settings"): the node key, never the label.</param>
/// <param name="Label">The destination's word, as the core spells it (the theme's role decides the casing).</param>
/// <param name="Glyph">The destination's glyph (a theme that draws words only ignores it).</param>
/// <param name="Go">Navigates to the destination.</param>
public sealed record BandDestination(string Id, string Label, string Glyph, Action Go);

/// <summary>One pin of the band.</summary>
/// <param name="Id">The pin's id (stable across renders and sessions).</param>
/// <param name="Label">The pin's name (the tooltip; a band draws the art).</param>
/// <param name="Image">The pin's art (an image uri), or null while none is known.</param>
/// <param name="Circular">The art is a person's (drawn round where the style rounds avatars).</param>
/// <param name="Go">Opens the pinned destination.</param>
/// <param name="Play">Plays it as a context; null when it is not playable (a route pin).</param>
/// <param name="Playing">Is the playing context this pin (or inside it)? Read tracked.</param>
public sealed record BandPin(string Id, string Label, string? Image, bool Circular, Action Go, Action? Play, Func<bool> Playing)
{
    /// <summary>The pin's context menu (contract 1.91), built when it opens: the entity's own menu (play, open, the queue pair, save, share) with
    /// Unpin and the band's Move left / Move right; a route pin's Open, Unpin and the moves. Null: the pin has no menu.</summary>
    public Func<ContextMenuModel?>? Menu { get; init; }
}

/// <summary>Dropping onto a band's pins (contract 1.91): an album, a playlist, an artist, a show or a route dragged there is pinned where the band
/// shows it (after the last pin it shows; in the last place it shows when the band is full), an already pinned one moves there. A track drag is not
/// this target's business (transparent), so it passes through.</summary>
/// <param name="Target">The drop target the band puts on its pins (and on the drop slot it shows while <paramref name="Armed"/>).</param>
/// <param name="Over">A pinnable drag is over <paramref name="Target"/> right now (the band lights its drop slot). A signal: bind it.</param>
/// <param name="Armed">A pinnable drag is live (read on the drag's begin and end edges, e.g. from a <c>UseDragState</c> watcher): while it holds the
/// band shows where a drop lands, even with no pins yet.</param>
public sealed record BandPinDrop(DropTargetSpec Target, IReadSignal<bool> Over, Func<bool> Armed);

/// <summary>What a band's playlists pivot leads its row with (the playlists pivot, 2026-11-29).</summary>
public enum BandPlaylistOrder : byte
{
    /// <summary>The pinned playlists in the pins' order, then the rest by when they last played.</summary>
    PinnedThenRecent,

    /// <summary>Every playlist by when it last played (the pinned ones among them).</summary>
    Recent,

    /// <summary>The user's own order: the rootlist's, folders flattened in place.</summary>
    MyOrder,
}

/// <summary>One playlist of a band's playlists pivot (the playlists pivot, 2026-11-29).</summary>
/// <param name="Uri">The playlist's uri (the node key's id, stable across renders).</param>
/// <param name="Name">The playlist's name, as written.</param>
/// <param name="Pinned">The playlist is pinned (the pins a band shows lead the row under <see cref="BandPlaylistOrder.PinnedThenRecent"/>).</param>
/// <param name="Go">Opens the playlist; the argument says where it stands from the one on screen: +1 after it (the page comes in from the
/// right, the pivot's slide), -1 before it, 0 neither (a top-level open).</param>
/// <param name="Playing">Is the playing context this playlist? Read tracked.</param>
public sealed record BandPlaylist(string Uri, string Name, bool Pinned, Action<int> Go, Func<bool> Playing)
{
    /// <summary>A track set dropped on the playlist's name is added to it (an editable playlist); null when the playlist takes no tracks.</summary>
    public DropTargetSpec? Drop { get; init; }

    /// <summary>The playlist's art (an image uri), or null while none is known.</summary>
    public string? Image { get; init; }
}

/// <summary>The playlists a band offers as a pivot of their own (<see cref="BandProps.Playlists"/>, the playlists pivot (2026-11-29)). Every member is a live read
/// or a verb; the record is one static instance.</summary>
public sealed record BandPlaylists
{
    /// <summary>The playlists in <paramref name="order"/> (every one the account has, folders flattened; pinned ones it does not follow included).
    /// Read tracked: it follows the rootlist, the pins and the play history. An equal read hands back the same instance.</summary>
    public required Func<BandPlaylistOrder, IReadOnlyList<BandPlaylist>> Items { get; init; }

    /// <summary>The library has answered (false while the rootlist is still coming: a band keeps the row's place). Read tracked.</summary>
    public required Func<bool> Ready { get; init; }

    /// <summary>The uri of the playlist the route on screen opens (it follows a click at once, as a destination's lit word does), or null when the
    /// route is not a playlist. Read tracked.</summary>
    public required Func<string?> Current { get; init; }

    /// <summary>The uri of the playlist whose page the band's row 2 shows (it follows the page swap's landing, as <see cref="BandProps.Chrome"/>
    /// does), or null when that page is not a playlist. Read tracked.</summary>
    public required Func<string?> OnScreen { get; init; }

    /// <summary>The playing context is one of the user's playlists (a band's pivot word carries the pins' playing dot). Read tracked.</summary>
    public required Func<bool> Playing { get; init; }

    /// <summary>Opens the playlist the user played last, the first available playlist or the Library's Playlists page.</summary>
    public required Action OpenLast { get; init; }

    /// <summary>Opens the jump layer: the command palette's playlists scope, every playlist in large type.</summary>
    public required Action OpenAll { get; init; }

    /// <summary>Creates and opens a playlist through the library's create action.</summary>
    public Action? Create { get; init; }

    /// <summary>The words of the key that opens the jump layer, from its binding as the shortcuts reference spells it ("Ctrl P"); null when it is
    /// unbound. A band shows them as a key hint beside its pivot word.</summary>
    public required Func<string?> JumpKey { get; init; }

    /// <summary>Pin (true) or unpin a playlist by uri, in the pins a band shows (the store's recorded writes).</summary>
    public required Action<string, bool> SetPinned { get; init; }

    /// <summary>The band's pins without the playlists (a band whose row 2 leads with the pinned playlists shows only the other kinds in its pins,
    /// so a playlist has one home in the band), at most the structure's cap. Read tracked.</summary>
    public required Func<IReadOnlyList<BandPin>> OtherPins { get; init; }

    /// <summary>A track drag resting on the pivot's word springs the pivot open (the playlist played last), so a song can be dropped on a name of row 2.
    /// Null: the word takes no drag.</summary>
    public DropTargetSpec? Spring { get; init; }

    /// <summary>The effect body that keeps <see cref="Items"/> current (it subscribes to the library's tables and rebuilds the projection when they
    /// move): a band runs it in a signal effect while it shows the playlists.</summary>
    public required Action Pump { get; init; }
}

/// <summary>Which way the current page last scrolled.</summary>
public enum PageScrollDirection : byte
{
    /// <summary>At rest at the top, or no scroller is known.</summary>
    None,

    /// <summary>Towards the end of the page (content moving up).</summary>
    Down,

    /// <summary>Back towards the top.</summary>
    Up,
}

/// <summary>The current page's scroll, as a band reads it.</summary>
/// <param name="Offset">The page's main scroller's offset in DIP (0 at the top, or when the page reports no scroller).</param>
/// <param name="Direction">The last direction travelled past the core's dead zone.</param>
public readonly record struct PageScroll(float Offset, PageScrollDirection Direction)
{
    /// <summary>At the top, no direction.</summary>
    public static PageScroll Top => default;
}

/// <summary>The data of a band-style navigation pane (<see cref="NavPaneProps.Band"/>, contract 1.26).</summary>
public sealed record BandProps
{
    /// <summary>Row 1's destinations, in order: home, browse, library, recents. A read hands back the same instance until the language
    /// changes (the labels are localised).</summary>
    public required Func<IReadOnlyList<BandDestination>> Destinations { get; init; }

    /// <summary>The index in <see cref="Destinations"/> lit for the route on screen, -1 when none is (a detail page reached from
    /// elsewhere, settings). Read tracked: it follows every navigation.</summary>
    public required Func<int> Current { get; init; }

    /// <summary>The index in <see cref="Destinations"/> the page on screen lives under (contract 1.62): <see cref="Current"/> where that lights one;
    /// on a detail page the destination its trail starts from (the journey's origin, else the information architecture's root: library for an
    /// album, playlist, artist, show or episode; browse for a search); -1 when none (settings, profile). A band that lights its section word on a
    /// detail page reads this; <see cref="Current"/> still says whether the page is a destination. Read tracked. Null: the band lights
    /// <see cref="Current"/> alone.</summary>
    public Func<int>? Section { get; init; }

    /// <summary>Whether the page whose <see cref="Chrome"/> the band shows is a detail page (no destination of its own), contract 1.83 (audit FU2d).
    /// It follows the page swap's LANDING, as <see cref="Chrome"/> does, while <see cref="Current"/> lights a clicked destination at once: a band that
    /// leads row 2 with the page's title reads this, so the leaving detail page's row keeps its title until the swap lands and its words never jump
    /// to the lead under a destination's lit word. Read tracked. Null: <see cref="Current"/> &lt; 0.</summary>
    public Func<bool>? ChromeIsDetail { get; init; }

    /// <summary>The pins, in the user's order, at most the active structure's <c>MaxBandPins</c>. Read tracked: it follows a pin, an
    /// unpin, a move and a capability change.</summary>
    public required Func<IReadOnlyList<BandPin>> Pins { get; init; }

    /// <summary>Drag to pin (contract 1.91): the drop target a band puts on its pins. Null: the band takes no drop.</summary>
    public BandPinDrop? PinDrop { get; init; }

    /// <summary>The current page's chrome (title, trail, row 2), or null before any page was shown.</summary>
    public required IReadSignal<PageChrome?> Chrome { get; init; }

    /// <summary>The current page's scroll: what a band collapses on.</summary>
    public required IReadSignal<PageScroll> Scroll { get; init; }

    /// <summary>The hub list: the destinations a narrow band's lead word opens (row 1, then profile when signed in, then settings).
    /// Read when the list opens.</summary>
    public required Func<IReadOnlyList<BandDestination>> Hub { get; init; }

    /// <summary>The user's playlists, for a band that offers them as a pivot of their own (the playlists pivot, 2026-11-29). Null: the core offers none.</summary>
    public BandPlaylists? Playlists { get; init; }
}
