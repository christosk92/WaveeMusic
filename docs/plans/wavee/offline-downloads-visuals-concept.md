# Wavee downloads: visual concept (all themes, all places)

Visual only. The same state model applies to every theme; each theme draws it in its own vocabulary. Source: today's
renders from release/0.4.4 (C:/WAVEE/scratch/dlviz/png/*.png), the scout notes
(local, not in the repo) and the transfer
engine plan (C:/WAVEE/fgpu/artifacts/wavee-transfer-engine-implementation.md, section 12: page, chips, banners, settings).

## 1. States

Collection (playlist, album, Liked Songs, podcast show) and single item (track row, podcast episode):

| State | Meaning | Words (WinUI/Classic) | Zune words |
|---|---|---|---|
| Off | not downloaded | Download | download |
| Waiting | queued, nothing fetched yet | Waiting | waiting |
| Downloading | fetching, n % (collection: "12 of 50") | Downloading 34% | downloading 34% |
| Downloaded | all items stored, plays offline | Downloaded | downloaded |
| Paused | blocked by a gate, carries a reason (Metered network, On battery, Paused, Starts at 01:00, No connection, Not enough space) | Paused · Metered network | paused · metered network |
| Needs attention | failed after retries (Checksum failed, Folder not reachable, ...) | Retry download | retry download |
| Partly downloaded | Downloaded collection that gained new items (sync) | Downloading 2 new | 2 new · downloading |
| Unavailable | an item that can't be downloaded (gone, region) | Unavailable | unavailable |
| Cached | EXISTING today: complete in the playback cache, may be evicted (OnThisPc) | (unchanged mark) | (unchanged mark) |

Rule: Cached and Downloaded must look different. Cached keeps today's secondary-ink ring mark; Downloaded is the
accent-filled mark.

Offline playback (Q1, resolved 2026-12-09, same rule as wavee-offline-app-behaviour.md section 8.1): Wavee never
decides that a stored object may be opened; it asks the provider's local open and shows the answer.
- Downloaded with a ready verdict plays.
- Cached plays offline ONLY when the provider says its cache may be opened offline (`CachePlaysOffline`, default no).
  - Outcome A, the provider allows it: the row stays full strength with the ring mark.
  - Outcome B, the default: the row dims to 0.45 with "Not downloaded", and the ring mark is hidden while offline,
    so nothing suggests that it plays.
- The boards draw both outcomes, labelled.

## 2. Marks (14 DIP slot, the existing OnThisPc slot: ring 2 DIP, glyph 8 DIP)

- Off: no mark. Cached: today's ring mark, secondary ink (unchanged).
- Waiting: ring in tertiary ink, dotted or with a small clock glyph; no fill.
- Downloading: the ring itself is the progress: track in 12-18 % ink, arc in accent, clockwise from 12 o'clock; tiny
  down-arrow glyph inside in secondary ink. Indeterminate (starting) = a short accent arc.
- Downloaded: filled accent disc, down-arrow (Icons.Download U+E896; Zune keeps its U+E74B arrow) in on-accent ink.
- Paused: ring secondary ink with two pause bars.
- Needs attention: ring and "!" in the critical colour (WinUI dark #FF99A4 / light #C42B1C; Classic same; Zune its
  critical red); duration lane says "Failed" in critical ink.
- Unavailable: no mark; the duration lane says "Unavailable" (today's text) and the row dims to 0.45.

## 3. No jumps, state at rest, one home per verb (owner rules)

- Every control reserves the width of its longest state ("Downloading 100%") so a state change never moves its
  neighbours. Marks sit in the existing fixed 14 DIP slot; a row that gets a mark never re-wraps.
- State is visible without hover: the header control's label and the row marks show it at rest.
- ONE home for the verb per screen: the header Download control. The More menu does not repeat it; it appears in the
  More menu ONLY at Compact, where the header has no room for it (then the header shows the state mark only). The track
  context menu never offers download (downloads are per collection); it shows a passive status line in its header
  strip ("Downloaded · 9.4 MB", "Waiting", "Not downloaded"). Podcast episodes are the exception: each episode row has its
  own download button (episodes are the unit), and the show header has none of its own beyond "Download new episodes"
  as a toggle in its More menu (the episode button is the home for single episodes).
- Removing a download: clicking "Downloaded" opens a small confirm flyout under the control ("Remove download? 50 songs ·
  412 MB will be deleted from this PC." [Remove] [Cancel]). Pause/resume for one collection lives on the Downloads page
  (its group header), not on detail pages.

## 4. Places (draw every one, every state that applies)

1. Detail header, playlist / album / Liked Songs: the Download control between Shuffle and Share (WinUI, Classic) or as
   a ring disc in the Zune action rings (between share and more). Show all states as a strip. Below the meta line, a
   quiet progress line for Downloading ("21 of 50 · 1.2 GB") with a thin bar on the detail column width; at rest when
   Downloaded: "Downloaded · 50 songs · 412 MB" in secondary ink (that replaces nothing; it is a new caption line with
   reserved height).
2. Track rows (table): the mark in the subline slot, all states, in a column of example rows. Plus the offline view of
   the same table: Downloaded rows full strength, others dimmed with the reason words of the offline plan (10.5).
   Draw Cached rows in both Q1 outcomes, labelled (section 1). Show the compact row (one-line meta) too.
3. Track command bar: a "Downloaded" filter in the existing Filter menu (show the opened filter menu with the item and
   a count "Downloaded · 21").
4. Menus: playlist More menu at Compact with "Download" / "Remove download"; the track context menu header strip with
   the passive status line.
5. Podcast show and episode: episode rows get a download button (32 DIP, ring style) left of the "…" button, all
   states, plus the episode page action row. "Download new episodes" toggle in the show More menu; its policy is
   wavee-offline-app-behaviour.md section 14.4. When it is on, the show header carries the caption
   "Downloads new episodes · keeps 3". An episode it downloaded shows the same Downloaded mark, and the Downloads page
   groups those episodes as "New episodes · {show}". Settings › Storage gets one row: "New episodes to keep per show"
   (1, 3, 5, 10).
6. Sidebar / library: Classic and WinUI library rows get a trailing 12 DIP mark (Downloaded accent disc, Downloading
   progress ring, Paused, Needs attention). Liked Songs row too. Zune: pinned cover tiles in the band get a 12 DIP
   corner badge (bottom-right, square in Zune's 0-radius language); library list rows get the subline mark.
7. Library grid / list pages (albums, playlists): a "Downloaded" filter chip and the trailing mark on rows.
8. Downloads page (route downloads, glyph Icons.Download): from the engine plan section 12.1: head with counts and
   Pause all, figure tiles (Speed, Downloaded, Time left, Free on C:), overall bar, at most one banner, selector
   All / Problems / Recent issues, groups (one per collection) with rows, reason chips (plan 12.2), fixed-width status
   box. Use music collections for the groups here (a playlist, an album, a podcast) plus an "AI lyrics" group, since the
   page is generic. Compact variant too.
9. Banners: the plan's single banner (12.3) on the Downloads page: Not enough space (error), Metered (info, "Download
   anyway"), Offline (warning), Paused (info, Resume). Show three of them.
10. Settings: Storage tab gets a "Downloads" group: location (path + Change folder), usage (big number + stacked bar
    segment for downloads next to the existing on-this-PC rows), limit, toggles (Download over metered connections,
    Download on battery), schedule window (Any time / Only between ...), speed limit, "Remove all downloads" (critical
    text button with confirm). Playback tab: "Download quality" choice next to audio quality.
11. Offline: the shell offline strip/lane plus a playlist header that says "Available offline" under the title and a
    Liked Songs table in offline mode (Downloaded full, others dimmed); and the offline vacancy for a page with nothing
    downloaded ("Nothing downloaded here" + Go to Downloads).
12. Now-playing bar: a 12 DIP Downloaded mark beside the track title when the playing track is downloaded (no
    other states there).

## 4b. Global activity indicator (always visible, every page)

The user can always see what downloads are doing, from any page, without opening the Downloads page. One indicator per
window, at a fixed slot that every route shows, plus a flyout on click.

- Slot per theme:
  - WinUI: the sidebar footer, a nav-row "Downloads" item pinned above Settings. Its glyph is a 16 DIP ring that IS the
    overall progress, and its subline reads "3 of 41 · 12.4 MB/s". With the sidebar collapsed or at Compact, it is an
    icon button in the titlebar's right group (ring glyph with a count badge).
  - Classic: the titlebar's right group, left of the profile: a 32x32 square icon button. The download glyph sits in
    a progress ring with a small count badge. The sidebar has no second copy.
  - Zune: the pivot band's right end, before the profile word: a lowercase word line "downloading 3 · 34%" over a
    2 DIP accent line track (square ends) the width of the words. At Compact, a 32 DIP outline ring disc whose ring is
    the progress.
- States of the indicator:
  - Idle (nothing queued): the slot shows the plain Downloads entry (WinUI nav row, Classic glyph without a ring, Zune
    hides the word line). Its width is reserved so nothing moves.
  - Active: progress ring or line, count, speed.
  - Paused or blocked: pause bars, reason as the subline ("Paused · Metered network").
  - Needs attention: critical dot plus "2 need attention".
  - Just finished: "Downloaded · 50 songs" for 4 s, then back to Idle.
  - Offline with a queue: "Waiting for connection · 41".
- Flyout (click), 360 wide:
  - Head: an overall line ("Downloading 3 of 41 · 1.2 of 3.4 GB") with an overall bar.
  - Figures: Speed, Time left, Free on C:.
  - The 3 active items with name, bar and %. Then "+38 waiting".
  - At most one banner line (the single most important blocker).
  - Foot: "Pause all" / "Resume all" and "Open Downloads".
  - Zune draws it as a flat 0-radius panel with lowercase words.
- The now-playing bar mark stays (it is per track, not global).

## 5. Theme vocabulary (from the scout)

- WinUI: Windows accent (dark #60CDFF fills, light #005FB8), surfaces dark #202020 sidebar/bar, #272727 content,
  light #F3F3F3/#F9F9F9; Segoe UI Variable; body 14/20, caption 12/16, title large 40/52/600; radii control 4, card 8;
  header: accent Play split, neutral text button (Shuffle), icon-only Share and More; Saved chip. Fluent icons.
- Classic: Windows accent too (#60CDFF dark), surfaces #2D2D2D titlebar, #202020 sidebar/bar, #272727 content, #2C2C2C
  hero rail; left hero rail with title 52/600-ish, Play split, row of 32x32 square icon buttons (shuffle, share, more);
  heart column in rows; sidebar rows with 32/40 covers, "50 songs" subline, trailing pin glyph; radii control 4, card 8.
  Classic draws NO on-PC mark today: it gets the marks in a new 14 DIP slot after the heart column... use the subline
  lead like WinUI for consistency. Podcast pages take the cover's palette tone (amber in the fixture).
- Zune: dark ground #161616, panel #1B1B1B, raised #242424; ink #FFFFFF / #A8A8A8 / #848484; light ground #F5F5F5;
  accent pink #FF3CA6 (light fill #D51878, ink #BD156B); 0 radius everywhere except round discs; lowercase words;
  panorama titles 64-120 light weight; pivot band words 28/36; round 32-36 DIP discs: filled accent disc (primary),
  2 DIP outline rings (secondary); word buttons with no plates; 2 DIP line tracks for progress, no rounded ends; no
  sidebar (pinned covers in the band).
