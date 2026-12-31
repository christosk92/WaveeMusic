# Full-screen Now Playing and its visualizers — developer guide

Wavee's full-screen player (the stage) is a true full-screen Now Playing view: the window goes borderless on its monitor
and the title bar, nav and player bar unmount. It is one **picture**, at most one **panel** beside it (the lyrics, Up
next, the artist, or the list of all pictures) and the controls, the same in every theme. The picture can be one of
nineteen visualizers, which move on a **real spectrum analysis of what is playing**, aligned to what the listener
actually hears; the mini player shows the same pictures. This guide covers the visualizers: what the app declares, how
they move and how to diagnose them. How the two players are put together and what a theme states about them is
`theming.md`, "The full-screen and the mini player". The analysis, its code and every number are in
`docs/plans/wavee/fullscreen-flagship-implementation.md` (issue #166; its modes and layouts are history); the engine side
is documented in the sibling checkout — `..\fluent-gpu\docs\plans\media-playback-api-spec.md` §7.8 (the spectrum tier),
`..\fluent-gpu\docs\design\subsystems\pal-rhi.md` (`ISwapchain.IsOccluded` / `InputHooks.WindowOccluded`) and
`..\fluent-gpu\docs\guide\components-elements-layout.md` (`SeriesEl`).

Both players **take their colours from the cover**: `PlayerPalette` makes one set of it (`PlayerColours`: the ground, the
ink, the accent), light or dark as the app is, and dark whenever a film, a photograph or a wall of covers fills the
screen (`Stage.PictureRules.DarkensStage`). A visualizer paints with `Visualizer.Palette` (three real colours of the
cover over a contrast floor) and writes in the stage's inks (`StageInk`; `FaceSpec.Arm` in a face that can be dark in
every theme). The app's own accent is never touched.

| Piece | File | Role |
|---|---|---|
| The pictures, the panels, the spectrum styles and their rules, tone | `Shell/Stage.cs` | CORE (engine-free) |
| The one list of pictures both players offer | `Shell/PlayerPictures.cs` | CORE |
| Where everything stands, and where a visualizer centres its subject | `Shell/Stage.Layout.cs` | CORE |
| What an open player knows, as signals; the song and the colours, the same for both players | `Shell/Stage.Context.cs`, `Shell/Stage.Song.cs`, `Shell/PlayerPalette.cs` | CORE |
| The stage's core surface: idle machine, key map, window fullscreen; the controls' facts | `Shell/Stage.UI.cs`, `Shell/Stage.Frame.cs` | UI (core half) |
| What a press decides; the settings verbs | `Shell/StageModel.cs`, `Shell/Stage.Settings.cs` | CORE |
| The views that mount a visualizer, the spectrum on a cover or a photo, and the tiles | `Themes/Common/CommonStage*.cs`, `CommonPlayerPictures.cs`, `CommonMini*.cs` | every theme |
| The caption's clock, edge wake and render-thread wipe | `Shell/Stage.Caption.UI.cs` | UI (core half) |
| `Stage.Diagnostics` — the log events and the card's snapshot | `Shell/Stage.Host.cs` | SHELL |
| Kinds, needs, demand, bands, beats, sections, `Model.Tick` | `Shell/Visualizer.cs` | CORE |
| The clock's model: the lease, the edges, the playhead, the fades, the one write per tick | `Shell/VisualizerClock.cs` | CORE |
| The palette and its fade; "change with the music" | `Shell/Visualizer.Palette.cs`, `Shell/Visualizer.Moments.cs` | CORE |
| `Slab`, `SeriesSource`, `InstanceSource`, the `Clock` component, `FaceSpec`, the `Face` switch | `Shell/Visualizer.UI.cs` | UI |
| The faces | `Shell/Verse.UI.cs`, `Shell/Visualizer.Fluent.UI.cs`, `.Classics.UI.cs`, `.Zune.UI.cs`, `.ITunes.UI.cs`; what they decide and simulate: `Shell/Verse.cs`, `Shell/Visualizer.Covers.cs`, `Shell/Visualizer.Particles.cs` | UI; CORE |
| The spectrum drawn with a cover or a photo | `Shell/Visualizer.Strip.UI.cs` | UI |
| The visualizers' words (names, blurbs, tips) | `Shell/Visualizer.Gallery.UI.cs` | UI |
| Kind-237 waveform bands, beat grid | `Entities/Waveform.cs`, `Entities/Edges.cs`, `Spotify/Spotify.Decode.Analysis.cs` | data |
| Persisted preferences | `Platform/Prefs.Stage.cs` + the keys in `Platform/Platform.Settings.cs` | platform |
| The engine pulls (`AcquireSpectrum`, `CopySpectrum`, `CopyWaveform`, `SetSpectrumOffsetMs`, `SpectrumDiagnostics`) | `Playback/Playback.Audio.cs` | playback |
| The Diagnostics card | `Screens/Diagnostics.Pages.cs` (`Diagnostics.StageCard`, drawn by the Common `Pages.Diagnostics.Playback` view) | UI |

## How it works, in one paragraph

While a spectrum lease is held, the engine's audio render thread copies every rendered block — **before** the master
gain — into a lock-free mono ring indexed in *content* frames. On the `FluentGpu.AudioClock` thread, ~60 times a second,
the engine picks the window centred on the audible instant (played frames, minus the device's stream latency and the
master chain's latency, minus the user's sync offset; it saturates at the newest rendered sample), runs a 2048-point
Hann FFT and folds it into 48 log-spaced bands in dB (+3 dB/oct tilt, clamped to −80…+6), and publishes them into a
double buffer. The UI never receives a push: `Visualizer.Clock` (one frame ticker, mounted only while the clock runs; the
GPU governor may pace it) *pulls* the front buffer once per frame with `Playback.Audio.CopySpectrum`, normalises it in
CORE (`Visualizer.Bands`: dB → 0..1, auto-gain, the user's sensitivity, a 0.55/0.10 attack/release follower, peak holds;
every constant is written for 30 steps a second and scaled by the frame's own time, so the motion is the same at any
rate), folds it through the one alloc-free `Visualizer.Model.Tick`, and writes the result into the `Slab` inside **one**
`Runtime.Batch`. Every face is built once and *binds* `Transform` / `Opacity` / `Fill` props over the slab —
compositor-only writes, no re-render, no layout; a line or a ribbon binds a `SeriesEl.Samples` thunk over a
`SeriesSource`, a cloud of marks one `SpriteFieldEl` over an `InstanceSource`. Nothing is faked: with no live spectrum
the faces fall back to Spotify's own data (below), and without that the bands decay to the floor and they rest.

## What the app declares

### Pictures and faces

`Stage.PictureKind : byte { Cover = 0, Vinyl = 1, Cd = 2, Cassette = 3, Reel = 4, Canvas = 5, Artist = 6, Visualizer = 7,
Video = 8 }` and `Visualizer.Kind` are **persisted ints, append-only** (the music video is never stored: it shows while a
song has one and it is wanted). `Stage.PictureRules.Coerce` maps an unknown picture to the cover;
`Visualizer.Catalog.Coerce` maps a first-generation face (0 to 7, but Aurora) to its successor and anything unknown to
Bloom, the default. The mini player remembers its own picture as one number (`PlayerPictures.ToStored`: a visualizer is 16 +
its kind). Nineteen kinds are shown (`Catalog.Shown`), in five groups:

| Group | Kind | Reads (`Catalog.NeedsOf`) | Lease (`Catalog.TierOf`) |
|---|---|---|---|
| Lyrics | Verse | spectrum, lyrics | Spectrum |
| Fluent | Bloom | level | Level |
| | Bars, Orbit, Aurora | spectrum | Spectrum |
| | Ring | spectrum, beats | Spectrum |
| | Timeline | the song's own waveform, beats, level | Level |
| Classics | Classic, Ambience, Kaleido | spectrum | Spectrum |
| | Warp, Tunnel, Drift | spectrum, beats | Spectrum |
| | Scope | spectrum, the sound wave itself | Scope |
| Zune | Type | level, beats | Level |
| | Mosaic | spectrum, beats, the queue's covers | Spectrum |
| | Spotlight | beats, the artist's photos | None |
| iTunes | Magneto | spectrum, beats | Spectrum |
| | Flow | spectrum, the sound wave itself | Scope |

The cover and the artist's photo can carry a spectrum of their own (`Stage.SpectrumStyle`: bars, a ring, a line, off;
stored off unless chosen), which needs a spectrum lease like a face does; every other picture needs nothing
(`Stage.PictureRules.NeedsOf`).

### Demand tiers and leases

```
Visualizer.Demand.For(needs, tilesShown, stageUp, playing, ownerUs, audioSupported, occluded, reduced)
  !(stageUp && playing && ownerUs && audioSupported && !occluded && !reduced) -> Tier.None
  needs has Scope                      -> Tier.Scope      (a spectrum lease; the tick also pulls the time-domain window)
  needs has Spectrum                   -> Tier.Spectrum
  needs has Level                      -> Tier.Level
  otherwise                            -> Tier.None       (a cover, a deck, a film, Spotlight: no engine lease at all)
  tilesShown (the list of pictures)    -> at least Catalog.PreviewTier (Spectrum)
```

`Tier.Level` is `Playback.Audio.AcquireLevels()`; `Spectrum` and `Scope` are `Playback.Audio.AcquireSpectrum()` (which
implies the level tap). The scope's window (`CopyWaveform`) is pulled only while a mounted face reads it
(`Visualizer.UseScopeReader`, `Demand.PullsScope`). The lease is held by the clock for the *visible* consumer only: the
tiles bind the same slab, so they cost nodes, never analysis, and at most six of them move (`Catalog.LodFor`: the chosen
one, the one being looked at, and the chosen one's neighbours that are no simulation); the others are posters bound to a
slab that never ticks. `stageUp` is the player's own (`StageCtx.Up`): the full screen is open, or the mini player's
picture or its options are in sight.

`Demand.Ticks` decides whether the clock runs: while the player is up and neither occluded nor reduced, and either
playing with something it drives on screen (`Demand.Shown`: a visualizer, a spectrum, the list of pictures) or still
settling (a release tail, a ripple, a colour that fades). **Alt-tab is deliberately not an input**; occlusion and the OS
reduced-motion setting are. "Calm motion" (`Prefs.Stage.Calm`) is a *value* inside the model's `Input` (gain ×0.55, slower
attack, a softer kick, no onset flash) — never a lease input and never a hook branch.

### The fallback ladder (`Visualizer.Source { Breath, Live, Precomputed, TempoGrid }`)

Each tick takes the first it has, and spreads what is not a spectrum over the same 48 bands:

```
live FFT      local playback on this PC, a spectrum lease held, not muted                                Live
level tap     a level lease: the live level, shaped by the song's own bands where they are known         Live
kind-237      the song's own waveform at the playhead (Edges.TrackWaveform, three 20 ms bands)            Precomputed
the beat      the beat grid (Edges.TrackBeats), else the track's tempo phase-locked to the position       Precomputed, TempoGrid
rest          paused, or nothing known: the release toward the floor                                     Breath
```

The source is published per tick (`Slab.Source`) for the line under a visualizer's name in the list of pictures ("From
Spotify" / "Tempo grid" / "Idle", its blurb while the sound is live) and the Diagnostics card. Under Connect (play on
another device) the picture falls back automatically — no crash, no lease. Kind 237 is stored as `EdgeTable<WaveSample>`
(three bytes per sample, capped at `WaveformBands.MaxSamples = 4096` by max-pool decimation, indexed by *duration* so no
fixed hop is assumed). The audio-analysis endpoint was probed before anything depended on it (plan §4.5.3,
`ops/headless/analysis.wh`); the tempo-grid fallback is live regardless.

### Place, words, idle and colours

A visualizer is under everything, and its place is `Stage.Layout.Subject`: the picture's column beside a panel, else the
stage between the words and the title. A face with edges of its own (columns, rings, a line, words: `Catalog.IsFramed`) is
drawn in that place and runs out at its edges, so it never stands behind the song's name and the buttons. The others have
the whole stage and centre their subject there (`FaceSpec`'s SAFE rect; `FaceSpec.Subject` places a square in it). The
picture is built on a child keyed by its kind and by whether a panel is open, so another face, or the same one making room
for a panel, comes in over the last; a resize lays the same one out again. Without a panel the line being sung stands
beside the title, over the faces that leave room for it (`Catalog.CaptionFriendly`, `Stage.PictureRules.ShowsCaption`).

Idle uses the engine's `PlayerChromeVisibility` with `PlayerChromeTiming.Default` (3000 ms), in every theme: the words, the
buttons and the cursor fade while music plays, and the title and the progress line stay (a music video that has the screen is
left alone: a hair of progress stays on the window's edge). A pointer move, a key or the wheel brings them back; an open menu
or tip, a scrub, a held button, a pause and the pointer resting on them hold them, and so do the panels one acts in (Up next,
the artist, the list of pictures). "Keep the controls on screen" (`stage.keepControls`) keeps them for good.

On a track change every colour cross-fades over 600 ms (`Stage.Tone.CrossFadeMs`): the clock fades `Slab.A/B/C/Deep` and
`Slab.Accent` from the colours *captured* at the change (a bound channel snaps, so the fade is the clock's). A gradient
cannot bind a colour: it carries the palette it was built with and is built again when a fade lands
(`Slab.PaletteEpoch`). "Change with the music" turns the palette's three colours on every eighth bar's downbeat
(`Visualizer.Moments`), over 900 ms.

### Settings keys (`Platform.Settings.cs`, one epoch: `Prefs.Stage.Epoch`)

| Key | Type | Default | Notes |
|---|---|---|---|
| `stage.picture` | int | −1 (never chosen) | `Stage.PictureKind` |
| `stage.coverPicture` | int | −1 | the picture the word Cover returns to |
| `stage.panel`, `stage.videoPanel` | int | −1 | `Stage.PaneKind` (0 none · 1 lyrics · 2 Up next · 3 artist); a music video keeps a panel of its own |
| `stage.pictureSpectrum` | int | −1 | `Stage.SpectrumStyle` (0 bars · 1 ring · 2 line · 3 off) |
| `stage.visualizer` | int | 9 (Bloom) | `Catalog.Coerce`d |
| `stage.sensitivity` | float | 1.0 | clamped to 0.3 – 1.5 |
| `stage.lyricsOverlay` | bool | true | the sung line over the visualizer |
| `stage.syncOffsetMs` | int | 0 | clamped to ±500; mirrored to the engine by `Playback.Audio.SetSpectrumOffsetMs` |
| `stage.calm` | bool | false | "Calm motion" |
| `stage.moments` | bool | true | "Change with the music" |
| `stage.heroMotion`, `stage.heroDim` | bool, int | true, 75 | the artist photo's slow pan and zoom, and its dimming (0 – 100) |
| `stage.lyricsSize` | int | 1 | the lyrics beside the picture: small, medium, large |
| `stage.keepControls` | bool | false | the controls never fade |
| `stage.tipSeen` | bool | false | the "Pick your visualizer" tip |

Until the first choice (−1) `Prefs.Stage` reads what an older version was left at (`stage.mode`, `stage.layout`,
`stage.spectrum`, `stage.heroLyrics`, `stage.theatre`, `stage.theatrePane`); nothing writes those. Settings › Lyrics & Now
playing › Full screen has a dial for every choice but the cover's memory and the video's panel. The mini player shares the
visualizers' settings (sensitivity, offset, calm, moments) and keeps its own picture (`mini.face`). **Prefs are never read on
a hot path**: each player reads them once per `Prefs.Stage.Epoch` into signals on its `Stage.StageCtx`, and the clock tick,
every bind thunk and every band loop read those.

## Keys on the stage

| Key | Does |
|---|---|
| `Esc`, `F11`, `F` | close the stage (its root takes them first; `Shell.ToggleVideoFullscreen` is `F11`'s unfocused fallback — `Shell.FrameRules.F11(isFullscreen, videoActive, stageUp)`) |
| `L`, `Q`, `A` | the lyrics, Up next, the artist: open the panel, or close the open one |
| `G` | the list of all pictures |
| `[` / `]` | the previous / next visualizer while one shows; with Shift the previous / next group |
| `M` | the mini player |
| `N`, `S` | next song; save |
| `Space` | play / pause, as on the player bar |
| `←` / `→` | seek back / on, as on the player bar (5 s, more while held; with Shift 1 s) |
| `↑` / `↓` | volume +5 % / −5 %, as on the player bar |
| media keys | arrive through SMTC regardless of focus — the stage needs no handler |

Any key, pointer move or wheel is idle activity. The doors in are the last button of the player bar, `F11`, the button in
Classic's title bar, the lyrics pane's header and a music video's "full screen" (one stage for all of them, on the video
when one is on); an empty stage opens too. Two clicks on whatever is no control leave it. Leaving restores the prior
window placement — a maximized window stays maximized.

## Diagnosing

**The card.** Settings › Help & about › Diagnostics › Playback runtime opens the `playback-diagnostics` page; the
"Fullscreen & visualizer" card (`Diagnostics.StageCard`) sits under the updates card and re-renders on every
`Stage.Diagnostics.Version` bump (Refresh re-reads the FFT figures). It follows the full screen, not the mini player:

| Row | Reads | Healthy on a real account |
|---|---|---|
| Picture | `Stage.Diagnostics.LastPicture · LastKind`, a dash while the stage is closed | |
| Panel | `LastPane` | |
| Lease tier | `LastTier` (`None` / `Level` / `Spectrum` / `Scope`) | the tier in the table above; `None` for a cover without a spectrum, when paused, under Connect and under reduced motion |
| FFT per publish | `SpectrumInfo.FftMs` | ≈ 0.0x ms |
| Output delay | `SpectrumInfo.AlignFrames` ("frames behind newest") and the endpoint's queue depth | a small non-zero number; the queue depth is a *diagnostic*, the spectrum is not aligned by it |
| Data source | `LastSource` | `Live` while playing on this PC; `Precomputed` / `TempoGrid` under Connect |
| Spectrum publishes | `PcmAudioSession.SpectrumPublishes` | rising while a spectrum lease is held |

**Log events** (category `stage`, from `Stage.Diagnostics` in `Shell/Stage.Host.cs`; the Debug ones need the Verbose
level in the log viewer):

| Event | Level | Fields | Meaning |
|---|---|---|---|
| `stage.enter` | Info | `cause` (`bar-expand`, `titlebar`, `f11`, `rail-header`, …), `picture`, `kind` | the stage opened |
| `stage.exit` | Info | `cause` (`escape`, `f11`, `exit-button`, `navigate`, `mini`, …), `picture`; elapsed = dwell ms | the stage closed |
| `stage.picture` | Debug | `picture` | the picture on screen changed (a pick, a word, a song without a Canvas) |
| `stage.panel` | Debug | `panel` | the panel on screen changed |
| `viz.pick` | Info | `kind` | a face was chosen |
| `viz.lease` | Debug | `tier` | the held lease changed (`None` / `Level` / `Spectrum` / `Scope`) |
| `viz.analysis` | Debug | `source` | the data source changed |

**Things that look like bugs and are not.**

- *The picture does not follow the volume slider, but it does follow the EQ.* The tap sits immediately before the master
  gain, after the EQ/limiter. Mute (or volume 0) is published as a flag, and the picture then runs on the song's own data.
  The one scoped exception: under a plain `Level` lease (Bloom, Timeline, Type) the RMS is post-gain and *is* volume
  dependent; `SpectrumInfo.WindowRms` under a spectrum lease is pre-gain.
- *The sync offset.* Positive reads the analysis window earlier — Bluetooth headphones usually want a positive value. A
  negative offset **saturates at the newest rendered sample**, so it never blanks the picture; it just stops moving the
  window later than "now".
- *Minimizing or cloaking the window (Win+D, a virtual-desktop switch) pauses the clock* — `viz.lease` logs `None` and
  the lease is dropped — and restoring resumes it. A window **covering** Wavee does not pause it, and neither does
  alt-tab: "covered" is not observable on Wavee's composition swapchain, and the stage does not claim it
  (`InputHooks.WindowOccluded` follows `ISwapchain.IsOccluded`: minimized/cloaked/hidden only).
- *Reduced motion (the OS setting) stops the clock and the leases*; the faces render their rest pose and the colours land
  on their targets at once.
- *`--fake`*: the silent endpoint renders silence, so no live sound ever moves a face: it rests, or runs on the fixture's
  own data (a waveform and a tempo, no beat grid). It shows layout, colours and the rest pose; motion needs a real track.

## Adding a face

1. **Name it.** Append a `Visualizer.Kind` int (never renumber — it is persisted), bump `Catalog.Count`, place it in
   `Catalog`'s shown list inside its group (`GroupOf`), and give it a `NeedsOf` entry; then answer `UsesSeries` if it draws
   through `SeriesEl`, `IsFramed` if it has edges of its own, `IsPhotos` if it is made of photographs, `CaptionFriendly` if
   the sung line may not stand over it, and `Physics` if its preview would be a simulation. Add `stage.viz.<kind>`,
   `stage.vizSub.<kind>` and `stage.vizTip.<kind>` to the loc files (`en-US`, `nl`, `ko-KR`) and to the three maps in
   `Visualizer.Gallery.UI.cs`. The list of pictures, the mini player and the Settings dial follow `Catalog.Shown`.
2. **Fold it in CORE** (`Visualizer.cs`). A static fold of the normalised bands (`Model.Level` / `Peak`, the low/mid/high
   averages, the position, the beat phase) into preallocated arrays or scalars on `Visualizer.Frame`, called from
   `Model.Tick`; a simulation is a body in `Visualizer.Particles.cs`, exact in time. No LINQ, no closures, no allocation
   after the constructor. Without a source it must *rest* (decay to the floor), never synthesise motion.
3. **Give it signals** (`Visualizer.UI.cs`). Scalars become `FloatSignal`s on `Slab`; a polyline becomes a
   `SeriesSource` (a fixed-capacity `float[]` plus a `Version` the bind thunk reads; `Publish()` bumps it), a cloud of
   marks an `InstanceSource`. The clock writes them all inside its one `Runtime.Batch`, each compared before it is
   written.
4. **Build it once, bind it.** The face is a `Visualizer.Face(Kind, Slab, in Palette, in FaceSpec)` arm whose nodes bind
   `Prop.Of(() => slab.X.Value)` on `Transform` / `Opacity` / `Fill` (or `SeriesEl.Samples`). Component props freeze at
   mount, so a face never takes data as a field — only signals and thunks. Centre the subject with `FaceSpec.Subject`, and
   draw the tile's variant (`Preview`: fewer parts, no blur; `Poster`: no simulation, no ticker).
5. **Mind the budgets.** One node per cloud of marks, never one per mark; the clock ticks once a frame, so scalar maths
   only, `Peek`, never `Value`, inside the tick, and zero allocation per tick.
6. **Declare what it needs and nothing more.** The kind's `Need` is what `Demand.For` turns into a lease; a face that
   can run on kind-237, the beat grid or the level tap should not hold a spectrum lease.
7. **Walk it.** `dotnet run --project src/apps/Wavee -- --fake` for the rest pose, then a real local track for the live
   motion (the Diagnostics card should show the tier you declared), at 1440×900, 2560×1080, upright and 640×400, with and
   without a panel, and as the mini player's picture.
