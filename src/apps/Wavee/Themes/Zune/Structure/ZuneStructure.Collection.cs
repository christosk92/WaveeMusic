// ── Themes/Zune/Structure/ZuneStructure.Collection.cs — the collection family's registrar (themes plan 6.3; P5 Z7) ───────────────────────
//
// Z7: the library, Recents and the profile. Zune's registrations win over Classic's stand-in key by key.
//
//   Library   Pages.Library (`Views\Library\ZuneLibraryPage*.cs`: the head of words, the navigator's grid or list, the pane column, the search columns and the Compact
//             drill-in), Library.AlbumPane (`ZuneLibraryAlbumPane`), Library.ArtistReader (`ZuneLibraryArtistReader*`: the band,
//             the sub-rail, the blocks, the spine) and Library.SavedEpisodes (`ZuneLibrarySavedEpisodes`). The kinds (liked · playlists · albums · artists · podcasts ·
//             audiobooks) are the band's row 2, published by the core as route-level views; the playlists list is the core's own page (`User.LibraryPlaylists`), drawn
//             with the style's roles. Local files renders through the playlist page (Z6b1).
//   Recents   Pages.Recents (`Views\Recents\ZuneRecents*.cs`): the day-grouped list with its accordion and the overview column; the pivots (all · music · podcasts ·
//             artists) and the "overview" word are the band's row 2, published by the core host (`Recents.PageView`).
//   Profile   Pages.User (`Views\Profile\ZuneProfile.cs`) and Pages.ProfileList (`ZuneProfileList*.cs`; no board: built from Zune's parts, owner Q18). The page's
//             sections and the list's facets are the band's row 2, published by the core hosts.
//
// Common: Module (`CommonBlocks`, registered by `ZuneStructure.RegisterOwn`).

using FluentGpu.Theming;
using Wavee.Themes.Common;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Zune;

public sealed partial class ZuneStructure
{
    static partial void RegisterCollection(ViewRegistryBuilder views)
    {
        // Library.
        views.AddStyle(StyleKeys.LibraryPlaylistHead, ZuneLibraryPlaylistHead.Style);
        views.Add(ViewKeys.LibraryPage, ZuneLibraryPage.Template, "zune.library.page");
        views.Add(ViewKeys.LibraryAlbumPane, ZuneLibraryAlbumPane.Template, "zune.library.album-pane");
        views.Add(ViewKeys.LibraryArtistReader, ZuneLibraryArtistReader.Template, "zune.library.artist-reader");
        views.Add(ViewKeys.LibrarySavedEpisodes, ZuneLibrarySavedEpisodes.Template, "zune.library.saved-episodes");
        views.Add(ViewKeys.LibraryShowEpisodes, ZuneLibraryShowEpisodes.Template, "zune.library.show-episodes");

        // #240 P2: "On this PC", the collection page (board 21; the band draws its pivots and verbs).
        views.Add(ViewKeys.LocalCollectionPage, ZuneLocalCollection.Template, "zune.collection.local");
        // "Your files and Spotify" (#240 phase 1): the offer as a band, the review in Zune's voice.
        views.Add(ViewKeys.LocalLinkOffer, ZuneLocalLink.Offer, "zune.local-link.offer");
        views.Add(ViewKeys.LocalLinkReview, ZuneLocalLink.Review, "zune.local-link.review");

        // Recents.
        views.Add(ViewKeys.RecentsPage, ZuneRecents.Template, "zune.recents.page");

        // The podcast pages v2 (the concept winui-podcast-v2, theme=zune): the show, the episode and the audiobook (`Views\Podcast\`).
        views.Add(ViewKeys.PodcastShowPage, ZunePodcastShow.Template, "zune.podcast.show");
        views.Add(ViewKeys.PodcastEpisodePage, ZunePodcastEpisode.Template, "zune.podcast.episode");
        views.Add(ViewKeys.AudiobookPage, ZunePodcastAudiobook.Template, "zune.podcast.audiobook");
        views.Add(ViewKeys.LibraryBookChapters, ZunePodcastAudiobook.Template, "zune.library.book-chapters");   // the library's column draws the page

        // Profile.
        views.Add(ViewKeys.ProfilePage, ZuneProfile.Template, "zune.profile.page");
        views.Add(ViewKeys.ProfileListPage, ZuneProfileList.Template, "zune.profile.list");
    }
}
