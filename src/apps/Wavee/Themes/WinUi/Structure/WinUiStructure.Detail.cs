// ── Themes/WinUi/Structure/WinUiStructure.Detail.cs — the Detail family's registrar (themes plan 6.2; P6 W6a) ───────────────────────────────────────
//
// W6a: the detail frame (the hero over the table at every width, the sticky 48 bar, the Huge aside), the album sub-contract (artist line and flyout, countdown,
// release panel, the trailing band, the aside's sections, the unresolved page), the artist page and its lightbox, and the discography page and style.
// WinUI's registrations win over the stand-in key by key.
//
//   Detail.Frame / Hero / Notice / VerticalTrailing / Insights / InsightsToggle   `Views\Detail\WinUiDetail*.cs`, `WinUiInsights.cs`
//   Detail.Rail / Detail.CompactRail                         NOTHING: WinUI has one composition (the hero over the table), its page-mode ladder never answers the
//                                                            two-column arm that mounts them (`Tiers.Detail.cs`)
//   Album.*                                                  `Views\Detail\WinUiAlbum*.cs`
//   Playlist.CoverArt / CoverEditor                          `Views\Detail\WinUiPlaylistCover.cs` (the face; the cover you may change, whole and where it bleeds)
//   Playlist.Editor                                          `Views\Detail\WinUiPlaylistEditor.cs` (the hero's title and description, W-Playlist)
//   Playlist.Daylist                                         `Views\Detail\WinUiDaylistStrip.cs` (the hero's countdown to the list's next edition)
//   Liked.ChipBar                                            `Views\Detail\WinUiLikedChipBar.cs` (40 chips at Compact, W-LikedSongs-Compact)
//   Liked.CoverPicker                                        `Views\Detail\WinUiLikedCover.cs` (where "Cover style" stands on a cover that bleeds)
//   List.FilterBar                                           `Views\Detail\WinUiListFilterBar.cs` (a list's own views and its Notes toggle)
//   Playlist.MixEditor                                       `Views\Detail\WinUiMixEditor.cs` (#48 M6: the transition editor, an inset expander card)
//   Pages.Artist, Artist.Lightbox, Pages.Discography         `Views\Artist\*`, `Views\Pages\*`

using FluentGpu.Theming;
using Wavee.Themes.Common;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

public sealed partial class WinUiStructure
{
    static partial void RegisterDetail(ViewRegistryBuilder views)
    {
        // ── the frame ──
        views.Add(ViewKeys.DetailFrame, WinUiDetailFrame.Template, "winui.detail.frame");
        views.Add(ViewKeys.DjPage, WinUiDjPage.Template, "winui.dj.page");   // the AI DJ's own page (Themes/Common/CommonDjPage.cs)
        views.Add(ViewKeys.DetailHero, WinUiDetailFrame.HeroTemplate, "winui.detail.hero");
        views.AddStyle(StyleKeys.DetailHero, WinUiDetailFrame.HeroStyle);
        views.Add(ViewKeys.DetailInsights, WinUiInsights.SheetTemplate, "winui.detail.insights");
        views.Add(ViewKeys.DetailInsightsToggle, WinUiInsights.ToggleTemplate, "winui.detail.insights-toggle");
        views.Add(ViewKeys.DetailNotice, WinUiDetailSeam.NoticeTemplate, "winui.detail.notice");
        views.Add(ViewKeys.DetailVerticalTrailing, WinUiDetailSeam.VerticalTrailingTemplate, "winui.detail.vertical-trailing");
        views.Add(ViewKeys.PlaylistCoverArt, WinUiPlaylistCover.ArtTemplate, "winui.playlist.cover-art");
        views.Add(ViewKeys.PlaylistCoverEditor, WinUiPlaylistCover.EditorTemplate, "winui.playlist.cover-editor");
        views.Add(ViewKeys.PlaylistEditor, WinUiPlaylistEditor.Template, "winui.playlist.editor");
        views.Add(ViewKeys.PlaylistDaylist, WinUiDaylistStrip.Template, "winui.playlist.daylist");
        views.Add(ViewKeys.LikedChipBar, WinUiLikedChipBar.Template, "winui.liked.chip-bar");
        views.Add(ViewKeys.LikedCoverPicker, WinUiLikedCover.PickerTemplate, "winui.liked.cover-picker");
        views.Add(ViewKeys.ListFilterBar, WinUiListFilterBar.Template, "winui.list.filter-bar");
        views.Add(ViewKeys.PlaylistTune, WinUiPlaylistTune.Template, "winui.playlist.tune");
        views.Add(ViewKeys.MixEditor, WinUiMixEditor.Template, "winui.playlist.mix-editor");
        views.Add(ViewKeys.MixLesson, WinUiMixLesson.Template, "winui.mix.lesson");
        views.Add(ViewKeys.MixTempoKeySheet, WinUiMixLesson.Sheet, "winui.mix.tempo-key");
        views.Add(ViewKeys.MixSeam, WinUiMixEditor.Seam, "winui.playlist.mix-seam");
        CommonNothing.Register(views, ViewKeys.DetailRail);
        CommonNothing.Register(views, ViewKeys.DetailCompactRail);

        // ── the album ──
        views.Add(ViewKeys.AlbumArtistLine, WinUiAlbumArtist.LineTemplate, "winui.album.artist-line");
        views.Add(ViewKeys.AlbumArtistFlyout, WinUiAlbumArtist.FlyoutTemplate, "winui.album.artist-flyout");
        views.Add(ViewKeys.AlbumCountdown, WinUiAlbumRelease.CountdownTemplate, "winui.album.countdown");
        views.Add(ViewKeys.AlbumReleasePanel, WinUiAlbumRelease.ReleasePanelTemplate, "winui.album.release-panel");
        views.Add(ViewKeys.AlbumUnresolved, WinUiAlbumRelease.UnresolvedTemplate, "winui.album.unresolved");
        views.Add(ViewKeys.AlbumTrailing, WinUiAlbumTrailing.TrailingTemplate, "winui.album.trailing");
        views.Add(ViewKeys.AlbumSections, WinUiAlbumTrailing.SectionsTemplate, "winui.album.sections");
        views.Add(ViewKeys.AlbumAside, WinUiAlbumTrailing.AsideTemplate, "winui.album.aside");
        views.Add(ViewKeys.AlbumTrailStack, WinUiAlbumTrailing.StackTemplate, "winui.album.trail-stack");

        // ── the artist ──
        views.Add(ViewKeys.ArtistPage, WinUiArtistPage.Template, "winui.artist.page");
        views.Add(ViewKeys.ArtistLightbox, WinUiArtistLightbox.Template, "winui.artist.lightbox");
        views.Add(ViewKeys.Discography, WinUiDiscographyPage.Template, "winui.discography.page");
        views.AddStyle(StyleKeys.Discography, WinUiDiscography.Style);
    }
}
