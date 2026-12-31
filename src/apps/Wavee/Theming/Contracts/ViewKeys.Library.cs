// ── Theming/Contracts/ViewKeys.Library.cs — the Library family of published view keys (themes plan 6.0, T10c1) ───────────────────
//
// T10c1 publishes the library page (`Pages.Library`: the albums / artists / podcasts / audiobooks master-detail) and its three panes: the album pane
// (`Library.AlbumPane`), the artists' reader (`Library.ArtistReader`) and the Your Episodes page (`Library.SavedEpisodes`). A picked podcast is a plain
// list of its episodes (`Library.ShowEpisodes`, owner 2026-11-29: "here just a simple list"), a picked audiobook its chapters or the book's whole page
// (`Library.BookChapters`); `PodcastPages.LibraryPane` mounts both.
//
// What stays core: the library data (the relations, the rows, the demand), the navigator's shape memo (filter, sort, the letter groups, the a-z gate, the
// mount identity), the selection and its persistence (`LibraryViewPrefs`), the search matcher and its selection commit, the collapse state, the readiness of
// each pane (`AlbumPaneReadiness`), the pane models and their demands, and every verb. A theme draws what the props carry.

using FluentGpu.Theming;

namespace Wavee.Theming.Contracts;

public static partial class ViewKeys
{
    /// <summary>The library page of one kind: the navigator column (toolbar, word rail, view toggle, filter, the bound list or grid with its letters), the
    /// column grips, the detail pane beside it, the three search columns and the collapsed breadcrumb drill-in. Mounted by `User.LibraryPage`.
    /// Props: <see cref="LibraryPageProps"/>.</summary>
    public static readonly ViewKey<LibraryPageProps> LibraryPage = new("Pages.Library");

    /// <summary>The albums' pane: the header, the command row, the notice strip, the counted shimmer or the embedded table, and the "Also by" strip. Mounted by
    /// `Album.Pane`. Props: <see cref="LibraryAlbumPaneProps"/>.</summary>
    public static readonly ViewKey<LibraryAlbumPaneProps> LibraryAlbumPane = new("Library.AlbumPane");

    /// <summary>The artists' reader: one scroller of release blocks under a sticky band and sub-rail, with a spine of dots. Mounted by `Artist.Reader`.
    /// Props: <see cref="LibraryArtistReaderProps"/>.</summary>
    public static readonly ViewKey<LibraryArtistReaderProps> LibraryArtistReader = new("Library.ArtistReader");

    /// <summary>Your Episodes: the listen-later list. The states above the table (loading, empty, failed) and the table's seed (Classic); or a list of the structure's own over the
    /// same episodes as plain rows (Zune's feed, WinUI's groups). Mounted by `SavedEpisodesReader`.
    /// Props: <see cref="LibrarySavedEpisodesProps"/>.</summary>
    public static readonly ViewKey<LibrarySavedEpisodesProps> LibrarySavedEpisodes = new("Library.SavedEpisodes");

    /// <summary>The podcasts library's detail column for a picked show: its episodes as one virtualised list of compact rows (owner, 2026-11-29: a simple
    /// list; the show's own page keeps the hero, About, the filters and the month groups). Classic and Zune draw the rows alone; WinUI heads them with
    /// the show (cover, name, how much is left), its Resume and "Open show" (owner, 2026-12-30). Mounted by <c>LibraryEpisodesScreen</c>.
    /// Props: <see cref="LibraryShowEpisodesProps"/>.</summary>
    public static readonly ViewKey<LibraryShowEpisodesProps> LibraryShowEpisodes = new("Library.ShowEpisodes");

    /// <summary>The audiobooks library's detail column for a picked book, over the same props as the book's own page (<see cref="AudiobookPage"/>). Classic
    /// and Zune draw that page in the column; WinUI heads the chapters with the book, its Continue and "Open book", and leaves the rest to the page (owner,
    /// 2026-12-30: the podcast's column and the book's are one). What the column does not draw is on <see cref="AudiobookPageProps.ColumnMenu"/>. Mounted by
    /// <c>AudiobookScreen</c> where <see cref="PodcastPagePlace.Embedded"/> says so.
    /// Props: <see cref="AudiobookPageProps"/>.</summary>
    public static readonly ViewKey<AudiobookPageProps> LibraryBookChapters = new("Library.BookChapters");
}
