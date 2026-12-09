# Wavee offline: the app keeps working (pages, library, actions)

Date: 2026-12-08. Status: design, nothing built. Companion to `artifacts/wavee-transfer-engine-implementation.md`
(the transfer engine), `artifacts/wavee-offline-backend-design.html` (owner design), its review
`artifacts/wavee-offline-backend-review.md` and `artifacts/wavee-download-visuals-concept.md` (the visual state model).

Those documents cover how audio gets onto the PC. This one covers the gap the owner named: "the plan does not handle
general offline handling of pages, playlists etc so the app can just function in general". It is about reads, the
connectivity model, user actions made offline, playback rules, app start and the UI states. It adds no downloader.

**Baseline.** Every `file:line` is `WaveeMusic/src/apps/Wavee/<path>` at `origin/release/0.4.4` @ `cbac02372`, read in
`C:\WAVEE\lane-dlviz` (read-only). Engine paths start with `fluent-gpu/` and are that lane's engine @ `95e4f16cc`.
Engine signatures were read with `fg.py api ... --root C:/WAVEE/lane-dlviz`. Nothing was built or run for this plan:
a behaviour marked **(inferred)** was concluded from the code, not observed. Section 11 lists the runs that confirm
each one.

**Boundaries.** Provider-agnostic, like the transfer plan. A provider appears only as an interface it implements.
Nothing here describes a service's requests, a media format's protection or a way around a service's access rules.
Whether a stored object may be opened offline is always the provider's local verdict, behind an interface.

---

## 0. What exists today that this design stands on

| Fact | Where |
|---|---|
| The catalog cache is one SQLite file, `library.<fingerprint>.db`, in `Platform.LocalFolder`. The name carries a hash of its DDL. It is never migrated: another DDL opens another file and stale files are removed at boot. | `Entities/Store.cs:3-7`, `536`, `1712-1722`; `Entities/Store.Files.cs:95-116`; `App.cs:124` |
| It holds eight entity kinds (show, user, episode, track, album, artist, concert, playlist), each row with `known`, `fetched_at`, `touched`, and a title index per kind. | `App.cs:34-41`; `Store.cs:247-248`, `1676-1686` |
| It holds five library relations as edges (liked, saved albums, followed artists, saved shows, pins) and three list kinds with their revision (playlist tracks, show episodes, the rootlist). Only settled, complete answers are written. | `Store.cs:803-822`, `1689-1691`; `Entities/Store.Lists.cs:124-125`, `180`, `189`, `237-258` |
| Not on disk: album track lists, the artist overview beyond header, stats and bio, the Home feed, search results, recents. The Home feed is left out on purpose ("a stale greeting and yesterday's shelves painted at boot is the exact failure the whole-page gate exists to prevent"). | `Entities/Album.cs:529-531`; `Entities/Artist.cs:655-668`; `Entities/Home.cs:538-540`; `Entities/Search.cs:85-86` |
| Reads are disk first, whatever the session is doing. A group the disk filled is not asked from the network again that session. There is no age-based revalidation. | `Entities/Fetch.cs:32-36`, `352`, `727-744`, `765-769`; `Store.cs:1975-1979` |
| Lists revalidate: the disk copy paints, then the held revision turns the first network ask into a diff. | `Entities/Fetch.Edges.cs:12-15`, `88-93`, `108-128` |
| The disk sweep: 30 day TTL on `touched`, a 64 MB budget (`cache.metadata.budgetBytes`) trimmed to 90 %, first pass 30 s after open, then every 6 h. It passes `SweepFlags.None` for every row, so nothing is pinned on disk. A playlist row is evicted with its list. | `Store.cs:98`, `129-135`, `557-560`, `2557`, `2568-2572`; `Platform/Platform.cs:340` |
| The memory trim does have pins (now playing, the queue, the nav stack's subjects, sidebar pins). | `Platform/Residency.Pins.cs:14-23`; `Store.cs:2692-2717` |
| Store failure handling: a corrupt, stale or foreign file is renamed aside and recreated; a second failure runs the session memory-only; a mid-session corruption rebuilds once. | `Store.cs:957-967`, `984-1094`, `1452-1462`, `1519-1576`; `Store.Files.cs:208-216` |
| An `intent` table and a blocking `Journal` / `JournalSettle` / `PendingIntents` exist. Nothing calls them and the doc says nothing is replayed. | `Store.cs:1693`, `2388-2398`, `2404`, `2459`, `2485` (a grep for the three calls finds only the definitions) |
| The catalog scope is keyed by provider, account, locale, market, tier and the explicit filter, and the store resolves `scope_id` by matching all six. | `Entities/Entities.cs:1644`; `Store.cs:1764-1775` |
| At boot the scope is the last account with an empty market and tier 0. The sign-in welcome switches to the real market and tier, which replaces the whole table set. | `Platform/Platform.cs:1275-1283`, `1285-1299`; `Spotify/Spotify.cs:633-639`; `Spotify/Spotify.Session.cs:367-371`; `Entities/Entities.cs:2130-2142` |
| Images: the engine's disk cache at `cache\images`, 256 MB or 4,096 files, LRU. A file older than 30 days is deleted on read and reported as a miss, online or not. A failed load leaves the palette-graded tile. | `Shell/Shell.Host.cs:322-324`; `fluent-gpu/src/FluentGpu.Engine/Media/Images/DiskImageCache.cs:61`, `67`, `114-118`; `Platform/Controls.cs:139-179` |
| Other state that survives a restart: sidebar documents with last-known pin names and covers, the Home layout document, navigation history (500), the play log (200) and play recency (4,096), `session.json` (nav stacks and the deck: track, context, position, shuffle, repeat, up to 200 queue rows), lyrics (one JSON per track, 2,000 files or 50 MB), the local file index. | `Shell/Sidebar.Store.cs:37`, `296-299`; `Shell/Shell.Host.cs:1296`, `1411-1458`, `1497`, `1687-1721`; `Shell/Shell.Host.Deck.cs:142-145`; `Shell/Lyrics.Host.cs:504-528`, `557`; `Playback/LocalIndex.cs:30-37`, `89-104` |
| "Offline" in the UI is `Shell.Auth == AuthState.Offline`, a fold of the session's phase, its fault and whether a credential is stored. | `Shell/Shell.cs:1606-1635`; `Shell/Shell.UI.cs:480-481`; `Shell/Shell.Host.cs:94` |
| The shell has one offline lane above the page, drawn by each theme from `OfflineStripProps`, shown exactly while `Auth == Offline`; its Retry logs in again. The owner rule beside it: at most one layer shouts. | `Shell/Shell.cs:2056-2060`; `Shell/Shell.UI.cs:948`, `1253-1257`; `Theming/Contracts/OverlayProps.cs:96-103`; `Themes/Classic/Structure/Views/Overlays/ClassicOfflineStrip.cs:25-48`; `Themes/WinUi/Structure/Views/Overlays/WinUiOfflineStrip.cs:23`; `Themes/Zune/Structure/Views/Overlays/ZuneOfflineStrip.cs:24-31` |
| One vacancy control for the whole app. An `Error` vacancy speaks the `Offline` voice while `Auth == Offline`: "You're offline", "{page} needs a connection…", Retry, "Go to Your Library". | `Platform/Controls.cs:1540-1560`; `Shell/Shell.cs:2064-2065`; `Shell/Shell.UI.cs:1263-1269` |
| Track rows dim to 0.45 and say "Not on PC" when the row is not on this PC, not a local file, and `Auth == Offline` (or the inspector's probe). The code calls it an indicator only. | `Entities/Track.UI.Bound.cs:234-243`; `Entities/Track.UI.cs:217` |
| "On this PC" means the audio is complete in the playback cache at the current quality plus a provider-side condition. It is an indicator: "there is no offline playback path". The cache evicts by LRU and has no pin. | `Playback/OnThisPc.cs:8-16`, `210`; `Wavee.Sdk/Streams/ChunkDiskCache.cs:78-89`, `1030-1043` |
| The streaming open path refuses when the session is not online, before it looks at any cache. Local files open with no online check. A catalog song linked to a local file routes to the file. | `Spotify/Spotify.Audio.cs:1168-1170`; `Playback/Playback.Audio.cs:4598-4611`, `4722-4736`; `Playback/LocalLibrary.PlayAs.cs:8-12`, `37-42` |
| A network fault never skips: the deck parks paused with Retry. Auto-skip is for row-terminal faults only, three in a row at most. | `Playback/Playback.cs:184-205`, `2601-2637` |
| Fetches for a provider whose session is not online are held; once the session reports itself unreachable they are failed and remembered, and the next online transition re-plans them. | `Entities/Fetch.cs:32-36`, `486-496`; `Spotify/Spotify.Library.cs:110-118`, `220-236`; `Spotify/Spotify.Telemetry.cs:1256-1266` |
| The session retries on a 3, 6, 12, 24, 30 s ladder for as long as it takes. A wake or an address change kicks waiting links after a 1.5 s debounce, at most once per 5 s. Its header says the OS "available" flag is not trusted (virtual adapters and VPNs keep it up through an outage). | `Spotify/Spotify.cs:644-648`; `Spotify/Spotify.Wake.cs:1-7`, `21`, `58-76`; `Spotify/Spotify.Session.cs:601-611`; `Spotify/Spotify.Dealer.Rules.cs:217-228` |
| The engine exposes the OS network facts: `NetworkStatus.IsOnline`, `GetConnectivity()` (`None`, `LocalAccess`, `InternetAccess`), `Subscribe`, `SubscribeCost`. Two app modules subscribe today (cost, crash upload). | `fluent-gpu/src/FluentGpu.WindowsApi/Network/NetworkStatus.cs:55`, `118`; `.../NetworkConnectivityLevel.cs:27`; `Platform/Platform.Host.cs:282-293`; `Platform/Crash.Upload.cs:283-299` |
| Every `HttpClient` goes through `Wire.Handler`, whose `Note` sees each request's client name, status and exception. `Wire.GoOffline` refuses every request for the life of the process and is armed only by the headless host. | `Platform/Platform.Wire.cs:152-171`, `185-214`, `446-467`; `Shell/Shell.Headless.cs:97` |
| Durable outbox patterns that already work: the crash report outbox (drains at launch and on the OS online edge) and the per-account telemetry and podcast-progress journals (persist before delivery, atomic write, bounded, retried). | `Platform/Crash.Upload.cs:259-299`, `401-443`; `Spotify/Spotify.Telemetry.Journal.cs:9-58`; `Spotify/Spotify.Telemetry.Progress.cs:34-36`, `134-198`; `Spotify/Spotify.Telemetry.cs:184`, `787-791`, `866-877` |
| `Notify.PendingEdits` is a contract prop drawn by all three themes' notification panels ("n playlist changes still syncing"). Nothing writes it. | `Platform/Notify.cs:1105`; `Shell/Shell.UI.cs:1636`; `Theming/Contracts/NotificationsProps.cs:79`; `Themes/*/Structure/Views/Overlays/*Notifications.cs` |
| `Notify.Say(message, severity, actionLabel, onAction, dedupeKey, durationMs, title, customContent)` dedupes on `dedupeKey ?? message`. | `Platform/Controls.cs:1705-1719` |
| The title bar's trailing chip has four forms (profile, "Connecting", "Reconnect", "Sign in"), each priced in the chrome budget so a form change can never overflow the row. | `Shell/Shell.cs:2046-2054`; `Shell/Shell.Chrome.cs:76-100`, `410-418`; `Themes/Classic/Structure/Views/TitleBar/ClassicTitleBar.cs:210-223` |
| "Private session" is a toggle in Settings › Account and in the profile menu. | `Screens/SettingsSpec.Account.cs:38-40`; `Platform/Actions.Rules.cs:68`, `96`; `Shell/Shell.Overlays.UI.cs:515-518` |
| The inspector can show a page vacancy (`state kind=offline`) and dim rows (`kind=offline-rows`, which sets `Shell.InspectOffline`). Neither moves `Auth`, so the strip cannot be rendered today. | `Shell/Shell.UI.cs:1111-1138`; `Screens/Diagnostics.Inspect.Protocol.cs:353`; scout notes, section 1 |

---

## 1. Summary, findings and decisions

Wavee gets four things, in this order of value:

1. **One connectivity model** (`Connectivity`), separate from the sign-in fold, that every offline test reads.
2. **A cache that can be trusted offline**: the same `library.db`, opened under the right scope at a cold start, with
   pins, the missing lists, freshness stamps, local search and a local Home.
3. **An outbox** in `offline.db` so that a like, a follow or a playlist edit made offline is kept, shown as pending,
   replayed in order and reconciled.
4. **One playability rule** that the rows, the header Play, shuffle, the queue and the deck restore all read.

### Findings about today

| # | Finding | Evidence |
|---|---|---|
| F1 | **The offline UI is not reached by a real outage.** A lost network leaves the session `Reconnecting`, which folds to `AuthState.Connecting`, not `Offline`. The chip says "Connecting…" for the whole outage, no strip shows, rows do not dim, and a failed page speaks the Error voice ("Check your connection and try again") although the fetch layer expects it to be "voiced Offline by the shell". `AuthState.Offline` is reached only in the resting phase (the first moment of a launch; a `Disconnect`, which only diagnostics call) or after a login refused for a reason that keeps the credential. **(inferred from the folds)** | `Shell/Shell.cs:1623-1635`, `2060`, `2064-2065`; `Spotify/Spotify.cs:502-530`; `Spotify/Spotify.Telemetry.cs:1256-1260`; `Entities/Fetch.cs:490-494`; `Spotify/Spotify.Session.cs:462`; `Screens/Diagnostics.Probe.cs:533`, `1733` |
| F2 | **A cold start with no network opens an empty catalog.** The boot scope has market "" and tier 0; every row of the last session was written under the welcome scope (real market and tier), and `scope_id` matches all six columns. Without a welcome the app warms a scope that holds nothing: the library edges, the rootlist and the playlists on disk are not read. **(inferred; run V1 confirms)** | `Platform/Platform.cs:1275-1299`; `Spotify/Spotify.cs:633-639`; `Spotify/Spotify.Session.cs:367-369`; `Store.cs:1726-1759`, `1764-1775` |
| F3 | **No catalog audio plays without a live session**, cached or not. The words on screen say otherwise: the vacancy says "Your downloads and the pages you opened recently still work" and there are no downloads. | `Spotify/Spotify.Audio.cs:1170`; `Playback/OnThisPc.cs:10-11`; `assets/loc/en-US.json` `common.offlineNeeds` |
| F4 | **No user action survives an outage.** A like flips, reverts and toasts. Playlist edits are refused with "Sign in to edit Spotify playlists." for a user who is signed in. The text "this change will sync when you're back" exists and nothing syncs. The banner promises "edits resume when you're back". | `Spotify/Spotify.Library.cs:195-200`, `490-507`; `Entities/Playlist.cs:1418`, `1427-1443`; `Spotify/Spotify.Api.Playlist.cs:207`, `265`, `470`; `en-US.json` `common.offlineBanner` |
| F5 | **The cache does not protect what the user saved.** Nothing is pinned on disk, so a liked song's row unread for 30 days, or anything over 64 MB, can be evicted while offline. A schema change empties the cache once for everybody. Cached images expire after 30 days even when nothing can replace them. | `Store.cs:129-135`, `2557`; `Store.Files.cs:95-116`; `DiskImageCache.cs:114-118` |
| F6 | **Half of a detail page is not on disk.** An album opens with its header and no songs; an artist page opens as a vacancy although header, stats and bio are stored. **(inferred for the artist)** | `Entities/Album.cs:529-531`; `Entities/Track.Table.cs:1643-1648`; `Entities/Artist.cs:655-668`; `Entities/Artist.Page.cs:345-348` |
| F7 | **Nothing says how old a page is**, and a catalog row read from disk is never asked again that session. | `Fetch.cs:352`, `765-769`; a grep for `lastUpdated`, `stale`, `asOf` finds no page stamp |
| F8 | **Play, shuffle and the queue ignore playability.** Header Play and shuffle pass every row; a row the user cannot play is tried, faults and parks the deck. A long context loses its tail when a page fetch fails. | `Entities/Playlist.Page.cs:923-932`; `Playback/Playback.Transitions.cs:998-1007`; `Playback/Playback.cs:2601-2637`; `Playback/Playback.Host.Context.cs:1038`, `1052-1077` |
| F9 | **The strip pops.** The lane is a `Flow.Show` child with a fixed height at the top of the content column and no enter or exit, so the page moves down by the lane's height at once. **(inferred)** | `Shell/Shell.UI.cs:948`; `Themes/Classic/Structure/Views/Frame/ClassicContentState.cs:45-51` |

### Decisions

| # | Decision | Recommendation and why |
|---|---|---|
| O1 | Where "is the app online" lives | A new static host `Connectivity` in `Platform/`. `Shell.Auth` stays the identity fold (who is signed in) and stops being the offline test. One home: the strip, the vacancy voice, row playability, the sidebar pin state, the Home feed state, the write gate and the transfer engine's environment all read it. |
| O2 | What decides | Evidence from the app's own traffic and the provider's session. The OS is a hint for going down fast and a trigger for trying again, never proof of being up (`Spotify.Wake.cs:6-7`). No probe to a Wavee URL: it agrees with the transfer plan's open question 5. |
| O3 | One environment for the transfer engine | The engine's `TransferEnvironment.Online` and `.Portal` read `Connectivity.Now` instead of its own OS subscription, and the engine reports portal evidence into `Connectivity`. A one-line change to the transfer plan (section 3.3 here). |
| O4 | The metadata store | Keep `Entities.Store` as the one catalog cache. No second cache and **no DDL change** (new facts are rows, so the fingerprint does not move and nobody loses a cache). Add: the boot scope's memory, disk pins, the missing lists, revalidation and stamps. |
| O5 | What may never be lost | Lives in `offline.db` (versioned, migrated, `synchronous=FULL`, one writer: transfer plan D4, D10): the outbox, and a small card per downloaded collection and item from which the cache is re-seeded after a fingerprint roll or a rebuild. |
| O6 | The outbox | New, in `offline.db`. Every deferrable action is written before it is sent, online too. The unused `Journal` functions are deleted (no leftovers). The `intent` table stays in the DDL until some other change rolls the fingerprint: dropping it alone would cost every user their cache once. **Owner call.** |
| O7 | Read policy | Cache first for everything that has a disk copy, with background revalidation by age. Network first only for search while online and for the Home feed (the existing decision at `Home.cs:538-540` stands). |
| O8 | Offline Home | A local feed composed from facts on this PC (downloads, the play log, local files, the saved library), drawn with the Home's own shelf parts. Never yesterday's server feed. |
| O9 | Offline search | The same search page and rows, filled by a local source over the library, downloads, local files and pages seen before. |
| O10 | Playability | One pure rule, `Playability.Of`. Downloaded and local files play. A track that is only in the playback cache plays offline only if the provider's local-open says so; the default is no, and then it dims with "Not downloaded". This differs from the visuals concept's line "Offline, both play". **Owner call.** |
| O11 | Offline mode | A persisted setting. One reversible gate in `Wire` refuses every request; the provider's links are suspended with the credential kept (`SessionEventKind.Disconnect` already names "a go offline", `Spotify/Spotify.cs:249-251`). Home in Settings › Account and the profile menu, beside Private session. |
| O12 | The loud layer while offline | The strip carries the one verb ("Retry"). The chip stays the profile with a zero-width offline badge, so the chrome row does not re-budget when the state changes. Today's accent "Reconnect" chip goes. It is existing, verified Classic behaviour. **Owner call.** |
| O13 | The strip's motion | Reveal and conceal with `SizeMode.FlowReveal`; the page moves in lockstep. Fixed height per tier; a state change cross-fades the words. |
| O14 | Where failed actions live | The notification centre gets a "Sync" group (its `PendingEdits` slot exists and is unwritten). The affected page's header says so at rest. No new page. |
| O15 | Rollout switch | None (no env-var switches). Phase 0 changes behaviour for everyone: a real outage now shows the offline UI. |

---

## 2. Today's offline behaviour per route

Two findings change every row. **F1**: in a real outage the session is `Reconnecting`, so a page that fails shows
the Error vacancy and there is no strip. **F2**: after a cold start with no network the catalog scope is empty, so
"works from disk" below holds only when the network was lost during a run.

| Route | Reads from | With the network lost during a run | After a cold start with no network (F2, inferred) | Where |
|---|---|---|---|---|
| Home, All | The feed (network only) and the local board document | A feed already in memory stays. Otherwise the feed tiles stay on their loading placeholders: the feed reads "Offline" only when the phase is `Failed`. Pins and local widgets work. | Loading placeholders; pins and local widgets | `Home/Board/HomeProjection.cs:71-82`; `Home/HomeScreen.cs:126-128`, `146-147` |
| Home, other facets | The feed | Error vacancy | Error vacancy | `Themes/Classic/Structure/Views/Home/ClassicHomePage.cs:68` |
| Search | Search rows (memory only) | Error vacancy | Error vacancy | `Entities/Search.Page.cs:28-31`; `Entities/Search.cs:85-86` |
| Omnibar suggestions | A request, plus history | "Couldn't load suggestions" and Retry; history rows still match | Same | `Shell/OmnibarModel.cs:160-193`, `275-277` |
| Browse, a browse category | Browse rows (memory only) | Error vacancy | Error vacancy | `Entities/Browse.Page.cs:284` |
| Library: albums, artists, podcasts, audiobooks | Saved edges warmed from disk | Works | Empty or a shimmer that does not end | `Store.cs:1746-1751`; `Entities/User.Page.Library.cs:739`; `Entities/User.NavMount.cs:158-160` |
| Library: playlists; the sidebar | The rootlist warmed from disk; the sidebar's own documents | Works. A pin whose entity has not resolved this session is quieted, "Not available offline". | The sidebar draws from its documents; the playlists page is empty | `Store.cs:1757`; `Entities/User.Page.Playlists.cs:138`; `Shell/Sidebar.Layout.cs:751-769`; `Shell/NavModel.Facts.cs:73` |
| Liked Songs | The liked edge and track rows, disk first | Works. Rows do not dim (F1). Play tries every row and parks on the first one (F8). | Empty | `Store.cs:1748`; `Fetch.cs:727-744` |
| Playlist | The playlist row and its list from disk | Works when the list was settled and complete once; otherwise "Couldn't load these songs" and Retry | Vacancy | `Fetch.Edges.cs:88-92`, `106`; `Store.Lists.cs:237-258` |
| Album | Header from disk; the track list is not stored | Header, then "Couldn't load these songs" and Retry, unless the list is still in memory | Vacancy | `Album.cs:529-531`; `Entities/Track.Table.cs:1643-1648`, `2303-2311` |
| Artist | Identity, header, stats, bio from disk; the rest is not stored | Vacancy **(inferred)** | Vacancy | `Artist.cs:655-668`; `Entities/Artist.Page.cs:345-348` |
| Show, episode | Shows, episodes and the episode list from disk | Works for a list read before; else a vacancy whose Retry only reconnects | Vacancy | `Fetch.Edges.cs:106`; `Themes/Classic/.../ClassicPodcastShow.cs:100` |
| Profile, profile lists | The user row from disk; sections are not stored | Header with failed sections | Vacancy | `Themes/Classic/.../ClassicProfilePage.cs:65` |
| Recents | An edge that is not stored | Error vacancy | Error vacancy | `Entities/Recents.Page.cs:239-240`; `Store.cs:811-821` |
| History, Settings, Local files, What's new (cached notes) | Local | Works | Works | `Shell/Shell.History.UI.cs:26-30`; `Screens/Settings.Page.cs:42`; `Entities/Playlist.Page.cs:67` |
| Concerts, a concert | Not stored | Error vacancy | Error vacancy | `Entities/Concert.Hub.cs:188` |
| DJ | Live | Its own page: "You're offline … The music on this PC still plays." It reads `Auth == Offline`, so not in a real outage (F1) | Same | `Entities/Dj.Page.cs:225-242` |
| Live radio, stations | Modules | The module's own error | Same | `Platform/Modules.RadioPlayback.cs:130` |
| Now-playing bar | The deck | A stream that stalls shows "Connection lost — reconnecting…" after 1.5 s and faults after 90 s: "Can't play — check your connection", Retry. Local files play on. | The restored deck is shown paused; Play faults for a catalog track | `Shell/Shell.PlayerBar.cs:177-183`, `426`; `Playback/Playback.Audio.cs:31-36`; `Shell/Shell.Host.Deck.cs:50-61` |
| Queue panel | The deck's rows | No offline handling: rows look playable | Restored rows (up to 200) | `Entities/Queue.cs:9-18`; `Shell/Shell.Host.Deck.cs:142-145` |
| Lyrics panel | One file per track on disk, else the network | Cached lyrics show. Otherwise "Lyrics need a connection" with Retry | Same | `Shell/Lyrics.Host.cs:25-26`, `2063-2070`; `Shell/Lyrics.UI.cs:898-904` |
| Friends panel | Network; rows held from earlier stay | Held rows, else an error state | Error state | `Shell/Rail.cs:324-331`; `Spotify/Spotify.Friends.cs:133-141` |
| User actions | See section 7.3 | Reverted or refused (F4) | Same | section 7.3 |

What works today, in one line: local files, settings, history, and the pages whose rows happen to be on disk, as long
as the app was already running when the network went away. Nothing tells the user which state they are in.

---

## 3. Architecture and layering

```
 UI thread                                   any thread                         wavee-offline-db thread      wavee-store thread
 ─────────                                   ──────────                         ───────────────────────      ──────────────────
 Connectivity (static host)   ◄─ Report ──   Wire.Note (every HTTP outcome)     OfflineDb (transfer plan)    Store (library.db)
   State, Account, Steady                    IProviderLink (session standing)     outbox, outbox_log           disk pins (a set)
   verbs: RetryNow, SetOfflineMode           Transfers (portal evidence)          collection / item cards      lists: +album, +artist
        │ Now (packed, any thread) ───────►  Transfers.SampleEnvironment                 ▲                     sweep honours pins
        ▼                                                                                │
 Playability.Of(item, state)   ◄── OfflineInventory, LocalLibrary, provider capability   │
        ▼                                                                                │
 rows · header Play · shuffle · queue · deck restore                                     │
 Outbox (static host) ── Enqueue ───────────────────────────────────────────────────────┘
   overlay: server state + pending actions      delivery worker (thread pool) ── IActionProvider.ApplyAsync
 LocalSearch · Home local feed · stamps                                         (replay when Steady and Account == Live)
```

One rule for every arrow: the UI thread never touches SQLite (`Store.cs:544`, transfer plan section 10), a worker
never touches a signal, and each host posts to the UI through a settable seam assigned in `Shell.AssignPosters`
(`Shell/Shell.Host.cs:475-484`), as `Store.Post` and the planned `Transfers.Post` are.

### 3.1 File map

New files under `src/apps/Wavee/`:

| File | Holds |
|---|---|
| `Platform/Connectivity.cs` | `NetState`, `AccountStanding`, `NetFacts`, `IProviderLink`, the pure `ConnectivityRules` (`Fold`, `Classify`, `Hold`, `Flap`). Nothing but `System`. |
| `Platform/Connectivity.Host.cs` | The static host: the OS subscription, the evidence counters, the 1 s fold tick while not steady, the signals, `Now`, the verbs, the `Stage` door. |
| `Playback/Playability.cs` | `Playable`, `PlayabilityRules.Of`, the reason words. Pure. |
| `Entities/Outbox.cs` | `ActionKind`, `PendingAction`, `ActionResult`, `IActionProvider`, the pure `OutboxRules` (`Lane`, `Coalesce`, `Rebase`, `Overlay`, `Allowed`). |
| `Entities/Outbox.Host.cs` | The static host: `Enqueue`, `Retry`, `Discard`, the pending index the rows bind, the delivery worker, replay. |
| `Entities/Outbox.Db.cs` | The migration and the prepared statements, run on `OfflineDb`'s thread. |
| `Entities/Store.Pins.cs` | `Store.SetDiskPins`, the library-membership clause of the sweep, the pinned-size figure. |
| `Entities/Store.Reseed.cs` | Rows from `offline.db` cards after a fresh or rebuilt cache file. |
| `Entities/Search.Local.cs` | The local search source and its index. |
| `Home/LocalFeed.cs` | The offline Home sections. |
| `Screens/Diagnostics.Inspect.Net.cs` | `state kind=net`, the `outbox` verb, the diag snapshot. |

Edited, by area (section 12 gives each package its files): `Platform/Platform.Wire.cs` (the report call and the
reversible gate), `Platform/Platform.cs` (the scope memory, the setting keys), `Shell/Shell.cs` and `Shell/Shell.UI.cs`
(the strip rule, the vacancy voice, the reveal), `Entities/Track.UI.Bound.cs` (rows read `Playability`),
`Entities/Fetch.cs` (revalidation by age, the fail-fast gate), `Entities/Store.cs` and `Store.Lists.cs` (pins, two
list kinds), `Spotify/Spotify.Library.cs` and `Spotify.Api.Playlist.cs` (writes go through the outbox),
`Playback/Playback.Transitions.cs` and `Playback.Host.Context.cs` (playable landing, local context paging), the
theme files that draw the strip, the vacancy, the rows and the notification panel, and `assets/loc/en-US.json`.

### 3.2 Layer rule

`Platform/Connectivity*.cs` may use `Platform.*`, `FluentGpu.Signals` (host file only) and `FluentGpu.WindowsApi`.
It names no provider: the account's provider registers an `IProviderLink` at the composition root (`App.cs`).
`Entities/Outbox*.cs` names no provider either: it calls `IActionProvider`. `Playback/Playability.cs` reads three
facts handed to it (local file state, the offline inventory, a provider capability) and nothing else. No theme reads
`Connectivity`, `Outbox` or `Auth`: the core host turns them into props (the rule the transfer plan states for its
banner, section 12.3 there).

### 3.3 What this changes in the companion documents

| Document | Change | Why |
|---|---|---|
| Transfer plan 4.1 (`SampleEnvironment`, line 494) | Reads `Connectivity.Now` for `Online` and `Portal` instead of subscribing `NetworkStatus` itself. Its `CaptivePortal` classification (section 7 there) also calls `Connectivity.ReportPortal`. | One home for "is there a network". Otherwise the Downloads page and the shell strip can disagree for the length of a debounce. |
| Transfer plan 4.2, 12.2, 12.3 | `TransferEnvironment` gains `bool Forced`. The gate still returns `Offline`; `block_detail` is `mode`. The chip then reads "Offline mode" and the banner "Offline mode is on. Downloads wait." with "Go online". | "No connection" would be untrue when the user chose it. No new reason, so the fixed order stands. |
| Transfer plan 12.3 | The `Offline` and `Portal` banners are suppressed while the shell lane shows the same state (`Connectivity.ShowsStrip`), not `FrameRules.ShowsOfflineStrip(Auth)`. | The lane now speaks for both, with the same action. One loud layer. |
| Transfer plan 10 | Migration numbers are assigned in ship order. The outbox migration takes the next free `user_version`; its tables have no foreign key into the engine's or the offline manager's tables. | The outbox is useful before the first offline provider exists. It needs only WP-1 and WP-2 of that plan (`OfflineDb`). |
| Owner design, `entries` and `collections` | Their "local metadata" is the `ItemCard` and `CollectionCard` of section 5.2, a versioned blob. | The cache can be rebuilt from them. |
| Owner design, `OfflineCapabilities` | Gains `bool CachePlaysOffline` (default false). | The playability rule needs the provider's word on cached audio (O10). |
| Visuals concept section 1 | "Offline, both play; only Downloaded is guaranteed" becomes "Cached plays offline only where the provider allows it; otherwise it dims with Not downloaded". | F3, O10. |
| Visuals concept section 4, places 2 and 11 | Offline, a row that is only cached dims like any other unless the provider allows its cache offline, and the word is the reason of section 10.5 ("Not downloaded"), not "Not on PC". | F3, O10. |
| Visuals concept section 4, places 1 and 11 | The reserved caption line under the meta line is the page's one status line: download state, pending changes and the stamp share it (section 10.4). "Available offline" is that line's Downloaded reading. | One line, one reserved height. |
| Visuals concept 4b | The indicator's offline readings and its reserved width follow section 10.9. | Shared space. |

---

## 4. Connectivity model

### 4.1 States

Two values, folded separately, because "is there a network" and "who is signed in" fail differently.

```csharp
// Platform/Connectivity.cs
public enum NetState : byte
{
    Online = 0,        // the account's provider answered recently
    Connecting = 1,    // a launch or a wake inside its grace: nothing is said yet
    NoNetwork = 2,     // no route: the OS has none, or nothing at all answers
    Portal = 3,        // a network that answers with its own page (hotel, train, proxy sign-in)
    ServiceDown = 4,   // the network works; the provider does not answer, or will not sign this device in right now
    OfflineMode = 5,   // the user asked for it
}

public enum AccountStanding : byte
{
    Live = 0,            // signed in, the provider's session is up
    Resumable = 1,       // a credential is stored, the session is not up
    SignInRequired = 2,  // the provider refused the credential, or the user signed out
    None = 3,            // no account was ever used on this profile (first run)
}
```

The six states the brief names map onto them:

| Named state | Value |
|---|---|
| Online | `NetState.Online` and `Live` |
| Offline, no network | `NoNetwork` |
| Captive portal | `Portal` |
| Service unreachable | `ServiceDown` (a login refused for a reason that keeps the credential, today's only road to `AuthState.Offline`, is this state too) |
| Signed-out offline | `SignInRequired` or `None`, with any `NetState` but `Online` |
| User-forced Offline mode | `OfflineMode` |

`Shell.Auth` is kept and narrowed: it answers what the chip shows about identity. `AuthState.Offline` and the
`Reconnect` chip form are removed if the owner agrees to O12; until then `FoldAuth` stays as it is and only the
offline tests move.

### 4.2 Facts and the fold

```csharp
public enum OsLevel : byte { Unknown, None, Local, Internet }   // from NetworkStatus.GetConnectivity()

public readonly record struct NetFacts(
    bool Forced,                        // the Offline mode setting
    OsLevel Os, long OsChangedMs,       // the hint, and when it last changed
    long ProviderOkMs,                  // the last answered provider request, or the session going live
    long ProviderFailMs,                // the last provider request that nothing answered
    int ProviderFailsInARow, long ProviderFirstFailMs,
    int ProviderRefusalsInARow,         // answered, but 5xx or 429
    long OtherOkMs,                     // the last answer from any other host (images, lyrics, updates)
    long PortalSeenMs,                  // the last portal evidence
    long LinkWaitingSinceMs,            // the provider's session has been retrying since (0: up, or parked)
    long GraceUntilMs);                 // launch and wake grace

public static class ConnectivityRules
{
    public const int DownHoldMs = 2_000, FailCount = 3, FailSpanMs = 8_000, LinkWaitMs = 10_000, GraceMs = 8_000;

    /// <summary>The raw answer. Pure; all times are Environment.TickCount64. Hold and Flap shape what is published.</summary>
    public static NetState Fold(in NetFacts f, long now)
    {
        if (f.Forced) return NetState.OfflineMode;
        if (f.PortalSeenMs != 0 && f.PortalSeenMs > f.ProviderOkMs) return NetState.Portal;   // until the provider answers as itself
        if (f.Os == OsLevel.None && now - f.OsChangedMs >= DownHoldMs) return NetState.NoNetwork;
        if (f.ProviderOkMs != 0 && f.ProviderOkMs >= f.ProviderFailMs) return NetState.Online; // the newest evidence is good
        if (now < f.GraceUntilMs) return NetState.Connecting;

        bool refusing = f.ProviderRefusalsInARow >= FailCount;
        bool silent = (f.ProviderFailsInARow >= FailCount && now - f.ProviderFirstFailMs >= FailSpanMs)
                   || (f.LinkWaitingSinceMs != 0 && now - f.LinkWaitingSinceMs >= LinkWaitMs);
        if (!refusing && !silent) return f.ProviderOkMs != 0 ? NetState.Online : NetState.Connecting;   // one slow call is not an outage

        bool internetProven = refusing || f.OtherOkMs > f.ProviderFirstFailMs || f.Os == OsLevel.Internet;
        return internetProven ? NetState.ServiceDown : NetState.NoNetwork;
    }
}
```

Where each fact comes from:

| Fact | Source | Note |
|---|---|---|
| `Os` | `NetworkStatus.Subscribe` and `ReadConnectivityAsync` (the engine wraps the Network List Manager) | A hint. `Local` alone never takes the app offline: a firewall that blocks the OS's own reachability check reads `Local` on a working line. `None` held for 2 s does: with no route nothing can answer. |
| Provider outcomes | One call in `Wire.Note` (`Platform/Platform.Wire.cs:446`): `Connectivity.Report(client, status, error)` | Any thread, `Interlocked` counters, no allocation. `inProcess` transports are ignored (`Wire.cs:155`), so the fake catalog never moves the state. |
| Which clients are the provider's | `IProviderLink.OwnsClient(name)` | `Wire.Handler` already takes a client name. |
| Session standing | `IProviderLink.Standing` and its change event | Today's facts behind it: `Spotify.Status`, `Spotify.Fault` (`Spotify/Spotify.Session.cs:231`). |
| Portal | The transfer engine (an HTML body where a file was promised), the provider's client (an answer that is not the provider's own), and status 407 or 511 from any client | Cleared by the next proper provider answer. Re-checked on every OS change. |
| `Forced` | `Platform.Keys.OfflineMode` | Read once at boot, then by the verb. |
| Grace | Set to `now + GraceMs` at the first frame and on `PowerSession.Resumed` | The Home feed's own note explains why a launch must not read as offline first: "two re-packs on each launch" (`Home/Board/HomeProjection.cs:78-80`). |

How an outcome is classified (`ConnectivityRules.Classify`):

| Outcome | Counts as |
|---|---|
| A provider client got any status below 500 except 407 and 429 | `ProviderOk`. A 401, 403 or 404 is an answer: the line works. |
| A provider client got 5xx or 429 | A refusal. It also proves the internet. |
| 407, 511, or a reported foreign answer | Portal evidence |
| A provider client threw (name resolution, connect, secure channel, reset, timeout) | A silent failure |
| Any other client got an answer | `OtherOk` |
| Any other client threw | Nothing. One image host being down is not a state: covers show their palette tile. |
| The app cancelled the request | Nothing |

### 4.3 Debounce, hysteresis and flapping

The raw fold is not published directly. `ConnectivityRules.Hold` applies these, and they are all in one place:

| Edge | Rule | Why |
|---|---|---|
| To `NoNetwork` on the OS hint | After 2 s of `None` | A Wi-Fi roam or an adapter switch drops the route for about a second. The session's own kick debounce is 1.5 s for the same reason (`Spotify/Spotify.Wake.cs:21`). |
| To `NoNetwork` or `ServiceDown` on evidence | 3 failures in a row spanning at least 8 s with no success between, or the session retrying for 10 s | One slow call or one reset is not an outage. The ladder's first two tries land inside 10 s (`Spotify/Spotify.cs:644-648`). |
| To `Online` | One proper provider answer, then 3 s with no silent failure | Up is evidence, not the OS's claim. |
| `Portal` to `Online` | A proper provider answer | The user finished the sign-in page. |
| Launch and wake | `Connecting` for at most 8 s, ended early by the first evidence either way | No offline words flash at a normal start. |
| Flap guard | 3 published changes inside 60 s make the state unsteady: a non-online state then stays at least 30 s, doubling to 120 s; it clears after 5 min steady | The strip must not blink on a bad train connection. |
| `Steady` (a separate signal) | `Online` for 10 s unbroken, 30 s while unsteady | The outbox and the fetch resume wait for it, so a half-second of connection does not start a replay that is cut off. |
| The user's "Retry" | Kicks the provider link, resumes held fetches, and is limited to once per 5 s like the existing kick (`Spotify/Spotify.Dealer.Rules.cs:217-228`); the button shows "Trying…" in the same reserved width | Pressing it ten times opens one connection. |

The fold runs on events (each posts one coalesced evaluation) and on a 1 s timer only while the state is not steady
online, because the holds are time rules. Steady online costs nothing per frame.

Publication:

```csharp
public static partial class Connectivity
{
    public static readonly Signal<NetState> State = new(NetState.Connecting);            // UI thread
    public static readonly Signal<AccountStanding> Account = new(AccountStanding.None);  // UI thread
    public static readonly Signal<bool> Steady = new(false);                             // UI thread
    public static NetSnapshot Now { get; }       // any thread: one packed int behind Volatile, like Platform.Network.Current
    public static bool ShowsStrip { get; }       // the strip is up (the Downloads page's banner rule reads it)
    public static void Report(string client, int status, Exception? error);   // any thread
    public static void ReportPortal(string source);                             // any thread
    public static void RetryNow();                                              // UI thread
    public static void SetOfflineMode(bool on);                                 // UI thread
    internal static void Stage(NetState? state, AccountStanding? account);      // the inspector's door
}
```

`Now` follows the any-thread pattern of the cost reading (`Platform/Platform.Settings.cs:204`, `261-265`).

### 4.4 The provider's side

```csharp
/// <summary>What the account's provider tells Wavee about its own connection. Wavee never looks inside it.</summary>
internal interface IProviderLink
{
    string ProviderId { get; }
    string DisplayName { get; }               // the {provider} in the strings
    LinkStanding Standing { get; }            // any thread: Up | Retrying(sinceMs) | Parked | Refused(keepsCredential)
    AccountStanding Account { get; }          // any thread
    event Action? Changed;                    // any thread
    bool OwnsClient(string wireClient);       // which Wire clients are this provider's evidence
    void Kick();                              // "the network may be back": try now
    void Park();                              // stop retrying and keep the credential (no network, or Offline mode)
    void Unpark();
}
```

The existing session already has every piece: the standing is its phase and fault (`Spotify/Spotify.cs:59-90`,
`129-136`), `Kick` exists (`Spotify/Spotify.Session.cs:604-611`), and `Park` is the `Disconnect` event that "keeps
the stored credential" (`Spotify/Spotify.cs:249-251`, `580-593`). Parking while `NoNetwork` is certain replaces a
retry every 30 s for the length of a flight with one kick when the OS reports a route again.

### 4.5 What each state means

| State | Reads | Writes | Playback | Downloads | UI |
|---|---|---|---|---|---|
| `Online`, `Live` | The route's policy (section 6) | Into the outbox, sent at once | Everything | Run | Nothing |
| `Connecting` (8 s at most) | Disk; network asks held, as `Fetch.CanSend` holds them today | Into the outbox; held | The local route at once; a streaming open waits | As online; the engine has its own start and wake waits (transfer plan 9.1, 9.2) | Chip "Connecting…", as today. No strip, no dimming. |
| `NoNetwork` | Disk only. An ask fails fast as unreachable and is remembered for the return (`Fetch.cs:51-54`). | Into the outbox; pending | Local only | Gate `Offline`, "No connection" | Caution strip; unplayable rows dim; vacancies speak the offline voice; chip badge |
| `Portal` | As `NoNetwork` | As `NoNetwork` | Local only | Gate `CaptivePortal`, "Network sign-in needed" | Caution strip with "Open sign-in page" |
| `ServiceDown` | Disk first; asks go out on the fetch backoff (`Fetch.cs:343-348`) | Into the outbox; pending; delivery retries with backoff | The network is allowed: media hosts may answer. Today's stall rules apply (`Playback/Playback.Audio.cs:31-36`). | The environment says online. Rows wait by their own faults: "Retrying in 12 s", "Server not answering". | Caution strip "Can't reach {provider}" |
| `OfflineMode` | Disk only. Nothing is sent at all: images, lyrics, update checks and reports included. | Into the outbox; held until the mode is off | Local only | Gate `Offline` with detail `mode`, "Offline mode" | Neutral strip "Offline mode is on" with "Go online" |
| Any of the four above with `SignInRequired` | The last account's cached pages are not shown: the sign-in surface owns the window, as today (`Shell/Shell.cs:1615-1616`) | Refused: "Sign in to do this." | Local files (section 9, case C) | Gate `Auth`, "Sign in needed", for that provider's rows | The sign-in surface with the offline notice |

The transfer engine's gates, side by side (the words are the transfer plan's, section 12.2 there):

| `Connectivity` | `TransferEnvironment` | Row reason | Downloads page banner |
|---|---|---|---|
| `Online`, `Connecting` | `Online = true` | none | none |
| `NoNetwork` | `Online = false` | `Offline`: "No connection" | "You're offline." Suppressed while the shell strip shows. |
| `Portal` | `Portal = true` | `CaptivePortal`: "Network sign-in needed" | "This network needs you to sign in." Suppressed while the shell strip shows. |
| `ServiceDown` | `Online = true` | `RetryAt` or `HostDown`: "Server not answering" | none: the rows carry it |
| `OfflineMode` | `Online = false`, `Forced = true` | `Offline`, detail `mode`: "Offline mode" | "Offline mode is on. Downloads wait." with "Go online" |
| `SignInRequired` | unchanged | `Auth`: "Sign in needed" | "Sign in to keep downloading." |

A gate is still not an attempt, and an `Interactive` row is still held by `Offline` (the gate's order, transfer plan
4.2).

### 4.6 Edge cases

| Case | Behaviour |
|---|---|
| A VPN or a virtual adapter keeps the OS "available" through an outage | The OS never says `None`; three silent failures over 8 s decide. The result is `ServiceDown` while the OS's own check still claims internet and `NoNetwork` once it stops. Both show saved content; only the strip's words differ. |
| The OS says `Local` on a working line | Stays `Online`: the provider answers. |
| The provider's name does not resolve but other hosts answer | `ServiceDown`. The strip says "Can't reach {provider}", which is true. |
| A proxy asks for credentials (407) or a gateway answers 511 | `Portal`. |
| A portal answers 200 with its own page | The provider's client reports a foreign answer; the transfer engine reports HTML for a file. Either sets `Portal`. Until one does, the fold reads `ServiceDown`, and the page still works from disk. |
| A secure-channel failure on every request (interception) | Silent failures, then `ServiceDown`. No special state. |
| The provider's realtime link is down, plain requests answer | `NetState` stays `Online`; `Account` is `Resumable`; the chip says "Connecting…" as today. Whether a write may go is the provider's `ApplyAsync` answer, not a UI gate. |
| Sleep and wake | Evidence is cleared, grace restarts, the link is kicked by the existing wake path. Faults in the first 10 s after a wake are not counted (the transfer plan's rule, 9.2). |
| The wall clock jumps | Every wait is on `Environment.TickCount64`. |
| Metered network | Not a connectivity state. Cost stays where it is (`Platform/Platform.Settings.cs:180-205`). |
| The headless inspector | Its wire is refused for the whole process (`Shell/Shell.Headless.cs:97`) and its session is the in-process fake. `Connectivity` ignores both and reads `Online` until a state is staged (section 11). |
| Offline mode with a portal or a dead network behind it | `OfflineMode` wins: it is first in the fold. Turning it off starts at `Connecting`. |
| Several providers (lyrics sources, radio modules, local files) | `NoNetwork`, `Portal` and `OfflineMode` are about the machine. `ServiceDown` is about the account's provider only; another source that fails shows its own error, as today. |
| The first evidence at a cold start with no route | `NoNetwork` in about 2.5 s when the OS says `None`; in 10 s otherwise. |

---

## 5. The metadata store

Two files, two jobs. Nothing joins them: no `ATTACH`, no shared transaction, one thread each.

| | `library.<fingerprint>.db` (exists) | `offline.db` (transfer plan) |
|---|---|---|
| Job | A cache of what the provider said. Everything in it can be fetched again. | What exists only on this PC and may not be lost. |
| Holds | Entity rows, library edges, lists, palettes, sync tokens | Transfers, downloaded collections and items with their cards, the outbox |
| Schema change | The file name moves; the old file is removed at boot (`Store.Files.cs:95-116`) | `PRAGMA user_version` migrations, forward only (transfer plan section 10) |
| Durability | WAL, `synchronous=NORMAL`; writes are dropped when the 4,096-job queue is full (`Store.cs:644`, `1387-1402`) | WAL, `synchronous=FULL`, one writer, no dropped write (transfer plan D4, D10) |
| When it breaks | Renamed aside and recreated, then refilled | Never deleted by code: recovered (section 5.6) |
| Thread | `wavee-store` | `wavee-offline-db` |

### 5.1 What is persisted

| What | Today | With this plan | Where |
|---|---|---|---|
| Entity rows (track, album, artist, playlist, show, episode, user, concert) | Yes | Unchanged | `library.db` kind tables |
| Library membership (liked, saved albums, followed artists, saved shows, pins) | Yes | Unchanged, and pinned | `edge` |
| The rootlist, playlist track lists, show episode lists | Yes, when settled and complete | Unchanged, and pinned for the user's own rootlist | `list_head`, `list_item` |
| An album's track list | No (`Album.cs:529-531`) | Yes | A new list kind in `list_head` / `list_item` |
| An artist's lists: popular songs, albums, singles, appears on, related artists | No (`Artist.cs:655-668`) | Yes, each as a list | New list kinds |
| An artist's pick, pre-release, tour dates, chart line | No | No: they are of the moment. Their sections are absent offline (section 6.6). | |
| A profile's public playlists and follow lists | No | Yes for the signed-in user's own profile; no for others | New list kind |
| The Home feed | No, on purpose (`Home.cs:538-540`) | No. Offline Home is composed locally (section 6.5). | |
| Search results, browse, concerts, friends | No | No. Search has a local source (section 6.4). | |
| Recently played | An edge that is not stored (`Store.cs:811-821`) | The local play log already on disk fills the page offline (section 6.1) | `play-log.json`, `play-recency.json` (`Shell.Host.cs:1687-1721`) |
| Covers | The engine's disk cache, 30 days, LRU | Kept while offline; covers of downloads are pinned (section 5.7) | `cache\images`; the downloads root |
| Lyrics | One file per track, 2,000 files or 50 MB (`Lyrics.Host.cs:504-528`) | Lyrics of downloaded tracks are exempt from that trim | `lyrics\` |
| The card of a downloaded collection or item | Not built yet | Yes: the durable source the cache is re-seeded from | `offline.db` |
| Actions waiting to be sent | No | Yes | `offline.db`, `outbox` |
| The scope the cache was written under | No (F2) | Yes | A setting, `session.lastScope` |

A new list kind is rows, not a column. `list_head` carries a revision string, a total and `written_at`; `list_item`
carries a position, a uri and spare integer columns (`Store.Lists.cs:180-189`). An album's track list is one list:
position is the running order. The disc and number of a track belong to the track's own row; if the track row does
not carry them today, `depth` and `wire_pos` do for this list kind (both are integers that only the rootlist reads).
**To confirm when coding**, before the first write: a wrong column choice is the only thing here that could force a
DDL change. A list with no provider revision writes an empty revision and is judged by `written_at`.

### 5.2 The cards in `offline.db`

The offline manager's `collections` and `entries` rows (transfer plan migration 2, owner design) each carry a card:
the few facts a row or a header needs to draw with no cache at all.

```csharp
// Beside the offline manager's rows (the file is that manager's; this plan only fixes the shape).
public readonly record struct ItemCard(
    int V,                       // card version; unknown fields of a newer version are ignored
    string Uri, string Title, string ArtistLine, string AlbumUri, string AlbumTitle,
    int DurationMs, bool Explicit, int Disc, int Number, string ArtKey, long WrittenAtUnixMs);

public readonly record struct CollectionCard(
    int V, string Uri, EntityKind Kind, string Title, string OwnerLine, string ArtKey,
    int ItemCount, string Revision, long WrittenAtUnixMs);
```

Rules:
- The offline manager writes the card in the same transaction that records the item as wanted, from the rows the
  cache holds at that moment. A card is refreshed when the collection's list changes.
- `Store.Reseed` (new) runs after `library.db` was created fresh, rebuilt after corruption, cleared by the user, or
  opened under a scope that holds no row for a downloaded uri. It writes an entity row per card with only the card's
  groups marked known, and the collection's list from the entries in order. The first online visit fills the rest.
- Reseed posts in batches and waits for each to be accepted, as a list save does (`Store.Lists.cs:192`): it never
  rides the path that drops a write when the queue is full.
- A downloaded playlist therefore opens, lists and plays offline after any cache loss. That is the guarantee; the
  cache is the fast path.

### 5.3 The boot scope (fixes F2)

1. At the welcome, beside the account (`Spotify/Spotify.cs:699-707`), persist the scope's market, tier and explicit
   flag as `session.lastScope`. `Platform.ResolveScope` (`Platform/Platform.cs:1285-1299`) builds the boot scope from
   it. The launch then warms the scope the rows were written under, online or not.
2. On an ordinary launch the welcome's scope now equals the boot scope, so `AdoptWelcome` returns early
   (`Spotify/Spotify.Session.cs:367`) and the whole-table switch and second warm no longer happen at every start.
3. With no memory (the first launch after this ships, or settings were reset): if the boot scope resolves to no rows,
   the store adopts the newest scope of the same provider and account, preferring the same locale, and tells
   `Entities` to use it. One query at open, on the store thread.

| Case | Behaviour |
|---|---|
| The account's market or plan changed since the last run | Online: the welcome switches scope, as today; the old scope's rows age out. Offline: the old scope is shown, which is the last truth this PC has. |
| The UI language was changed while offline | The scope differs by locale. Step 3 adopts the previous locale's rows: titles show in the old language until the next online visit. Better than an empty app. |
| The explicit filter was changed while offline | Same: the filter is part of the scope key. Step 3 adopts the other scope; the filter is then applied at draw time by the rows' own explicit flag. **To confirm when coding** that the row rule reads the flag and not the scope. |
| Another account signs in | A different account key: a different scope, as today. Step 3 never crosses accounts. |
| `--fake` | No store on disk (`App.cs:121-128`): nothing changes. |

### 5.4 Size budget, eviction and pins

Three tiers. Only the last one is a cache in the sense of "may be thrown away".

| Tier | What | Evicted | Counted against the 64 MB budget |
|---|---|---|---|
| Downloads | Every row, list, cover and lyric of a downloaded collection or item | Never, while it is downloaded | No |
| Library | Rows named by the library edges; the rootlist; each playlist in it with its list and the rows its list names; the signed-in user's row | Never, while it is in the library | No |
| Cache | Everything else: pages visited, search hits opened, rows a playlist used to name | 30 days unread, then the budget, as today (`Store.cs:129-135`) | Yes |

How a row gets its pin:

```csharp
// Entities/Store.Pins.cs
/// <summary>The offline manager posts the uris of every downloaded collection and item (any thread; replaces the set).
/// generation 0 means "not known yet": the sweep does not run before the first real generation arrives.</summary>
public static void SetDiskPins(long generation, IReadOnlySet<string> downloaded);
```

- **Downloads tier**: the offline manager posts the set at start, after every change to what is downloaded, and after
  a recovery. The sweep tests membership per candidate row. With no offline provider registered the manager posts an
  empty set at once.
- **Library tier**: a SQL clause in the sweep's candidate query: a row is skipped when its uri is the child of a
  library edge, a member of the rootlist, or a member of a list whose head is in the rootlist. `ix_list_item_uri`
  answers the last question (`Store.Lists.cs:178-190`). No write is needed to pin or unpin.
- Both set `SweepFlags.Pinned`, the flag the sweep already has and never receives (`Store.cs:94-99`, `2557`).
- A playlist leaves the library: its rows fall to the cache tier at the next sweep, with their `touched` time, so
  they go within 30 days and not at once.
- An item is removed from downloads: it leaves the set with the next generation.

Guards:

| Risk | Guard |
|---|---|
| The sweep runs before the pin set is known (the first pass is 30 s after open, `Store.cs:557-560`) | The sweep waits for generation 1 or later. If `offline.db` cannot be read this session, the sweep is off for the session. |
| A very large library makes the pinned tiers large | They are shown, not capped: Settings › Storage already has a "kept offline" figure in its metadata line (`Screens/Settings.cs:449-450`; `Themes/Classic/.../ClassicSettings.Storage.cs:721`). Estimate, to be measured with that page on a real profile: a few hundred bytes per track row, so 10,000 liked songs and 300 playlists of 100 songs stay under about 30 MB. |
| "Clear metadata cache" in Settings | Clears the cache tier only. Library edges are already kept (`Store.cs:1599-1652`); downloaded rows are re-seeded from their cards at once. The row's sub-line says so (section 10.8). |
| The budget setting is lowered below what is in use | The cache tier trims to the new budget. Pinned tiers do not move. |

### 5.5 Versioning and migrations

`library.db`: this plan adds no table and no column, so the fingerprint does not move and no one loses a cache
because of it.

| Addition | Stored as |
|---|---|
| Scope memory | A setting |
| Disk pins | A set in memory and a SQL clause |
| Album and artist lists | Rows of existing tables under new list kinds |
| Age for revalidation and stamps | The existing `fetched_at` and `written_at` |
| Offline mode | A setting |

A later change that does move the fingerprint empties the cache once (`Store.cs:1793-1798`). Offline, right after an
update, that would be an empty library. Two protections:
1. Downloads re-seed from their cards (5.2).
2. **Carry-over (owner call, recommended):** when the store creates a new file and an older `library.*.db` is present,
   copy every table whose DDL text is identical in both, then remove the old file. A change to one kind's columns
   then costs that kind only. About 40 lines in `Store.Files.cs`, run once on the store thread before the warm.

`offline.db`: the outbox is one migration (section 7.1). It takes the next free `user_version` at the time it ships
and references no other table. A file written by a newer Wavee follows the transfer plan's rule for the engine; for
the outbox it means actions are refused with a reason (section 7.7), never held in memory where a crash loses them.

Cards carry their own version `V`. A reader ignores fields it does not know; a writer upgrades a card when it next
writes it.

### 5.6 Corruption and loss

| What fails | What happens | What the user sees |
|---|---|---|
| `library.db` will not open, or is another version's or another app's file | Existing: renamed aside, recreated (`Store.cs:984-1094`). New: re-seed downloads; fetch the rest when online. | Online: nothing. Offline: downloads and local files; other library pages show the offline vacancy until the next connection. |
| `library.db` corrupts during a run | Existing: one rebuild, then memory-only (`Store.cs:1452-1462`, `1519-1576`; `Store.Files.cs:208-216`). New: re-seed after the rebuild. | Nothing; the open page keeps its rows in memory. |
| The store's write queue is full | Existing: the write is dropped (`Store.cs:1387-1402`). The row is fetched again some other day. | Nothing. Pinned re-seeding does not use this path. |
| `offline.db` will not open | The transfer plan's recovery owns the file. This plan adds: before anything is replaced, copy the file aside and try to read the `outbox` rows from the copy into the new file. | If pending actions could not be read: one notice, "Some changes made offline couldn't be recovered." with "Details" opening the Sync group. |
| `offline.db` is locked by a second Wavee process | The engine is read-only there (transfer plan D11). The outbox is read-only too: pending marks show, new actions are refused with "Another Wavee window is saving changes." | The refusal toast. |
| The disk is full when an action is written | The insert fails: the action is refused, the control reverts, toast "Not enough disk space to save this change." Nothing is half-recorded. | The toast. |
| A cover is missing or cannot be decoded | The palette tile stays (`Platform/Controls.cs:139-179`). Palettes are stored for 180 days. | A graded tile. |
| A lyrics file is damaged | Treated as a miss: "Lyrics need a connection" offline. | The lyrics panel's vacancy. |
| `session.json`, the sidebar or the Home documents are damaged | Existing loaders fall back to defaults. | An empty queue, default sidebar order. |
| The settings store lost `session.lastScope` | Step 3 of 5.3. | Nothing. |

### 5.7 Images

| Need | Change |
|---|---|
| A cover cached 31 days ago must still show offline | **Engine change, paired PR into `fluent-gpu`:** `DiskImageCache` deletes an over-age file on read and reports a miss (`DiskImageCache.cs:114-118`). Add an option (`AppOptions.ImageCacheStaleWhile`, a `Func<bool>`) that, while true, serves the file and leaves it in place. Wavee passes `() => Connectivity.Now.State != NetState.Online`. Online behaviour is unchanged. |
| Covers of downloads must never be evicted | They are assets of the download (owner design, `assets`), stored under the downloads root in two sizes (row and header). A `DelegatingHandler` added in the existing `ImageHttpHandler` seam (`Shell/Shell.Host.cs:324`) answers a request whose key is a pinned asset from that file, before the network and before the LRU cache. No engine change. |
| A library of 10,000 songs has more covers than the cache's 4,096 objects | Accepted: offline, rows outside the cache show their palette tile. The header cover of a page seen before is usually there. Raising the object count is a setting the engine already has (`DiskImageCache.cs:61`). |
| Offline mode must send nothing | The same `Wire` gate refuses image requests; the cache and the pinned handler still answer. |

---

## 6. Read policy

### 6.1 Per route

Four policies:

- **Local**: never needed the network.
- **Cache first, revalidate**: paint from disk at once; ask the network in the background when the copy is older
  than its TTL or its revision is behind; update in place. Offline: the copy, with a stamp.
- **Network first, local fallback**: ask the network; when the state is not online, or the ask fails, show a local
  result in the same layout.
- **Network only**: needs a connection; offline it shows its vacancy.

| Route | Policy | Revalidated when | Offline it shows | Stamp |
|---|---|---|---|---|
| Home, All | Network first, local fallback | Every visit, as today | The local feed (6.5) | None: the local feed is true now |
| Home, other facets | Network only | | Vacancy: "This part of Home needs a connection." | |
| Search | Network first, local fallback | Every query | Local results (6.4) | A fixed line above the results: "Offline results from your library and this PC" |
| Omnibar suggestions | Network first, local fallback | Every keystroke, as today | History and local matches; no error row | |
| Browse, a category | Network only | | Vacancy | |
| Library: albums, artists, podcasts, audiobooks, playlists | Cache first | On push and at reconnect, as today (`Spotify/Spotify.Library.cs:243-271`) | The saved lists, complete | On the count line when not online |
| Liked Songs | Cache first | Same | The list; unplayable rows dim | Same |
| Playlist | Cache first | The held revision makes the ask a diff (`Fetch.Edges.cs:108-128`) | The saved list; or the vacancy "This playlist isn't saved on this PC yet." when it never settled | On the status line |
| Album | Cache first | Header 7 days; track list 7 days | Header and songs once seen; else header with the section vacancy | Status line |
| Artist | Cache first | Header, stats 24 h; lists 24 h; bio 30 days | What is saved, section by section (6.6) | Status line |
| Show | Cache first | Episode list 1 h | The saved episode list; downloaded episodes play | Status line |
| Episode | Cache first | 7 days | The saved row | Status line |
| Profile (own) | Cache first | 24 h | Header and own playlists | Status line |
| Profile (others), profile lists | Cache first for the header, network only for sections | 24 h | Header; sections vacant | |
| Recents | Network first, local fallback | Every visit | The local play log, newest first | "From this PC" on the count line |
| History, Settings, Local files, What's new | Local | | Themselves | |
| Downloads (transfer plan) | Local | | Itself | |
| Concerts, DJ, live radio, friends | Network only | | Their vacancy (DJ keeps its own offline page) | |
| Lyrics panel | Cache first | Never, once saved | Saved lyrics; else "Lyrics need a connection" | |
| Queue panel, now-playing | Local | | Themselves, with unplayable rows dimmed | |

### 6.2 Revalidation by age

Today a group the disk filled is never asked again that session (`Fetch.cs:765-769`). The planner already has a
`Stale` bit for one case, an edition rollover (`Fetch.cs:73-80`, `1682-1695`). The change:

- When the disk fills a group and `now - fetched_at` is over the kind's TTL, mark it `Stale`. The planner then asks
  once, in the background, only when `Connectivity.Steady` is true and only for rows a mounted page wants (it asks
  `wanted` rows only, `Fetch.cs:352`), so an old cache costs nothing until it is looked at.
- The page stays painted. The answer lands through the same row signals: text changes in place.
- A failed revalidation keeps the copy, backs off on the existing ladder (`Fetch.cs:343-348`) and sets the page's
  stamp.
- A track row is not revalidated by age (30 days is the sweep's own limit): it changes with the list that names it.

| Kind and group | TTL |
|---|---|
| Album header, album track list | 7 days |
| Artist header and stats, artist lists | 24 hours |
| Artist bio | 30 days |
| Show header | 24 hours; episode list 1 hour |
| Episode | 7 days |
| Playlist, rootlist, library edges | No TTL: revision, push and reconnect |
| User profile | 24 hours |

The TTLs are one table in `Entities/Fetch.cs` (`FreshFor(kind, group)`), not settings.

### 6.3 When the age is shown

- **Online and fresh, or online and revalidating: nothing.** Most pages never show a stamp.
- **Not online, or the last revalidation failed:** one stamp per page, on the page's status line (section 10.4),
  from the oldest of the header's `fetched_at` and the list's `written_at`.
- Words, coarse on purpose so nothing ticks: "Updated today", "Updated yesterday", "Updated {n} days ago" (2 to 6),
  "Updated {date}" (7 days and more). Computed at mount and on a connectivity change, never on a timer.
- A copy under one hour old shows no stamp even offline: the strip already says the app is offline.
- Rows never carry a stamp.

### 6.4 Search offline

The same route, page, tabs and row parts. A second source fills them:

```csharp
// Entities/Search.Local.cs
internal static class LocalSearch
{
    /// <summary>Folded-prefix and word matches over what this PC holds. Runs on the store thread; posts one result.</summary>
    public static void Query(string text, SearchFacet facet, int limit, Action<LocalHits> done);
}
```

- **Corpus**, in rank order: downloaded items and collections, the library (liked songs, saved albums, followed
  artists, saved shows, the user's playlists by name and their songs), local files, then any other cached row.
- **Matching**: the house fold (`Playback/LocalMatch.Fold.cs`: lower case, marks removed, generated because
  `string.Normalize` does nothing under invariant globalization). Prefix of any word, all query words must match
  across title, artist line and album title. The title index per kind table (`Store.cs:247-248`, `1683-1684`)
  answers title prefixes; it was built for this and no query uses it yet.
- **Speed**: one statement per kind with a limit, on the store thread, debounced 120 ms; a new keystroke drops the
  previous answer. A library of 10,000 songs answers inside a frame or two on an index. No in-memory copy of the
  catalog.
- **Order inside a tier**: exact title, title prefix, word prefix, artist match; then playable first; then recency
  from `play-recency.json`.
- **Display**: results are grouped as today. Unplayable rows dim like anywhere else. Above the results one line,
  fixed height, always reserved while the state is not online: "Offline results from your library and this PC".
- **No match**: the existing no-match vacancy with "Nothing saved on this PC matches “{query}”."
- **Online with a failed request** (service down): the same local results with the line "Couldn't reach {provider}.
  Showing results from this PC." and Retry.
- **Back online while the page is open**: the local line swaps to the network results by the page's normal loading
  path; the query is kept. No automatic re-run while the user is typing.
- **Omnibar**: history matches already work (`Shell/OmnibarModel.cs:160`); local hits join them, capped at 5, and
  the "Couldn't load suggestions" row is not shown while the state is not online.
- **Typed or pasted links** to something never seen: the target page opens to its offline vacancy.

### 6.5 Home offline

The server feed is never shown stale (the existing decision). When the state is `NoNetwork`, `Portal`,
`ServiceDown` with no feed in memory, or `OfflineMode`, the All facet shows a **local feed** in the feed's own
region, built from the Home's existing shelf parts:

| Section | Source | Shown when |
|---|---|---|
| "Jump back in" | `play-log.json` and `play-recency.json`, newest first, contexts and albums, playable ones first | At least one entry |
| "Your downloads" | The offline inventory, newest first; the header's action "See all" opens Downloads | At least one download |
| "On this PC" | The local file index | Local files exist |
| "From your library" | Saved albums and playlists from the disk edges, most recently played first | The library is not empty |

- The board's own widgets (pins, local widgets) stay where the user put them (`Home/HomeScreen.cs:126-128`).
- A feed already in memory when the network drops stays on screen: nothing is taken away from a page being read.
  The local feed appears on the next mount.
- The launch grace matters here: during `Connecting` the feed region keeps its loading placeholders, then resolves
  to the server feed or the local feed. One resolve, so the board packs once (the failure
  `HomeProjection.cs:78-80` describes was packing twice).
- With nothing at all to show (first run, no cache): the vacancy "Nothing saved on this PC yet", body "Connect once
  and your library will be here next time, even offline.", action "Open local files" (the strip owns Retry).
- Other Home facets: the vacancy "This part of Home needs a connection.", action "Go to Your Library".

### 6.6 An artist page that is only partly saved

Today the whole page is a vacancy (F6). The rule becomes per section:

| Section | Saved | Offline |
|---|---|---|
| Header, stats, bio | Yes, today | Shown |
| Popular, albums, singles, appears on, related | Yes, with this plan, once the page was opened online | Shown; rows dim by playability |
| The same lists, never opened online | No | The section keeps its heading and shows a one-line vacancy at the height of one row: "Not saved on this PC" |
| Pick, pre-release, tour, chart line | Never | Absent, as they are for an artist who has none |
| A list saved only in part (the page was closed before it settled) | No: only complete lists are written | The one-line vacancy |

The page shows whenever the header is on hand (`Entities/Detail.UI.cs:730-741` is the existing rule for detail
pages), with the stamp on its status line. The whole-page vacancy remains only when nothing about the artist is on
this PC. A section's one-line vacancy has a fixed height, so the page does not move when the network returns and the
list replaces it: the list grows downward with the list's own reveal.

The same rule covers an album (header and "Not saved on this PC" in place of the song table, replacing "Couldn't
load these songs", which stays for the online failure), a show and a profile.

### 6.7 Edge cases

| Case | Behaviour |
|---|---|
| A page is open and loading when the network drops | Held asks fail fast as unreachable (`Fetch.cs:486-496`). Sections that arrived stay; the rest show their offline vacancy; the strip appears. No skeleton stays for the length of the outage. |
| The network returns with a page open | `Fetch.Resume` re-plans the remembered asks once `Steady` is true. Vacancies become content by the page's normal reveal. |
| A list on disk is behind the server | Shown as it is. On return the held revision makes the ask a diff, and pending local actions are re-applied over it (section 7.5). |
| A playlist that never finished loading | Not on disk (only settled lists are written). Vacancy: "This playlist isn't saved on this PC yet." |
| A very long list | Written whole once settled; read from disk in one pass as today. No paging offline. |
| A deep link (`wavee://`, a pin, a history entry) to something never seen | The route opens; the page is its offline vacancy with "Go to Your Library". |
| Back and forward through pages whose rows were trimmed from memory | Rows are read again from disk on demand; the nav stack's subjects are memory pins already (`Platform/Residency.Pins.cs:14-23`). |
| A row's facts are stale (a song since removed from the catalogue) | Shown as saved. Playability comes from the local verdict, not from the row. |
| Cached data for a track that is now unavailable in the market | The saved flag is shown; the next online visit corrects it. |
| Two windows of state for one fact (a like made offline, an older server list) | The overlay rule: what the user did last is what the UI shows (section 7.5). |
| The clock is wrong | Stamps use the wall clock and may read oddly; TTLs treat a negative age as stale once. Nothing is evicted on a negative age. |

---

## 7. Offline writes: the outbox

Rule: **an action the user took is written down before anything else happens to it, online or not.** The UI shows
the result at once; delivery is a separate job that may take a second or a week.

Existing durable paths stay where they are, because they work: podcast progress and "mark as played"
(`Spotify/Spotify.Telemetry.Progress.cs:34-67`, `134-198`), play reports (`Spotify/Spotify.Telemetry.Journal.cs:9-58`)
and the mix opt-out map (`Entities/Mix.cs:455-457`, `535-563`). The outbox is for everything that has no durable path
today.

### 7.1 Schema (one migration in `offline.db`)

```sql
CREATE TABLE outbox(
  id            INTEGER PRIMARY KEY AUTOINCREMENT,  -- order of entry
  key           TEXT    NOT NULL UNIQUE,            -- idempotency key: 128 random bits, made once, sent with every try
  account       TEXT    NOT NULL,                   -- provider id and account key; never a display name
  lane          TEXT    NOT NULL,                   -- what the action changes: a library set, a playlist, the rootlist
  kind          INTEGER NOT NULL,                   -- ActionKind
  target        TEXT    NOT NULL,                   -- uri of the thing changed
  subject       TEXT,                               -- uri of the item acted on, when there is one
  payload       BLOB    NOT NULL,                   -- versioned, per kind: names, positions, item identities
  base_revision TEXT,                               -- the list revision the user was looking at
  depends_on    INTEGER,                            -- an earlier action that must be done first (create before add)
  state         INTEGER NOT NULL,                   -- 0 Pending, 1 Sending, 2 Failed, 3 Uncertain (7.6.1)
  sent_at_utc   INTEGER,                            -- unix ms the last try left; set with Sending, read by ResolveAsync
  attempts      INTEGER NOT NULL DEFAULT 0,         -- answers received, not tries
  next_at       INTEGER NOT NULL DEFAULT 0,         -- unix ms; 0 = as soon as the connection is steady
  error         INTEGER NOT NULL DEFAULT 0,         -- the ActionOutcome that failed it
  error_detail  TEXT,
  created_at    INTEGER NOT NULL,
  updated_at    INTEGER NOT NULL
);
CREATE INDEX ix_outbox_lane ON outbox(account, lane, id);

CREATE TABLE outbox_log(                            -- a ring of the last 500 settled actions, for diagnostics only
  id INTEGER PRIMARY KEY AUTOINCREMENT, account TEXT NOT NULL, kind INTEGER NOT NULL, target TEXT NOT NULL,
  subject TEXT, outcome INTEGER NOT NULL, attempts INTEGER NOT NULL, created_at INTEGER NOT NULL, settled_at INTEGER NOT NULL
);
```

A delivered action is deleted in the transaction that settles it; one line goes to `outbox_log`. There is no "done"
state to clean up. No foreign key leaves these tables.

### 7.2 Contracts

```csharp
// Entities/Outbox.cs
public enum ActionKind : byte
{
    LibraryAdd = 1, LibraryRemove = 2,        // like, save, follow: target = the set, subject = the item
    ListAdd = 10, ListRemove = 11, ListMove = 12, ListRename = 13, ListDescribe = 14,
    ListCreate = 20, RootAdd = 21, RootRemove = 22, RootMove = 23,      // RootAdd / RootRemove: follow / unfollow a playlist
    FolderCreate = 24, FolderRename = 25, FolderRemove = 26,
    PinAdd = 30, PinRemove = 31,
    ShowRate = 40,
}

public enum ActionOutcome : byte
{
    Applied, AlreadyApplied,      // done
    Conflict,                     // the target changed; the result carries the current state
    Forbidden, Gone, Invalid,     // refused for good, with a reason
    RetryLater,                   // answered: busy or limited
    Unreachable,                  // nothing answered
    AuthRequired,                 // the account must sign in first
}

public readonly record struct ActionResult(ActionOutcome Outcome, string? NewRevision, string? AssignedUri, int RetryAfterMs, string? Detail);

public enum ActionSupport : byte { Deferrable, OnlineOnly, NotSupported }

/// <summary>What a provider implements so that Wavee can replay user actions. Wavee does not know how it sends them.</summary>
internal interface IActionProvider
{
    string ProviderId { get; }
    ActionSupport Supports(ActionKind kind, string target);
    /// <summary>Applies a run of actions on one lane, in order. Repeating an action with the same key must not apply it twice.</summary>
    ValueTask<ActionResult[]> ApplyAsync(ReadOnlyMemory<PendingAction> run, CancellationToken ct);
}
```

The idempotency contract is the provider's to keep: where its service has no repeat-safe token, its adapter makes
the verb safe to repeat (membership is a set; a list edit names the item's identity, not only its position). Wavee
only promises to send the same key every time.

The provider adapter is the existing write code moved behind the interface: the collection writes
(`Spotify/Spotify.Library.cs:490-507`), the rootlist writes (`:718-752`, `849-999`), create (`:1014-1065`) and the
playlist edits (`Spotify/Spotify.Api.Playlist.cs:192-383`, `655-705`).

### 7.3 Which actions are allowed offline

| Action | Offline today | With the outbox |
|---|---|---|
| Like, save an album, follow an artist, save a show or an episode, follow a user, and their opposites | Flips, reverts at once, toast "Can't change your library right now" (`Spotify/Spotify.Library.cs:194-200`, `490-507`, `526-529`); follow-user is refused before it flips (`Spotify.Library.Profile.cs:23-61`); a saved episode's result is discarded (`Spotify.Podcasts.Saved.cs:250-321`) | **Allowed.** Stays flipped; pending. |
| Add songs to a playlist the user can edit | Not optimistic; fails (`Spotify.Api.Playlist.cs:655-705`) | **Allowed.** Rows appear, pending. |
| Remove or reorder songs | Refused as "not supported", which shows "Sign in to edit Spotify playlists." (`Api.Playlist.cs:207`, `265`; `Entities/Playlist.cs:1418`, `1427-1443`) | **Allowed.** |
| Rename a playlist, edit its description | Refused; the menu rows are disabled (`Api.Playlist.cs:329-335`; `Entities/Playlist.Page.cs:1268-1306`) | **Allowed.** |
| Create a playlist | Refused (`Spotify.Library.cs:1016`) | **Allowed**, with a local id until the provider assigns one. |
| Follow or unfollow a playlist, move it, create, rename or remove a folder | Refused (`Spotify.Library.cs:720`) | **Allowed.** |
| Pin or unpin in the sidebar | A library write (`Spotify.Library.cs:483-488`) | **Allowed.** |
| Rate a show | A request (`Podcasts/PodcastRater.cs:59-90`) | **Allowed**; the last rating wins. |
| Mark an episode played, playback position | Durable already | Unchanged. |
| Queue: play next, add to queue, reorder, clear | Local (`Shell/QueueVerbs.cs:224-230`) | Unchanged. Adding a row that cannot play is refused (section 8.3). |
| "I'm interested" on a concert | Local only (`Entities/Concert.Interested.cs:62-67`) | Unchanged. |
| Download, remove a download | Transfer plan | A download waits at the `Offline` gate. Removing is local and immediate. |
| Delete a playlist | Refused (`Api.Playlist.cs:438`) | **Refused: "Deleting a playlist needs a connection."** It cannot be taken back, and replaying it days later against a playlist someone else has since edited is the one replay nobody wants. A playlist that exists only on this PC (its create is still pending) can be deleted: both actions cancel. |
| Make collaborative, change visibility | Refused | **Refused: "Sharing settings need a connection."** The answer decides who can see or change the playlist; the UI must not show a state that is not true for other people. |
| Change a playlist's cover | A request (`Entities/PlaylistCover.cs:38`, `112`, `134`) | **Refused: "Changing the cover needs a connection."** |
| Start a radio, a DJ session, a mix action | Fails with "Couldn't start radio" (`Playback/Playback.Host.Context.cs:199-215`) | **Refused before trying: "Radio needs a connection."** |
| Anything while signed out | | **Refused: "Sign in to do this."** |

Where the refusal shows: a menu row is disabled and its trailing hint reads "Offline" (`MenuFlyoutItem.AcceleratorText`,
`fluent-gpu/src/FluentGpu.Controls/MenuFlyout.cs:53`); a button is disabled with the sentence as its tooltip; a
drag or a shortcut that cannot be disabled in advance gets the sentence as a toast (`Notify.Say`, dedupe key
`offline.refused:<kind>`).

Whether a playlist can be edited no longer depends on being online: `Editable` needs known capabilities
(`Entities/Playlist.cs:570-593`), which are on the saved playlist row; the online term of `SpotifyEditsLiveOf`
(`:578`) goes, and the outbox's own gate replaces `CanWrite`'s `IsOnline` (`Spotify.Library.cs:194-200`).

### 7.4 Ordering and coalescing

- **Ordering**: by `id` inside a lane. A lane is one library set, one playlist, or the rootlist. Lanes are
  independent. `depends_on` links across lanes (adds to a playlist wait for its create).
- **Coalescing** happens at enqueue, inside the insert transaction, only against `Pending` rows of the same lane.
  A row that is `Sending` is never touched: the new action is appended behind it.

| New action | Earlier pending action | Result |
|---|---|---|
| Remove X from a library set | Add X | Both go: like then unlike is no action |
| Add X | Remove X | Both go: the item was there and still is |
| Add X | Add X | One stays |
| Rename, describe | Rename, describe of the same playlist | The earlier row takes the new text and keeps its place |
| Remove of an item added by a pending add | That add | Both go |
| Move of an item | A pending move of the same item with nothing between them on that lane | One move, from the first origin to the last destination |
| Rename of a playlist whose create is pending | The create | The create takes the new name |
| Delete of a playlist whose create is pending | The create and every action that depends on it | All go |
| Unpin | Pin of the same item | Both go |
| Unfollow playlist | Follow of the same playlist | Both go |
| Remove folder | Create of that folder, with its dependants | All go |
| Remove of an item the server has, then add of the same song | | Not coalesced: the result differs (position, added date) |

After coalescing, the pending count on screen is the number of rows left, so "like, unlike" leaves nothing pending.

### 7.5 What the UI shows while actions wait: the overlay

Today the optimistic state is memory-only (`Entities/Store.Lists.cs:118-121`) and a full replace of a set clears it
(`Entities/Edges.cs:351`; `Entities/User.cs:389`); a pushed playlist change with local pending rows is only marked
dirty (`Spotify/Spotify.Playlist.Ops.cs:1320-1327`). With an outbox that is wrong: a server snapshot arriving during
replay would undo what the user did.

`OutboxRules.Overlay(snapshot, pending)` is a pure function: the server's state for a lane plus that lane's pending
actions in order gives what the UI shows. It runs whenever either side changes: a snapshot lands (push, reconnect
sync, revalidation), an action is enqueued, an action settles or fails. Set membership is by uri. List edits are by
item identity (`item_id` in `list_item`), falling back to uri and occurrence. An action whose item is no longer in
the snapshot is skipped in the overlay and settled as satisfied at replay.

At start the pending rows are read from `offline.db` and the saved lists from `library.db`; the overlay is applied
when either arrives, so the order does not matter.

### 7.6 Replay

Delivery runs when `Connectivity.Steady` is true, `Account == Live` and Offline mode is off. Online, that is at once
after the insert, so an online like still costs one request and feels as it does today.

At a reconnect:
1. The existing library sync and list revalidation run first (`Spotify/Spotify.Library.cs:243-271`;
   `Spotify.Library.Lists.cs:543`), so each lane has the server's current state.
2. Each lane with pending rows is rebased against that state: actions already true are settled as satisfied.
3. Lanes are sent, one run at a time per lane, up to four lanes at once. A run is the lane's leading actions of one
   family (for example 40 likes), so the provider can batch.

| Outcome | What happens |
|---|---|
| `Applied`, `AlreadyApplied` | Deleted, logged. The overlay for that action ends; the snapshot now holds it. |
| `Conflict` | Rebase once against the state in the result (7.7) and send again. A second conflict fails the action. |
| `Forbidden` | The action fails, and so does every pending action behind it on that lane. |
| `Gone` | A remove is satisfied. Anything else fails: the target no longer exists. |
| `Invalid` | Fails with the provider's reason (for example a full playlist). |
| `RetryLater` | Counts as an attempt. Wait the provider's delay, or 5 s, 15 s, 60 s, 5 min, 15 min (the cap). After 8 answered tries the action fails with "The server kept refusing this change." |
| `Unreachable` | Not an attempt. The row returns to `Pending`; the lane waits for `Steady` again. |
| `AuthRequired` | The lane waits for `Account == Live`. Nothing fails. |

- A crash, an exit, a cancel or a timeout after the request left leaves a row whose outcome is unknown. It becomes
  `Uncertain`, never plain `Pending`, and it is not sent again until it is resolved (7.6.1). Sending the same key
  again is only safe where the provider proves repeat-safety for that kind; 7.6.1 is the general rule.
- When `Steady` drops during a send, the request is cancelled and the row returns to `Pending`.
- A pending action never expires. One that has waited 30 days is listed in the Sync group with "Waiting since
  {date}", so the user can discard it. Nothing is thrown away silently.
- Limits: 5,000 pending actions per account. Beyond that a new action is refused: "Too many changes are waiting to
  sync. Connect to continue."

### 7.6.1 A lost response (added 2026-12-09)

The case: the provider applied an action, the answer never arrived, and Wavee stopped or restarted. A blind resend
must not create a second playlist or a second copy of a song, because a list allows duplicates and "the song is in
the list" proves nothing.

**State.** `state` gains `Uncertain` (3). The send path sets `sent_at_utc` and `Sending` in one transaction before the
request leaves. When the run ends without an answer (exit, crash, cancel after send, timeout), every row of the run is
`Uncertain`. At start, every row still `Sending` becomes `Uncertain`. `Uncertain` rows block their lane and their
dependants, exactly as `Sending` rows do.

**Resolution before any resend.** `IActionProvider` gains one member:

```csharp
/// <summary>For actions whose outcome is unknown: is each one already applied? Reads only; never applies.</summary>
ValueTask<ResolveResult[]> ResolveAsync(ReadOnlyMemory<PendingAction> uncertain, CancellationToken ct);

public enum Resolved : byte { Applied, NotApplied, Ambiguous }
public readonly record struct ResolveResult(Resolved State, string? AssignedUri, string? NewRevision);
```

The lane's reconnect sync (7.6, step 1) runs first. Then `ResolveAsync` runs for the lane's uncertain rows, and the
answer decides each row:

| Answer | What happens |
|---|---|
| `Applied` | The row is settled as `Applied`. A create's `AssignedUri` is mapped onto its dependants in the same transaction (7.7, "The create succeeds"). |
| `NotApplied` | The row returns to `Pending` and is sent normally, with the same key. |
| `Ambiguous` | The row is never resent automatically. It fails softly into the Sync group with a choice (below). |

**What a provider must be able to answer, per kind.** This is the adapter's contract, written the same way as the
idempotency rule in 7.2. Wavee never sees how the adapter answers.

- **Set membership** (library add or remove, follow, pin, root add or remove). The set's current state answers it:
  present is `Applied` for an add, absent is `Applied` for a remove. Never ambiguous.
- **`ListCreate`.** The adapter writes a durable pre-send record: the key, the name and `sent_at_utc`. To resolve, it
  looks for a playlist of this account created at or after `sent_at_utc` with that name that no local id is mapped
  to yet.
  - Exactly one is found: `Applied` with its uri.
  - None is found: `NotApplied`.
  - More than one is found: `Ambiguous`.
  - Where the provider can store a client token on the created playlist, the adapter matches on that token instead,
    and the answer is never ambiguous.
- **`ListAdd`.** The pending row carries the anchor (the neighbour's item identity), the song uri, the count, and the
  list revision the user saw (`base_revision`), and the occurrence count it recorded at send time.
  - Where the provider can list the revisions after `base_revision`, the adapter looks for one by this account, at or
    after `sent_at_utc`, that inserted those songs at the anchor.
  - Otherwise it counts the occurrences of the song within the anchor's neighbourhood, against the count recorded
    at send time.
    - The count has grown by exactly the intended number: `Applied`.
    - The count is unchanged: `NotApplied`.
    - Anything else: `Ambiguous`.
- **`ListRemove` and `ListMove`.** Item identity answers them: the item is gone (for a remove), or sits at its target
  (for a move).
- **Rename and describe.** The current text equals the sent text: `Applied`. It equals the text the user saw:
  `NotApplied`. Otherwise: `Ambiguous`.

**Ambiguous, in the Sync group.** Each kind gets its own message and two choices:

| Kind | Message | Choices |
|---|---|---|
| A create | Wavee couldn't confirm that {name} was created. | [Create it] [Discard] |
| An add | 1 song may not have been added to {name}. | [Add again] [Dismiss] |

Choosing "Create it" or "Add again" sends the action with a new key. Wavee never creates a duplicate without that
click.

**Dependants of a create.** Adds to a playlist whose create is `Uncertain` stay `Pending` behind it.
- The create resolves `Applied`: the dependants get the assigned uri and are sent.
- It resolves `NotApplied`: the create is sent again first.
- It fails or the user discards it: the dependants fail with it (7.7).
- An add that depends on the create, and is itself uncertain, is resolved only after the create is resolved.

**Acceptance: run V18** (11.2), against the fixture provider. The fixture's `drop-response` mode applies an action
and then drops the answer.

### 7.7 Conflicts

| Situation | Resolution | What the user sees |
|---|---|---|
| The playlist was edited elsewhere while actions waited | Adds go next to their intended neighbour if it is still there, otherwise to the end. Removes go by item identity; already gone is satisfied. A move applies when the item and its anchor both still exist, otherwise it is dropped. | Adds and removes: nothing. Dropped moves: one notice per playlist, "{name} changed while you were offline. Some reordering wasn't applied." |
| The playlist was renamed elsewhere and renamed offline | The offline name is applied only if the server still has the name the user saw. Otherwise the server's name stays and the action fails softly. | Sync group: "{name} was renamed on another device. Your name “{mine}” wasn't applied." with "Use mine" and "Dismiss". |
| A song the user added was removed from the catalogue | `Invalid` for that item only; the rest of the run continues. | Sync group: "1 song couldn't be added to {name}: it's no longer available." |
| A song the user removed was already removed upstream | Satisfied. | Nothing. |
| Liked offline, already liked elsewhere | `AlreadyApplied`. | Nothing. |
| Liked offline, unliked elsewhere later | The offline action is applied: an explicit action on this PC is not dropped because another device disagreed. | Nothing. |
| Permission lost: no longer a collaborator, or the playlist is now private to someone else | `Forbidden`. The lane fails. The overlay for that lane ends, so the page shows the server's truth again. | Sync group: "You can no longer edit {name}. {n} changes weren't applied." with "Save to a new playlist" when the failed actions include adds, and "Discard". |
| The playlist was deleted elsewhere | `Gone`. Same as permission lost. | "{name} no longer exists. {n} changes weren't applied." Same actions. |
| The create of an offline playlist fails | Its dependants fail with it. The local playlist stays, marked not synced. | On its page's status line: "Not synced · Try again". |
| The create succeeds | The local id is replaced by the assigned uri in the dependants, the sidebar document, the navigation history and the open page's route, in one UI turn. | Nothing; the page does not remount. |
| Two PCs each replay their own outbox | Membership converges because it is a set. List moves follow the rules above. | As above. |
| The item is acted on again while its action is `Sending` | Appended behind it; sent after it settles. | The pending mark stays until both are done. |
| The provider sets a limit (a full library or playlist) | `Invalid` with the reason. | Sync group, the provider's reason. |

A failed action leaves the Sync group only by "Try again", "Discard" or one of its specific actions.

### 7.8 Accounts, sign-out, Offline mode

- Rows carry their account. Only the live account's rows are sent, the rule the telemetry journals already follow
  (`Spotify/Spotify.Telemetry.Delivery.cs:151-178`). Another account never sees them, in the overlay or the Sync group.
- **Signing out with pending actions** asks once: "{n} changes haven't synced yet. If you sign out now they'll be
  sent the next time you sign in to this account on this PC." with "Sign out" and "Stay signed in". They are kept,
  not discarded. **Owner call** (the alternative is to discard on sign-out).
- A credential the provider refuses (not a sign-out by the user) keeps the rows too; they go when the same account
  signs in again.
- Offline mode holds everything. Turning it off starts replay after the steady wait.

### 7.9 What is removed

- `Store.Journal`, `JournalSettle`, `PendingIntents` and their statements (`Entities/Store.cs:2388-2500`): unused.
  The `intent` table's DDL line stays until another change moves the fingerprint (O6).
- The online term in `CanWrite` and the "flip, revert, toast" path for an unreachable provider.
- The `NotSupported` answer for "not online" in the playlist edits, and with it the wrong "Sign in to edit" toast
  for a signed-in user.
- The pending bits that live only in memory, and the "mark dirty" path for a push over pending rows: the overlay
  replaces both.

---

## 8. Playback offline

### 8.1 One rule for "can this play now"

```csharp
// Playback/Playability.cs
public enum Playable : byte { Yes, NeedsConnection, NotDownloaded, NeedsRenewal, NeedsRepair, NoLongerAvailable, Withheld }

public readonly record struct PlayFacts(
    bool IsLocalFile, bool HasLocalLink,      // a file on this PC, or a catalogue song linked to one
    LocalVerdict Offline,                     // the offline provider's local answer: None, Ready, NeedsRenewal, Revoked, Missing, Corrupt, Unsupported
    bool InPlaybackCache, bool CachePlaysOffline, bool ProviderDownloads, bool Withheld);

public static class PlayabilityRules
{
    public static Playable Of(in PlayFacts f, NetState net);   // pure; the rows, header Play, shuffle, the queue and the deck all call it
}
```

| The item is | `Online` | `ServiceDown` | `NoNetwork`, `Portal`, `OfflineMode` |
|---|---|---|---|
| A local file | Plays | Plays | Plays |
| A catalogue song linked to a local file ("Prefer my files", `Playback/LocalLibrary.PlayAs.cs:8-12`) | Plays the file | Plays the file | Plays the file |
| Downloaded, the provider's local verdict is ready | Plays the local copy | Plays the local copy | **Plays** |
| Downloaded, the verdict is "needs renewal" | Plays from the network; renewal is the provider's job | Tries the network | Dimmed: "Go online to renew" |
| Downloaded, the file is missing or damaged | Plays from the network; the repair is queued (transfer plan) | Tries the network | Dimmed: "Download needs repair" |
| Downloaded, the provider withdrew it | By the row's own catalogue state | Same | Dimmed: "No longer available" |
| Only in the playback cache | Plays | Tries the network | Plays only if the provider says its cache may be opened offline (`CachePlaysOffline`, default no). Otherwise dimmed: "Not downloaded" |
| On no disk | Plays | Tries the network; today's stall rules apply | Dimmed: "Not downloaded", or "Needs a connection" where the provider has no downloads |
| A live station, a DJ session, a video with no local file | Plays | Tries | Refused: "Needs a connection" |

Wavee never decides that a stored object may be opened: it asks the provider's local-open (`OpenLocal` and
`InspectLocal` in the owner design) and shows the typed answer. Until an offline provider exists, the last column
is "dimmed" for every catalogue row, which is today's truth (F3), now said plainly instead of promised otherwise.

The facts change through signals that exist or are planned: `OnThisPcFacts.Changed` (`Playback/OnThisPc.cs:210`),
the offline inventory's change signal, `Connectivity.State`. A row binds its dim and its reason word to them; no row
re-renders (`Entities/Track.UI.Bound.cs:236-250` is the bound path today).

### 8.2 Routing

The deck opens with one of two modes (the owner design's terms): `AllowNetwork` or `LocalOnly`. `LocalOnly` when the
state is `NoNetwork`, `Portal` or `OfflineMode`. Under `LocalOnly` the provider's open returns a local source or a
typed verdict at once. It never waits on a connection, so nothing stalls for 90 s.

Today the open path answers "offline" before it looks at anything on disk (`Spotify/Spotify.Audio.cs:1170`), the deck
maps that to a network fault (`Playback/Playback.Audio.cs:4712`), and a network fault parks the deck with Retry
(`Playback/Playback.cs:2601-2637`). The new rule: a `LocalOnly` refusal is not a fault. The item was known to be
unplayable before the open, so the deck never lands on it.

A next track prepared in advance follows the same mode. When the state changes, a prepared item that is no longer
playable is dropped and chosen again.

### 8.3 Play, shuffle, the queue

| Action, while `LocalOnly` | Behaviour |
|---|---|
| Double-click a row that cannot play | Refused. Toast with the row's reason: "This song isn't downloaded. Connect to play it." The deck does not change. Today only withheld rows are refused (`Entities/Track.UI.cs:107-126`). |
| Header Play | Starts at the first playable row. The context is still the whole list. One toast per context: "Playing {n} of {total} songs. The rest aren't on this PC." Today every row is passed (`Entities/Playlist.Page.cs:923-932`). |
| Header Play or Shuffle with nothing playable | Disabled, same size, with the reason on the page's status line: "Nothing here is on this PC." |
| Shuffle | The shuffle bag is drawn from the playable rows only. When the connection returns the bag is rebuilt at the next track boundary from every row not yet played. |
| Next, Previous, the end of a track | The deck lands on the next (or previous) playable row. This is a filter over known facts, not a try-and-skip, so the three-in-a-row guard for row faults (`Playback/Playback.cs:184-205`) is not involved and stays as it is for faults found at open time. |
| No playable row is left | The deck stops at the end of the current track. The bar says "Nothing else here is on this PC." |
| Repeat all | Wraps over the playable rows. With one playable row it repeats that row. |
| Play next, Add to queue for a row that cannot play | Refused with the reason. |
| Rows queued earlier that cannot play now | They stay in the queue, dimmed, under a small heading "Waiting for connection", and the deck takes the first playable queued row instead. They are next when the connection returns. Nothing the user queued is consumed by a skip. |
| Start a radio from a song | Refused: "Radio needs a connection." |

`Playback.Transitions.RowPlayable` (`Playback/Playback.Transitions.cs:998-1007`) is the one place the deck asks; it
gains the `Playability` term. Header Play, shuffle and the queue verbs call the same function.

### 8.4 A context longer than what is loaded

Today a failed page returns no rows and clears the next-page link, so the context ends early
(`Playback/Playback.Host.Context.cs:1038`, `1052-1077`; `Playback/Playback.Transitions.cs:1292-1303`).

- A context whose list is saved (a playlist, an album, Liked Songs, a show) pages from the saved list. The deck
  needs the uris and their order, and both are on disk.
- A context with no saved list (a radio, a provider-made queue) keeps its next-page link and marks the refill as
  deferred. It is asked again when the connection is steady, the way autoplay already defers
  (`Playback/Playback.Host.Autoplay.cs:65-70`, `313-326`).
- Autoplay after the context ends: deferred while not online, as today. The deck stops. Whether Wavee should
  continue with downloads instead is an owner call (section 13).

### 8.5 Losing the connection in the middle of a song

| Playing | Behaviour |
|---|---|
| A local file or a downloaded item | Nothing happens. |
| A streamed song, fully buffered | It plays to its end; the next item follows the `LocalOnly` rules. |
| A streamed song, partly buffered | It plays what is buffered. Then, as today, "Connection lost — reconnecting…" after 1.5 s (`Playback/Playback.Audio.cs:31-36`). When `Connectivity` settles on `NoNetwork` or `Portal`, the deck does not wait out the 90 s: it advances to the next playable item with the toast "Connection lost. Playing what's on this PC." and the action "Go back", which returns to the interrupted song paused at its position. With no playable item it parks as today with Retry. **Owner call**: advance (recommended, the music continues) or always park. |
| `ServiceDown` | Today's rules, unchanged: media may still be reachable. |

### 8.6 Resume after a restart with no network

The deck is restored paused from `session.json` and does not claim playback (`Shell/Shell.Host.Deck.cs:50-61`);
rebuilding the context is deferred until online (`Playback/Playback.Host.Context.cs:1359-1376`).

- With a saved list, the context is rebuilt from disk at once: Next and Previous work offline.
- The restored track is playable: Play resumes at the saved position.
- The restored track is not playable: the bar shows it dimmed with its reason. Play starts the next playable item of
  the context; with none it is disabled with "Not downloaded". The saved position is kept for the track, so it is
  still there when the connection returns and the user goes back.
- The restored queue rows follow 8.3.

### 8.7 Lyrics, covers, video, other devices

| | Offline |
|---|---|
| Lyrics | The saved file shows. Lyrics of a downloaded track are fetched with the download as an asset where the provider offers them, and are exempt from the lyrics trim. Otherwise the existing "Lyrics need a connection" (`Shell/Lyrics.UI.cs:898-904`). The offline test there reads `Connectivity` (`Shell/Lyrics.Host.cs:2063-2064`). |
| Covers | Section 5.7. The now-playing cover of a downloaded item is a pinned asset. |
| Video | A local file plays (`Playback/Playback.Video.Source.cs:17-24`); otherwise the existing fall-back to audio (`Playback/Playback.cs:2604-2605`), which then follows the audio rules. |
| Quality | A downloaded copy plays at the quality it was stored in, whatever the streaming setting says. The bar's quality reading shows what is playing. |
| Play reports | The provider's existing durable journals; nothing new. |
| Other devices | Remote control needs the provider's session: the device list shows "Other devices need a connection." Playback on this PC is not affected. |
| Removing a download that is playing | The offline manager's read lease (owner design) keeps the file until the deck lets go. |

---

## 9. App start offline

No request blocks the first frame today (`App.cs:216-217` starts the login without waiting), and that stays. The
cases:

| # | Situation | What happens | What the user sees |
|---|---|---|---|
| A | Signed in before, cache on disk, no network | The window opens; the sidebar draws from its documents; the store warms the remembered scope (5.3), so library, playlists and saved lists are there; the offline binding is restored without a connection (owner design, `RestoreLocalBinding`); pending actions load; the deck is restored paused. `Connecting` for at most 2.5 s when the OS reports no route, 10 s otherwise, then `NoNetwork`. The provider link is parked and kicked on the next route change. | The app as it was. Chip "Connecting…" briefly, then the strip reveals, unplayable rows dim, Home resolves to the local feed. |
| B | The same, but the network works and the provider does not answer | `ServiceDown` after 10 s. The link keeps its ladder. | Strip: "Can't reach {provider}." Everything else as A; streaming may still be tried. |
| C | The stored credential is expired or was revoked | Not knowable offline: refusing a credential takes an answer. Offline this is case A. When the connection returns and the provider refuses, `Account` becomes `SignInRequired`; today's rule that only a real rejection shows sign-in stays (`Shell/Shell.cs:1619-1631`). The cache, the downloads and the outbox stay on disk for that account. | Offline: as A. After the refusal: the sign-in surface (`Screens/Setup.UI.cs:71`). |
| D | Offline for weeks | Session renewal is the provider's job at the next connection. A download whose local verdict becomes "needs renewal" dims with "Go online to renew". If the provider reports a renew-by date for its offline binding, the Downloads page shows "Go online by {date} to keep your downloads." | As stated. |
| E | Signed out earlier, no network | `SignInRequired` and not online. Signing in needs a connection. | The sign-in surface with a notice above its button: "You're offline. Signing in needs a connection." and "Retry". "Open local files" is offered (owner call, section 13). |
| F | First run ever, no network | `Account = None`. As E. No background check (updates, notes, reports) raises a toast: background work reads `Connectivity` first and stays silent. | As E. |
| G | Signed in, no cache (cleared, damaged, or a new fingerprint with no carry-over), no network | Downloads are re-seeded from their cards, so they list and play. The sidebar draws from its documents. Other library pages have nothing. | Library pages: "Your library isn't saved on this PC yet." Home: the local feed with downloads and local files, or its first-run vacancy. |
| H | Offline mode was on when the app closed | The state is `OfflineMode` from the first frame. No connection is attempted. | The strip is part of the first layout: no reveal, nothing moves. |
| I | A portal network at start | `Connecting`, then `Portal` on the first evidence (otherwise `ServiceDown` after 10 s). | Strip: "This network needs you to sign in." with "Open sign-in page". |
| J | A second Wavee process | `offline.db` is held by the first (transfer plan D11): read-only outbox here. | Actions are refused with "Another Wavee window is saving changes." |
| K | `--fake`, the headless inspector | No store on disk, an in-process session: `Online` unless a state is staged. | The demo, unchanged. |
| L | The network returns later | The link is kicked, the state becomes `Online` on the first answer, `Steady` 10 s later. Then: fetch resume, library sync, outbox replay, transfer gates clear. | The strip conceals; rows undim; pending marks clear as actions settle. |

---

## 10. UI states: exact text and placement

### 10.1 The rules this section follows

| Owner rule | How it is kept |
|---|---|
| At most one layer shouts (`Shell/Shell.cs:2056-2059`) | Only the strip has a caution fill. The chip badge, the row dim, the downloads indicator and the vacancies are quiet while it is up. |
| No layout jumps | The strip reveals and conceals with `SizeMode.FlowReveal` (`fluent-gpu/src/FluentGpu.Engine/Foundation/LayoutTransition.cs:32`). Every other new state lives in a slot that is already reserved: the chip's box, the 14 DIP mark slot, the status line, the row's reason lane. |
| State is visible at rest | Offline: the chip badge. A pending action: the mark on its row and the count on the page's status line. A failed action: the bell's attention dot. None needs hover. |
| One home per verb | "Retry" lives on the strip. While the strip is up, an offline vacancy offers navigation only. "Offline mode" is one setting with two switches, like Private session. |
| Compact targets are 40 DIP or more | The strip's action and the Sync group's row actions are 40 DIP tall in Compact. |
| Theme contracts change by addition | New props only (10.12). A theme reads no host: the core builds every word. |
| Classic was verified | This section changes Classic views. It needs the owner's yes (section 13, Q3). |

### 10.2 The strip (the shell lane above the page)

Place: the existing lane, first child of the content column, above the page and below the title bar
(`Shell/Shell.UI.cs:948`). Classic: a caution-filled line with a trailing button (`ClassicOfflineStrip.cs:25-48`).
WinUI: an InfoBar with title and body (`WinUiOfflineStrip.cs:23`). Zune: a notice line, with a short form in
Compact (`ZuneOfflineStrip.cs:24-31`).

| State | Classic (one line) | WinUI title / body | Zune / Compact short form | Action |
|---|---|---|---|---|
| `NoNetwork` | You're offline · showing saved content. *(existing `common.offline`)* | You're offline / Showing what's saved on this PC. | You're offline · showing what's on this PC / Offline | Retry |
| `Portal` | This network needs you to sign in. | Network sign-in needed / This network needs you to sign in before Wavee can connect. | Network sign-in needed / Sign-in needed | Open sign-in page |
| `ServiceDown` | Can't reach {provider} · showing saved content. | Can't reach {provider} / Your connection works, but {provider} isn't answering. | Can't reach {provider} / No service | Retry |
| `OfflineMode` | Offline mode is on · showing saved content. | Offline mode / Wavee is using only what's saved on this PC. | Offline mode / Offline mode | Go online |
| After Retry, for up to 5 s | unchanged | unchanged | unchanged | Trying… (disabled, same width) |
| `Connecting`, `Online` | No strip | | | |
| Signed out | No strip: the sign-in surface carries the notice (10.10) | | | |

- Severity: caution for the first three, neutral for Offline mode (the user chose it).
- Height is fixed per theme and tier (Classic 36 DIP). Every text is one line with an ellipsis; the action's slot is
  as wide as the widest label of the set, so a state change swaps words and nothing else moves.
- Motion: the lane grows from zero height and the page moves with it; the same in reverse. At a start in Offline
  mode the lane is part of the first layout and does not animate.
- "Open sign-in page" does what the transfer plan's banner action does (its section 12.3). Recommended target: the
  system's network flyout, where Windows shows a hotspot's sign-in. Wavee then names no web address of its own
  (section 13, Q11).
- Not closable in the first phase, as today. Whether Offline mode's strip may be closed is Q4.

Retired or corrected words: the Zune notice "You're offline · cached music still plays" (not true, F3) becomes the
line above. `common.offlineBanner` ("Cached content still works; playback and edits resume when you're back.")
becomes "You're offline. Saved pages still open, and your changes sync when you're back." once the outbox ships;
before that it loses the promise about edits.

### 10.3 The title bar chip

| State | Chip | Tooltip |
|---|---|---|
| `Online`, `Live` | Profile | (as today) |
| `Connecting`, or `Online` with the account still resuming | "Connecting..." (existing `shell.connecting`) | |
| `NoNetwork`, `Portal`, `ServiceDown` with a stored account | Profile with a badge: an 8 DIP caution dot on the avatar's lower right corner, inside the chip's 32 DIP box | Offline / Network sign-in needed / Can't reach {provider} |
| `OfflineMode` | Profile with a neutral badge | Offline mode |
| `SignInRequired` | "Sign in" (existing `shell.signIn`) | |

The badge adds no width, so the chrome budget is untouched (`Shell/Shell.Chrome.cs:76-100`, `410-418`). The accent
"Reconnect" form (`Shell/Shell.cs:2046-2054`; `ClassicTitleBar.cs:210-223`) goes, with its priced width: its verb is
the strip's Retry (Q2). If the owner keeps it, the strip loses its Retry instead; they do not both stay.

Tray: the existing offline glyph and "Offline" word (`Platform/Tray.cs:193`, `254-257`) read `Connectivity`;
Offline mode reads "Offline mode".

### 10.4 The page status line

Place: the reserved caption line under a detail page's meta line (visuals concept section 4, place 1). It is always one line high,
used or not. It carries the page's one status, by priority:

| Priority | State | Text | Action on the line |
|---|---|---|---|
| 1 | Actions on this page failed | {n} changes didn't sync | Review (opens the Sync group) |
| 2 | A playlist made offline whose create failed | Not synced | Try again |
| 3 | Actions on this page are waiting, not online | {n} changes waiting to sync | |
| 3 | Actions are being sent (shown only after 2 s, so a normal online action never flashes it) | Syncing… | |
| 4 | Download state (visuals concept) | Downloaded · 50 songs · 412 MB, and that document's other readings | That document's |
| 5 | Nothing on the page can play now | Nothing here is on this PC. | |
| 6 | The copy is old and the app is not online, or revalidation failed | Updated today / Updated yesterday / Updated {n} days ago / Updated {date} | |

At most two segments, joined by " · ": the highest priority first, then the next one that fits whole. A segment is
never cut by an ellipsis; it is left out.

Library pages have no such line: the stamp joins the existing count line ("128 albums · Updated 3 days ago").
Search has its fixed line above the results (6.4). Recents reads "From this PC" on its count line.

### 10.5 Rows

| Place | State | What shows |
|---|---|---|
| Track, episode and card rows everywhere (tables, queue, search, shelves) | Cannot play now | The row at 0.45 opacity (`Entities/Track.UI.cs:217`), and the reason word in the lane that says "Not on PC" today (`ClassicTrackTable.cs:715`, `745`; `ClassicRowCells.cs:140-146`) |
| Reason word | Not downloaded, on a provider with downloads | Not downloaded |
| | No local copy, provider has no downloads | Needs a connection |
| | Verdict "needs renewal" | Go online to renew |
| | File missing or damaged | Download needs repair |
| | Withdrawn | No longer available |
| Reason tooltip | | You're offline, and this song isn't saved on this PC. *(existing `track.notOnThisPcReason`)* |
| The 14 DIP mark slot (visuals concept) | An action on this row is waiting | A pending glyph. Tooltip: Waiting to sync |
| | An action on this row failed | A caution glyph. Tooltip: Didn't sync · {reason} |
| | Neither | The download mark, as that document defines |
| A heart, a "Following" button, a saved check | Changed offline | Its new state, at once, at rest. The mark slot says it is pending. |
| A sidebar row | A playlist created or followed offline | The row, with the pin's existing pending state (`Shell/Sidebar.Layout.cs:751-769`) |
| | A pinned page that is not on this PC | Quieted: "Not available offline" *(existing `sidebar.pin.offline`)* |
| Queue panel | Queued rows that cannot play now | Under the heading "Waiting for connection", dimmed with their reason |
| A section of a detail page that was never saved | | The section's heading, then one row-high line: Not saved on this PC |

The mark slot's order when several apply: failed sync, pending sync, then the download marks.

### 10.6 Failed and pending actions: the Sync group

Place: the notification centre, as its first group. The contract slot exists and is unwritten today
(`Theming/Contracts/NotificationsProps.cs:79`; `ClassicNotifications.cs:59`, `WinUiNotifications.cs:59`, `77-94`,
`ZuneNotifications.cs:65`). It replaces the unused "n playlist changes still syncing" line.

| State | Text | Actions |
|---|---|---|
| Waiting, not online | {n} changes waiting to sync / They'll be sent when you're back online. | |
| Waiting, Offline mode | {n} changes waiting to sync / Offline mode is on. | Go online |
| Sending | Syncing {n} changes… | |
| Waiting more than 30 days (per action) | Waiting since {date} | Discard |
| Failed, group heading | {n} changes didn't sync | Discard all (asks: "Discard {n} changes that didn't sync? This can't be undone.") |
| Failed, per action | {what} · {why}, for example: Couldn't add 3 songs to Road Trip · You can no longer edit this playlist. | Try again, Discard |
| Failed rename | {name} was renamed on another device. Your name “{mine}” wasn't applied. | Use mine, Dismiss |
| Failed adds, permission lost or playlist gone | You can no longer edit {name}. {n} changes weren't applied. / {name} no longer exists. {n} changes weren't applied. | Save to a new playlist, Discard |
| Nothing waiting, nothing failed | The group is absent | |

- The bell shows its attention dot while anything has failed. Waiting actions alone do not raise it.
- Toasts, each once: the first action queued in an outage, "You're offline — this change will sync when you're
  back." *(existing `detail.edit.queuedOffline`, dedupe key `outbox.queued`, re-armed when online)*; the first
  failure of a replay, "{n} changes didn't sync." with "Review" (dedupe key `outbox.failed`).
- A refused action: the sentence of section 7.3, as a tooltip on the disabled control or as a toast.

### 10.7 Vacancies per route

One control (`Platform/Controls.cs:1540-1560`). The title follows the state: "You're offline" *(existing)*,
"Network sign-in needed", "Can't reach {provider}", "Offline mode is on". The strip owns Retry, so the actions
here are navigation; in Offline mode the first action is "Go online", on a portal "Open sign-in page" stays on the
strip only.

| Route | Body | Action |
|---|---|---|
| A playlist, album, artist, show, episode or profile never opened on this PC | {Page} isn't saved on this PC yet. It will be here after you open it once while connected. | Go to Your Library |
| A library page with no cache | Your library isn't saved on this PC yet. | Open local files |
| Home, a facet other than All | This part of Home needs a connection. | Go to Your Library |
| Home, nothing local at all | Title: Nothing saved on this PC yet. Body: Connect once and your library will be here next time, even offline. | Open local files |
| Search, no local match | Nothing saved on this PC matches “{query}”. | |
| Browse, a category | Browse needs a connection. Your library still works. | Go to Your Library |
| Concerts, a concert | Concerts need a connection. | Go to Your Library |
| Recents with an empty play log | Nothing played on this PC yet. | |
| Friends panel | Friend activity needs a connection. | |
| Lyrics panel | Lyrics need a connection / These lyrics aren't saved on this PC yet. They'll appear when you're back online. *(existing)* | |
| DJ | Its own offline page *(existing, `Entities/Dj.Page.cs:225-242`)* | |
| Other devices list | Other devices need a connection. | |

Once the first offline provider ships, "Go to Your Library" becomes "Go to Downloads" (visuals concept section 4, place 11) and
the general body regains "Your downloads still work."; until then no text mentions downloads.

### 10.8 Settings and the profile menu

| Place | Control | Text |
|---|---|---|
| Settings › Account, under Private session (`Screens/SettingsSpec.Account.cs:38-40`) | Toggle | Offline mode / Use only what's saved on this PC. Wavee won't connect, sync or download until you turn it off. |
| Profile menu, under Private session (`Platform/Actions.Rules.cs:68`; `Shell/Shell.Overlays.UI.cs:515-518`) | Toggle row | Offline mode |
| Turning it on while the playing item has no local copy | Confirm | Turn on Offline mode? / The song that's playing isn't saved on this PC and will stop. / Turn on, Cancel |
| Settings › Storage, the metadata cache row | Sub-line | Album, artist and playlist details kept for offline use. Your library and downloads are never cleared from here. |
| Settings › Storage, the same row's figures | Existing line | {db} database - {cache} cache, {pinned} kept offline … *(existing `settings.storage.metadataCacheStats`)* |
| Settings search, the "Downloads and offline listening" pointer (`Screens/SettingsSearch.cs:155`) | Line | Until downloads ship: Wavee has no downloads yet. Playing music needs a connection; saved pages still open offline. |

### 10.9 The downloads indicator and the offline state share space

They are two facts with two homes, and they never trade places:

| Fact | Home at rest | Carries the sentence and the verb |
|---|---|---|
| The app is offline | The chip badge | The strip |
| Downloads are waiting | The global indicator (visuals concept 4b: WinUI sidebar footer row, Classic title bar icon left of the chip, Zune pivot band) | The Downloads page |
| Changes are waiting | The row marks and status lines | The Sync group |

| Connectivity | The indicator, with a queue | The indicator, with no queue |
|---|---|---|
| `NoNetwork` | Waiting for connection · {n} *(visuals concept)* | Absent. The indicator does not appear because the app is offline. |
| `Portal` | Network sign-in needed · {n} | Absent |
| `ServiceDown` | Its normal reading; rows carry "Retrying in …" or "Server not answering" | Absent |
| `OfflineMode` | Offline mode · {n} waiting | Absent |

- While the strip is up the indicator's glyph is neutral, never caution: one loud layer.
- Classic's indicator is a 32 by 32 icon: the reading is its tooltip and the glyph changes to the waiting form.
  It sits beside the chip, so "offline" (badge) and "downloads waiting" (icon) read as two small facts.
- Zune's word line reserves the width of its widest reading; in Compact it is the ring disc with the count.
- This plan adds no width to the chrome: the indicator is priced once by the visuals work, the badge is free.
- Pending changes never appear in the downloads indicator.

### 10.10 The sign-in surface with no connection

| State | Text | Actions |
|---|---|---|
| Signed out or first run, not online | You're offline. Signing in needs a connection. | Retry; Open local files (Q10) |
| A sign-in attempt that failed for the network | The existing `auth.networkError` | |

The notice sits in a slot above the sign-in button that is always reserved, so the button does not move.

### 10.11 The now-playing bar and playback toasts

| Place | State | Text |
|---|---|---|
| Bar, status line | A stream stalled | Connection lost — reconnecting… *(existing)* |
| Bar, status line | A network fault while `ServiceDown` | Can't play — check your connection *(existing)*, Retry |
| Bar, status line | The context has nothing else playable | Nothing else here is on this PC. |
| Bar, the restored track cannot play | The title dimmed, the row's reason word | Not downloaded |
| Toast | Play on a list that is partly playable | Playing {n} of {total} songs. The rest aren't on this PC. |
| Toast | A row that cannot play was double-clicked or queued | This song isn't downloaded. Connect to play it. |
| Toast, with "Go back" | The connection was lost in the middle of a stream | Connection lost. Playing what's on this PC. |
| Toast | Radio, DJ, mix | Radio needs a connection. |

### 10.12 Contract and view changes, by theme

Additive props, built by the core:

| Contract | Addition |
|---|---|
| `OfflineStripProps` (`Theming/Contracts/OverlayProps.cs:96-103`) | `Kind` (offline, portal, service, mode), `Title`, `ActionLabel`, `OnAction`, `Busy`. `Message` and `OnRetry` stay. |
| `OfflineVacancyProps` | `Title`, `Body`, `ActionLabel`, `OnAction`. `Page`, `OnRetry`, `GoToLibrary` stay; `OnRetry` is passed null while the strip is up. |
| `NotificationsProps` | `Sync` (counts, state, the failed rows with their actions) beside `PendingEdits`, which is then removed. |
| Row presentation | `Playable` reason and `SyncMark`, read by the bound row path. |
| Title bar props | `OfflineBadge` (none, caution, neutral) and its tooltip. |
| Detail header props | `StatusLine` (segments, action). |

Views that change in each of the three themes: the strip, the content-state lane (the reveal), the offline vacancy,
the title bar chip, the row's reason lane and mark slot, the notification panel, the detail header's status line.
Classic's are `ClassicOfflineStrip.cs`, `ClassicContentState.cs`, `ClassicOfflineVacancy.cs`, `ClassicTitleBar.cs`,
`ClassicTrackTable.cs`, `ClassicRowCells.cs`, `ClassicNotifications.cs` and the detail header.

### 10.13 Strings (`assets/loc/en-US.json`)

New keys, grouped; the texts are the ones in the tables above.

| Group | Keys |
|---|---|
| `net.strip.*` | `offline`, `offlineTitle`, `offlineBody`, `portal`, `portalTitle`, `portalBody`, `portalAction`, `service`, `serviceTitle`, `serviceBody`, `mode`, `modeTitle`, `modeBody`, `modeAction`, `trying`, and the Zune short forms |
| `net.chip.*` | `offline`, `portal`, `service`, `mode` (tooltips) |
| `net.stamp.*` | `today`, `yesterday`, `days`, `date`, `fromThisPc` |
| `net.vacancy.*` | `notSaved`, `notSavedBody`, `libraryNotSaved`, `homeFacet`, `homeEmptyTitle`, `homeEmptyBody`, `browse`, `concerts`, `friends`, `devices`, `section`, `openLocalFiles` |
| `net.search.*` | `offlineLine`, `serviceLine`, `noLocalMatch` |
| `net.home.*` | `jumpBackIn`, `yourDownloads`, `onThisPc`, `fromYourLibrary`, `seeAll` |
| `net.play.*` | `notDownloaded`, `needsConnection`, `renew`, `repair`, `gone`, `partial`, `nothingHere`, `nothingElse`, `rowRefused`, `lostAdvanced`, `goBack`, `queueWaiting`, `radio` |
| `sync.*` | `waiting`, `waitingBody`, `waitingMode`, `sending`, `since`, `failedHeading`, `discard`, `discardAll`, `discardAllConfirm`, `tryAgain`, `review`, `useMine`, `saveToNew`, `renamedElsewhere`, `forbidden`, `gone`, `itemUnavailable`, `movesDropped`, `kept`, `tooMany`, `notSynced`, `pendingMark`, `failedMark`, `signOutTitle`, `signOutBody`, `lost` |
| `sync.refused.*` | `delete`, `sharing`, `cover`, `signedOut`, `otherWindow`, `diskFull` |
| `settings.account.offlineMode*` | `title`, `sub`, `confirmTitle`, `confirmBody`, `confirmYes` |

Reworded: `theme.zune.overlays.offlineNotice` and `offlineNoticeShort`, `common.offlineBanner`,
`common.offlineNeeds` (no "downloads" until they exist), `settings.pointers.downloads` line,
`settings.storage.metadataCacheSub`. Retired: `notifications.pendingSync`, `detail.edit.offlineSpotifyEdits` as the
offline answer (it stays for a user who is in fact signed out), `track.notOnThisPc` once the reason words replace it.

---

## 11. Diagnostics and verification

No tests, ever (repo rule). Everything below is the headless inspector, a real-window run on the secondary monitor
with a scratch `--profile`, and screenshots that are looked at. Nothing here runs against the owner's live profile,
and no `--spotify-*` probe is used.

### 11.1 Inspector and diag doors

| Door | What it does |
|---|---|
| `state kind=net value=online\|connecting\|offline\|portal\|service\|mode [account=live\|resumable\|signin\|none]` | Calls `Connectivity.Stage`. The strip, the chip, the row dim, the vacancy voice and the Home feed all follow, because they read the one host. This makes the strip renderable in the inspector, which it is not today (`Shell/Shell.UI.cs:1111-1138`). |
| `state kind=offline`, `kind=offline-rows` | Kept as names. `offline-rows` becomes `net value=offline`; `Shell.InspectOffline` (`Shell/Shell.UI.cs:1114`) is deleted. |
| `state kind=stale age=3d` | Stages the stamp on the mounted page. |
| `state kind=partial` | On an artist, album or show: marks the lists as not saved, so the section vacancies show. |
| `outbox do=stage pending=<n> failed=<n> [target=<uri>]` | Stages pending and failed actions in memory (nothing is written), so marks, status lines and the Sync group can be rendered. `outbox do=list` prints them. |
| `outbox do=replay outcome=applied\|conflict\|forbidden\|gone\|retry` | Runs the delivery worker against a fixture `IActionProvider` that answers as asked. The fixture is product code behind developer mode, like the transfer plan's fixture provider; it asserts nothing. |
| `wavee://diag?cmd=net` | A snapshot for real-window runs: state, account, steady, the facts, and the last 20 transitions with the fact that caused each. |
| `wavee://diag?cmd=net&force=offline\|portal\|service\|off` | Stages a state in a real window (the same door as the inspector's). `force=offline` also arms the `Wire` gate, so the run sends nothing. |
| Logs page | A `net` category: one line per published transition. |

### 11.2 Runs

Each run is rendered in Classic, WinUI and Zune, at a Compact, a Standard and a Wide size of the boards, with
`lint min=error` clean and the PNG looked at.

| # | Run | What must be seen |
|---|---|---|
| V1 | **Before any code.** Open a copy of a real profile's `library.*.db` read-only and list the `scope` rows. Compare with the boot scope of `Platform.ResolveScope`. | Confirms or refutes F2. If the boot scope does match a filled row, package O3 shrinks to "no scope switch at the welcome". |
| V2 | `mount route=home`, then `state kind=net value=offline`, `trace=90 prefix=offline` with `--gate` | The strip reveals; no key moves at once; the page moves with the lane. The same for the conceal. |
| V3 | The strip in each of the four states, and "Trying…" | Text fits on one line at every size; the action slot does not change width between states. |
| V4 | A `crossing` at each tier edge with the strip up, both ways | No rebuild of the strip or the chip. |
| V5 | `route=liked`, `net value=offline` | Rows that cannot play are dimmed with their reason word; local rows are not; the chip shows its badge; `lint` reports Retry once. |
| V6 | Every route of section 2 under `net value=offline`, then `value=service`, `value=mode` | The vacancy or content of sections 6.1 and 10.7; no skeleton that does not end; no page speaking the Error voice. |
| V7 | `route=artist` with `state kind=partial`; then `kind=loaded` with a trace | Section vacancies at one row height; when the lists arrive nothing above them moves. |
| V8 | `route=playlist`, `state kind=stale age=3d`, with and without a staged download state | The status line's priorities; a segment is dropped whole, never cut. |
| V9 | `outbox do=stage pending=3 failed=1` on a playlist; open the notification centre | Pending marks in the mark slot, the status line count, the Sync group's rows and actions, the bell's dot. |
| V10 | `outbox do=replay` with each outcome | The pending mark clears on `applied`; `forbidden` returns the page to the server's rows and lists the failure; `conflict` re-applies once. |
| V11 | `route=search` with a query under `net value=offline` | Local results in the normal layout with the fixed line above them; the no-match vacancy. |
| V12 | `route=home` under `net value=offline`, with and without staged downloads | The local feed sections; one pack of the board (a trace over the grace shows no second pack). |
| V13 | Settings › Account and the profile menu | The Offline mode toggle in both; flipping one flips the other; the strip appears in its neutral form. |
| V14 | A real-window run with a scratch profile, on the secondary monitor, never focused: sign in once, quit, `force=offline`, start again | Case A of section 9: the library is there, the strip arrives after the grace, the deck is restored paused. `cmd=net` shows the transitions. |
| V15 | The same window: like three songs and reorder a playlist while forced offline, quit, start, `force=off` | The actions survive the restart as pending, replay in order, and the marks clear. |
| V16 | The same window: Play on a playlist with local files and catalogue rows while forced offline | Playback starts at the first playable row; Next lands on playable rows; the toast with the count. |
| V17 | Sign-in surface under `net value=offline account=signin` | The notice in its reserved slot; the button does not move. |
| V18 | **A lost response (7.6.1).** Use a real window on a scratch profile with the fixture action provider. Go offline. Create the playlist "Road trip" and add three songs to it. Add one song to an existing fixture playlist. Go online with `outbox do=drop-response kinds=ListCreate,ListAdd`: the fixture applies both and drops the answers. Kill the process before it settles, then start again. | After the start the rows are `Uncertain`, not `Pending`. Resolution makes one "Road trip" (the fixture's list count is 1) holding its three songs, mapped to the assigned uri. The existing playlist holds the extra song once. Nothing is sent twice: the fixture's apply log shows one apply per key. Repeat with the fixture set to `ambiguous`: the Sync group shows "Wavee couldn't confirm that Road trip was created." with Create it and Discard, and nothing is created until the click. |
| V19 | **Offline download end to end (14.3).** Use a real window on a scratch profile with the fixture offline provider. | See 14.3. |
| V20 | **New-episode downloads (14.4).** Use the fixture show. | See 14.4. |

---

## 12. Phased delivery

WaveeMusic work branches from the open release branch (the newest `release/*`, `release/0.4.4` when this was
written) and targets it. Each user-facing package adds a change file in `changes/unreleased/`. The one engine change
is a paired PR into `fluent-gpu` `main`. Pushing and opening PRs wait for the owner's word. Done for a package is a
clean Debug build and its runs from 11.2, looked at.

### 12.1 Phases

| Phase | Name | What the user gets | Needs |
|---|---|---|---|
| 0 | Honest offline | A real outage shows the offline UI. A cold start with no network shows the library. Offline mode exists. No text promises what does not happen. | Nothing |
| 1 | A cache to trust | The library is never evicted. Albums and artists open with their lists. Old copies say how old they are. Old covers stay while offline. | Phase 0 |
| 2 | Actions survive | Likes, follows and playlist edits made offline are kept, shown as pending, replayed and reconciled. | Phase 0; the transfer plan's WP-1 and WP-2 (`OfflineDb`) |
| 3 | Find and play what is here | Play, shuffle and the queue use only what can play. Search and Home work from this PC. | Phase 0 |
| 4 | With downloads | Downloaded collections are pinned, re-seeded, drawn with their covers and lyrics, and play through the provider's local open. | Phases 1 and 3; the offline download manager (section 14, packages M1 to M5), proven on the fixture offline provider. A real catalogue provider is a separate decision (14.1). |

Phase 0 is the smallest useful slice: four packages, no schema, no dependency.

### 12.2 Packages

A file appears in one package per phase. Two files are shared by nature: `assets/loc/en-US.json` and
`Shell/Shell.UI.cs`; each phase names the one package that owns them (the transfer plan does the same, its 14.2).

| WP | Phase | Files | Needs | Done when |
|---|---|---|---|---|
| O1 Connectivity | 0 | new `Platform/Connectivity.cs`, `Platform/Connectivity.Host.cs`, `Screens/Diagnostics.Inspect.Net.cs`; edits `Platform/Platform.Wire.cs` (the report call, the reversible gate), `App.cs` (install, the provider link), `Spotify/Spotify.Session.cs` (the `IProviderLink` adapter), `Screens/Diagnostics.Inspect.Protocol.cs` | | Builds; `state kind=net` moves the signals; `cmd=net` prints transitions |
| O2 Consumers and the strip | 0 | edits `Shell/Shell.cs` (`ShowsStrip`, `VoiceFor`), `Shell/Shell.UI.cs` (owner this phase), `Entities/Track.UI.Bound.cs`, `Shell/NavModel.Facts.cs`, `Home/Board/HomeProjection.cs`, `Entities/Dj.Page.cs`, `Shell/Lyrics.Host.cs`, `Platform/Tray.cs`, `Entities/Fetch.cs` (the unreachable seam reads `Connectivity`), `Theming/Contracts/OverlayProps.cs`, the strip, content-state, vacancy and title bar views of the three themes, `assets/loc/en-US.json` (owner this phase) | O1 | V2 to V6 |
| O3 Boot scope | 0 | edits `Platform/Platform.cs` (`session.lastScope`, `ResolveScope`), `Spotify/Spotify.cs` (remember at the welcome), `Entities/Store.cs` (the adopt-newest-scope query) | V1 | V14 |
| O4 Offline mode | 0 | edits `Platform/Platform.cs` (the key), `Screens/SettingsSpec.Account.cs`, `Platform/Actions.Rules.cs`, `Shell/Shell.Overlays.UI.cs` | O1 | V13 |
| O5 Disk pins | 1 | new `Entities/Store.Pins.cs`; edits `Entities/Store.cs` (the sweep's candidate query and flags), `Screens/Settings.cs` (the kept-offline figure) | | A sweep on a scratch profile leaves every library row; the Storage line shows the figure |
| O6 Album and artist lists | 1 | edits `Entities/Store.Lists.cs`, `Entities/Album.cs`, `Entities/Artist.cs`, `Entities/Artist.Page.cs`, `Entities/Track.Table.cs`, the artist and album section views of the three themes | | V7; an album opened once lists its songs after a restart with `force=offline` |
| O7 Revalidation and stamps | 1 | edits `Entities/Fetch.cs` (`FreshFor`, the stale mark), `Entities/Detail.UI.cs` (the status line), the detail header views, library count lines, `assets/loc/en-US.json` (owner this phase) | O1 | V8 |
| O8 Covers while offline | 1 | engine: `fluent-gpu/src/FluentGpu.Engine/Media/Images/DiskImageCache.cs` and `AppOptions` (paired PR); app: `Shell/Shell.Host.cs` | O1 | A cover older than the cache's age still draws under `force=offline` |
| O9 Outbox core | 2 | new `Entities/Outbox.cs`, `Entities/Outbox.Db.cs`, `Entities/Outbox.Host.cs`; edits `Screens/Diagnostics.Inspect.Net.cs` (the `outbox` verb, the fixture provider) | transfer WP-1, WP-2 | V10 against the fixture |
| O10 Library actions | 2 | edits `Spotify/Spotify.Library.cs`, `Spotify/Spotify.Library.Profile.cs`, `Spotify/Spotify.Podcasts.Saved.cs`, `Entities/Edges.cs`, `Entities/User.cs`; deletes the `Journal` functions in `Entities/Store.cs` | O9 | V15 for likes, saves, follows, pins |
| O11 Playlist actions | 2 | edits `Spotify/Spotify.Api.Playlist.cs`, `Spotify/Spotify.Playlist.Ops.cs`, `Spotify/Spotify.Library.Lists.cs`, `Entities/Playlist.cs`, `Entities/Playlist.Page.cs` | O9 | V15 for add, remove, reorder, rename, create |
| O12 Sync UI | 2 | edits `Theming/Contracts/NotificationsProps.cs`, `Platform/Notify.cs`, `Shell/Shell.UI.cs` (owner this phase), the notification views and row mark slots of the three themes, `assets/loc/en-US.json` (owner this phase) | O9 (staged door only) | V9 |
| O13 Playability | 3 | new `Playback/Playability.cs`; edits `Playback/Playback.Transitions.cs`, `Playback/Playback.Host.Context.cs`, `Playback/Playback.Refill.cs`, `Shell/Shell.Host.Deck.cs`, `Entities/Track.UI.cs`, `Entities/Playlist.Page.cs`, `Shell/QueueVerbs.cs`, `Shell/Shell.PlayerBar.cs`, the queue views | O1 | V16 |
| O14 Local search | 3 | new `Entities/Search.Local.cs`; edits `Entities/Search.cs`, `Entities/Search.Page.cs`, `Shell/OmnibarModel.cs`, `Entities/Store.cs` (the title queries) | O1 | V11 |
| O15 Local Home | 3 | new `Home/LocalFeed.cs`; edits `Home/Board/HomeProjection.cs`, `Home/HomeScreen.cs`, `assets/loc/en-US.json` (owner this phase) | O1 | V12 |
| O16 Downloads in the cache | 4 | new `Entities/Store.Reseed.cs`; edits `Entities/Store.Pins.cs` (the posted set), `Shell/Shell.Host.cs` (the pinned-art handler), `Shell/Lyrics.Host.cs` (the trim exemption), `Home/LocalFeed.cs`. The `LocalOnly` mode in `Playback/Playback.Audio.cs` and the verdict term in `Playback/Playability.cs` moved to M3 (section 14). | M2, M3 | A downloaded playlist lists and plays after `library.db` is deleted, with `force=offline` |

### 12.3 Order

```
 phase 0   O1 → (O2 · O3 · O4 in parallel)            build; V1 first, then V2-V6, V13, V14
 phase 1   O5 · O6 · O8 in parallel → O7              build; V7, V8
 phase 2   O9 → (O10 · O11 · O12 in parallel)         build; V9, V10, V15         (after transfer waves A and B)
 phase 3   O13 · O14 · O15 in parallel                build; V11, V12, V16
 phase 4   O16                                        after the first offline provider
```

Phases 1, 2 and 3 do not depend on each other and can be taken in any order after phase 0. No package adds a test
project, a test file or a harness.

---

## 13. Risks and open decisions

### 13.1 Risks

| # | Risk | Guard |
|---|---|---|
| R1 | F1, F2, F6 (artist) and F9 are read from code, not observed. | V1 and V2 run before the packages that depend on them. If F2 is wrong, O3 keeps only the "no scope switch at the welcome" gain. |
| R2 | `Connectivity` says offline on a working line (a provider client mis-classified, a firewall). | Down needs three silent failures over 8 s; one answer brings it back. `ServiceDown` still lets reads and playback try. Retry always works. `cmd=net` shows which fact decided. |
| R3 | A replay applies something the user no longer wants after a long time offline. | Destructive and sharing verbs are refused offline. Actions older than 30 days are listed with Discard. Coalescing removes anything undone. |
| R4 | Idempotency depends on the provider's adapter. | It is the interface's contract. The fixture provider answers `AlreadyApplied`, `Conflict`, `Forbidden`, `Gone` on demand (V10). |
| R5 | Two optimistic systems during phase 2. | A lane is on the outbox or on the old path, never both: O10 moves the library sets, O11 the playlists, and each deletes the old path it replaces. |
| R6 | The pinned tiers grow without a cap. | The size is shown in Settings › Storage and measured on a large profile before phase 1 ships (Q12). |
| R7 | An album's disc and number do not fit the list columns. | Confirmed before the first write (5.1). The fallback is to read them from the track rows. A DDL change is the last resort and would empty every cache once. |
| R8 | Classic was verified, and this plan changes Classic views. | Q3. The fallback is Classic receiving new words through its existing props only. |
| R9 | The strip's reveal moves the page. | It is animated, which the no-jump rule allows. Reserving the lane always would cost its height on every page for a state that is rare. |
| R10 | Without the engine change, covers older than 30 days vanish offline. | Palette tiles stay. O8 is small and paired. |
| R11 | The scope fallback shows titles in the previous language. | Only when the language was changed offline; corrected at the next connection. |
| R12 | The write-ahead insert adds a disk flush to every action. | Off the UI thread; one row per gesture (200 dragged songs are one action). |
| R13 | Local search loads the store thread. | One indexed statement per kind with a limit; debounced; a newer keystroke drops the older answer. |
| R14 | The outbox depends on `OfflineDb` from the transfer plan. | It needs only that plan's first two packages. If the engine slips, those two can ship alone. |
| R15 | Offline mode stops a provider's own renewals. | A download that needs renewal says "Go online to renew"; turning the mode off is one switch. |

### 13.2 Open owner decisions

| # | Decision | Recommendation |
|---|---|---|
| Q1 | Does audio that is only in the playback cache play offline? | **Resolved 2026-12-09:** only where the provider's local open allows it (`CachePlaysOffline`, default no). Otherwise the row dims with "Not downloaded" and its cache mark is hidden while offline. The visuals concept (section 1) and the boards now show both outcomes. |
| Q2 | Remove the accent "Reconnect" chip; the strip's Retry and a chip badge replace it. | Yes. It is existing Classic behaviour. |
| Q3 | May Classic's views change (strip states, reason words, status line, Sync group, badge)? | Yes, with the same props as the other themes. |
| Q4 | Can the strip be closed? | Not for an outage. Yes for Offline mode, which can last days; the chip badge keeps the state visible. |
| Q5 | The unused `intent` table: leave it until another change moves the fingerprint, or drop it now? | Leave it. Dropping it alone empties every user's cache once. |
| Q6 | Carry identical tables over when the fingerprint moves. | Yes. It protects the first offline start after an update. |
| Q7 | Signing out with pending actions: keep them for that account, or discard? | Keep, after one confirm. |
| Q8 | The connection is lost in the middle of a stream: advance to what can play, or park? | Advance, with "Go back". |
| Q9 | A context ends offline: stop, or continue with downloads? | Stop. Continuing is a later choice. |
| Q10 | Signed out and offline: offer "Open local files" on the sign-in surface? | Yes: local files need no account. It changes what the sign-in gate allows. |
| Q11 | What "Open sign-in page" opens on a portal network. | The system's network flyout. Shared with the transfer plan's open question 5. |
| Q12 | The pinned library tier: uncapped, or a setting? | Uncapped, shown in Storage. Revisit after measuring. |
| Q13 | Deleting a playlist offline: refused, or deferred after a confirm? | Refused. |
| Q14 | The freshness periods (album 7 days, artist 24 hours, episode list 1 hour). | As listed; they are one table. |
| Q15 | The offline Home's sections and their order. | Jump back in, Your downloads, On this PC, From your library. |
| Q16 | Where Offline mode lives, and whether it also stops crash reports and update checks. | Settings › Account and the profile menu. Yes: nothing is sent. |
| Q17 | Phase 0 rewrites existing strings that promise downloads or cached playback. | Yes. |
| Q18 | Show a stamp online when a revalidation failed? | Yes: the page is then old and the user cannot tell. |
| Q19 | Ship the "Download new episodes" policy (14.4) with M6, or keep the toggle hidden until then? | **Resolved 2026-12-09:** shipped. V19 and V20 passed headless and in a real window (V7 run, `scratch/dlviz/v7/result.md`: V20 steps 1 to 5 PASS, shots `v20-show.*` and `v20-downloads.*` in the three themes), so the developer-mode gate is lifted. The show's More-menu toggle, its header caption and Settings › Storage › "New episodes to keep per show" show for everyone while a bound offline provider offers downloads and downloads episodes (`Offline.Episodes.PolicyOffered`); with no provider none of them shows, like the rest of the download UI. |

---

## 14. The offline download manager (added 2026-12-09)

The transfer plan schedules and moves files. This plan makes the app honest offline. Neither of them owned the part
in between: the code that turns "download this playlist" into files on disk, and files on disk into playback with no
network. This section names that part, splits it into packages, and gives it one acceptance run.

### 14.1 What it owns, and what it does not

The offline manager is the owner design's `IOfflineDownloads` (wavee-offline-backend-design.html), composed once per
profile in `App.cs`. It owns four links in one chain:

1. **Intent.** A collection or an episode marked for download becomes durable rows in `bindings`, `collections`,
   `entries` and `assets`. These are the owner design's tables, added as migration 2 of `offline.db` (transfer plan
   D4).
2. **Transfer.** Refreshing a collection's membership plans the renditions that are missing, through the provider's
   `PlanTransferAsync`. The plans go to the transfer engine through `OfflineTransferSource : ITransferProvider`
   (transfer plan section 2.2).
3. **Completion.** The engine's guarded completion runs `OnCompleting`, which commits the asset as `Ready` in the
   same transaction. After that the inventory change signal fires.
4. **Local authorization and playback.** Opening a track always asks the provider: `InspectLocal` and `OpenLocal` give
   a typed verdict.
   - A ready verdict gets a read lease and a seekable local source; the deck plays it under `LocalOnly` (8.2).
   - Any other verdict becomes the row's reason word (8.1).
   - Wavee never decides on its own that a stored object may be opened.

What it does not own:
- **Moving bytes.** That is the transfer engine.
- **The metadata cache.** That is section 5.
- **Any real catalogue provider.** No package here adds one.
  - The whole chain is built and proven on the fixture offline provider (M4).
  - A provider for a real music service is its own decision, made after that service has approved Wavee for
    offline downloads. Until then the download controls stay behind developer mode.
  - The contracts here are the provider interface of the owner design, and nothing provider-specific enters these
    packages.

### 14.2 Packages

The files are under `src/apps/Wavee/`, and each file belongs to one package.

| WP | Files | Needs | Done when |
|---|---|---|---|
| M1 Manager core | new `Offline/Offline.cs` (the `IOfflineDownloads` and `IOfflineProvider` contracts, `ProviderBinding`, `AcquisitionRequest`, the verdict types), `Offline/Offline.Db.cs` (migration 2: `bindings`, `collections`, `entries`, `assets`, `leases`), `Offline/Offline.Host.cs` (composition, binding epochs, the inventory signal); edits `App.cs` (compose after settings and the account binding; shut down after the audio host releases its sources) | transfer WP-1, WP-2 | Builds. `offline do=snapshot` replies with `schema: 2` and an empty inventory. |
| M2 Intent to transfer | new `Offline/Offline.Intent.cs` (mark, unmark, refresh membership with guarded replace, plan missing renditions, the quality change with a fallback), `Offline/OfflineTransferSource.cs` (the adapter), `Offline/Offline.Complete.cs` (`OnCompleting`, retire on remove, the cleanup that waits for leases) | M1, transfer WP-6 | A fixture playlist marked for download reaches `Ready` for every entry. Unmarking it retires the assets, and the files are deleted once no lease holds them. |
| M3 Local open and playback | new `Offline/Offline.Leases.cs`; edits `Playback/Playback.Audio.cs` (the `LocalOnly` mode, moved here from O16: open through the manager, release the lease on close and on every error), `Playback/Playability.cs` (the verdict term, moved here from O16) | M1, O13 | Under `force=offline` a ready entry opens with no network request. A verdict other than ready dims the row with its reason word. |
| M4 Fixture offline provider | new `Offline/Offline.Fixture.cs` (developer mode only: a provider that plans renditions as generated audio files of fixed lengths, answers `InspectLocal` and `OpenLocal` with a verdict set per item, and can drop a transfer or a commit on demand), `Screens/Diagnostics.Inspect.Offline.cs` (the `offline` verb: `do=bind`, `do=mark`, `do=verdict item=… value=ready\|renew\|revoked\|missing`, `do=snapshot`) | M1 | `offline do=bind provider=fixture` then `do=mark uri=fixture:playlist:12` replies, and the snapshot lists 12 entries. |
| M5 UI on the inventory | edits the header Download control, the row mark slots, the sidebar marks and the downloads indicator in the three themes so they bind to the inventory signal (the states of the visuals concept); edits `Shell/Shell.UI.cs` (owner this phase) and `assets/loc/en-US.json` (owner this phase) | M2, transfer WP-8 | The concept's states render from a real fixture run in Classic, WinUI and Zune, with `lint min=error` clean. |
| M6 New-episode downloads | new `Offline/Offline.Episodes.cs` (the policy of 14.4); edits the show More menu views, `Screens/SettingsSpec.Storage.cs` (one row) | M2, M5 | Run V20. |

Order: M1, then M2 and M4 in parallel, then M3, then M5, then M6. Phase 4's O16 comes after M2 and M3.

### 14.3 Acceptance run V19: download, restart offline, seek, advance

This is a real-window run, on the secondary monitor, never focused. It uses a scratch profile, developer mode and
the fixture offline provider.

1. `offline do=bind provider=fixture`. Then mark `fixture:playlist:12`: 12 tracks of 45 s to 4 min, one of them
   40 MB, so the progress shows.
2. Wait for "Downloaded · 12 songs". On the way the header passes Waiting, then Downloading n %, then Downloaded,
   with no jump. The downloads indicator runs and then returns to idle.
3. Quit. Start again with `force=offline` (the `Wire` gate is armed, so nothing can be sent).
4. Open the playlist.
   - Expected: all 12 rows are at full strength and the header shows Downloaded.
   - Expected: `cmd=net` shows no send.
5. Play track 1.
   1. Seek to 50 %. Expected: playback resumes within 300 ms at the new position.
   2. Seek back to 10 s.
   3. Press Next. Expected: track 2 plays.
   4. Let track 2 end. Expected: it advances to track 3 on its own, and the queue shows tracks 4 to 12 playable.
6. `offline do=verdict item=5 value=renew`. Expected:
   - row 5 dims with "Go online to renew";
   - Next from track 4 skips to track 6;
   - no new toast at the skip: the toast is once per context, at Play (8.3 and 10.11). Press the header's Play again
     and "Playing 11 of 12 songs. The rest aren't on this PC." shows once.
7. Quit during track 6. Start again offline. Expected:
   - the deck is restored, paused, on track 6 at its position;
   - Play continues from there.
8. `force=off`. Expected: nothing downloads again, because every asset is still `Ready`.
9. Mark the playlist off. Expected:
   - the files go once the lease of the track that is playing is released;
   - the Downloads page and the indicator return to idle.

What must be seen:
- the screenshots at steps 2, 4, 6 and 9, looked at in the three themes;
- the `offline do=snapshot` reply after steps 2, 7 and 9;
- the deck's position at the seek points, read from `state`.

### 14.4 New-episode downloads: the policy

"Download new episodes" is a toggle per show, off by default. It is shown only for shows the user follows.

**Which episodes qualify.** An episode qualifies when all of these hold:
- it was published after the toggle was turned on. Turning it on also takes the newest episode the user has not
  played, so the user sees it work at once; nothing older is backfilled;
- it is not played and not marked played;
- it is not already downloaded;
- it is audio. A video episode qualifies only when "Download video" is on, a later setting that is off and hidden for
  now.

**When the check runs.** Only while Wavee runs; there is no background service. The check runs:
- when the show's episode list revalidates (1 hour, Q14);
- at app start;
- at a reconnect.

All followed shows with the toggle on are checked in one pass, at most once every 15 minutes.

**How many are kept.** The setting is "New episodes to keep per show": 1, 3, 5 or 10, default 3.
- It counts only the episodes this policy downloaded that are still unplayed.
- When a new episode qualifies over the cap, the oldest unplayed auto-downloaded episode of that show is removed
  first.
- An episode the user downloaded by hand never counts, and is never removed by the policy.

**After listening.**
- An auto-downloaded episode that is played to the end, or marked played, is removed 24 hours later.
- It is not removed while it is in the queue or playing.
- A by-hand download stays until the user removes it.

**Gates and priority.**
- Auto-downloads use the engine's Background class, below everything the user started.
- They obey the same gates: metered network, battery, the schedule window, Offline mode.
- When space runs short they block with "Not enough space". Nothing is deleted to make room.

**Unfollowing a show.** The toggle turns off. The flyout offers "Remove its {n} downloaded episodes" and "Keep them".
Episodes that are kept become by-hand downloads.

**Where it shows.**
- The show More menu holds the toggle.
- When the toggle is on, the show header caption reads "Downloads new episodes · keeps 3".
- Episode rows show the normal marks.
- The Downloads page has the group "New episodes · {show}".
- Settings › Storage has the keep setting.

**Run V20.** Use the fixture show with five episodes.
1. Turn the toggle on. Expected: the newest unplayed episode downloads.
2. Publish two fixture episodes. Expected: both download.
3. Publish a third, with the cap at 3. Expected: the oldest auto-downloaded episode is removed.
4. Mark one episode played and advance the clock 24 hours (`offline do=clock +24h`). Expected: that episode is removed.
5. Download one by hand and play it. Expected: it stays.

**Owner decision Q19 (resolved 2026-12-09).** Ship M6 with this policy, or keep the toggle hidden until M1 to M5 are
live? It stayed in developer mode until V19 and V20 passed; both passed headless and in a real window on 2026-12-09
(V20 steps 1 to 5 PASS, `scratch/dlviz/v7/result.md`), and the gate is lifted. The toggle, the caption and the keep
setting now show for everyone, and only while a bound offline provider offers downloads and downloads episodes
(`Offline.Episodes.PolicyOffered`): with no provider nothing of the policy shows. Checked in Zune, WinUI and Classic
with the fixture provider bound and developer mode off (the setting and the toggle show) and with no provider (both
absent; the settings row follows a bind and an unbind live), `lint min=error` clean.
