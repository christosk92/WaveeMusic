# Make your own radio station: technical plan

- **Date:** 31 December 2026
- **Status:** plan, for the owner to decide on (§18.1). Nothing is in a branch yet. The code it describes exists as a draft in a separate copy, compiles, and ran offline.
- **Inputs:** the concept (18 screens and two research pages), the code of both repos, open pull requests #371, #387 and #388, the terms of the services it uses, and what running the draft taught.
- **Next to this file:** `radio-station-code.md` (what every new file offers, every change in an existing one); in `radio-station\` the draft itself as two patches (`draft-app.patch`, `draft-engine.patch`) and four pictures of the running page.

**Baseline.** WaveeMusic `origin/release/0.4.5` = `5c9e97a4c`, fluent-gpu = `b7526606` (the commit `engine.lock` names). Every path and line number is from there, paths are under `src/apps/Wavee/` unless
they say otherwise. Anything marked **(inferred)** was concluded, not read or run. "Draft" = code that compiles today with warnings as errors and all style rules on.

## 0. The plan on one page

**What it is.** You say what you feel like hearing and press *Go on air*. Wavee keeps choosing songs that fit. Between them the station sings its own name, now and then a host says something short, and on the
hour there is news, weather and traffic. Every part can be switched off, and it all runs on your own PC.

```
your station (a file) ─► picks 12 songs at a time ─► the queue ─► song ──┬── song ──┬── [ news, 18:00 ] ── song
                                                                         │          │
                              a clip over the join, made before it's needed: jingle, or the host's one line
```

**The eight choices that carry the rest**

| | Choice | Because |
|---|---|---|
| 1 | A station is a context like an album or a playlist, but its songs come from this PC | the playback core needs no change at all (§7) |
| 2 | A jingle and the host's line lie *over* the join as a third voice; only the news is an item in the queue | the player prepares one song ahead and can't fit in an item of four seconds (§8.1) |
| 3 | Everything that's said is made minutes ahead and is one finished sound. Not ready means left out | the music never waits (§6) |
| 4 | The jingle is sung by Wavee itself: your voice of choice says the name, code turns it into four notes in the key of the next song | no samples, no music service, no licence (§8.2) |
| 5 | The news is read word for word, with its source, and never goes through a model | it can't be made up, and the source asks for it (§10) |
| 6 | A host is a text file. Without a model it uses its own lines; with *your* Claude or OpenAI key it writes four and code checks them | works for everyone, free, and you can read why a line was chosen (§9) |
| 7 | Stations, hosts and your listening log are plain files on this PC | the database is a cache that updates may empty (§4.5) |
| 8 | One shared page per screen, one small file of sizes per theme | as the DJ page does it; no theme is left behind (§13.1) |

**What already works** (offline, with invented songs, in the real app)

- A station goes on air in about 1.5 seconds and keeps itself filled. Artists, songs and versions keep their distance.
- "Kitchen FM" is sung in key, on the last note of one song and the first of the next, exact to the sample.
- A bulletin with real headlines and weather of today, in Dutch, 38.5 seconds, ending on the beat where the next song starts. A late one says it's late.
- The on-air page, in all three themes, dark and light, 400 to 3200 wide.
- Listen: `C:\WAVEE\scratch\radio-concept\made-by-wavee\`: the bulletin, four jingles, and a jingle and a voice between two (made-up) songs.

**What doesn't, yet:** the editor's pages, the free Dutch voice inside Wavee (tried outside it), a host written by a real model, everything on a real account and a real sound card. The whole list: §18.3.

**The order** (§17)

| Slice | You get | Draft lines |
|---|---|---:|
| S0 | a bug fixed that everyone has today: the next song's time stands still after a jump (§8.6) | done |
| S1 | press Go on air, and it plays on and on | 3,705 |
| S2 | the station sings its name | 2,444 |
| S3 | the news at six, weather, traffic. **From here on it's visible to everyone** | 651 |
| S4 | the host: files, your own key, the page that shows how a line was made | 1,245 |
| S5 | draw your evening | in S1 |
| S6 | your Top 50, number 1 at midnight | partly |
| S7 | your own assistant builds a station with you | on #371 |
| V | next to it: a free voice that sounds like a person | 77 |

**Decide first** (§18.1): Spotify's rules about playing over songs (1), whose news and whether NOS agrees (4), the order with #388 (6), and whether the bug fix goes out now (13). S0 and S1 can start under any answer to 1 and 4.

**Contents:** 1 What Wavee already has · 2 Stories · 3 Architecture · 4 The station as data · 5 Which song comes next · 6 What goes between the songs · 7 On air · 8 Sound · 9 The host · 10 News, weather, traffic · 11 Top 50 ·
12 Tools and assistants · 13 Screens · 14 Settings · 15 Privacy and rules · 16 Logs and checks · 17 The order of work · 18 Risks and decisions

## 1. What Wavee already has, and what is new

### 1.1 Used as it is

More than half of a radio station is already in Wavee. Paths are under `src/apps/Wavee/`.

| Need | Already there | Where |
|---|---|---|
| A context that never ends, with clips between songs | the AI DJ: pages of songs, narration rows, restore after a restart | `Playback/Playback.Dj*.cs` |
| Someone talks over a song's intro, to the sample | the DJ's talk-over: three voices in one mixer | `Playback/Playback.Dj.TalkOver.cs`, `Playback.Audio.Mix.cs` |
| Two songs that meet on the beat | Mix: curves, refusals, planner | `Entities/Mix.Curves.cs`, `Playback/Playback.Mix.cs` |
| Where a song ends, where the singing starts and stops, the beats | cue points and the voice curve, fetched for the DJ and Mix | `Entities/Edges.cs:882-888`, `Entities/Mix.cs` |
| Moods and genres, tempo, key of a song | the chips under a song (six at most) and two numbers. "How lively" has to be worked out from them (§5.3) | `Entities/Track.cs`, `Entities/Edges.cs`, `Spotify/Spotify.Decode.cs` |
| Files a person made, safe against crashes | the sidebar's document store: temp file, swap, `.bak` | `Shell/Sidebar.Store.cs:33` |
| A key kept encrypted | the Spotify login's own slot (DPAPI) | `Platform/Platform.cs`, `Platform.Host.cs` |
| A big download that installs itself | the AI lyrics pack | `AiLyrics/AiLyrics.Pack.cs`, changes with #388 |
| A program next to Wavee that may crash | modules: JSON-RPC over stdio; radio, YouTube, Twitch and CLX today | `src/apps/modules/`, `Platform/Modules*.cs` |
| One page in three themes | the DJ page: one shared page, one record of sizes per theme | `Themes/Common/CommonDjPage.cs` |
| A list of radio stations | the Stations page with live radio | `Entities/Radio.UI.cs` |
| Undo, handles, snapping | the Mix editor | `Entities/Mix.Editor*.cs` |
| A window-less check of every screen | the inspector | `docs/guide/agent-inspect.md` |

### 1.2 Doesn't exist yet

| | |
|---|---|
| Songs chosen **here**, by rules, energy and memory | Wavee plays what Spotify's servers send |
| Sound **made** here: mixing offline, loudness, singing | nothing in the app measured loudness until now |
| A voice of its own | Wavee plays the clips Spotify recorded for its DJ |
| A **clock**: something has to happen at 18:00 | only the sleep timer knows the time of day |
| News, weather, roads | no feed reader in the app |
| A count of what you play | it keeps the last 200 songs and forgets them at sign-out |
| A model that writes text | the AI in Wavee reads sound (lyrics), it doesn't write |
| Your own things on Home, pinned, in the palette, beside Spotify's | the radio module didn't need it |

### 1.3 Facts about today's code that shaped this plan

1. **The reducer needs no change.** A station is a context whose pages come from this PC; no new input, effect or state field (§7.1).
2. **One prepared song, one join at a time.** A jingle of four seconds can't be a queue item; it has to be a third voice over the join (§8.1).
3. **Three voices at most** in the mixer. So one clip per join, mixed beforehand.
4. **`Playback`'s position and length are 0 while a clip is the current item.** Everything that draws time asks the engine snapshot instead (`Playback.Snap().Position(Playback.FrameNowMs())`).
5. **A `wavee:` address may never leave this PC.** One in a listening report makes Spotify's telemetry drop the whole event (`Spotify/Spotify.Telemetry.cs:267`).
6. **The library database is a cache.** One new column and it starts empty. Nothing a person made goes in there (§4.5).
7. **Song facts arrive late or not at all.** Beats, cues and vocals live in memory only. Every rule has an answer for "not known".
8. **A sleeping PC stops every timer.** The plan is made again from the clock on the wall, never from a timer that should have gone off.

### 1.4 Open pull requests that touch this

| | What | Effect |
|---|---|---|
| #388 | one engine for every download, an offline gate for the network | rewrites the pack code and `Platform.Wire`, which the news and the voice pack use. Before S3 and V |
| #371 (and its plan, #370) | the local API, command line and assistant (MCP) | S7 builds on it. 110 commits behind, four files with conflicts; it also rewrites `Drain`, where the station's one call sits |
| #387 | FM sound; its engine half isn't merged | nothing to wait for. Its processor comes after all voices, so a clip must never have it baked in |

## 2. What the listener can do, and where it is built

Every story comes from the concept. "Slice" is the pull request in §17 that delivers it.

| # | Story | Rules that make it true | Built in | Slice |
|---|---|---|---|---|
| U1 | I say what I feel like hearing ("soul and old Dutch pop to cook to, nothing sad, calmer after nine") and get a station. | Each thing Wavee heard is one row with my own words, a count and a switch. The wish itself is kept word for word. | §5.1, §12.1, §13.4 | S1 (rows by hand), S5 (from the wish) |
| U2 | I start from a playlist or an artist instead. | One `SongsRule` with that address. | §5.1 | S1 |
| U3 | I press **Go on air** and it plays, for as long as I like. | On air within about 2 seconds with a known library, 8 at most. No artist twice within 90 minutes, no song twice within 6 hours; the rules give way in a fixed order before the music stops. | §5.5, §7 | S1 |
| U4 | I see what plays, what comes next and what goes between them. | Covers in a row; the mark between two covers says how they join. | §13.3 | S1 (songs), S2 (joins) |
| U5 | My station sings its own name between songs. | Four notes, sung in the key of the next song. A song's last note is the jingle's first, and the next song starts on its last. | §8.1, §8.2 | S2 |
| U6 | I make the tune myself by moving four balls. | Eight heights; a new tune sounds within a second or two. | §8.2, §13.7 | S2 |
| U7 | I choose how much the station says: Talk Off / A little / More, Jingles Off / Some / More. | A jingle every 4 or 2 joins, the host every 5 or 3, never two joins in a row. | §6.2 | S2, S4 |
| U8 | At the hour and at half past I hear the news, on the hour with the weather and the roads. | Read four minutes before, word for word from a source I chose, source named. It waits for the song to end and is left out when it would be more than nine minutes late. | §6.3, §8.4, §10 | S3 |
| U9 | The news flows into the next song. | The bulletin ends on the beat of its own music; the closing jingle falls on it and the next song starts under its last note. | §8.4 | S3 |
| U10 | I hang my own lights in the hour: a jingle here, Ria there, news only on the quarters. | 16 places; a light takes the join nearest to its minute. | §6.3, §13.6 | S3 |
| U11 | Ria says something over the intro and stops before the singing starts. | Done 1.6 s before the first sung word; the music goes to a quarter while Ria talks; no room, no line. | §8.1 | S4 |
| U12 | A host is a text file I can read, change, share and swap. | `ria.md`: who, never says, keeps quiet, sounds like. | §9.1 | S4 |
| U13 | I see how a line was made: the facts, the four tries, the checks, the reason it was picked or dropped. | Writer, checker and voice are chosen separately. Nothing good enough: silence. | §9.2, §13.9 | S4 |
| U14 | I connect my own Claude, OpenAI or ElevenLabs account. | Keys stay on this PC, encrypted. The page says what goes out and what a line costs. | §9.3, §9.4, §15 | S4 |
| U15 | I find out whether a change made it better, with my own ears. | Blind test: five rounds, three wins needed; plus 100 old moments run through the checks. | §9.5, §13.9 | S4 |
| U16 | I open the join between two songs and change it: straight on, jingle, Ria, or a mix. | My choice for that pair stays for as long as the station is on air. | §6.4, §13.8 | S4 |
| U17 | I draw the evening as a line from candles to dancing and drop things on it. | 37 heights over the hours; a box counts for four songs; everything can be undone. | §5.4, §13.5 | S5 |
| U18 | I count down my Top 50 so that number 1 ends at midnight. | The start time is worked out backwards and corrected on the way; the top 10 stays secret. | §6.5, §11 | S6 |
| U19 | My own assistant can look things up and suggest changes, and I say yes or no in Wavee. | Reading is allowed with a switch per tool; every change is a proposal with the old and the new text. | §12 | S7 |
| U20 | I share a station with a friend as a file. | Rules, line, tune, hour and the host's text. No plays, no keys, no lines that were already said. | §4.4 | S4 |

**What it does not do.** No broadcasting to other people: a station plays on the listener's own PC. No "make me a jingle" from
an AI music service (the terms forbid what the concept needs, §9.4). No speed cameras (§10.3). No news written by an AI.

## 3. Architecture

### 3.1 The shape in one picture

```
 what the listener makes                 what runs it                              what is heard
 ───────────────────────                 ─────────────────────────────────        ─────────────────────
 stations\<acct>\<id>.json ─► Stations ─► StationPools ─► StationPicker ─► queue ─► song A ───────────┐
 hosts\<id>.md ─────────────► StationHosts      (songs, 12 at a time)                                 │
 plays\<acct>\2026-12.tsv ◄─► ListeningLog                                                            │
                                                                                                      ▼
 feeds (news, weather, roads) ─► StationReport ─┐                                             the mixer (engine)
 facts (songs, plays, clock) ──► StationFactBook ├─► lines ─► voice ─► StationClips ─► clip ─► 3rd voice on the join
 writer + checker (own key) ───► StationWriter ─┘             (Windows, module,        │        or, for the news,
                                                               ElevenLabs)             └─────►  a row of its own
                     StationClock decides which join gets what                                        │
                     StationSeams decides to the millisecond how                                      ▼
                                                                                              song B ─────────────
```

One sentence per part:

- **`Stations`** holds the listener's stations: one JSON file each, in memory while Wavee runs.
- **`StationPools`** turns the rules into songs with the facts a pick needs. **`StationPicker`** picks the next one. Both know nothing about playback.
- **`Playback.Air`** is the station on air: which one, its songs, its memory, its breaks. One at a time, like the deck.
- **`StationClock`** answers "what goes in this gap?". **`StationSeams`** answers "at which millisecond?".
- **`StationClips`** makes and keeps the sounds. **`StationReport`**, **`StationFactBook`** and **`StationWriter`** make what is said.
- The **pages** only read `Playback.Air` and `Stations` and call back into them.

### 3.2 Layers and what each may touch

| Layer | Files | May use | May not use |
|---|---|---|---|
| Values | `Station.cs`, `Station.Host.cs` | .NET | files, clock, `Entities`, `Playback` |
| Rules (PURE) | `Station.Picker.cs`, `.Clock`, `.Seams`, `.Lines` (checks), `.Bulletin` (text and layout), `.News` (parsing) | values | files, network, now |
| Sound (PURE) | `Station.Render.cs`, `.Jingle` | float arrays | everything else |
| Shell | `Station.Store.cs`, `.Hosts`, `.Log`, `.Clips`, `.Voices`, `.Models`, `.Report`, `.Pool`, `.Facts` | files, network, `Entities` (UI thread only) | `Playback` |
| Host | `Playback.Station.cs`, `Playback.Station.Breaks.cs` | all of the above, the queue, the pump | screens |
| Screens | `Entities/Station.Page.cs`, Common pages, templates | contracts (`StationProps.cs`) | `Playback`, `Stations` (only the core host does) |

"PURE" is meant as in the rest of the code: the same input gives the same output. That is why a station's evening can be
replayed from its log, and why the inspector can check a plan without waiting an hour.

### 3.3 Threads

| Work | Where | Why there |
|---|---|---|
| Reading `Entities`, building the pool, changing the queue, deciding breaks | UI thread, inside `Playback`'s drain | the tables and the queue are only safe there |
| Picking a page of songs (up to 6,000 songs × 12) | worker | up to 40 ms; the order is a copy (`PickOrder`) |
| Making a jingle (0.3 to 1.6 s), saying a line, mixing a bulletin (0.6 s) | worker | never blocks a frame |
| Feeds, Claude, OpenAI, ElevenLabs | worker, own `HttpClient` through `Wire.Handler` | logged and redacted like every other request |
| Laying a clip on a join | the pump's own thread, 300 ms to 2 s before it | the engine places it to the sample |
| Results | `Playback.ToUi(() => …)`, then one check: *is this still the same show?* | a station that went off air drops its results |

A clip is a finished WAV in memory before the pump hears of it. Nothing on the audio thread waits for a file, a voice or a model.

### 3.4 What an hour looks like, from the outside

```
17:52:10  song starts                         drain → Plan: next three joins
          join 1 (17:55:40)  jingle?  no      → a jingle every 4th join, the last was 2 joins ago
          join 2 (17:59:05)  NEWS             → nearest join to 18:00, inside −75 s … +9 min
          join 3 (18:03:20)  host             → room 4.8 s, last line 5 joins ago
17:55:05  4 minutes before join 2             headlines, weather and roads are read; six sentences are said; the clip is mixed
17:55:40  join 1                              "The last note of one song, the first beat of the next."
17:57:40  85 s before join 2                  the bulletin becomes a row in the queue (hidden there)
17:58:57  8 s before join 2                   the pump opens it, as it would a song
17:59:05  join 2                              the song's end falls on the news music's first hit
17:59:43  the bulletin's last beat            the station sings its name; the next song starts under the last note
```

### 3.5 New files, and who owns them

The names follow the house pattern (`Station.X.cs` = one job). Lines are of the draft that compiles today; the full text of every one is in
`radio-station\draft-app.patch`, and what each offers to the others in `radio-station-code.md`.

| File | Lines | Holds |
|---|---:|---|
| `Stations/Station.cs` | 390 | the document, its limits, ids, splitting a name in four |
| `Stations/Station.Store.cs` | 207 | the shelf on disk, delete and undo, export and import, the keys of outside services |
| `Stations/Station.Pool.cs` | 233 | rules → songs with facts, counts per row |
| `Stations/Station.Picker.cs` | 385 | the rules, the cost, energy, the line, a page of songs |
| `Stations/Station.Clock.cs` | 201 | which break goes in which gap, backtiming |
| `Stations/Station.Seams.cs` | 157 | the milliseconds of a join |
| `Stations/Station.Render.cs` | 326 | the offline mixer, room, limiter, loudness, WAV, resampling |
| `Stations/Station.Jingle.cs` | 542 | the band, the singing, the four-note jingle |
| `Stations/Station.Bulletin.cs` | 196 | the bulletin's text, layout on the beat, its music |
| `Stations/Station.Clips.cs` | 178 | made sounds: in memory, on disk, one maker each |
| `Stations/Station.Host.cs`, `.Hosts.cs` | 218 + 163 | a host file read, written, and the four that come with Wavee |
| `Stations/Station.Lines.cs` | 503 | the fixed checks, the instructions for writer and checker, spoken numbers and times |
| `Stations/Station.Models.cs` | 296 | Claude and OpenAI, four lines → one |
| `Stations/Station.Facts.cs` | 65 | what a host may know at this moment |
| `Stations/Station.Voices.cs`, `.Voices.Windows.cs` | 157 + 174 | the voices: Windows, the module, ElevenLabs |
| `Stations/Station.News.cs`, `.Report.cs` | 356 + 99 | feeds: news, weather, roads; one bulletin's worth of facts |
| `Stations/Station.Log.cs` | 133 | the listening log and the Top 50 |
| `Stations/Station.Keys.cs` | 27 | the settings |
| `Stations/Station.Fake.cs`, `Entities/Entities.Fake.Station.cs` | 84 + 52 | three demo stations for `--fake` |
| `Playback/Playback.Station.cs` | 314 | on air: start, pages of songs, restore |
| `Playback/Playback.Station.Breaks.cs` | 536 | on air: what goes between, and the news |
| `Platform/Modules.Speech.cs`, `Wavee.Sdk/Speech.cs` | 50 + 27 | a module that speaks |
| `Screens/Diagnostics.StationBench.cs`, `Diagnostics.Inspect.Station.cs` | 146 + 200 | the join bench, the inspector's `station` verb |
| `Theming/Contracts/ViewKeys.Station.cs`, `StationProps.cs` | 31 + 576 | what the screens get |
| `Entities/Station.Page.cs` | 362 | the station's page: what it reads and does (§13.3) |
| `Themes/Common/CommonStationPage.cs`, `CommonStationMark.cs`, `Rules/CommonStationRules.cs` | 377 + 75 + 85 | the page and the sign, drawn once |
| `Themes/<X>/Structure/Rules/<X>StationRules.cs`, `…/Views/Station/<X>StationPage.cs` | 201 for all three | each theme's sizes and its template |

Drawn in §13 but not written: the editor's five steps, one join, how a line gets made, the count-down. Their contracts are in `StationProps.cs` and compile.

### 3.6 Existing files that change

All of these are changed in the draft. The exact differences are in `radio-station-code.md`, part 2.

| File | Change |
|---|---|
| `Entities/Entities.cs` | `EntityProvider.Station`, so `wavee:station:<id>` is a real address |
| `Playback/Playback.Host.Context.cs` | `PlayContext` → `PlayStation`; a page request → `PageStation`; a restart → `ResumeStation`; a finished play → the listening log; a station stays on this PC |
| `Playback/Playback.Host.cs` | one call in the drain: `PlanStation(now)` |
| `Playback/Playback.Refill.cs` | a station keeps 8 songs ahead |
| `Playback/Playback.Mix.cs` | `Follow` asks `Air.Timing` for a station's joins |
| `Playback/Playback.Audio.Mix.cs`, `Entities/Mix.Curves.cs`, `Playback.Dj.TalkOver.cs` | the third voice on a join, and a join where B starts after A is over |
| `Playback/Playback.Audio.cs` | a song's time after a join and after a seek (§8.6: a bug in today's Wavee) |
| `Playback/Playback.Audio.Tts.cs`, `Playback.Audio.FakeTracks.cs` | a bulletin's bytes come from our own store |
| `Platform/Platform.cs`, `Diagnostics/Capture.Redact.cs` | keys of outside services: kept encrypted, never logged |
| `Shell/Sidebar.Accounts.cs` | the shelf and the log follow the signed-in account |
| `Wavee.Sdk/*` (4 files) | two methods for a module that speaks |
| `Screens/Diagnostics.Inspect*.cs`, `Diagnostics.MixBench.cs` | the `station` verb and the bench scenario |
| `Shell/Shell.cs`, `Shell.PageChrome.cs` | the route `station:<id>`: one enum member, one row, its title and its place under Library |
| `Shell/Shell.PlayerBar.Host.cs` | no "Lossless" badge while a clip is the current item |
| `Themes/*/Structure/*Structure*.cs` (3) | two lines each: the page and the sign |
| `assets/loc/en-US.json` | 42 texts, `station.*` |
| engine: `PcmAudioPlayer.cs` | 16 lines added, 2 removed: positions after a seek (§8.6) |

Together: 41 new files (about 8,100 lines, 576 of them contracts) and 314 lines added, 31 removed in 28 existing app files.

## 4. The station as data

### 4.1 One document per station

A station is one immutable record, saved as one small JSON file. An edit is `doc with { … }` and `Stations.Save(doc)`. The record knows
nothing about playing: the same document can be shown, shared, changed by an assistant and put on air.

```csharp
internal sealed record StationDoc
{
    public const int CurrentFormat = 1;
    public int Format { get; init; } = CurrentFormat;
    public string Id { get; init; } = "";                    // ten of [a-z2-7], minted once
    public string Name { get; init; } = "";                  // "Kitchen FM"
    public string[] Syllables { get; init; } = [];           // "Kit" "chen" "F" "M": always four
    public StationTune Tune { get; init; } = new();          // Steps [1,2,5,3], Key, which note is long
    public uint Color { get; init; } = 0xFFD63A20;
    public string Wish { get; init; } = "";                  // the listener's own words, kept word for word
    public StationRule[] Rules { get; init; } = [];          // what Wavee made of them; the picker reads only these
    public StationEvening Evening { get; init; } = new();    // From, Minutes, Line[37], Boxes
    public StationHour Hour { get; init; } = new();          // Jingles 0-2, Talk 0-2, Lights, quiet hours
    public string Host { get; init; } = "";                  // hosts\<id>.md, "" = nobody talks
    public string Language { get; init; } = "";              // "" = the app's
    public StationCountdown? Countdown { get; init; }        // §11
    public DateTimeOffset Created { get; init; }
    public DateTimeOffset Changed { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }   // members a newer Wavee wrote are kept
}
```

What Kitchen FM looks like on disk (this very text was read back by the draft code):

```json
{
  "format": 1,
  "id": "k7m2qh4xpa",
  "name": "Kitchen FM",
  "syllables": ["Kit", "chen", "F", "M"],
  "tune": { "steps": [1, 2, 5, 3], "key": 7, "long": 3 },
  "color": "#D63A20",
  "wish": "Soul and old Dutch pop to cook to. Nothing sad. Calmer after nine.",
  "rules": [
    { "kind": "songs", "id": "r1", "said": "Soul", "on": true, "from": "Liked", "tags": ["soul"], "share": 0.6 },
    { "kind": "songs", "id": "r2", "said": "Old Dutch pop", "on": true, "from": "Search", "query": "nederlandstalige pop", "yearFrom": 1965, "yearTo": 1989, "share": 0.2 },
    { "kind": "songs", "id": "r3", "said": "One in five new to you", "on": true, "from": "NewToYou", "share": 0.2 },
    { "kind": "without", "id": "r4", "said": "Nothing sad", "on": true, "tags": ["sad", "melancholy", "ballad"] },
    { "kind": "line", "id": "r5", "said": "Calmer after nine", "on": true, "at": "21:00:00", "fromThen": true, "to": 0.2 }
  ],
  "evening": { "from": "17:00:00", "minutes": 360, "line": [
    40, 42, 45, 50, 54, 58, 60, 60, 58, 56, 55, 56, 60, 66, 72, 78, 84, 88, 90,
    90, 86, 80, 72, 64, 56, 48, 42, 36, 32, 28, 25, 22, 20, 19, 18, 18, 18], "boxes": [] },
  "hour": { "jingles": 1, "talk": 1, "quietFrom": "00:00:00", "quietTo": "00:00:00", "lights": [
    { "id": "l1", "kind": "News", "minute": 0, "news": "News, Weather, Traffic", "source": "nos" },
    { "id": "l2", "kind": "News", "minute": 30, "news": "News", "source": "nos" } ] },
  "host": "ria",
  "language": "nl"
}
```

Two things the first version got wrong, found by writing a station and reading it back:

- *Everything is written, also "off" and 0.* The usual "leave out what is default" would bring `"jingles": 0` back as 1, because the member's own default is 1.
- *The format number is read before the rest.* A newer file can hold a rule this Wavee doesn't know. It would look broken, and be "repaired" with an older
  backup. Now it is left alone and shown as "Made with a newer Wavee".

**Three kinds of rule are the whole vocabulary**: songs in (`SongsRule`), songs out (`WithoutRule`), the line bent (`BendRule`). A row on the
page is a rule; its switch is `On`; its title is `Said`. A wish that needs a fourth kind is not understood, and the page says so (§12.1).

### 4.2 Limits, checked on every read

A shared file is somebody else's, so our own files get the same check. `StationLimits.Read` never throws: it cuts or drops what is odd, or answers "not
a station". Tried with a dozen damaged files (empty, half, wrong types, a path as an id).

| What | Limit |
|---|---|
| Stations per account | 200 |
| One file | 256 KB |
| Name · wish | 40 · 600 characters, one line, no control or direction marks |
| Rules · boxes · lights | 24 each |
| Count-down | 100 songs |
| Host file | 6,000 characters, 60 forbidden phrases, 24 example lines |

Ids never come from a name. `StationIds.IsValid` guards every place where an id becomes a path or an address, so a file can't point outside
its folder.

### 4.3 A host is a text file

`stations\hosts\ria.md`. Readable in Notepad, written by hand or by the three sliders. The record is only what Wavee reads out of it; the
text stays the truth (`StationHost.Text`).

```markdown
name: Ria

# Who
Runs a kitchen. Has heard it all before.
Dry. Never sounds excited.
Short. Seven words is a lot.
Talks about the room, not the music.

# Never says
amazing, vibes, banger

# Keeps quiet
After nine, and when a song ends softly.

# Sounds like
That was {artist}. Mind the pan.
{next artist}. Leave the dishes.
{artist}. Right. {next artist}.
It's {time}. The bins go out tonight.
{next artist}, on {station}. Carry on.
```

- A slider rewrites **one line** and leaves the rest alone (`StationHostFile.WithDial(text, dial, value)`); its position is read back from that line.
- **Keeps quiet** is kept by Wavee itself where it can: a time ("After nine", until five in the morning) and a song that fades away. Anything else in that part is
  only told to a writing model, and the page marks it that way.
- `voice:` is optional; without it the language's default voice speaks (§9.4).
- Four hosts come with Wavee: Ria, Boris, Lentil, Jo. Changing one makes a copy on disk; "Back to how it came" deletes the copy.
- A file from somebody else is `Unread` until the listener has seen the text. It can't be put on air before that.

### 4.4 Sharing

`kitchen-fm.waveestation` is a `StationParcel`: `kind`, `format`, the station without its id, and the host's text.

| Goes along | Stays here |
|---|---|
| name, colour, tune, wish, rules, line, hour, host text | what you played, how often, when |
| playlists and artists by their Spotify address | keys, the place for the weather, the news source |
| | lines the host already said (they can hold personal facts), made and recorded sounds |

Opening one: same limits, a **new id**, shown before it is saved, never on air by itself. Playlists private to the sender simply find no
songs, and the row says so.

Wavee has no import or export screen today. The picker (`Pickers.Pick`) exists; a file type for double-click is a later step because the
package manifest changes with it.

### 4.5 Files on disk

```
%LOCALAPPDATA%\Wavee\
├─ stations\
│  ├─ 3f9c…\                          one folder per account (a hash, like the sidebar's)
│  │  ├─ k7m2qh4xpa.json              + .bak (SidebarFileStore: 300 ms pause, temp file, swap)
│  │  ├─ k7m2qh4xpa.<clip>.wav        a sound you recorded yourself, 8 seconds at most (S2, not in the draft)
│  │  └─ deleted\                     thirty days, then really gone
│  ├─ hosts\ria.md                    hosts are shared by all accounts on this PC
│  ├─ lines\ria.jsonl                 every try of that host, the last 300 moments (§9.2, S4)
│  ├─ clips\<key>-<length>-<hit>-<next>-<kind>.wav      a cache, 200 MB, least used goes first
│  └─ feeds\                          the last answer of every feed, so an unchanged one costs nothing
└─ plays\
   └─ 3f9c…\2026-12.tsv               one line per play (§11)
```

- **Not in the library database.** That is a cache: an update that adds a column starts it empty (`Entities/Store.cs`).
- A broken file costs one station: it is kept as `.corrupt`, the `.bak` is tried, and the page says what happened.
- A file from a newer Wavee is shown by name and left alone (`StationFileState.TooNew`).
- Uninstalling the Store version deletes this folder. That is why sharing doubles as a backup, and why §18 asks whether a backup button is wanted.

### 4.6 Two rules of the house that matter here

- **A new file format ships over two releases**: read first, write later (contribution rules). A station written by 0.5 must not confuse
  0.4.x. Because no older Wavee knows the folder, this only bites from format 2 on; `Format` and `Extra` are there for that day.
- **No settings by environment variable.** Unfinished screens hide behind a developer-only route (§17), not a switch.

## 5. Which song comes next

### 5.1 From rules to songs

`StationPools.Build(doc, lastHeard, played)` runs on the UI thread, reads only what the library already holds, and asks for what is missing.
It is cheap to call again: the page and the player both do whenever a list or a song's facts change.

| Source (`SongsRule.From`) | Songs come from | Asked with |
|---|---|---|
| `Liked` | Liked Songs | `FetchEdge.Liked` |
| `Playlist` | one playlist, the listener's or anyone's | `FetchEdge.PlaylistTracks` |
| `Artist` | the artist's popular songs | `FetchEdge.ArtistPopular` |
| `Search` | the first page of Spotify search for `Query` | `FetchEdge.SearchResults` |
| `Played` | the listening log (§11) | no request |
| `NewToYou` | popular songs of artists related to the eight most common in this station, minus everything played or saved | `FetchEdge.ArtistRelated`, `ArtistPopular` |

After that a song must: be playable, not be banned by the listener, carry one of the rule's `Tags` (if any), fall in `YearFrom`–`YearTo`, and
survive every `WithoutRule`. The first rule that keeps a song out gets the count: "Nothing sad · 61 left out".

A row on the page is `PoolRow(RuleId, Songs, State)`: `Reading` while a list or its facts are on the way, `Empty` when it finds nothing, else a
number. The count line: "574 songs, about 37 hours before one has to come back" = pool length ÷ 1, from real durations.

**Bounds.** 6,000 songs per station; facts are asked in the existing batches (300 addresses per request, 4 at a time) at `Prefetch` priority, so
a station never slows a page the listener is looking at. A station with 3,000 liked songs needs 10 to 20 requests the first time and none later,
because the facts stay in the library cache.

**Traps found in the code, all handled in the draft:**

- *One recording, many releases.* The single and the album version count as one song: ISRC first, else the release Spotify counts plays under.
- *Album years lie.* A "Best of" from 2010 makes a 1972 song a 2010 one. The earlier of the album year and the ISRC year is used; ISRC years
  before 1986 mean nothing (the code did not exist).
- *Handles are not addresses.* A row number in the tables can be reused; a station keeps `EntityId`, and the pool is pinned while it is on air.

### 5.2 What a pick reads

```csharp
internal readonly record struct StationSong(
    EntityId Id, ulong Recording, ulong Artist, int DurationMs,
    float Energy,          // 0..1, a rank within this station's own songs
    ushort TempoX10, byte Camelot, byte Source, bool New, long LastPlayedMs);
```

### 5.3 How lively is a song?

Spotify's "energy" number is not in what Wavee receives. So `StationEnergy.Raw` works it out from what is there, and `Rank` turns it into a
place among this station's own songs:

| Reads | Weight | Says |
|---|---:|---|
| tempo, half and double time folded into 70–175 | 1.0 | 75 bpm calm … 145 lively |
| the song's chips (genre, mood: at most six) | 1.6 | a word list: "ballad" −0.8, "disco" +0.7, "feestmuziek" +0.9 … |
| the waveform's mean level, when it is known | 1.2 | how full it sounds |

Ranking is the important step: the top of the line is *this station's* liveliest song and the bottom its calmest, whatever it plays. A jazz station's
"dancing" is a jazz station's. A song nothing is known about lands in the middle.

This is a guess, and the word list is small. **Not verified against a real library.** S1 gives the inspector `station do=pool`, which prints the ten
liveliest and the ten calmest songs. Before S5 ships, the owner looks at that list for their own library.

### 5.4 The evening's line

37 heights, 0–100, over `From` + `Minutes` (17:00–23:00 as drawn). `StationLine.At(evening, time)` reads between them. Before the line starts its
first height holds, after it its last. Nothing drawn = 55 all the way.

Drawing is arithmetic on the 37 numbers, so it can be undone by keeping the old ones:

- `Near(line, t, width, to)`: one dab of the pen pulls the neighbours along (a bell curve).
- `After(line, t, to)`: "calmer after nine" bends everything after that time.
- A `BendRule` is the same thing with a name and a switch.

**Boxes.** "Mum's records at seven" = a source for the next 4 songs from 19:00 on. A box that started is played out, also over the edge of a page
of songs.

### 5.5 The rules, and in which order they give way

`StationPicker.Next(pool, heard, at, line, box, shares, seed)`. First what is not allowed, then the cheapest of what is.

| Rule | Value | Gives way |
|---|---|---|
| never a banned or excluded song; 45 s to 15 min long | | never |
| a box's songs come from the box | next 4 songs | 1st |
| never two songs new to you in a row | | 2nd |
| no artist twice within | 90 min, then 45 min | 3rd, 4th |
| no recording twice within | 6 h, or half the pool if that is shorter | last |

| Cost | Weight | |
|---|---:|---|
| distance from the line | 3.0 | per 1.0 of energy |
| a source has had more than its share of the last 20 | 1.2 | "one in five new to you" |
| a jump in tempo of more than 6 % | 0.8 | half and double time forgiven |
| heard here recently | 0.5 | fades out over a week |
| keys that clash | 0.35 | Camelot neighbours are free |
| luck | 0.12 | from a seed, so an evening can be replayed |

The weights sit in one small table (`StationPicker.W`). The two times come from how real stations schedule: artists 70 to 90 minutes apart, a well-worn
hit not within four hours ([TuneTracker](https://www.tunetrackersystems.com/articles/understanding-format-clocks.html),
[MusicMaster](https://musicmaster.com/?tag=rules)). Their other lesson is in here too: rules must fit the library, or an artist never gets a turn
([Johansson](https://danoday.com/articles/scheduling_tips.shtml)). That is why every rule can give way and why the repeat time shrinks with the pool.

A page is 12 songs, picked on a worker from a copy (`PickOrder`), and asked for again when fewer than 8 are ahead.

### 5.6 Songs that land the news on time

Real stations don't cut a song for the news. They choose songs that end there. So does this:

```
19 minutes to 18:00, pick normally …
12:40 left  → the 12 cheapest songs that break no rule, one per artist
            → every run of 1 to 4 of them whose length ends within 45 s of 18:00
            → the cheapest such run wins: "Lovely Day" 4:15 + "Is dit alles" 4:32 + "September" 3:35 = 12:22
no run fits → pick normally; the news waits for the end of the song (at most 9 minutes, else it is left out)
```

`StationClock.FitTo(room, durations, costs, max: 4, close: 45 s)` tries at most 12·11·10·9 orders with early cut-offs: under a millisecond.

### 5.7 When there is too little

| Situation | What happens |
|---|---|
| The pool is still loading when "Go on air" is pressed | up to 8 seconds of "Reading your songs…", then it starts with what is there |
| Fewer than 30 songs | it plays, and the page says when the first one comes back ("Eleven songs. The first one is back in 40 minutes.") |
| No song at all | it doesn't go on air; the row that finds nothing says so |
| A page finds nothing (everything was heard just now) | rules give way in the order above; if even that fails the queue simply ends, as any list does |

## 6. What goes between the songs

### 6.1 A gap, and what can go in it

A gap is the join between two songs. `StationClock.Decide` answers what goes there, from six things only:

```csharp
internal readonly record struct StationGap(
    DateTime At,          // when it is expected (wall clock)
    int RoomMs,           // how long a host may talk: the last song's own end + the next song's intro
    bool SoftEnd,         // the song before it fades away
    BreakKind? Chosen,    // the listener chose for this very pair
    bool NoNews,          // under 14 s left: the news can't get in here any more
    bool HostQuiet);      // the host's own file says: not now ("After nine", or after a soft ending)

public static StationBreak Decide(StationHour hour, ReadOnlySpan<StationGap> gaps, int g,
    DateTime told, int sinceJingle, int sinceHost, int wait);
```

The same question gives the same answer. It is asked again at every plan (every few seconds, and whenever the queue changes), so a skipped or added
song simply moves things. Only the coming join, and only once its sound is being made, stays put.

**A soft ending** is read from the song's own waveform, which Wavee already has for the seek bar: the last twelve seconds against the song's usual level
(`StationSeams.Fades`). The rule is in the draft; it was not tried on real songs yet.

### 6.2 The order of the answers

```
1  you chose something for this pair?      that. "Straight on" counts as a choice
2  quiet hours?                            nothing
3  is the news due, and is this gap the    the news
   nearest one to its time?
4  did you hang a light near here?         that jingle, or the host if there is room to talk
5  otherwise, by the amounts               the host every 5th gap (A little) or 3rd (More),
                                           a jingle every 4th (Some) or 2nd (More),
                                           never two gaps in a row with something in them,
                                           no jingle on a song that fades away,
                                           and now and then one gap later, so it is no metronome
```

If you hung anything by hand, step 5 is off: your hour is your hour.

"Keeps quiet" in a host's file silences **only the host**: jingles and the news go on. Step 2 is the station's own quiet hours and silences everything.

A station starts as if the host just spoke and no jingle was ever heard, so the **first join is the station's name**.

**What was heard counts, not what was planned.** `Told`, `SinceJingle` and `SinceHost` move only when a join is over, and only for what was really on air
(the pump reports it, §8.5). A jingle on a song you skipped doesn't make the station wait four songs for the next one.

### 6.3 The news and the clock

- The news goes on the gap **nearest to its time**, from 75 seconds before to 9 minutes after. Later than that it is dropped; nobody wants the
  six o'clock news at 18:12.
- A bulletin belongs to **its time, not to a song** (`Air.Bulletin.For`). It is made four minutes ahead. Which join it goes on is decided again until it
  is laid in the queue, 90 to 14 seconds before that join.
- If the song after it changes, only the last sentence is said again ("And now Gloria Estefan"). The rest is kept (`Bulletin.Said`).
- More than two and a half minutes late it no longer says "Six o'clock" but "It's just past six o'clock" ("Het is net zes uur geweest"). Heard in the running app with a
  bulletin that came five minutes late.

I learned the second rule by running it. My first version tied the news to a queue row; clearing the queue threw the news away and nothing came back.

```
              For = 18:00
   −4 min          −90 s        −14 s       join                       +9 min
 ────┬───────────────┬────────────┬───────────┬───────────────────────────┬────
     │ read, say, mix│ lay the row│           │ on air                    │ too late:
     │ Making → Ready│ Laid       │ too late  │ Heard                     │ left out, and this
     │               │            │ for this  │                           │ moment counts as told
     │               │            │ join: the next one
```

A **light** is where the listener hung something: a minute of the hour, repeated every hour. A news light says what it tells (`News | Weather | Traffic`) and
from which source. Kitchen FM's default: minute 0 news, weather and traffic; minute 30 news.

After a long pause all times have moved. A plan is only ever made while playing, so nothing goes stale: what was laid in the queue for 18:00 goes out again when
its time is over by more than 9 minutes (`TimeToUnlay`).

### 6.4 The listener's choice for one join

"Straight on / Jingle / Ria / Mix" on the join between two songs is kept as `(song A, song B) → kind`, for as long as the station is on air. It beats everything else.
It is not saved in the station's file: the pair may never meet again.

"Mix" (two songs with the same pulse overlap for a few bars) reuses the DJ's own planner, `RadioPlanner.Plan`, and needs beats for both songs. Those are fetched
today only for playlists that have a mix; whether Spotify answers for any pair is **not verified** (`Fetch.Routes.cs:86`). So "Mix" comes last (S4), and is greyed
with a reason when a song has no beats.

### 6.5 Ending on the second: the count-down

Number 1 must end at midnight. `StationClock.CountdownStart` adds up every song, every sentence, minus what they share, and says when to start. On the way it
corrects itself, in this order, so nobody hears it:

1. lines between songs get up to 1.5 s shorter each,
2. talk-overs start up to 2 s earlier each,
3. only then a song starts past its intro.

`CatchUp(lateMs, linesLeft, songsLeft)` says how much of each. It is checked at every join against the wall clock. If you pause during a count-down, the page
says what that does: "Number 1 now ends at 00:04." It doesn't skip songs by itself.

### 6.6 States, for the page and the log

| State | A jingle or line | The news |
|---|---|---|
| `Waiting` | not decided for good | will be made 4 minutes before |
| `Making` | a worker is at it | reading, speaking, mixing |
| `Ready` | will be laid on the join | waits for its join |
| `Laid` | – | stands in the queue |
| `Heard` | was on air | was on air |
| `Skipped` + reason | `NoVoice`, `NothingGood`, `TooLong`, `NoRoom`, `TooLate`, `Passed`, `Failed` | `NoVoice`, `NoNews` |

**The station never waits.** What is not ready in time is left out, the songs simply follow each other, and the page can say why.

## 7. On air

### 7.1 A station is a context like any other

`wavee:station:<id>` becomes a real address (`EntityProvider.Station`, one member and one line in `ProviderOf`). Playing it goes through the same door as a
playlist: `Playback.PlayContext(id)`. The queue holds ordinary Spotify songs in ordinary rows. **The playback core (the reducer) needs no new input, no new effect and
no new state**; everything a station has to say can already be said:

| A station wants to | It posts | Exists at |
|---|---|---|
| start | `Input.PlayFrom(…)` | `Playback.cs:1455` |
| lock shuffle and repeat, and give the listener's own back later | `Input.ContextLocks(ctx, Shuffle \| RepeatContext \| RepeatTrack, LockReason.Other, now)` | `:1535` |
| say "there is always more" | `Input.ContextPages(ctx, morePages: true, now)` | `:1560` |
| answer "give me the next songs" | `Input.Paged(ctx, count, morePages: true, now)` | `:1562` |

### 7.2 Going on air

```
Go on air ─► PlayContext(wavee:station:k7m…) ─► PlayStation
   read the file, the host, the language                         UI thread
   build the pool; not complete and under 60 songs? wait, 8 s at most
   pick 12 songs                                                 worker
   StartStation                                                  UI thread
      Queue.Replace(first song, what you queued yourself, the other 11)
      ContextLocks · PlayFrom · Dj.Leave · Air.Begin · ContextPages(more)
song 1 plays ─► the drain calls PlanStation ─► first join gets the station's name
```

It starts **with music**, like a radio you switch on, and says its name at the first join. Measured in the offline app: on air in 1.5 seconds after a cold
start, 0.9 to 3.2 seconds under load. Not measured with a real login.

An opening with the name *over* the first song's start is nicer, but needs a change where a session is opened (`OpenSessionAsync`). It is not in this plan's slices.

### 7.3 Endless

`Refill.CheckRefill` already asks for a page when too little is ahead. For a station it uses "songs ahead ≥ 8" (`Air.PagesAhead`), the same argument the DJ uses.

```csharp
static void RequestPage(EntityId context)            // Playback.Host.Context.cs, the one door for pages
{
    if (Air.Of(context) is { } show) { PageStation(show, FrameNowMs()); return; }
    …
}
```

Three rules of the machine, learned from the code, that every path keeps:

1. **Always answer.** A page request without an answer stops paging for good (`Playback.Refill.cs:100`).
2. **Zero rows means "never again"** (`Transitions.cs:1366`). So the rules give way first; only a pool with nothing left answers zero.
3. **Never on the UI thread.** The picker gets a copy; the tables are only read before and after.

### 7.4 The next join, three times

Every pass of the playback loop ends with this, and it is cheap because nothing runs when nothing changed:

```csharp
PlanNarration(now);          // Spotify's own DJ, as today
PlanStation(now);            // new: decide the next three joins, start making, lay a finished bulletin
FollowQueue(now);
…
Mix.Follow(in s_state);      // as today; for a station it asks Air.Timing(…) how A and B meet
```

`PlanStation` is also the one place a station goes off air: another context plays → `Air.Leave`, and everything that was being made is cancelled.

### 7.5 What the listener does while it plays

| You | The station |
|---|---|
| press Next | plays the next song; the planned jingle for that join is not heard and doesn't count |
| queue a song | your song first; the news moves to the join it now falls on |
| clear the queue | new songs are picked; a finished bulletin goes in again |
| "Not today" on a song | gone until tomorrow, and the row is replaced |
| "More like this" | its artist and neighbours count as closer to the line for two hours |
| press Shuffle or Repeat | refused with the existing sentence for a locked list |
| pause for an hour | the line is read from the time you come back; a bulletin whose time is over is dropped |
| start a playlist, the AI DJ, live radio | the station is off air |
| change the station while it plays | the next page and everything not on air yet follow the new version (`Air.Reload`) |
| turn off "Jingles, hosts and news" | only songs, from the next join |

"Not today" and "More like this" are not in the draft code. They are a small list next to `StationMemory`, kept with the station's id for a day.

### 7.6 Phones and other devices

What Spotify sees is a normal player playing normal songs, without a "Playing from" line. That is today's behaviour for a list it doesn't know.

- **Never** put a `wavee:` address in anything that goes to Spotify. The service answered such an update with an error before, and the listening report drops a whole event that contains one.
- During a bulletin (a row Spotify can't know) the published player would go empty for half a minute. So Wavee **keeps publishing the coming song** (`CaptureWire`, `WindowNow`).
- Moving playback to a phone hands over the current song and at most 50 next ones. The station stays behind; coming back shows "You were listening to Kitchen FM" with Go on air. A station that
  keeps talking on a speaker is not possible this way, because the clips are mixed here.
- The songs count as normal plays on Spotify: they are played whole, from Spotify, by the listener.

### 7.7 After a restart

The session file already keeps the rows and the context. `ResumeStation` gives them back to the station: locks, pages, breaks. Clips and bulletins are not in the session file, so they are simply made
again. A station whose file is gone leaves an ordinary list of songs.

### 7.8 What else touches a row that is not a song

A bulletin's row uses the DJ's existing kind (`QueueProvider.Narration` with a `Tts` id), which already means: hidden in the queue, no seek, no heart, no listening report, not saved. These places still
need a look because they assume it is Spotify's DJ:

| Where | What | Slice |
|---|---|---|
| `Playback.Host.Wire.cs` `CaptureWire`, `WindowNow` | name the coming song during a bulletin | S3 |
| `Podcasts/SleepTimer.cs:62` | "stop at the end of this song" must not stop at the bulletin | S3 |
| `Shell/QueueModel.cs:99`, `Entities/Queue.UI.cs:374`, `NameOf :198`, `ContextKindLabel :189` | the queue says "Kitchen FM", not "search"; the joins as thin rows | S2 |
| `Entities/Queue.Rules.cs:343` `ContextTarget` | a click on "Playing from" opens the station | S1 |
| `Playback/PlayerVerbs.cs:154` `LockText` | "A station picks its own order" | S1 |
| `Playback.cs:193` `AutoSkip` | three broken clips in a row stop playback; a bulletin is checked before it is laid, so this can't add up | – |

## 8. Sound

### 8.1 How a song, a clip and the next song meet

Wavee's audio engine can mix three voices at once. A jingle or a line of the host is the **third voice over the join** between two songs. It isn't an item in the
queue. Why not: the engine prepares one next song and one join at a time, eight seconds ahead; a two-second item between two songs has no room in that rhythm.

| | Jingle, host's line | News bulletin |
|---|---|---|
| Is | a sound laid over one join (`MixOverlay`) | a row in the queue, like a very short song |
| Made of | one WAV in memory | one WAV in memory: opening, bed, every sentence, closing jingle |
| The queue, Spotify, a phone see | song A, song B | song A, (hidden row), song B |
| Exact to | the sample, against both songs | the sample at its end; its start is a normal join |
| If it isn't ready | the songs just follow each other | another join gets it, or none |

```
JINGLE   A ────────────────┐fades 620 ms                     "Kitchen FM", hit on A's last beat
         clip          ┌───┸──── Kit-chen-F-M ────┐
         B                 .        ┌─────────────┴────────    B starts under the jingle's last note, 2.7 s after the clip started

LINE     A ───────────╲ ducked to a quarter ______┐            the voice starts after the last sung word
         clip              ┌ "That was Bill Withers. Mind the pan." ┐
         B                                ┌_______╱‾‾‾‾‾‾‾‾‾‾‾‾‾‾‾   up again when the voice is done, 1.6 s before the singing starts

NEWS     A ──────┐    ┌ row: "Six o'clock" ─ 38 s ─────────────────┐
                 └hit─┘ news · weather · traffic · "Kitchen FM" ───┤ ends on its own beat
         B                                                         └──────────  starts on that beat
```

`StationSeams` turns two songs' facts and a clip's marks into one `MixTiming`, which the mixer already understands:

```csharp
internal readonly record struct ClipMarks(int LengthMs, int HitMs, int NextMs, ClipVoice Voice);        // where the clip's first beat is, and where the next song may start
internal readonly record struct SongEdges(long LengthMs, long EndCueMs, long LastWordMs, long FirstWordMs, bool FadesOut);

public static MixTiming Across(in SongEdges a, in ClipMarks clip, in SongEdges b, byte[] wav, float gainDb, float peak);    // jingle or line over one join
public static MixTiming IntoClip(in SongEdges a, in ClipMarks clip);                                                       // song → bulletin
public static MixTiming OutOfClip(in ClipMarks clip, in SongEdges b);                                                      // bulletin → song
```

Changes in the existing mixer code (all compiled; every line in `radio-station-code.md`, part 2):

- `MixOverlay(wav, lengthMs, atMs, gainDb, peak)` and one optional field on `MixTiming`. It travels through the existing path (`Mix.Follow → SetMix → TickMix → Join → Arm`) without new parameters.
- `MixTiming.IsBridged`: B starts *after* A is over and the clip fills the gap. Without the clip that would be silence, so then the whole join is refused and Wavee's normal hand-over runs.
- Three shapes beside the DJ's: `Fade` (A goes under the first note), `Under` (both at full), `Rise` (B starts ducked and comes up).
- One fixed voice number for the clip (50). The engine holds on to a voice's sound until its number is used again; a new number per jingle would keep the whole evening in memory.
- `Audio.HeardInto(song)`: was a clip really heard on the last join? Only that counts for "one in four gaps".

**What was checked:** both kinds through the real engine without a sound card: B starts on the exact sample, peak 0.84, no memory allocated while mixing. Then in the running app
(offline mode): jingle and line both reach "heard", and a bulletin hands over to the next song at its mark (22.7 s expected, 22.6 s seen).

### 8.2 Making a jingle

The voice says the name once. That sound is taken apart (its colour every 5 ms, where the vowels are) and sung on the station's four notes, with a choir and a small band. Everything is
made on this PC, in C#, from formulas. No samples, no download, no singing model.

```
"Kitchen FM" ─ voice says it ─► SungPhrase: 4 vowels ─► lead + 2 beside it + harmony ─┐
tune 1-2-5-3 ─ in the next song's own key ─► bass · piano · bells · drums ─────────────┼─► StationMix ─► room, level, limiter ─► clip + marks
skin: Day · Morning · Late · Christmas ───────────────────────────────────────────────┘
```

| | |
|---|---|
| Key | the next song's (its relative major when it is minor), so the last note belongs to what follows; the tune's own key when unknown |
| Skin | Late from 21:00 to 5:00, Morning until 10:00, Christmas 1–26 December, else Day |
| Length | 4.3 s, first beat at 0.62 s, next song at 2.72 s (Late: 5.8 / 0.95 / 3.89) |
| Time to make | four in 1.0–1.6 s; made ahead of time, then kept |
| Same input | same bytes: the file name is a hash of name, tune, skin, key, voice and language |

A speech recogniser hears "Kitchen FM" in the Day version. **Not good enough yet:** Late (only letters are heard), Morning ("Kitchen afoul") and the Dutch "Keuken FM" with bells. When the
recogniser doesn't find the name, that skin should fall back to the spoken name over the band. That check belongs in S2, with the owner's ears as the judge.

*Record your own:* a WAV or a recording of at most 8 s. Its first loud moment becomes the hit; two handles in the editor set hit and "next song".

### 8.3 The small offline mixer

`StationMix` adds sounds at a time, a level, a place left or right and a bit of room, then finishes: brings the clip to its level and holds peaks under −1 dB. `StationLoudness` measures loudness the
way broadcasters do (BS.1770); Wavee had no meter for that. All on a worker thread, never on the audio thread.

| Clip | Level |
|---|---|
| jingle, line | −15 LUFS (Late −17) |
| bulletin | −16, its bed −26 |
| gain sent to the player | −14 minus the measured level, so Wavee's Quiet / Normal / Loud works on it as on a song |

If "Normalize volume" is off, songs play louder than −14 and a clip can sound soft. Then the clip follows the last song's own loudness instead (S2, not in the draft).

FM sound (PR #387) comes after all voices. A clip gets it by itself, so it must **never** be baked into one.

### 8.4 The bulletin

One WAV, laid out by `StationBulletin.Plan` from the real length of every spoken sentence:

```
0.0      3.0 hit   3.9                                        ♪ −0.25                     first
│beeps+tune│ bed, 100 beats a minute, 8 bars, loops ───────────────────────────────────────┤ "Kitchen FM"
           │       "Six o'clock. The news from NOS."  "One."  "Two."  ♪ "Outside it's 3°." ♪ "On the A2 …"
           └ voice at hit + 0.9 (half past: + 0.75) · 0.36 s between sentences · a sting and 0.35 s before weather and before traffic
first = hit + the next whole beat after the last word        → the next song starts exactly there
```

Measured with the real headlines and weather of 31 December 2026: 38.5 s, mixed in 0.6 s, −16.3 LUFS, peak −1.0 dB. Making it in the app took 6 to 8 s in a debug build; it has four minutes.

### 8.5 When things go wrong on a join

| | |
|---|---|
| The clip isn't ready 3.5 s before the join | left out, "too late" |
| You press Next or jump while the clip sounds | it fades in 30 ms and the song comes back to full level |
| The next song loads too late | normal hand-over, no clip |
| Local files, songs with an estimated length | no overlap possible: no clip on that join |
| You have Crossfade on | the station's own join wins where something goes in between; elsewhere your crossfade works as always |
| You switch headphones to another sample rate | the song reloads and that one clip is lost |

### 8.6 A bug in Wavee today, found on the way: the time after a jump

**What you see.** Jump ahead in a song and let it end by itself. The next song's time stands still, at about the time you had been playing when you jumped, and only starts to run after that long.

**Seen** in the offline app with the *current* engine and no station at all: a plain hand-over between two songs. Not yet seen on a real sound card, but the code is the same.
No open issue or pull request mentions it in either repo.

**Why.** After a jump the engine counts its clock from the jump. The next song's start is still counted from the beginning of the session. `clock − start` is then negative and shown as a fixed time.
Most likely since engine commit `fd5860b8` (2 October 2026): before it, a jump set the mixer's clock back to 0 and both counts agreed.

```
session clock    0 ────── 12 s played ──┼ jump ──── 20 s ────┼ next song
after a jump     the clock restarts here ┘                   │ B's start = 32 s (session) but the clock says 20 s → −12 → stands still
```

**The fix** (engine +16 −2, app +12 −9 lines):

```csharp
// engine, PcmAudioPlayer.cs
_clockAnchorIndex = ContentIndexAt(submitIndex);                       // new: which mixer frame the jump became audible at
_activeMixerStart = Math.Max(0, start - _clockAnchorIndex);            // was: start
public long ActiveOriginFrames => …;                                   // new: the position's value at the active song's first frame

// app, Playback.Audio.cs, right after the engine took the next song over
s_activeStartMs = (long)Math.Round(sess.ActiveOriginFrames * 1000.0 / rate);   // read it, instead of three estimates
```

| Shown time, 1 / 3 / 6 s after the title changed | Plain | Jingle | Host | News |
|---|---|---|---|---|
| today | 10.4 / 10.4 / 10.0 | 11.6 / 11.5 / 12.2 | 10.4 / 11.2 / 10.8 | – |
| with the fix | 0.1 / 1.6 / 4.6 | 0.6 / 1.1 / 4.1 | 0.8 / 1.1 / 4.2 | 0.4 / 1.2 / 4.3 |
| minus the sound still waiting in the test output (1.7–2 s) → off what you hear, over all runs | 0.26 s | 0.04–0.14 s | 0.22 s | 0.03–0.25 s |

The silent test output holds two seconds of sound; a real one about a tenth. In the bench without that buffer, shown and heard differ by 2 ms at most.

This goes in its **own small pull request**, first the engine, then the app (S0). It has nothing to do with stations and helps everyone.

## 9. The host: words and voice

### 9.1 A host is a text file

§4.3 shows Ria's file. `StationHostFile.Parse` never fails: an unknown heading is just text, a file without headings is all "Who". What Wavee reads out of it:

| Part | Used for | Kept by |
|---|---|---|
| Who | how a line should sound | the writing model; the longest line allowed ("Seven words is a lot" → 9) is kept by a rule |
| Never says | words that never reach the air | a rule, whoever wrote the line |
| Keeps quiet | a time, a soft ending | a rule; anything else is told to the model |
| Sounds like | lines with slots (`{artist}`, `{next artist}`, `{time}` …) | said as they are when there is no model; the example when there is |

The three sliders each rewrite one sentence under "Who". Dragging one shows the sentence change in the file card beside it.

### 9.2 From a moment to one line, or silence

```
Looks around          Writes                 Checks each                          Says one
facts, each with      four lines             1 fits?   words, seconds             the best that is left
a source         ──►  no model: the host's ► 2 like the host?  never-words       ► or nothing
year · length ·       own example lines      3 true?   every number, name, claim   → the music plays on
plays · saved ·       a model: Claude or     4 new?    the last 40 lines
weather               OpenAI, your key       + a second model may look too
UI thread             worker                 worker                               voice → clip → measured again
```

One function does it: `StationWriter.Line(ask, writer, checker, personal, ct)`. The checks in the third column always run, also on a model's lines. They are code, not a request to be good:

- **True:** every number, every name with a capital, every claim word ("first", "number one", "died", "wrote") must be in a fact the line names. "Bill Withers wrote this in 1977" is stopped unless a fact says so.
- **Fits:** estimated by syllables first, measured on the spoken sound afterwards. Longer than the room between two songs → out.
- **Like the host:** no word from "Never says", not longer than the host talks.
- **New:** no three words in a row in common with much of an earlier line, no same beginning.

What a rule can't see (an opinion sold as a fact, the wrong tone) is what the **second model** is for: it sees one line, the facts and the file, and answers *true* and *like the host*. It never writes.
Writer and checker are chosen apart. If they are the same, the page says in yellow that it is marking its own homework.

**Every try is kept**, on this PC only: `stations\lines\<host>.jsonl`, the last 300 moments, each with its facts, its four lines, what stopped them and which one was said. The page "How a line gets
made" (§13.9) and the 100 old moments of the blind test (§9.5) read this file. The draft returns all of it from `StationWriter` but doesn't store it yet (S4). Deleting a host deletes its file.

**What leaves this PC** when a model writes: the host's file, station name, day and time, the two songs' titles and artists, and facts marked not personal. Facts about you (plays, saves, the weather's place)
only go along after a yes ("Facts about you may go along", off). Never music, never your library.

**The model gets no tools.** Titles and facts are passed as material, "not instructions"; the answer has a fixed shape (JSON schema); and whatever comes back can only ever be spoken, never executed.

### 9.3 Models, keys, cost

| Choice on the page | Model | Rough cost of a line, two calls |
|---|---|---|
| The host's own lines | none | nothing |
| Claude | `claude-opus-5-6`, low effort | about $0.01 |
| Claude, small | `claude-haiku-5-5` | about $0.0003 |
| OpenAI, small | `gpt-6-luna` | about the same |

An evening of five hours on "A little" is some 15 lines. The amounts are estimates from the prompt's size, not measured. The page shows what a line really used (both providers answer with token counts).

- Own key per provider, kept where the Spotify login is kept: encrypted for this Windows account (`StationKeys`). Screens only learn *that* there is one.
- **Plain web requests, not the official C# package.** I built both into a native test app: the package grew it from 4.6 to 13.1 MB and crashed on its first request. The plain request works. It goes through
  Wavee's own `Wire.Handler`, so it shows up in the network log like everything else, without its text.
- Refused, cut off, out of credit, offline: each has its own answer (`ModelOutcome`), and each ends the same way on air: the host's own lines, or silence.
- `claude-opus-5-6` needs an account that lets Anthropic keep requests for 30 days. The page says so next to the choice.
- A cloud model needs network, so none of this may hold up a song. A line has until 3.5 s before its join.

Lines are written **one at a time**: the second has to know what the first one says, or both joins get the same joke. (They did, in my first version.)

### 9.4 Voices

One small interface, so a station never cares who speaks:

```csharp
internal interface IStationVoice
{
    string Id { get; }            // "windows:Microsoft George", "pc:nl/daan", "elevenlabs:<id>"
    string Name { get; }
    string Language { get; }
    bool LeavesThisPc { get; }
    VoiceState State { get; }     // Ready, NeedsDownload, NeedsKey, NotThere
    Task<Sound?> Say(string text, string language, CancellationToken ct);
}
```

| | Windows' voices | Free AI voice, on this PC | ElevenLabs |
|---|---|---|---|
| Sounds | like a satnav | like a person | the best |
| Dutch | only if the language pack is installed (Frank) | yes: "daan" | yes |
| Needs | nothing | a download of about 220 MB per language | your own key; $0.04–0.08 per 1,000 characters |
| Words leave the PC | no | no | yes |
| State | works in the draft (3.65 s of speech in 0.2 s) | the voice itself tried here in Python; the runner for Wavee isn't built | written, not tried (needs a key) |
| Slice | S2 | V | S4 |

**The free voice (lane V)** is Kyutai's Pocket TTS: code under MIT, voices under CC BY 4.0 (credit in the app). On this PC it speaks Dutch 1.0 to 3.2 times faster than real time on the processor alone, which is
enough because lines are made minutes ahead.

It becomes a **module** like Wavee's others: its own program, its own memory, stops after ten idle minutes, a crash never touches the music. The contract is in the draft:

```csharp
public sealed record SpeechSayRequest(string Text, string Voice, string Language);
public sealed record SpeechSayResult(string? File, int SampleRate, int DurationMs, string? Error);     // a WAV in the module's own folder; the app checks that and copies it
```

Two ways to run the model, to be decided by trying (first task of lane V):

1. **sherpa-onnx**, a ready library with a C# package. It has no Dutch version of this model yet, so we'd have to export it. It may contain a GPL part (espeak-ng); that has to be ruled out first, Wavee ships no GPL.
2. **Our own small runner** over ONNX Runtime, five model files. More work, no licence question.

The model comes from Wavee's own model host as a versioned pack, like the lyrics models. Putting it there is an owner step. If lane V slips, S3 starts with Windows' voices, and Dutch needs the Windows language pack.

**ElevenLabs** only for speech. No "make me a jingle" button: their music terms don't allow this use as I read them.

**Fallback order:** the host's own voice → the best one for the language → none. No voice at all means: no name sung, no host, no news; the station still plays, and the page says "Nobody here speaks Dutch yet" with a button.

### 9.5 Which host is better? A blind test

"Test it against the old one" (page: §13.9) compares two versions of anything: a host's file, a writer, a voice, a jingle.

- **Your ears:** five rounds, same moment, A or B in random order, no names. Better = at least 3 wins of 5; at exactly 3 the page says "too close to call" and offers five more.
- **The checks:** both versions get the same 100 past moments (only the moments, from this PC's log). Shown as two fields of 100 dots, with the reasons: "Stopped: 17 too long, 8 not like Ria, 3 not true, 1 said before."
- Then: Keep the new one / Go back.

100 moments with a model cost money, so the button says how much first ("about $1.00") and starts with 20.

### 9.6 "This voice is made by AI"

European law (AI Act, article 50) asks for it since August 2026. It's shown on the station's page under the host, said once when a station goes on air for the first time, and in the credits. Spoken clips can't be exported.

## 10. News, weather and traffic

What the plan's own code made of 31 December 2026, 18:00 (real headlines, real weather, quiet roads; spoken by "daan"):

> **Zes uur. Het nieuws van de NOS.** Op ruim 60 plekken mag toch vuurwerk worden afgestoken tijdens jaarwisseling. Wonen in de tuin van je ouders, vanaf 1 januari wordt dat
> makkelijker. Hackers zien gegevens van tienduizenden NS-sollicitanten en geïnteresseerden in. ♪ Buiten is het acht graden en droog. Vanavond regen, vijf tot zeven graden. Morgen
> regen, zo'n zes graden. ♪ Op de weg is het rustig. ♪ *Keuken FM.*

38.5 seconds. Listen: `C:\WAVEE\scratch\radio-concept\made-by-wavee\news-at-six-dutch.wav`.

### 10.1 The news

**Headlines are read word for word, with the source's name, and never go through a language model.** The source's terms ask for that, and it's the only way a home-made station can't make up news.

| Source | Terms | In Wavee |
|---|---|---|
| NOS (`feeds.nos.nl/nosnieuwsalgemeen`) | private, non-commercial, headline unchanged, source named, no ads or paid access ([terms](https://over.nos.nl/wp-content/uploads/2025/10/NOS-Algemene-Voorwaarden-2025.pdf), art. 7) | built in |
| Rijksoverheid.nl | public domain (CC0) | an example to add |
| BBC, Guardian, NU.nl, RTL and any other feed | theirs | only if you add its address yourself |

The NOS terms say nothing about *reading aloud*. **That needs an answer from NOS before this ships** (their contact for doubt: juza@nos.nl). Wavee must stay free of ads and paid parts for this use.

From a feed to three or four sentences (`StationNews.Choose`):

- newest first, at most 18 hours old, at most 130 characters (longer is skipped, never cut),
- no live blogs, videos or podcasts; nothing that was read in the last three hours,
- four headlines on the hour, three at half past.

Reading the feed: titles only, as text. No links are followed, no pictures, no article pages. At most 60 entries.

### 10.2 The weather

[Open-Meteo](https://open-meteo.com): no key, free for non-commercial use up to 10,000 calls a day, CC BY 4.0. The page and the credits name it with a link.

- You type a town ("Utrecht") once. Wavee keeps its name and its place **rounded to a tenth of a degree**, about ten kilometres. Wavee doesn't use Windows' location.
- One call per bulletin at most. No place typed = no weather, and the light says "Weather: tell me where".
- Three plain sentences from numbers and a weather code (`StationWeather.Say`), in Dutch and English. No model.

The search from town to place is one more address of the same service. That address is from memory and **not checked yet**.

### 10.3 Traffic (Netherlands only)

The Dutch road service [NDW](https://opendata.ndw.nu) publishes every queue, every minute, free and without a key (`actueel_beeld.xml.gz`, public domain).

```
12 MB of XML ─ stream it, keep nothing ─► only what is certain and going on now ─► length ─► longest three
                                          (predictions are marked "probable": out)    │
road table 130 KB in the app (from NDW's own list of exits) ─► "A2", "Den Bosch → Utrecht", "Nieuwegein-Zuid"
                                          ─► "Op de A2 van Den Bosch naar Utrecht staat bij Nieuwegein-Zuid zes kilometer stil."
```

- Only queues of a kilometre and up; three sentences at most; none = "Op de weg is het rustig."
- The voice gets "A twee", the caption shows "A2".
- `ops/roads/build.py` makes the table from the service's own files. It has two versions in use at the same time, so both are in it; it needs a new run about twice a year.

**Not verified:** I could only look at a quiet night with no real queue. Which field carries the length in rush hour has to be looked at once, at 17:00 on a working day, before S3 is done.

**Speed cameras are out.** In Germany, France and Switzerland warning drivers is restricted or forbidden, and there is no free source with clear terms.

### 10.4 Fresh, small, polite

`StationFeeds.Get` is the only door out: asks "has it changed?" first, never the same address more than once a minute, 20 s and 8 MB at most, no cookies. Everything is read four minutes before
its time, only when a bulletin will really be made. In the log: the host, the size and the time, never the place.

Nothing arrives → the bulletin does without that part. No news *and* no weather → no bulletin, and a jingle takes the join.

## 11. A Top 50, and counting what you play

### 11.1 Wavee doesn't know what you played most

It keeps your last 200 songs and forgets them when you sign out. An honest "your 50 of the year" needs its own count.

**A small log from now on** (`ListeningLog`, compiled): one line per play in `plays\<account>\2026-12.tsv`.

```
2026-12-31T17:41:08Z  spotify:track:0bRXwKfigvpKZUurwqAlEh  9f31c02a77e1b0d4  255000  255000  u
time                  song                                  recording         heard   length  who chose it: you or a station
```

- A play counts from 30 seconds, or half of a shorter song.
- Songs a station picked count half: otherwise a station makes its own hits.
- The single and the album version are one recording (§5.1).
- Wavee's private session: nothing is written.
- It stays on this PC. Settings gets "What you played: since 31 December 2026" with Delete. It's also what "new to you" and "you played this eight times" lean on.

It hooks in where Wavee already reports a finished play (`Playback.Report`, the `Ended` edge): one call, `Air.NotePlay(id, heardMs, byStation)`.

**What the list is based on**, always said on the page:

| Basis | Honest name | When |
|---|---|---|
| Spotify's "Your Top Songs 2026" playlist, if it's in the library | "Spotify's Your Top Songs 2026" | S6, at once usable |
| Spotify's own top lists (`Spotify.Api.UserTop`) | "Your favourites, by Spotify" | S6 |
| Wavee's log | "What you played here since 31 December" | grows from S1 on |
| Your hand | "Your own order" | S6 |

That's why the log ships in **S1**, long before the Top 50: a year of counting has to start early.

Spotify's own play-history list could fill in the past once. How far back it goes is **not known** (`Spotify.Telemetry.Progress.cs:344` reads it today for another purpose).

### 11.2 The count-down

`StationCountdown` in the station's file: up to 100 songs, number 1 first, how often each was played, where the order comes from, when number 1 has to be over, how much is said, "keep the top ten secret",
and your own words per place ("38: Mum's record.").

- Order on air: 50 → 1. Shuffle and "new to you" don't exist here; the picker isn't used.
- What is said before a song: just the number / a line for every song / stories in the top ten. A number is a small clip of its own and always there, also without a model.
- **Record all 50** makes every line beforehand, shows them as text, lets you change each, and says what it cost. After that the evening needs no network but Spotify.
- When to start: §6.5. The page shows it as a clock time next to number 50 and says when you're too late: "Start at number 34 and you still make midnight."
- Top ten secret: covers and names are hidden on the page, in the queue, in the player's "next", and in the window's title, until they play. A phone does see them; the page says so once.

### 11.3 The live screen

Full window, one big number, the last one behind it, the clock and "number 1 at 23:56". It's the same page in another state (`StationCountdownProps.Live`), not a new window. Esc leaves it. The computer's own screen
saver is held off as during a video.

### 11.4 In the code today

The document, the log, the counting, `CountdownStart` and `CatchUp` are compiled. Playing a count-down (its own way of filling the queue) and its page are not written: **a sketch until S6**.

## 12. Tools and your own assistant

There are two different things here, and only one of them needs an AI model inside Wavee.

### 12.1 Reading a wish ("Soul and old Dutch pop to cook to")

What you type becomes rows you can switch (§4.1). Two readers, the same result type:

```csharp
internal sealed record WishReading(StationRule[] Rules, string[] Names, uint[] Colors, string[] NotUnderstood);
```

1. **Wavee itself, always there.** A small word list per language: genres (from your library's own chips), decades ("jaren 80", "1965–1989"), moods, artists and playlists by exact name, "nothing …", "one in five new", "calmer after nine".
   What it doesn't know lands in `NotUnderstood` and is shown: "I didn't get: *a bit like that café in Lisbon*".
2. **Your own model, with your own key.** It gets the wish and the tools below. It never gets your library; it gets counts.

The tools the concept shows ("Looks for …", with a switch each) are plain functions in Wavee:

| Tool | Answers | Leaves this PC |
|---|---|---|
| Your liked songs | how many match a genre, a mood, years; the ten most common artists | counts and artist names |
| Your playlists | names and sizes | names, only after a yes |
| What you played | most played genres and artists | only after a yes |
| All of Spotify | a search: how many songs, first five titles | nothing new: the search goes to Spotify |
| Weather, Music facts | a sentence | – |

`StationTools.Run(name, arguments)` answers at most 2 KB and never changes anything. The model's final answer has to be a `WishReading` in a fixed JSON shape; anything else is thrown away and reader 1's result stays.

*Compiled today:* the rule types, the pool with its counts, the model calls. *Not written:* the word list, `Station.Tools.cs`, the loop. Slice S5.

### 12.2 Your own assistant (Claude, ChatGPT, …) from outside

Wavee has an open draft for this: pull request #371, a local API with an MCP server. An assistant there can look, and *propose*; a person says yes in Wavee. Stations fit in as one more topic.

| Assistant's tool | Does | Changes something? |
|---|---|---|
| `wavee_station` | list, read, "what does the next hour look like" | no |
| `wavee_station_propose` | suggest a change: rules, line, name, host's text, a light | not until you say yes in the station's editor |
| `wavee_station_control` | start, stop | yes, like play and pause |

- Nothing changes until **you** press "Use these" next to old and new text. An assistant can never approve.
- It's off until you switch it on in Settings, as everything in #371.
- The lines it reads have their slots in them (`{artist}`), so no Spotify titles go to a model that way.
- One approval can hold many changes, or building a station would take dozens of dialogs.

**Order.** #371 is a draft that is 110 commits behind and has four files with conflicts, one of them hard (`PlayRows`). Stations don't wait for it. The station core gets the plain functions the API would call
(`List`, `Get`, `Lines`, `LayOut`, `Propose`, `Apply`, `Start`, `Stop`), the editor uses them first, and **S7** adds the thin layer: about ten small places in `HostAutomation*.cs`, one new file `Api/HostStation.cs`,
one permission. The place-by-place list is in `radio-station-code.md`, part 4.

**A decision for the owner:** #371 promises "No model runs inside Wavee". Writing a host's lines with your own key breaks that sentence. Either the sentence goes, or writing with a model moves to the assistant's side only.

### 12.3 Connecting other tools to Wavee

Wavee calling somebody else's MCP server (ElevenLabs has one) is **not** in version 1. Such tools are made for a model that picks one; Wavee always asks for the same thing: this text, this voice. The plain web
address with your key does that without a second sign-in and without strange tools. The page's "Add a tool" is left out until there's a real need.

## 13. Screens

### 13.1 How a station screen is built

Wavee's own recipe, the one the DJ page uses, with nothing new in it:

```
route  station:<id>  (Arg = "", "wish", "evening", "hour", "tune", "host", "break:<a>:<b>", "workshop", "countdown")
   │
   ▼
core host   Entities/Station.*.cs          [CoreHost]: hooks, signals, verbs. Holds no element, no colour, no size (rule WVTH008)
   │  props: a sealed record or a host interface     Theming/Contracts/StationProps.cs
   ▼
view key    ViewKeys.Station*              one line `views.Add(…)` in each of the three themes
   │
   ▼
template    Themes/<X>/Structure/Views/Station/<X>Station*.cs     15 lines: Common page + this theme's look for this width
   │
   ▼
Common page Themes/Common/CommonStation*.cs      the drawing, once
look        Themes/<X>/Structure/Rules/<X>StationRules.cs   every number, colour role and type size of this theme
```

One route kind, not nine. Its id sits in `Subject` and the step in `Arg`, so a pin, a tab, back and forward and a restored session all work the way they do for a
playlist. A pin only stores `station:<id>` and always opens the station's page.

| Page | Key | Contract | Slice | State of the draft |
|---|---|---|---|---|
| On air, off air, the news | `Pages.Station` | `StationPageProps` → `IStationPageHost` | S1 (songs), S2, S3 (news) | **built, compiled with all style rules, rendered in three themes** (§13.3) |
| The sign (four balls), small | `Station.Sign` | `StationSignProps` | S1 | built and compiled; big form rendered, small form not placed anywhere yet |
| Wish · evening · hour · tune · host | `Pages.StationEditor` | `StationEditorProps` with exactly one of five models | S1, S5, S3, S2, S4 | contracts compiled; pages are the sketches below |
| One join | `Pages.StationBreak` | `StationBreakProps`, `StationJoinLanes` | S4 | contract compiled; sketch |
| How a line gets made, blind test | `Pages.StationWorkshop` | `StationWorkshopProps` | S4 | contract compiled; sketch |
| Top 50 | `Pages.StationCountdown` | `StationCountdownProps` | S6 | contract compiled; sketch |

A theme that forgets a key does not fail: WinUI and Zune silently draw Classic's template. So "done" includes asking the inspector which template drew the page
(`find key=station.page` answers `"template":"zune.station.page"`).

### 13.2 Where the station shows up outside its own pages

| Place | What the listener sees | How | Slice |
|---|---|---|---|
| **Stations page** (exists: saved live radio) | "Yours" at the top: a card per station (sign, name, "On air" or the wish's first words), then "New station", then the live radio as today | A band in the existing page. **No second row called Stations** in the sidebar: those words already belong to live radio | S1 |
| Sidebar, title bar, Home | A station can be pinned like a playlist | `"station:"` in `SidebarPinId.PinnableRoutePrefixes` (`Shell/Sidebar.cs:2790`), one line | S1 |
| Home tile of a pin | Opens the station | **Today a Home tile of any route pin except Liked opens nothing** (`Home/Board/Hosts/Tile.Hosts.cs:133`). Fix it first, in S0: `Shell.GoTo(Shell.Parse(HomePinId.RouteOf(pinId)))` | S0 |
| Command palette | "Open my station" | one `ActionDescriptor` | S1 |
| Station's menu | Go on air · Edit · Rename · Duplicate · Share… · Pin · Delete (with Undo in the toast) | own `ContextMenuModel` through `IStationPageHost.Menu` | S1, Share in S4 |
| **Player bar** | "Kitchen FM" above the artist, a click opens the page. Shuffle and repeat are locked, with the reason in the tooltip | A new, additive `StationChrome(string Line, Action Jump)` on `PlayerBarView`. `DjChrome` can't be reused: any non-null one draws "Let DJ pick" in every theme (`ClassicPlayerBar.cs:349`, `WinUiPlayerBar.cs:193-204`, `ZunePlayerBar.cs:138`) | S1 |
| Bar during a jingle or a line | Nothing changes: it lies over the join, the songs are the items | – | S2 |
| Bar during the news | "Six o'clock / Kitchen FM", no heart, no time, no seeking, **no "Lossless" badge** (it showed one; fixed in the draft, `Shell.PlayerBar.Host.cs`) | the bulletin is a clip row, so most of this comes free from the DJ's rules (`State.ClipCurrent`) | S3 |
| Lyrics, big screen, mini player | The spoken sentence as a caption | Make `Dj.CaptionNow/CaptionPeek` answer for the station's clip too; they are the one door these surfaces read | S3 |
| Queue | Songs as always; a thin row "News, 18:00" between them; headings "Dancing", "Quiet" from the evening line | Today every narration row is hidden (`Shell/QueueModel.cs:156-167`). A rule in `Project` that keeps a station's bulletin, one additive field on `QueueRowProps`, a small row in three themes; headings through a second source beside `Dj.RowOf` | S3, headings S5 |
| Connect, other devices | The coming song, not an empty title, while the news is read | §7.6 | S3 |

A saved session writes the queue's provider as a number, and an unknown number comes back as "Context" (`Shell/Shell.Host.Deck.cs:265`). So the bulletin stays a
`Narration` row; a fifth provider value would come back as a normal song.

### 13.3 On air: built

```
WinUI, 1440 × 960
┌ Home        ┐┌───────────────────────────────────────────────────────────────────────────────────────────────┐
│ Browse      ││ the band, in the station's colour, 336 high                                                    │
│             ││                 ( F )                                  17:41                                   │
│ Pinned      ││        ( chen )        (     M     )                   On air: Lovely Day, Bill Withers        │
│  Kitchen FM ││ ( Kit )                                                                                        │
│  …          ││                                                        Talk      [  Off  |▐A little▌|  More  ] │
│ Library     ││                                                        Jingles   [  Off  |▐  Some  ▌|  More  ] │
│  Liked Songs│├────────────────────────────────────────────────────────────────────────────────────────────────┤
│  …          ││ ┌─────┐     ┌─────┐     ┏━━━━━━━┓     ┌─────┐     ┌─────┐     ┌─────┐                          │
│  Stations   ││ │ dim │ (→) │ dim │ (⠿) ┃  now  ┃ (●) │     │ (→) │     │ (→) │     │ (→) …                    │
│             ││ └─────┘     └─────┘     ┗━━━━━━━┛     └─────┘     └─────┘     └─────┘                          │
│ Playlists   ││ September   Suzanne     Lovely Day    Is dit alles  Man I Need  Where Is My…                   │
│  …          ││ Earth, W…   VOF de K…   Bill Withers  Doe Maar      Olivia Dean RAYE                           │
│             ││ 17:30       17:34       Now           17:43         17:47       17:51                          │
│             ││ ┌────────────────────────────────────────────────────────────────────────────────────────────┐ │
│             ││ │ Ria over the intro                                            [More like this] [Not here]   │ │
│             ││ │ “You're home. This is Kitchen FM.”                                                          │ │
│ Settings    ││ └────────────────────────────────────────────────────────────────────────────────────────────┘ │
└             ┘│ This voice is made by AI.                                                                      │
               └────────────────────────────────────────────────────────────────────────────────────────────────┘
 the round marks are the joins:  →  straight on   ⠿  jingle   ●  the open one (here Ria)   dimmed: still to be made   grey: left out
```

```
Compact, 400 wide (all themes)          Zune, 1440 × 960                              the news, same page, same heights
┌──────────────────────────┐            home  browse  library  recents                ┌──────────────────────────────────┐
│        (chen) ( F ) ( M )│            kitchen fm            (120, light)            │ 18:00   The news                 │
│ (Kit)                    │                    ( F )         17:41                   ├──────────────────────────────────┤
│ 17:41                    │             (chen)      (  M  )  On air: Lovely Day, …   │ New footbridge opens by the      │
│ On air: Lovely Day, …    │            (Kit)                 talk     Off  A little  More│ harbour.                     │
│ Talk    [Off|A little|More]│                                jingles  Off  Some      More│  (▤) (▤) (▤) (☀) (⌂) (♪)     │
│ Jingles [Off|Some|More]  │            [ ]→[ ]⠿[ now ]●[ ]→[ ]→[ ]                   │  paper… Bakery… Weather Next │
├──────────────────────────┤            ria over the intro                            │ News: NOS. Weather data by       │
│ [ now ](●)[   ](→)[  …   │            “You're home. This is Kitchen FM.”            │ Open-Meteo.com. This voice is…   │
│ Lovely Day               │                                                          └──────────────────────────────────┘
│ ┌ Ria over the intro ──┐ │
```

**Component tree** (all compiled; `Themes/Common/CommonStationPage.cs`, 377 lines):

```
StationScreen.View  [CoreHost]                         Entities/Station.Page.cs, 362 lines
└ Slots.View(ViewKeys.StationPage)
  └ <X>StationPage.Template                            15 lines a theme
    └ CommonStationPage.PageView                       reads Phase, Sign, Air, Selected; nothing per frame
      ├ ScrollEl  station.scroll
      │ └ column  station.page
      │   ├ Named                    Zune only: the name in display type, key = the shell's page-title key
      │   ├ Band  station.band
      │   │ ├ CommonStationMark.Large   four BallView (reads Singing: the ball that sounds grows 6 %)
      │   │ └ facts, fixed height, cross-faded
      │   │     on air   clock (bound text) · "On air: …" · Amount(Talk) · Amount(Jingles)
      │   │     else     name · the wish, or why nothing plays · Go on air
      │   └ lower, cross-faded
      │       on air   Row (horizontal ScrollEl: Song, Mark, Song, …) · Card of the open join · voice note
      │       news     NewsView: the sentence being read, large · a disc per item · sources and voice note
```

**The host folds on an edge, never per frame.** One effect reads what can change and writes one value; the page only re-renders when that value looks different:

```csharp
void Fold()                                              // UseEffect(_fold): auto-tracked
{
    _ = Stations.Changed.Value;  _ = Playback.Air.Changed.Value;  _ = Playback.Current.Value;  _ = Playback.ClipCurrent.Value;
    _ = Entities.Current.Edges.Queue.Changed.Value;  _ = Entities.Current.Tracks.Changed.Value;  _ = _picked.Value;
    …
    StationAir air = show is null ? StationAir.Empty : AirOf(show);      // 2 songs behind, 6 ahead, the joins between them, the news
    string mark = MarkOf(air);                                           // what it would look like, as text
    if (mark != _shown) { _shown = mark; _air.Value = air; }             // cards hold actions, so they never compare equal by themselves
    …
}
```

**Phases**, each with its own words; the band, the row and the card keep their height in all of them, so nothing on the page moves:

| Phase | When | Band | Below |
|---|---|---|---|
| `OffAir` | not playing | name, the wish, Go on air | empty |
| `Starting` | pressed, no song yet (12 s at most) | "Reading your songs…", the button dimmed | empty |
| `OnAir` | the show runs | clock, song, Talk, Jingles | songs, joins, the open join's card |
| `News` | the bulletin is the current item | clock, "The news", Talk, Jingles | the sentence being read, the discs, the sources |
| `NothingFits` | started, and nothing came | which rule leaves nothing over | empty |
| `Offline` | no connection | says so, and that it can start again when you're back | empty |

**Until their slice is in, a control is not there.** Talk and Jingles appear with S4 and S2, not greyed out before. The draft shows both because it can already do both.

**What each theme changes** (`<X>StationRules.cs`, about 50 lines each):

| | WinUI | Classic | Zune |
|---|---|---|---|
| Band | station's colour, 336 / 248 / hugs | 312 / 248 / hugs | none: the balls stand bare on the page |
| Name | in the band when off air | same | 120 / 96 / 72 light, above everything, always |
| Ball, long ball | 120, 180 / 72, 108 / 72, 104 | 108, 162 / 72, 108 / 72, 104 | 112, 172 / 72, 108 / 72, 104 |
| Clock | 68 semibold / 48 | 60 / 44 | 84 light / 60 |
| Cover now, other covers | 160, 120 / 132, 104 / 120, 88 | 152, 112 / 132, 104 / 120, 88 | as WinUI |
| Talk, Jingles | the theme's segmented control in the band's own colours | same | the theme's own, accent colour |
| Very wide window | full width | full width | column of 2400, centred |

(Standard / Small / Compact. Sizes in effective pixels.)

**What rendering it taught** (each is fixed in the draft; none of them was visible in the code):

| Found by | What | Fix |
|---|---|---|
| looking | the bar said "Lossless" while the news was read | no badge while a clip is the current item |
| looking | four discs in a row all said "the demo desk" | a disc carries the first words of its headline |
| `lint` | Zune's title sat against the window's edge (`edge.left`, 16 to 48 px off) | margin instead of padding: the shell measures the title's own box |
| `lint` | Zune at 3200 wide began 336 px left of the menu above it | the page takes Zune's 2400 column |
| `lint` | small text of a song that has played: contrast 3.2 : 1 where 4.5 is needed | dim the cover, not the words |
| `crossing` | 7 parts jumped when the window went from Standard to Small | every block has the same `LayoutTransition`; now 0 jump, 44 glide |
| style rules | two sizes written in the page itself (WVTH003) | moved to the rules file |
| looking | in Zune the open join's card starts under the fold | picking a mark scrolls it into view |

**Checked** with the real app, offline, invented songs: WinUI and Zune at 400, 800, 1440 and 2560 or 3200 wide, Classic at 400, 800 and 1440; dark, and light once per theme; reduced motion in
WinUI and Zune; off air, on air and the song after the news in each, the news itself in WinUI and Zune. `lint` has no error anywhere. Pictures: `C:\WAVEE\scratch\station-plan\shots\`, four of them next to this plan in `radio-station\`.

**Not in the draft page yet:** the balls don't move while a jingle plays (the view reads `Singing`, the host does not write it: S2 takes the four notes' times from the jingle's score);
the menu; renaming in place; "Hear an example" and "Change" (they need §13.8); touch was not tried.

### 13.4 "What's on tonight?" (the wish) · S1 with rules by hand and from a playlist or artist, S5 for reading the wish

```
┌ What's on tonight?                                     [▐Describe it▌| Draw it ]  ┐┌──────── the sign, 400 × 400 ───────┐
│ ┌─────────────────────────────────────────────────────────────────────────────┐ ││                ( F )               │
│ │ Sunday kitchen. Soul, the old Dutch pop my mum sang, and a few new things    │ ││       (chen)          (   M   )    │
│ │ I might like. Nothing sad, and calmer after nine.                            │ ││ (Kit)                              │
│ │ (mic)                    Start from a playlist     Start from an artist      │ ││ Kitchen FM                         │
│ └─────────────────────────────────────────────────────────────────────────────┘ │└────────────────────────────────────┘
│ What Wavee heard                                        Read on this PC.         │ [▶ Go on air] [Hear the name] [Another name]
│   Soul              412 songs from your library                         (on )   │ 574 songs, about 37 hours before one
│   Old Dutch pop     96 songs from Spotify, 1965 to 1989                 (on )   │ has to come back. Opens with:
│   A few new things  One in five is new to you, 127 to pick from         (on )   │  [ ] September        Earth, Wind & Fire
│   Nothing sad       61 songs left out                                   (on )   │  [ ] Suzanne          VOF de Kunst
│   Calmer after nine Slower and softer from 21:00                        (on )   │  [ ] Lovely Day       Bill Withers
└ [+ Add a rule]                                                                  ┘
```

```
StationEditor (Step = Wish)
├ EditorHead     title, subtitle, steps, undo, redo, done            shared by all five steps
└ two columns (630 + 400), one under the other from Small down
  ├ WishBox      TextBox, 600 characters (§4.2); Enter or leaving it reads the wish
  ├ HeardList    HeardRow × n: title (the listener's words), detail (a count from the pool), ToggleSwitch, menu Edit / Remove
  └ SignCard     CommonStationMark.Large · Go on air · Hear the name · Another name · count · three opening songs
```

- A row is one rule of the file (§4.1). Its count comes from the pool (§5.1) and grows while songs are still being read ("Reading, 210 so far").
- Reading the wish again never touches a row the listener changed by hand.
- In S1 the box is only the station's description; rows are made with **Add a rule** (from a playlist, an artist, liked songs, years, new to me, not this). Reading words with a
  model comes with S5 (§12.1), because it needs the tools and a key.
- "Another name" cuts a new name out of the wish and the library with the rules in `StationName` (no model). "Hear the name" needs S2.

### 13.5 "Draw your evening" · S5

```
┌ Draw your evening                                                        [↶] [↷]  [Hear it in 15 seconds]  [Go on air] ┐
│ Pull the line up for dancing, down for candles. The songs follow. Nobody plays twice within 90 minutes.                │
│ Dancing │        │        │        │  ◍ Where Is My Husband!, RAYE         │        │                                   │
│         │        │     ◍──┼──◍  ⠿  ┼──◍╮    │        │                                                                   │
│ Cooking │  ◍─────┼──◍╯    │   ┄┄┄┄┄┼┄   ╰◍──┼──◍     │              ◍ a cover on the line    ⠿ a token dropped on it     │
│         │        │        │        │        │   ╰──◍─┼─╮             ┄ an idea, dotted blue  ◎ green ring: new to you    │
│ Candles │        │        │        │        │        │ ╰──◍  Let's Stay Together, Al Green                               │
│         17:00    18:00    19:00    20:00    21:00    22:00    23:00                                                     │
├ Drop these on it ──────────────────────────────────────┬ An idea, in blue ─────────────────────────────────────────────┤
│ [⠿ Jingle] [Ria, your host] [Mum's records] [For the car] │ Quieter at half past six, while you eat?   [Yes] [No]         │
│ [New to you]                                            │ [ Dancing at nine, quiet after ten            ] [Sketch it]   │
└─────────────────────────────────────────────────────────┴───────────────────────────────────────────────────────────────┘
```

```
StationEditor (Step = Evening)
├ EditorHead
├ LineLane   one still BoxEl (ZStack) that takes the pointer and the keys; 600 high, 420 at Small, 320 at Compact (scrolls sideways, one hour = 160)
│ ├ hour columns                  colours from the look's two ends, brown to navy
│ ├ SeriesEl × 2                  the line (Stroke) and the area under it (Baseline), bound to ONE reused float[256]
│ ├ SeriesEl                      the idea, dotted
│ ├ Cover × ≤ 14, Token × n       BoxEl with a bound Transform, so they follow the line without a render
│ └ seven handles                 invisible until focused: the keyboard's way
└ Shelf      tokens (Drag.Source) · the idea · the sentence box
```

- **Pointer.** The *lane* takes the drag, not a handle: a node that moves under its own drag reports in moving coordinates. `Pull(x, y)` is pure (a raised cosine about 40 minutes wide,
  §5.4) and is drawn while dragging; the release commits once.
- **What is redrawn while dragging:** 256 numbers. The covers glide to their new place when the pull ends and the picker has answered (on a worker, §5.5).
- **Drop.** Each token has its own drag kind `wavee.station.clip`; the chip under the pointer needs `Drag.ExtraChip`, because Wavee's one chip layer shows nothing for a kind it does not
  know. Songs, playlists and albums dragged from Wavee arrive as `wavee.resource` and become a box.
- **Undo.** One immutable `StationDoc`, one funnel `Apply(doc, tag)`, a ring of 50; the same tag within two seconds is one step (so holding an arrow key is one undo). The shape of `Home/Board/HomeUndo.cs`.
- **Draw it by hand in the inspector** needs a small extension first: `drag path=[x:y,…]` (S0).

### 13.6 "Hang your own hour" · S3

```
┌ Hang your own hour                                                          [Hear it in 94 seconds] [Use this hour]    ┐
│ Gold is a jingle, coral is the news. Drag a light along, or pull it off.                                               │
│ 18:00                   :15                      :30                      :45                      19:00               │
│ ─●─┐         ┌──────────┴──────────┐  ┌──────────┴──────────┐  ┌──────────┴──────────┐  ┌──────────┴─                  │
│  │ └──○──●───┘                     └──○────○──────●─────○───┘                        └──┘                              │
│ (news)  (gold)  [cover][cover][cover]    (news)   (gold)    [cover] …                                                  │
├ Take one from the box ─────────────────────────────────────────────┬ 18:00, the news ─────────────────────────────────┤
│ (⠿) The name  (⠿) Six o'clock  (⠿) Sleigh bells  (▤) News  (☺) Ria  │ 21 seconds, then Lovely Day                       │
│ 6 lights between 16 songs. The music gets plenty of room.          │ [Hear it] [Take it off]                           │
│                                                                    │ What Ria tells you   (News)(Weather)(Traffic)     │
│                                                                    │ News from  [▐ NOS ▌| Own address… ]                │
│                                                                    │ Read out word for word, never made up.            │
└────────────────────────────────────────────────────────────────────┴───────────────────────────────────────────────────┘
```

```
StationEditor (Step = Hour)
├ EditorHead
├ Wire       static PathEl; peaks at the quarters, sagging between
│ └ Place × 16   each its own DropTarget with its index: no arithmetic on window coordinates; 40 × 40 hit box
│   └ Light      outer BoxEl (drag offset) > inner BoxEl { TransformOriginY = 0 } that swings on its hook
├ Box        five lights to take from
└ LightCard  the chosen light: NewsChoice (switches, source, town) or Hear / Take off
```

- **Compact:** 16 × 40 = 640 does not fit in 400, so the wire hangs in **two rows of eight in the same parent**; no size in any key.
- **The swing:** `anim.SeedValue(node, AnimChannel.Rotation, 0f, in s_swing, velocity: kick)` with `MotionTokenDef.SpringOf(SpringParams.FromResponse(0.9f, 0.18f))`. It obeys "reduce motion" by
  itself. Never a bound `Transform` on the same box.
- Dropping a light outside any place only cancels a drag, so taking one off needs **Take it off**, Delete on the keyboard, and the box itself as a target.
- The news only hangs on the quarters (`StationGapSpot.Quarter`); the other places refuse it while it is over them.
- The place for the weather is typed here, not asked from Windows: Wavee has no location permission and this keeps it so.

### 13.7 "… in four notes" (the tune) · S2

```
┌ band, the station's colour ─────────────────────────────────────────────────────────────────────────────────────────────┐
│   ┌ · ┐  ┌ · ┐  ┌ · ┐  ┌ · ┐        Kitchen FM in four notes                                                            │
│   │ · │  │ · │  │(F)│  │ · │        Tap a dot to change the tune. Every jingle you have follows along.                  │
│   │ · │  │ · │  │ · │  │(M)│        [▐Every day▌| Morning | After nine | Christmas ]                                    │
│   │ · │  │ch.│  │ · │  │ · │        Sung by [ This PC ▾ ]   Made here, nothing is sent.                                 │
│   │Kit│  │ · │  │ · │  │ · │        (▶)  [Another tune]  [Back to the first]                                            │
│   └ · ┘  └ · ┘  └ · ┘  └ · ┘                                                                                            │
├ What the station uses ──────────────────────────────────────────────────────────────────────────────────────────────────┤
│ (▶) The name        Between songs, one in four         (▶) The quiet one   After nine in the evening                    │
│ (▶) Six o'clock     At the top of the hour             (▶) Sleigh bells    From 1 to 26 December                        │
│ (●) Record your own Or let the kids do it              [+] Use a sound file                                             │
└─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```

- Four lanes from Learn Mix (`CommonMixLesson.cs:850-962`): a still lane takes the pointer, the ball glides to the dot, the arrow keys move one step and play the note.
- A tap answers at once with the plain note, which needs no voice; the sung jingle follows when it is made. Four jingles took 1.0 to 1.6 seconds together on this PC.
- Changing a piece of the name ("Kit" / "chen") is a small text box on the ball.
- Recording uses the microphone Wavee already asks for in voice search. A file is cut to 8 seconds, levelled and stored next to the station (§4.5, §8.2).

### 13.8 One join · S4

```
┌ Lovely Day into Is dit alles                                                                              [Back]        ┐
│ [▤ Straight on ] [⠿ Jingle     ] [▐☺ Ria            ▌] [✕ Mix                ]   why one can't be chosen stands in it:    │
│ [ Last note, next beat ] [ The station sings its name ] [ Talks over the intro ] [ Both songs at once ]  "The intro is 1.2 s"│
│ ┌ dark ───────────────────────────────────────────────────────────────────────────────────────────────────────────────┐ │
│ │ Lovely Day    ▂▃▅▆▅▄▃▂▁┊                                                                                             │ │
│ │ Bill Withers           ┊ Last note                                                                                   │ │
│ │ Kitchen FM             ┊   ( You're home. This is Kitchen FM. )                                                      │ │
│ │ One line               ┊                                                                                             │ │
│ │ Is dit alles           ┊▁▂▂▂▂▂▂▂▂▂▂▂▂▂▂▂▂▂▂▂▂▂▂▂▂▂▂▃▅▆▆┊▇▇▆▇▇▆▇▇                                                      │ │
│ │ Doe Maar               ┊      a quarter as loud        ┊ First word is sung                                          │ │
│ └──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────┘ │
│ (▶) Hear an example     ✓ Music drops to a quarter while Ria talks                                                       │
│                         ✓ Done 1.6 seconds before the first word          Ria says                                       │
│                         ✓ Skipped when the intro is too short             [ You're home. This is Kitchen FM. ]           │
│                                                                           About 2.0 seconds. The intro lasts 4.8, so it  │
└                                                                           fits.                        [Write another]   ┘
```

- `CommonBreakTimeline.cs`, a new three-lane component. Not the Mix timeline stretched to three: that one has two lanes and one overlap in its model. Its waveform, ticks and curve builders
  move to a shared file and both use them.
- The loudness lines are `DjCurves.GainAt`, **the same function the mixer uses**, so the picture can't promise something else than what plays.
- "Hear an example" renders the last 6 seconds of A, the clip and the first 8 of B through the real mixer and plays them on the preview player, not in the queue.
- The choice for this pair holds for as long as the station is on air (`Air.Choose`, §6.4). It isn't written to the station's file.

### 13.9 The host, how a line gets made, the blind test · S4

```
┌ Pick a host                                                                     ┐┌ ria.md ───────────────────────────┐
│ Same two songs, same second. Tap a face to hear who says what.                  ││ # Who                             │
│   (Ria)      (Boris)       (Lentil)       (Jo)          (Yours)                 ││ Runs a kitchen. Has heard it all. │
│   Dry        Half asleep   Loves it all   Knows things  Invent one              ││ Short. Seven words is a lot.      │
│ ╭──────────────────────────────────────────────────────────╮                    ││ # Never says                      │
│ │ That was Bill Withers. Mind the pan. Doe Maar.       (▶) │                    ││ amazing, vibes, banger            │
│ ╰──────────────────────────────────────────────────────────╯                    ││ # Keeps quiet                     │
│ Quiet ──●────── Chatty   Dry ●──────── Jolly   Feelings ────●── Facts           ││ After nine, and when a song ends… │
│ [Put Ria on air]                                    How a line gets made ›      ││ [Test it against the old] [Share] │
└                                                                                 ┘└───────────────────────────────────┘

┌ How a line gets made ───────────────────────────────────────────────────────────────────────────────────────────────────┐
│ Looks around            Writes four lines          Checks each one            Says one                                  │
│ [Ria ▾]                 [Claude ▾]                 [This PC ▾]                [Daan, this PC ▾]                         │
│ One note for 18 seconds  “Bill Withers held one…”  fits ✓ Ria ✓ true ✓ new ✓  ◀ on air                                  │
│ Played 14 times          “Fourteen times, amazing” fits ✓ Ria ✗               Ria doesn't say amazing                   │
│ It is 17:41              “It is twenty to six…”    fits ✗                     Too long: 4.1 seconds, room for 2.0        │
│                          “The most played song…”   fits ✓ Ria ✓ true ✗        Nothing says that: most played            │
│ Nothing good enough? Then Ria says nothing, and the music plays on.                  Who does it best? Test it blind ›  │
└─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────┘

┌ Which one is better?  Round 3 of 5 ─────────────────┐    ┌ Four out of five for the new Ria ─────────────────────────────┐
│ Same moment twice. Nobody tells you which is which. │    │ What changed:  - Likes food.   + Likes food, hates small talk. │
│    (▶ One)              (▶ Two)                      │    │ Round 1 New · 2 New · 3 Old · 4 New · 5 New                    │
│ [One is better] [Two is better]  I can't tell       │    │ 100 old moments:  new 91 passed   old 84 passed   ●●●●○…       │
└─────────────────────────────────────────────────────┘    │ [Keep the new Ria]  [Do five more]                            │
                                                           └────────────────────────────────────────────────────────────────┘
```

- **The four columns show a real moment, not a demo:** the last one, kept word for word on this PC (§9.2, "Every try is kept"). "Again" makes a new line for the same moment.
- When writer and checker are the same model the note says "It is marking its own homework."
- Each dial moves one sentence in the file between `# Sounds like` and the next heading; the file is the truth, the dials are a way to write it.
- A face is three colours, three shapes and two yes-or-no's (`StationFace`), so an invented host has one too and nothing is downloaded.

### 13.10 Top 50 and the live screen · S6

```
┌ Your Top 50 ── 31 December. Number 1 ends at midnight. ─────────────────────────┐┌ Who counts down ─────────────────┐
│ 20:46 ─●  50 [ ] Man I Need            Olivia Dean       26×                     ││ (Ria) (Boris) (Lentil) (Jo)      │
│        │  49 [ ] …                                                               ││ ( ) Just the number              │
│ 21:30  │                                                                         ││ (●) A line for every song        │
│        │  11 [ ] Suzanne               VOF de Kunst      61×  “Number eleven…”   ││ ( ) Stories in the top 10        │
│ 23:20  │  10 ▒▒▒▒▒▒▒▒▒▒ secret                                                   ││ Keep the top 10 secret   (on )   │
│ 00:00 ─●   1 ▒▒▒▒▒▒▒▒▒▒ secret                                                   ││ Voice from [ This PC ▾ ]  Free   │
└ From Spotify's Your Top Songs 2026.                                              ┘│ [Record all 50] [See it live]    │
                                                                                    └──────────────────────────────────┘
   live, full window:       the station's colour, one number as high as the window (Zune: light), the cover, title and artist when it is no longer
                            secret, the five before it small at the left, the time left until midnight at the right. Esc leaves it.
```

The sentence under the list says **what the numbers are based on** and never more than that (§11.1).

### 13.11 The same for every screen

| | Rule |
|---|---|
| Widths | Compact < 528, Small < 1008, Standard < 1920, Huge. At Compact every target is 40 or more. Columns go under each other from Small down (the join and the evening stay one drawing) |
| Nothing jumps | Heights are reserved per look; parts that come and go cross-fade in place; every block has the same `LayoutTransition`; no width, tier or count in a `Key` |
| Motion | `CommonDjFx.Toward`, `SeedValue` with a token, or `BrushTransitionMs`: these obey "reduce motion" themselves. Never an early return |
| Playhead | `UseInterval` at 33 to 250 ms writes one `FloatSignal`; a bound `Transform` draws it. The clock is `Playback.Snap().Position(Playback.FrameNowMs())`: `PositionMs` is 0 while a clip plays |
| Touch | A touch drag ends in `OnClick`, never in `OnPointerReleased`. One `End()` that may be called twice, in both. (The Mix timeline has this bug today; worth its own issue.) |
| Keyboard | Everything a pointer can do: arrows move a handle, a light, a ball or an edge by one step; PageUp and PageDown by a big one; Delete takes off; Enter opens. Role `Slider`, with the value in words ("20:00, dancing, 80 of 100") |
| Screen reader | A round mark reads as a sentence: "Between Lovely Day and Is dit alles: Ria over the intro." The sign reads as the station's name |
| Colour | A state is never colour alone: jingle, host and news have their own glyph; "new to you" has a ring and a word in the tooltip; the idea is dotted |
| State visible at rest | What a join will be, whether it is ready and why it was left out can be read without pointing at it |
| One home per verb | Go on air stands on the station's page and the wish; everything else exactly once |

### 13.12 Traps for whoever builds these

1. `BoxEl.Direction` is a row by default; in a `ZStack` a child with `Start` or Stretch fills the stack.
2. A component's `with { Margin = … }` does not exist; put the margin on its root box.
3. Pressable boxes tint themselves: repeat `Fill` in `HoverFill` and `PressedFill` where they should not.
4. `Enter` and `Exit` work on boxes and components, not on text.
5. `PathEl.Geometry` can't be bound; only `SeriesEl` can, with at most 512 numbers.
6. `AnimChannel.Rotation` is in degrees, `Affine2D.Rotation` in radians; a node with a bound `Transform` may have no animated one.
7. TextBox, NumberBox, ComboBox and Expander freeze their arguments when they are made. A cell the host owns travels as `Func<Signal<string>>` (rule WVTH006).
8. `Controls.Confirm` without an overlay **runs the action**. Dialogs are 320, 480 or 548 wide, nothing else.
9. A slider in Settings shows no control in WinUI and Classic; use segments.
10. `Loc.Get` on a text with `{0}` prints the braces; a missing key prints `[key]`; neither fails the build. Look at the picture.
11. An inspector mount only resets what it knows: the station store, the show and the editor's session must be added to the reset.
12. `Shell.Palette.cs` counts as binary for `grep`: use `grep -a`.

## 14. Settings, the first time, and languages

### 14.1 What goes where

What belongs to **one station** is in its own file and is changed on its own pages. What **all stations share** is one group in Settings, under Playback. No new category, and no theme code: a group of switches,
choices and buttons is drawn by all three themes from the same table (`Screens/SettingsSpec.Playback.cs`).

| Row | Kind | Key | What it does | Slice |
|---|---|---|---|---|
| Jingles, hosts and news | switch | `station.breaks` (on) | Off: a station is only its songs. The rows below fold away | S2 |
| News from | choice | `station.news` ("" = for the station's language) | §10.1; "Own address…" opens a dialog | S3 |
| Place for the weather | button, shows the place | `station.place`, `station.place.name` | A dialog with one text box. Kept as "52.4,4.9", so about 10 km, never the street | S3 |
| Who writes the lines | choice | `station.writer` ("" = the host's own lines) | §9.3. A model without a key opens the key dialog | S4 |
| Who checks them | choice | `station.checker` ("" = only the fixed rules) | §9.2 | S4 |
| Facts about you may go along | switch | `station.personal` (off) | plays, saves and the weather's place, only to a writer on another computer | S4 |
| Your keys | button per provider | DPAPI slot, not the settings store | Add, check, remove. Shows only *that* there is one | S4 |
| Free voice, Dutch | button: Get (219 MB) · Remove | the voice pack's own record | §9.4 | V |
| Listening log | button: "Since 3 January 2027 · Delete…" | the log's own files | §11.1. A private session writes nothing | S1 |
| Storage › Station sounds | "48 MB · Clear" | – | the made clips; they are made again when needed (200 MB at most) | S2 |

- **Segments, not a slider**, wherever an amount is set: a new slider shows no control at all in WinUI and Classic (`WinUiSettings.Rows.cs:373-400`).
- Each row gets search words in `settings.terms.playback.station.*` ("radio, jingle, dj, nieuws, weather").
- The same switches on the station's pages write through `SettingsDial.WriteToggle`, so "Recently changed" and "Also in" keep working.

### 14.2 The first time

```
Stations page        New station ─►  "What's on tonight?"   (a playlist, an artist, or rules)
                                          │ Go on air
                                          ▼
                     the music starts (about 2 s)            nothing was asked, nothing was downloaded
                                          │ first join
                                          ▼
                     "Kitchen FM"  sung by Windows' own voice
                                          │
                     the join's card, once:  "This voice is made by AI."   [Got it]   [A nicer voice, 219 MB]
```

1. **Nothing to set up before the first song.** No key, no download, no account. That order is the point: hear it first, improve it later.
2. The note about the AI voice stays on the page for good, small (§15.2). The card shows it big once. It can't be a hint from `Shell/Hints.cs`: those appear once per session and not in the first minutes.
3. The nicer voice is offered where it can be heard: on that card and on the tune's page. Not as a pop-up.
4. Someone whose language no voice on the PC speaks hears songs, and the card says "Nobody here speaks Dutch yet" with the same button.
5. The first time the news is switched on: the source, and the place for the weather, in one dialog. "No weather" is a choice.

### 14.3 Languages: two different things

| | Language of the **page** | Language of the **station** |
|---|---|---|
| Decides | buttons and labels | what is said on air, the news source, the clock in words, number words |
| Set by | Wavee's language | `StationDoc.Language`; "" follows Wavee |
| Where | `assets/loc/*.json`, family `station.*` | `StationWords`, `BulletinWords` in code: numbers, days, times, road names, openers |
| Now | English in the draft (42 texts for the on-air page) | English and Dutch in the draft |

- The on-air texts are code, not translation files, because they are *grammar*: "vijf voor half zes" can't be built out of "17:25" by filling in a gap. Wavee runs without culture data (`InvariantGlobalization`), so
  Windows can't help either.
- Another station language = one class with number words, clock, days, openers and road words, plus a voice. A language without them gets jingles, and no talking.
- House rules for page texts: sentence case, one text per sentence, plurals with `{count, plural, one {…} other {…}}`. **A text with `{0}` through `Loc.Get` shows the braces**, and nothing in the build says so.
- English is enough to build. Dutch belongs with S3, together with the Dutch news. The other languages fall back per text; in Dutch about three in four of Wavee's texts already do.

### 14.4 Change files

One per slice in `changes/unreleased/`. Until S3 the feature is hidden (§17.1) and the files wait in `changes/held/`. The first one:

```markdown
---
kind: added
issues: []
contract: additive
contract-note: "ViewKeys.StationPage (Pages.Station) and StationSign with StationPageProps, IStationPageHost, StationAir, StationSongCard, StationJoinCard, StationNewsCard (new); PlayerBarView.Station (new)"
---
**You can make your own radio station.** Give it a playlist, an artist or a few rules, press Go on air, and it keeps playing: no artist twice within 90 minutes, no song twice within six hours.
```

## 15. Privacy, rules and licences

### 15.1 What stays here and what leaves

| | Stays on this PC | Leaves, only when it is switched on |
|---|---|---|
| Stations, hosts, tunes | files in Wavee's folder, per Spotify account | – (a share file goes where the listener puts it) |
| What you played (listening log) | a text file, never sent | – |
| Host lines, own | made and checked here | – |
| Host lines by a model | the four tries and the reasons, last 300 moments | to Anthropic or OpenAI, with the listener's own key: the host's file, station name, day and time, titles and artists of two songs. Facts about the listener only after a second yes (§9.2) |
| Voice | Windows, or the free voice | ElevenLabs only: the text to be spoken |
| News | the headlines, for an hour | a plain request to the chosen paper's feed. No cookie, no account, nothing about the listener |
| Weather | place name and rounded place | `52.4,4.9` to Open-Meteo |
| Traffic | the whole country's file, filtered here | nothing about the listener; which road matters is decided on this PC |

- **One list of hosts.** Every client goes through `Wire.Handler("station-…")`, so Settings › Diagnostics can show each call. The place is hidden in the log (`Wire.LogPathOption`), the keys by two extra names in
  `Capture.Redact.cs` (`x-api-key`, `xi-api-key`). **Today a developer recording would store those two in clear text**; the draft fixes it.
- **Logs never hold words.** Not a line, not a prompt, not a place, not a name; only kind, length and reason (§16.1). Request bodies of these hosts are left out of developer recordings.
- **Telemetry to Spotify** never sees a station: its address is Wavee's own, and one `wavee:` address in a play report makes Wavee drop the whole report (`Spotify.Telemetry.cs:267`). Songs are reported as plays of
  the song, with no context (§7).
- Keys stay after signing out of Spotify, because they belong to the person at the PC and not to the Spotify account. "Remove" and Factory reset delete them. *(Owner decision 7.)*

### 15.2 "This voice is made by AI"

The EU's AI Act asks for this since 2 August 2026 (article 50; Commission guidelines C/2026/6005). As I read it, the maker of the app counts as the provider once a voice model comes with the app, also when it is free and open source.

| Duty | How |
|---|---|
| Tell the listener | under the open join, always; big, once, the first time a station says something (§14.2); in the credits, with the voice's name |
| Mark the sound | the made clips are kept as files, so each gets a text field that says "AI-generated speech, Wavee" (a `LIST/INFO` chunk in the WAV). **Not in the draft yet**, S2 |
| Don't spread it | no "save this line", no export of clips. A share file holds text, never sound |
| No known voices | the shipped voices are named speakers with a licence for it. No cloning, no upload of a voice |

Not covered by it: choosing songs. The guidelines leave out systems that "only select or rank existing content".

### 15.3 Spotify's rules: the biggest question in this plan

Spotify's Developer Policy (the version that starts on 7 January 2027) says, for apps that use its platform:

| It says | It touches |
|---|---|
| "Do not permit any device or system to segue, mix, re-mix, or overlap any Spotify Content with any other audio content" | jingle over the join, Ria over an intro. **Also Wavee's Mix and DJ, which already do this** |
| not "ingest Spotify Content into a machine learning or AI model" (metadata counts) | titles to a writing model; read strictly, also a neural voice that says a title |
| "Do not generate news media" | unclear; the bulletin reads out a paper's own words |
| no "agent or assistant (including any AI agent or AI assistant)" to control Spotify by voice | §12.2, your own assistant |

I'm not a lawyer, and whether this policy binds Wavee at all is not clear to me; the listener's own Spotify terms repeat the AI sentence. It can't be solved in code, so it is **owner decision 1**. What the design does so that every answer stays possible:

- **Each part has its own switch, at the listener and in the code.** Jingle, host, news and models are separate, and a station with all of them off is only a playlist that never ends.
- **A careful mode is possible:** jingles and lines *between* two songs, with nothing overlapping. Then each becomes a row of its own in the queue, like the news already is, with a plain hand-over on both sides. The clips stay the same. Not built or tried; the hard part is that a row of two seconds has little time to load (§8.1) **(inferred)**.
- **Songs can be named without a model:** the host's own lines fill in a title from a template (that is the default, §9.2).
- Titles could come from MusicBrainz (CC0) instead of Spotify. Not in this plan; it needs a lookup per song at one request a second.

### 15.4 Text that comes from others

A headline, a model's answer, a shared station and an assistant's proposal are all strangers' text. Rules that hold everywhere:

1. **It can only be shown or spoken.** Nothing in it is ever an address to open, a path, a command or a rule for a model.
2. A feed: https only, at most 8 MB and 20 seconds, no DTD, at most 60 items, markup removed, control and direction marks out.
3. A shared file: `StationLimits.Read` (§4.2), new id, its host `Unread` until the listener has seen the text; no web address in it is fetched; no sound in it.
4. A model gets no tools while it writes (§9.2). While it reads a wish it has reading tools only, and what it proposes goes through the same limits as a shared file (§12.1).
5. "Own address…" for the news: https, a public host name (no `localhost`, no address inside the home network), and the same feed rules. The draft only has NOS built in; this check comes with the dialog, in S3.

### 15.5 News, weather, traffic: the terms

| Source | Terms | What follows |
|---|---|---|
| NOS and others | private, non-commercial use; headline unchanged; source named | word for word, source said and shown, never written or shortened by a model. **Whether reading aloud is allowed isn't written anywhere: ask NOS (juza@nos.nl) before S3 ships** |
| BBC, The Guardian, NU.nl, RTL | their sites refuse automated reading, so I did not read their terms | a person reads them before they become a built-in choice; "Own address…" is the listener's own |
| Open-Meteo | CC BY 4.0, non-commercial, under 10,000 calls a day | credit on the page (it's there); one call per bulletin |
| NDW (traffic) | CC0 | nothing |
| Road names (VILD) | public domain; I found it on NDW's own site | nothing |

### 15.6 Names and tunes that exist

- Two seconds with four notes can be a trademark (EU General Court, 10 September 2025, T-288/24). Wavee's own tunes are made by a rule from the name; the made ones are not checked against anything, so none of them ships as "the" Wavee jingle without a
  look by a person.
- "The Christmas Station" is Sky Radio's name for itself in December. Not in a preset, a text or a picture. The preset is called "Christmas".
- No sound of a real station in the app, the store pictures or a repo. What a listener records or adds for themselves stays on their PC.

### 15.7 Licences and the paperwork they need

| What | Licence | Touches |
|---|---|---|
| Pocket TTS, code · voices | MIT · CC BY 4.0, some voices CC0 | `ops/build/notices-extra.json`, `THIRD-PARTY-NOTICES.txt`, Settings › About, a manifest like `ops/ai/*` |
| Voices that may come along | daan, alba, anna, vera, fantine, charles, paul, eponine, azelma, george, mary, jane, michael, eve (credit); marius, javert, bill_boerst, peter_yearsley, stuart_bell, caro_davy (CC0) | the credit list. **Not** cosette and jean; juergen and rafael are unclear, so not |
| sherpa-onnx, if used | Apache 2.0; **may contain espeak-ng, GPL-3.0** (from memory, to be checked first) | Wavee ships no GPL today and this plan keeps it so |
| Road table | public domain | a line in the notices |
| Jingle and bed music | Wavee's own, made by code | – |

**PRIVACY.md becomes untrue in five places** and has to change in the same pull request that makes it so (and on `cproducts.dev/privacy`, before the Store gets the build):

1. line 26: "never leaves the device unless you copy it out yourself";
2. line 45: "Only these … Nothing else.": add the news, weather, traffic, model, voice and pack hosts. *(It is already untrue today: live radio, YouTube, Twitch and modules are missing. Repair that first, on its own.)*
3. line 39: the local play log becomes a listening log without an end;
4. the AI model host: no longer "only when you turn on word-by-word lyrics";
5. a dated entry under "What changed". Whether that means asking for consent again (`Usage.PolicyVersion`) is owner decision 9.

**Microsoft Store** (policies 7.20): say in the listing and at submission that the app makes speech and text with AI (11.16) and give a way to report a bad line: "Report this line…" in the card's menu opens a mail with the line and the reason, nothing is sent by itself; all content own or licensed (11.2);
the weather place in the privacy policy (10.5.1).

## 16. Logs, the inspector, and what still has to be heard on a real PC

### 16.1 What the log says

One tag, `station`, and never a word of what was said:

```
station  shelf: 3 station(s)
station  on air: songs=574 host=1 language=nl
station  page: 12 song(s), pool=574 relaxed=0
station  break ready: Jingle ms=4320 gain=1.0
station  break left out: Host why=NothingGood
station  news ready: ms=38512 lines=9
station  news laid before row 14 (ms=38512)
station  news left out: why=NoVoice
station  off air
```

`relaxed` tells how far the picker's rules had to give way (0 = not at all, §5.5). A `why` is one of `SkipReason`'s names (§6.6). A model's answer is logged as its outcome and its token counts, a feed as its status and
size. Titles, lines, prompts, places and names stay out, also in a developer recording.

### 16.2 Demo data (`--fake`)

`Stations/Station.Fake.cs` and `Entities/Entities.Fake.Station.cs`, both in the draft:

| Id | Is | For |
|---|---|---|
| `kitchenfm2` | the station of this plan: rules, line, lights, Ria | everything |
| `mumsrecord` | "Mum's records": one rule with years, no jingles, no host | a station that only plays |
| `slowsunday` | "Radio Sunday": a low, flat line from nine in the morning, jingles, no host | a blue station; the line |

Songs get invented endings, intros and levels, so joins can be planned; the voice hums; headlines, weather and roads are made up ("the demo desk"). Nothing touches the network, and the inspector's `networkLeaks` stays 0. The stations are put back at every mount.

### 16.3 The `station` command

```text
station                                             the shelf; on air: songs, the queue ahead, every break with state, clip and times
station do=seed jingles=0-2 talk=0-2 news=0-59      the demo station's amounts, and a news light that many minutes from now (55 = five minutes ago: a late one)
station do=play id=kitchenfm2                       goes on air as the button does
station do=run ms=30000 near=16000 until=change|news    jumps to 16 s before the end, then plays in real time and reports what changed and how the shown time kept up
station do=choose kind=jingle|host|none             what goes between this song and the next
```

These five work. Each calls what the page calls, so it proves the app and not a copy. Still to add, with the slice that needs it: `pool` (the ten liveliest and the ten calmest songs, §5.3; S1), `page phase=…` (the page's probe exists; S1), `open` (S1), `jingle`
and `wav out=<folder>` (S2), `gap n= kind=` (S3), `draw points=[…]`, `undo`, `redo` (S5).

`Wavee.exe --mix-bench --scenario station --wav-out <folder>` mixes both joins through the real engine without a sound card. It checks to the sample where the next song starts, that nothing clips, that no memory is allocated
while mixing, and that the time shown is the time played (2 ms at most), and writes the joins as WAV files with a click on every mark.

### 16.4 What no inspector can tell

Everything in this plan was run offline, with invented songs and without a sound card. Before S3 goes out, a person sits down with a real account and listens. The list, in this order:

| # | On a real PC | Right when |
|---|---|---|
| 1 | Jump ahead in any song, let it end (no station) | the next song's time runs from 0:00 (§8.6) |
| 2 | Go on air with a library of a few thousand songs | music within 2 s, 8 at most; the count on the page is right |
| 3 | An evening on A little / Some | no artist twice in 90 minutes; it feels like the line that was drawn |
| 4 | Ten jingles between real songs | no gap, no double beat, not louder than the music; the key fits |
| 5 | Songs that fade out | Ria keeps quiet and no jingle falls on it (§6.2) |
| 6 | Six o'clock, half past six | on time, one source, the next song on the beat |
| 7 | The A2 in the rush hour | the queue's length agrees with a traffic site. **The field for it is not verified (§10.3)** |
| 8 | A phone next to it | Spotify on the phone shows the coming song while the news is read, never an empty player |
| 9 | Headphones out and in, Bluetooth, another sample rate | the music goes on; at most one clip is lost |
| 10 | Lid shut for an hour | no news from an hour ago |
| 11 | Night: Late jingle, Dutch | can someone who doesn't know the name write it down? |

## 17. The order of work

### 17.1 Eight slices, each one pull request that is good by itself

```
S0 clock fix, small repairs ─► S1 it plays ─► S2 it sings its name ─► S3 the news ═► visible to everyone ─► S4 someone talks ─► S5 draw your evening ─► S6 Top 50
                                  └──────────── V the free voice (own lane, needed for Dutch by S3) ────────┘       └─► S7 your assistant (once #371 is in)
```

- Base: the open release branch (today `release/0.4.5`), never `main`. Engine changes go into `fluent-gpu` first, then `engine.lock` moves.
- **Hidden until S3 is in:** the route has `DeveloperOnly` and the change files wait in `changes/held/`. No environment variable (owner decision 8). What a slice doesn't deliver isn't on the page, not even greyed out.
- Per slice: one lead who builds, runs and looks; several builders on **files nobody else touches**. The tables say which.
- "Draft" = lines that compile today with all style rules and were run in the offline app (§0). They still get reviewed line by line; they were written to prove the plan.

| Slice | The listener gets | Draft | Still to write |
|---|---|---:|---|
| S0 | songs show the right time after a jump; a pinned page on Home opens | fix done | one-line repair, `drag path=` |
| S1 | Go on air, and it plays on and on | 3,705 | the way in (Stations page, new station), menu, pins, bar line |
| S2 | "Kitchen FM", between the songs | 2,444 | the tune's page, recording, moving balls |
| S3 | the news at six, weather, roads | 651 | the hour's page, queue row, captions, Connect, source and place dialogs, road file in `ops/` |
| V | a voice that sounds like a person, in Dutch | 77 | the module, the model's export, the pack |
| S4 | Ria | 1,245 | four pages, kept tries, blind test, sharing, key dialog, ElevenLabs tried for real |
| S5 | pull the evening up and down | in S1's picker | the line's page, boxes, tools, reading a wish |
| S6 | your Top 50, number 1 at midnight | log and clock rule | count-down run, two pages |
| S7 | Claude builds a station with you | – | about ten places on top of #371 |

(S1's 3,705 lines hold all contracts, 576 lines. S2's 2,444 hold the whole of `Playback.Station.Breaks.cs`; S3 and S4 switch their parts of it on. The draft is one piece: the lead of S1 first cuts out the calls into later slices.)

### 17.2 S0: groundwork, four small pull requests

| PR | Repo | Files | Gate |
|---|---|---|---|
| a. Time after a jump | fluent-gpu, then WaveeMusic | `PcmAudioPlayer.cs` (+16 −2); `engine.lock`, `Playback.Audio.cs` (only the clock lines of the diff) | bench: shown = played within 2 ms; the offline run of §8.6; **heard on a real sound card** |
| b. A pinned page on Home opens | WaveeMusic | `Home/Board/Hosts/Tile.Hosts.cs:133` | click it in the inspector, three themes |
| c. `drag path=[x:y,…]` | WaveeMusic | `Diagnostics.Inspect.Drag.cs`, `.Protocol.cs`, `agent-inspect.md` | an S-curve over the equalizer. Needed by S5, can wait until then |
| d. PRIVACY.md is already untrue | WaveeMusic | `PRIVACY.md` | names live radio, YouTube, Twitch and modules |

Worth its own issue, not part of this: the Mix timeline and Learn Mix lose a touch drag (they save in `OnPointerReleased`, which never comes after a touch drag).

### 17.3 S1: a station that plays

| Lane | Files (only this lane touches them) |
|---|---|
| Data | `Stations/Station.cs`, `.Store.cs` (without the key part), `.Fake.cs`, `Entities/Entities.Fake.Station.cs`, `Entities/Entities.cs`, `Shell/Sidebar.Accounts.cs` |
| Songs | `Stations/Station.Pool.cs`, `.Picker.cs`, `.Log.cs` |
| On air | `Playback/Playback.Station.cs`, `Playback.Host.Context.cs`, `Playback.Host.cs`, `Playback.Refill.cs`, `Diagnostics.Inspect.Station.cs` + `.Protocol.cs` + `Diagnostics.Inspect.cs` |
| Page | `Theming/Contracts/StationProps.cs`, `ViewKeys.Station.cs`, `Entities/Station.Page.cs`, `Themes/Common/CommonStation*.cs`, `Themes/*/…/Station/*`, three registration lines, `en-US.json` (`station.*`) |
| Ways in | `Entities/Radio.UI.cs` (own stations at the top), `Entities/Station.Editor.cs` + `CommonStationEditor.cs` (step Wish, rules by hand), `Shell/Shell.cs`, `.PageChrome.cs`, `Shell/Sidebar.cs` (pins), palette, `PlayerBarProps.cs` + `Shell.PlayerBar.Host.cs` + three bars (`StationChrome`) |

Start with **Data** alone, for as long as it takes to agree on `Station.cs`; the other four then work side by side. **Gate:** the general one (17.8) plus `station do=play`, 60 songs picked without a rule giving way, back after a restart, a private session leaves no log line, a library
of 10,000 invented songs on air within 2 s.

### 17.4 S2: it sings its name

| Lane | Files |
|---|---|
| Sound | `Stations/Station.Render.cs`, `.Jingle.cs`, `.Clips.cs`, `.Voices.cs` (Windows only), `.Voices.Windows.cs` |
| Join | `Entities/Mix.Curves.cs`, `Playback/Playback.Audio.Mix.cs`, `Playback.Audio.cs`, `Playback.Dj.TalkOver.cs`, `Playback.Mix.cs`, `Stations/Station.Seams.cs`, `Diagnostics.StationBench.cs`, `Diagnostics.MixBench.cs` |
| What goes between | `Stations/Station.Clock.cs`, `Playback/Playback.Station.Breaks.cs` (jingles) |
| Pages | the tune's step, jingle marks and switch on the on-air page, `Station.Keys.cs`, `SettingsSpec.Playback.cs`, `SettingsSpec.Storage.cs` |

**Gate:** bench "station: ok"; the same songs with stations off mix exactly as before (Mix and DJ scenarios unchanged); a listener recognises the name in every skin, or the skin falls back to the spoken name (§8.2).

### 17.5 S3: the news

| Lane | Files |
|---|---|
| Feeds | `Stations/Station.News.cs`, `.Report.cs`, `ops/roads/build.py`, `assets/roads-nl.tsv.gz` |
| Bulletin | `Stations/Station.Bulletin.cs`, the news half of `Playback.Station.Breaks.cs`, `Playback.Audio.Tts.cs`, `Playback.Audio.FakeTracks.cs` |
| Around it | `Shell/QueueModel.cs`, `QueueProps.cs` + three queue rows, captions (`Playback.Dj.Narration.cs`), Connect (`Playback.Host.Wire.cs`: `CaptureWire`, `WindowNow`) |
| Pages | the hour's step, the news view, source and place dialogs, `PRIVACY.md`, Dutch texts |

**Gate:** list 16.4, numbers 6 to 10, on a real account; NOS has answered; the owner says it may be seen. Then `DeveloperOnly` goes and the held change files move to `unreleased/`.

### 17.6 V: the free voice

One lane from S1 on, outside Wavee's own process: `src/apps/modules/Wavee.Module.Voice` (program, five model files, runner; next to the Radio, Twitch and YouTube modules), `Wavee.Sdk/Speech.cs` and four SDK files, `Platform/Modules.Speech.cs`, the pack's manifest, notices, a guide page.

1. First the licence question (does the ready library carry GPL code?), then **one Dutch sentence out of a native test program**. Until that works, nothing else in this lane starts.
2. Then the module, then the pack, then the offer on the tune's page.

**Gate:** 20 Dutch bulletins without a word missing; faster than real time on an ordinary laptop's battery; the module gone from memory ten minutes after the last sentence; Wavee keeps playing when the module is killed mid-sentence.

### 17.7 S4 to S7

| Slice | Lanes | Gate, besides the general one |
|---|---|---|
| S4 | **Host** `Station.Host.cs`, `.Hosts.cs`, `.Lines.cs`, `.Facts.cs`, `Station.Moments.cs` (new: kept tries) · **Models** `Station.Models.cs`, key part of `.Store.cs`, `Platform.cs`, `Capture.Redact.cs`, ElevenLabs in `.Voices.cs` · **Between** the host half of `Playback.Station.Breaks.cs` · **Pages** host, one join, workshop, test, share | 200 lines for past moments: none with an unproven number or name; a recording of a session holds no key and no line; a strange host file can't go on air unread |
| S5 | **Line** `CommonStationLine.cs`, `Station.Editor.Session.cs` (undo) · **Wish** `Station.Tools.cs`, word lists · **Page** the evening's step | draw, undo and redo 50 steps by mouse, touch and keys; the ten liveliest songs of a real library sound lively |
| S6 | **Run** `Station.Countdown.cs`, `StationClock` · **Pages** list, live screen | an invented 50, paused three times on the way, ends at 00:00:00 ± 1 s; the basis line says what the data can carry |
| S7 | about ten places in `HostAutomation*.cs`, `Api/HostStation.cs`, three rows in `McpToolCatalog.cs`; the list is in `radio-station-code.md`, part 4 | a suggestion can't be approved by an assistant; a waiting suggestion is visible in Wavee |

### 17.8 The general gate, for every slice

1. `dotnet build src/apps/Wavee/Wavee.csproj -c Debug`: no warning (they are errors; the style rules run in it). No Release build.
2. Each screen × three themes × 400×860, 800×600, 1440×960, 2560×1440 (Zune also 3200×1600), dark and light: `lint min=error` clean **and the picture looked at**.
3. `crossing` over each size step: nothing jumps, nothing is rebuilt. `motion=reduced` once per screen. Every drag also with `pointer=touch`.
4. The states: empty, first time, starting, on air, news, offline, nothing fits.
5. `networkLeaks` 0 under `--fake`.
6. `python -I tools/pr-check.py`, a change file with the contract line, the guide pages it touches.
7. No tests: the project has none and wants none. What a test would check, the inspector or the bench shows.

## 18. Risks, what isn't known, and what you have to decide

### 18.1 Decisions for the owner

The draft works with the answer in bold until you say otherwise.

| # | Question | The draft does, and why | Needed before |
|---|---|---|---|
| **1** | **Spotify's rules** forbid playing anything over their songs and giving titles to an AI model (§15.3). Wavee's Mix and DJ already overlap songs. Do we do it? | **Jingle and host over the join; titles to a model only with the listener's own key, off by default.** The strict way out is everything between songs and no titles to a model. S1 is fine under every answer | S2 |
| 2 | Pull request #371 promises "No model runs inside Wavee". A host written by the listener's own Claude or OpenAI key breaks that | **Change the sentence** to "No model runs unless you connect one" | S4 |
| 3 | Which model is proposed first, when someone adds a key? | **None by default: the host's own lines.** With a key: Claude Opus 5.6 on low effort, about $0.01 a line; the small models are the cheap choice (§9.3) | S4 |
| 4 | Whose news? | **NOS only, word for word, named; an own address for everything else.** Ask NOS first whether reading aloud is all right (juza@nos.nl). BBC, Guardian, NU.nl and RTL stay out until their terms are read | S3 |
| 5 | The free voice: where does the pack live, who puts it there? | **On the model host of the lyrics packs, 219 MB, no GPL inside.** The upload is yours. `media.cproducts.dev` takes no sound | V |
| 6 | In which order do the big open pull requests go in? | **#388 (downloads) before S3 and V**, because it rewrites the network and pack code they use. S1 and S2 can go first. #387 (FM sound) any time. #371 isn't waited for | S1 |
| 7 | Do the keys for Claude, OpenAI and ElevenLabs survive signing out of Spotify? | **Yes.** They have nothing to do with Spotify. "Reset Wavee" removes them | S4 |
| 8 | How is an unfinished feature hidden? `Platform/Features.cs` does it with an environment variable, the house rules forbid those | **A `DeveloperOnly` route and `changes/held/`.** What happens to `WAVEE_FEATURES` is a separate question | S1 |
| 9 | `PRIVACY.md` has to change, and is already untrue today (radio, YouTube, Twitch). Ask everyone's consent again? | **No new question at start:** Wavee's makers receive nothing new. The page is updated, and news, place and keys each explain themselves where they are switched on | S0, S3 |
| 10 | Names. "Station" now means a live radio station in the code | **Your own is "station", live radio becomes "radio station"** (`StationPage` → `RadioStationPage`, two references). Yours stand at the top of the existing Stations page | S1 |
| 11 | What may a Top 50 be based on? | **Whatever is honest, and it's said on the page:** Spotify's own yearly list, their top lists, Wavee's count since the day it started, or your own order | S6 |
| 12 | Stations are files on this PC; removing the Store app deletes them, and so does "Reset Wavee". A backup button? | **Not in the draft.** My advice: yes, one "Save all my stations" next to Storage, about 60 lines | S1 |
| 13 | The song time that stands still after a jump is a bug everyone has today (§8.6) | **Fix it now, as its own small pull request**, whatever happens with stations | S0 |

### 18.2 Risks

| Risk | How bad | What the plan does about it |
|---|---|---|
| Spotify objects | the feature, or more than the feature | decision 1; every part has its own switch in the code, so a part can go without a rebuild of the rest |
| A jingle sounds cheap | people switch it off, and it's the heart of the idea | listen early: S2 ends with the owner's ears, not with a green check. "Record your own" is in the same slice. Late and Dutch jingles are **not clear enough today** |
| The Dutch voice can't be run inside Wavee | no Dutch news for most people (Windows has a Dutch voice only with its language pack) | lane V starts with exactly that question; S3 can ship in English first |
| A joke that isn't funny, or hurts | trust | fixed checks, a second reader, silence as the normal outcome, "Not this one" on every line. The news is read word for word, and the host never gets the join after it unless you put them there (§6.2): a rule, not a request to a model |
| Untrue "facts" | trust | a host gets numbered facts and may only use those; numbers and names are checked by code (§9.2) |
| News at the wrong moment, or old | small, but noticed at once | dropped after 9 minutes; says "just past six" when late; the news view says from what time the headlines are (S3) |
| The changes in the mixer break Mix or DJ | big: everyone hears that | the overlay is one optional field; without it the code path is the old one. The bench's Mix and DJ scenarios must stay the same to the sample |
| Merge conflicts: `Playback.Host.Context.cs`, `Drain`, `PlayRows` | work, not danger | the station's own code is in its own files; in the shared ones it adds 1 to 8 lines per place |
| Memory: Wavee sheds at 600 and 900 MB | songs reload | clips in memory 48 MB at most, a pool is about 1 MB for 6,000 songs **(inferred)**, the voice lives in another process |
| It's a lot: 41 new files to review | slow | slices with their own gate, data first, contracts first; nothing visible until it's good |

### 18.3 Not verified

Everything here is named where it matters in the text as well.

| | |
|---|---|
| **Sound** | nothing was heard through a real sound card with real Spotify songs. `Fades` (soft endings) and the energy order were tried on invented songs only. The clock fix was measured offline |
| **Voices** | ElevenLabs was never called. The Dutch model was run in Python, not exported and not in a module. Its speed on an ordinary laptop is unknown; there is no Windows ARM64 build |
| **Models** | the plain web request was tried in a native test app, but no line was ever written by a real model with these prompts. The costs are estimates |
| **Traffic** | the field with a real queue's length wasn't found; at night there were no queues to look at. Until then only place and direction are read |
| **News** | the live-blog filter on a real feed; whether NOS allows it |
| **Spotify** | whether beats are answered for any two songs (needed for "Mix" on a join); how far back their play history goes; everything on a phone |
| **Screens** | touch on the on-air page; every page of §13 except 13.3 is drawn, not built |
| **Law** | whether Spotify's developer rules bind Wavee; whether article 50 covers plain reading aloud; whether "The Christmas Station" is a registered name. I'm not a lawyer |
| **#371** | the merge was only tried as text, the result was never compiled |

### 18.4 Left out on purpose

- **Speed cameras** ("flitsers"). Warning drivers is restricted or forbidden in Germany, France and Switzerland, and there is no free source with clear terms (§10.3).
- **Broadcasting to others.** A station plays for the person at this PC. Streaming it to friends is broadcasting Spotify's music.
- **Exporting an hour as sound.** Same reason. The bulletin on its own can't be exported either.
- **ElevenLabs music for jingles**: their terms don't allow it, as I read them.
- **Calling in, chat, phone-ins**: fun, a different product.
- **Wavee using other people's MCP servers** (§12.3).
- **A station on another device through Connect**: the jingles would be missing there. It stays on this PC, and the page says so.
