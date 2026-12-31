// ── Themes/WinUi/Structure/WinUiStructure.Collection.cs — the collection family's registrar (themes plan 6.2; W7, in part) ─────────────────────
//
// W7 (WinUI's own library page, Recents, Profile) is not built: those keys still come from the stand-in. What WinUI registers here is the library
// page's CHOICE CONTROLS (`StyleKeys.LibraryControls`, winui menus/podcasts): the borrowed page draws WinUI's sort DropDownButton, its MenuFlyout,
// the SelectorBar pivots and the view pair (`Views\Choice\WinUiLibraryControls.cs`) instead of Zune's word rails; the column beside a picked podcast
// (`ViewKeys.LibraryShowEpisodes`, `Views\Library\WinUiLibraryShow.cs`) and beside a picked book (`ViewKeys.LibraryBookChapters`,
// `Views\Library\WinUiLibraryBook.cs`), headed as a library album is, and Your Episodes in the same rows (`ViewKeys.LibrarySavedEpisodes`,
// `Views\Library\WinUiLibraryEpisodes.cs`).

using FluentGpu.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

public sealed partial class WinUiStructure
{
    static partial void RegisterCollection(ViewRegistryBuilder views)
    {
        views.AddStyle(StyleKeys.LibraryControls, WinUiLibraryControls.Style);
        // Library > Podcasts and Audiobooks, a show or book picked: the album head over its episodes or chapters (owner, 2026-12-30).
        views.Add(ViewKeys.LibraryShowEpisodes, WinUiLibraryShow.Template, "winui.library.show-episodes");
        views.Add(ViewKeys.LibraryBookChapters, WinUiLibraryBook.Template, "winui.library.book-chapters");
        views.Add(ViewKeys.LibrarySavedEpisodes, WinUiLibraryEpisodes.Template, "winui.library.saved-episodes");

        // #240 P2: "On this PC", the collection page WinUI and Classic share (Themes/Common), on WinUI's page inset.
        Common.CommonLocalCollection.Register(views, "winui.collection.local", static f => WinUiTiers.InsetOf(in f), WinUiFrameLayout.PageTitleKey);
        // "Your files and Spotify" (#240 phase 1): the offer (an InfoBar) and the review (settings cards), WinUI's controls.
        views.Add(ViewKeys.LocalLinkOffer, Common.CommonLocalLink.Offer, "winui.local-link.offer");
        views.Add(ViewKeys.LocalLinkReview, Common.CommonLocalLink.Review, "winui.local-link.review");
    }
}
