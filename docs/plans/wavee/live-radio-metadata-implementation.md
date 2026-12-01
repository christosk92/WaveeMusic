# Worldwide live radio in Wavee

## First release

Build **Browse → Live Radio** around a worldwide station directory and **Add station by URL**. Both routes use the same Radio module. Any reachable stream in a supported format can play, including stations absent from the directory. Station pages, saved stations, the player bar, and recent tune-ins work with the same station record. Show the song when the station supplies a cue. A confirmed Spotify match gives that song the same save, playlist, and album actions as other songs in Wavee.

Use Radio Browser for worldwide discovery. I verified filtered searches for the Netherlands, United States, Japan, Brazil, and South Africa. All returned stream URLs and stable directory IDs. Logo availability varied. Treat the directory as discovery and station identity data. Wavee opens the broadcaster stream directly. [Radio Browser API](https://docs.radio-browser.info/)

## What the listener sees

```text
Browse → Live Radio
  [Search stations]  [Country]  [Language]  [Genre]  [Add station by URL]
  [Station tile] Name · Country                        [Tune in]  [Save]

Browse → Live Radio → Stations
  Saved stations and recent tune-ins

Station page
  Station hero
    [station tile]  Sky Radio  [Live]
                    Pop · Netherlands
                    [Tune in / Pause]  [Station website]
  On air
    [song cover]    Wonderful Dream
                    Melanie Thornton   [Like]  [More]
  Recently played
    [cover]         Title · Artist               23:34   [More]
  Stream details
    Bitrate, format, server

Player bar
  [song cover] Wonderful Dream  [Like]     [Pause]      [Live]
               Melanie Thornton · Sky Radio
```

On a narrow bar, put the artist and station on the existing subtitle line and use its overflow rule. Keep the Live indicator in the transport. Use the station tile when a song cover is unavailable. Use the radio glyph when a custom stream has no station artwork. Keep the station hero stable as songs change. Localize the added labels. Reuse Wavee's shared layout and controls across Classic, WinUI, and Zune.

## 1. Discovery and station identity

- Put directory reads and stream resolution in `src/apps/modules/Wavee.Module.Radio/`. Keep station navigation, saved stations and UI in the app. Add paged search with a station name and optional country, language, and genre. Debounce input, cancel stale searches and load logos only for realized rows. The client fetches one page at a time and probes streams only on preview or tune-in.
- Add typed `radio/search` and `radio/station` requests over the current module transport, gated by an additive directory capability. Return normalized station records so the app has a single search and save flow across providers. A module version without directory support can still resolve pasted streams.
- Give each saved station a stable Wavee ID. Directory entries carry a provider and `stationuuid`, and pasted URLs can be saved with a locally generated ID and an optional name. Store the last usable stream URL, current source candidates, and user edits. A directory refresh can replace a dead URL without replacing the saved station. Keep custom entries usable if the directory is offline or later removes a listing. Compare URLs conservatively when offering to merge a custom and a directory entry. Treat regional feeds and sister stations as distinct unless their identity is known.
- Preserve existing `station:<url>` links and the Profile → Play → Radio station… entry. Resolve them through the same station flow. Persist the original station or playlist URL and follow its redirects on tune-in. Keep the final CDN host out of the favorite key. Resolve HTTP(S), PLS and station M3U with the existing module, add ordered fallback across viable entries, and route HLS manifests to the live audio path in the coverage milestone. A direct station homepage can be matched against the directory. When that fails, ask for a stream URL.
- Fill `ResolvedPlayable.ArtworkUrl` and `PageHero.ImageUrl` from the station record. Prefer user edits, then verified broadcaster metadata, then directory data. Use the ICY name, website and genre for pasted stations when available. Resolve the artwork independently of tune-in. An absent or broken logo uses the station glyph. RadioDNS station logos and programme data can improve entries that carry a valid service identifier. [RadioDNS metadata standard](https://radiodns.org/introduction/features/metadata/)
- Start with the existing MP3 and AAC paths, including Icecast and SHOUTcast. Audio-only HLS is a known gap in `Modules.Host.cs`. Add a playback path for the public audio-only variants and timed cues before claiming HLS radio support. Cover ADTS, transport-stream and fragmented MP4 inputs with the appropriate engine readers. Confirm live Ogg Vorbis, Opus and FLAC separately before advertising those formats. For a station that cannot play locally, state whether the source is unavailable or the format unsupported and offer the station website when available.

```csharp
internal sealed record DirectoryStationKey(string Provider, string StationId);

internal sealed record RadioStation(
    Guid Id, DirectoryStationKey? DirectoryKey, string Name,
    Uri[] StreamSources, Uri? Homepage, Uri? Artwork,
    string? CountryCode, string? Language);

public sealed record RadioCue(
    long BroadcastAtUnixMs,
    string Title,
    string? Artist,
    string? ArtworkUrl,
    string? SpotifyTrackUri,
    string? Isrc);
```

## 2. Identify the song the listener is hearing

- Feed the existing ICY callback in `Platform/Modules.Host.cs` into one station-scoped now-playing projection. Add timed ID3 for HLS when that transport lands. Parse UTF-8 first and allow the stream's compatible fallback encoding. Preserve separators inside a title. Publish station identity and available song text immediately. For supported streams, publish an ad, talk, or empty cue as station-only when the broadcast supplies that information. Repeated cue blocks leave the projection unchanged. [Triton cue formats](https://help.tritondigital.com/docs/cue-points-1)
- Keep recent confirmed cues from the current listening session for every station. When an enrichment provider supplies broadcaster history, merge it into the same row model and label it with the broadcast times. Carry provider cues to the host through the existing `module/page` request for `radio-history:<station-id>`. Add an optional `RadioHistory` payload to `ModulePageDoc` and include it in the document budget. This request runs separately from the station hero and audio header probe.
- Check the current ICY text against recent broadcaster cues by station, artist and title around the listening position. Use the existing NativeAOT-safe text folding from `Playback/LocalMatch`. Respect live, remix, and cover qualifiers. Title-only cues need a unique recent candidate. A webpage whose next song is already visible can supply recent history, while its matching cue waits for the stream. Measure the lead between `LiveHttpStream.TitleChanged` and playout with the live buffer. If the cue arrives ahead of the audio, carry its audio offset through the live reader and publish against the playback clock. When a transport lacks that timing, use the latest ICY cue from the current connection and leave lyrics unpositioned. Clear the earlier song's artwork as the next cue takes over.
- Resolve a validated broadcaster Spotify track URL first through Wavee's current track metadata fetch. If absent or invalid, use the ISRC where searchable or compare it against catalog candidates. Fall back to the existing track search with artist and title. Require a clear recording match before assigning a URI. Offer **Find on Spotify** for ambiguous text with enough detail to search. Use broadcaster artwork when supplied and the confirmed Spotify cover as a fallback. Cache positive matches by recording ID or source song identity, with a shorter lifetime for misses. [Spotify track search](https://developer.spotify.com/documentation/web-api/reference/search)
- Tag work with the deck load epoch, cue sequence, and account scope. Post updates to the UI thread after confirming that the key still matches. Cancel outstanding lookups when the user changes station or exits radio. A sign-out invalidates Spotify lookups and actions, while public station metadata remains available. Signed-out playback can use the broadcaster's art and song details.

```csharp
internal readonly record struct RadioCueKey(
    string StreamUri, uint LoadEpoch, uint Sequence, uint AccountEpoch);

internal sealed record RadioDisplay(
    RadioCueKey Key, string StationName, string? StationArt,
    string? Song, string? Artist, string? SongArt, EntityId MatchedTrack);

// Invoke on the UI thread after a broadcaster or Spotify request finishes.
void PublishLookup(RadioDisplay display)
{
    if (display.Key != currentCue.Peek()) return;
    radioDisplay.Value = display;
}
```

## 3. Connect the station page and player actions

- Extend the module page host in `Platform/Modules.Page.cs` and the shared view in `Themes/Common/CommonModulePage.cs` with a station presentation. Reuse the track row's context actions for **On air** and **Recently played** where the row has a confirmed Spotify ID. Tuning is the station hero's primary action. Opening an album or artist leaves the audio playing. Keep time and order from the broadcast. Use the existing section scroll and cover-loading controls.
- Read the same projection in `Shell.PlayerBar.Host.cs`. Use the station URI for play, pause, progress, Now Playing session identity, and reopening the station. Capture the matched Spotify URI for Like, Add to playlist, and track navigation. An open row menu keeps the identity it was opened for. **Play track** is the explicit switch from radio to Spotify audio. Lyrics can use the matched identity if a surface already supports an unpositioned view. The catalog duration never becomes the broadcast's duration or scrub range.
- Preserve live transport behavior across reconnect and station swaps. Show **Live** for endless streams and keep the existing **Go live** affordance where a real rewind window exists. Avoid sending Spotify track playback reports for songs heard on radio. The station remains the item in Recents and the system playback session.

## 4. Extend metadata coverage

- Prioritize metadata sources that cover many stations through the same protocol or publisher. A source contributes station artwork or a bounded cue list to the existing model, so it adds detail without adding a route, a player, or a required network service. Fetch richer cue data for the current station or a page the listener opened. Use source-generated JSON, cap the response and cue count, coalesce requests, and back off on failures.
- Add Talpa as one optional publisher adapter, with Sky Radio and 538 as its initial examples. Their public playlist data carries a station tile, song, artist, artwork, broadcast time, Spotify link and ISRC. Sky's “Wonderful Dream” entry supplied `DEE860100979` and the Spotify radio-version ID. The pages are a usable experimental source. A documented live metadata API remains unverified, so the adapter must degrade to ICY and directory data if the page format changes. [Sky Radio playlist](https://www.skyradio.nl/playlist/sky-radio) · [Radio 538 playlist](https://www.538.nl/playlist/radio-538) · [Wonderful Dream on Spotify](https://open.spotify.com/track/3Yww1k7Up2ja2ytfmXjJp8)
- For stations with neither reliable cues nor a provider feed, keep the station name and artwork visible. Evaluate **Identify song** as a user-invoked fallback. Compare a short-sample recognition service on real broadcasts, including voices over music, before selecting a provider. Run it on a bounded sample of the audio already playing, and apply the result through the same cue and recording checks. A successful recognition can supply a song even when the station publishes no metadata. [Example short-sample identification API](https://docs.acrcloud.com/reference/identification-api/identification-api)

## Radio Browser HTTP requests

- Create one long-lived directory `HttpClient` during `RadioModule.InitializeAsync`. Configure a descriptive `User-Agent: Wavee/<app-version>` from `ModuleContext.HostVersion`, for example `Wavee/0.4.1`. Validate the version as an HTTP product token. Use `Wavee-Radio/<module-version>` as the fallback for a standalone module or an older host. Send the header on search, station lookup, mirror HTTP fallback, and click reporting, including retries. Use the existing stream client for broadcaster playback so its compatibility headers stay scoped to the audio path. [Radio Browser request requirements](https://docs.radio-browser.info/)
- Discover mirror hostnames using Radio Browser's documented DNS lookup for `all.api.radio-browser.info` with reverse DNS. Use HTTPS with hostname validation and retain the last successful mirror list for DNS outages. Keep the directory client scoped to the provider's mirror hostnames. Use the documented `/json/servers` fallback only where DNS-based discovery is unavailable. Send `Accept: application/json` for directory reads. [Radio Browser discovery instructions](https://api.radio-browser.info/)
- Report an intentional directory tune-in with the documented `/json/url/{stationuuid}` request once per user action. Start audio with the station's available URL independently. A failed report can be dropped because replaying it would distort click counts. [Radio Browser integration instructions](https://api.radio-browser.info/)

```csharp
// Set once before the directory client is used by module requests.
directoryHttp.DefaultRequestHeaders.UserAgent.Add(
    new ProductInfoHeaderValue(productName, versionToken));
directoryHttp.DefaultRequestHeaders.Accept.Add(
    new MediaTypeWithQualityHeaderValue("application/json"));
```

## Downtime and recovery

### Directory search and lookup

- Persist bounded last-good search pages by normalized query, filters, order and page, alongside a small station record cache. Use the module's `DataDir` and published cache budget. Write snapshots atomically with a schema version. Show a fresh cached page immediately. Show stale results with **Showing cached stations** and refresh in the background when a mirror is available. Keep visible results during failed refreshes. When there is no cached page, show **Station directory unavailable** with **Retry** and **Add station by URL**. Successful empty results get the usual no-results state. Saved stations and their last usable stream URLs live in the app's local library and survive directory cache eviction.
- Begin with a five-second total network deadline per directory read, including discovery, with at most two attempts and a two-second cap per HTTP attempt. Fail over on a connection or DNS failure, timeout, invalid response, or retryable server error. Cool down the failing mirror with jitter and prefer a healthy mirror for the next request. Coalesce identical requests while active. Cancel abandoned searches and apply replies only to their originating query. Expose a retry when the provider can be retried. Reuse the same cached page for a retry of the same query.
- Honor `Retry-After` in either seconds or HTTP-date format on rate limiting across all Radio Browser mirrors. Keep the deadline in module storage so restarting the app respects it. A `429` without a valid header uses capped exponential backoff with jitter. Honor a server's `503 Retry-After` for that mirror. Permanent client errors finish the request and retain the last-good cache. Allow one concurrent recovery probe after a provider cooldown on the next Browse visit or search. Clear elapsed cooldowns and stale status on success. A full directory failure leaves existing audio and local library operations usable.

### Audio and enrichment

- Tune from a saved station's known source URLs and the original redirect or playlist link. A directory lookup can refresh a dead listing once per tune attempt when available. Skip candidates that failed in the same attempt, and stay on alternate URLs for the same station. Extend the existing bounded `LiveHttpStream.Recover` path to try a fresh resolution of the original link if a CDN target dies. Let buffered audio drain while reconnecting. End with a station-scoped **Stream unavailable** action when the recovery budget expires. Changing stations cancels the old attempt and clears its recovery state.
- Bound publisher, logo, and Spotify requests independently. Keep the station identity, raw ICY text and eligible last-good artwork or history when a metadata source fails. Drop old song artwork at a new cue. Reset provider cooldown on success and retry in response to a new cue or page visit after cooldown. The UI can keep the live transport and save-station action available through these failures.

## Logging and diagnostics

Use the existing host log sink and the module's `Host.Log` channel. Log structured event fields with stable names. Pass the app's operation ID through directory RPC and attach a tune ID to the station's resolve, open, and reconnect events. Add station ID and cue sequence where available. Use a single state-transition entry when a dependency becomes unavailable and when it recovers. Normal successes get one summary. Individual request attempts are debug detail. Use a warning when a user-facing operation exhausts its retries or a provider enters cooldown. Per-packet and per-frame work stays out of logs.

| Event | Fields and outcomes |
|---|---|
| `radio.directory.search` / `radio.directory.lookup` | Operation ID, elapsed ms, attempt count, mirror, HTTP status, result count, fresh or stale cache and cache age, outcome, retry-at time. Include distinct outcomes for no results, cancellation, timeout, invalid payload, rate limit, and exhaustion. |
| `radio.directory.mirror` | Discovery source, eligible mirror count, selected host, exclusion reason, and cooldown expiry. |
| `radio.stream.open` / `radio.stream.reconnect` | Tune ID, station ID, source index, redirect count, status or typed fault, codec, time to first audio, retry count, and recovered or exhausted. |
| `radio.metadata.cue` / `radio.metadata.match` | Tune ID, cue sequence, source, age, outcome and latency. Record whether a match came from a publisher link, ISRC, or text, and when an ambiguous, stale, or missing result was discarded. |

Sanitize at the log call sites, including the existing resolver and `live.drop` exceptions. Use public provider mirror names, directory UUIDs, or local opaque IDs. Omit raw search text, stream URLs, query strings, credentials, response bodies, and personal station names. Log stable error codes and safe exception types. Route the records through Wavee's existing log rotation and crash scrubbing. Report the last directory success, mirror availability, newest cached result age, and retry deadline through `module/diagnostics`. The app's diagnostics view combines that snapshot with the current transport and cue status from the host, using cached state for all fields.

## Delivery order

1. Ship worldwide search, arbitrary stream URLs, station pages and saved stations on the existing MP3/AAC transport. Include the provider headers, cache, failover, recovery and diagnostics in this milestone. Verify that a station added by URL stays tunable when the directory is offline.
2. Connect generic ICY song cues to the player bar and Spotify track actions. Add audio-only HLS and timed metadata, then verify the next set of live codecs against real stations.
3. Add provider enrichment for stations with richer feeds. Compare alternate directory and song recognition providers only as needed for measured coverage gaps.

## Acceptance

| Check | Expected outcome |
|---|---|
| Search stations in at least five countries across several continents | Paged results load with country and language filters. A mirror outage leaves cached results and saved stations accessible. |
| Capture directory requests against a local fixture | Search, lookup, mirror fallback, retry and click requests all carry the versioned Wavee User-Agent. Audio starts while the click report is pending. |
| Simulate a DNS outage, a dead mirror and malformed directory data | Warm search retains its cached page. A cold search shows a recoverable error. A working alternate mirror recovers within the request budget. |
| Simulate a `429` with `Retry-After`, then restart the module | The directory stays quiet until the deadline, including across alternate mirrors and restarts. Saved streams and pasted URLs still tune. |
| Drop a live CDN endpoint during playback | Wavee retries the original source or an alternate feed for the same station, and reports a clear terminal failure if all candidates fail. |
| Trace a failover and a stale cue | One operation or tune ID follows the attempts to their outcome. Diagnostics gives the cache age and retry deadline. The log contains no private request values. |
| Add a stream absent from the directory, then relaunch | The user-selected name and saved station ID persist. The stream can play without a directory request. |
| Save a directory station whose stream URL changes | A refreshed URL can play under the same saved station ID. A regional variant remains separate. |
| Validate MP3 and AAC, an untagged stream, nested PLS/M3U, and audio-only HLS | Each supported format opens through the shared player. An untagged station shows its station identity. HLS receives the same live controls and presents timed cues when the source provides them. |
| Tune Sky Radio and 538 from their published links | Audio starts through the existing module, and the station name, tile and Live state appear. |
| Replay the `Wonderful Dream` metadata | Melanie Thornton, the cover, and the radio-version Spotify URI appear together. The same saved state is shown in Wavee's library. |
| Next song, repeated title, advert, and delayed publisher data | Metadata changes once per audible cue, a missing match has station artwork, and delayed responses never attach to a later cue. |
| Switch stations during a lookup, then return to the same station | The earlier load cannot update the new playback session. |
| Like, Add to playlist, open album, then Play track | The first three address the matched song while the broadcast continues. Play track changes the source. |
| No sign-in, unknown station, malformed metadata, temporarily unavailable publisher | Audio and station controls remain usable. Clear or missing fields use the station fallback. |
| Compact and wide Classic, WinUI and Zune, with a dock open | Cover, Live indicator, and actions fit. The clock stays in its live mode and the station hero stays still across song changes. |

Run the app inspector with captured metadata for the delayed, ambiguous, stale, and missing-data cases. Inspect rendered screenshots at compact and wide widths. Verify on Windows ARM64 using a completed NativeAOT publish with its modules present before launching. Tune stations across the geographic and format matrix, including a station with no directory entry and a station with no song cues. Confirm an authenticated save or playlist action against a matched track.
