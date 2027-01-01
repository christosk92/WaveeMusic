# Theme contract history

What each version of the theme contract (`src/apps/Wavee/Theming/Contracts/ContractVersion.cs`) added, removed or
changed. A theme is built against one contract version; the rules for a minor and a major bump are in that file.

The release runner adds one section per release that changes the contract, newest first, from the change files'
`contract-note` lines (`changes/README.md`), and raises the version from their `contract:` field. Nobody edits the
version by hand.

The history before 2026-11-20 was written by hand in `ContractVersion.cs`. It is kept below as it was written, oldest
first: a version that names a branch (`pinned-home 1.117`) was numbered on that branch before it merged.

## 3.0 (Wavee 0.4.5)

- `AlbumAsideProps.Arrival` (new enum `AsideArrival`): an album's aside waits for the facts it opens on, then comes in
  as one piece; `DetailTierLayout.ReleaseInRail`: the release facts stay in the identity column while the aside is
  docked
- ArtistPageProps gains OnlyMeasuring (the body waits for the page's first measure alone) and Opening (how many times
  the page was opened), both optional
- `AudiobookView.LineKnown` can be true while a chapter has no length (`AudiobookChapterVm.LengthMs` 0): leave that
  chapter out of the line
- AudiobookPlace gains None: no place in the book, with empty texts instead of null ones
- AudiobookView gains LineStopped, optional: a chapter's length is missing and none is on its way, so a theme stops
  saying that the book's line loads
- `AudiobookView.NamesMissing` is false until no chapter's title is still to come
- `AudiobookView.Included` can be false with `Price`, `ListPrice` and `BuyLabel` all empty: a book that is neither in
  the plan nor for sale states nothing there
- `LibraryTierPolicy.NavWidthMotion` and `LibraryPageProps.LeftWMotion`, both optional: how the library's list goes from
  one tier's resting width to the next while the user has not set a width
- PodcastEpisodePageProps gains Retry, optional: asks again for an episode that did not come
- One set of full-screen views for every theme: a theme states StagePolicy.Plan, StageStyle and its LyricsPlayerRows.
  Gone: the view keys Queue.StageShelf and Stage.ArtistName, Backdrop, Face, FaceScrim, Hero, Identity, NowPlayingCard,
  Options, PictureChrome, Spectrum, TopBar and Transport; StagePolicy's aspect classes and tier metrics;
  StageCaptionVeil; the on-media members of LyricsInkRoles; ILyricsHost.OnStage (now OnPlayer) and Accent. New:
  Stage.Foreground, the style keys Player.Stage and Player.Lyrics, PlayerColours, PlayerSeekRequest,
  VideoPipProps.StagedCorner
- `IArtistReaderHost.FormWidth()`: the width the library's artist reader takes its form for, for a fold a view decides
  itself
- New view key Library.BookChapters (Classic and Zune register the book's page for it); AudiobookPageProps gains
  PlayingChapter, ChapterMenu, ColumnMenu and Retry, AudiobookView gains CanPlay and FinishedOn, AudiobookChapterVm
  gains NumberedName, Playable, Heard and Left, all optional
- AudiobookChapterVm gains Reached (optional): the listener has been in the chapter, and its length is not known yet
- LibraryTierPolicy gains NewEpisodeMarks and BookProgressMarks, LibraryNavMetrics gains NewMark and BookMark, all
  optional: a structure can mark the library's lists, and the app asks for what the marks need only then
- LibraryShowEpisodesProps gains PlaySmart, ShowMenu, CoverDrag and Retry, and PodcastSmart gains NextOn, all optional:
  what a library column headed with its show plays, opens as a menu, drags and asks for again
- LibrarySavedEpisodesProps gains PlayFrom, OpenShow, EpisodeMenu, EpisodeDrag, RetryEpisode, Retry and OldestFirst,
  LibraryEpisodesFeed gains Load, LibraryEpisodeRow gains Episode, Load, ShowUri and PlayedAt, and LibraryNavMetrics
  gains EpisodeTrail, all optional: a structure can draw Your Episodes as a list of its own
- One mini player for every theme: MiniPlayerProps and MiniPlayerStyle are rewritten (MiniShape, MiniDrawer, MiniPlace,
  MiniLyricsView are new; the old faces, rail, deck and flyout members are gone). MiniLyricsState and MiniLyricsFrame
  moved to HomeBoardProps
- RightSlot.View and PlayerBarSlots.ViewSplit are NowPlaying, PlayerBarView.ViewMenu is gone, and the bar's order ends
  in Mini, Expand; VolumeSlider.Create takes the slider's parts
- PodcastShowPageProps gains Retry, optional: asks again for a show whose facts or episodes did not come
- HeroParts.BandVerbs (a list's band words without Play), ArtistTierPolicy.ProfileBandClearance (a profile that pins
  another bar than the artist page)
- `LibraryNavMetrics.LeadW` and `LibraryNavMetrics.WidthMotion`, both optional: how wide the lead before the library's
  list is, and how the list goes to the width the page has room for; `LibraryPageProps.LeftWMotion` is there for a width
  the user has set, too

## 2.13 (Wavee 0.4.4)

- Deck.BleedFitsPane (a context, unset by default): under it a panel's edge-to-edge canvas and the layers that end it
  never run past the pane's foot
- FileDropProps gains an optional ContentSize (the page's size): the drop panel fits inside it, and CentreOffset is the
  page's centre between a docked sidebar and an open docked pane
- SeekRailProps.Scrubs (a hairline that seeks) and ISeekRailHost.PointerOn (the pointer hovers or scrubs the rail)
- ProfileMenuProps.Parts (optional): the account menu's actions by name (ProfileMenuParts), for a theme that places them
  itself
- PanelTierRule.DockYields, NavYieldRoom, CeilingFor and NavYieldsAt (optional, defaulted: a docked pane that narrows to
  keep the page its floor, the nav pane that yields to it); DetailTierPolicy.CompactColumn (optional, false: a Compact
  content column reads the Compact detail layout)

## 2.12 (Wavee 0.4.2)

- PlayerBarProps gains optional RemainingClock and MixStatus builders.
- ChromeBudget.ReserveSearchSpace lets a theme reserve its search field before sizing the scrollable tab lane.
- PlayerBarView exposes an optional artwork identity for live covers.
- LibraryPlaylistHeadArgs gains an optional More flag: the head may draw a button that opens the playlist's menu.
- BandPlaylists gains an optional Create action.

## 2.11 (Wavee 0.4.1)

- PlayerBarProps gains optional RemainingClock and MixStatus builders.
- ChromeBudget.ReserveSearchSpace lets a theme reserve its search field before sizing the scrollable tab lane.
- PlayerBarView exposes an optional artwork identity for live covers.
- BandPlaylists gains an optional Create action.

## 2.10 (Wavee 0.4.0)

- Dialog.ColourEditor (ViewKeys.DialogColourEditor) with ColourEditorProps and ColourEditorDraft: the custom colours
  editor body (#184)
- FileDropProps gains optional Zones, Hot, CentreOffset, PanelTarget and ZoneTarget, and the new DropZoneLook record:
  the drop panel's zones and targets
- LocalFilesEmptyProps gains optional Find (an Element); new key LocalFiles.Find with LocalFindProps and LocalFindRow:
  the Find music on this PC card
- LocalCollectionView gains LooseSongs; LinkView gains Finding; TrackDrawerBodyArgs gains optional Link
  (TrackDrawerLink: a file's Spotify section); LocalLinkPage.OpenOptIn takes an optional song (#240)
- LocalFolderNode gains an optional trailing Path (the folder's full path); Name is now the folder's own name for a
  music folder too (#240)
- LocalFolderMenus (a folder's menu and the Folders browser's empty-area menu, built by the core) and an optional
  LocalCollectionPageProps.FolderMenus (#240)
- LocalSongCard (new); LocalShelfGroup gains optional Songs; LocalDecade gains Songs; LocalCollectionView gains
  RecentSongsThisMonth and LosslessLoose (#240)
- LocalArtistSort (new); LocalCollectionPageProps gains ArtistSort, SetArtistSort and the writable cells ListView,
  ListSize and Filter (Func<Signal<T>>); LibraryActivity gains Running, LineKind and PageLine (app types, not theme
  contract) (#240)
- TrackDrawerEntry gains an optional Label; the drawer's entry kind 4 (DrawerRules.FileKind) is a linked file on its
  Spotify song; Track.HasLinkedFile; LinkEvidence.LengthsDiffer (#240)
- LocalLink.Rename (ViewKeys.LocalRename) with LocalRenameProps and LocalRenameField: the rename dialog's body; a drawer
  entry's Label can now carry 'Plays by default' (#240)
- LocalCollectionPageProps gains Selected, Pick and Pane; LibraryAlbumPaneProps gains Saveable and Openable;
  LibraryAlsoByModel gains Heading (#240)
- LocalShelf and LocalShelfSlot; LocalCollectionPageProps gains Shelves, ShowShelf, MoveShelf and Drop;
  LocalCollectionView gains HiResSongs and LastScanTicks; LocalFilesReviewRow gains RemoveLabel and Remove; INavRowHost
  gains RouteDropSpec; LocalTagSet gains SampleRate, BitsPerSample and Channels, LocalEntry gains FirstSeenTicks (app
  types, not theme contract) (#240)
- INavRowHost.InDrawer; view keys LocalFiles.Empty, LocalFiles.Scan, LocalFiles.Pill, LocalFiles.Review with their props
  (LocalFilesProps.cs); optional TrackUnavailableBarArgs.SecondaryLabel/Secondary and
  TrackChromeTemplates.UnavailableBarExtentWithSecondary
- ViewKeys.LocalCollectionPage (Pages.LocalCollection) and LocalCollectionPageProps with its view records
  (LocalCollectionView, LocalAlbumCard, LocalArtistCard, LocalFolderNode, LocalSongItem, LocalShelfGroup, LocalDecade,
  LocalFolderChip, LocalShare, LocalInsights, LocalCollectionVerbs) and enums (LocalPivot, LocalAlbumSort,
  LocalLibraryPhase, LocalChipState, LocalAddedWhen); the props carry the Local Files onboarding, first-scan flag and
  scan line as delegates
- LocalCollectionPageProps gains optional Link (LocalLinkPageProps); new view keys LocalLink.Offer, LocalLink.OptIn and
  LocalLink.Review with their props records (LocalLinkProps.cs); the track drawer's entry kind 3
  (DrawerRules.SpotifyKind) is the Spotify version of a linked file
- TrackDrawerBodyArgs gains VersionCard (TrackDrawerCardWiring: the card's context handler, keys and title);
  TrackDrawerEntry gains Picture and Wide; MenuOptions gains VersionCard (#240)
- ViewKeys.MixLesson now carries the Learn Mix dialog (MixLessonProps rewritten; the page, MixEditorProps.Teach and the
  timeline's layer view never shipped and are gone); ViewKeys.MixTempoKeySheet with MixTempoKeyProps (the tempo and key
  sheet); MixEditorProps.TempoKeyInfo and .TempoKeyInfoLabel (optional: the editor's door to the sheet) (#48)
- MixEditorProps gains optional CompatWarning, TempoKeyInfo and BeatmatchReason; MixReadout gains OutClock and InClock
  (#48)
- QueuePanelProps / QueueStagePaneProps gain MixLine and CrossfadeNote (strings, "" = none) for the queue's Mixing line
  and the Crossfade row's note (#48)
- TrackChromeStyle.MixCommand(label, on, onClick), a default member (the labelled command), for the list bar's Mix
  toggle; ViewKeys.MixSeam with MixSeamProps (the transition chip between two rows); PanelMode.Transition and
  PanelProps.TransitionBody (optional) for the editor in the right panel; ViewKeys.MixLesson with MixLessonProps (the
  Learn Mix dialog: 48-learn-mix-dialog.md), MixEditorProps.Learn (optional: the editor's Learn how button),
  HintSurfaces.MixBar (#48)
- ViewKeys.DjPage (Pages.Dj) with DjPageProps, IDjPageHost, DjPhase, DjStation, DjSong, DjEarlier and DjWord (new)
- PlayerBarView gains ShuffleLock and RepeatLock (string?, the tooltip saying why), ProgressSuppressed (bool: an AI DJ
  narration's progress is not shown) and Dj (DjChrome?); StageTransportFacts and PanelTransportFacts gain ShuffleLock
  and RepeatLock, StageTransportFacts.Dj; DjChrome and QueueSegment (new); QueueProps.ShuffleLock, RepeatLock, Segments
  and SegmentOf; QueueSlot.IsSegmentHeader (a NextUp header slot whose Pos is a segment index);
  MiniPlayerProps.SpokenText (Func<string>, defaults to ""); a narration row's QueueRowText names no uri
- PlaylistCoverEditorProps gains an optional TakesDrop gate (the cover's drop CanAccept: image files only).
- No member changed: DetailFactsStyle.ArtistRow's doc now says the core adds no tooltip to the row (it used to wrap
  one). (#274)
- ViewKeys.LibraryShowEpisodes (Library.ShowEpisodes) with LibraryShowEpisodesProps: the library's plain episode list of
  a picked show
- ExplainerProps gains optional StillPath (the clip's packaged first frame) and ClipKey (its place on the media origin,
  fetched by SettingsExplain.ClipLayer)
- SetupTermsProps gains an optional Usage (SetupUsage: the exact body, the policy date, the policy link); null draws no
  usage card.
- the optional BandProps.Playlists (BandPlaylists, BandPlaylist, BandPlaylistOrder: a band's playlists pivot);
  PaletteProps.Scope, .Placeholder, .Layer, .NewJump, .JumpKey with PaletteScope and IPlaylistJumpSession (the palette's
  playlists scope, the jump layer); ShellCapabilities.PaletteLayer; PageSwap.PivotFromRight / PivotFromLeft

## 2.9 (Wavee 0.3.13)

- ViewKeys.ShellRateNudge with RateNudgeCardProps (RateNudgeView, RateNudgeGlyph); optional
  AfterUpdatePlateProps.RateDoor (RateDoorLine)

## 2.8 (Wavee 0.3.12)

- the optional `PlayerBarProps.LosslessFormat` (the playing stream's badge, such as FLAC 24/96, while a lossless stream
  plays on this device; null otherwise) (#227)
- the optional `DetailAsideProps.StoredWidth` / `.CommitWidth` (the aside's remembered width per kind; a structure draws
  a grip on the aside's edge and commits the width on release; 0 = never dragged) (#229)
- the optional `TrackUnavailableBarArgs.Dismiss` / `.DismissLabel` (the unavailable bar's close button, per list until
  the app restarts) (#231)
- the optional `HintProps.DismissLabel` (a hint's own words for its dismiss, such as Keep it on the Lossless badge's tip;
  null = the theme's usual Not now or close glyph)

## Before 2026-11-20 (hand-written, oldest first)

1.1 (tuned Classic CT4): `LyricsState.Offline` and the optional `LyricsLinesStyle.Offline` picture; `PlayerBarSlots.VideoSplit`
(the video split button's own level bit; it used to ride `Queue`).

1.2 (tuned Classic CT1c): the omnibar model's `SuggestionsOpen`, `FieldExpanded`, `FieldSettled` and `ReportFieldWidth` (the field
eases to its focused width and the title bar re-pushes its regions once it settles). Members nothing used any more were removed
before any external theme existed: `ShellTitleBarProps.ToggleTheme`, `SearchSuggestionsProps.AllowNarrow`, `ShellSearchProps.Avail`,
and `ShellSearchProps.FieldWidth` takes no measurement (`Func<float>`).

1.3 (tuned Classic CT3a): `SidebarRowShape.EntityText` (the covers-off text row), the optional `NavPanePolicy.ShowCovers`, and
the nav row host's `UnpinAction` (the row's Unpin button).

1.4 (tuned Classic CT5c): the track row lanes lose the film lane — `Track.ColumnSet.Video`,
`TrailingColumns.Video` and `CellKey.Video` are gone (a video is the glyph after the title in both row styles) — and a row
template reads `Track.HasVersions()` for the versions chevron, `Track.DurationLabel` / `Track.WithheldReason` for the
duration lane. `GridOptions.HeartRevealOnHover` / `EagerRowOptions.HeartRevealOnHover` are removed: every heart lane reveals.
Removed before any external theme existed, as 1.2 did.

1.5 (tuned Classic CT5b): the optional `DetailRailProps.Shown` (the list's shown / total count for the rail's "(filtered)" line) and
`DetailFrameProps.Sheet` on the two-column arm too (the insights sheet over the list on every facts page). The list bar's command kit
(`ITrackCommandKit`, internal) takes `Bar(left, view, search, tail)` and lost `Separator`, `Trail`, `SortCaret`, `DensityLabel` and
`DensityPanel` (Row size, Select and the sort caret left the bar); `TrackRowSkin.PadX` went with the Classic row divider's inset (the
header rule, the plates and the dividers share one left edge, V10). No external theme exists yet.

1.6 (tuned Classic CT6b): the optional `CoverVeilProps.Hold` (where a horizontal veil's hold ends: the artist hero's copy edge).

1.7 (tuned Classic CT9): the optional `ThemePolicies.Artwork` (`ArtworkColorPolicy`: whether the page accent and the now-playing colours
follow the artwork) and the optional `WashRoles.Rich` (`WashStrength`: a stronger wash level's hero, shelf, tone-plane and tint pairs). The
wash reads take the level (`R.Wash.HeroAlphaAt(rich)` and its siblings, `ShellTintFromScheme(scheme, rich)`); the level-less reads
`HeroAlpha`, `ShelfAlpha`, `PageTonePlaneAlpha`, `ShellTintAlpha` and `ShellTintFromScheme(scheme)` are removed before any external theme existed.

1.8 (tuned Classic CT8): the `Overlay.OfflineVacancy` key and its `OfflineVacancyProps` (the offline voice of a page with nothing
saved: a page-scale error vacancy speaks it while the session is offline). The offline lane (`ContentStateKind.OfflineLane`) now
stands in the flow above the page instead of floating over it.

1.9 (tuned Classic CT6a): a page with no rail (`Detail.Config.Rail` false, Liked Songs, D16) — the optional `DetailFrameProps.Head`
(`DetailHeadProps`: the title and meta over the list), `LikedChipBarProps.Inline` (the chips ride the page bar, D8) and
`TrackRowSkin.Quiet` (a quiet list's full-width plate). The command kit (internal) gains `PageLead` and `Bar`'s optional `middle`; the
chrome record gains its `GroupHeader` (the date groups' head).

1.10 (tuned Classic X2 follow-up): the optional `LibraryAlbumPaneProps.Columns` (the lanes the library pane's embedded table will lay out for
the row style; its counted shimmer and header shim stand on them). `Track.EmbeddedColumns` / `EmbeddedTracks` take the style.

1.11 (P3t TC9, overlays at every tier): the optional `ThemePolicies.Overlays` (`OverlayPolicy`: per width band the dialog card's fit, the toast lane's dock, the
vacancy's type, the standalone selection bar and whether context menus open as a bottom sheet) and the `Overlay.ContextSheet` key with its `ContextSheetProps`.

1.12 (Classic frame tiers TC1): `ChromeRowState.TabCount` / `.TabMaxWidth` (the Compact title bar's tab-count button and the tier's
tab cap), the optional `ChromePolicy.Compact` / `.Huge` budgets with `ChromeBudget.TabsAsCount`, and `ctx.TierReader()` (the window
tiers for a bound channel of a template that renders once).

1.13 (Classic stage tiers TC3): `StagePolicy.Aspect` (`AspectThresholds`) is three engine `TierLadder`s (width, height, ratio) instead of
seven floats, and `StagePolicy` gains the optional per-window-tier `StageTierMetrics` (`Metrics`, `Compact`, `Small`, `Huge`: the transport
card's height and gutter, the lyrics pane's type range) with `MetricsFor`. The float members are removed before any external theme existed.

1.14 (Classic detail tiers TC5): the optional `ThemePolicies.DetailTiers` (`DetailTierPolicy`: per window band the track table's Compact
form and lane caps, the docked insights pane, the rail's resting width, the hero action row, and the rail title's cap per height rung), the
detail sub-ladder ids `DetailLadders` a structure's `TierPolicy.Ladders` names, the optional `Track.ColumnSet.Compact` (the Compact row
form), the optional `DetailInsightsProps.Docked` (the insights pane as a column beside the list), the optional `ContextSheetProps.Content` (a card body in the sheet: the filter card at Compact), `Track.RowMetrics.ShowDuration` and the internal kit's `ITrackCommandKit.CommandEdge`.
The page-mode and table ladders' numbers left the core (`Detail.Breakpoints.ModeFor` / `TierFor` and their nominal forms are gone).

1.15 (Classic player bar and panels per tier, TC2): `PanelPlacement`, `PanelView.Placement` / `.UnmountWhenClosed`, the optional `PanelProps.ShowMode`, the
frame's optional second docked pane (`ShellFrameProps.PanelPlacement`, `SecondPanel`, `SecondPanelOpen`, `SecondPanelWidth`,
`SecondGapWidth`, `SecondReservedWidth`), the policies' per-window-tier rules (`PanelPolicy.Tiers` / `PanelTierRule`,
`PlayerBarPolicy.Windows` / `PlayerBarWindowRule`, `ChromeBudget.TrailingInDrawer`), the mini player bar's `PlayerBarProps.ProgressLine`
/ `OpenNowPlaying` and `SeekRailProps.Hairline`, `ChromeRowState.TabsHidden`, the drawer's account row (`NarrowDrawerProps.ShowAccount`,
`.Account`, `DrawerAccountProps`) and `ProfileChipProps.Drawer`. `PanelPolicy.InlineMin` (the old fit test's content floor) is removed:
docking follows the window tier. Removed before any external theme existed, as 1.2 did.

1.16 (Classic collection tiers TC7): `LibraryPageProps.SetPageWidth` and `.Kinds` (`LibraryKindChip`) replace `IsCollapsed` / `SetCollapsed`: the structure's
layout ladder (`LibraryLadders.Layout`, a named sub-ladder of its `TierPolicy`) over the page's measured width decides the one-column drill-in, resolved by the
core host through `UseTier`. The two members are removed before any external theme existed, as 1.2 did.

1.17 (Classic screens TC8): the optional `DialogFit.FormWidth` and `DialogFit.CommandHeight` (a structure's card width and 40-DIP command row for the report and crash
form dialogs), `DialogFit.FormCardWidthFor` / `FormBodyWidth`, and `OverlayFit.ShowForm`, the door both form dialogs open through.

1.18 (Classic artist and people pages per tier, TC6): the optional `ThemePolicies.ArtistTiers` (`ArtistTierPolicy`: the artist and profile heroes' metrics per
sub-tier and window tier, the Top-tracks chart's columns, the profile list's narrowest card), the sub-ladder ids `ArtistLadders` (the hero, the library artist
reader, the profile list) a structure's `TierPolicy.Ladders` names, the optional `ArtistHeroMetrics.PhotoHeight`, `Controls.FollowToggle.Size` and the sized
`Controls.PlayButton` / `PrimaryButton`. The hero ladders and heights left the core (`ArtistHeroLayout.TierFor` / `For` and their constants,
`ProfileHeroLayout.For` / `Make`, `ArtistSections.TopBandWide`, `ReaderShape.Narrow` / `Medium` / `MediumBelow`, `ProfileGridFit.ShowsStrip` / `MinCell`);
removed before any external theme existed, as 1.2 did.

1.19 (compact control sizes): the engine's stock controls reach the 40-DIP target, so the structure sets their own knobs: `DialogFit.CommandSize`,
`.CommandMinWidth` and `.UniformCommands` (every dialog's command buttons per band, through the engine's `ContentDialog.CommandSize` /
`CommandMinWidth` / `UniformCommandWidths`) replace `DialogFit.CommandHeight` and the hand-built form command row; `OverlayLayout.MenuSize` (the anchored menus' rows); the optional `ToastDock.Lane` (the
engine's `ToastLaneStyle`: the lane's side margin, card widths and action size, provided as `Toast.Lane`). `DialogFit.CommandHeight` is removed
before any external theme existed, as 1.2 did.

1.20 (the Compact overlays fix): the optional `PanelProps.Transport` (`PanelTransportProps`, `PanelTransportFacts`: the transport the now-playing sheet
carries, since the sheet covers the player bar).

1.21 (the Huge detail and library layouts): the optional `DetailFrameProps.Aside` (`DetailAsideProps`: a page's right aside column at a tier whose
record docks one), the core slot `Detail.FrameSlots.Aside` and the `Detail.AsideDocked` context, the `Album.Aside` key (`AlbumAsideProps`), the optional
`DetailTierLayout.AsideDocked` / `.InsightsRestOpen` and `DetailTierPolicy.HugeWide` / `.HugeWideRung` (the Huge 4K record), `AboutLayout.Aside`,
the optional `NavPanePolicy.HugeWidth` (the sidebar's width at Huge while the user never resized it), `ThemePolicies.LibraryTiers` with
`LibraryTierPolicy` (the navigator's default width per tier while the user never dragged it), and `ThemeState.IsCustomized`.

1.22 (the remaining artist and stage items): the optional `ArtistTierPolicy.ChartRows` (the chart's rows per column per tier), `DiscographyMetrics.Drawer`
(`Album.DrawerShape`: the album drawer's columns, pitch and head per tier) with `Album.DrawerVerdict.Pitch`; the stage's `StageTierMetrics.GalleryToFoot` /
`.UpNextW` / `.ArtBarsH` / `.IdentityCard` / `.GalleryOnDemand`, `StagePolicy.HugeWide` / `.HugeWideRung` / `.IsHugeWide`, `StageLayers.UpNext`,
`QueueStagePaneProps.Aside` and `PanelProps.VideoTitle` (`PanelVideoTitleProps`, `PanelVideoTitleFacts`). `ArtistChartSkeletonArgs.For` takes the tier's
columns and rows, and `DrawerVerdict` gains its positional `Pitch`; changed before any external theme existed, as 1.2 did.

1.23 (the facts a view is drawn in): the style builders the core's components call outside any view context take the tiers of the facts
that component is drawn in (its root's `ThemeFactsContext`, never the process's last window): `DetailHeroStyle.Skeleton` gains a `TierFacts`
argument and `DiscographyMetricsTemplate` an `in TierFacts` one (changed before any external theme existed, as 1.2 did), and
`ITrackCommandKit.In(in TierFacts)` (a default member: a kit with no tier rules is itself) hands the table a kit drawn in its tiers.
`TierContext.DrawnIn` is the component-side reader.

1.24 (the remaining board items on the detail pages, Home, Search, Settings, the library and the now-playing sheet): the optional `PanelTransportProps.Source`
(`PanelSourceFacts`: the sheet's "Playing from" header), `.Device` (`PanelDeviceFacts`) and `.ToggleDevicePicker` (its Devices door); the unavailable-songs bar
(`TrackUnavailableBarArgs`, `TrackUnavailableBarTemplate`, the optional `TrackChromeTemplates.UnavailableBar` / `.UnavailableBarExtent`, over the core's
`Track.UnavailableTally`, `FilterModel.HiddenByPlayable` / `.OffersHide`: "Hide them" turns on `FilterFlags.PlayableOnly`); the optional `DetailTableTier.ListIndex`
with `Track.ColumnSet.IndexHidden` / `Track.Lanes.IndexHidden` (a row form with no "#" lane), `PlaylistRecsProps.Lead` (`PlaylistRecsLead`: an empty
playlist's search lead), `VerticalItemRole.Recommendations` and the optional `recommendations` argument of `Detail.VerticalLayout.ItemCount` / `RowSlots` /
`ItemRole` (the vertical arm's Recommended songs), the internal kit's `ITrackCommandKit.SortCommand`; the optional `FacetRowProps.ToggleFriends`,
`SearchBodyModel.ArtistRail` and `SearchPageProps.SelectArtists`; and `LibraryTierPolicy.SmallNavWidth`, `.SmallReaderNavWidth`, `.SmallCardCellMin` and
`CardCellMinFor` (the Small navigator and its card floor; `NavWidthFor` answers at Small too). `LibraryShowPaneProps.Primary` takes the button's `ControlSize`
(the 40 command row at Compact): a changed signature, made before any external theme existed, as 1.2 did.

1.25 (the last Classic gaps): the optional `PanelTransportProps.DevicePickerRequest` (a request, such as a toast's "Choose device", that the
now-playing sheet answers by opening its Devices door's picker), and the library grid's per-tier gaps (`LibraryGridGaps`, `LibraryTierPolicy.CompactGridGaps` /
`.SmallGridGaps` / `.StandardGridGaps` / `.HugeGridGaps` and `GridGapsFor`; null keeps the core's 8 / 8).

1.26 (P5 round A, the seams Zune needs): the role vocabulary: twelve `TypeRoles` members (Panorama, PanoramaCompact, Hero, Pivot, SubPivot,
Numeral, NumeralLarge, NowPlayingDisplay, Wordmark, LyricsLine, Heading, QuickplayHead) with `PanoramaSize`, `WithPanorama` and `WithBigNumerals`,
`ShapeRole` / `ShapeRoles` with `WaveeStyleRoles.Shape` and `R.Shape` (a non-colour role), and `StyleMetrics.DockedPane` / `.DockedPane4K` /
`.PaneItem` / `.CardGap` (positional constructors changed before any external theme existed, as 1.2 did); page chrome row 2: `PageChrome.Views` /
`.Actions` / `.Backdrop` / `.CurrentView`, `PageView`, `PageAction`, `PageActionKind`, `PageBackdrop`, `PageChromeRow` and the `PageChromeSink`
context; the band: `NavPaneProps.Band`, `BandProps`, `BandDestination`, `BandPin`, `PageScroll` and `PageScrollDirection`.

1.27 (P5 round B): `Track.RowState.OnThisPc` (optional, false by default: the track's audio is fully cached here with its key saved; a
display fact, no offline playback), which every row contract carrying the row state passes through; Browse's bands answer row 2.

1.28 (P5 round D): the `Home.Quickplay` key (`HomeQuickplayProps`: the band's pins, history and new releases at the top of Home;
Classic registers Nothing for it).

1.29 (P5 rounds E-F): docked panes per tier: `PanelArrangement`, `DockedPane`, `PaneSide`, `PanelModeSet`, `PanelTierRule.Panes` /
`.Arrangement` / `.DocksThree` and `MaxDocked` 1-3, `PanelPolicy.ArrangementAt` / `.PaneAt`, `PanelView.Beside` / `.Linked`,
`ShellFrameProps.DockedPanes` with `DockedPaneProps` (`RailWiring.QueuePane` removed: the core's hard-wired queue pane becomes the
tier's arrangement; Classic's rule docks exactly as before); `ChromePolicy.Small` and `OverlayPolicy.Small` (null keeps Standard's).

1.30 (P5 round G): `PageChromeRow.Title` (a detail page's entity name folds into `PageChrome.Title`), `ShellTitleBarProps.OnSearchRoute`
(the Search route is on screen), `ArtistTierPolicy.BandClearance` (where a pivot click parks a section; Classic keeps 56).

1.31 (Zune fidelity): `ArtistTierPolicy.ChartRowShape` / `.ChartBalanced` with `ArtistChartRowShape`, `ArtistChartStyle.HeaderWith`
(`ArtistChartHeaderArgs`), the chart row / cell / skeleton args' optional row-shape and column fields (defaults keep Classic's).

1.32 (Zune fidelity): `DetailTableTier.HoverActions` (no heart or "..." lane: both stand in the time lane on row hover, `ColumnSet.HoverActions`) and
`DetailTableTier.OneLineTrim` (an album's one-line rows stand this far under the density's row).

1.33 (Zune fidelity): `LibraryTierPolicy.GroupAlbumsByArtist`, `LibraryPageProps.Groups` (`LibraryGroupsProps`, `LibraryGroupSet`,
`LibraryGroupRow`) and `LibraryPageProps.Count` (the library's albums grouped by artist; Classic publishes no groups).

1.34 (Zune fidelity): `IArtistReaderHost.ReadReleases` / `.AlbumPane` with `ArtistReaderRelease`, `LibraryTierPolicy.GroupPaneFrom`,
`LibraryGroupsProps.Play` / `.Shuffle` / `.Open`, `LibraryGroupSet.SelectedArt` / `.SelectedSongs`.

1.35 (Zune fidelity): `SettingsPageProps.OpenSection` / `.OpenTab` / `.CloseSection` (the settings route carries the open section).

1.36 (Zune fidelity): `LibraryTierPolicy.PodcastsEpisodesFirst` / `.PlaylistsMasterDetail`, `LibraryPageProps.Episodes` (`LibraryEpisodesProps`).

1.37 (Zune fidelity): `ConcertDetailView.ShareUrl` / `.PlayLineup` / `.OnSale` (the event's share, play-the-lineup and on-sale verbs).

1.38 (Zune fidelity): the stage context's `ToggleSecondLine` / `HasSecondLine` / `SecondLineOn` / `ResyncLyrics` (the lyrics bar's
translate and resync words).

1.39 (Zune fidelity): `ViewKeys.StateVacancy` with `VacancyProps` (the shared empty / error / offline picture; Classic registers
`Controls.VacancyDefault`, today's look).

1.40 (Zune fidelity): `LibrarySavedEpisodesProps.Feed` / `.PlayEpisode` / `.OpenEpisode` with `LibraryEpisodesFeed` and
`LibraryEpisodeRow` (the podcasts library's own episodes feed; Classic keeps its table).

1.41 (Zune fidelity): `VideoFullscreenProps.Artists` / `.SwitchToAudio` (the fullscreen video bar's title line and audio switch).

1.42 (Zune fidelity): `DialogFit.TitleSize` / `.CloseMark` (a theme's dialog title size and close mark).

1.43 (Zune fidelity): `TimeLabelProps.Widest` (the widest the label prints for the track: a theme reserves it), `QueueStagePaneProps.Player` (the shuffle and repeat verbs)
and `QueueRowText.Album` (the Up next page's album column).

1.44 (Zune fidelity): `TrackChromeTemplates.HidesChromeOnEmptyLead` and `Detail.ListCount.EmptyLead` (an empty list showing its
recommendations lead drops its heading, toolbar and column header where the theme asks).

1.45 (Zune fidelity): `PipBounds.OverlaysContent` (the floating video card floats over the page instead of reserving its height).

1.46 (Zune fidelity): `QueueProps.History` with `QueueHistoryRow` and `IQueueVerbs.PlayHistory` (the tracks played before the current one, newest first: the Up next
page's "played before this"), `ConcertDetailView.Interested` / `.ToggleInterested` (the concert page's local "interested" mark).

1.47 (Zune fidelity round 2): `TrackRowSkin.Dimmed` (the row's dim state, so a skin dims the check lane with the row).

1.48 (Settings sections): `SettingsPageProps.Area` / `.AreaCell` / `.OpenArea` (the page's twelve sections, `Settings.Area`, each a list of document sections),

1.49 (Zune panel wash): `PanelProps.CoverUrl` (the playing track's cover url, so a theme tints the panel's surface from it).

1.50 (Zune cover wash): `PageBackdrop.TallWash` (a cover page asks for the tall single wash the boards draw behind its hero; Home and the rest keep the band-height one).

1.51 (P6 wave 1): `ControlRole`/`ControlRoleTable`/`CommandButtonStyle.LabelMode` and `WaveeStyleRoles.Controls` (WR); `ShellCapabilities.HiddenTabStrip`/`CyclesTabs`, `SettingsGrouping`/`ThemePolicies.Settings` and `SettingsPageProps.Grouping/Group/OpenGroup`, `LyricsLinesStyle.StageDepthBlur` and `BlurPolicy.ResolveFor(setting, onStage, styleBlur)`, `StageTierMetrics.Layouts`, `DockedPane.Tabs` and `PanelProps.ShowPaneTab` (WK).

1.52 (P6 wave 2): `NavPanePolicy.WideMode` and `NavRowKit.Footer` (W2b); `DetailTableTier.HeartTrailing`/`KeepDuration`/`VersionsLane`/`DurationWidth` and `Track.ColumnSet.DurationKept`/`DurationWidth` (W3).

1.53 (P6 wave 3 + fixes): `HomePageProps.Greeting` (W5); `DetailTierLayout.PageInsetX`/`BandHeight`/`AsideInHero`/`FansInBand`/`BandOf`, `AlbumAsideProps.Artists`/`AlbumTitle`, `ArtistTierPolicy.SplitDetailTabs` (W6a); `DialogFit.ReportWidth`/`PlateRadius` and the `report` parameter on `FormCardWidthFor`/`FormBodyWidth`/`OverlayFit.ShowForm` (W8a); `PanelTierRule.DockContentFloor`/`DockHold`/`PlacementAt` (W4a); `SurfaceShape.Flush`, `SurfaceGeometry.ShelfHeight(.., flush)`/`PlateInsetX`, `SurfaceParts.InnerOf(.., flush)`, `HomeCards.ShelfCell(.., flush)`; `ITrackCommandKit.FindCommand`/`SelectCommand`, `NavRowKit.AdoptiveRoute` and `SidebarPillAnchor.Adopted`, `Controls.ArtistAboutCard(.., follow:)`; `LyricsHeaderFacts.TrackTitle`/`SyncLine`, `LyricsLinesStyle.Rail`/`LyricsRailForm`, `ILyricsHost.OnRail`; `LyricsLinesStyle.StageRows`/`LyricsStageRows`; `PanelPolicy.DockGap`/`PaneGap` (the gaps the frame lays beside the docked panes, which the content-width estimate counts).
`Settings.PartsOf` / `AreaSlugs` / `AreaFromSlug` / `HomeArea` / `FirstTab`, the document tabs `Tab.Account` / `.Devices` / `.Keyboard` / `.Feedback` (with their rows and
`Settings.Shortcuts`), and the document section "Playback" of the Playback tab. `SettingsPageProps.Tab` / `.TabCell` / `.OpenTab` stay as superseded adapters over the area.

1.54 (audit C0): `VideoPipProps.ToDocked` / `ToSeparateWindow` (the mini player's own placement buttons, W-Video: "Dock in rail" where the rail fits, else "Play in a separate window"); `ShowPrimaryArgs.Empty` (a show with no episodes draws its play verbs disabled).

1.55 (audit B6): `ShowReaderStyle.NarrowToolbarGlyph` (the toolbar's glyph edge under the reader's narrow arm, summed by `ShowToolbarLayout.For`'s new `narrowGlyph`: Classic's 40 Compact targets).

1.56 (audit B4): `VideoFullscreenProps.Transport` (the fullscreen surface owns the transport: the theme draws the on-media strip in its chrome).

1.57 (audit B3): `VideoPopOutProps.Strip` (the pop-out's on-media strip, stacked over its poster); `StageTransportProps.Next` and
`StageNextFacts` (the track up next, the boards' "next · …"); `StageIdentityProps.Marquee` (a one-line stage title scrolls under the
marquee preference).

1.59 (audit B7): `PageChromeRow.ViewsPending` / `PageChrome.ViewsPending` (a page whose views are still loading: a band keeps row 2's place) and
`PageAction.Reserve` (a word action's other word: a theme holds the wider of the two, so follow / following never changes the action's width);
`ConcertDetailProps.Failed` / `.Retry` (a concert row whose ask failed is the error vacancy with Retry, never the skeleton forever);
`LibraryPageProps.CountKnown` and `LibraryGroupSet.Known` (no count beside a loading library); `NotificationsProps.Loading` (a feed still loading
draws its skeleton, not "Loading...").

1.62 (audit B5a): `BandProps.Section` (the destination a detail page lives under, from its trail: the band lights "library" over an album);
`PageCrumb.Word` (a crumb that is the core's word, not a name: a theme may re-case it); `StyleKeys.LibraryPlaylistHead` with `LibraryPlaylistHeadStyle` /
`LibraryPlaylistHeadArgs` (the library playlists reader's head as a theme draws it); `AlbumTrailStackProps.Name` (the name a stack's title carries);
`BrowseCategoryProps.Color` / `.Parent` (a category page's own colour and the page it was opened from).

1.63 (audit B3bc): `SurfaceStackBodyTemplate` takes the shelf card's live width (`IReadSignal<float>? liveWidth`): a shelf body binds its
sizes to it, so a card width change re-lays the card out instead of re-rendering it; the stack's label block is width-free.
`StageArtistNameProps.Pane` (the Artist layout's "about the artist" block reads the Artist pane's facts and verbs).

1.66 (audit B11): `PlayerCredits.Line(separator)` (the credits line as plain words: what the bar's credits marquee restarts on and shows as its
tooltip). `StageIdentityProps.Marquee` stays as it is: the marquee control behind it now rests at the start and passes a bounded number of times.

1.68 (audit B5b): `DevicePickerEntry.Word` (the picker's "System default" is the core's word, not a device's name: a theme may re-case it);
`DevicePickerEntry.IsChecked` is set on a this-computer output too (the one playing), where it was always false; `StageDeviceFacts.Word` (the same
word on the stage's device button).

1.69 (audit B9): the one-tree detail page. `DetailForm` (Hero | Columns) and `DetailColumnsProps` (the columns form's rail, head, aside and sheet), carried
by `DetailFrameProps.Form` / `.Columns` and `DetailHeroProps.Parts.Form` / `.Columns` (the hero draws both forms; the form is a live prop, never a key);
`DetailHeroStyle.ListInsets` (`DetailInsetQuery` -> `DetailListInsets`: the width the hero's side columns take beside the rows) and `.InsetMotion`; the
hero style's `Skeleton` takes the form and the columns (a theme built against an older minor supplies the hero form only and keeps the two-arm frame).
A show's or an episode's vertical arm also carries `DetailFrameProps.TwoColumn` (the rail's props) and `DetailRailProps.Stacked`, so a structure can draw
one identity at every width (the fixed header and the column as one arrangement); the `ShowHeader` props stay for one that does not.

1.72 (audit B7 r2): `DetailHeroStyle.Skeleton` is optional. Null: the hero shimmers its own identity in place while the page's header is unread, so the
hero list mounts at once (no loading band) and the header's landing eases the hero's height, the rows riding it. A style that hands a band keeps it.

1.73 (audit B8): `DevicePickerEntry.Chosen` (the this-computer output the user chose, also while playback is elsewhere: Z-Overlays draws it as a
filled dim dot and the unused outputs as hollow rings); `StyleMetrics.RowPadXFloor` (the least gutter a track row pads to at any relief tier:
Zune's Compact rows keep the board's 16).

1.75 (audit Z-OWNER): `ShowReaderStyle.YearsInMargin` (the show reader's year strip stands in the frame's outer margin: the reader reserves no strip
column and, where it ends on the column edge, pads no trailing gutter, so its rows run to that edge; `ShowReaderRules.HeadColumns` and `ShowToolbarLayout.For`
take the flag); `ShowToolbarArgs.Trailing` (whether the toolbar pads that gutter); `Show.ReaderOwnsEdge` (the reader's trailing edge is the window's or its
pane's, the vertical arm's and a Compact drill-in's: a margin strip then stands inside the reader's own gutter).

1.76 (audit B8 r2): `DetailTableTier.PageMenu` (`DetailPageMenu`: where the page's "…" lives at a tier; one "…" per page at Compact, carrying
the other's items: Classic the list bar's, Zune and WinUI the hero's).

1.77 (audit Z-OWNER jump list): `ShowJumpList` (the months the reader's view holds and the verb that brings one's header to the list's top) and
`ShowGroupArgs.Jump` / `.MonthKey`, so a structure can open a jump list (Windows Phone's semantic zoom) from a month header.

1.79 (audit Z-LIB): the library's third column steps aside on the page's own width. `LibraryTierPolicy.PaneFromLayout` (the layout ladder's index from which the
pane stands beside the middle column; default 1, every split) and `LibraryPageProps.PaneBeside`; under it the host opens a picked grouped album's page.

1.80 (audit FU): the artist reader's track rows as a structure's (`Artist.ReaderRows`: their height and whether they run under the cover).
`LibraryTierPolicy.ReaderNarrowRows` (the narrow arm's; default the shape's own) and `IArtistReaderBlock.Rows` (what the mount froze).

1.81 (audit FU2): "more by" as an artist's releases: `AlbumTrailStackProps.Discography` (the stack's artist's discography page) and
`TrailCardData.TypeYear` (a release row's kind and year).

1.82 (audit FU2b): `AlbumAsideProps.Credits` (`AlbumCredits`, `AlbumCreditRun`: the album's credits paragraph; null until a source exists) and
`PageChromeRow.ActionsPending` (the page's head has not answered: a band draws its actions as a shimmer until it has).

1.83 (audit FU2d): `DetailTierPolicy.LeadBleed` (the most the structure's display title hangs left of the page column: the hero arm's clipping
containers leave that much room, so the hang is drawn and not cut); `BandProps.ChromeIsDetail` (whether the page whose chrome a band shows is a
detail page: it follows the swap's landing, as the chrome does, where `Current` follows the click).

1.84 (album credits): the album's credits have a source (every member's CreditsV2 roles, folded by person: `Album.PageRules.Credits`).
`ShellCapabilities.AlbumCredits` (the structure states them: only then does the core ask the members' credits), `AlbumAsideProps.CreditsPending`
and `AlbumSectionsProps.Credits` / `.CreditsPending` (the paragraph under the rows where no aside holds it; pending: reserve it as a shimmer).

1.85 (winui menus/podcasts): the optional `StyleKeys.LibraryControls` (`LibraryControlsStyle`: the library page's sort, Podcasts' modes, the
view toggle and its menu, the artists' reader's scope and sort, the Compact head's kinds), so a structure that borrows another's library page draws its own controls there.

1.86 (the stable player bar): `SeekRailProps.Pending` (a rail that cannot seek only because the row is loading: drawn enabled, inert). The
player bar's `RightSlot.Video` is the level's slot whatever the track (`PlayerBarView.HasVideo` says whether it can be pressed), and
`PlayerBarView.Lit` lights lyrics and video for a playable that is loading or reconnecting too, not only an active one.

1.87 (winui page motion): `ThemePolicies.PageMotion` (`PageMotionPolicy`: a structure's page-swap recipe and staggered entrance per
`PageSwap` kind, its reduced-motion fade and its in-page pivot slide). A structure that declares none keeps the core's fade-through.

1.88 (winui show pages): the show page's ASIDE (`ShowReaderStyle.Aside`, `ShowAsideArgs`, `ShowDetail`; the show page hands it as its
`Detail.FrameSlots.Aside`, which only a frame that reads its show header's slots draws: the core's two-column aside stays an album's), and
`ShowFootArgs.Aside` (the same aside, for a structure that stands it under the episodes where its frame has no column for it);
`LibraryControlsStyle.Head` / `LibraryHeadArgs` (a borrowing structure's head across the library page: W-Library's "Library" over the kinds).

1.89 (the daylist backdrop): the optional `CoverVeilProps.Ramp` (a held vertical veil's ramp in DIP: the photograph's band of a veil that covers the
whole surface, which ends at the copy plate and holds it to the foot; the Classic daylist's Compact stack, whose art is the card's backdrop).

1.90 (frame drops): `IQueueLane.RowStamp` (a digest of what a queue row shows), so a structure builds its rows from data and an unchanged row
skips its render when the panel re-renders.

1.91 (Zune pins): `BandPin.Menu` (a pin's context menu: the entity's own, with Unpin and the band's moves) and `BandProps.PinDrop` (`BandPinDrop`:
the band's drag-to-pin target, whether a drag is over it and whether a pinnable drag is live).

1.92 (the docked video handle): `PanelProps.DockedVideoHandle` and its `DockedVideoGrip` (the core's resize band under the docked card, in the
theme's grip look: the old splitter overlaid the card's foot, where the presenter's transport took every press). `PanelProps.DockedVideoMin`,
`DockedVideoMax` and `CommitDockedVideo` went with it (the handle owns the clamp and the commit), removed before any external theme existed.

1.93 (the view split): `PlayerBarSlots.ViewSplit` and its slot `RightSlot.View`: the player's three views in one control (the panel on now
playing as the main half, the mini player and full screen behind a chevron), for a level that states it instead of `Expand`. With it
`PlayerBarMetrics.ViewLeadW`, `PlayerBarView.NowPlayingOpen` and `ViewMenu`, `PlayerBarProps.ToggleNowPlaying`.

1.94 (full screen in the title bar): `ShellTitleBarProps.OpenFullScreen` (the app's full screen, a window-level verb, beside the
other title-bar actions) and `ChromeBudget.RowActions` (how many actions the trailing island is priced for: 3, or 4 with it).

1.95 (video full screen, Cinema): `StagePolicy.VideoStage` (the structure draws the stage's Video mode; then the app has one full screen),
`StageRootView.ShowPicture` / `.PictureRealized` (the reservation the video presenter follows), the key `ViewKeys.StagePictureChrome`
(`StagePictureChromeProps`: the stage's chrome over the picture, mounted by the core above the video hole) and `VideoPipProps.Staged`.

1.96 (video full screen, Theatre): `StageRootView.ShowTheatre` (the picture in the left region, a panel beside it), `StageLayers.TheatrePane`
and `StagePaneProps.Theatre` (the panel's own pane host), `StageTierMetrics.TheatrePaneW` / `.TheatreLyricsType` (a tier's Theatre panel and
its lyrics' type; 0: no Theatre on that tier) and `VideoPipProps.Realized` (the presenter's node: the picture glides between its home and the stage).

1.97 (video full screen, Up next and the audio face): `QueueRowVideo` and `IQueueLane.VideoOf` (a queue row's music video and its 16:9 still,
asked only where the stage shows the picture), `QueueStagePaneProps.Video` (the Theatre list's thumbnail rows), the key `ViewKeys.QueueStageShelf`
(`QueueStageShelfProps`: Cinema's Up next shelf), `StageLayers.UpNextShelf` / `.PictureLyrics` and `StageRootView.ShowAudioFace` (Video mode
holds over an audio-only track: the frame stays, the picture's place shows the cover and the lyrics).

1.98 (video full screen, the end card): the key `ViewKeys.StageEndCard` (`StageEndCardProps`: "Up next in 5" when a music video ends in full
screen), `StageLayers.EndCard`, `StageRootView.ShowEndCard`, and on `Stage.StageCtx` the card's `EndCard` / `EndSeconds` / `EndAtMs` signals,
`EndRemainingMs` and the verbs `EndPlayNow` / `EndCancel` (while the card is up Cinema's shelf lists the tracks after the card's).

1.99 (video full screen, the control bar over the picture): `StageTransportProps.VideoMenu` (the docked video's own settings menu, placement,
aspect ratio, quality and speed, for the full screen's gear; while the stage shows the picture its placement rows leave full screen and
"Video in fullscreen" reads as the current place); in Theatre only the picture counts for the idle chrome (`StageRootView.ShowTheatre`).
`Stage.Layout.VideoBarLabels` gives way to `VideoAudioLabelShown` (the top bar keeps "Switch to audio" alone in Video mode); no external theme exists.

1.100 (video full screen, Theatre's about block): `StageRootView.About` / `.DemandAbout` / `.OpenArtist` and `StageAboutFacts` (the playing
track's primary artist and the track's facts under Theatre's title, from what the Artist pane already asks; the Artist tab opens in the stage).

1.101 (video full screen, the audio face as a colour field; idle under and inside the stage): `ILyricsHost.OnPicture` (the lyrics mount in the
picture's place: a lines style may draw its rows there as a picture of the song, the active line in full ink and the others at their secondary
ink); `StageTransportProps.SeekBarWithChrome` / `.TimeTextWithChrome` (the seek rail and the time labels of a transport that idles out with the
stage's chrome: they hold their last state while it is hidden).

1.102 (the audio face's colour field decides its arm): `StageLayers.PictureLyricsOn` (the audio face's reading column on the stage arm the
structure names, whatever the theme kind: a light theme's field keeps a deep, coloured value and its lyrics take the light on-media ink).

1.103 (a face's free region beside a part): `Visualizer.FaceSpec.SideLeft/SideTop/SideRight/SideBottom` (a second safe region a structure
publishes beside a part it draws over the face, Zune's Card arrangement's column right of the card; Verse stands there when the room above
the part cannot hold its ghost, live line and read-ahead).

1.104 (the on-media time pill folded to the elapsed time): `TimeLabelProps.Alone` (the elapsed label stands alone: reserve its own widest
digits and centre them) and `OnMediaTransportProps.ElapsedAlone` (its core host).

1.105 (the stage's Overview tab; videos in the Up next lists): `Stage.PictureTab` (None / Video / Overview) and `Stage.StageCtx.PictureTab` (the
first tab is always offered where the structure draws Video mode: Video while the playing track's video plays, Overview otherwise, which is Video
mode's page with the audio face in the picture's place, `StageCtx.AudioFace`; it relabels in place) and `StageCtx.VideosPlay` (a track with a
video plays as its video: the stage's Up next lists show its 16:9 still, else every row its square cover; `IQueueLane.VideoOf` is now asked by
every stage Up next list for the film glyph too). The string `Strings.Stage.Mode.Overview`. Core only: `TheatreRules.EscapeStepsToTheatre`
lost its audio-face argument (Esc in Overview's Cinema steps to Theatre as over a picture).

1.106 (the mini player's lyrics face): `LyricsBox` and its `Context` (the small box a lyrics view is mounted in: a structure's view sets the
box's edge fade on its reading layers, above the AI disclosure, and the disclosure takes its compact one-line form on the box's gutter).

1.107 (a screen that cannot carry HDCP): `Video.JoinVisual.ScreenBlocked` (the video's screen cannot carry the HDCP a protected picture
needs: the song plays and `ViewKeys.VideoJoinPoster` draws "This screen can't show protected video" and why over the poster; the strings
`Strings.Player.ScreenNoHdcpTitle` / `ScreenNoHdcpBody`). A template that does not know it draws the bare poster.

1.108 (the mini player's lyrics face, round 2): `ILyricsHost.ActiveMarker` (a style draws its active-line pill only where it holds; false on
the mini player's mount) and `ILyricsHost.FlatRows` (the mini player's mount reads as a picture: every line but the active one at
`Lyrics.MiniRows.Ink`, no ladder, no depth blur); both default to the old behaviour. `MiniPlayerStyle.LyricScale` takes the window's width
(the mini player is unreleased: its three styles moved with it).

1.109 (the WinUI library family): `ShellCapabilities.LibraryFamily` (the four library kinds share one keep-alive slot, `page:library`, under
one head the core host draws once, `User.LibraryFamily`), `PageMotionPolicy.LibraryPivot` (the body's slide under that head),
`LibraryPageProps.HeadHosted` (the borrowed page leaves the head to the host) and `LibraryControlsStyle.Nav` with `LibraryNavMetrics`
(the navigator column's leads: every left edge of the page on the head's own lead, the panes' right edge on its trail).

1.110 (the artist page's tabs scroll): `PageMotionPolicy.SectionJump` (`SectionJump`: a tab glides to a near section and arrives at a far one
from a lead short of it, fading what shows in) replaces 1.87's `PageMotionPolicy.Pivot` (the jump and the sideways slide of the sections;
removed before any external theme existed, as 1.2 did). A structure that declares none keeps the full glide.

1.111 (the WinUI pane's lyrics follow the blur setting): `LyricsRailForm.Crisp` is gone (the pane's "never depth-blur, whatever the
setting says"; removed before any external theme existed, as 1.2 did): every rail follows the user's blur strength.

1.112 (WinUI's Your Episodes on the library column): `LibraryPageProps.SavedCountText` (the listen-later list's episode count, which a borrowing
structure's count row shows over Your Episodes instead of the followed shows' count) and `LibraryNavMetrics.EpisodeArtLead` (where the
structure's episode row stands its art in from its plate, so Your Episodes' rows hang their plates and stand their art on the column G).

1.113 (Podcasts' counts word its modes): `LibraryModesArgs.FollowedCount` and `LibraryModesArgs.EpisodesCount` (each mode's count, live, for a
structure that words its modes "Followed shows · 7", "Your Episodes · 8", as the show page words its filter); a borrowing structure's
Podcasts page draws no count row under them. `LibraryPageProps.SavedCountText` now feeds the Your Episodes word. The track table's header
args say when every row is an episode row (`TrackHeaderArgs.EpisodeRows`, `NarrowEpisode`), so a header can stand over that row's own layout.

1.114 (the connected navigation flight): `PageMotionPolicy.Connected` (the structure's `ConnectedNavSpec`: an album card's cover flies into
the album page's hero and back; null flies nothing) and `PageMotionPolicy.ConnectedQuietPage` (the page under a flight swaps with the
recipe's opacity legs only, `Design.Nav.Quiet`).

1.115 (settings rework phase 3: hints, explanation badges, in-context dials): `ViewKeys.Hint` with `HintProps` (one key for every surface, the
surface in the props; `HintAction`, `HintSurfaces`), `ViewKeys.Explainer` with `ExplainerProps` (a dial's badge and its clip tip) and
`ViewKeys.SettingsDials` with `SettingsDialsProps` (a feature panel's dials, written with the panel as their source). Every theme gets the
Common stand-ins (`CommonHint`) until it draws its own.

1.116 (settings rework phase 4a: the registry's Settings page, ADDED beside the area members the three pages still draw): `SettingsPageProps`
gains `Category`, `Categories` (`SettingsCategoryEntry`: slug, full title, short strip name, subtitle, glyph), `CategoryCell`, `OpenCategory`,
`Focus` (`SettingsArrival`: the dial, its sequence, its category and group, the expanders to open, the highlight's duration), `Search`
(`SettingsSearchModel`: the query cell, the ranked results with breadcrumbs, matched-letter spans (`SettingsTextSpan`) and parents, the
no-match state, the keyboard, the focus tickets, `Box`), `Home` (`SettingsHomeSource`: `SettingsHomeFacts` with `SettingsGlanceTile`s, the
suggestions as `HintProps`, `SettingsRecentRow`s) and `Body` (`SettingsBodySource`: `SettingsBody`, `SettingsBodyGroup`, `SettingsBodyRow`
with `SettingsExplainInfo`, `SettingsAlsoIn` and `SettingsBodyNote`); `SettingsKeys` (the page's node keys); `ThemePolicies.SettingsPage`
(`SettingsPagePolicy.HighlightMs`, from the structure's Rules); `SetupConsent.Labels` (the wizard's crash-consent words are the dial's).

1.117 (settings rework phase 5: settings in context, design 5.4): the queue's "between songs" pair, `QueuePanelProps.Crossfade`,
`CrossfadeLength` and `OpenCrossfadeLength` (and the same on `QueueStagePaneProps`, the full screen's Up next) with
`IQueueVerbs.ToggleCrossfade` / `SetCrossfade`; `IStageSettingsVerbs.SetLyricsBlur` (every
theme's full-screen popover draws Background blur); the lyrics header's ⋯, `PanelLyricsHeaderProps.Options` (`LyricsPaneOptions`: the blur and
the AI lyrics status line); `DevicePickerEntryKind.Link` (the quality echo and "Sound settings" link into Settings); the bell panel's settings
door, `NotificationsProps.OpenSettings`; the title bar's window menu door, `ShellTitleBarProps.WindowMenuRequest`; `ThemeOption.Contexts` (a
theme option's in-context home in its own theme, WinUI's title bar menu).

2.0 (settings rework phase 4c, MAJOR: every theme draws the registry's page): REMOVED the old Settings page's model. `SettingsPageProps`
loses `Area`, `AreaCell`, `OpenArea` (the twelve areas), `Tab`, `TabCell`, `OpenTab` (the document tabs) and `Grouping`, `Group`, `OpenGroup`
(the structure's grouping), and keeps `OpenSection`, `CloseSection`, `Revision`, `Storage` and the 1.116 members; `ThemePolicies.Settings`
and `SettingsGrouping` / `SettingsTab` are gone, with the core's `Settings.Tab`, `TabSlugs`, `Area`, `AreaSlugs`, `AreaTitleKeys`, `PartsOf`,
`HomeArea`, `FirstTab`, `AreaOf`, `AreaFromSlug`, `SettingsDoc` / `SettingsSection` and `Settings.OpenNextMountOn(Area)` / `(Tab)` (a theme
pick names the category: `Settings.OpenNextMountOn("appearance")`). Every old slug and row id still lands through `SettingsSpec`'s aliases.
`SettingsExplainInfo` is non-null only where the dial's clip exists for the theme and app mode (`ClipPath` and `Props` are never null).

2.1 (settings rework phase 5 merged onto 2.0, additive): the 1.117 members above (the queue's and the full screen's Up next
Crossfade pair, `IStageSettingsVerbs.SetLyricsBlur`, `PanelLyricsHeaderProps.Options`, `DevicePickerEntryKind.Link`,
`NotificationsProps.OpenSettings`, `ShellTitleBarProps.WindowMenuRequest`, `ThemeOption.Contexts`) land on the 2.x line; phase 5 was
built on 1.116, beside the 2.0 removals, so nothing it adds names a removed member.

2.2 (settings rework phase 6, the hints drawn in every theme): `HintProps.Target` (the control a hint points at, captured by the surface
that mounts the slot: a TeachingTip's target, a line's anchor), `HintProps.Bounds` (the surface the target lives in: a floating line stays
inside it), `HintProps.SetAside` (a light dismiss or a done confirmation: gone for the session, no snooze) and `HintProps.Title` (the dial's
name, a TeachingTip's heading).

The pinned-home line (feat/pinned-home) numbered its own minors on 1.114 while the settings rework numbered the same ones; its notes as
written there (merged as 2.3):

pinned-home 1.115 (connected navigation, every kind): `PageMotionPolicy.ConnectedInto` (the forward flight into a page of a kind when it differs from
`Connected`: the artist header's fading hand-off) and `PageMotionPolicy.ConnectedKeepsCascade` (a kind whose sections keep their staggered
rise under a flight).

pinned-home 1.116 (the artist grows, nothing flies): `PageMotionPolicy.GrowInto` (a kind whose page scales out of the item it was opened from and back
into it, `GrowNav`). `PageMotionPolicy.ConnectedInto` and `ConnectedKeepsCascade` are gone (the artist was their only kind; removed before any
external theme existed, as 1.2 did).

pinned-home 1.117 (the pinned Home board): `Home.Board` and the `Home.Tile.*` keys (`ViewKeys.HomeBoard.cs`, `HomeBoardProps.cs`: the board's props,
`IHomeBoardVerbs`, the catalogue view, the tile frame and one props record per tile source, `HomeTileForm`, `HomeTileVacancy`), the node
keys `HomeBoardKeys`, `Home.BoardTools` (the board's tools in the page's head row), and the optional `HomePageProps.Board` / `BoardTools` (what the page mounts
where its zone column stood and in its head row, on the All facet). `Pages.HomeCustomize` (`HomeCustomizeProps`) and `Home.Quickplay`
(`HomeQuickplayProps`) are gone: the board's own edit flows and its Pinned group replaced them (removed before any external theme existed, as 1.2 did).

2.3 (feat/pinned-home merged onto 2.2): the pinned-home line's 1.115-1.117 land on the 2.x line: `PageMotionPolicy.GrowInto`, the
pinned Home board (`Home.Board`, the `Home.Tile.*` keys and their props, `IHomeBoardVerbs`, `HomeBoardKeys`, `Home.BoardTools`,
`HomePageProps.Board` / `BoardTools`). Its removals (`PageMotionPolicy.ConnectedInto` / `ConnectedKeepsCascade`, `Pages.HomeCustomize` with
`HomeCustomizeProps`, `Home.Quickplay` with `HomeQuickplayProps`) were made before any external theme existed, as 1.2 did, so they ride a
minor; nothing the settings rework added names them.

pinned-home 1.118 (settings in context: the daylist panel, #242 on feat/pinned-home): the optional `HomeTileOptionsProps.Dials` (`HomeTileDial`: an app-wide setting the open tile draws
after its own options, with its Settings row's value and writer) and `HomeTileOptionsProps.DialsLabelKey` (the "For every daylist" label over them).

2.4 (#242 merged onto 2.3, additive): the daylist panel's `HomeTileOptionsProps.Dials` and `DialsLabelKey` (pinned-home 1.118 above) land on
the 2.x line.

The podcast-row-open line (feat/podcast-row-open: the show reader removed, Tune inline) numbered its own minors on pinned-home 1.117,
beside the daylist panel's 1.118; its notes as written there (merged as 2.5):

podcast-row-open 1.118 (the library's show column is the route's page): `Library.ShowPane` (`LibraryShowPaneProps`) and `StyleKeys.ShowReader` (`ShowReaderStyle`,
its templates and their args: `ShowPrimaryArgs`, `ShowTopicsArgs`, `ShowToolbarArgs`, `ShowHeadArgs`, `ShowEpisodesHeaderArgs`, `ShowGroupArgs`,
`ShowJumpList`, `ShowFootArgs`, `ShowAsideArgs`, `ShowDetail`) are gone with the old show reader: the library mounts the podcast pages' own show and
audiobook page (`PodcastPages.LibraryPane`: `Pages.PodcastShow` / `Pages.Audiobook`) (removed before any external theme existed, as 1.2 did).

podcast-row-open 1.119 (the episode row's host marks): `Episode.RowItem` loses `Marks` and `Number`, and `Episode.RowMarks` and `Episode.IsNew` are gone: the show
reader was the one host that set them, so no row has drawn its "New" mark or dropped its hairline since (removed before any external theme existed,
as 1.2 did).

podcast-row-open 1.120 (Tune inline): `Playlist.Tune` is the strip under the list bar, no longer a dialog's content: `PlaylistTuneProps` loses `Width` and gains
`Applying`, `Failed` and `Close` (changed before any external theme existed, as 1.2 did); the optional `ITrackCommandKit.TuneCommand` (the list bar's
Tune as the structure's AI action, lit while tuned or open), `Detail.FrameActions.TuneLit` and `TableProfile.TuneStrip` / `TuneLit`.

2.5 (feat/podcast-row-open merged onto 2.4): the podcast-row-open line's 1.118-1.120 land on the 2.x line: Tune inline
(`PlaylistTuneProps.Applying` / `Failed` / `Close`, the optional `ITrackCommandKit.TuneCommand`, `Detail.FrameActions.TuneLit`,
`TableProfile.TuneStrip` / `TuneLit`). Its removals (`Library.ShowPane` with `LibraryShowPaneProps`, `StyleKeys.ShowReader` with its
templates and args, `Episode.RowItem.Marks` / `Number`, `Episode.RowMarks`, `Episode.IsNew`, `PlaylistTuneProps.Width`) were made before
any external theme existed, as 1.2 did, so they ride a minor; nothing the settings rework added names them.

2.6 (feat/podcast-pages-zune merged onto 2.5, additive): `PodcastFact.IsName` (the value is the data's, a name a theme never re-cases) and
`PodcastRateVm.Name` (the rated subject's name alone, drawn as written while the picker cases the title's other words).

2.7 (feat/device-picker merged onto 2.6; the device picker redesign, "where Wavee plays", numbered 2.3 on its branch): `DevicePickerView.Card` (`DevicePickerCard`: the device in use, its connection, what
plays, the way back while another device plays), `.ThisPc` / `.Others` (the two sections), `.OthersFirst`, `.WindowsDefault` and `.Footer`
(`DevicePickerFooter`: the quality chip and "Sound settings"); `DevicePickerEntry.Detail` (a row's second line), `.Unresponsive` (an output
that did not open) and `.Id`; `DevicePickerProps.Playing`, `.Volume`, `.VolumeCell`, `.SetVolume` and `.LookForDevices`. The quality echo
left the flat `Entries` (it is the footer's chip), and the system-default row became Match Windows (changed before any external theme
existed, as 1.2 did).
