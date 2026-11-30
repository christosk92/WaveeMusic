# Wavee Host API v1

Wavee runs one host per Windows user and profile. Its window, tray and headless modes share the same playback,
Spotify Connect session, local index and local API. The Windows desktop install includes the `wavee` command alias.
The CLI download includes `wavee.exe` and the headless `wavee-host.exe`. The desktop and CLI downloads have
separate storage and share the default instance ID.

## Set up Wavee

```powershell
wavee setup --json
wavee host start
wavee login
wavee status
```

`setup` lists missing steps and installed agent hosts without changing settings or starting Wavee.
`login` prints a Spotify verification URL and a device code. Enter the code in a browser to sign in. Use
`wavee login --browser` to sign in on this PC. With `--json`, sign-in writes successive status objects as JSON lines.
The verification URL and device code belong to the current sign-in attempt.

`wavee open` shows the desktop window. On a headless desktop install Wavee saves the session, exits headless,
and restores it in the window. Playback may briefly pause during this transition. The CLI download has no window.
`wavee host stop` stops the host. `wavee host autostart on` enables the package's startup task or the unpackaged
per-user startup entry. Desktop users can choose window, tray or headless mode under **Settings > Clients and agents**.

For a CLI-only install, `wavee setup --json` reports local Spotify playback readiness separately from sign-in.
When it reports `required`, run `wavee runtime install` to download and verify the compatible pack from the
Wavee runtime catalog. Use `wavee runtime status` to check progress or readiness. If it reports
`restart_required`, stop and start the host for the same profile.
Indexed local music works without the Spotify playback runtime.
Headless mode plays the audio stream when a local video has one. It uses cached or embedded artwork for video
files and defers generating new video stills until the desktop opens.

The host normally needs to be running before a client can use it. Enable **Start Wavee in the background when a
client needs it** in Settings to allow the command or agent adapter to start it. The command can use a separate
profile with `--profile DIR`. Pass the same path to every client of that profile.

## Control and follow playback

```powershell
wavee status --json
wavee play daylist
wavee shuffle off
wavee seek 1:23
wavee sleep 30m
wavee events --follow --topic playback,queue --json
```

Use `wavee search resolve "Road Trips"` for ranked results. When a name is ambiguous, pick the intended handle
and pass it to `wavee play`. `wavee play --first "Road Trips"` explicitly selects the first candidate. There is
also typed search across the local index, Liked Songs, library, made-for-you sets, recent history and catalog where
the source supports the entity type.

```powershell
wavee search tracks --local --artist "Radiohead" --max-duration 5m --json
wavee queue add --local --minutes 40
wavee queue list --json
wavee queue move <entry-handle> --before <entry-handle>
wavee queue rm <entry-handle>
```

The local queue command chooses playable files that fit the requested duration, skips tracks already upcoming,
and submits one ordered append against the revision it read. The result reports how much was added.
`wavee help --json` lists CLI commands and arguments. `wavee api schema` prints the generated OpenRPC document.
Most commands with `--json` print the Host API result. Status groups several snapshots, and login and events
print one JSON object per line.

| Exit | Meaning |
| --- | --- |
| 0 | Success |
| 1 | Other failure |
| 2 | Invalid arguments or a name needs clarification |
| 3 | Host is closed |
| 4 | Stale revision, conflict, or unknown outcome after a restart |
| 5 | Permission denied |
| 6 | Approval required |

## Preview and approve automation

Preview the change, review the proposed effects, then submit its ID for local approval. Submission returns
`awaiting_approval` and an operation ID while the request is waiting for a decision. Use the original
`mutationId` for an identical retry. An expired preview or a changed revision needs a fresh review.

```powershell
wavee rules preview group-tracks --group-by liked-filters --genre-only --mode continuous
wavee rules submit <preview-id>
wavee approvals list
wavee approve <operation-id>
wavee rules list
wavee rules show <rule-id>
```

The same preview and submit flow applies to one-off library edits and listening-session queue rules.

```powershell
wavee library preview file-playlists <playlist-handle> --parent <folder-handle>
wavee library submit <preview-id>
wavee rules preview maintain-queue --below-minutes 10 --fill-to-minutes 30
wavee rules submit <preview-id>
```

The approval prompt shows the proposal being approved. `wavee approve` and `wavee reject` require a console
for both input and output. Agents can prepare and submit changes within their grants. Review in Wavee, use
the approval prompt, or use a paired local client with the explicit `approve` grant to decide a request.
A new review is required when an approval no longer matches the current effects.

Read `wavee://automation/rules`, `wavee://automation/rules/{id}` or `wavee://operations/{id}` through
`state.read` or `wavee_read`. Use `wavee rules pause|resume|stop|reconcile <id>` to control an approved
rule. Open **Manage automations** from Liked Songs to create a rule, review requests, or see recent operations.
Rule details list available repairs and the IDs used by `wavee rules repair <rule-id> <target-id> <repair>`.
Rebinding takes `--replacement <playlist-handle>`. New filters and previously excluded tracks use the repair
preview and the same local approval flow.

The rules and operations feeds report committed updates. The MCP submit tool returns a task to clients
that declare the Tasks extension. Cancelling that task cancels the observation and leaves the local approval
or job available in Wavee.

## Connect a local app

Pair your app under **Settings > Clients and agents**, or from an interactive console.

```powershell
wavee clients add "Now Playing Display" --scopes read_state,song_details
wavee clients list
wavee clients revoke <client-id>
```

Wavee displays a pairing token once and stores its hash. Keep the token in your app's secure storage. The
current-user pipe boundary limits clients to the Windows account running Wavee. Grants control what a client
can ask Wavee to do. Revoking a grant removes access from existing connections and stops their listeners.
Agent access is off by default. The song details scope enables titles and similar metadata in the agent projection.

Reference `Wavee.Sdk` to connect from a .NET app. Specify the executable belonging to the install you intend to
control. For a desktop install that is the package's `Wavee.exe`, and for a CLI download it is `wavee-host.exe`.

```csharp
using System.Text.Json.Nodes;
using Wavee.Sdk.Host;

await using var host = await HostApiClient.ConnectAsync(
    HostWire.InstanceForProfile(profileRoot),
    expectedHostImage: expectedHostExe,
    pairingToken: token,
    cancellationToken: cancellationToken);

JsonObject discover = await host.CallAsync("host.discover", cancellationToken: cancellationToken);
JsonObject playback = await host.CallAsync("state.read", new JsonObject
{
    ["uri"] = "wavee://state/playback"
}, cancellationToken);
```

`host.discover` returns the API version, schema hash, host mode, sign-in state, install and authorized operations.
The complete operation definitions live in the generated schema.

### Protocol

The endpoint is `\\.\pipe\Wavee-<SID>-<instance>-api-v1`. The default instance is `Wavee`. Use
`HostWire.InstanceForProfile` for a custom profile and `HostPipeEndpoint.ForInstance` for the pipe name without
the Windows pipe prefix. The first pipe instance uses a user-only DACL and rejects remote connections. Clients
verify the server process image after connecting and before sending a credential. Wavee checks client image
identity for its installed command and agent adapter.

Send one UTF-8 JSON-RPC 2.0 object per line. A line can contain up to 256 KiB. The paired client's first request
is `host.connect` with `kind` set to `paired` and `token` set to the token issued during pairing.

```json
{"jsonrpc":"2.0","id":1,"method":"host.connect","params":{"kind":"paired","token":"<pairing-token>"}}
{"jsonrpc":"2.0","id":2,"method":"state.read","params":{"uri":"wavee://state/playback"}}
```

Domain failures are JSON-RPC results containing a `code` and `message`. Malformed request envelopes and unknown
methods receive JSON-RPC errors. To cancel an outstanding request, send a `$/cancelRequest` notification with
the request ID in `params.id`. Closing the pipe ends the connection's listener and its outstanding requests.

Entity handles and queue-entry handles are separate types and are scoped to the host's current account generation.
Take a fresh snapshot after an account switch or a host restart. Results carry `opaque` data such as identity
handles, durations, counts and state. The `display` projection may add titles, artists, album, release year and
HTTPS artwork or a thumbnail path relative to the host cache. Profile and media file paths, Spotify credentials,
lyrics and audio are private to the host.

A client that cannot load the HTTPS artwork, such as a page whose content policy blocks external images, can send
`artwork.read` with an entity handle and an optional `size` (the wanted edge in pixels, 1 to 300, default 300).
It returns `mimeType`, `bytes` and base64 `data`, read through the host's image cache. Spotify album and artist
covers come at the smallest rendition that covers `size`; other artwork comes as stored and is refused with
`ARTWORK_UNAVAILABLE` when it exceeds 160 KiB. It needs the display grant, like the `display` projection.

## Snapshots and changes

| Address | Contents |
| --- | --- |
| `wavee://state/playback` | Current item, playback instance, control revision, phase, position anchor, repeat, shuffle, sleep timer and controls |
| `wavee://state/output` | Active output, local or remote owner, volume, mute and fixed-volume state |
| `wavee://state/queue` | Upcoming entries grouped by section, queue revision, completeness and page cursor |
| `wavee://state/host` | Mode, window visibility, account state and sign-in requirement |
| `wavee://state/library/local` | Index generation, scan status and track count |

Snapshotted position is a sample. Advance it on your own clock while the reported rate is positive and re-anchor
after a new read. A seek acceptance includes its generation. A landed seek changes the last-landed generation.
Two successive plays of the same track can have different playback instances. A known transition can state
`finished`, `skipped`, `started` or `error`; remote observations can be `unknown`.

Send `state.listen` with the topics your app needs. The server acknowledges the authorized subset in
`state.acknowledged`. Read those snapshots after the acknowledgment and record any invalidations that arrive
during the reads. A `state.invalidated` notification carries a topic, URI, cursor and subscription ID. Read the
current snapshot or use the change feed. Resubscribe and read fresh snapshots after disconnect.

```json
{"jsonrpc":"2.0","id":3,"method":"state.listen","params":{"topics":["playback","queue"],"subscriptionId":"dashboard"}}
{"jsonrpc":"2.0","id":4,"method":"state.changes","params":{"topic":"playback","after":"<cursor-from-read>","waitMs":50000,"limit":50}}
```

Change pages cover `(after, through]`. For a multi-page walk, pass the first page's `through` on later requests
and advance with `nextCursor`. A long wait can last up to 50 seconds and returns early when its topic changes.
`reset_required` says to read the resource again. A newer snapshot can already include subsequent changes, so
keep the changes cursor until you consume every page you want in your history.

## Mutations

Use `this_device` for playback and queue changes. Read the relevant revision and generate a mutation ID for
each intended action. Use playback's `data.controlRevision` for transport, output's `revision` for volume,
and the queue's `revision` for queue changes.

```json
{"jsonrpc":"2.0","id":5,"method":"playback.set_shuffle","params":{"target":"this_device","expectedRevision":"<control-revision>","mutationId":"<new-unique-id>","value":false}}
{"jsonrpc":"2.0","id":6,"method":"queue.append","params":{"target":"this_device","expectedRevision":"<queue-revision>","mutationId":"<new-unique-id>","handles":["<track-handle>"],"skipAlreadyUpcoming":true}}
```

Reuse a mutation ID only for a retry with the same arguments. On a stale revision, read again and decide
whether the original action still makes sense. If Wavee returns `OUTCOME_UNKNOWN` after restart, read the current
state before sending another operation. A foreign Connect owner, locked control or unavailable item can prevent
an action from running. An interactive queue edit accepts up to 100 items.

## Agent hosts

Enable agent access in **Settings > Clients and agents**, then give the agent the scopes needed for its job.
Use that screen's configuration copy action or print the configuration for the client you use.

```powershell
wavee mcp config --client claude-code
wavee mcp config --client claude-desktop
wavee mcp config --client vscode
wavee skill
```

`wavee mcp` speaks MCP over stdio and connects to the same Host API as an agent. Its tool list reflects the
granted scopes. An agent host can use `wavee_changes` with a bounded wait when it needs live observations
through tools. A host that supports resource subscriptions can listen for invalidations and read the affected
resources. Add `--absolute` to the configuration command if the agent host needs the full executable path.
The read-only `wavee_artwork` tool returns an item's artwork as an MCP image block, for a client that cannot load
artwork URLs.
