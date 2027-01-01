# Wavee 0.4.1 · Headless host, local API, CLI, MCP and library automation

**Proposed design for the scheduled 0.4.1 release.** Baseline `release/0.4.1` at `530496656`; release PR
[#369](https://github.com/christosk92/WaveeMusic/pull/369) (draft). Revised 2026-11-29 after protocol, platform and
codebase research; §13 lists what changed and why.

Wavee becomes a **host with one documented local API**. The desktop UI is one client of that host. The others are a
`wavee` command line, an MCP adapter for agent hosts, and UIs other people build. The host runs with its window, parked
in the tray, or **headless**: no window and no GPU work, while Spotify Connect, media keys, library sync and automation
keep running. Every capability ships as a host operation first and then appears on each surface, so the CLI, MCP and a
custom UI can never drift from what the app itself does.

The first complete workflow stays "put my Liked Songs into genre playlists inside a Liked Songs folder and keep them up
to date." The same operations answer a question, change playback, build a queue, file playlists and maintain another
grouping without a tool or command per sentence.

## 1. What people can do

| Request | What happens | What persists |
| --- | --- | --- |
| Agent: “What’s playing, and what comes after it?” | Read the playback and queue state (MCP resource, or `wavee_read` on a tool-only host). | Nothing |
| Shell: `wavee status`, `wavee pause`, `wavee queue add --local --minutes 40` | The same host operations an agent uses, printed as text or `--json`. | As for the agent |
| “Run Wavee on my music PC without a window and control it from my phone” | `wavee host start` starts the host headless. Spotify Connect, media keys and the local API work; `wavee open` hands off to the full UI (§2.1). | The host’s mode setting |
| “A now-playing display on my second screen” or a whole replacement UI | A third-party app pairs once as a client, reads state and listens to events over the local API. | One paired client and its scopes |
| Script: “log every track I play” | `wavee events --follow --topic playback --json` | Nothing |
| Install only the CLI, then tell an agent “set up Wavee for me” | `winget install` the CLI download (§2.4). The agent runs `wavee setup`, starts the host, relays the sign-in code to the user and prints its own MCP configuration. | A signed-in headless install |
| “Queue about 40 minutes from my local library. Skip anything already queued and let this track finish.” | Search indexed local tracks with durations. Read the upcoming queue. Append the chosen handles in one ordered batch with deduplication and an expected queue revision. Report the duration actually added. | One queue edit |
| “Tell me when this track changes, including if I skip it from my phone” | A live client listens to playback events (CLI, custom UI, or an MCP host that acts on subscriptions). A tool-only agent calls `wavee_changes` with a bounded wait. Compare playback instance and owner; separate a known transition reason from an unknown remote one. | A live listener, nothing durable |
| “Play my Road Trips playlist” | Resolve the name to one playlist handle (or ask), then `play` it on this device. | Nothing |
| “Wavee, play my daylist” · `wavee play daylist` | The resolver (§3.4) knows daylist and resolves it to the current edition at play time. | Nothing |
| “Play my most played playlist” | No such Spotify stat exists, so the resolver offers its two honest readings: Spotify’s On Repeat playlist, or the playlist played most often in Wavee’s recent history. The agent or the CLI picks one, or asks. | Nothing |
| “Play some Radiohead”, “play the new Fontaines album” | Catalog search through the same resolver, then `play`. | Nothing |
| “Turn shuffle off and pause in 30 minutes” | Set the explicit shuffle value and arm Wavee’s existing sleep timer. Read back both. | Two session-scoped actions |
| “While I’m listening on this PC, keep 30 minutes of local music queued. Top it up when I’m under ten.” | Preview a `maintain_queue` rule bound to this device and listening session. | A session-limited rule, visible in Automations and `wavee rules list` |
| “File these three playlists under Road Trips” | Resolve the playlists and folder, preview one move against the rootlist head, apply once approved. | One library edit |
| “Split my liked songs into playlists by decade” | Preview `group_tracks` with `groupBy = release_decade`, `mode = once`. | One job |
| “Group all my liked songs by genre under Liked Songs. Keep it that way.” | Preview `groupBy = liked_filters`, `genreOnly = true`, `mode = continuous`: the buckets are the genre filters Liked Songs already shows. Approval creates a durable rule. | One rule, its destination IDs and its reconciliation history |
| “Let me know when organizing is finished” | Watch or re-read the operation status. Wavee shows completion itself even when the agent has gone. | The rule survives either way |

The agent host’s model interprets language and picks typed operations; the CLI and custom UIs pick them directly. Wavee
resolves entity references, evaluates filters and applies actions. An ambiguous name yields candidates to choose from
(an MCP host that supports elicitation shows them as a form, §5). “Clean up my library” needs clarification about the
source, the change and whether to maintain it. A single imperative means one-time intent; “whenever”, “keep in sync” or
an explicit choice selects continuous mode. Installing a continuous rule always needs a human approval that a model
cannot give (§3.5).

## 2. One host, many clients

```text
   Wavee host: Wavee.exe (desktop) or wavee-host.exe (CLI download), one per Windows user and profile
                    +-----------------------------------------------------------+
 desktop UI  -------|-- in-process --+                                          |
 (optional)         |                +-- operation dispatcher (UI thread)       |
                    |                |     playback / queue / local index       |
 wavee CLI  ---+    |                |     library edits / rule worker          |
 custom UIs ---+----|-- Host API ----+   state projections, change feed, events |
 wavee mcp  ---+    |   named pipe       approvals, client grants, audit        |
   |                |   JSON-RPC 2.0     Spotify session, Connect device, SMTC  |
   '-- MCP stdio    +-----------------------------------------------------------+
       to agent hosts                     existing Spotify and store adapters
```

### 2.1 Host modes

| Mode | How it starts | Window and GPU | What runs |
| --- | --- | --- | --- |
| Desktop | Start menu, `wavee open`, a `wavee://` or `spotify:` link | Window, swap chain, frames | Everything |
| Tray | Close the window with tray enabled, `--tray`, `Tray.StartHidden` | Window hidden, not destroyed. The AppHost parks and paints nothing, but the device, swap chain, glyph atlas and about 144 MB of driver heaps stay (`docs/guide/hidden-memory.md`). | Everything except painting |
| Headless | `wavee host start`, `Wavee.exe --host` (name in §12), the sign-in startup task when its setting says “headless”, or `wavee-host.exe` from the CLI download (§2.4) | No FluentGpu window, no D3D device, no AppHost | Session, playback, Connect, SMTC and media keys, library sync, rules, Host API |

**The core already runs without a window.** `Wavee.exe --headless` (`Screens/Diagnostics.Probe.cs`) shows it: no window,
no D3D device, no AppHost. It resumes the stored credential, plays through WASAPI, runs library sync and the local
library, and can announce itself to Connect. Every hop to the single writer goes through settable posters
(`Playback.ToUi`, `Spotify.Post`, `Store.Post`, `Palette.Post`). The core’s reactive watchers own private
`ReactiveRuntime`s that flush through those posters, so nothing needs a render loop. Audio never touches a window, the
engine opts the process out of power throttling (`FluentGpu.Windows/Wasapi/PowerThrottling.cs`), and
`Playback.FrameNowMs` runs on QPC. In the September memory capture graphics was 304 of 483.5 MiB retained, so a headless
host should sit far below tray mode. Nobody has measured it yet; slice 1 does.

**What the supported headless host still needs** (slice 2):

- **One boot.** The probe’s `HeadlessHost.Run` hand-copies a subset of `App.BootCore`. Build the supported mode as a
  service profile of `BootCore` instead: the same steps in the same order, without `Shell.InstallUi` and the page
  installers. It keeps the real settings and credential stores, `Store.Use`, the private key path, playback modules, crash
  reporting, the updater and session restore, all of which the probe leaves out.
- **A pumping writer thread.** Run the single writer on an STA thread that pumps Win32 messages, not the probe’s
  `BlockingCollection` loop. That thread owns a hidden top-level window for SMTC (`Playback.Os` needs one, and media
  keys only arrive through SMTC) and for the single-instance handoff, plus the tray icon when it is shown.
- **Effects that live under the GUI root.** The tray watch, the ambient power interval, the palette filler and the
  AI-lyrics drivers (`Shell.Host.cs`) move to a standalone runtime or stay GUI-only.
- **Core calls into UI.** `Spotify.Library` calls `Notify.Say` (16×) and `Sidebar.LibraryWrites`,
  `Spotify.Decode.Browse` calls `Shell.Omnibar`, and `Spotify.Session` calls `Shell.PlayLog`. Route these through events
  the UI subscribes to, or make them no-ops when no UI is mounted.
- **Keep-awake.** It starts only in `Playback.Os.Activate`; the host starts it with playback.

**Rules for every mode.** One host per Windows user and profile. The single-instance gate
(`FluentGpu.WindowsApi/Activation/SingleInstanceGate.cs`, names from `Platform/InstanceIdRules.cs`) finds the primary
by its `FluentGpuWindow` window and forwards with one-way `WM_COPYDATA`. The headless host registers the same instance
tag on its hidden window so a second launch still finds it; the CLI talks over the Host API pipe instead. A second host
on the same profile is refused. Playback, rules and the API never depend on a window being visible. `wavee host stop`
and the tray’s Quit end the host.

**Showing the UI from headless.** The end state is attaching a window to the running core in-process. The engine’s
`FluentApp.RunCore` starts its own `fgpu-ui` thread and joins it, so that needs a fluent-gpu entry point that runs the
window on the caller’s writer thread, or the posters moving to `fgpu-ui`. Mounting a host over a long-lived core
already works offscreen (`Shell.Headless.Mount/Dispose`, `PosterSeams.Capture/Restore`, `AppHost.HandOffPosts`). For
0.4.1, `wavee open` on a headless host is a **hand-off**: the host saves the session (position, queue, context) and
exits, then the desktop app starts on the same profile and restores it, with a short audio gap. Closing the desktop
window goes to tray as today, or hands back to headless when the setting says so. The in-process attach is its own
fluent-gpu PR after 0.4.1 (§12).

**Sign-in without a UI.** `Spotify.SignIn.Start` already takes `SignInMethod.Browser` (PKCE with a `127.0.0.1`
loopback) or `SignInMethod.DeviceCode`, and `SignIn.State` carries `UserCode`, `VerificationUri` and
`VerificationUriComplete` (`Spotify/Spotify.OAuth.cs`, `Spotify.Session.cs`). `wavee login` uses the device code by
default: it prints the URL and code, so the user can approve on a phone and an agent can relay the step. `--browser`
uses the loopback flow on this machine. The reusable credential is stored as today (`store.json`, DPAPI). With nothing
stored, the probe exits 67 and `Login()` only asks the GUI to prompt; the host instead publishes `sign_in_required` in
`wavee://state/host`. Never point experiments at the owner’s live profile; use a separate `--profile`.

**Spotify Connect.** Wavee is a cloud Connect device (`Spotify/Spotify.Connect.cs`, announced on Online), named
`<MachineName> - Wavee`. There is no zeroconf, so the phone must be signed in to the same account. The supported host
uses the profile’s real `device.id`; the probe’s separate `device.id.headless` stays with the probe.

**The existing `--headless` probe** (`Screens/Diagnostics.Probe.cs`, `Diagnostics.Headless*.cs`, `ops/headless/`) skips
the single-instance gate, so it runs beside a GUI on the same profile. Its pipe has no ACL, its settings writes go to an
overlay, it exits at end of input, and it ships in Release builds. Rename it `--probe`, keep its verbs and scripts for
audio and sync work, make it refuse a profile whose host is running, and give its pipe `PipeOptions.CurrentUserOnly`.

### 2.2 Host API

The Host API is the product contract. MCP, the CLI and custom UIs are projections of it, generated from the same
operation definitions (§3).

| Property | Decision |
| --- | --- |
| Transport | Named pipe `\\.\pipe\Wavee-<user SID>-<instance id>-api-v1`. Pipe names are machine-wide, so the SID keeps two signed-in users apart; the instance id keeps `--profile` hosts apart. |
| Framing | UTF-8 JSON-RPC 2.0, one message per line (the same framing as MCP stdio, `--inspect` and the probe). Reuse `Wavee.Sdk`’s `JsonRpcConnection` (stream-agnostic, AOT-safe, cancellation, id handling) with a line framer. The module SDK keeps its `Content-Length` framing on its own interface. |
| Server creation | `FILE_FLAG_FIRST_PIPE_INSTANCE` on the first instance so another process cannot squat the name; DACL for the current user only (`PipeOptions.CurrentUserOnly`); `PIPE_REJECT_REMOTE_CLIENTS`. |
| Client check of the server | `GetNamedPipeServerProcessId`, then confirm the process image is the host of the same install: the package’s `Wavee.exe`, the zip folder’s `wavee-host.exe`, or the build output in dev runs. |
| Server check of the client | `GetNamedPipeClientProcessId` and the image path, used to recognise the same install’s `wavee` exe and to label the audit log. |
| Why not loopback HTTP | No port to collide or guess, no browser-reachable endpoint (CSRF, DNS rebinding), OS access control for free. go-librespot’s local REST API, for comparison, has no authentication at all. A loopback WebSocket bridge for browser-based UIs (token plus Origin allowlist, off by default) is a later, separate decision. |
| Artwork and binary | No binary on the API. `display` projections carry artwork as HTTPS image URLs or, for local files, a host-served thumbnail path inside the package’s cache. |
| Versioning | `host.discover` returns API versions, host mode, account state, the operations this build advertises, and a schema hash. Additive changes keep `v1`. A breaking change opens `-api-v2` beside `v1` for at least one release. `wavee api schema` prints the generated OpenRPC document. Operations can be marked `experimental`. |

### 2.3 Clients, grants and approvals

The pipe ACL is the security boundary: only the signed-in Windows user, locally. Inside that boundary, grants decide
**what each kind of client may do**. They protect against a model’s mistakes and prompt injection. They are not a
defence against other code running as the same user, which can already drive any app the user can, and Settings says so.

| Client kind | Identified by | Default rights |
| --- | --- | --- |
| Desktop UI | In-process | Everything |
| CLI (`wavee …`) | The same install’s `wavee` exe (client image check) | Everything the user can do, except approving from a non-interactive console (below). Settings can turn CLI control off. |
| Agent (`wavee mcp`) | Same exe in MCP mode; it connects as kind `agent` | Only the scopes enabled under Settings > Agent access. Never approves. |
| Paired app (custom UI, script) | A token issued once by Settings > Clients or `wavee clients add <name> --scopes …` in an interactive console; the host stores only its hash | The scopes chosen at pairing; may hold `approve` only if the user ticks it. Revocable per client. |

Scopes: read state, song details (§12), local search, playback, queue, one-off library edits, automation rules,
approve, manage clients. Grants and the account generation are re-checked on dispatch, on event delivery and at
approval. Revocation closes that client’s listeners and abandons its unapproved previews. Approved rules keep their own
owner, pause and stop controls.

**Approvals (§3.5)** come only from a channel a model does not operate: the review sheet in Wavee’s UI, `wavee approve
<id>` run in an interactive console (confirmed on the console, refused with redirected input), or a paired app that
holds `approve`. An MCP host’s elicitation form can carry a one-off library edit’s confirmation when the user turns that
on, never a continuous rule. Headless users approve through the CLI or their own paired UI.

**On-demand start.** When the host is not running, every client gets `APP_CLOSED` (CLI exit code 3). Setting “Start
Wavee in the background when a client needs it” (off by default) lets the CLI and `wavee mcp` start a headless host
instead.

### 2.4 Distributions

| Download | Contains | Install and update | For |
| --- | --- | --- | --- |
| Wavee | MSIX x64/ARM64 on the feed and the Store: `Wavee.exe` (host and UI) and the `wavee` CLI behind an app execution alias | As today | Everyone |
| Wavee CLI | Zip x64/ARM64 on the GitHub release, listed in winget as a portable package: `wavee.exe` (CLI and MCP adapter) and `wavee-host.exe` (host without the UI) | `winget install` and `winget upgrade`; the zip for manual installs | Music PCs, servers, scripts, agents and people building their own UI |

**A host without the UI.** `wavee-host.exe` is a new `Wavee.Host` project that references `Wavee.csproj` the way
`Wavee.LyricsLab` already does, with its own `Main` that boots the service profile (§2.1) and never reaches
`Shell.Run`. NativeAOT with `TrimMode=full` then drops what that entry point cannot reach: pages, themes, the renderer.
The UI code that core code still calls (Shell, Sidebar, Notify) stays in the binary until those calls go through events.
Slice 1 records the binary size and confirms that no D3D code runs. A host with no UI code at all needs the core split
out of `Wavee.csproj` (`Entities/` mixes stores with 76 page files, and signals live in `FluentGpu.Engine`). That is a
later refactor, not 0.4.1. The CLI host carries the same private key path as the desktop build, added
by the release runner.

**Unpackaged differences.** The zip has no package identity. Settings and files live in the real `%LOCALAPPDATA%\Wavee`
and `HKCU\Software\Wavee`, not in the package’s virtualized copies, so the CLI install and the desktop app keep
separate profiles. They share the single-instance name, so only one host runs at a time, and `wavee status` names the
install that answered. Without a package there is no startup task (`wavee host autostart on` writes a per-user Run
entry instead) and no toasts (events only).

**“Set up Wavee for me.”** The CLI is built to be driven by an agent after a CLI-only install:

```text
$ wavee setup --json
{"host":"not_running","signedIn":false,"output":"default","agents":[],"next":["wavee host start","wavee login"]}
$ wavee host start
$ wavee login
Open https://www.spotify.com/pair and enter ABCD-EFGH (expires in 10 minutes). Waiting...
Signed in. This PC is the Connect device "MUSIC-PC - Wavee".
$ wavee mcp config --client claude-code
claude mcp add --scope user wavee -- wavee mcp
```

- `wavee setup` reports what is missing and the next commands, and changes nothing.
- Every step is idempotent and has `--json`.
- Nothing prompts unless stdin is a console; `--no-input` turns prompts off.
- The one human step is approving the sign-in code, which the agent relays.
- `wavee mcp config --client claude-code|claude-desktop|vscode|generic` prints the exact command or snippet; it never
  edits another app’s files.
- `wavee help --json` lists every command with its arguments.
- The MCP `server/discover` result carries `instructions` that teach a model the tools, and `wavee skill` prints an
  Agent Skill (`SKILL.md`) for hosts that load skills.

## 3. Operations

One table of operation definitions generates the Host API methods, their JSON Schemas, the CLI verbs, the MCP tools,
the permission map and the documentation examples. Each definition supplies its arguments, scope, target identity,
idempotency policy, result variants and whether it mutates.

| Group | Operations | Notes |
| --- | --- | --- |
| `host` | `discover`, `status`, `open`, `quit` | `open` shows the UI of a tray host, hands off from a headless one (§2.1), and answers `UI_NOT_INSTALLED` on the CLI download. |
| `state` | `read`, `changes`, `listen` | `read` returns a snapshot by URI (§4). `changes` returns bounded committed changes after a cursor and can wait up to 50 s for the next one. `listen` opens an event stream for chosen topics. |
| `search` | `resolve`, `tracks`, `playlists`, `folders` | `resolve` turns what a person calls something into ranked handles (§3.4). The others take a typed source (`local`, `liked`, `library`, `made_for_you`, `recent`, `catalog`), text, filters (duration range, indexed metadata), sort, cursor and limit. Names resolve inside Wavee and return handles or candidates. |
| `playback` | `play`, `pause`, `resume`, `skip`, `previous`, `seek`, `set_shuffle`, `set_repeat`, `set_volume`, `set_sleep_timer` | Target `this_device` only. Expected playback revision and a mutation ID. Absolute seek, explicit shuffle/repeat values, bounded volume, sleep timer preset (15/30/45/60 min), end-of-item or off. `play` takes a handle from search or a Spotify link. Owner/device restrictions and control locks surface as errors. |
| `queue` | `append`, `move`, `remove` | Ordered track handles for append; stable queue-entry handles for move/remove. Expected revision, mutation ID, `skipAlreadyUpcoming`. The queue’s existing refusals apply (§3.3). |
| `library` | `preview`, `submit` | Create folder, create playlist, file playlists, add/remove playlist items, save/unsave tracks. `submit` turns a preview into an approval request. |
| `rules` | `preview`, `submit`, `pause`, `resume`, `stop`, `reconcile` | Template, typed source, grouping, destination and mode. `reconcile` schedules one deduplicated catch-up. `stop` detaches the rule and keeps its playlists. Widening scope needs a new preview. |
| `approvals` | `list`, `approve`, `reject` | Operator channels only (§2.3). |
| `clients` | `list`, `add`, `revoke` | Operator channels only. |
| `auth` | `status`, `login`, `logout` | `login` returns the device code and verification URL, or the browser URL with `--browser`. |

Rule and operation status are reads (`wavee://automation/rules/{id}`, `wavee://operations/{id}`), not extra verbs.

### 3.1 Projections and Spotify content

Every result is built from one of two projections. `opaque`: handles, states, revisions, counts, durations, progress.
`display`: adds titles, artists, album, artwork URL, release year and local file tags. The desktop UI, the CLI and
paired apps get `display`. Agents get `display` only with the **song details** scope, whose default is an owner decision
(§12): Spotify’s Developer Policy forbids ingesting Spotify Content into an AI model, and the “what’s playing” example
needs names to be useful. Without that scope an agent still searches, queues, skips and organizes through handles, and
Wavee shows the names in its own UI. Account identities, provider tokens, raw file paths, backend URIs, lyrics and audio
never leave the host on any projection. [Spotify Developer Policy](https://developer.spotify.com/policy)

### 3.2 Calls, limits and errors

Use opaque stable handles with separate types for entity, playlist row, queue row, rule, operation and cursor. Defaults:
50 search rows (at most 100 per page), 100 items per interactive edit, 256 KiB per message. “All liked songs” is a
server-side selector and can exceed the interactive edit limit. Return `nextCursor` and completeness; tie page cursors to
a view revision; an expired or invalidated cursor needs a fresh read.

Domain failures are results with a machine-readable code, retry guidance and sanitized text (MCP: `isError: true`).
Malformed envelopes and unknown methods are JSON-RPC errors. Codes include `APP_CLOSED`, `AMBIGUOUS_TARGET`,
`STALE_REVISION`, `FOREIGN_OWNER`, `PERMISSION_DENIED`, `SOURCE_INCOMPLETE`, `REPAIR_REQUIRED` and
`APPROVAL_REQUIRED`. A retried mutation with the same ID and body returns the first result; the same ID with different
arguments fails. A non-durable playback command whose result is unknown across a host crash returns `outcome_unknown`
with a fresh state read before any new command.

### 3.3 Playback and queue writes

Playback and queue operations run through the existing command/reducer on the UI thread and respect current ownership.
An implicit device switch is rejected. `Queue.AddToQueue` neither deduplicates nor caps, so the operation reads the
full upcoming queue, removes duplicates and applies the bound itself. Immediately before writing, revalidate owner,
queue/track revision (`Queue.Version`), cursor and entity availability; the queue’s own refusals (history, the current
row, a foreign owner on screen) stay authoritative. Append through the existing ordered insertion, call
`QueueVerbs.Changed()` once, report accepted and skipped counts. Agent writes never go to the remote viewer path.
Shuffle and repeat use the target-state setters `Playback.SetShuffle` and `SetRepeat`, never the toggle verbs, so a
retry cannot flip a value back; DJ locks (`Playback.LockedToggles`) answer `LOCKED`.

### 3.4 Resolving what people call things

“Play my daylist”, “my liked songs”, “Discover Weekly”, “my DJ”, “that playlist I keep playing”: people name things
by role, not by title. `search.resolve` takes free text and returns ranked candidates, each with its source and why it
matched, in this order:

1. **Shortcuts**, matched on a small fixed vocabulary in every shipped language: Liked Songs, daylist, DJ, Discover
   Weekly, Release Radar, On Repeat, Repeat Rewind, Daily Mix 1–6, “recently played”, “what I was just playing”.
   Made-for-you items come from the Home sections Wavee already loads (`FetchEdge.HomeSections`). Daylist resolves to
   the **current edition** when played (`Entities/Daylist.cs` already knows rollover and late editions), so a handle
   taken at 08:59 still plays the right one at 09:01.
2. **The user’s library**: rootlist playlists and folders, pins, saved albums, followed artists, exact titles first.
3. **Recent history**: the recents snapshot (`FetchEdge.Recents`, with played-at times). `sort: most_played` ranks its
   contexts by plays in the snapshot window and says how long that window is. Spotify does not expose a personal
   “most played playlist”, so “my most played playlist” returns On Repeat (Spotify’s own “most played lately”) and the
   top recents context, labeled as such, never a made-up statistic. `Track.PlayCount` is Spotify’s global count and is
   never presented as the user’s.
4. **Catalog search** (`FetchEdge.SearchResults`) for artists, albums, tracks and public playlists.

One clear winner plays directly. Otherwise the agent gets candidates (as an elicitation form where supported, §5), and
the CLI prints a numbered list, or with `--first` takes the top one. Resolution happens inside Wavee, so it works even
when an agent lacks the song details scope (§3.1): the agent sends “daylist” and gets back a handle it can play. No model
runs inside Wavee. The CLI resolves with this table alone, and looser phrasing is the agent host’s job.

### 3.5 Preview, submit and approval

```json
{
  "op": "rules.preview",
  "template": "group_tracks",
  "source": { "kind": "liked_tracks" },
  "groupBy": "liked_filters",
  "genreOnly": true,
  "destination": { "kind": "new_managed_folder", "name": "Liked Songs" },
  "mode": "continuous"
}
```

A preview returns a `previewId`, expiry, source and destination revisions, estimated changes and the review location
(`wavee://review/{previewId}`, which opens the native sheet). `submit(previewId, mutationId)` returns
`awaiting_approval` and an operation ID. An MCP host that negotiated the Tasks extension gets a task instead, `working`
with the status message “Waiting for approval in Wavee”, completing when the change is applied or rejected. The caller
can poll, cancel its wait or disconnect; an approved job has its own lifetime. A preview is bound to the profile,
account, client grant and normalized operation. Default expiry is ten minutes. If the account, destination, permissions
or visible effects change before approval, recompute and show the changed preview.

## 4. Live state

Use addressable snapshots for reads, cheap invalidations for live clients and bounded change history where a client
needs to explain *what* changed. Events reach Host API listeners and MCP subscriptions from the same committed feed. An
event can wake a client; whether an agent host then invokes its model is the host’s decision. Wavee runs approved
automation with no client connected at all.

| Resource URI or template | Published view | Changes that wake a listener |
| --- | --- | --- |
| `wavee://state/playback` | Playback instance, current item handle (names under `display`), phase, position anchor, duration or live window, rate, repeat, shuffle, sleep timer, granted controls | Item transitioned, play/pause, seek landed, buffering/recovery, rate/mode changed, sleep timer armed/fired |
| `wavee://state/output` | Opaque active device, local/remote/idle owner, volume, mute, fixed-volume flag | Active device changed, owner transferred, volume settled, output constraints changed |
| `wavee://state/queue` | Order, explicit user section and upcoming context, completeness, page cursor, queue revision | Append, move, remove, cursor advance, context replacement, remote queue refresh |
| `wavee://state/library/liked`, `wavee://state/library/folders` | Collection/rootlist revision, completeness, counts, sync state | Confirmed membership changed, folder moved/renamed, snapshot rebuilt, source became stale |
| `wavee://state/library/local` | Local index generation, scan state, allowed counts | Scan committed, indexed file added/removed, availability changed |
| `wavee://state/playlist/{id}` | Authorized row projection, destination head, editability | Accepted membership edit, order change, permissions changed, destination missing |
| `wavee://state/host` | Host mode, window shown, account state, sign-in needed | Mode changed, signed in/out, account switched |
| `wavee://automation/rules`, `wavee://automation/rules/{id}`, `wavee://operations/{id}` | Rule state, job progress, pending verification, last completed sync, repair action | Rule created/paused, progress checkpoint, job settled or needs attention |

These URIs share the `wavee://` scheme with deep links (`Shell/Shell.cs`, `Shell.DeepLink`). Teach the deep-link parser
to route them to the matching screen so a host that opens one shows the right view, and to ignore the rest; they must
never reach a verb such as `pause` or `quit`.

A snapshot carries `viewVersion`, `epoch`, `revision`, `cursor`, `freshness` and the projected data. Validate every
dynamic ID against the client’s grant and account.

### 4.1 Change feed

Keep a monotonically increasing sequence per account, topic and producer epoch. In one serialized commit, update the
projection, append its small typed change record and advance its cursor before scheduling delivery. A change page
covers `(after, through]` with `nextCursor` and a fixed high-watermark. Start with a ring of 2,048 changes per topic.
When a cursor is too old, from another epoch or its scope was replaced, return `reset_required` and the snapshot URI.
Rules keep their own durable reconciliation checkpoint and never depend on this ring. Apply scope filters before
serialization and purge pending deliveries on revocation.

**Listening.** `state.listen` (Host API) and `subscriptions/listen` (MCP) follow the same order: the server installs the
authorized filter and first acknowledges the accepted subset; the client then reads its snapshots, keeping
invalidations that arrive meanwhile, and re-reads anything dirty until caught up, which closes the startup race. A
committed change marks its URI dirty and sends one invalidation (MCP: `notifications/resources/updated` with the URI and
subscription ID). The client reads the latest snapshot or asks for changes after its cursor. A slow consumer receives
coalesced invalidations; if its bounded buffer cannot drain, the stream closes and the client reconnects. After EOF,
restart or disconnect the client listens again and reads again; old subscription IDs mean nothing on a new connection.

**Waiting without subscriptions.** `state.changes` with `waitMs` (at most 50 s) returns as soon as the topic’s cursor
moves past `after`, or empty at the deadline. This is how a tool-only agent follows playback without polling: each call
blocks inside the host, and the bound stays under common host tool timeouts.

### 4.2 Live playback semantics

Track `playbackInstance` separately from track identity; the same track can repeat or be queued twice. Derive it from
the reducer’s load generation (`State.LoadEpoch`, today read only through `Snap()`) and cursor identity, and give remote
observations a separate owner generation. Publish after the reducer commits a coherent frame. Read `Playback.Snap()`,
`Playback.Timeline.TryRead` where it applies, and the existing signals for transport, seek, queue and output capability. Use the actually observed active item and phase.
During crossfade publish one committed item transition. Never infer a natural finish from a missing item or an
approximate wall clock.

| Situation | What a client receives or does |
| --- | --- |
| Steady playback | `positionMs`, `sampledAtUtc`, `rate`, phase, optional duration/window. Derive position at read from Wavee’s monotonic timeline. Clients animate from their own receipt time and re-anchor on read. Playback seconds never fill the change history or send events. |
| Pause, buffer, seek, rate change | Freeze or replace the anchor and bump the control revision for semantic changes. `seek` acknowledges acceptance separately from a landed seek. A superseded seek never publishes the old target as current. |
| Next track, repeat, manual skip | Bump the playback instance at the committed transition. The reason comes from `State.StartReason` (TrackDone → `finished`, ForwardButton/BackButton → `skipped`, ClickRow/PlayButton → `started`, TrackError → `error`); `Remote` and a remote state with only a new item give `unknown`. |
| Volume drag, mute, shuffle, repeat | Coalesce drags and deliver the final value. Represent explicit settings and current capabilities, including fixed volume and locks. Volume revisions stay separate from the song guard for a skip. |
| Device handoff, remote pause, reconnect | Publish observed ownership and active output, invalidate the prior command target, mark stale mirrors during reconnect. An instruction to pause this PC never pauses a new owner on a phone. |
| Live, unknown-duration or unseekable stream | Expose seekable range and allowed verbs when known. Reject a position outside the window. Unavailable timing is null. |
| “Pause at the end of this item” | Set `SleepTimer`’s end-of-item mode under the current item and owner guard and expose the armed state. Today it also fires when the deck moves to any other item, so a skip pauses; say so in the result. The timer has no owner or account guard and is not persisted: add the guard so an agent-armed timer disarms on account or ownership change. |

A multi-step request uses these pieces independently. “When the queue changes, tell me what’s next”: a live client
listens to the queue and reads its first upcoming entry. “Pause in 30 minutes”: one timer call, after which the client
can exit. A new persistent trigger needs a typed trigger, stable identity, catch-up behavior, permission and a Wavee
handler. Nothing needs to poll playback to keep a timer or rule alive.

## 5. MCP adapter (`wavee mcp`)

`wavee mcp` is the CLI exe in MCP mode: an MCP stdio server that translates to the Host API as an `agent` client. It
holds no state of its own.

**Wire.** Target **MCP 2026-07-28**, the stateless revision: no `initialize` handshake, protocol version and client
capabilities in each request’s `_meta` (`io.modelcontextprotocol/protocolVersion`, `…/clientCapabilities`,
`…/clientInfo`), `server/discover` (servers MUST implement it), `resultType` on every result, and `ttlMs` plus
`cacheScope` on discover, list and read results. Personal state uses `cacheScope: "private"` and `ttlMs: 0`; tool and
template lists may cache longer. On stdio: one UTF-8 message per line with no embedded newlines, nothing but MCP on
stdout, diagnostics on stderr, exit when stdin closes. `ping` and `logging/setLevel` no longer exist; a missing
resource is `-32602`. [Changelog](https://modelcontextprotocol.io/specification/2026-07-28/changelog) ·
[stdio](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports/stdio)

**Subscriptions.** `subscriptions/listen` replaces `resources/subscribe`. The client opts into
`resourceSubscriptions` (URIs) and `resourcesListChanged`; the server first sends
`notifications/subscriptions/acknowledged` with the accepted subset, and every notification carries
`_meta["io.modelcontextprotocol/subscriptionId"]`, the listen request’s JSON-RPC id. On stdio the client cancels with
`notifications/cancelled` and must re-send the listen after a reconnect. Advertise `resources.subscribe` and
`resources.listChanged` only once delivery works. [Subscriptions](https://modelcontextprotocol.io/specification/2026-07-28/basic/patterns/subscriptions)

```json
{"jsonrpc":"2.0","id":7,"method":"subscriptions/listen","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientInfo":{"name":"ExampleHost","version":"1.0"},"io.modelcontextprotocol/clientCapabilities":{}},"notifications":{"resourceSubscriptions":["wavee://state/playback","wavee://state/output","wavee://state/library/liked"],"resourcesListChanged":true}}}
```

**What hosts actually do with it.** The spec defines subscriptions; it does not make a host wake its model. Anthropic’s
2026-07-28 announcements name Tasks and elicitation as generally available in Claude and Claude Code and say nothing
about resource subscriptions. So every request in §1 must work through tools alone, with `wavee_changes` and its bounded
wait as the live path. Claude Code’s channels (a server-declared `claude/channel` capability that pushes events into the
session) are a research preview behind an allowlist; treat a channel adapter as a later experiment.
[Claude and 2026-07-28](https://claude.com/blog/bringing-mcp-2026-07-28-to-claude) ·
[Claude Code channels](https://code.claude.com/docs/en/channels-reference)

**Tools.** Nine tools, split by what they change so each carries honest annotations (annotations are per tool, and hosts
use `readOnlyHint` to skip confirmation prompts):

| Tool | Host operations | `readOnly` | `destructive` | `idempotent` |
| --- | --- | --- | --- | --- |
| `wavee_read` | `state.read` (any URI from §4, including rule and operation status) | yes | | |
| `wavee_changes` | `state.changes` with optional `waitSeconds` ≤ 50 | yes | | |
| `wavee_search` | `search.*` | yes | | |
| `wavee_preview` | `library.preview`, `rules.preview` (stores a preview, changes nothing) | yes | | |
| `wavee_playback` | `playback.*` | no | no | yes (target state + mutation ID) |
| `wavee_queue` | `queue.*` | no | no | yes (mutation ID) |
| `wavee_submit` | `library.submit`, `rules.submit` | no | yes | yes (mutation ID) |
| `wavee_rules` | `rules.pause`, `resume`, `stop`, `reconcile` | no | no | yes |
| `wavee_open` | `host.open` and `wavee://review/{id}`: show the user a screen in Wavee | no | no | yes |

`openWorldHint` is false for all of them. List only the tools whose scopes are granted, in a fixed order, and send
`notifications/tools/list_changed` on listeners that asked for it when grants change.

**Schema shape.** Hosts restrict tool schemas beyond JSON Schema: OpenAI rejects `anyOf` at the root and wants every
property required in strict mode; Claude’s strict mode does not support `oneOf` or numeric and string-length bounds and
caps a request at 24 optional and 16 union-typed parameters across strict tools; a top-level `oneOf`/`anyOf`/`allOf`
has produced 400s from the Claude API. So every tool schema is a flat `type: "object"` with `additionalProperties:
false`, a required `action` enum where a tool has several, few optional fields, and no top-level composition. Which
fields an action needs is stated in the description and enforced by Wavee, which answers a missing or extra field
with `INVALID_ARGUMENTS` naming it. Numeric bounds stay in the schema for hosts that read them and are always enforced
server-side. Every tool has an `outputSchema`; results carry `structuredContent` plus the same JSON as text.
[MCP tools](https://modelcontextprotocol.io/specification/2026-07-28/server/tools) ·
[OpenAI structured outputs](https://platform.openai.com/docs/guides/structured-outputs) ·
[Claude structured outputs](https://platform.claude.com/docs/en/build-with-claude/structured-outputs) ·
[Claude API issue](https://github.com/anthropics/claude-code/issues/27337)

```json
{
  "name": "wavee_playback",
  "arguments": { "action": "set_shuffle", "value": false, "expectedRevision": "p:41", "mutationId": "c1f6…" }
}
```

**Asking the user.** When a name is ambiguous and the request declared elicitation support, return
`resultType: "input_required"` with a form elicitation listing the candidates (multi round-trip request); the host shows
it, the client retries with the answer. Without elicitation, return `AMBIGUOUS_TARGET` with candidates.
[Multi round-trip requests](https://modelcontextprotocol.io/specification/2026-07-28/basic/patterns/mrtr)

**SDK.** The official C# SDK v2 implements 2026-07-28 and still answers the legacy `initialize` handshake from older
clients, so no hand-written legacy adapter is needed (latest v2.4.0, 2026-11-07; packages target net8.0–net10.0).
Use `ModelContextProtocol.Core` (low-level server) with explicitly registered handlers and source-generated JSON; skip
attribute discovery and the hosting/DI package. Gate before pinning: NativeAOT publish with zero trim/AOT warnings under
the repo’s warnings-as-errors, server-side `subscriptions/listen`, cancellation, and exe size. If the gate fails, write
the small 2026-07-28 server on the existing `JsonRpcConnection` and drop legacy clients.
[C# SDK v2](https://devblogs.microsoft.com/dotnet/announcing-v20-of-the-official-mcp-csharp-sdk/) ·
[Versioning](https://csharp.sdk.modelcontextprotocol.io/v2/versioning.html)

**Distribution.** Both MSIX packages carry a console-subsystem NativeAOT exe with an app execution alias `wavee`
(`uap5:AppExecutionAlias`); it runs inside the package, so it sees the same virtualized profile. Host configuration:

```json
{ "mcpServers": { "wavee": { "command": "wavee", "args": ["mcp"] } } }
```

The CLI download puts the same `wavee` on `PATH` through winget, so the configuration is identical. Settings > Agent
access has **Copy configuration**, and `wavee mcp config` prints it (§2.4). Check during feasibility that the hosts in
the support matrix can spawn an alias in `%LOCALAPPDATA%\Microsoft\WindowsApps` and a winget link; fall back to the full
path where one cannot. Dev runs use the build output path. [App execution alias](https://learn.microsoft.com/en-us/uwp/schemas/appxpackage/uapmanifestschema/element-uap5-appexecutionalias)

**Not in 0.4.1: Windows’ on-device agent registry.** A packaged app can register an MCP server with a
`com.microsoft.windows.ai.mcpServer` app extension. It is in preview (build 26220.7262+), and in the preview every
packaged server runs contained, in a separate Windows session under a separate agent account with no access to the
user’s apps. That almost certainly cuts `wavee mcp` off from the user’s running host; nothing documented allows the
pipe across. Revisit when it is generally available and documents a path to the user’s own app.
[MCP containment](https://learn.microsoft.com/en-us/windows/ai/mcp/servers/mcp-containment)

## 6. Command line

```text
wavee status [--json]                    now playing, owner, next up, host mode
wavee play <link|text> [--first] | pause | resume | next | prev | seek 1:23
wavee shuffle on|off   repeat off|context|track   volume 40   sleep 30m|end|off
wavee queue [list | add … | move … | rm …]
wavee search tracks "…" [--local] [--max-duration 5m] [--json]
wavee events --follow [--topic playback,queue] [--json]
wavee library preview … | wavee rules list|show|preview|pause|resume|stop
wavee approve <id> | reject <id>         interactive console only
wavee setup [--json]                     what is missing and the next commands; changes nothing
wavee host start|stop|status             headless host lifecycle
wavee host autostart on|off              startup task (MSIX) or Run entry (CLI download)
wavee open                               show the UI (desktop install; hand-off from headless)
wavee login [--browser] | logout         device code by default
wavee clients list|add|revoke
wavee mcp                                MCP stdio server, agent mode
wavee mcp config --client <name>         print the host configuration
wavee skill                              print the Agent Skill
wavee help [--json]                      every command and its arguments
wavee api schema                         the generated OpenRPC document
```

`--json` prints the Host API result as is. Exit codes: 0 ok, 2 usage, 3 host not running, 4 stale or conflict, 5 not
permitted, 6 waiting for approval, 1 anything else. Text output is for people and may change; `--json` follows the API’s
version.

## 7. Where Wavee already reconciles its library

Checked against `530496656`. Paths are under `src/apps/Wavee/`.

| Existing code | What it does today | What 0.4.1 adds |
| --- | --- | --- |
| `Spotify/Spotify.Library.cs`: `SyncNow`, `OnDealerPush`, `FlushPushes` (`PushSettleMs = 250`) | Going online refreshes Rootlist, Pins, Liked, FollowedArtists, SavedShows and Recents through `Entities.RefreshEdge`, which returns nothing (fire-and-forget). A reconnect resync is skipped within 30 s of the last (`LibrarySyncRules.ReconnectWindowMs`). Collection and rootlist pushes fold into a bitmask and flush after 250 ms; a Liked or SavedAlbums push refreshes Liked only. | A refresh handle that completes with the committed result; nothing reports one today. Attach rule consumers before the first refresh. |
| `Spotify/Spotify.Api.Library.cs`: `CollectionEdge`, `TryCollectionDelta`, `CollectionFullWalk`, `LibrarySyncLedger` | The delta POSTs `/collection/v2/delta` with `last_sync_token`. The count is never sent; it lives in a client ledger `count\|token` (`collection_rev:<user>:<set>`). The full walk pages `/collection/v2/paging` 300 at a time, capped at 200 pages (60,000 items); a failed page or the cap discards the run. Liked tracks and saved albums share wire set `collection` with separate ledgers. | Typed settled adds/removes with a disposition (below). Above 60,000 likes a walk cannot finish; the rule says so and waits. |
| `Spotify.Library.ApplyCollectionDelta` (`ForfeitLedger`), `PersistLedgerIfTrustworthy` | A delta applies on the UI thread only when the live count equals the baseline; otherwise the ledger is forfeited and a walk requested. A terminal walk is always committed; the ledger advances only if the walk is not smaller (`WalkIsTrustworthy`). **With an empty ledger (first sync, after a forfeit or a cache reset) any walk is trusted, shrunken ones too.** The ledger `MetaSet` runs on the API thread before the UI commit. | Close the empty-ledger gap for rule consumers; write the ledger after the UI commit or carry it with the receipt. |
| `Spotify/Spotify.Library.Lists.cs` (`PlaylistPushed`, `ApplyInPlace`, `FlushRootlistPush`, `RevalidateListsAfterReconnect`), `Entities/Store.Lists.cs` (`list_head`, `list_item`) | Playlists and the rootlist share one table pair keyed by playlist URI or `rootlist:<user>`. A push applies in place only when the held revision is its parent, the list is complete and nothing is pending; otherwise the list goes dirty or is re-read through the revision-gated `/diff` (`ListDiffRoute`, `ReadList`). Rootlist pushes never apply in place. After reconnect only the on-screen list and dirty, fully loaded lists are revalidated; **a list changed while the socket was down is not dirty.** | Managed destinations join the revalidated set on every reconnect and startup. |
| `Spotify/Spotify.Api.Playlist.cs` (`RemoveRows`, `MoveRows`, `SetVisibility`); `Spotify.Library.StartCreate`, `SeedCreated`, `PostCreate`; `Spotify.Encode` (`CreateChanges`, `PlacementIndex`) | Removal is one keyed REM by item id; a row without one refuses the edit. Create mints the playlist id in memory per attempt (a retry mints a new one), posts `/changes` with only the name, and seeds an optimistic **public** row. Visibility is a separate permission POST (`SetVisibility`). Filing into a folder works, but after a 409 the rootlist is re-read and the playlist lands at index 0, **outside the folder**. Added rows get client-minted item ids that a refresh confirms. | Playlist id persisted in `work` before the first attempt and reused on retry; create, set private, verify, and only then add; strict parent placement after a conflict; minted item ids recorded as owned rows and verified by refresh. Interactive callers keep today’s behavior. |
| `Entities/Track.cs` (`TrackFields.Tags`, `Track.Tags`, `Track.Year`), `Spotify/Spotify.Decode.cs` (`MaxTagsPerTrack = 6`), `Entities/User.Liked.cs` (`ContentFilterTags`) | Tags are the display names of extended-metadata TRACK_DESCRIPTOR (kind 6), first six only. The type facet (GENRE, MOOD, ACTIVITY, INSTRUMENT, TIME, ERA, AESTHETIC), weight and `concept_uri` are dropped. Liked Songs chips come from these (at least 3 carriers, at most 10) plus the server’s curated set. No artist genre is decoded; local files carry none. | Keep `text`, `weight` and `types` in the same decoder, so a rule can group by the Liked Songs filters (§8). `Track.Year` serves `release_decade`. |
| `Playback/Playback.Host.cs` (`Snap()`, `SetShuffle`, `SetRepeat`, `Pause`, `Resume`), `Playback/Playback.cs` (`State.LoadEpoch`, `StartReason`, `SeekGen`), `Playback.Timeline.cs` (`TryRead`, `Changed`), `PlayerVerbs.cs`, `Playback.LockedToggles` | Load generation and transition reasons exist (`StartReason`: TrackDone, ForwardButton, BackButton, ClickRow, PlayButton, Remote, EndPlay, TrackError, Logout); a foreign owner yields only Remote. `LoadEpoch` is read through `Snap()`, not published as a signal. UI verbs toggle and cycle, but target-state setters exist. DJ contexts lock toggles. | Publish the instance from `LoadEpoch` at commit; map `StartReason` to reasons (`Remote` → `unknown`); call the setters directly; surface `LockedToggles` as `LOCKED`. |
| `Entities/Queue.Rules.cs` (`AddToQueue` → `InsertUser`, `QueueSection`), `Entities/Queue.cs` (`Queue.Version`), `Shell/QueueVerbs.cs` (`Changed`) | Ordered append into the user section, one minted uid per row, **no dedup and no cap**; the caller must call `QueueVerbs.Changed()`, a static method that publishes and posts `Input.QueueChanged` (not an event). Sections Queue, NextUp and Autoplay record provenance only. Edits refuse history, the current row and anything while a foreign owner is shown. | Dedup and the append bound live in the operation layer. “Allowed section” means those existing refusals; there are no protected sections. Watch `Queue.Version`. |
| `Podcasts/SleepTimer.cs` | Off, Minutes (presets 15/30/45/60), EndOfItem. End-of-item arms on `Playback.CurrentId` and fires at duration − 1.5 s **or when the deck moves to any other item**. No owner or account guard; not persisted. | Owner and account guard for agent-armed timers. |
| `Playback/LocalIndex.cs` (`Version`), `Playback/LocalLibrary.cs` (`Epoch`), `Playback/Local.Types.cs` | Indexes title, artists, album, album artist, track/disc, year, `DurationMs` (+ `DurationEstimated`), format, ISRC, cover. No genre. Access is `TryGet`, `Snapshot`, `EntriesIn`; there is no search. `LocalLibrary.Epoch` moves at most four times a second. | Local search over a snapshot keyed by `LocalIndex.Version`. Estimated durations count as unknown for queue planning. |

**Membership evidence.** Existing full walks discard partial or capped pages. A terminal walk smaller than the last
trusted count can still reach the UI without advancing its ledger. Add an explicit disposition to the settlement path:
`verified_delta`, `verified_snapshot`, `needs_confirmation` or `incomplete`. For a doubtful shrink, keep the last
verified membership and pause removals. Verify with an independent successful terminal snapshot of the same membership
set at a consistent head plus intervening-delta catch-up, or per-item authoritative absence for missing members. Several
observations of the same cached data do not count. The path must accept a legitimate large unlike, including a truly
empty library, and reset the shared ledger on a verified rebaseline. A 401, an outage, a stale scope, a page cap or an
abandoned scan can never empty the managed playlists. If the provider cannot supply complete evidence for a large
account, surface the limitation and keep the rule waiting.

## 8. Continuous rules for library and playback

The rule specification is declarative. In 0.4.1 `group_tracks` takes the signed-in account’s complete `liked_tracks`, a
grouping of `liked_filters` (optionally `genreOnly`) or `release_decade`, a destination folder, and `once` or
`continuous`. Both groupings share
the engine. Future sources, predicates and actions register typed handlers and declare which committed topics invalidate
them. A playlist source would also need cycle detection if another rule owns its destination. The desktop UI, the CLI,
paired apps and MCP all submit the same specification.

**Proposed defaults.** One private, user-owned playlist per nonempty group in one real rootlist folder. The folder is
named `Liked Songs` unless the user chooses another. If the name is taken, offer selection or a distinct new folder in
the preview. Reuse an existing folder only after explicit selection, and write only into bound managed child playlists.
Never adopt a matching playlist by title. Store the folder ID, playlist IDs and remote row UIDs.

**Grouping by the Liked Songs filters.** The buckets are the filters Liked Songs already shows, and the data is
what drives them today:

- **The bucket set** is the account’s curated filter list from `/content-filter/v1/liked-songs?subjective=true`
  (`Spotify.Api.LikedContentFilters`, decoded by `Decode.LikedContentFilters` into `UserFields.ContentFilters`). Each
  entry is a title and a query `tags contains <token>`, in server order. `ContentFilterTags.OrderByEvidence` already
  ranks them by how many liked tracks carry them.
- **Track membership** comes from each track’s TRACK_DESCRIPTOR (extended metadata kind 6), which Wavee already fetches
  for every liked track to drive those filters. Each descriptor has the match token `text`, a relevance `weight` from 0
  to 1 (wire order is descending weight), `types` (GENRE, MOOD, ACTIVITY, INSTRUMENT, TIME, ERA, AESTHETIC, and
  unnamed values above 7), `concept_uri` and `display_name` (`Spotify/Protos/extension_descriptor.proto`).
- **The one change.** `Decode.Descriptors` keeps the first six display names and drops `text`, `weight` and `types`.
  Keep those three beside the label in the same decoder: no new request, and the chips keep working as they do.

Each liked track goes to the filter whose token matches its highest-weight descriptor. Ties go to server order, then
token. A track that matches no filter, or only below a minimum weight, goes to **Other**. The bucket names are the ones
the user already sees on Liked Songs, and Wavee needs no genre taxonomy of its own.

- **`genreOnly`** (the default when the user says “by genre”) keeps only filters whose descriptors are typed GENRE. The
  `subjective=true` list mixes genres with moods and vibes. Slice 1 also checks what `subjective=false` returns: if it
  is the objective, genre-like list, it is the simpler source for `genreOnly`.
- **The set is pinned.** The server recomputes the filter list as likes change. A rule stores the tokens it was
  approved with. When the server list changes, Automations shows “new filters available”, and adopting them is a new
  preview. A pinned filter the server drops keeps its playlist and only gains tracks that still carry the token.
- **Measured in slice 1:** the share of liked tracks that match a filter, how often a track’s best match falls outside
  its first six descriptors, and how much `weight` adds to memory across a large library.

If coverage turns out poor, the fallback is decoding artist genre (`metadata.proto` `Artist.genre`, unused today),
at the cost of one genre per artist.

Tracks still loading metadata go into Other provisionally, with their count shown. When fields arrive, re-evaluate,
verify the new managed row, then remove the old one. For release decade use `Track.Year` when known and Other
otherwise. Never treat an extraction failure as an unlike. Show projected bucket counts, how ties resolve and how many
went to Other. Keep empty managed playlists so links and edits stay valid. Show unrepresentable or unavailable members as pending or unresolved, with
counts adding up to the source. A playlist holds at most 10,000 items according to Spotify’s community answers (there is
no official page): plan numbered parts inside the same folder below that, allocate overflow deterministically, keep
existing placement stable, show the split in the preview, and treat the provider’s refusal as the authority.

**Ownership.** Liked Songs is authoritative for rule membership. Writes go one way, from the rule into its
destinations. On unlike, remove exactly the row(s) the rule owns. Preserve manually added songs, manually added
duplicates and manual ordering. An existing manual copy can satisfy desired membership without transferring ownership.
If a user removes an automation-owned row while the song is still liked, record a per-track/bucket exclusion once the
authoritative destination diff confirms it; offer to include it again; an unlike followed by a new like clears the
exclusion. Renaming the folder or a playlist keeps its ID binding. Moving a managed child out of the folder, deleting a
destination, losing write access or changing visibility by hand pauses that target for repair with explicit refile,
rebind or replace actions; other buckets continue. Stopping a rule keeps every playlist. Recreating an ID, rebinding an
existing playlist or widening permitted writes needs review.

### 8.1 A second rule maintains the live queue

`maintain_queue` uses the same preview, approval, status and pause controls. It spans the local index, playback
ownership and the upcoming queue, and is independently deliverable.

```json
{
  "op": "rules.preview",
  "template": "maintain_queue",
  "source": { "kind": "local_tracks" },
  "target": "this_device",
  "belowMinutes": 10,
  "fillToMinutes": 30,
  "lifetime": "this_listening_session"
}
```

| Template | Re-evaluate on | Selection and effect | Catch-up |
| --- | --- | --- | --- |
| `group_tracks` | Committed liked membership, relevant track facts, bound playlist/rootlist revisions | Assign bucket, diff owned rows, file under the authorized folder | Reload durable desired state and reconcile the full gap |
| `maintain_queue` | Local playback instance transition, queue edit, ownership or local index change | When the known upcoming duration drops below the low threshold, append eligible local tracks toward the upper one | Client disconnects change nothing. A host restart expires the session rule; an expired session never appends to a new queue. |

Queue duration means the playable upcoming queue without the current track, across all resolved upcoming sections, for
both duration and deduplication. If the projected tail has unknown durations or incomplete remote state, report
`waiting_for_queue` instead of adding again. Validate `0 < belowMinutes < fillToMinutes` and bound the automatic append
size. Each run picks a deterministic batch of local tracks with known durations, excluding upcoming and recently chosen
handles, overshooting by at most the last track. An exhausted pool is shown until the index or the queue changes. A
single-flight evaluation rechecks owner and revision at dispatch; its own append should then satisfy the threshold, with
a bounded continuation only when the per-batch limit requires it.

A deliberate queue clear or removal of a rule-added entry suspends the rule until the user resumes it. A transient
handoff suspends it; releasing the bound listening session expires it. Only an explicitly resumed, valid local session
gains more tracks. Tell user edits, ordinary advancement and rule writes apart by their Wavee command origins; a foreign
or ambiguous edit that might be a clear also suspends. Revoking queue permission removes the rule’s ability to append.
This rule needs local search, queue writes and its approval; the library organizer asks for library scopes separately.

To add a capability, first decide whether it is a read, a finite command, a live observation or maintained behavior. A
finite verb supplies its arguments, permission, target identity, idempotency policy and result. A live view supplies a
read model, commit points, cursor scope and invalidation triggers. A continuous template also declares triggers, a
desired-state predicate, allowed effects, lifetime and behavior after a gap. No recursive rule graphs and no
model-supplied code. New behavior then has a defined recovery policy and appears on every surface without a new
top-level tool.

### 8.2 Durable state and recovery

Use an account- and profile-scoped, schema-versioned automation database with a serialized background writer, outside
the regenerable entity catalog and its cache cleanup and outside factory-reset-by-cache paths. Protect stored provider
IDs as local profile storage requires. All work is scoped to one active account generation. One writer per
rule/destination, overlapping edits serialized, no two local rules claiming one playlist. Rules are device-local in
0.4.1; a second installation creates its own approved destinations; moving a rule needs a future ownership-transfer
design.

| Record | Key fields and invariant |
| --- | --- |
| `rule` | `(account, ruleId)`, template/version, source, grouping, mode, approval, state, generation. Pause/stop cancels unsent operations and fences in-flight completions. |
| `target` | `(ruleId, bucketKey, part)`, preallocated playlist ID, folder ID, intended parent, last verified head, visibility. |
| `source_member` | Last verified liked ID and relevant grouping facts per rule/source generation. Full rebuilds stage in a new generation and swap atomically on acceptance. |
| `membership` | Desired bucket, owned row UID, external satisfaction or explicit exclusion, verification head. Unique owned UID per target. |
| `work` | Stable operation ID, desired generation, preconditions, phase, attempts, retry time, provider acknowledgement. Persisted before any network mutation. |
| `checkpoint` | Last reconciled source generation, observed destination heads, high-watermark, pending gap, last successful completion. Updated in the same transaction as the matching membership/work state. |
| `preview / command` | Client grant/account, payload hash, expected heads, expiry, approval, result. Unsettled commands survive recovery. Completed idempotency keys expire explicitly; expired submitted tokens are rejected. |

A client disconnect never changes rule execution. An offline launch loads the rules and shows `waiting_for_source`. On
reconnect or startup, attach to committed feeds, request the shared library sync, mark hints that arrive while the
baseline loads, then replay and catch up before any write. Carry the base token/head and the account/producer generation
from request to commit. Serialize reads per relation or discard an answer whose base was superseded, including when two
baselines have the same count. Re-arm a refresh if a hint arrived in flight. Compare the last durable desired set with a
full authoritative snapshot after any lost receipt or cache reset. Recheck managed destination heads, including after an
offline manual edit.

Reconciliation has four stages:

1. **Observe.** Route local settled writes, accepted collection deltas, terminal full walks, authoritative destination
   diffs and metadata hydration into an account-scoped dirty set. Playback events never schedule a library walk.
   Optimistic UI-only changes are ignored. One pending reconciliation per rule, with a dirty-again flag while running.
2. **Plan.** Compute desired bucket membership for changed track IDs, or rebuild on baseline loss. Read destination
   snapshots and heads. Diff desired placements against settled row IDs and the ownership ledger, in pages and batches
   off the UI thread. After an unchanged restart the result is zero provider writes.
3. **Apply.** Persist intent. Recheck scope, ownership and revisions. Use bounded add/remove batches through the
   existing adapters. After a create conflict, look up the preallocated ID and refile at the intended parent. Confirm
   the playlist is private before inserting any track; enable automatic creation only once the provider path sets the
   approved visibility without briefly exposing the user’s tracks. On additions settle the exact returned UID or verify
   by refetch; concurrent ambiguous duplicates need repair. Verify additions before removing the old placement during a
   move.
4. **Settle.** Advance the durable checkpoint only when all work through it is settled or accounted for. On 409
   re-read, diff and replan. On 429 honor the retry time. Back off transient failures with jitter and bounded attempts,
   and show blocked progress. On a timeout after dispatch, read the authoritative destination by ID/head first and retry
   only the outstanding intent. An ambiguous row stays unowned until resolved. A receipt after sign-out or stop may
   finish bookkeeping for the old account but never starts another write or touches the new account.

The removal decision, evaluated after loading the verified destination revision; the adapter resolves the returned UID
again under the same revision before sending the edit:

```csharp
internal readonly record struct Placement(
    string? OwnedRowUid, bool RowPresentAtVerifiedHead, bool StillWanted);

internal static string? RowToRemove(Placement placement, bool sourceVerified)
{
    if (!sourceVerified || placement.StillWanted || !placement.RowPresentAtVerifiedHead)
        return null;

    return placement.OwnedRowUid;
}
```

**Worked reconciliation.** A is Rock, B has unknown tags, C is Jazz. The first preview creates three managed children; B
goes into Other. The person likes D (Rock) on a phone and unlikes A while no client is connected. Wavee gets a collection
hint, reads the delta and commits `+D, −A`. It adds D and removes only A’s owned row; a second A the user added by hand
survives. When B’s tags resolve to Jazz, Wavee verifies B’s Jazz row before removing its Other row. After a restart, a
repeated delta and a rootlist echo produce zero new children and zero duplicate tracks. With `release_decade` only the
grouping function changes.

## 9. Native UI and code layout

```text
Settings > Clients and agents
  Command line                 Allow the wavee command to control Wavee      [On]
  Agent access                 Off / On
    Allowed for agents         [Read state] [Song details] [Local search] [Playback] [Queue]
                               [Library edits] [Automation rules]
    Client setup               [Copy configuration]
  Paired apps                  Now Playing Display · Playback, Read state     [Revoke]
                               [Pair an app]
  Background                   When Wavee starts at sign-in: Window / Tray / Headless
                               Start Wavee in the background when a client needs it   [Off]
  Recent requests              Playback paused (agent) · Queue edit applied (CLI)

Library > Automations
  Liked Songs by genre                 Active · Last synced 14:32
  Liked Songs / Rock                   428 managed tracks
  Liked Songs / Other                   19 tracks · 7 awaiting tags
  [View changes] [Pause] [Stop]

Review proposed rule
  Source          All Liked Songs       Group       Liked Songs filters, genres only
  Folder          Liked Songs           Frequency   Continuously
  Proposed        6 playlists · 814 tracks · 19 in Other
  Manual entries  Preserved             Visibility  Private
  Requested by    Claude (agent)
  [View affected playlists]             [Cancel] [Create and keep in sync]
```

Counts are illustrative. Show settled work as `4 of 6 playlists verified`; during unknown-length discovery show the phase
and completed pages; show `waiting for connection`, `retry at …` or `needs attention` with a concrete action. An
optimistic write never shows “synced.” Playback controls read the same state the API publishes and surface a stale or
foreign target at once.

```text
WaveeMusic/src/apps
  Wavee
    Host/                       mode switch, window on demand, single-instance + pipe, startup
    Api/                        operation table, dispatcher, grants, clients, approvals, audit
      StateProjections/         snapshots, change feed, cursors, listeners
      Playback, Queue, Search   UI-thread reducer entry points
      Library                   named edit and settlement adapters
    Automation/                 rule definitions, GroupTracks, MaintainQueue (pure);
                                AutomationStore, Reconciler (journal, checkpoints, apply, retry)
    Shell/ Screens/             Settings > Clients and agents, Library > Automations, review sheet
    (existing Playback, LocalLibrary, Spotify.Library, PlaylistEdits, Store)
  Wavee.Host                    wavee-host.exe for the CLI download: references Wavee.csproj, own Main,
                                service profile only, trimmed by NativeAOT
  Wavee.Cli                     console exe `wavee`: CLI verbs, `wavee mcp` (MCP adapter), setup; small,
                                references only Wavee.Sdk
  Wavee.Sdk                     JsonRpcConnection reused; Host API client types for third parties
```

Use the theme-neutral Settings and library contracts and compose with each shipped theme. Keep localized labels,
keyboard navigation, accessibility names, progress semantics and a named repair action. Add **Manage automations** on
Liked Songs so the whole feature works without any client. Third-party UI authors get the generated schema, a
`docs/guide/host-api.md` with examples, and the Host API client types in `Wavee.Sdk`.

## 10. Delivery plan

Estimates are engineering days for one developer who knows the repo, excluding Store certification. Slices 1–3 are the
foundation every surface needs; they decide whether 0.4.1 can carry the organizer too.

| Order | Deliverable and dependencies | Estimate | Exit evidence |
| --- | --- | --- | --- |
| 1 | **Feasibility.** Service-profile boot with no window or GPU device, on a pumping STA writer with a hidden window for SMTC and the gate; idle and playing memory against tray mode; `Wavee.Host` trimmed size with no D3D at runtime; alias and winget-link spawn from the target hosts; C# SDK AOT gate; one real host and the MCP Inspector against a stub server speaking 2026-07-28; filter coverage of liked tracks and the `subjective=false` answer (§8); provider checks on a separate `--profile` signed in to a test account: privacy at creation, item ids after add, folder filing on conflict, shrink recovery. | 2–3 | Host log and memory with no window; binary size; captured MCP exchanges; adapter decision; descriptor coverage and provider findings written into this plan |
| 2 | **Host and API core.** Service profile in `BootCore`, posters on the pumping writer, core-to-UI calls through events, single-instance for headless, open hand-off, pipe with grants and pairing, operation table, `host`/`state`/`search`/`playback`/`queue` operations, committed change feed with cursors and listeners for playback, output, queue and host. Probe renamed and gated. | 5–7 | CLI and a paired client follow natural transition, same-item repeat, seek, pause, skip from a phone and device handoff; a second host on the same profile is refused |
| 3 | **Surfaces and distributions.** `Wavee.Cli` with the alias in both MSIX packages; `Wavee.Host` and the CLI zip with its winget manifest; `wavee setup`, `login`, `mcp config`, `skill`; `wavee mcp` (tools, resources, listen, discover with instructions); Settings > Clients and agents; start-at-sign-in modes; `docs/guide/host-api.md`. Depends on 1–2. | 4–6 | Copy configuration works in two hosts; a tool-only host follows a track change with `wavee_changes`; CLI-only install set up end to end by an agent; desktop headless start → login → play → `wavee open` hand-off → close → playing again |
| 4 | **Library edits.** Preview/submit/approve through all channels, reusable settled edits, persisted playlist IDs, private-before-insert, strict parent placement, row ownership, collection and destination feeds with full-walk disposition. A scripted library transport for `--fake` on the `Spotify.Library.Transport` seam, as `Entities.Fake.MixServer` does for Mix (today `--fake` skips the library pipeline). | 4–6 | Filing, membership edits, conflict, withheld approval, CLI approval and timeout-after-success give the expected library |
| 5 | **Organizer rules.** Descriptor decoder keeps token, weight and types; filter-based and decade groupings; durable rules, scheduler, pause/repair, Automations UI and Liked Songs entry. Depends on 4. | 5–7 | Backfill, adds, unlikes, reclassification, manual edits, offline restart and a legitimately empty source converge |
| 6 | **`maintain_queue`.** Same rule manager. Depends on 2 and 5. | 2–3 | Tops up once, survives client disconnect, honors a manual clear, never fills a new or foreign queue |
| 7 | **Integration.** Large-library profiling, host compatibility matrix, signed x64/ARM64 packages and zips, release runner and winget submission, upgrade from 0.4.0, release notes. | 2–3 | Release acceptance below |

Total **24–35 days**. Slices 1–3 alone are 11–16 days and stand on their own: headless host, Host API, CLI, CLI-only
download and MCP for state, search, playback and queue. Target every PR at `release/0.4.1` with a change file in
`changes/unreleased/` (switched-off work in `changes/held/`); keep the updater fix releasable on its own. If the cut
arrives first, ship slices 1–3 and move 4–6 to the next release with an explicit note. Advertise an operation, tool or
resource only once its handler, permission and recovery path ship. Do not announce continuous organization before it
passes the recovery scenarios.

### Slice 1 feasibility evidence

ARM64 Windows 11 build 26340, .NET 11.0.100, Debug. The disposable service-profile spike ran on an STA writer with a
Win32 pump and a hidden top-level window. It reported `visible=0 smtc=True`. A second launch on the same scratch
profile returned 73 and the primary received the activation on its writer. Local FLAC playback reached `Playing` at
7,974 ms. Windows' media session accepted a pause targeted at the scratch host, which then reported `Paused` at
29,044 ms. An owner-authorized Spotify device-code sign-in made the scratch host report `online=True`.

Memory from separate process starts. The tray profiles used `tray.startHidden=true` and logged
`startHidden=True`. Playing samples used the same local FLAC and WASAPI output.

| Process | Phase | Working set (bytes) | Private bytes | GPU committed (bytes) |
| --- | --- | ---: | ---: | ---: |
| Service, JIT | Idle | 89,980,928 | 19,431,424 | 0 |
| Service, JIT | Playing | 106,835,968 | 28,246,016 | 0 |
| Tray, JIT | Idle | 184,410,112 | 121,479,168 | 61,853,696 |
| Tray, JIT | Playing | 203,169,792 | 126,255,104 | 61,853,696 |
| Service, NativeAOT | Idle | 53,510,144 | 21,143,552 | 0 |
| Service, NativeAOT | Playing | 69,701,632 | 29,306,880 | 0 |

The service had no D3D or DXGI modules and no per-process GPU allocation rows in either run. The tray process loaded
D3D12, DXGI and the driver runtime. These observations cover idle and audio, and the production service still needs a
video-path review. The separate full-trim `wavee-host.exe` was **105,030,656 bytes**. Its Debug publish reported two
existing `FLLOC004` satellite-coverage warnings and zero AOT/trim warnings. The spike branch is for evidence only.

**Adapter decision.** Use `ModelContextProtocol.Core` 2.4.0 with explicit handlers. The ARM64 Debug NativeAOT stub
was **14,608,384 bytes** with no trim or AOT warnings. Claude Code 2.1.332 negotiated 2026-07-28 and listed tools.
MCP Inspector 2.17.0 negotiated the same revision, listed tools and returned synthetic `playing`, revision `p:1`
from `wavee_read`. The captured stdio exchange acknowledged the accepted playback URI before its update, used the
listen request's string ID on both notifications, observed cancellation in the handler, then successfully read the
resource on that connection. An unknown URI returned ?32602. Discovery and cacheable lists included result type,
private cache scope and a zero TTL.

**Spawn.** ARM64 MakeAppx packed the isolated lab package after setting `desktop4:SupportsMultipleInstances=true`
on its Application, which is required for a console execution alias. Claude Code connected using the loose
executable, the bare MSIX alias and the fully qualified alias. WinGet validated the archived portable manifest.
Actual WinGet installation requires the administrator-enabled `LocalManifestFiles` setting on this workstation.
Claude Desktop, VS Code and both-architecture spawning still need the production matrix.

**Remaining provider evidence.** Phone handoff, playlist privacy at creation, item IDs after add, conflict filing,
shrink recovery, Liked Songs descriptor coverage and `subjective=false` remain open. Spotify sign-in was verified
on an isolated scratch profile using the owner's authorized active account. No library mutations were run in that
account during this spike.

**Working assumptions.** Song details default off. Use `--host` and `--probe`. Slices 1?3 are the 0.4.1 scope.
Opening the UI uses a saved-session hand-off. Build the zip and WinGet manifest locally. The agent can present the
Spotify authorization link and code. Browser placement is decided by the agent host. Browser UIs and a loopback
WebSocket are outside this delivery.

## 11. Release acceptance

### Evidence from slices 2–3

The implementation is in [draft PR #371](https://github.com/christosk92/WaveeMusic/pull/371). The CLI and a paired
client observed committed playback, queue and output updates, with the listen acknowledgement arriving before the
first invalidation. Play, seek and pause produced seven committed playback changes. Natural advance and same-track
repeat each produced a new playback instance and a `finished` transition. A stale write returned
`STALE_REVISION`. A duplicate host and a diagnostic probe on the occupied profile each exited 73. The CLI rejected
an unexpected process bound to a scratch profile's pipe with `HOST_IDENTITY_MISMATCH`, and the service refused to
bind that occupied endpoint.

The local index found three 12-second files. The CLI appended them in one queue edit and reported 36,000 ms.
After gating search on the playable row and path commit, the first search result played immediately on five
fresh profiles. The local change feed advances again when those rows become available.
Headless → desktop → headless continued local playback at sampled positions of 591, 1,221 and 2,817 ms, with
three queue entries throughout. Revoking a connected client's grant notified it and denied its next read.
A burst of 2,052 shuffle changes over MCP in 1,812 ms overflowed retained history. A stale cursor returned
`reset_required` and a current snapshot recovered the listener. A separate 100-change local run measured
1 ms p50, 2 ms p95 and 9 ms maximum from the committed timestamp to the CLI listener's change record.
Large-library timings remain open.

Both slices 1–3 public-only Debug NativeAOT ZIPs started with captured output, indexed a scratch music folder, played
local audio and answered MCP 2026-07-28 discovery with a complete, private result. WinGet validation passed and the
manifest hashes matched the archives. The x64 run used emulation on ARM64 Windows.

| Architecture | ZIP (bytes) | `wavee.exe` (bytes) | `wavee-host.exe` (bytes) | CLI start (ms) | Playing working/private bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| ARM64 | 61,912,105 | 16,707,072 | 104,161,792 | 968 | 68,243,456 / 29,614,080 |
| x64 | 67,685,937 | 17,848,832 | 110,631,936 | 1,484 | 120,365,056 / 88,944,640 |

Both playing processes reported zero D3D or DXGI modules. The separate Debug service video check played the audio
from an indexed MP4 at 238 ms with the same graphics-module result. Headless playback selects audio before
starting a player and artwork extraction defers uncached video stills until desktop mode.

Claude Code 2.1.332 connected to the production adapter from an isolated configuration. MCP Inspector 2.17.0
read the playback resource with song details off. The 2026-07-28 exchange acknowledged the accepted output URI,
sent an update with the listen request's ID, then accepted cancellation and a fresh read on the same connection.
Clients and agents and Startup & System passed the inspector's error gate in Classic, WinUI and Zune at
1,440 × 960 and 420 × 840. The configuration and pairing dialogs passed the same gate. A scratch launch
with `--host-startup` selected headless mode, showed no window and exited cleanly when the CLI stopped it.
Wavee, Wavee.Host and Wavee.Cli built in Debug. The app build reported the existing Korean and Dutch
satellite-coverage warnings.

The authorized scratch profile resumed its Spotify sign-in, resolved Daylist, read five Liked Songs and returned
three catalog results. After provisioning, a Spotify catalog track reached 1,596 ms in active playback and the
headless host stopped cleanly. A separate first-install run identified a profile setting written from the download
thread after verifier success. Moving that commit to the writer through the private key path let a fresh ARM64
profile download, verify, bind and report `ready` in the same process. Browser-flow completion remains open.
The owner deferred the phone skip and transfer check.

The developer-registered ARM64 and x64 lab MSIX packages resolved their console aliases and launched the
service with the matching package identity on the ARM64 workstation. Claude Code connected to both aliases
from an isolated configuration. A WinGet-style executable link to the portable layout also started its host and
connected from Claude Code. WinGet validated the generated local manifest. Installation requires the
administrator-enabled `LocalManifestFiles` setting on this machine. The owner deferred the clean Windows session
for live WinGet installation, the Claude Desktop and VS Code spawn matrix, the second-user pipe boundary and a
signed upgrade from 0.4.0.

### Evidence from slices 4–6

The owner expanded 0.4.1 to include library edits and local approvals, the Liked Songs organizer and continuous
maintenance of the local queue. The work is in [draft PR #371](https://github.com/christosk92/WaveeMusic/pull/371).
Library edits and rule previews share the host writer and the same exact-revision approval flow in the desktop,
CLI and MCP. The desktop manages pending reviews, rules and repair actions. The profile keeps the journal
encrypted at rest. Read and submission scopes are independently grantable. MCP can request a review and poll its
operation through the Tasks extension. Approval requires a local human.

On the offline provider, redirected approval returned `PERMISSION_DENIED`, and a terminal approval created a
folder that subsequent library search returned. A decade preview grouped 166 Liked Songs into groups of 20, 100
and 46 tracks. A local approval reached 166 verified rows in three private playlists with no repair needed.
The same settled rule and provider file hash survived a restart. A separate continuous rule caught up with an
unlike staged while the host was stopped. It reconciled to 165 tracks and removed the managed row while keeping
the distinct manually added duplicate. Scripted shrink and unstable snapshots retained
166 entries and required confirmation. A later independent read verified the 165-entry snapshot, and a complete
empty collection verified zero entries.

On a separate local audio profile, a changed playback revision invalidated an earlier queue preview. An approved
1-minute threshold and 2-minute target appended three distinct files in one batch for 36,000 ms. Pool exhaustion
settled the run. Removing one managed entry suspended it with `managed_entry_removed`. Restart expired the
listening-session rule and no further append occurred.

The updated public-only NativeAOT CLI archives passed the local WinGet manifest check. ARM64 and emulated x64
started in 1,189 ms and 1,543 ms. Each played local audio with zero D3D or DXGI modules loaded. Both archived
CLIs used MCP 2026-07-28 to preview and submit a rule, read its working task and cancel observation. The request
remained pending for human approval. The Automations overview, organizer editor and preview passed the inspector
error gate in Classic, WinUI and Zune at 1,440 × 960 and 420 × 840. The narrow review sheet was also captured
after its transition and after submission to the local approval queue. Classic Liked Songs reports an overlap
between the unavailable-track notice and the Title header. The same fingerprint appeared in the baseline build.

The updated ARM64 dev and x64 Store-shaped public-only Debug lab MSIX files built and passed the packer's
architecture and identity checks. The x64 pack succeeded in a fresh shell after the shared compiler shell hit
the Windows command-line limit. The portable and MSIX lab builds precede the final source follow-ups for
menu routing, modal sequencing and the scheduler wakeup.

A synthetic 10,000-entry source produced its first preview in 384 ms. It reported 9,834 entries waiting for song
metadata, since only the original 166 fixture tracks had metadata. The mixed-tag convergence and 100-change load
case remains open. The disposable sign-in challenge expired. Playlist privacy, item receipts, folder conflict
recovery and live descriptor coverage still require a disposable sign-in. The live transport rechecks playlist
ownership and privacy before each tracked
write and independently verifies the resulting row membership. The provider does not offer a single atomic
precondition covering both privacy and item changes.

Verification follows the repo’s rules: no test projects or harnesses. The scripted library transport is app code in the
`--fake` layer, like `Entities.Fake.MixServer`. Evidence is a clean Debug build of
`src/apps/Wavee/Wavee.csproj` (and `Wavee.Cli`), the headless inspector (`render`, `trace`, `lint min=error`) for every
changed screen with screenshots looked at, `--fake` and scratch profiles, real-window runs on the secondary monitor
driven through `wavee://diag?cmd=drive`, the `wavee` CLI itself as the second client, real agent hosts, and the MCP
Inspector as a manual protocol client. The single Release build is the release’s, not part of this work.

| Scenario | Observable pass condition |
| --- | --- |
| Headless host | Starts with no window and no GPU device, signs in through `wavee login` (device code and browser), plays, appears as a Connect device, answers media keys, hands off to the UI on `wavee open` and back, stops cleanly. Idle and playing memory recorded against tray mode. |
| CLI-only install | On a clean Windows user: install the zip, let an agent run `wavee setup`, start the host, relay the code, play, print and apply the MCP configuration. `wavee-host.exe` creates no D3D device; its size is recorded. With the desktop app also installed, only one host runs and `wavee status` names it. |
| Surfaces agree | The same request through the UI, the CLI and an agent gives the same host operation and the same result. Ambiguous names lead to a choice. Unsupported filters give a useful error. |
| Playback observation and control | Natural transition, same-item repeat, seek, buffering, pause/resume, queue reorder, shuffle, repeat, volume and device handoff are observed by a CLI listener and a paired app at once. A seek followed by a transfer never controls the new owner. Steady playback sends no per-second events. |
| Recovery | Change state while initial reads are in flight, cancel one listener, restart `wavee mcp`, restart the host, overflow history, reconnect. Each client reaches the current revision by invalidation and read, bounded changes or a reset. Revoking a client stops its delivery at once. |
| Grants and approvals | An agent cannot approve; a CLI with redirected input cannot approve; a paired app without `approve` cannot. A second Windows user cannot open the pipe. A process squatting the pipe name is detected by the client. |
| Startup and diffs | With the scripted library transport (slice 4): expired collection token, wrong-kind album on the shared wire, duplicate and out-of-order events, failed or capped full walk, same count with different members, missing destination parent revision, legitimate mass unlike. Partial or stale evidence removes nothing. |
| Folder and ownership | Duplicate folder names, manual duplicates, moved or renamed destinations, stale revisions and an interrupted create recover against IDs. No unintended root filing, public track insert, manual-row removal or duplicate child. |
| Continuous operation | Backfill with no client connected; like/unlike in Wavee and from a second device; close Wavee, change remotely, restart and catch up; interrupt after a remote write and before the journal commit. A second pass writes nothing to a correct library. Clearing the cache keeps active rules. |
| Continuous playback | Drop below the threshold, see the echo of the automatic append, reorder by hand, clear the queue, transfer to a phone, restart. Ordered deduplicated appends, no refill after clear, no command to a foreign owner, expiry on restart. |
| Load and limits | 10,000 mixed-tag likes and a burst of 100 changes through the scripted transport on a scratch profile: scan time, time to first preview, provider calls, UI responsiveness, duplicate writes, time to convergence. Target ≤250 ms p95 from a local commit to a queued event on an idle client, reported apart from provider latency. No unbounded buffer, no full scan per click. |
| Packaging | Agent access off by default. Alias and winget link resolve and the stdio round-trip works on both architectures. Signed-package upgrade from 0.4.0 (`ops/release/tests/local-update-e2e.ps1`) keeps settings, grants and pending work. Logs are redacted with the existing `Redactor` helpers. |

Record the evidence in the feature PRs. Protocol behavior in real hosts, private creation, exact membership receipts and
workload timings are implementation gates; this design review has not established them.

## 12. Decisions for the owner

1. **Song details for agents.** Default for the song details scope: off (policy-safe, but “what’s playing” answers
   without names until the user turns it on), or on when Agent access is enabled. The policy forbids ingesting Spotify
   Content into AI models. Wavee talks to Spotify’s client endpoints, not the developer platform, so whether the policy
   applies is unclear, but it is the clearest statement of what Spotify objects to.
2. **Headless flag name.** `--host` for the supported mode with the probe renamed to `--probe`, or keep `--headless` for
   the supported mode and rename the probe.
3. **Scope of 0.4.1.** The owner approved slices 1–6, including library edits and approvals, the Liked Songs organizer
   and local queue maintenance.
4. **Opening the UI from headless.** Accept the 0.4.1 hand-off (short audio gap) and schedule the fluent-gpu entry point
   for in-process attach after it, or block 0.4.1 on the engine work.
5. **CLI download channel.** A winget package identifier and whether the zip also goes on the website; whether the CLI
   download gets an in-place `wavee update` later or stays on `winget upgrade`.
6. **Test account.** Provider checks in slice 1 need a Spotify account that is not the owner’s live profile.
7. **Browser UIs.** Whether a loopback WebSocket bridge belongs on the roadmap at all, given the pipe covers native
   apps and scripts.

## 13. What changed in this revision

| Change | Why |
| --- | --- |
| Wavee is a host with a public local API; desktop UI, CLI, MCP and paired apps are clients; a supported headless mode | Owner direction 2026-11-29: Wavee without its UI is a supported use case. |
| One MCP tool per family with mutually exclusive `op` branches → nine flat tools split by read/write | Hosts reject root `anyOf` (OpenAI) and top-level composition (Claude API 400s); Claude strict mode caps optional and union parameters. Annotations are per tool, so mixing reads and writes in one tool forfeits `readOnlyHint`. |
| “Two subscribed clients observe playback” as a host requirement → tools-only path with `wavee_changes` wait, subscriptions as a bonus | No Claude product documents acting on resource subscriptions; Tasks and elicitation are the GA features. |
| Hand-built legacy adapter → C# SDK v2 behind an AOT gate | SDK v2 implements 2026-07-28 and still answers `initialize` from older clients. |
| Added MRTR elicitation for ambiguous names and the Tasks extension for submit | Both are in 2026-07-28; Tasks and elicitation are GA in Claude and Claude Code. |
| Cache hints named exactly (`cacheScope: "private"`, `ttlMs: 0`); `ping`/logging removed; not-found is `-32602` | 2026-07-28 changelog. |
| Agent access “for this Windows user” → pipe ACL as the boundary plus client kinds, pairing tokens and approval channels | Headless use has no native review sheet; a model must still never approve. |
| `wavee-mcp.exe` alias → one `wavee` console exe with an `mcp` subcommand | No `appExecutionAlias` exists today; the packaged HKCU and LocalAppData are virtualized, so the desktop CLI must run inside the package. The CLI download is the only unpackaged install. |
| Windows on-device agent registry explicitly deferred | Preview only; contained servers run in a separate session and account with no documented access to the user’s app. |
| Existing `--headless` probe renamed and hardened | It bypasses the single-instance gate and its pipe is not `CurrentUserOnly`. |
| Resource URIs vs deep links | `wavee://` is already the deep-link scheme with `pause`/`quit` verbs. |
| Acceptance rewritten | The repo forbids test projects, harnesses and fixtures; the compile check is `Wavee.csproj`, not `Wavee.slnx`. |
| Headless from the existing core, not a new runtime; open from headless is a hand-off in 0.4.1 | `--headless` already runs the core with no window or D3D device; `FluentApp.RunCore` owns its UI thread, so in-process attach needs engine work. |
| Sign-in without a UI uses the existing device-code flow | `SignInMethod.DeviceCode` already exists; an agent can relay the code. |
| `search.resolve` for daylist, made-for-you, recents and catalog names | Owner question 2026-11-29: “Wavee, play my daylist”, “play my most played playlist”. |
| A CLI-only download (`Wavee.Host` + `Wavee.Cli` zip, winget) and agent-led setup | Owner direction 2026-11-29. `Wavee.LyricsLab` already builds a second exe on `Wavee.csproj`. |
| §7 table rewritten against the code | No protected queue sections and no queue dedup; playlists are created public with visibility as a second call; a create conflict files outside the folder; offscreen clean lists are not revalidated after reconnect; the shrink guard is off with an empty ledger; walks cap at 60,000 items; `Track.Tags` drops the descriptor type; `--fake` skips the library pipeline; shuffle/repeat setters already exist; the sleep timer lives in `Podcasts/` and fires on skip. |
| Genre grouping uses the Liked Songs filters and their relevance weight instead of a Wavee taxonomy | Owner suggestion 2026-11-29. The filters and their per-track descriptors are already fetched; only the decoder’s dropped `text`, `weight` and `types` are new. |
