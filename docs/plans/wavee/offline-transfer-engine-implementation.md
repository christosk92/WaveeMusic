# Wavee transfer engine: implementation design

Date: 2026-12-08. Status: design, nothing built. Inputs: `artifacts/wavee-offline-backend-design.html` (owner design)
and `artifacts/wavee-offline-backend-review.md` (review).

**Baseline.** Every `file:line` below is `WaveeMusic/src/apps/<path>` at **`origin/release/0.4.4` @ `cbac02372`**
(the open release branch, which the owner design names as its baseline and which all WaveeMusic work must target).
The working checkout `C:\wavee\fgpu\WaveeMusic` is on an older branch, 1508 commits behind it, so
its line numbers differ. What moved between the two:

| The brief or review says | On `release/0.4.4` |
|---|---|
| `Screens/SettingsDoc.Rows.Storage.cs`, `SettingsDoc.Rows.Playback.cs` | Gone. The settings registry is `Screens/SettingsSpec.cs` with `SettingsSpec.Storage.cs`, `SettingsSpec.Playback.cs`. |
| `AiLyrics.Pack.cs` `FetchAsync` at 263-344 | `AiLyrics/AiLyrics.Pack.cs:297-378`. |
| `src/apps/Wavee.Core` | Does not exist on the release branch. |
| `DiagCommand` without `Drive` | `Screens/EvidenceReport.cs:20` has `Drive`, `Timecode`, `Connect`, `Theme`, `Mini`, `Here`, `HomeCap`. |

Engine (FluentGpu) signatures were read with `fg.py api`, whose index is the checkout's engine (`fluent-gpu` @
`94884251a`), not the tree the release branch builds against. Re-run `fg.py api <Type.Member> --root <lane>` before
coding against them. Anything marked **(inferred)** was concluded, not read.

---

## 0. What exists today that this design stands on

| Fact | Where |
|---|---|
| The only resumable downloader in the app is private to AI lyrics: sequential files, one connection, `.partial\<sha256>.part`, re-hash on resume, per-part hash with cut-back, 60 s idle timer, whole-file SHA-256. | `AiLyrics/AiLyrics.Pack.cs:253-295` (loop), `297-378` (`FetchAsync`), `177` (`ReadIdle`), `173` (1 MiB buffer), `386-390` (`CutBack`) |
| Its offline check is `NetworkInterface.GetIsNetworkAvailable()`, its disk check is `free < need × 1.1`, both run once before the loop. | `AiLyrics.Pack.cs:260`, `262-265` |
| Its speed meter is an EWMA with a 3 s time constant, sampled every 250 ms, reported at most every 100 ms. | `AiLyrics/AiLyrics.Rules.cs:288-308` |
| Its progress reaches the UI by a post that carries the run's token; the card binds a `FloatSignal`. | `AiLyrics/AiLyrics.Host.cs:316-318`; `Themes/Classic/Structure/Views/Screens/ClassicSettings.AiLyrics.cs:136-143` |
| Every `HttpClient` wraps its transport with `Wire.Handler(client, inner, storms, inProcess)`. An `inProcess` transport is never refused by `Wire.GoOffline`. | `Platform/Platform.Wire.cs:152-159`, `168` |
| The post-to-UI pattern: `Shell.InstallMarshallers` hands one poster to every cross-thread seam (`Playback.ToUi`, `Spotify.Post`, `Store.Post`, `Lyrics.Store.ToUi`, `s_marshal`), posts queue until the root attaches, and each is wrapped by `PublishAfter.Wrap`. A module takes it as `Install(Action<Action> post)`. | `Shell/Shell.Host.cs:451-468`, `475-484`; `AiLyrics/AiLyrics.Host.cs:188`, `203-206` |
| SQLite pattern: one writer thread, a bounded `BlockingCollection<Action>` (4,096), `TryAdd` never `Add`, WAL, the UI thread never touches sqlite, checkpoint(TRUNCATE) at shutdown. The store's one blocking call is the intent journal. | `Entities/Store.cs:544`, `644`, `728`, `946`, `1336`, `1362-1367`, `1387`, `2404`; a second instance of the pattern: `Spotify/Spotify.Audio.KeyStore.cs:121`, `316-317`, `703-723` |
| No file in the app opens a database with `synchronous=FULL` today. | grep: only `Store.cs:644` and `Spotify.Audio.KeyStore.cs:121`, both `NORMAL` |
| The reserve rule `max(5 GiB, 5 % of the volume)` has two homes already. | `Wavee.Sdk/Streams/ChunkDiskCache.cs:89`, `848`; `Spotify/Spotify.Audio.Stream.cs:456` |
| Drive facts are cached for 5 s; a cache root is claimed with a named mutex; relocation copies, then deletes owned contents. | `ChunkDiskCache.cs:162`, `827-830`, `389`, `1075` |
| The app's HTTP backoff has no jitter, caps at 60 s and clamps `Retry-After` to 30 s. | `Entities/Fetch.cs:337`, `343` |
| Metered state is readable from any thread; the cost host subscribes NLM connectivity and cost; the headless host does not install it. | `Platform/Platform.Settings.cs:204-205`; `Platform/Platform.Host.cs:282-293` |
| Battery saver is a UI-thread signal fed by a 2 s tick; local-library scanning already pauses on it behind a setting. | `Platform/Platform.Host.cs:368-372`; `Playback/LocalLibrary.Pause.cs:70-84`; `Platform/Platform.cs:199` |
| Sleep and resume are `PowerSession.Suspending` / `Resumed`. | `App.cs:65-66`; `Platform/Crash.Host.cs:219-220` |
| The single-instance gate is profile-scoped, and the harness arms bypass it. The headless inspector never takes it and runs in a scratch profile. | `Shell/Shell.Host.cs:177`, `183-185`; `App.cs:89-97`; `docs/guide/agent-inspect.md:23`, `33-34` |
| Exit tail order, each step preceded by `Crash.Host.NoteShutdownPhase`. | `App.cs:348-379` (`Playback.Audio.Shutdown` 358, `Store.Shutdown` 367); phases `Platform/Crash.Context.cs:89-95` |
| The playback fetcher's public facts: one range in flight, `InFlight`, `Outstanding`, `BytesPerSecond`, `PingMs`; a stats record with `RingStarves`; a 24 MiB read-ahead budget. | `Spotify/Spotify.Audio.Stream.cs:544-606`, `115-125`, `163-183` |
| `Playback.IsPlaying` and `Playback.Buffering` are signals. | `Playback/Playback.Host.cs:138`, `140` |
| A page with no boards is a Common block: a view key, a sealed props record, a `[CoreHost]` that returns `Slots.View`, one `views.Add` line in `CommonBlocks.Register`. | `Theming/Contracts/ViewKeys.Common.cs:18`; `Theming/Contracts/HistoryProps.cs:14-21`; `Shell/Shell.History.UI.cs:26`; `Themes/Common/CommonBlocks.cs:45` |
| A route is a `RouteKind` member plus the row at the same index of `s_routes`, plus `Shell.SetPage`. | `Shell/Shell.cs:54-92`, `139-148`, `156-223`, `246`; `Shell/Shell.UI.cs:72` |
| Settings are `SettingsSpec` dials built by `Make(...)` inside `Group(...)`; verbs live in `SettingsVerbs`; the two-dialog cache relocation is in `Settings.Host.cs`. | `Screens/SettingsSpec.cs:421-464`; `Screens/SettingsSpec.Storage.cs:82-110`, `157-199`; `Screens/Settings.Host.cs:403-446` |
| The shell already has one offline lane (session offline), drawn by each theme from `OfflineStripProps`. The owner rule beside it: at most one layer shouts. | `Shell/Shell.UI.cs:940-948`, `1253-1257`; `Theming/Contracts/OverlayProps.cs:96-103`; `Shell/Shell.cs:2057-2060` |
| Inspector: verbs are an enum plus a table with every argument declared; `state kind=<k>` dispatches to per-domain methods that stage a module's status through a `Stage` door, run 30 frames and reply with `Settled`. | `Screens/Diagnostics.Inspect.Protocol.cs:99-105`, `353`, `509-525`; `Screens/Diagnostics.Inspect.cs:697-703`, `1826`, `1854`; `Screens/Diagnostics.Inspect.AiLyrics.cs:35-76`; `AiLyrics/AiLyrics.Host.cs:133-137` |
| Diag deep link: `DiagCommand` + `DiagVerb` + `TryParseDiag` + `Evidence.Apply` + `Reply` into `logs\evidence\replies.tsv`. | `Screens/EvidenceReport.cs:20`, `36-39`, `72-257`; `Screens/EvidenceBundle.cs:64-90`, `505-522` |
| A trace can be paced to the wall clock (`realtime=true`), which the guide names for "a download". | `docs/guide/agent-inspect.md` (`trace` table, `realtime` row, near line 1600) |

---

## 1. Summary and decisions

Wavee gets one transfer engine, `Transfers`, in the app assembly under `src/apps/Wavee/Transfers/`. A provider
describes a file (`PlanTransferAsync` returns a `TransferPlan`) and takes ownership of the finished, verified file
(`CommitAsync`). Everything between is the engine's: ordering, gates, connections, pacing, the staged file, hashing,
resume, retries, disk space, the log and the figures the UI shows. The AI-lyrics pack downloader is the first consumer
and its private downloader is deleted. A fixture provider that serves a generated WAV over an in-process transport is
the second, and is how every fault is reproduced.

Decisions, with my recommendation for the open ones:

| # | Decision | Recommendation and why |
|---|---|---|
| D1 | Where the engine lives | App assembly, `Wavee/Transfers/`, static host `Transfers` in the `AiLyrics` / `Store` style. It needs `Wire.Handler`, `Log`, `Microsoft.Data.Sqlite` (`Wavee.csproj:212`), all app-side. It references no `Spotify.*`, `Entities.*`, `Shell.*` or theme type. |
| D2 | Provider contract | Split `IOfflineProvider.AcquireAsync` into `PlanTransferAsync` + `CommitAsync`. Keep provider-managed media as a plan kind: the engine still schedules, gates and reserves, the provider moves the bytes under a ticket (section 3.4). |
| D3 | Who owns durable transfer state | The engine, in new tables of `offline.db`. The owner's `assets` table loses `run_id`, `attempt_count`, `retry_at_utc`, `block_reason`, `reserved_bytes` and gains nothing: `assets.acquisition_id` is the `transfers.transfer_id`. Reason: pack downloads have no `assets` row, so engine state cannot live there, and two copies of a retry counter is two homes. |
| D4 | One writer for `offline.db` | One class, `OfflineDb`, owns the single writable connection and its thread. The engine creates it; the offline manager later adds its tables as migration 2 and posts to the same thread. |
| D5 | Intra-file segmentation | **Challenge to the review.** Ship single-stream per file; get parallelism from several files at once. Design ranged segments (section 5.4) but build them last and only if `host_stats` shows a per-connection ceiling. Reasons: NTFS zero-fills up to a write past valid data length, so a second range into a preallocated file costs a full extra write of the gap; a whole-file hash cannot be computed in parallel; and the first two consumers gain nothing (packs are multi-part already, offline tracks are small). |
| D6 | HTTP handlers | **Challenge.** One `SocketsHttpHandler` per provider, not per host. The handler already pools per authority; hosts are unbounded (CDN shards) and a handler per host leaks. Per-host limits are scheduler state (AIMD windows). |
| D7 | Playback arbitration | A neutral seam, `Func<PlaybackDemand>`, set at the composition root from playback's public facts. The engine yields; the playback fetcher is not moved into the engine. `TransferClass.Interactive` exists for the day it is. |
| D8 | Backoff | The engine's own rule (jitter, 15 min cap, `Retry-After` honoured up to 1 h). Not `Fetch.Backoff`: that one is right for interactive reads (`Fetch.cs:343`) and wrong for a 2 GiB file. Two verbs, two homes. |
| D9 | Preallocation and resume truth | `SetLength` to the final size on create (as the review says). Because the file is then always full length, the resume offset is the database's `durable_bytes`, written only after `FlushToDisk`. File length is used only to detect a replaced or truncated file. |
| D10 | Database durability | `synchronous=FULL` for the whole connection, resume points batched to one transaction every 2 s. Simpler than switching pragmas per transaction; the cost is one fsync per 2 s while bytes move. |
| D11 | Lock file | Yes, `Offline\offline.lock`, even with the instance gate: `--screenshot` and `--frames` arms skip the gate on the real profile (`Shell.Host.cs:177`). Without the lock the engine runs read-only. |
| D12 | Downloads page | A Common block (`Pages.Downloads`), no boards, every theme. The route ships `DeveloperOnly` until the first offline provider lands, because until then its only real rows are AI-lyrics packs, which already have their own card. **Owner call.** |
| D13 | Blocked banner | Inside the Downloads page, not a second shell lane. The shell lane is the session-offline strip and the owner rule is one loud layer (`Shell.cs:2057-2059`). |
| D14 | Rollout switch | None. `Platform/Features.cs:1-27` reads `WAVEE_FEATURES` from the environment, which the brief rules out. The engine ships live with AI lyrics on it; developer mode gates the page and the fixture. |
| D15 | Reserve rule | One home: `TransferRules.VolumeFloor`. Moving the two existing copies onto it touches the playback cache, so it is a separate, optional package (WP-11). **Owner call.** |
| D16 | Fixture transport | In-process `HttpMessageHandler` wrapped with `Wire.Handler(..., inProcess: true)`: the whole HTTP path runs in the headless inspector although `Wire.GoOffline` is armed there. |

Review items accepted as written: priority classes; gates as block reasons; attempts count only when a server
answered; AIMD from 2; 1 MiB writes; hash while writing; token-bucket cap; the error classes; floor `max(5 GiB, 5 %)`
plus quota; cluster rounding; periodic recheck; resumable root move; orphan sweep; EWMA and ETA; `transfer_log` of
500; 4 Hz bound props; inspector state kinds; diag snapshot; fixture fault injection; monotonic waits; batched resume
points.

Review items changed, each argued where it is designed: segmentation (D5), handler per host (D6), block reasons gain
`Playback`, `CaptivePortal`, `Moving` and `ReadOnly` (section 4.2), quarantine is a state not a reason (section 7).

---

## 2. Architecture and layering

```
 UI thread                         wavee-transfers thread              thread pool               wavee-offline-db thread
 ─────────                         ──────────────────────              ───────────               ───────────────────────
 Transfers (static host)   cmd →   Scheduler                    start → Worker (one per          OfflineDb
   verbs: Enqueue, Pause,          owns ALL queue state                 running transfer)          single writable connection
   Retry, Boost, Cancel            gates, pick, AIMD windows,           HTTP → hash → write        migrations, statements
   signals: Board, Figures         reservations, backoff        ← evt   resume points         → Post(job)
        ↑ post(cached delegate)    samples counters at 4 Hz             commit via provider
        └──────────────────────────┘                                    ↑
                                    ITransferProvider ──────────────────┘   PlanTransferAsync / CommitAsync
                                      AiLyrics.PackProvider, FixtureProvider, (later) OfflineTransferSource(IOfflineProvider)
```

One thread owns scheduling state, so there are no locks in the scheduler. Workers never touch a signal: they add to
`long` counters with `Interlocked` and send events to the scheduler's inbox. Only the scheduler posts to the UI, with
cached delegates, through `Transfers.Post`: a settable seam like `Store.Post` (`Entities/Store.cs:570`), assigned in
`Shell.AssignPosters` (`Shell/Shell.Host.cs:475-484`). That is the one place both the GUI and the headless host point
their seams, so the inspector's real-engine verb (section 13.2) gets the inspector's poster without a second path.

### 2.1 File map

| File | Holds |
|---|---|
| `Transfers/Transfers.cs` | Contracts: `TransferId`, `TransferRequest`, `TransferPlan`, `SourceUrl`, `Integrity`, `StagedFile`, `CommitResult`, `ITransferProvider`, `ITransferTicket`, the enums. |
| `Transfers/Transfers.Rules.cs` | Pure rules, no I/O: `Gate`, `Pick`, `Backoff`, `Classify`, `Aimd`, `Bucket`, `Meter`, `Eta`, `VolumeFloor`, `ClusterRound`, `Banner`. |
| `Transfers/Transfers.Engine.cs` | The scheduler thread: inbox, queue, fairness, gates, start and end of runs, recovery, suspend and resume. |
| `Transfers/Transfers.Worker.cs` | One run of one transfer: requests, validators, the write path, hashing, resume points, commit. |
| `Transfers/Transfers.Net.cs` | Handler per provider, host windows, token bucket, host stats, circuit breaker. |
| `Transfers/Transfers.Disk.cs` | `VolumeLedger`, staging paths, lock file, orphan sweep, root move job. |
| `Transfers/Transfers.Db.cs` | `OfflineDb`: thread, pragmas, migrations, prepared statements. |
| `Transfers/Transfers.Host.cs` | `Install`, `Use`, `Shutdown`, the verbs, the UI-thread board and figures, the 4 Hz apply, the `Stage` door. |
| `Transfers/Transfers.Fixture.cs` | `FixtureProvider`, its in-process handler, the fault script. |

### 2.2 What changes in the owner design

`IOfflineDownloads` is unchanged. `IOfflineProvider` changes in one place:

```csharp
internal interface IOfflineProvider
{
    OfflineCapabilities Capabilities(ProviderBinding account);
    LocalBindingStatus RestoreLocalBinding(ProviderProfile profile);
    ValueTask<BindingStatus> RenewBindingAsync(ProviderBinding account, CancellationToken ct);
    ValueTask CloseLocalBindingAsync(ProviderBinding account, CancellationToken ct);
    ValueTask<CollectionSnapshot> ReadCollectionAsync(ProviderBinding account, CollectionKey collection, CancellationToken ct);
    ValueTask<RenditionPlan> PlanAsync(ProviderBinding account, CollectionKey collection, ItemKey item, Quality quality, CancellationToken ct);

    // REMOVED: ValueTask<AcquisitionResult> AcquireAsync(AcquisitionRequest, IProgress<TransferProgress>, CancellationToken)
    // ADDED: the provider says where the bytes are and what they must hash to ...
    ValueTask<TransferPlan> PlanTransferAsync(AcquisitionRequest request, CancellationToken ct);
    // ... and takes the verified staged file. Idempotent: a second call for a file it already holds answers Committed.
    ValueTask<CommitResult> CommitAsync(AcquisitionRequest request, StagedFile staged, CancellationToken ct);
    // Provider-managed media only (TransferPlan.Kind == ProviderManaged): the provider moves the bytes itself,
    // under the engine's slot, gates, reservation and byte accounting.
    ValueTask<CommitResult> AcquireManagedAsync(AcquisitionRequest request, ITransferTicket ticket, CancellationToken ct);

    LocalAssetStatus InspectLocal(ProviderBinding account, AcquisitionId id);
    LocalOpenResult OpenLocal(ProviderBinding account, AcquisitionId id, CancellationToken ct);
    ValueTask RemoveLocalAsync(AcquisitionId id, CancellationToken ct);
}
```

`IProgress<TransferProgress>` disappears from the provider surface: progress is measured where the bytes are written.
The offline manager adapts each provider to the engine with one small class (`OfflineTransferSource :
ITransferProvider`, written with the offline manager, not here) whose `PlanTransferAsync` rebuilds the
`AcquisitionRequest` from `TransferRequest.Payload` and forwards. The offline manager has its own packages, M1 to M6,
and its own acceptance run, V19: download, restart offline, seek, advance. Both are in
wavee-offline-app-behaviour.md section 14.

Other changes to the owner design:

- **Tables.** `assets` drops `run_id`, `attempt_count`, `retry_at_utc`, `block_reason`, `reserved_bytes` (they are
  `transfers` columns now). `stored_bytes` stays on `assets` because it outlives the transfer row.
- **Guarded completion** becomes one transaction on the one writer: the engine's `UPDATE transfers ... WHERE
  transfer_id=$id AND run_id=$run AND state=2`, then the offline manager's `UPDATE assets SET state='Ready' ... WHERE
  acquisition_id=$id AND state='Acquiring' AND EXISTS(entries ...)`, supplied as `TransferOptions.OnCompleting`
  (section 3.5). Either both rows change or neither.
- **"Start with two transfers across the profile"** becomes "two per host, AIMD from there, six across the profile"
  (section 5.1). A provider cap still lowers it.
- **Compose once per profile in `App.cs`, shut down after the audio host releases its sources**: kept (section 9).

### 2.3 Layer rule

`Transfers/*.cs` may use `Platform.*` (settings keys, `Wire`, `Log`, `LocalFolder`), `FluentGpu.Signals` (host file
only) and `FluentGpu.WindowsApi` (power, network). It must not name a provider. Playback facts, the UI poster and the
provider list arrive as delegates and registrations from `App.cs`. The pure file (`Transfers.Rules.cs`) uses nothing
but `System`.

---

## 3. Contracts

All in `Transfers/Transfers.cs`, namespace `Wavee`, `internal` (nothing here crosses into a theme).

### 3.1 Identity, request, plan

```csharp
/// <summary>Stable, provider-scoped identity of one file. Offline assets use the AcquisitionId text; packs use
/// "ai-lyrics:&lt;sha256&gt;". It names the row, the staged file and the log lines.</summary>
internal readonly record struct TransferId(string Value)
{
    public bool IsValid => !string.IsNullOrEmpty(Value);
    public override string ToString() => Value;
}

/// <summary>Lower value runs first. Interactive is reserved for bytes someone is waiting on now.</summary>
internal enum TransferClass : byte { Interactive = 0, Prefetch = 1, User = 2, Repair = 3 }

[Flags] internal enum GateOverride : byte { None = 0, Metered = 1, Battery = 2, Schedule = 4, All = 7 }

internal enum HashKind : byte { None = 0, Sha256 = 1, Sha1 = 2, Md5 = 3 }

/// <summary>What a run of bytes must hash to. Hex is lower-case.</summary>
internal readonly record struct Integrity(HashKind Kind, string Hex)
{
    public static Integrity None => default;
    public static Integrity Sha256(string hex) => new(HashKind.Sha256, hex.ToLowerInvariant());
    public bool IsSet => Kind != HashKind.None && !string.IsNullOrEmpty(Hex);
}

/// <summary>What a caller asks for. This is the durable part: it is stored, survives a restart and is handed back to
/// the provider at plan and commit time. It carries no URL.</summary>
internal sealed record TransferRequest
{
    public required TransferId Id { get; init; }
    public required string ProviderId { get; init; }
    /// <summary>The unit a person pauses and reads as one thing: a collection, a language pack.</summary>
    public required string GroupId { get; init; }
    /// <summary>The storage root the file lands under (a registered <see cref="TransferRoot"/>).</summary>
    public required string RootId { get; init; }
    /// <summary>What the row says. A proper noun or an already-localized string.</summary>
    public required string Label { get; init; }
    public string GroupLabel { get; init; } = "";
    /// <summary>Size before planning, for the storage projection and the ETA. -1: unknown.</summary>
    public long LengthHint { get; init; } = -1;
    public TransferClass Class { get; init; } = TransferClass.User;
    public GateOverride Override { get; init; }
    /// <summary>Opaque to the engine. The provider's own key for the file.</summary>
    public string Payload { get; init; } = "";
}

/// <summary>One URL and the slice of the file it supplies. Sources are ordered, contiguous and cover the file.</summary>
internal sealed record SourceUrl
{
    public required Uri Url { get; init; }
    public required long Offset { get; init; }
    /// <summary>-1 only in a single-source plan whose total length is unknown.</summary>
    public required long Length { get; init; }
    /// <summary>The digest of exactly this slice (a pack part). None: only the whole file is checked.</summary>
    public Integrity Part { get; init; }
    /// <summary>The same bytes elsewhere, tried in order after a connect-class fault on <see cref="Url"/>.</summary>
    public IReadOnlyList<Uri> Mirrors { get; init; } = [];
    /// <summary>Request headers the provider needs. Never logged, never stored.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];
    /// <summary>When a signed URL stops working. The engine replans 60 s before, and on 401 / 403.</summary>
    public DateTimeOffset? ExpiresUtc { get; init; }
}

internal enum TransferPlanKind : byte { Managed = 0, ProviderManaged = 1 }

/// <summary>The provider's description of one file. Never stored: a restart or an expiry asks again.</summary>
internal sealed record TransferPlan
{
    public required long Length { get; init; }                    // exact; -1 unknown (no preallocation, no ETA)
    public required Integrity Integrity { get; init; }            // whole file
    public required IReadOnlyList<SourceUrl> Sources { get; init; }
    public TransferPlanKind Kind { get; init; }
    /// <summary>The provider's version of the file. A replan with a different stamp discards the staged bytes.</summary>
    public string Stamp { get; init; } = "";
    /// <summary>Space the commit needs beyond the staged file itself (an unpack, a compiled cache).</summary>
    public long CommitExtraBytes { get; init; }
    /// <summary>The provider's cap for one host. 0: the engine's.</summary>
    public int MaxConnectionsPerHost { get; init; }
    /// <summary>The provider permits parallel ranges of ONE url (section 5.4). Off by default.</summary>
    public bool AllowRanges { get; init; }
    /// <summary>The body is never HTML. A text/html answer is then a captive portal, not the file.</summary>
    public bool BinaryBody { get; init; } = true;
}
```

Rules the engine enforces on a plan before using it, each a `PlanFailed` fault if broken: at least one source;
offsets contiguous from 0; `Σ Length == plan.Length` when the length is known; `Integrity.IsSet` or every source has
`Part.IsSet`, unless the provider's facts say `AllowsUnverified` (then the log line of the completed transfer carries
`unverified`).

### 3.2 The staged file and the commit

```csharp
/// <summary>A complete file the engine has flushed, closed and verified. It is on the volume of the request's root,
/// under that root's .staging folder, so a rename into place never crosses a volume.</summary>
internal readonly record struct StagedFile(string Path, long Length, Integrity Verified);

internal enum CommitOutcome : byte
{
    /// <summary>The provider holds the bytes now (renamed into place, or consumed and deleted).</summary>
    Committed,
    /// <summary>The destination is in use. The engine keeps the staged file and tries again on the local ladder.</summary>
    Busy,
    /// <summary>The bytes verified but the provider cannot use them (an archive that does not open). Counts as a
    /// hash failure: staged file deleted, download again, quarantine after the second.</summary>
    Corrupt,
    /// <summary>The provider will never accept this file (the item was removed meanwhile). Ends the transfer.</summary>
    Rejected,
}

/// <param name="StoredBytes">Bytes the result occupies, for the quota.</param>
/// <param name="FinalPath">Path relative to the root when the engine may move it with the root; "" when it may not.</param>
internal readonly record struct CommitResult(CommitOutcome Outcome, long StoredBytes = 0, string FinalPath = "", string Detail = "");
```

The commit contract, in the order the engine relies on:

1. The engine has already called `RandomAccess.FlushToDisk`, closed the handle and compared the hash.
2. `CommitAsync` runs off the UI thread and off the scheduler thread. It may take long (an unpack).
3. The provider renames with `File.Move(staged.Path, final, overwrite: true)` or consumes and deletes. It never
   copies across volumes.
4. It is idempotent. After a crash between step 3 and the database write, the engine calls
   `IsCommittedAsync(request)` first; `true` finishes the row without downloading again.
5. If the staged file still exists after `Committed`, the engine deletes it.

### 3.3 The provider

```csharp
internal sealed record TransferProviderFacts
{
    /// <summary>The Wire log's client name ("ai-lyrics"): Platform.Wire.Handler(client, ...).</summary>
    public required string WireClient { get; init; }
    /// <summary>null: the engine builds a SocketsHttpHandler (section 5.2). A fixture hands an in-process one.</summary>
    public HttpMessageHandler? Transport { get; init; }
    public bool TransportIsInProcess { get; init; }
    public int MaxConnectionsPerHost { get; init; } = 4;
    /// <summary>Its finished files count toward the download quota (offline media: yes; packs: no).</summary>
    public bool CountsAgainstQuota { get; init; } = true;
    /// <summary>Rows found at start run again without being asked. False: they come back group-paused.</summary>
    public bool ResumesAfterRestart { get; init; } = true;
    /// <summary>A plan may carry no digest at all.</summary>
    public bool AllowsUnverified { get; init; }
}

internal interface ITransferProvider
{
    string Id { get; }
    TransferProviderFacts Facts { get; }

    /// <summary>Describe the file. May use the network. Throws <see cref="TransferFaultException"/> to say why not.</summary>
    ValueTask<TransferPlan> PlanTransferAsync(TransferRequest request, CancellationToken ct);

    /// <summary>Take the verified file (section 3.2).</summary>
    ValueTask<CommitResult> CommitAsync(TransferRequest request, StagedFile staged, CancellationToken ct);

    /// <summary>Recovery: does the provider already hold this file from an earlier commit?</summary>
    ValueTask<bool> IsCommittedAsync(TransferRequest request, CancellationToken ct);

    /// <summary>Provider-managed plans only.</summary>
    ValueTask<CommitResult> RunManagedAsync(TransferRequest request, ITransferTicket ticket, CancellationToken ct)
        => throw new NotSupportedException();
}

/// <summary>What a plan or a managed run throws to choose the engine's action (section 7).</summary>
internal sealed class TransferFaultException(TransferFault fault, string detail, int retryAfterSeconds = 0) : Exception(detail)
{
    public TransferFault Fault { get; } = fault;
    public int RetryAfterSeconds { get; } = retryAfterSeconds;
}
```

### 3.4 Provider-managed media: the ticket

The escape hatch the owner design keeps. The provider's own code moves the bytes, but it cannot start outside a slot,
cannot run through a gate, and its bytes are counted.

```csharp
internal interface ITransferTicket
{
    /// <summary>Cancelled when a gate closes, the user pauses, the app suspends or shuts down. Honour it within 1 s.</summary>
    CancellationToken Stop { get; }
    /// <summary>Where the provider may write: the root's own folder. The reservation already covers LengthHint.</summary>
    string RootPath { get; }
    /// <summary>Call for every block received. Feeds the meter, the cap and the figures. Returns the delay the
    /// provider must wait before its next read (the bandwidth cap), in milliseconds; 0 almost always.</summary>
    int Report(int bytes);
    /// <summary>Raise or lower the reservation once the true size is known. False: the volume cannot take it, stop.</summary>
    bool Reserve(long totalBytes);
}
```

What a managed run does not get: resume points, validators, hashing, the error table. A fault it throws as
`TransferFaultException` is classified like any other; anything else is `Unknown`.

### 3.5 The engine's surface

```csharp
internal sealed record TransferRoot(string Id, string Path, bool Movable);

internal enum PlaybackDemand : byte { Idle, Streaming, Urgent }

internal sealed record TransferOptions
{
    public required string DbFolder { get; init; }                              // <LocalFolder>\Offline
    public required IReadOnlyList<TransferRoot> Roots { get; init; }
    /// <summary>Any thread. Set at the composition root from playback's public facts (section 5.5).</summary>
    public Func<PlaybackDemand> Playback { get; init; } = static () => PlaybackDemand.Idle;
    /// <summary>Runs on the db thread INSIDE the completion transaction, after the engine's own UPDATE.
    /// Return false to roll both back (the offline manager's guarded asset completion).</summary>
    public Func<SqliteConnection, SqliteTransaction, TransferRequest, CommitResult, bool>? OnCompleting { get; init; }
    /// <summary>The inspector and the fixture: no admission delay, no boot sweep.</summary>
    public bool Immediate { get; init; }
}

internal static partial class Transfers
{
    // composition (Transfers.Host.cs)
    public static Action<Action> Post { get; set; } = static a => a();   // assigned in Shell.AssignPosters
    internal static void Use(TransferOptions options);               // once per profile, from App.BootCore
    internal static void Register(ITransferProvider provider);
    public static void Shutdown();                                   // exit tail, 2 s deadline

    // verbs: any thread, each is one command into the scheduler's inbox
    internal static void Enqueue(TransferRequest request);           // idempotent by Id
    internal static void Enqueue(IReadOnlyList<TransferRequest> requests);
    public static void PauseAll(bool paused);
    public static void PauseGroup(string groupId, bool paused);
    public static void Cancel(TransferId id);
    public static void CancelGroup(string groupId);
    public static void Retry(TransferId id);                         // clears Failed / RetryAt, zeroes the attempt counters
    public static void RetryGroup(string groupId);
    public static void Boost(TransferId id, GateOverride gates = GateOverride.None);
    public static void Forget(TransferId id);                        // a Done row whose file the owner removed
    public static void MoveRoot(string rootId, string newPath, RootMoveMode mode);
    public static void ClearIssues();
    public static void SetPolicy(in TransferPolicy policy);          // the Settings verbs, and once at Use
    internal static void AuthRestored(string providerId);            // a provider signed in again: lifts its Auth gate
    public static void SetWatching(bool on);                         // a mounted consumer of the 4 Hz figures
    public static string RootPath(string rootId);                    // UI thread: the live path, for the Settings caption

    // the headless inspector's door (section 13.1): a fabricated board, every verb inert while it stands
    public static bool Staged { get; }
    internal static void Stage(TransferStaged? board);

    // observation: UI thread
    internal static IDisposable Watch(string groupId, ITransferObserver observer);
    public static TransferBoard Board { get; }                       // section 11
}

/// <summary>A consumer's view of its own group. Both calls arrive on the UI thread through the installed poster.</summary>
internal interface ITransferObserver
{
    /// <summary>At most 4 times a second while bytes move.</summary>
    void OnProgress(in TransferGroupProgress progress);
    /// <summary>Once per item, when it ends for good: committed, failed, cancelled.</summary>
    void OnEnded(TransferRequest request, in TransferEnd end);
}

internal readonly record struct TransferGroupProgress(
    long DoneBytes, long TotalBytes, double BytesPerSecond, int EtaSeconds,
    int ItemsDone, int ItemsTotal, string ActiveLabel, TransferPhase Phase, BlockReason Blocked);

internal enum TransferPhase : byte { Waiting, Receiving, Verifying, Committing }
internal enum TransferEndKind : byte { Committed, Failed, Cancelled }
internal readonly record struct TransferEnd(TransferEndKind Kind, TransferFault Fault, int Status, string Detail);
```

`Transfers` and every type in this section are `internal`: the props host, `SettingsVerbs` and AI lyrics are in the
same assembly, and a theme reaches downloads only through `DownloadsPageProps` (section 12.1).

---

## 4. Scheduler

### 4.1 The thread and its inbox

One thread, `wavee-transfers`, `IsBackground = true`, `Priority = BelowNormal` (the key store's writer does the same,
`Spotify.Audio.KeyStore.cs:316-317`). Its inbox is a `BlockingCollection<Cmd>` of capacity 4,096 written with `TryAdd`
(the store's rule, `Store.cs:544`, `1387`); a full inbox drops a progress event and never a verb (verbs retry on a
100 ms timer until taken). `Cmd` is a struct with a kind, a `TransferId`, a group, two `long`s and one object
reference, so no command allocates.

```csharp
void Loop()
{
    Recover();                                                  // section 9.1
    while (!_stopping)
    {
        int wait = NextWakeMs();                                // 250 while anything runs; else until the nearest
                                                                // RetryAt / window edge / sweep, at most 30 s
        if (_inbox.TryTake(out Cmd c, wait)) { Apply(in c); while (_inbox.TryTake(out c)) Apply(in c); }
        long now = Stopwatch.GetTimestamp();
        SampleEnvironment(now);                                 // online, metered, power, playback, local minute
        EndFinishedRuns();                                      // worker events already applied; settle rows
        Admit(now);                                             // gates -> pick -> start, until no slot or no item
        if (_running.Count > 0 || _dirtyFigures) Tick(now);     // meters, AIMD windows, the 4 Hz UI frame
        FlushDb(now);                                           // batched: resume points every 2 s, the rest at once
    }
    Drain();                                                    // section 9.4
}
```

`SampleEnvironment` reads only any-thread facts: `NetworkStatus.IsOnline` cached from `NetworkStatus.Subscribe`
(the engine subscribes itself; the app's cost host only uses connectivity to refresh the cost,
`Platform.Host.cs:291`), `Platform.Network.Current` (`Platform.Settings.cs:204`), `PowerSession.ReadPower()` at most
every 2 s (the cadence of the ambient tick, `Platform.Host.cs:368-369`), the `Playback` delegate, and
`DateTime.Now` for the schedule window. It never reads a signal, because signals are UI-thread state. In the headless
inspector the cost host is not installed (`Platform.Host.cs:282-283`), so the environment there comes from the staged
value (section 13.1).

### 4.2 Gates and block reasons

A gate is a reason an item may not start or continue. Every waiting row stores exactly one reason, the first that
fails in this fixed order, so the UI never flickers between two true reasons.

```csharp
internal enum BlockReason : byte
{
    None = 0,          // running
    Queued = 1,        // eligible, no free slot
    ReadOnly = 2,      // another process holds the lock file
    PausedAll = 3,
    PausedGroup = 4,
    Moving = 5,        // its root is being moved
    Storage = 6,       // floor or quota
    Auth = 7,          // the provider needs the user
    Offline = 8,
    CaptivePortal = 9, // a network that answers with its own page
    HostDown = 10,     // circuit open
    Metered = 11,
    BatterySaver = 12,
    OnBattery = 13,
    ScheduleWindow = 14,
    RetryAt = 15,
    Playback = 16,     // yielding to playback
}

internal readonly record struct TransferEnvironment(
    bool Online, bool Portal, bool Metered, bool OnBattery, bool BatterySaver, PlaybackDemand Playback, int LocalMinute);

internal readonly record struct TransferPolicy(
    bool PausedAll, bool AllowMetered, bool AllowOnBattery, int WindowStart, int WindowEnd, long CapBytesPerSecond);

internal readonly record struct ItemFacts(
    TransferClass Class, GateOverride Override, bool ReadOnly, bool GroupPaused, bool RootMoving, bool StorageShort,
    bool NeedsAuth, bool HostOpen, long RetryAtUtcMs);

// Transfers.Rules.cs
public static BlockReason Gate(in ItemFacts i, in TransferEnvironment e, in TransferPolicy p, long nowUtcMs)
{
    if (i.ReadOnly) return BlockReason.ReadOnly;
    if (p.PausedAll) return BlockReason.PausedAll;
    if (i.GroupPaused) return BlockReason.PausedGroup;
    if (i.RootMoving) return BlockReason.Moving;
    if (i.StorageShort) return BlockReason.Storage;
    if (i.NeedsAuth) return BlockReason.Auth;
    if (!e.Online) return BlockReason.Offline;
    if (e.Portal) return BlockReason.CaptivePortal;
    if (i.HostOpen) return BlockReason.HostDown;
    bool now = i.Class == TransferClass.Interactive;            // someone is waiting on these bytes
    if (e.Metered && !p.AllowMetered && !now && (i.Override & GateOverride.Metered) == 0) return BlockReason.Metered;
    if (e.BatterySaver && !now && (i.Override & GateOverride.Battery) == 0) return BlockReason.BatterySaver;
    if (e.OnBattery && !p.AllowOnBattery && !now && (i.Override & GateOverride.Battery) == 0) return BlockReason.OnBattery;
    if (!now && (i.Override & GateOverride.Schedule) == 0 && !InWindow(p.WindowStart, p.WindowEnd, e.LocalMinute))
        return BlockReason.ScheduleWindow;
    if (i.RetryAtUtcMs > nowUtcMs) return BlockReason.RetryAt;
    if (e.Playback == PlaybackDemand.Urgent && !now) return BlockReason.Playback;
    return BlockReason.None;
}

/// <summary>start == end: always. start &lt; end: inside. Otherwise the window wraps midnight.</summary>
public static bool InWindow(int start, int end, int minute)
    => start == end || (start < end ? minute >= start && minute < end : minute >= start || minute < end);
```

Rules around the gate:

- **A gate is not an attempt.** A row that waits for any reason keeps its counters.
- **A closing gate stops a running transfer** within one tick: the worker is cancelled with the reason, flushes,
  records its resume point and the row returns to `Queued` with that reason. `RetryAt` and `Queued` never stop a run.
- **The reason is written to the database only when it changes**, in the batch.
- **Battery saver has no allow switch.** It is Windows asking apps to stop background work; the override on a single
  item ("Download now") is the way through. On-battery has a setting, default allow.
- Additions to the review's list: `Playback` (so a row that yields says why), `CaptivePortal` (the fix is different
  from Offline: open a browser), `Moving`, `ReadOnly`. Quarantine and give-up are states (`Failed`), not reasons.

### 4.3 Order and fairness

```csharp
// Among rows whose Gate is None, lowest tuple first:
//   (Class, -BoostStamp, GroupDeficitRank, Seq)
```

- **Class** first. A lower class never waits for a higher one's slot: when an Interactive or Prefetch row becomes
  eligible and no slot is free, the newest running row of the highest-numbered class is parked (cancelled with
  `Queued`, resume point kept). Parking happens at most once every 5 s per host to avoid thrash.
- **Boost** next: `Boost(id)` stamps the row with a rising counter. "Download now" on a blocked row is
  `Boost(id, GateOverride.All)`.
- **Fairness between groups of the same class** is deficit round robin by bytes with a 32 MiB quantum: each group
  with eligible rows holds a deficit; the scheduler serves the group with the largest deficit, subtracts the started
  row's length (or 8 MiB when unknown), and tops every waiting group up by the quantum when all are negative. A
  12-track album queued behind a 5,000-track playlist therefore gets every second slot, not the end of the line.
- **Seq** (enqueue order) breaks ties, so inside one group the order is the order the provider gave.

Admission starts rows until one of: the global connection limit (6), the host's window (section 5.1), the provider's
cap, the playback hold (`Streaming` freezes growth, `Urgent` gates), or the volume's reservation fails (the row gets
`Storage`, and the scheduler moves on to the next row that fits).

### 4.4 Attempts and giving up

| Counter | Grows when | Reset by |
|---|---|---|
| `attempts_server` | a run ended with a fault after a server answered or should have (section 7, column "Counts") | any run that made progress of 1 MiB or more, a `Retry` verb, a completed transfer |
| `attempts_local` | a run ended with a local fault (disk, sharing, path) | the same |
| `hash_failures` | whole-file or part digest mismatch, or `CommitOutcome.Corrupt` | a `Retry` verb only |

A row becomes `Failed` (needs a person) when `attempts_server` reaches 8 in a row, `attempts_local` reaches 5, or
`hash_failures` reaches 2 (the quarantine of the review). `Failed` rows stay on the page under Problems with their
last fault and a Retry button; they hold no reservation and no staged file.

---

## 5. Speed

### 5.1 Adaptive concurrency (AIMD per host)

The unit is a host (`Uri.IdnHost:Port`). Each host has a window: how many transfers may hold a connection to it at
once. Limits: start 2, floor 1, ceiling `min(provider cap, plan cap, 6)`; 6 running transfers across the profile.

```csharp
internal struct HostWindow
{
    public int Limit;              // transfers allowed on this host now
    public int Cap;
    public bool Probing;           // Limit was raised at the start of the current window
    public double BestRate;        // bytes/s measured at the last accepted Limit
    public long WindowBytes;       // bytes received in the current window
    public long SaturatedMs;       // time in this window with every slot busy AND a row waiting for the host
    public long HoldUntilMs;       // no probe before this
    public int FailedProbes;
    public double RttBaseMs;       // lowest time-to-headers seen in the last 5 min
    public double RttNowMs;        // EWMA of time-to-headers, alpha 0.25
}

public const int WindowMs = 8_000;
public const double Gain = 0.10;

/// <summary>Called by the scheduler when a host's window has 8 s of saturated time. Returns the new limit.</summary>
public static int OnWindowEnd(ref HostWindow w, long nowMs, bool playbackStreaming)
{
    double rate = w.WindowBytes * 1000.0 / Math.Max(1, w.SaturatedMs);
    bool slow = w.RttBaseMs > 0 && w.RttNowMs > 2 * w.RttBaseMs && w.RttNowMs - w.RttBaseMs > 100;
    if (slow) { Decrease(ref w, nowMs, halve: false, holdMs: 30_000); }
    else if (w.Probing)
    {
        if (rate >= w.BestRate * (1 + Gain)) { w.BestRate = rate; w.FailedProbes = 0; }        // the extra slot paid
        else
        {
            w.Limit = Math.Max(1, w.Limit - 1);                                                   // it did not: take it back
            w.FailedProbes = Math.Min(w.FailedProbes + 1, 4);
            w.HoldUntilMs = nowMs + (60_000L << (w.FailedProbes - 1));                            // 1, 2, 4, 8 min
        }
        w.Probing = false;
    }
    else if (!playbackStreaming && w.Limit < w.Cap && nowMs >= w.HoldUntilMs)
    {
        w.BestRate = rate; w.Limit++; w.Probing = true;                                           // additive increase
    }
    w.WindowBytes = 0; w.SaturatedMs = 0;
    return w.Limit;
}

/// <summary>429, 503, connect timeout, idle timeout: multiplicative decrease, at once, not at a window edge.</summary>
public static void Decrease(ref HostWindow w, long nowMs, bool halve, long holdMs)
{
    w.Limit = Math.Max(1, halve ? w.Limit / 2 : w.Limit - 1);
    w.Probing = false; w.BestRate = 0;
    w.HoldUntilMs = Math.Max(w.HoldUntilMs, nowMs + holdMs);
}
```

Two refinements to the review's "add a slot while the gain is over 10 %":

- **Only saturated time counts.** With two small files and nothing waiting, throughput says nothing about a third
  slot. A window ends after 8 s during which every slot was busy and a row for that host was waiting.
- **A failed probe backs off** (1, 2, 4, 8 min). Without it a link that tops out at two connections is probed, and
  disturbed, every 16 s for the whole queue.

A decrease parks the newest running rows on that host down to the new limit (resume points kept, no attempt counted).

### 5.2 Connections

One handler per provider, built once in `Transfers.Net.cs` and replaced on resume from sleep (section 9.2):

```csharp
static HttpClient Build(TransferProviderFacts facts)
{
    HttpMessageHandler inner = facts.Transport ?? new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),          // as the pack client today (AiLyrics.Pack.cs:180-193)
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(60),
        ConnectTimeout = TimeSpan.FromSeconds(15),                   // as today
        AutomaticDecompression = DecompressionMethods.None,          // the digest is of the bytes on the wire
        EnableMultipleHttp2Connections = true,
        MaxConnectionsPerServer = 8,                                 // above the AIMD ceiling; the window is the limit
        InitialHttp2StreamWindowSize = 4 << 20,
        AllowAutoRedirect = true, MaxAutomaticRedirections = 5,
    };
    var http = new HttpClient(Wire.Handler(facts.WireClient, inner, storms: false, inProcess: facts.TransportIsInProcess))
    {
        Timeout = Timeout.InfiniteTimeSpan,                           // the engine's own timers decide
        DefaultRequestVersion = HttpVersion.Version20,
        DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
    };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("Wavee");
    return http;
}
```

`storms: false` is the audio CDN's setting for the same reason: many requests for one path are the job, not a loop
(`Platform.Wire.cs:153-154`). Timers, all on a monotonic clock: 15 s to connect, 30 s to response headers, 60 s
without a byte (today's `ReadIdle`, `AiLyrics.Pack.cs:177`). The idle timer is armed only around the socket read, so
time spent waiting for the bandwidth cap or the disk never trips it.

### 5.3 The bandwidth cap and the read loop

A single bucket for all workers. It is the virtual-scheduling form, so it needs no waiter queue, no lock and no
allocation: a caller learns how long to wait before it may consume.

```csharp
internal sealed class Bucket
{
    long _rate;                 // bytes per second; 0 = no cap
    long _tat;                  // theoretical arrival time, Stopwatch ticks
    const long BurstMs = 250;

    public void SetRate(long bytesPerSecond) => Volatile.Write(ref _rate, Math.Max(0, bytesPerSecond));

    /// <summary>Reserve <paramref name="bytes"/>. Returns the ticks to wait before using them.</summary>
    public long Reserve(int bytes, long nowTicks)
    {
        long rate = Volatile.Read(ref _rate);
        if (rate <= 0) return 0;
        long cost = bytes * Stopwatch.Frequency / rate;
        long burst = BurstMs * Stopwatch.Frequency / 1000;
        while (true)
        {
            long tat = Volatile.Read(ref _tat);
            long start = Math.Max(tat, nowTicks - burst);
            if (Interlocked.CompareExchange(ref _tat, start + cost, tat) == tat) return Math.Max(0, start - nowTicks);
        }
    }
}
```

The effective rate is `min(user cap, playback hold)`: the user's cap from the setting, 0 for none.

The read loop of a worker, with what it shares and what it owns:

- a 1 MiB block from `ArrayPool<byte>.Shared`, rented once per run (today's size, `AiLyrics.Pack.cs:173`);
- socket reads of at most 256 KiB into the block; before each read, `Reserve(want)` and an awaited delay if non-zero;
- when the block is full, or 250 ms have passed with bytes in it: `IncrementalHash.AppendData(block)`, then one
  `RandomAccess.WriteAsync(handle, block, offset)`; the block is hashed in the order it is written;
- `Interlocked.Add(ref live.Received, n)` after each socket read. That counter is all the scheduler samples.

### 5.4 Segmentation policy

Default: **one connection per file, bytes written in order.** Several files run at once; a multi-part source (a pack
model's parts, `AiLyrics.Pack.cs:392-398`) is fetched part after part into one file as today.

Ranged segments of one URL are allowed only when every line holds:

| Condition | Why |
|---|---|
| `plan.AllowRanges` | the provider opts in |
| `Length >= 32 MiB` | below that, a second connection's setup costs more than it returns |
| the first response was `206` with a matching `Content-Range`, and a strong `ETag` or a `Last-Modified` came with it | ranges are proven and can be pinned with `If-Range` |
| the host's window has a free slot and no other eligible row can use it | a second file is always the better use of a slot |
| the file's own rate is under 60 % of the host's best window rate | evidence of a per-connection ceiling |
| the plan has a whole-file digest | segments cannot be hashed in order, so a verify pass must exist |

Mechanism when it applies: at most 4 segments of at least 8 MiB; the staged file is marked sparse
(`FSCTL_SET_SPARSE`) instead of preallocated, because NTFS zero-fills from the valid data length to the offset of a
write past it and a segment starting at 1 GiB would otherwise write 1 GiB of zeros first (NTFS behaviour, not read
from this repository); each segment has its own `durable_bytes` in `transfer_sources`; when all are complete one
sequential pass computes the digest (about a second per GiB on an SSD) before commit.

Recommendation: build this as the last package (WP-10) and only after `host_stats` from real use shows a
per-connection ceiling. Nothing in the contracts or the schema changes if it is never built.

### 5.5 Sharing the link with playback

The engine must not know the playback fetcher, so `App.cs` hands it one delegate:

```csharp
// App.BootCore, after Playback.Boot() (App.cs:157). Reads only public, any-thread facts.
static long s_starves; static long s_starvedAtMs;
static PlaybackDemand ReadPlaybackDemand()
{
    var stats = Spotify.Audio.Stream.Stats.Read();                           // Spotify.Audio.Stream.cs:115-125
    long now = Environment.TickCount64;
    if (stats.RingStarves != Interlocked.Exchange(ref s_starves, stats.RingStarves)) Volatile.Write(ref s_starvedAtMs, now);
    if (s_buffering || now - Volatile.Read(ref s_starvedAtMs) < 2_000) return PlaybackDemand.Urgent;
    return stats.Outstanding > 0 ? PlaybackDemand.Streaming : PlaybackDemand.Idle;      // queued + in flight, :606
}
```

`s_buffering` is a `volatile bool` that a UI-thread effect copies from `Playback.Buffering`
(`Playback/Playback.Host.cs:140`), because a signal may not be read off the UI thread. `Outstanding` is a
`Volatile.Read` (`Spotify.Audio.Stream.cs:606`); that every counter `Stats.Read()` gathers is equally safe from
another thread is **(inferred)**, so check before wiring. This delegate is the only place the engine's wiring names
the playback fetcher, and it lives in `App.cs`, not in `Transfers/`.

| Demand | The engine does |
|---|---|
| `Idle` | nothing special |
| `Streaming` (ranges outstanding, not starving) | no window grows; nothing else changes |
| `Urgent` (buffering, or a ring starve in the last 2 s) | workers stop reading at once (the bucket rate goes to 0); after 10 s still urgent, running rows are parked with `BlockReason.Playback`; admission resumes 2 s after the demand clears |

This is a yield, not a shared queue. Moving the playback fetcher under the same scheduler is the only way to get
true class priority on one connection pool; it is out of scope and `TransferClass.Interactive` is the reserved place
for it.

---

## 6. Write path and integrity

### 6.1 Where the bytes go

```
<root>\                              a registered TransferRoot (packs: <LocalFolder>\ai\lyrics)
  .staging\
     <id32>.part                     id32 = first 32 hex chars of SHA-256(transfer id): no illegal characters,
                                     no path-length surprise, and nothing about the content in the name
  .wavee-downloads                   marker: this folder is Wavee's (movable roots only; the cache's precedent is
                                     its own marker file, ChunkDiskCache.cs:1075 onward)
```

Staging is a child of the root, so it is always on the final volume and the commit is a rename.

### 6.2 One run, step by step

1. **Plan.** `PlanTransferAsync(request)`. Validate (section 3.1). If `plan.Stamp` differs from the stored stamp, or
   the length or digest differ from the stored ones: delete the staged file, zero `durable_bytes`, store the new
   facts. This is `PlanChanged`; it is logged and is not an attempt.
2. **Reserve.** `VolumeLedger.TryReserve` (section 8.2). Failing sets `Storage` and ends the run without an attempt.
3. **Open.** `File.OpenHandle(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read,
   FileOptions.Asynchronous | FileOptions.SequentialScan)`. `FileShare.Read` lets an indexer or a scanner read the
   file without our write failing. A sharing violation here goes to the local ladder (section 6.5).
4. **Size.** New file with a known length: `RandomAccess.SetLength(handle, plan.Length)`. `ERROR_DISK_FULL` here is
   the `DiskFull` fault. An existing file whose length is not `plan.Length`: it was replaced or truncated, so
   `durable_bytes = 0`.
5. **Rebuild the hash.** If `durable_bytes > 0` and no live hash state is cached for this id: read `[0, durable)`
   back in 1 MiB blocks into the `IncrementalHash`. For a plan with part digests, check each complete part while
   reading; the first part that fails cuts `durable_bytes` back to its start (today's `CutBack`,
   `AiLyrics.Pack.cs:306-317`, `386-390`). The live state of a paused transfer is kept in memory (at most 32, oldest
   dropped), so pause and resume inside one session re-reads nothing.
6. **Request** each source from the one containing `durable_bytes` onward (section 6.3).
7. **Receive** with the loop of section 5.3. Every 8 MiB or 5 s, whichever is first: `RandomAccess.FlushToDisk`,
   then `durable_bytes = written` in memory, then queue the row for the next database batch. **The file is flushed
   before the number is recorded, never the other way round**, so the database can lag the disk but never lead it.
8. **Per-part check.** When the write crosses the end of a source with `Part.IsSet`, compare. A mismatch is
   `PartHashMismatch`: `durable_bytes` goes back to the part's start, the run ends.
9. **End of body.** Bytes received must equal the source's length (`EarlyEnd` otherwise). After the last source:
   `FlushToDisk`, close the handle, compare the whole-file digest (`HashMismatch`: delete the staged file).
10. **Commit.** Row state `Committing`, written at once (not batched). `CommitAsync(request, staged)`. Then the
    completion transaction (section 2.2), then delete the staged file if it is still there, release the reservation,
    log `done`.

### 6.3 Requests, validators and what the answer means

```csharp
static HttpRequestMessage Ask(SourceUrl s, Uri url, long skip, in SourceState known)
{
    var req = new HttpRequestMessage(HttpMethod.Get, url);
    foreach (var h in s.Headers) req.Headers.TryAddWithoutValidation(h.Key, h.Value);
    if (skip > 0)
    {
        req.Headers.Range = new RangeHeaderValue(skip, null);
        // If-Range takes a STRONG etag or a date. A weak etag (W/"...") cannot pin a range, so the date is used,
        // and with neither the request goes out unpinned and the digest is the only guard.
        if (known.ETag.Length > 0) req.Headers.IfRange = new RangeConditionHeaderValue(new EntityTagHeaderValue(known.ETag));
        else if (known.LastModified is { } date) req.Headers.IfRange = new RangeConditionHeaderValue(date);
    }
    return req;
}
```

| Asked | Answered | Meaning and action |
|---|---|---|
| no range | `200`, length matches | write from the source's offset. Store the strong `ETag` and `Last-Modified`; note `Accept-Ranges`. |
| no range | `200`, `Content-Length` differs from the source's length | `LengthMismatch`. Nothing is written. |
| range from `skip` | `206`, `Content-Range` starts at `skip` and its total matches | continue. |
| range from `skip` | `206`, wrong start or wrong total | `ValidatorChanged`: the object is not the one we started. Restart this source from its offset. |
| range from `skip` | `200`, validators equal the stored ones | the server ignores ranges (`RangeIgnored`): mark the source `accepts_ranges = 0`, read and discard `skip` bytes, continue (today's `toDrop`, `AiLyrics.Pack.cs:342`, `352`). The digest still judges the result. |
| range from `skip` | `200`, validators differ or are absent | `ValidatorChanged`: restart the source from its offset, rebuild the hash to that offset. |
| range from `skip` | `416` | `RangeNotSatisfiable`: our offset is past the object. `durable_bytes` to the source's offset, ask again without a range; a second `416` is `LengthMismatch`. |
| anything | `Content-Type: text/html` and `plan.BinaryBody` | `CaptivePortal`. Nothing is written. |
| anything | `Content-Encoding` present | treated as `ClientError`: the handler sends no `Accept-Encoding`, so an encoded body is not the bytes the digest describes. |

### 6.4 Integrity levels

| Plan carries | Checked | When |
|---|---|---|
| whole-file digest | every byte, hashed in write order | before commit |
| part digests | every part as it completes, and again on a cold resume | during the run |
| both (packs) | both | both |
| neither, provider allows unverified | length and validators only | the log line says `unverified` |

SHA-256 is the default; SHA-1 and MD5 exist for providers that publish nothing else and are logged as `weak`.

### 6.5 The local ladder

`ERROR_SHARING_VIOLATION` (32) and `ERROR_LOCK_VIOLATION` (33) on open, on the provider's rename
(`CommitOutcome.Busy`) or on deleting a staged file are retried in place after 100, 200, 400, 800 and 1,600 ms. A new
file is routinely held for a moment by a scanner; the pack installer already meets a loaded DLL at this point
(`AiLyrics.Pack.cs:422-428`). After five tries the run ends as a local fault with backoff.

---

## 7. Error taxonomy

`Classify` in `Transfers.Rules.cs` maps what the worker caught to a `TransferFault`; the table is the whole policy.
"Counts" says which counter grows (section 4.4). "Congestion" feeds `Decrease` (section 5.1). Backoff is section 7.1.

```csharp
internal enum TransferFault : byte
{
    None, Dns, Connect, Tls, Reset, EarlyEnd, Stall, Auth, Gone, Throttled, ServerBusy, ServerError, ClientError,
    RangeNotSatisfiable, RangeIgnored, ValidatorChanged, LengthMismatch, PartHashMismatch, HashMismatch,
    CaptivePortal, DiskFull, Sharing, VolumeGone, PathTooLong, AccessDenied, IoOther, PlanChanged, PlanFailed,
    CommitCorrupt, CommitRejected, Cancelled, Unknown,
}
```

| Fault | Detected by | Counts | Congestion | Action |
|---|---|---|---|---|
| `Dns` | `HttpRequestException.HttpRequestError == NameResolutionError` | none | no | If the OS says offline: gate `Offline`, no timer. Otherwise backoff from 5 s, and after 3 in a row probe for a captive portal. |
| `Connect` | `ConnectionError`, or the 15 s connect timer | server | timeout only | Try the next mirror at once. No mirror left: backoff. Feeds the circuit breaker. |
| `Tls` | `SecureConnectionError` | server | no | Backoff. Three in a row on one host with the clock within a day of the last good response: `Failed` (a broken chain does not heal by retrying); otherwise suspect the clock and keep backing off. |
| `Reset` | `HttpIOException` / `IOException` mid-body, `HttpProtocolError` | server only if no byte arrived in the run | no | Resume from `durable_bytes` at once the first time, backoff from the second. |
| `EarlyEnd` | body ended before the source's length (`ResponseEnded`) | server only if no byte arrived | no | Same as `Reset`. This is today's "the download ended early" (`AiLyrics.Pack.cs:367`). |
| `Stall` | 30 s to headers or 60 s without a byte | server | yes, halve | Cancel the request, resume from `durable_bytes` after backoff. |
| `Auth` | `401`, `403`, or the plan threw `Auth` | none the first time | no | Replan once (a signed URL expired). Still refused: provider gate `Auth` for every row of that provider until the provider calls `Transfers.AuthRestored(providerId)`. |
| `Gone` | `404`, `410`, or the plan threw `Gone` | none | no | Replan once (the provider may have a new location). Still gone: `Failed`, no retry timer. |
| `Throttled` | `429` | server | yes, halve | Honour `Retry-After` up to 1 h, else backoff. The host's window holds for the same time. |
| `ServerBusy` | `503`, `408` | server | yes, halve | Same as `Throttled`. |
| `ServerError` | other `5xx` | server | no | Backoff. Feeds the circuit breaker. |
| `ClientError` | other `4xx`, unexpected `Content-Encoding`, redirect loop | server | no | Replan once, then `Failed`. |
| `RangeNotSatisfiable` | `416` | none | no | Section 6.3. |
| `RangeIgnored` | `200` to a range, validators equal | none | no | Discard the prefix, continue. Not a failure; logged once per source. |
| `ValidatorChanged` | section 6.3 | none | no | Restart the source. A second change within one transfer: replan. |
| `LengthMismatch` | section 6.3, or more bytes than the plan's length | none the first time | no | Replan once, then `Failed`. |
| `PartHashMismatch` | a part's digest | hash | no | Cut back to the part's start, resume at once. Two for the same part: counts as `HashMismatch`. |
| `HashMismatch` | whole-file digest | hash | no | Delete the staged file, zero `durable_bytes`, download again at once. Second time: `Failed` (quarantine) with the two digests in the log. |
| `CaptivePortal` | `text/html` where a binary body is promised, or the portal probe | none | no | Environment flag `Portal` for every provider; re-probe every 30 s and on any connectivity change. Banner offers "Open sign-in page". |
| `DiskFull` | `IOException.HResult` `0x80070070` or `0x80070027`, on `SetLength`, a write, a flush or the commit | none | no | Volume gate `Storage` for every row on that volume. Staged bytes are kept. Re-evaluated when free space changes (section 8.3). |
| `Sharing` | `HResult` `0x80070020`, `0x80070021` | local, after the ladder | no | Section 6.5, then backoff from 5 s. |
| `VolumeGone` | `DirectoryNotFoundException`, `DriveNotFoundException`, `HResult` `0x80070015` (not ready), `0x8007001F` | none | no | Root gate `Storage` with the detail `missing`. Poll the root every 10 s; on return, verify the staged file's length and continue. |
| `PathTooLong` | `PathTooLongException`, `HResult` `0x800700CE` | local | no | `Failed`. A retry cannot fix a path. The page says which folder. |
| `AccessDenied` | `UnauthorizedAccessException`, `HResult` `0x80070005` | local | no | Ladder once (a scanner can answer this too), then `Failed` with the path. |
| `IoOther` | any other `IOException` | local | no | Backoff from 5 s. |
| `PlanChanged` | section 6.2 step 1 | none | no | Discard staged bytes, continue. |
| `PlanFailed` | plan broke a rule of section 3.1, or threw something untyped | local | no | Backoff. Five times: `Failed`. This is a provider bug; the log says which rule. |
| `CommitCorrupt` | `CommitOutcome.Corrupt` | hash | no | As `HashMismatch`. |
| `CommitRejected` | `CommitOutcome.Rejected` | none | no | Delete the staged file, end the transfer as `Failed` with the provider's detail. |
| `Cancelled` | our own token | none | no | Flush, record the resume point, end the run with the gate or verb that asked. |
| `Unknown` | anything else | local | no | Backoff. Logged with the exception type. |

**Circuit breaker**, per host: 5 `Connect` / `ServerError` / `Stall` faults in a row with no success between them
opens the circuit for 30 s, then 1, 2, 5 min (capped). While open, rows whose only source host is that one wait with
`HostDown`; a row with a mirror on another host runs. One probe request is let through when the time is up.

**Captive-portal probe**: only the fixture and a provider's own plan call can say what a good answer is, so the
engine does not call a well-known URL of its own. The signal is the response itself (`text/html` where a binary body
was promised, or a redirect to another registrable domain on the first request of a run). **(Open question 5.)**

### 7.1 Backoff

```csharp
/// <summary>Milliseconds to wait before the next run. Equal jitter: half the ceiling plus a random half.</summary>
public static int BackoffMs(int inARow, int retryAfterSeconds, uint random, int baseMs = 2_000)
{
    if (retryAfterSeconds > 0) return Math.Min(retryAfterSeconds, 3_600) * 1_000 + (int)(random % 1_000);
    long ceiling = Math.Min(900_000L, (long)baseMs << Math.Clamp(inARow, 0, 10));          // 2 s ... 15 min
    return (int)(ceiling / 2 + random % (uint)(ceiling / 2 + 1));
}
```

The wait is stored twice: as a monotonic deadline for this process, and as `retry_at_utc_ms` plus `retry_delay_ms`
for the next one (section 9.3 says how a clock jump is bounded).

---

## 8. Disk

### 8.1 The model

A **root** is a folder a provider's files land under. A **volume** is what the root's path resolves to
(`Path.GetPathRoot(Path.GetFullPath(root))`; a root on a mounted folder is attributed to the drive letter it hangs
under, which over-reserves on the wrong volume **(inferred limitation, open question 6)**). The `VolumeLedger` is one
object per volume, owned by the scheduler thread.

```csharp
// Transfers.Rules.cs: THE home of the reserve rule (today it exists twice: ChunkDiskCache.cs:848, Spotify.Audio.Stream.cs:456)
public static long VolumeFloor(long volumeTotalBytes) => Math.Max(5L << 30, volumeTotalBytes / 20);

public static long ClusterRound(long bytes, int clusterBytes)
    => clusterBytes <= 0 ? bytes : (bytes + clusterBytes - 1) / clusterBytes * clusterBytes;

/// <summary>Bytes a new transfer may still take on a volume. Negative: short by that much.</summary>
public static long Headroom(long free, long total, long outstanding) => free - VolumeFloor(total) - outstanding;
```

- `free` and `total` come from `DriveInfo`, cached for 5 s (the cache's own interval, `ChunkDiskCache.cs:162`,
  `827-830`), and refreshed at once after a `DiskFull` fault.
- `clusterBytes` comes from `GetDiskFreeSpaceW` (`LibraryImport`, in `Transfers.Disk.cs`), read once per volume;
  4,096 when the call fails.
- `outstanding` is the sum, over running and committing rows on the volume, of what they will still allocate:
  `CommitExtraBytes` for a row whose staged file is already sized (its clusters are no longer free), the full
  `ClusterRound(Length) + CommitExtraBytes` for a row between reserve and `SetLength`, and `ClusterRound(8 MiB)`
  steps for a row of unknown length.

### 8.2 Admission

```csharp
bool TryReserve(Row row, TransferPlan plan, out long shortBy)
{
    long need = ClusterRound(Math.Max(plan.Length, 0) - row.DurableBytes, _cluster) + plan.CommitExtraBytes;
    if (row.StagedExists) need = plan.CommitExtraBytes;                 // already allocated by SetLength
    long head = TransferRules.Headroom(Free(), _total, _outstanding);
    long quotaLeft = row.CountsAgainstQuota && _quota > 0 ? _quota - _storedBytes - _quotaReserved : long.MaxValue;
    shortBy = Math.Max(need - head, need - quotaLeft);
    if (shortBy > 0) return false;
    _outstanding += need; if (row.CountsAgainstQuota) _quotaReserved += plan.Length; row.ReservedBytes = need;
    return true;
}
```

- A row that does not fit gets `Storage` with `shortBy` in its detail; the scheduler tries the next row, so one large
  file does not block the small ones behind it.
- **Queued rows reserve nothing.** Reserving a whole 60 GB queue up front would refuse everything else on the volume
  for hours. Instead the page shows a projection: `Σ LengthHint` of the eligible queue against headroom, and the
  banner appears when the projection is negative, before the first row fails.
- **Quota** is the user's limit on finished, quota-counted files per root plus what running rows will add. 0: none.
- **Quality switch.** The old rendition is a `Done` row until the new one commits and the owner calls `Forget` on the
  old one. Both count toward the quota meanwhile, and the old file is still on the disk, so headroom already excludes
  it. A switch that does not fit says `Storage`; it does not delete the playable file first. This is the review's
  "keep the old rendition in the reservation maths", made strict on purpose.

### 8.3 While writing

- Every 64 MiB written across a volume, and before every commit: re-read `free`. Below the floor: every running row
  on that volume is parked with `Storage`, staged bytes kept, one toast (`Notify.Say`, deduplicated by a key per
  volume).
- A `DiskFull` fault does the same at once.
- The gate is re-evaluated on every scheduler tick against the cached `free`; rows resume by themselves when space
  returns. No timer, no attempt.

### 8.4 The root move job

For roots registered `Movable` (the offline download root; not the pack root). It is a row in `root_moves`, so it
survives a restart, and it follows the cache's relocation choices (`Screens/Settings.Host.cs:413-446`: move, start
empty and delete, start empty and keep).

```
 Prepare    target exists or can be created, is not inside the old root, is not owned by something else,
            and Headroom(target) >= Σ stored_bytes of the root (skipped on the same volume)
 Park       gate Moving on every row of the root; wait for its workers to stop
 Copy       for each Done row of the root, by transfer_id order, from the cursor:
              same volume:   File.Move(old, new)
              other volume:  copy to <new>\.staging\<id32>.move while hashing, compare with the row's digest
                             (length when it has none), FlushToDisk, rename to <new>\<final_path>
              every 32 files or 256 MiB: cursor, files_done, bytes_done -> root_moves
 Verify     count and byte sum of the target equal the rows'
 Swap       ONE transaction: roots.path = new, root_moves.state = Deleting.  The setting key is written after it.
 Delete     the files the rows name under the old path, then its .staging, then the marker, then empty folders.
            A file the rows do not name is left where it is.
 Done       gate lifted
```

- Queued and partial rows are not copied: their staged files are deleted and their `durable_bytes` zeroed (a few
  hundred MiB at most, against the complexity of moving half-written files).
- A failure before Swap leaves the old root in charge and deletes what was copied. A failure after Swap leaves the
  new root in charge and retries Delete on the next start.
- Cancel is offered during Copy only.
- Never delete from a folder without the marker file.

### 8.5 Orphan sweep

Sixty seconds after start, then daily, at `Repair` class and only when nothing is running: list
`<root>\.staging\*`. A file is an orphan when no row in `Queued`, `Active` or `Committing` state maps to its name
**and** its last write is more than 24 h old. Orphans are deleted; the count and bytes go to the log. The 24 h grace
covers a second process on a profile with a lost lock and a clock that jumped. Files outside `.staging` are the
provider's (the owner design's recovery table covers final files).

---

## 9. Lifecycle and recovery

### 9.1 Start

`Transfers.Use(options)` is called from `App.BootCore` after `LocalLibrary.Use` (`App.cs:133`) and before
`Modules.Boot` (`App.cs:165`), GUI and `--fake` arms only. The headless inspector does not call it; a verb does
(section 13.2).

1. **Lock.** Open `<DbFolder>\offline.lock` with `FileShare.None` and `FileOptions.DeleteOnClose`; hold it for the
   life of the process. Not taken: the engine is read-only (`BlockReason.ReadOnly` on every row, verbs refused, the
   page says so). The instance gate normally prevents this, but the harness arms skip the gate
   (`Shell.Host.cs:177`).
2. **Open and migrate** `offline.db` (section 10).
3. **Recover**, in one transaction:

   | Row found | Becomes |
   |---|---|
   | `Active` | `Queued`, `run_id` cleared, counters untouched (a crash is not a server fault), `durable_bytes` kept |
   | `Committing` | asked after the transaction: `IsCommittedAsync` true: `Done`. False and the staged file exists with the right length: verify its digest again, then `CommitAsync`. Otherwise `Queued` from 0. |
   | `Queued` with `retry_at_utc_ms` further away than `retry_delay_ms` + 60 s | clamped to now + `retry_delay_ms` (the clock went backwards) |
   | any row of a provider whose facts say `ResumesAfterRestart = false` | its group is paused |
   | a staged file whose row is `Queued` with `durable_bytes = 0` | deleted |
   | `root_moves` not `Done` | resumed from its cursor before any admission on that root |

4. **Rows of a provider that has not registered** stay stored and are not scheduled (`Queued`, no slot); they are
   picked up when it registers. After 30 days without their provider they are deleted with their staged files.
5. **First admission** waits 3 s after `Use` unless `Immediate`, so a cold start is not also a burst of connections.

### 9.2 Sleep and resume

The engine subscribes `PowerSession.Suspending` and `Resumed` (the subscribers today: `App.cs:65-66`,
`Crash.Host.cs:219-220`).

- **Suspending**: one command. Admission stops; every worker is cancelled with reason `Suspend`; each flushes and
  records its resume point; the scheduler waits at most 1.5 s, then writes the batch. Rows stay `Active` in the
  database on purpose: if the machine never comes back, recovery handles them.
- **Resumed**: replace every provider's `HttpClient` (the pooled connections are dead; the old one is disposed when
  its last worker has ended). Reset meters, RTT baselines and windows to their start values (a time step across a
  sleep would poison an EWMA). Wait for `Online` plus 2 s, then admit. Faults in the first 10 s after resume are not
  counted as attempts.

### 9.3 Clocks

- Every in-process wait, timeout, rate and window uses `Stopwatch.GetTimestamp()`.
- Wall time is used in three places only: `retry_at_utc_ms` (so a wait survives a restart), the schedule window (it
  is defined in local time), and log timestamps.
- A backward jump cannot lengthen a wait: each tick, a `retry_at_utc_ms` more than `retry_delay_ms` + 60 s away is
  clamped. A forward jump ends a wait early, which is harmless.
- The window is recomputed from `DateTime.Now` each tick, so a DST change or a time-zone move needs no event.

### 9.4 Shutdown

`Transfers.Shutdown()` goes in the exit tail directly after `Playback.Audio.Shutdown()` (`App.cs:358`) and before the
key store and `Store.Shutdown()` (`App.cs:367`), preceded by `Crash.Host.NoteShutdownPhase(Crash.ShutdownPhase.Transfers)`.
The enum's values are written into crash breadcrumbs, so the new member is appended as `Transfers = 35`
(`Crash.Context.cs:89-95` ends at `Platform = 34`), not inserted.

Deadline 2 s in total:

| By | Step |
|---|---|
| 0 ms | `_stopping = true`; inbox closed to new verbs; admission stops |
| 0 ms | every worker cancelled with reason `Shutdown`: stop reading, write the block in hand, `FlushToDisk`, report the offset |
| 1,500 ms | workers still running are abandoned (their rows stay `Active`; recovery restarts them from the last recorded point) |
| 1,500 ms | one transaction with every pending resume point and reason; `PRAGMA wal_checkpoint(TRUNCATE)` (the store's own exit step, `Store.cs:1336`); close |
| 2,000 ms | release the lock; join the scheduler thread with what is left of the deadline |

A commit in flight is not interrupted by the cancel (a half-unpacked archive is worse than a late exit); if it is
still running at 1,500 ms it is abandoned and step 3 of section 9.1 settles it.

`AiLyrics.Shutdown` exists (`AiLyrics.Host.cs:256-261`) but no caller was found in the release tree **(inferred from
grep)**; after the migration its download cancel is the engine's shutdown, so nothing is lost either way.

---

## 10. Persistence

`<LocalFolder>\Offline\offline.db`, one writable connection on the `wavee-offline-db` thread, opened with:

```sql
PRAGMA journal_mode=WAL;
PRAGMA synchronous=FULL;
PRAGMA foreign_keys=ON;
PRAGMA busy_timeout=5000;
```

Unlike `Store` (a cache whose file name carries its schema fingerprint and is never migrated), this file holds
intent, so it is versioned with `PRAGMA user_version` and migrated forward, one transaction per step. A file with a
higher version than the build knows is not opened: the engine is read-only and says so.

```sql
-- migration 1: the transfer engine
CREATE TABLE roots (
  root_id      TEXT PRIMARY KEY,
  path         TEXT NOT NULL,
  movable      INTEGER NOT NULL DEFAULT 0,
  quota_bytes  INTEGER NOT NULL DEFAULT 0            -- 0 = none
) WITHOUT ROWID;

CREATE TABLE transfer_groups (
  group_id     TEXT PRIMARY KEY,
  provider_id  TEXT NOT NULL,
  label        TEXT NOT NULL DEFAULT '',
  paused       INTEGER NOT NULL DEFAULT 0,
  seq          INTEGER NOT NULL
) WITHOUT ROWID;

CREATE TABLE transfers (
  transfer_id      TEXT PRIMARY KEY,
  provider_id      TEXT NOT NULL,
  group_id         TEXT NOT NULL REFERENCES transfer_groups(group_id),
  root_id          TEXT NOT NULL REFERENCES roots(root_id),
  label            TEXT NOT NULL,
  payload          TEXT NOT NULL DEFAULT '',
  class            INTEGER NOT NULL,                 -- TransferClass
  gate_override    INTEGER NOT NULL DEFAULT 0,       -- GateOverride
  state            INTEGER NOT NULL,                 -- 0 Queued, 1 Active, 2 Committing, 3 Done, 4 Failed
  seq              INTEGER NOT NULL,                 -- enqueue order
  boost            INTEGER NOT NULL DEFAULT 0,
  length           INTEGER NOT NULL DEFAULT -1,      -- LengthHint until planned, then the plan's
  hash_kind        INTEGER NOT NULL DEFAULT 0,
  hash_hex         TEXT NOT NULL DEFAULT '',
  plan_stamp       TEXT NOT NULL DEFAULT '',
  durable_bytes    INTEGER NOT NULL DEFAULT 0,       -- flushed to disk AND recorded
  reserved_bytes   INTEGER NOT NULL DEFAULT 0,
  stored_bytes     INTEGER NOT NULL DEFAULT 0,       -- Done rows: what the commit said
  final_path       TEXT NOT NULL DEFAULT '',         -- Done rows: relative to the root, '' = not movable
  run_id           TEXT,                             -- set while Active / Committing
  attempts_server  INTEGER NOT NULL DEFAULT 0,
  attempts_local   INTEGER NOT NULL DEFAULT 0,
  hash_failures    INTEGER NOT NULL DEFAULT 0,
  retry_at_utc_ms  INTEGER NOT NULL DEFAULT 0,
  retry_delay_ms   INTEGER NOT NULL DEFAULT 0,
  block_reason     INTEGER NOT NULL DEFAULT 1,       -- BlockReason; 1 = Queued
  block_detail     TEXT NOT NULL DEFAULT '',         -- "3221225472" bytes short, a host, a path
  last_fault       INTEGER NOT NULL DEFAULT 0,       -- TransferFault
  last_status      INTEGER NOT NULL DEFAULT 0,       -- HTTP status, 0 = none
  created_utc_ms   INTEGER NOT NULL,
  ended_utc_ms     INTEGER NOT NULL DEFAULT 0
) WITHOUT ROWID;
CREATE INDEX transfers_pick  ON transfers(state, class, boost DESC, seq);
CREATE INDEX transfers_group ON transfers(group_id, seq);
CREATE INDEX transfers_root  ON transfers(root_id, state);

-- validators and per-source progress. URLs are NOT stored: they can be signed, and a plan is asked again.
CREATE TABLE transfer_sources (
  transfer_id    TEXT NOT NULL REFERENCES transfers(transfer_id) ON DELETE CASCADE,
  ordinal        INTEGER NOT NULL,
  offset         INTEGER NOT NULL,
  length         INTEGER NOT NULL,
  etag           TEXT NOT NULL DEFAULT '',           -- strong only
  last_modified  TEXT NOT NULL DEFAULT '',           -- RFC 1123
  accepts_ranges INTEGER NOT NULL DEFAULT -1,        -- -1 unknown, 0 no, 1 yes
  durable_bytes  INTEGER NOT NULL DEFAULT 0,         -- used only by ranged segments (section 5.4)
  PRIMARY KEY (transfer_id, ordinal)
) WITHOUT ROWID;

-- the last 500 events worth showing a person or a bug report
CREATE TABLE transfer_log (
  seq          INTEGER PRIMARY KEY AUTOINCREMENT,
  at_utc_ms    INTEGER NOT NULL,
  transfer_id  TEXT NOT NULL,
  provider_id  TEXT NOT NULL,
  label        TEXT NOT NULL,
  host         TEXT NOT NULL DEFAULT '',             -- host only, never a path or a query
  event        INTEGER NOT NULL,                     -- 0 done, 1 retry, 2 failed, 3 blocked, 4 resumed, 5 cancelled, 6 moved
  fault        INTEGER NOT NULL DEFAULT 0,
  status       INTEGER NOT NULL DEFAULT 0,
  reason       INTEGER NOT NULL DEFAULT 0,
  bytes        INTEGER NOT NULL DEFAULT 0,
  ms           INTEGER NOT NULL DEFAULT 0,           -- run time, or the wait before the retry
  detail       TEXT NOT NULL DEFAULT ''
);

CREATE TABLE host_stats (
  host            TEXT PRIMARY KEY,
  updated_utc_ms  INTEGER NOT NULL,
  rate_bps        INTEGER NOT NULL DEFAULT 0,        -- best saturated-window rate
  window_limit    INTEGER NOT NULL DEFAULT 2,        -- the limit it settled at (the next session starts here, max 4)
  rtt_ms          INTEGER NOT NULL DEFAULT 0,
  requests        INTEGER NOT NULL DEFAULT 0,
  faults          INTEGER NOT NULL DEFAULT 0,
  throttles       INTEGER NOT NULL DEFAULT 0,
  ranges_ok       INTEGER NOT NULL DEFAULT -1
) WITHOUT ROWID;

CREATE TABLE root_moves (
  move_id       INTEGER PRIMARY KEY,
  root_id       TEXT NOT NULL REFERENCES roots(root_id),
  from_path     TEXT NOT NULL,
  to_path       TEXT NOT NULL,
  mode          INTEGER NOT NULL,                    -- 0 Move, 1 StartEmptyDeleteOld, 2 StartEmptyKeepOld
  state         INTEGER NOT NULL,                    -- 0 Copying, 1 Verifying, 2 Deleting, 3 Done, 4 Failed, 5 Cancelled
  cursor        TEXT NOT NULL DEFAULT '',            -- last transfer_id moved
  files_done    INTEGER NOT NULL DEFAULT 0,
  bytes_done    INTEGER NOT NULL DEFAULT 0,
  bytes_total   INTEGER NOT NULL DEFAULT 0,
  error         TEXT NOT NULL DEFAULT ''
);
```

Write rules:

- **At once, own transaction:** enqueue, cancel, pause, the state changes `Active`, `Committing`, `Done`, `Failed`,
  the plan facts, the validators of a source's first response, the swap of a root move.
- **Batched, one transaction every 2 s:** `durable_bytes`, `block_reason`, `block_detail`, `host_stats`. A batch is
  one prepared `UPDATE` run per dirty row; with 6 rows running that is 6 statements and one fsync.
- **Log bound:** every 32nd insert runs
  `DELETE FROM transfer_log WHERE seq <= (SELECT MAX(seq) FROM transfer_log) - 500;` in the same transaction.
- **`Done` rows** are deleted at once for providers that do not count against the quota (packs). For the others
  they stay until `Forget`, because the quota and the root move read them.
- **`host_stats`** keeps the 64 most recently updated hosts.
- The UI thread never opens this file. The board (section 11) is fed by the scheduler's memory, which is loaded from
  the database once at start.

The offline manager's migration 2 adds `bindings`, `collections`, `entries` and `assets` as the owner design has
them, without the five columns of section 2.2.

---

## 11. Insights

### 11.1 What is measured, and where

| Figure | Source | Rule |
|---|---|---|
| speed of a row | its `Received` counter, sampled by the scheduler every 250 ms | EWMA, time constant 3 s (the pack meter's maths, `AiLyrics.Rules.cs:288-308`, moved to `TransferRules.Meter` as a struct) |
| total speed | sum of the row counters | same |
| ETA of a row or a group | remaining bytes ÷ a slower EWMA (time constant 15 s) | shown after 5 s of samples; none while the row is blocked |
| ETA of everything | remaining bytes of rows whose gate is `None` or `Queued` ÷ the slow total | rows behind a gate are left out and counted in the "waiting" figure, so the ETA is of what is actually going to happen |
| per-host | time to headers, window limit, best rate, faults, throttles | `host_stats`, and the diag snapshot |
| block reasons | count of rows per reason | recomputed on change, not per tick |
| issues | `transfer_log` rows with event retry, failed or blocked | the newest 50 are held in memory for the page |

```csharp
internal struct Meter                                   // Transfers.Rules.cs; replaces AiLyrics.Rules.SpeedMeter
{
    long _lastBytes, _lastTicks; bool _seeded;
    public double Fast, Slow;                           // bytes per second
    public void Sample(long bytes, long nowTicks)
    {
        if (!_seeded) { _lastBytes = bytes; _lastTicks = nowTicks; _seeded = true; return; }
        double dt = (nowTicks - _lastTicks) / (double)Stopwatch.Frequency;
        if (dt < 0.2) return;
        double inst = (bytes - _lastBytes) / dt;
        Fast = Fast <= 0 ? inst : Fast + (1 - Math.Exp(-dt / 3.0)) * (inst - Fast);
        Slow = Slow <= 0 ? inst : Slow + (1 - Math.Exp(-dt / 15.0)) * (inst - Slow);
        _lastBytes = bytes; _lastTicks = nowTicks;
    }
    public void Reset() => this = default;
}

/// <summary>-1: unknown. Rounded so the text changes rarely: 5 s steps under a minute, 1 min steps under an hour,
/// 5 min steps above.</summary>
public static int EtaSeconds(long remaining, double slowRate, int samples)
{
    if (samples < 20 || slowRate < 1024 || remaining <= 0) return remaining <= 0 ? 0 : -1;
    double s = remaining / slowRate;
    return s < 60 ? (int)Math.Ceiling(s / 5) * 5 : s < 3600 ? (int)Math.Ceiling(s / 60) * 60 : (int)Math.Ceiling(s / 300) * 300;
}
```

### 11.2 From the scheduler to the screen without allocating

Two kinds of change, two paths.

**Structure** (a row appears, ends, changes state or reason, moves in the order): rare. The scheduler builds a new
immutable `TransferRowFacts[]` and posts it; the UI thread assigns it to `Board.Rows` (a `Signal<IReadOnlyList<...>>`)
and bumps `Board.Version`. This allocates, and that is fine: it happens on events, not on frames.

**Figures** (bytes, speed, ETA): 4 times a second while a row runs and someone is watching.

```csharp
// Transfers.Host.cs
internal sealed class TransferBoard
{
    public const int Slots = 8;                                   // 6 can run; 2 spare for rows ending in the same tick
    public readonly Signal<IReadOnlyList<TransferRowFacts>> Rows = new(Array.Empty<TransferRowFacts>());
    public readonly Signal<int> Version = new(0);
    public readonly Signal<TransferTotals> Totals = new(default);   // counts and the banner: changes on events
    public readonly FloatSignal TotalFraction = new(0f);
    public readonly Signal<int> TotalSpeedKey = new(0);             // speed in 0.1 MB/s steps
    public readonly Signal<int> TotalEtaKey = new(-1);              // rounded seconds
    public readonly Signal<long> TotalDoneKey = new(0);             // bytes in 0.1 GB / 1 MB steps
    public readonly LiveSlot[] Live = Make();                       // fixed, created once
    ...
}

internal sealed class LiveSlot
{
    public readonly FloatSignal Fraction = new(0f);
    public readonly Signal<int> SpeedKey = new(0);
    public readonly Signal<int> EtaKey = new(-1);
    public readonly Signal<long> DoneKey = new(0);
}

// The frame the scheduler fills and the UI drains. Two fixed arrays swapped under a version counter: no allocation.
internal struct LiveFigures { public int Slot; public long Done, Total; public double Rate; public int Eta; }
static readonly LiveFigures[] s_back = new LiveFigures[TransferBoard.Slots], s_front = new LiveFigures[TransferBoard.Slots];
static int s_frontCount, s_tickPosted;
static readonly Action s_applyTick = ApplyTick;                     // ONE delegate, cached

// scheduler thread, in Tick(): fill s_back, then
//   lock (s_front) { copy s_back -> s_front; s_frontCount = n; }
//   if (s_watchers > 0 && Interlocked.Exchange(ref s_tickPosted, 1) == 0) Post(s_applyTick);

static void ApplyTick()                                             // UI thread
{
    Volatile.Write(ref s_tickPosted, 0);
    int n; lock (s_front) { n = s_frontCount; Array.Copy(s_front, s_ui, n); }
    for (int i = 0; i < n; i++)
    {
        ref readonly LiveFigures f = ref s_ui[i];
        LiveSlot slot = Board.Live[f.Slot];
        slot.Fraction.SetIfChanged(f.Total > 0 ? (float)((double)f.Done / f.Total) : 0f);
        slot.SpeedKey.Value = TransferRules.SpeedKey(f.Rate);       // a Signal<int> write of an equal value is a no-op
        slot.EtaKey.Value = f.Eta;
        slot.DoneKey.Value = TransferRules.BytesKey(f.Done);
    }
    // totals: the same four writes
}
```

Why this is zero allocation on a steady frame:

- The posted delegate is one static. The poster wraps it with a pooled wrapper (`PublishAfter.Wrap`,
  `Shell.Host.cs:459`; the comment at the planner's wake in the same file says the post "reuses the pooled
  `PublishAfter` wrapper") **(inferred that the pool covers every cached delegate; the first package measures it
  with `perf`)**.
- At most one tick is in the queue at a time (`s_tickPosted`).
- A row that is running owns one of 8 `LiveSlot`s (its index is in `TransferRowFacts.LiveSlot`, -1 when not
  running). Slots are assigned on a structure event, never on a tick.
- Numbers reach the screen as bound props: a bar is `ProgressBar.Create(slot.Fraction)` (`FloatSignal`, the same
  binding the update overlay documents: "a progress tick is a float write, not a reconcile",
  `Theming/Contracts/OverlayProps.cs:91-92`), a text is `Text = Prop.Of(cachedThunk)`.
- **Text is the trap.** `"12.4 MB/s"` is a new string. The thunks read a quantised key and return a cached string:
  `TransferText.Speed(int key)` holds an array of 2,048 strings (0.0 to 204.7 MB/s), `Eta(int seconds)` and
  `Bytes(long key)` hold small dictionaries filled on first use. A value seen before costs nothing; a new value
  allocates one string once. Speeds move in 0.1 MB/s steps, bytes in 1 MB steps under 1 GB and 0.1 GB above, ETAs in
  the steps of `EtaSeconds`.
- **Nobody watching, no ticks.** `s_watchers` counts mounted consumers (`Transfers.Watch`, the page's
  `UseActivation`). With none, the scheduler still meters but posts nothing.

The same tick calls `ITransferObserver.OnProgress(in TransferGroupProgress)` for watched groups: a struct by
reference, no allocation.

The types the board carries (`Transfers/Transfers.Board.cs`):

```csharp
/// <summary>One row as the scheduler knows it. Immutable; the array is rebuilt on structure events only.</summary>
internal readonly record struct TransferRowFacts(
    string Id, string ProviderId, string GroupId, string GroupLabel, string Label, long Length, long DurableBytes,
    byte State, BlockReason Reason, string ReasonDetail, TransferFault LastFault, int LastStatus,
    long RetryAtUtcMs, GateOverride Override, bool GroupPaused, int LiveSlot, long Seq);

internal readonly record struct TransferTotals(
    int Running, int Queued, int Failed, long TotalBytes, string Volume, long FreeBytes, long ShortBy,
    bool PausedAll, bool ReadOnly, string AuthProviderId, int WindowStart);

internal readonly record struct TransferIssue(long AtUtcMs, string Id, string Label, byte Event, TransferFault Fault, int Status, long Bytes, int Ms);

internal enum RootMoveMode : byte { Move, StartEmptyDeleteOld, StartEmptyKeepOld }

/// <summary>What the inspector stages (section 13.1): a whole board, with figures for the live slots.</summary>
internal sealed record TransferStaged(
    IReadOnlyList<TransferRowFacts> Rows, TransferTotals Totals, IReadOnlyList<TransferIssue> Issues, LiveFigures[] Figures);

/// <summary>Cached words for quantised figures (section 11.2). UI thread only.</summary>
internal static class TransferText
{
    public static string Speed(int key);          // key = bytes per second / 104,858 (0.1 MB/s steps)
    public static string Eta(int seconds);        // -1: ""
    public static string Bytes(long key);         // key from TransferRules.BytesKey
    public static IReadOnlyList<string> Hours { get; }   // 24 entries, the system's short time pattern
}
```

---

## 12. UI

Three surfaces: the Downloads page, a group of Settings dials, and the blocked banner (which is part of the page).
The AI-lyrics card keeps its look and is fed by the engine (section 14.3).

### 12.1 The Downloads page

Route `downloads`, glyph `Icons.Download`, a Common block like History (`Themes/Common/CommonHistory.cs`): one
template for every theme, an optional per-theme template later through `CommonBlocks.Register`.

Design rules it follows:

- **A row never moves when its state changes.** Rows are in one stable order (group, then enqueue order). A row that
  starts swaps the content of its fixed-width status box from a chip to figures; nothing around it shifts.
- **State is visible at rest.** Every waiting row shows why in a chip, without hover.
- **One home per verb.** Pause all is in the head only. Pause a group is on its header only. Cancel, Retry and
  Download now are on the row only. Settings are reached from the banner's action and from Settings itself.
- **Hit targets** are 40 DIP at Compact (`CommonTiers.Target`, `Themes/Common/Rules/Tiers.cs:29`).

Wide (content at Medium and above):

```
┌───────────────────────────────────────────────────────────────────────────────────────────────────┐
│ ⭳  Downloads                                    ( 3 downloading ) ( 41 waiting )   [ Pause all ]   │
│ ┌──────────────┬───────────────────┬────────────────────┬──────────────────────┐                   │
│ │ 12.4 MB/s    │ 1.8 GB of 6.2 GB  │ About 6 min        │ 214 GB               │   figure tiles:   │
│ │ Speed        │ Downloaded        │ Time left          │ Free on C:           │   fixed widths    │
│ └──────────────┴───────────────────┴────────────────────┴──────────────────────┘                   │
│ ▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░ │
├───────────────────────────────────────────────────────────────────────────────────────────────────┤
│ ⚠ Not enough space on C:   Downloads need 3.1 GB more.                        [ Storage settings ] │  0 or 1 banner
├───────────────────────────────────────────────────────────────────────────────────────────────────┤
│ [ All ] [ Problems ] [ Recent issues ]                                                              │
│                                                                                                     │
│ AI LYRICS · ENGLISH ──────────────────────────────────────────────────── 2 of 5      [ Pause ]      │  group, 40
│ separator.onnx        ▓▓▓▓▓▓░░░░░░░░   412 MB of 1.1 GB    8.2 MB/s   1 min             [ ✕ ]       │  row, 48
│ aligner-en.onnx       ░░░░░░░░░░░░░░   0 MB of 310 MB      ( Waiting )                  [ ✕ ]       │
│ runtime               ░░░░░░░░░░░░░░   0 MB of 96 MB       ( Metered network )  [ Download now ] [✕]│
│ FIXTURE ──────────────────────────────────────────────────────────────── 0 of 2      [ Pause ]      │
│ tone-440.wav          ░░░░░░░░░░░░░░   0 MB of 8 MB        ( Retrying in 12 s )         [ ✕ ]       │
│ tone-880.wav          ░░░░░░░░░░░░░░   0 MB of 8 MB        ( ! Checksum failed )   [ Retry ] [ ✕ ]  │
└───────────────────────────────────────────────────────────────────────────────────────────────────┘
   name: grows           bar: 160         size: 150            status: 190 (chip OR speed 90 + eta 100)   actions: 150
```

Compact (one column; the head scrolls with the list, the History rule, `Themes/Common/Rules/Tiers.cs:127-133`):

```
┌──────────────────────────────────────┐
│ ⭳  Downloads                          │
│ ( 3 downloading ) ( 41 waiting )      │
│ [ Pause all                         ] │  40 tall
│ ┌──────────────────┬─────────────────┐│
│ │ 12.4 MB/s        │ About 6 min     ││  two tiles a row
│ │ Speed            │ Time left       ││
│ ├──────────────────┼─────────────────┤│
│ │ 1.8 GB of 6.2 GB │ 214 GB          ││
│ │ Downloaded       │ Free on C:      ││
│ └──────────────────┴─────────────────┘│
│ ▓▓▓▓▓▓▓▓▓▓░░░░░░░░░░░░░░░░░░░░░░░░░░ │
│ ⚠ Not enough space on C:              │
│   Downloads need 3.1 GB more.         │
│   [ Storage settings ]                │
│ [ All ][ Problems ][ Recent issues ]  │
│ AI LYRICS · ENGLISH      2 of 5 [ ⏸ ] │
│ separator.onnx                  [ ✕ ] │  row, 72: two lines
│ ▓▓▓▓░░░░  412 MB of 1.1 GB · 8.2 MB/s │
│ runtime                         [ ✕ ] │
│ ( Metered network ) [ Download now ]  │
└──────────────────────────────────────┘
```

Recent issues (third selector item): a plain list of at most 50 lines, newest first, no virtual list (History's
rule for a capped log, `CommonHistory.cs:15-17`).

```
│ [ All ] [ Problems ] [ Recent issues ]                                            [ Clear ]         │
│ 14:02   aligner-en.onnx    The server was busy (503). Trying again in 8 s.                          │
│ 13:58   separator.onnx     The file did not match its checksum. Downloading it again.               │
│ 13:41   tone-880.wav       Checksum failed twice. Stopped.                               [ Retry ]  │
```

Empty: `Controls.Vacancy(VacancyVoice.Empty, VacancyScale.Page, title, caption)` (`Platform/Controls.cs:1550`; "Nothing is downloading" /
"Things you save for offline listening show up here."), no action, as History does (`CommonHistory.cs:193-195`).
Problems with nothing wrong: `VacancyVoice.NoMatch`, "No problems".

There is no skeleton: the board is in memory before the page can mount (it is loaded at `Use`), so the page is
synchronous like History.

#### Component tree

```
Pages.Downloads  (CommonDownloads.Template)
└─ BoxEl row, Grow 1                                   the Huge fill rule: one column capped at layout.MaxWidth
   └─ BoxEl column, MaxWidth = layout.MaxWidth
      ├─ Head                         key downloads:head          pinned; scrolls with the list at Compact / Short
      │  ├─ title row: Ui.Icon(Icons.Download) · R.Type.PageHero · StatPill ×2 · CommonTouch.Button(Pause all | Resume all)
      │  ├─ figure tiles ×4           key downloads:figure:<n>    fixed Width; value TextEl { Text = Prop.Of(thunk) }
      │  └─ ProgressBar.Create(props.Total.Fraction, width)        key downloads:total
      ├─ Banner                       key downloads:banner        InfoBar.Create(...) or nothing
      ├─ SelectorBar.Create(views, view)                           key downloads:views
      └─ body, by view:
         ├─ All / Problems:  ItemsView.CreateBound<DownloadsRow>(BoundItems.From(props.Rows, default), Row,
         │                       RepeatLayout.Extents(ExtentOf, layout.RowExtent), options)      key downloads:list
         │     Row (one persistent slot, bound to scope.Item):
         │       Group:  eyebrow TextEl · rule · count TextEl · CommonTouch.Button(Pause | Resume)   key downloads:group:<id>
         │       Item:   name TextEl (Grow 1, ellipsis)                                              key downloads:row:<id>
         │               bar: track BoxEl(Width 160) > fill BoxEl { Width = Prop.Of(barThunk) }
         │               size: TextEl { Text = Prop.Of(doneThunk) } + TextEl(" of 1.1 GB")           Width 150
         │               status box (Width 190):  chip   OR   speed TextEl (90) + eta TextEl (100)
         │               actions (Width 150, right-aligned): [Download now | Retry | Resume]? · IconButton(✕)
         └─ Recent issues:   Ui.ScrollView(column of IssueRow)                                       key downloads:issues
```

The fill of a row's bar is a `BoxEl` with a bound `Width` (`BoxEl.Width` is a `Prop<float>`; a bound one is a scoped
relayout of that box only). `ProgressBar.Create` takes one `FloatSignal`, which fits the head's total bar but not a
recycled row whose transfer changes, so the row draws its own two boxes.

#### Contract (`Theming/Contracts/ViewKeys.Downloads.cs`, `Theming/Contracts/DownloadsProps.cs`)

```csharp
public static partial class ViewKeys
{
    /// <summary>The downloads page (the `downloads` route). Mounted by `Downloads.Page`. Props: <see cref="DownloadsPageProps"/>.</summary>
    public static readonly ViewKey<DownloadsPageProps> DownloadsPage = new("Pages.Downloads");
}

public enum DownloadsRowKind : byte { Group, Item }
public enum DownloadsRowState : byte { Running, Finishing, Waiting, Blocked, Failed }
public enum DownloadsRowAction : byte { None, DownloadNow, Retry, Resume }
public enum DownloadsTone : byte { Neutral, Caution, Critical }
public enum DownloadsBanner : byte { None, ReadOnly, Storage, SignIn, Portal, Offline, Metered, BatterySaver, OnBattery, Schedule, Paused }

/// <summary>One line of the list. Every string is final: the core chose the words.</summary>
/// <param name="LiveSlot">The index into <see cref="DownloadsPageProps.Live"/> while it runs; -1 otherwise.</param>
public readonly record struct DownloadsRow(
    DownloadsRowKind Kind, string Id, string Title, string TotalText, DownloadsRowState State,
    string Chip, DownloadsTone Tone, int LiveSlot, DownloadsRowAction Action, string CountText, bool Paused);

public readonly record struct DownloadsIssue(string Time, string Title, string Text, string RetryId);

/// <summary>What changes on events, not on ticks.</summary>
public readonly record struct DownloadsTotals(
    int Running, int Waiting, int Problems, bool PausedAll, string TotalText, string FreeText, string FreeLabel,
    DownloadsBanner Banner, string BannerTitle, string BannerText, string BannerAction);

/// <summary>The figures of one running transfer. Signals the template may only bind, never read in a render.</summary>
public sealed record DownloadsLive
{
    public required FloatSignal Fraction { get; init; }
    public required IReadSignal<int> SpeedKey { get; init; }
    public required IReadSignal<int> EtaKey { get; init; }
    public required IReadSignal<long> DoneKey { get; init; }
}

public sealed record DownloadsPageProps
{
    public required IReadSignal<IReadOnlyList<DownloadsRow>> Rows { get; init; }      // already filtered by View
    public required IReadSignal<IReadOnlyList<DownloadsIssue>> Issues { get; init; }
    public required IReadSignal<DownloadsTotals> Totals { get; init; }
    public required IReadSignal<int> View { get; init; }                               // 0 All, 1 Problems, 2 Recent issues
    public required DownloadsLive Total { get; init; }
    public required IReadOnlyList<DownloadsLive> Live { get; init; }                   // fixed length, created once
    public required Func<int, string> SpeedText { get; init; }                         // cached strings (section 11.2)
    public required Func<int, string> EtaText { get; init; }
    public required Func<long, string> BytesText { get; init; }
    public required Action<int> SetView { get; init; }
    public required Action<bool> PauseAll { get; init; }
    public required Action<string, bool> PauseGroup { get; init; }
    public required Action<string> Cancel { get; init; }
    public required Action<string, DownloadsRowAction> Act { get; init; }
    public required Action ClearIssues { get; init; }
    public required Action BannerAct { get; init; }
    public required Action<bool> Watching { get; init; }                               // page shown / hidden: starts and stops the 4 Hz tick
}
```

No `Signal<T>` member, no engine type, no namespace a theme may not see. A `FloatSignal` member has a precedent in
the contract (`Theming/Contracts/OverlayProps.cs:91-92`). The change file says `contract: additive`.

#### Core host (`Screens/DownloadsPage.Host.cs`)

```csharp
public static partial class Downloads
{
    static DownloadsPageProps? s_props;

    /// <summary>The page. The props are one cached object, so an unchanged mount skips the template.</summary>
    public static Element Page() => Slots.View(ViewKeys.DownloadsPage, s_props ??= Build());

    /// <summary>Called once by App.cs beside the other page installs.</summary>
    public static void InstallPages() => Shell.SetPage(Shell.RouteKind.Downloads, static (in Shell.Route _) => Page());

    static DownloadsPageProps Build()
    {
        TransferBoard b = Transfers.Board;
        var live = new DownloadsLive[TransferBoard.Slots];
        for (int i = 0; i < live.Length; i++)
            live[i] = new DownloadsLive { Fraction = b.Live[i].Fraction, SpeedKey = b.Live[i].SpeedKey, EtaKey = b.Live[i].EtaKey, DoneKey = b.Live[i].DoneKey };
        return new DownloadsPageProps
        {
            Rows = s_rows, Issues = s_issues, Totals = s_totals, View = s_view,
            Total = new DownloadsLive { Fraction = b.TotalFraction, SpeedKey = b.TotalSpeedKey, EtaKey = b.TotalEtaKey, DoneKey = b.TotalDoneKey },
            Live = live,
            SpeedText = TransferText.Speed, EtaText = TransferText.Eta, BytesText = TransferText.Bytes,
            SetView = static v => { s_view.Value = v; Reproject(); },
            PauseAll = static on => SettingsVerbs.SetDownloadsPaused(on),
            PauseGroup = static (g, on) => Transfers.PauseGroup(g, on),
            Cancel = static id => Transfers.Cancel(new TransferId(id)),
            Act = static (id, a) => Act(id, a),
            ClearIssues = static () => Transfers.ClearIssues(),
            BannerAct = static () => BannerAct(),
            Watching = static on => Transfers.SetWatching(on),
        };
    }
}
```

`s_rows`, `s_issues`, `s_totals`, `s_view` are signals this file owns. One UI-thread effect reads
`Transfers.Board.Version` and calls `Reproject()`, which maps `TransferRowFacts` to `DownloadsRow` (the chip words
from `Strings.Downloads.*`, the banner from `TransferRules.Banner`). It runs on structure events only.

#### The block (`Themes/Common/CommonDownloads.cs`), the parts that matter

```csharp
internal static class CommonDownloads
{
    public static Element Template(DownloadsPageProps props, in ViewContext ctx)
    {
        var hooks = ctx.Hooks;
        var view = hooks.UseSignal(props.View.Peek());
        var labels = hooks.UseRef<string[]?>(null);
        hooks.UseActivation(onActivated: () => props.Watching(true), onDeactivated: () => props.Watching(false));
        // Built once per mount: a fresh array per render re-pushes the selector's props (CommonHistory.cs:44-52).
        labels.Value ??= [Loc.Get(Strings.Downloads.View.All), Loc.Get(Strings.Downloads.View.Problems), Loc.Get(Strings.Downloads.View.Issues)];

        DownloadsTotals totals = props.Totals.Value;                    // event-rate: a render per change is right
        var layout = CommonDownloadsLayout.For(ctx.Tier());

        Element head = Head(props, totals, layout);
        Element? banner = totals.Banner == DownloadsBanner.None ? null : Banner(props, totals, layout);
        Element views = SelectorBar.Create(labels.Value, view, onChange: props.SetView) with { Key = "downloads:views" };
        Element body = view.Value == 2 ? Issues(props, layout) : List(props, layout);
        // ... assembled into the History page's capped column (CommonHistory.cs:67-85)
    }

    // A figure tile: the value is BOUND. The thunk is built once per mount; the string it returns is cached by key.
    static BoxEl Figure(string key, Func<string> value, string label, float width) => new()
    {
        Key = key, Direction = 1, Width = width, Gap = Spacing.XS,
        Children =
        [
            new TextEl("") { Text = Prop.Of(value), Size = CommonDownloadsRules.FigureSize, Weight = CommonDownloadsRules.FigureWeight, Color = Tok.TextPrimary },
            new TextEl(label) { Size = CommonDownloadsRules.SmallSize, Color = Tok.TextSecondary },
        ],
    };

    // The row template runs ONCE per persistent slot; everything that differs per item is a thunk over scope.Item.
    static Element Row(BoundItemScope<DownloadsRow> scope, DownloadsPageProps props, CommonDownloadsLayout layout)
    {
        IReadSignal<DownloadsRow> item = scope.Item;
        IReadOnlyList<DownloadsLive> live = props.Live;
        float bar = CommonDownloadsRules.BarWidth;
        return new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.M, Height = layout.RowExtent,
            Children =
            [
                new TextEl("") { Text = Prop.Of(() => item.Value.Title), Grow = 1f, MinWidth = 0f, Trim = TextTrim.CharacterEllipsis },
                new BoxEl                                                // the track
                {
                    Width = bar, Height = CommonDownloadsRules.BarHeight, Corners = Radii.FullAll, Fill = Tok.FillSubtleSecondary,
                    Children =
                    [
                        new BoxEl                                        // the fill: a bound width, a scoped relayout
                        {
                            Height = CommonDownloadsRules.BarHeight, Corners = Radii.FullAll, Fill = CommonDownloadsRules.BarFill,
                            Width = Prop.Of(() => { int s = item.Value.LiveSlot; return s < 0 ? 0f : live[s].Fraction.Value * bar; }),
                        },
                    ],
                },
                // ... size, status box, actions: the same pattern
            ],
        };
    }
}
```

`Tok.TextPrimary`, `Tok.TextSecondary`, `Tok.FillSubtleSecondary`, `Spacing.XS/M`, `Radii.FullAll` and `R.Type.PageHero`
are used by `CommonHistory.cs:128-185`. The accent fill token and whether a `Prop.Of` thunk re-subscribes when the
signal it reads changes (the row's live slot) were not looked up **(inferred; check with `fg.py api` and the fgpu
skill's `engine/controls-tokens.md`)**. Numbers live in `Themes/Common/Rules/CommonDownloadsRules.cs` (analyzers
WVTH003 / WVTH013), the tier record in `Themes/Common/Rules/Tiers.cs`:

```csharp
/// <param name="RowExtent">48 with one line, 72 with two (Compact).</param>
public readonly record struct CommonDownloadsLayout(float Gutter, float MaxWidth, bool Compact, bool HeaderScrolls, float Target, float RowExtent, int TilesPerRow)
{
    public static CommonDownloadsLayout For(in TierFacts tier)
    {
        bool compact = CommonTiers.Stacks(tier.Content);
        return new(CommonTiers.WideGutter(tier.Content), CommonTiers.ColumnMax, compact, CommonTiers.Short(tier.Height) || compact,
            CommonTiers.Target(tier.Content), compact ? CommonDownloadsRules.RowTwoLines : CommonDownloadsRules.RowOneLine, compact ? 2 : 4);
    }
}
```

#### Registration

- `Themes/Common/CommonBlocks.cs`: a parameter `ViewTemplate<DownloadsPageProps>? downloads = null, string
  downloadsTemplateId = "common.downloads"` and the line
  `views.Add(ViewKeys.DownloadsPage, downloads ?? CommonDownloads.Template, downloadsTemplateId);` beside the History
  line (`CommonBlocks.cs:45`). No theme file changes.
- `Shell/Shell.cs`: `Downloads` appended as the last `RouteKind` member and the matching last row of `s_routes`
  (the newest rows are appended after `NotFound` on this branch, `Shell.cs:90-91`, `220-223`; the enum order and the
  table order must stay equal):
  `new(RouteKind.Downloads, "downloads", false, Strings.Nav.Downloads, Icons.Download, true, false, false),`
  The sixth column is `DeveloperOnly` (`Shell.cs:126-127`): `true` until the first offline provider ships (D12).
- `App.cs`: `Downloads.InstallPages();` beside the other page installs.

### 12.2 Reason chips

The core maps a reason to words and a tone; the template only draws. Chips are the app's static badge,
`Controls.Chip(text, glyph, tone)` (`Platform/Controls.Podcast.cs:51`).

| Reason | Chip | Tone | Row action |
|---|---|---|---|
| `Queued` | Waiting | Neutral | none |
| `PausedAll`, `PausedGroup` | Paused | Neutral | Resume (group pause only) |
| `Storage` | Not enough space | Critical | none (the banner carries it) |
| `Auth` | Sign in needed | Critical | none (the banner carries it) |
| `Offline` | No connection | Caution | none |
| `CaptivePortal` | Network sign-in needed | Caution | none |
| `HostDown` | Server not answering | Caution | none |
| `Metered` | Metered network | Neutral | Download now |
| `BatterySaver` | Battery saver | Neutral | Download now |
| `OnBattery` | On battery | Neutral | Download now |
| `ScheduleWindow` | Starts at 01:00 | Neutral | Download now |
| `RetryAt` | Retrying in 12 s | Caution | none |
| `Playback` | Waiting for playback | Neutral | none |
| `Moving` | Moving files | Neutral | none |
| `ReadOnly` | Open in another window | Neutral | none |
| state `Failed` | the fault's short text (Checksum failed, File not found, Folder not reachable) | Critical | Retry |

"Retrying in 12 s" counts down. It is a bound text over a 1 Hz `UseInterval` in the page (the hook pauses while the
page is parked), reading the row's deadline; it uses the same cached-string table as the ETA.

### 12.3 The banner

At most one, chosen by `TransferRules.Banner` in this order, and only when at least one row waits for that reason:

| Banner | Severity | Title · message | Action |
|---|---|---|---|
| `ReadOnly` | Informational | Downloads are open in another Wavee window. | none |
| `Storage` | Error | Not enough space on C: · Downloads need 3.1 GB more. | Storage settings |
| `SignIn` | Error | Sign in to keep downloading. · {provider} needs you to sign in again. | Sign in (the provider's own verb) |
| `Portal` | Warning | This network needs you to sign in. | Open sign-in page |
| `Offline` | Warning | You're offline. · Downloads continue when the connection is back. | none |
| `Metered` | Informational | Downloads wait on metered networks. · 41 waiting. | Download anyway |
| `BatterySaver` | Informational | Downloads wait while battery saver is on. | Download anyway |
| `OnBattery` | Informational | Downloads wait on battery power. | Download anyway |
| `Schedule` | Informational | Downloads start at 01:00. | Download now |
| `Paused` | Informational | Downloads are paused. | Resume |

`InfoBar.Create(severity, title, message, isClosable: false, actionButton: ...)` with key `downloads:banner`.
"Download anyway" boosts every row waiting for that reason with the matching override; it does not change the
setting.

The `Offline` banner is suppressed while the shell's own lane shows (`FrameRules.ShowsOfflineStrip`,
`Shell/Shell.cs:2060`): the lane already says it, and the owner rule is one loud layer. The core host passes that
fact into `TransferRules.Banner`; the theme never reads `Auth`.

Outside the page a blocked queue is quiet, with two exceptions that speak once through `Notify.Say` (`Platform/Controls.cs:1712`, deduplicated by
key): the volume fell under its floor, and a provider needs sign-in.

### 12.4 Settings

A new group `downloads` in the Storage category, after `playbackCache` (`Screens/SettingsSpec.Storage.cs:82`). Keys
in `Platform.Keys` (`Platform/Platform.cs`, beside the cache keys at `334-339`):

```csharp
public static readonly SettingKey<string> DownloadsBasePath = new("downloads.basePath", "");      // "" = <LocalFolder>\Offline\media
public static readonly SettingKey<long>   DownloadsQuotaBytes = new("downloads.quotaBytes", 0L);  // 0 = no limit
public static readonly SettingKey<bool>   DownloadsOnMetered = new("downloads.onMetered", false);
public static readonly SettingKey<bool>   DownloadsOnBattery = new("downloads.onBattery", true);
public static readonly SettingKey<bool>   DownloadsWindowOn = new("downloads.window.on", false);
public static readonly SettingKey<int>    DownloadsWindowStart = new("downloads.window.start", 60);   // minutes after midnight
public static readonly SettingKey<int>    DownloadsWindowEnd = new("downloads.window.end", 420);
public static readonly SettingKey<int>    DownloadsCapKiB = new("downloads.capKiB", 0);              // KiB per second, 0 = no limit
public static readonly SettingKey<bool>   DownloadsPaused = new("downloads.paused", false);
```

```csharp
Group("downloads", Strings.Settings.Groups.Storage.Downloads, Strings.Settings.Downloads.GroupSub,
    // The PATH is the description, as for the cache (SettingsSpec.Storage.cs:104-107); the move is the two-dialog flow.
    Make("storage.downloads.location", K.Action, Strings.Settings.Downloads.ChooseLocation,
        SettingsWriter.OfAction("downloads.chooseLocation", SettingsVerbs.ChooseDownloadsLocation), glyph: "FolderOpen",
        caption: static _ => Transfers.RootPath("media"), enabled: DownloadsWritable, silent: true),
    Make("storage.downloads.location.default", K.Action, Strings.Settings.Storage.UseDefaultLocation,
        SettingsWriter.OfAction("downloads.defaultLocation", SettingsVerbs.UseDefaultDownloadsLocation),
        parent: "storage.downloads.location", enabled: DownloadsWritable, silent: true),
    Make("storage.downloads.limit", K.Choice, Strings.Settings.Downloads.Limit,
        SettingsWriter.OfChoice("downloads.limit", SettingsVerbs.SetDownloadsLimit), glyph: "RowSize",
        captionKey: Strings.Settings.Downloads.LimitSub, value: s => TransferRules.QuotaIndex(s.Get(Platform.Keys.DownloadsQuotaBytes)),
        choices: [Strings.Settings.Downloads.NoLimit, Strings.Settings.Downloads.Gb10, Strings.Settings.Downloads.Gb25,
                  Strings.Settings.Downloads.Gb50, Strings.Settings.Downloads.Gb100, Strings.Settings.Downloads.Gb250, Strings.Settings.Downloads.Gb500]),
    Make("storage.downloads.metered", K.Toggle, Strings.Settings.Downloads.Metered,
        SettingsWriter.OfToggle("downloads.metered", SettingsVerbs.SetDownloadsOnMetered), glyph: "Globe",
        captionKey: Strings.Settings.Downloads.MeteredSub, value: BoolOf(Platform.Keys.DownloadsOnMetered), aliases: ["mobile data", "hotspot"]),
    Make("storage.downloads.battery", K.Toggle, Strings.Settings.Downloads.Battery,
        SettingsWriter.OfToggle("downloads.battery", SettingsVerbs.SetDownloadsOnBattery), glyph: "Pause",
        captionKey: Strings.Settings.Downloads.BatterySub, value: BoolOf(Platform.Keys.DownloadsOnBattery), aliases: ["energy saver"]),
    Make("storage.downloads.schedule", K.Toggle, Strings.Settings.Downloads.Schedule,
        SettingsWriter.OfToggle("downloads.schedule", SettingsVerbs.SetDownloadsWindowOn), glyph: "Clock",
        captionKey: Strings.Settings.Downloads.ScheduleSub, value: BoolOf(Platform.Keys.DownloadsWindowOn)),
    Make("storage.downloads.schedule.from", K.Choice, Strings.Settings.Downloads.From,
        SettingsWriter.OfChoice("downloads.windowStart", SettingsVerbs.SetDownloadsWindowStart), parent: "storage.downloads.schedule",
        value: s => s.Get(Platform.Keys.DownloadsWindowStart) / 60, liveChoices: static _ => TransferText.Hours),
    Make("storage.downloads.schedule.until", K.Choice, Strings.Settings.Downloads.Until,
        SettingsWriter.OfChoice("downloads.windowEnd", SettingsVerbs.SetDownloadsWindowEnd), parent: "storage.downloads.schedule",
        value: s => s.Get(Platform.Keys.DownloadsWindowEnd) / 60, liveChoices: static _ => TransferText.Hours),
    Make("storage.downloads.speed", K.Choice, Strings.Settings.Downloads.Speed,
        SettingsWriter.OfChoice("downloads.speed", SettingsVerbs.SetDownloadsCap), glyph: "Speed",
        captionKey: Strings.Settings.Downloads.SpeedSub, value: s => TransferRules.CapIndex(s.Get(Platform.Keys.DownloadsCapKiB)),
        choices: [Strings.Settings.Downloads.NoLimit, Strings.Settings.Downloads.Kb512, Strings.Settings.Downloads.Mb1,
                  Strings.Settings.Downloads.Mb2, Strings.Settings.Downloads.Mb5, Strings.Settings.Downloads.Mb10, Strings.Settings.Downloads.Mb25]),
    Make("storage.downloads.open", K.Action, Strings.Settings.Downloads.Open,
        SettingsWriter.OfAction("downloads.open", SettingsVerbs.OpenDownloads), glyph: "Download", tier: SettingsTier.Developer, silent: true)),
```

The argument names are `Make`'s own (`Screens/SettingsSpec.cs:421-451`) and the first five dials copy the shape of
the cache dials (`SettingsSpec.Storage.cs:83-110`). The exact types of `caption:` and `liveChoices:` and the glyph
names `Globe`, `Clock`, `Speed`, `Download` were not checked against a compiled call **(inferred; confirm when
coding)**. The schedule children are enabled only while the toggle is on, with the `enabled:` pattern of
`NeedsAudioCache` (`SettingsSpec.Storage.cs:150-151`).

| Row | Control | Default | Writes | Then |
|---|---|---|---|---|
| Download location | Action, caption = the live path | `<LocalFolder>\Offline\media` | `DownloadsBasePath`, after the move's swap | folder picker, then the cache's two dialogs (`Screens/Settings.Host.cs:403-446`): Move existing (default) / Start empty, then Delete old / Leave old; `Transfers.MoveRoot` |
| Use the default location | Action (child) | | same | same |
| Storage limit | Choice: No limit, 10, 25, 50, 100, 250, 500 GB | No limit | `DownloadsQuotaBytes` | `Transfers.SetPolicy`; a limit under what is stored is accepted and blocks new downloads with `Storage` (it deletes nothing) |
| Download on metered networks | Toggle | off | `DownloadsOnMetered` | `Transfers.SetPolicy` |
| Download on battery power | Toggle | on | `DownloadsOnBattery` | `Transfers.SetPolicy` |
| Only download during set hours | Toggle | off | `DownloadsWindowOn` | `Transfers.SetPolicy` |
| From / Until | Choice, 24 hours in the system's short time format | 01:00 / 07:00 | `DownloadsWindowStart`, `DownloadsWindowEnd` (minutes) | `Transfers.SetPolicy` |
| Download speed limit | Choice: No limit, 512 KB/s, 1, 2, 5, 10, 25 MB/s | No limit | `DownloadsCapKiB` | `Transfers.SetPolicy` |
| Open downloads | Action, Developer tier | | | `Shell.GoTo(new Shell.Route(Shell.RouteKind.Downloads))` (the Logs dial's shape, `Screens/SettingsSpec.Help.cs:193`) |

Verbs go in `public static partial class SettingsVerbs` in `SettingsSpec.Storage.cs` (where `SetBudgetMode` and its
siblings are, `172-199`). Each writes its key and calls `Transfers.SetPolicy(TransferPolicy)` with the whole policy
read fresh from settings. Pause all is not a Settings row: its one home is the page's head, and it writes
`DownloadsPaused` so it survives a restart.

Battery saver has no row: it always holds downloads (section 4.2). The local-scan pause on saver is its own setting
(`SettingsSpec.Storage.cs:45-47`) and stays as it is.

### 12.5 Strings (`assets/loc/en-US.json`)

Keys flatten to `Strings.*` by source generation (the file's own `$comment`). New keys, all referenced by the code
above (FLLOC005 fails an unreferenced key, per the same comment):

```json
"nav": { "downloads": "Downloads" },
"downloads": {
  "empty": { "title": "Nothing is downloading", "caption": "Things you save for offline listening show up here." },
  "noProblems": "No problems",
  "view": { "all": "All", "problems": "Problems", "issues": "Recent issues" },
  "stat": { "running": "{count} downloading", "waiting": "{count} waiting" },
  "figure": { "speed": "Speed", "done": "Downloaded", "timeLeft": "Time left", "free": "Free on {drive}" },
  "doneOf": " of {total}",
  "pauseAll": "Pause all", "resumeAll": "Resume all", "pause": "Pause", "resume": "Resume",
  "cancel": "Cancel download", "retry": "Retry", "downloadNow": "Download now", "clearIssues": "Clear",
  "groupCount": "{done} of {total}",
  "eta": { "under": "Less than a minute", "minutes": "About {count} min", "hours": "About {hours} h {minutes} min" },
  "chip": {
    "waiting": "Waiting", "paused": "Paused", "storage": "Not enough space", "auth": "Sign in needed",
    "offline": "No connection", "portal": "Network sign-in needed", "hostDown": "Server not answering",
    "metered": "Metered network", "saver": "Battery saver", "battery": "On battery", "schedule": "Starts at {time}",
    "retry": "Retrying in {seconds} s", "playback": "Waiting for playback", "moving": "Moving files",
    "readOnly": "Open in another window", "finishing": "Finishing"
  },
  "fault": {
    "hash": "Checksum failed", "gone": "File not found", "volume": "Folder not reachable", "path": "Folder name too long",
    "denied": "No permission to write", "server": "The server refused", "network": "Connection failed", "unknown": "Download failed"
  },
  "issue": {
    "busy": "The server was busy ({status}). Trying again in {seconds} s.",
    "reset": "The connection dropped. Continuing from {done}.",
    "stall": "No data for {seconds} s. Trying again.",
    "hash": "The file did not match its checksum. Downloading it again.",
    "hashStopped": "Checksum failed twice. Stopped.",
    "changed": "The file changed on the server. Starting again.",
    "gone": "The file is no longer available.",
    "diskFull": "The disk is full. Waiting for space.",
    "sharing": "Another program was using the file. Trying again."
  },
  "banner": {
    "readOnly": "Downloads are open in another Wavee window.",
    "storageTitle": "Not enough space on {drive}", "storageText": "Downloads need {bytes} more.", "storageAction": "Storage settings",
    "signInTitle": "Sign in to keep downloading.", "signInText": "{provider} needs you to sign in again.", "signInAction": "Sign in",
    "portal": "This network needs you to sign in.", "portalAction": "Open sign-in page",
    "offlineTitle": "You're offline.", "offlineText": "Downloads continue when the connection is back.",
    "metered": "Downloads wait on metered networks.", "saver": "Downloads wait while battery saver is on.",
    "battery": "Downloads wait on battery power.", "schedule": "Downloads start at {time}.",
    "waiting": "{count} waiting.", "anyway": "Download anyway", "paused": "Downloads are paused."
  },
  "toast": { "storage": "Downloads paused: {drive} is almost full.", "signIn": "Downloads paused: {provider} needs you to sign in." }
},
"settings": {
  "groups": { "storage": { "downloads": "Downloads" } },
  "downloads": {
    "groupSub": "Where saved music goes and when it downloads",
    "chooseLocation": "Download location",
    "moveTitle": "Move your downloads?", "moveBody": "Wavee can move what you have downloaded to the new folder, or start empty there.",
    "limit": "Storage limit", "limitSub": "The most space downloads may use", "noLimit": "No limit",
    "gb10": "10 GB", "gb25": "25 GB", "gb50": "50 GB", "gb100": "100 GB", "gb250": "250 GB", "gb500": "500 GB",
    "metered": "Download on metered networks", "meteredSub": "Mobile hotspots and connections with a data limit",
    "battery": "Download on battery power", "batterySub": "Battery saver always pauses downloads",
    "schedule": "Only download during set hours", "scheduleSub": "Downloads wait outside these hours", "from": "From", "until": "Until",
    "speed": "Download speed limit", "speedSub": "Leaves room for everything else on your connection",
    "kb512": "512 KB/s", "mb1": "1 MB/s", "mb2": "2 MB/s", "mb5": "5 MB/s", "mb10": "10 MB/s", "mb25": "25 MB/s",
    "open": "Open downloads"
  }
}
```

Units follow the app's one formatter (binary divisors labelled KB / MB / GB: `Settings.StorageFormat.Bytes`, which
`AiLyrics.Rules.FormatBytes` already calls, `AiLyrics/AiLyrics.Rules.cs:115`).

---

## 13. Diagnostics and verification runs

There are no tests. Three doors, all without an environment switch: a staged board for pictures, the real engine on
the fixture transport for behaviour, and a diag verb for the real window.

### 13.1 `state kind=downloads` (pictures)

The headless server does not start the engine, as it does not start AI lyrics
(`Screens/Diagnostics.Inspect.AiLyrics.cs`, file header). `Transfers.Stage(TransferStaged? board)` publishes a
fabricated board and makes every verb inert while `Transfers.Staged` is true, exactly the door `AiLyrics.Stage` is
(`AiLyrics/AiLyrics.Host.cs:133-137`); `null` puts the empty board back, and a mount restores it
(`RestoreAiLyrics`, `Diagnostics.Inspect.AiLyrics.cs:70-76`).

Changes: `"downloads"` joins `Inspect.StateKinds` (`Screens/Diagnostics.Inspect.Protocol.cs:353`); the cases are
declared on the `state` verb's row the way `ai` is (`Protocol.cs:509-525`; every argument must be declared);
one dispatch line beside the others (`Screens/Diagnostics.Inspect.cs:697-703`); the method is
`DownloadsState(int id, string name, Inspect.Args a)` in a new `Screens/Diagnostics.Inspect.Downloads.cs`, built like
`AiState` (`Diagnostics.Inspect.AiLyrics.cs:35-67`): stage, `RunFrames(30)` unless tracing, reply with `Settled`.

| `value=` | The board it stages |
|---|---|
| `none` | the real (empty) board back |
| `empty` | no rows |
| `waiting` | the `active` board before anything started: the same 7 rows, all `Queued` |
| `active` | 2 groups, 3 running at fixed figures, 4 waiting |
| `blocked-storage` | 6 rows with `Storage`, the Storage banner |
| `blocked-metered` | 1 running with an override, 5 with `Metered`, the Metered banner |
| `blocked-offline` | all `Offline`, the Offline banner |
| `paused` | paused all |
| `error` | 2 `Failed` (checksum, not found), 1 `RetryAt`, 6 recent issues |
| `mixed` | one row of every reason and state: the alignment picture |
| `many` | 2,000 rows in 40 groups |

Reply: `{"kind":"downloads","value":"active","rows":9,"running":3,"waiting":4,"problems":0,"banner":"none"}`.

### 13.2 The `downloads` inspector verb (behaviour)

A new `Inspect.Verb.Downloads` (enum `Protocol.cs:99-105`, a table row with every argument declared like `usage` at
`727` and `localscan` at `902`, the name map at `971-974`, a case in the dispatch beside `Diagnostics.Inspect.cs:448`).
It runs the **real** engine in the server's scratch profile (`--profile`, `docs/guide/agent-inspect.md:23`) with the
fixture provider only. The fixture's transport is in-process, so `Wire.GoOffline` does not refuse it
(`Platform/Platform.Wire.cs:155-157`) and the reply's `networkLeaks` stays 0.

| `do=` | Arguments | Does |
|---|---|---|
| `start` | `idle?`, `connect?`, `flush?` (ms / bytes: shorter timers and resume points for the run) | `Transfers.Use` with `Immediate`, the fixture registered, a staged environment (online, unmetered, plugged, idle) |
| `add` | `files`, `bytes`, `group?`, `class?`, `parts?`, `fault?` | enqueue fixture files (names `tone-<n>.wav`) |
| `env` | `online?`, `portal?`, `metered?`, `battery?`, `saver?`, `playback?`, `minute?`, `free?`, `total?` | set the staged environment and the staged drive facts |
| `policy` | `metered?`, `battery?`, `window?`, `cap?`, `quota?`, `paused?` | `Transfers.SetPolicy` |
| `verb` | `verb=pause\|resume\|cancel\|retry\|boost\|forget`, `id?`, `group?`, `gates?` | the public verbs |
| `wait` | `until=idle\|done\|blocked\|failed`, `max` (ms) | runs frames paced to the wall clock until the condition holds; replies with the time it took |
| `snapshot` | | the JSON of section 13.3 |
| `step` | `n` | staged boards only: advance the figures `n` ticks |
| `suspend`, `resume` | | the two power commands, called directly |
| `move` | `to`, `mode` | `Transfers.MoveRoot` on the fixture root |
| `sweep` | | the orphan sweep now |
| `stop` | | `Transfers.Shutdown()`; replies with the milliseconds it took |
| `crash` | | drops the engine without a flush or a batch write, so a following `start` runs recovery |

Frames are fake-clock in the inspector and the engine runs on real threads, so `wait` and a `trace realtime=true`
(the guide's `trace` table names it for "a download") are the two ways to let wall time pass.

### 13.3 `wavee://diag?cmd=downloads` (the real window)

Developer-only like every diag verb. Add `DiagCommand.Downloads` (`Screens/EvidenceReport.cs:20`), a case in
`TryParseDiag`'s command switch beside `"drive"` (`EvidenceReport.cs:236-241`), an arm in `Evidence.Apply`
(`Screens/EvidenceBundle.cs:64-90`) and a `Reply("downloads", result, path)` (`EvidenceBundle.cs:505-522`). No new
`DiagVerb` field: `Mode`, `File`, `Kinds` and `Tag` exist (`EvidenceReport.cs:36-39`).

| Link | Does |
|---|---|
| `cmd=downloads&mode=snapshot&tag=<t>` | writes `logs\evidence\downloads\<stamp>-<t>.json`, replies `ok` with the path |
| `cmd=downloads&mode=fixture&file=<script>` | registers the fixture provider with its own root `<LocalFolder>\Offline\fixture` and runs the script (the `add` / `env` / `policy` / `verb` lines of 13.2, one per line) |
| `cmd=downloads&mode=fault&kinds=<list>` | replaces the fault list for the fixture's next requests |
| `cmd=downloads&mode=clear` | cancels the fixture's rows, deletes its root |

The snapshot, the same object from both doors (rows capped at 200, `rowsTotal` says how many there are):

```json
{
  "at": "2026-12-08T14:02:11Z", "schema": 1, "lock": "held",
  "env": { "online": true, "portal": false, "metered": false, "onBattery": false, "saver": false, "playback": "Idle", "minute": 842 },
  "policy": { "pausedAll": false, "allowMetered": false, "allowOnBattery": true, "window": [60, 420], "capBps": 0 },
  "totals": { "running": 3, "queued": 41, "failed": 1, "bps": 13002000, "etaS": 360, "doneBytes": 1932735283, "totalBytes": 6657199308 },
  "reasons": { "Queued": 38, "Metered": 2, "RetryAt": 1 },
  "hosts": [ { "host": "fixture.local", "limit": 3, "cap": 4, "probing": false, "bestBps": 9100000, "rttMs": 4, "rttBaseMs": 3,
               "holdMs": 0, "circuit": "closed", "requests": 31, "faults": 2, "throttles": 1 } ],
  "volumes": [ { "volume": "C:\\", "total": 511000000000, "free": 229000000000, "floor": 25550000000, "outstanding": 1181116006,
                 "cluster": 4096, "quota": 0, "stored": 0 } ],
  "rowsTotal": 45,
  "rows": [ { "id": "fixture:tone-1", "provider": "fixture", "group": "a", "class": "User", "state": "Active", "reason": "None",
              "length": 8388608, "durable": 4194304, "received": 5242880, "bps": 4100000, "attemptsServer": 0, "attemptsLocal": 0,
              "hashFailures": 0, "retryInMs": 0, "lastFault": "Reset", "lastStatus": 0, "host": "fixture.local", "liveSlot": 0 } ],
  "log": [ { "seq": 91, "at": "2026-12-08T14:02:03Z", "id": "fixture:tone-1", "event": "retry", "fault": "Reset", "status": 0,
             "bytes": 4194304, "ms": 2100, "detail": "" } ],
  "sweep": { "lastUtc": "", "orphans": 0, "bytes": 0 },
  "move": null
}
```

### 13.4 The fixture provider and its faults

`Transfers/Transfers.Fixture.cs`. A fixture file is a WAV: a 44-byte header and 16-bit PCM of a sine whose frequency
comes from the file's number. Its bytes are a pure function of (number, length, offset), so the handler serves any
range without holding the file, and the plan's SHA-256 is computed by streaming the generator once. The host is
`fixture.local`, which exists only inside the handler. The handler honours `Range` and `If-Range`, sends a strong
`ETag`, `Last-Modified` and `Accept-Ranges: bytes`. `CommitAsync` re-reads the staged file, checks it is the WAV it
generated, and moves it to `<root>\<name>`.

Faults are a comma list, each `kind[@offset][xN][:arg]`. `@` is a byte offset (`4m`, `512k`), `x` a count (default
1), `:` an argument.

| Fault | The fixture does | It exercises |
|---|---|---|
| `reset@4m` | closes the body after 4 MiB | `Reset`, resume from the durable point, `If-Range` |
| `stall@2m` | stops sending, keeps the connection | `Stall`, the idle timer, halving |
| `short@7m` | `Content-Length` full, body ends early | `EarlyEnd` |
| `long` | serves 1 KiB more than planned | `LengthMismatch` |
| `503x3`, `500x2`, `404`, `403x1`, `408` | status answers | the status rows of section 7 |
| `429:5` | `429` with `Retry-After: 5` | `Throttled`, the hold |
| `416` | answers a ranged request with `416` | `RangeNotSatisfiable` |
| `norange` | ignores `Range`, answers `200` with everything | `RangeIgnored`, the discarded prefix |
| `etag@6m` | changes the ETag and the content once 6 MiB were served | `ValidatorChanged` |
| `html` | `200 text/html` | `CaptivePortal` |
| `badhash`, `badhash x2` | the plan's digest is wrong | `HashMismatch`, quarantine |
| `badpart:2` | part 2's digest is wrong (with `parts=`) | `PartHashMismatch`, cut-back |
| `expire:5` | the URLs stop working after 5 s (`403`) until replanned | `Auth`, replan |
| `planfail x2` | `PlanTransferAsync` throws | `PlanFailed` |
| `slow:256k` | 256 KiB/s in total | meters, ETA, a failed probe |
| `percon:1m` | 1 MiB/s for each connection | a probe that pays: the window grows |
| `rtt:300` | headers 300 ms late | RTT inflation, the decrease by one |
| `connect x5` | the handler throws a connection error | `Connect`, the circuit breaker |
| `diskfull@3m` | the write seam throws `ERROR_DISK_FULL` at 3 MiB | `DiskFull`, the `Storage` gate |
| `sharing x2` | the commit answers `Busy` twice | the local ladder |
| `corrupt` | the commit answers `Corrupt` | `CommitCorrupt` |
| `crashcommit` | the commit moves the file, then the engine is dropped | recovery of a `Committing` row |

The write-seam faults enter through an internal member of the fixture's `TransferProviderFacts`; no other provider
can set it.

### 13.5 Runs

Every run starts `python -I tools/inspect.py` from `WaveeMusic\` after
`dotnet build src/apps/Wavee/Wavee.csproj` (`docs/guide/agent-inspect.md:10-18`). `M` stands for
`-c "mount w=1440 h=960 theme=winui route=downloads"`. Screenshots go under `C:/WAVEE/scratch/` and are looked at.

| # | Commands | Expected |
|---|---|---|
| 1 | `M`, `-c "state kind=downloads value=mixed"`, `-c "render path=C:/WAVEE/scratch/dl-mixed-1440.png"`, `-c "lint min=error"`; again at `w=400 h=860`, and with `theme=zune` and `theme=classic` | lint clean; every chip inside its 190 box; the columns of all rows on the same x; at 400 every target is 40 tall |
| 2 | `M`, `state kind=downloads value=empty`, `render`; then `value=error` | the vacancy; then two Critical chips with Retry and six issue lines under Recent issues |
| 3 | `M`, `state kind=downloads value=blocked-storage`, `render`; `value=blocked-metered`, `render`; `value=blocked-offline`, `render`; `value=paused`, `render` | one banner each, the right severity and action; rows hold their y between the four pictures apart from the banner's own height |
| 4 | `M`, `state kind=downloads value=active`, `downloads do=step n=1`, then `-c "trace 120 prefix=downloads:"` with a `downloads do=step n=8` before it | jumps 0, snaps 0; only the bar fills' widths and the figure texts change; no box of a row or a tile changes x, y or its outer width |
| 5 | `python -I tools/inspect.py --gate-perf -c "mount w=1440 h=960 theme=winui gpu=warp route=downloads" -c "state kind=downloads value=active" -c "perf on" -c "downloads do=step n=40" -c "perf report"` | the report's managed allocation for the steady frames is 0 (the first time a new figure text appears is allowed one string, so run the steps twice and read the second). The report's field names were not read **(inferred; the verb is documented at `agent-inspect.md:1659`)** |
| 6 | `M`, `state kind=downloads value=waiting`, then `state kind=downloads value=active trace=90 prefix=downloads:row:` (the `state` verb's own `trace=`, as the guide's Home examples use it) | a row that starts does not move; its status box swaps content in place |
| 7 | `M`, `state kind=downloads value=many`, `-c "find prefix=downloads:row: visibleOnly=true"`, `-c "scroll key=downloads:list dy=4000"`, `-c "trace 60 prefix=downloads:row:"` | mounted rows are about one viewport, not 2,000; the scroll trace has no jump |
| 8 | the `crossing` verb between 1440 and 400 wide on `value=mixed` (syntax at `agent-inspect.md:1424`) | the head moves into the scroller and the rows go two-line with no frame showing both layouts |
| 9 | `-c "downloads do=start"`, `-c "downloads do=add files=3 bytes=8m"`, `-c "downloads do=wait until=done max=20000"`, `-c "downloads do=snapshot"` | three `done` log lines; `rowsTotal` 0; `.staging` empty; `networkLeaks` 0 |
| 10 | `downloads do=start flush=1m`, `do=add files=1 bytes=32m fault=reset@12m`, `do=wait until=done`, `do=snapshot` | one `retry` line with `fault":"Reset"` and `bytes` a multiple of 1 MiB at or under 12 MiB; the `wire.local` log shows a second request with `Range` from that offset and `If-Range`; the file commits |
| 11 | as 10 with `fault=norange`, then `fault=etag@6m`, then `fault=short@7m`, then `fault=416` | all four commit; the log names `RangeIgnored`, `ValidatorChanged`, `EarlyEnd`, `RangeNotSatisfiable`; `attemptsServer` is 0 at the end of each |
| 12 | `do=add files=1 bytes=8m fault=badhash x2`, `do=wait until=failed`, `do=snapshot`; then `do=verb verb=retry id=fixture:tone-1`, `do=wait until=done` | `hashFailures` 2, state `Failed`, no staged file; after Retry (the fault list is spent) it commits |
| 13 | `do=add files=1 bytes=8m parts=4 fault=badpart:2` | one `PartHashMismatch`, `durable` back to the start of part 2 (not 0), then `done` |
| 14 | `do=add files=6 bytes=8m fault=429:5` | no request to the host for at least 5 s after the 429; the host's `limit` went from 2 to 1; all six commit |
| 15 | `do=add files=16 bytes=16m fault=percon:1m`, `do=wait until=done max=120000`, snapshots every 10 s | the host's `limit` climbs 2, 3, 4 and stays; with `fault=slow:2m` instead it goes 2, 3, back to 2 and `holdMs` is about 60,000 |
| 16 | `do=add files=6 bytes=32m fault=slow:4m`, then `do=env metered=true`, `do=snapshot`, `do=verb verb=boost id=fixture:tone-1 gates=metered`, `do=snapshot`, `do=env metered=false` | all rows `Metered` within one tick and nothing running; then exactly one running; then all resume; `attemptsServer` never moved |
| 17 | the same with `env online=false`, `env battery=true` + `policy battery=false`, `env saver=true`, `policy window=0-1` with `env minute=600`, `env playback=urgent` | the matching reason each time; for `playback=urgent` reads stop at once and rows park after 10 s |
| 18 | `do=env free=1g total=500g`, `do=add files=2 bytes=8m`, `do=snapshot`, `do=env free=200g`, `do=wait until=done` | `Storage` on both, `outstanding` 0; then both commit with no attempt counted. Again with `fault=diskfull@3m`: the row parks at a durable point and resumes |
| 19 | `do=policy cap=1024`, `do=add files=2 bytes=32m`, snapshots after 10 s | `totals.bps` within 10 % of 1,048,576 |
| 20 | `do=add files=4 bytes=64m fault=slow:8m`, wait 3 s, `do=crash`, `do=start`, `do=wait until=done` | after the restart the rows are `Queued` with their `durable` kept; they finish; the bytes received after the restart are about the remainder, not the whole |
| 21 | `do=add files=1 bytes=8m fault=crashcommit`, `do=start`, `do=snapshot` | the row is settled as done through `IsCommittedAsync`; no second download |
| 22 | `do=add files=6 bytes=64m fault=slow:8m`, wait 3 s, `do=stop` | the reply's time is at most 2,000 ms; `do=start` continues every row from a recorded point |
| 23 | `do=suspend` in the middle of run 22's load, `do=resume` | all workers stop inside 1.5 s; after resume the windows are back at 2 and the rows continue; no attempt counted |
| 24 | a second server on the same `--profile` while the first has run `do=start` | its snapshot says `"lock":"refused"`, its rows show `ReadOnly`, its verbs reply `refused` |
| 25 | `do=add files=20 bytes=8m`, `do=wait until=done` with a provider option that keeps `Done` rows, `do=move to=<dir> mode=move`, `do=crash` during the copy, `do=start` | the move finishes from its cursor; the old folder is gone, the marker is in the new one; byte sums match |
| 26 | put a `.part` with an old timestamp and a fresh one into `.staging`, `do=sweep` | the old one is deleted, the fresh one kept, the log says 1 orphan |
| 27 | `-c "mount w=1100 h=900 theme=classic route=settings"`, `-c "state kind=ai ai=downloading"` (`AiCases`, `Screens/Diagnostics.Inspect.AiLyrics.cs:22-23`), `render` | the AI-lyrics card is pixel-equal to the picture before the migration |
| 28 | real window, secondary monitor (`--window-monitor secondary --window-rect 0,0,1440,960`), driven through `wavee://diag?cmd=drive`: Settings, Lyrics, download a language; pause; resume; quit mid-download; start again | the card shows Paused with Resume after the restart and continues from where it was; `cmd=downloads&mode=snapshot` shows the pack rows, their host and no fault |

Runs 9 to 26 use only the fixture transport. Run 28 is the only one that touches the network, and it uses the pack
hosts the app already downloads from.

---

## 14. Work packages

The repository's rule: parallel agents on disjoint files, only the orchestrator builds
(`WaveeMusic/CLAUDE.md`, "Plans with real code"). The build is `dotnet build src/apps/Wavee/Wavee.csproj`, Debug,
warnings are errors. Branch from and target `release/0.4.4`.

### 14.1 Packages

"New" files are under `src/apps/Wavee/`. A file appears in exactly one package.

| WP | Owner lane | Files | Needs | Done when |
|---|---|---|---|---|
| 1 Contracts, rules, surface | engine-core | new `Transfers/Transfers.cs`, `Transfers/Transfers.Rules.cs`, `Transfers/Transfers.Board.cs` (`TransferBoard`, `LiveSlot`, `TransferRowFacts`, `TransferText`), `Transfers/Transfers.Host.cs` with every public verb of section 3.5 writing a command into the inbox | nothing | builds. Every later package compiles against it without editing it. |
| 2 Database | engine-db | new `Transfers/Transfers.Db.cs` | 1 | builds; run 9's snapshot shows `schema: 1`; the file opens with the four pragmas of section 10 (read back in the snapshot) |
| 3 Disk | engine-disk | new `Transfers/Transfers.Disk.cs` | 1 | builds; runs 18, 24, 25, 26 |
| 4 Network | engine-net | new `Transfers/Transfers.Net.cs` | 1 | builds; runs 14, 15, 19 |
| 5 Worker | engine-worker | new `Transfers/Transfers.Worker.cs` | 3, 4 | builds; runs 10, 11, 12, 13 |
| 6 Scheduler and wiring | engine-core | new `Transfers/Transfers.Engine.cs`; fills in `Transfers.Host.cs` (its only second owner, after WP-1 is merged); edits `App.cs` (`Transfers.Use` in `BootCore`, `Transfers.Shutdown` in the exit tail, the playback delegate, `Downloads.InstallPages()`), `Shell/Shell.Host.cs` (one line in `AssignPosters`, `:475-484`), `Platform/Crash.Context.cs` (`Transfers = 35`) | 2, 5 | builds; runs 9, 16, 17, 20, 21, 22, 23 |
| 7 Fixture, inspector, diag | diagnostics | new `Transfers/Transfers.Fixture.cs`, `Screens/Diagnostics.Inspect.Downloads.cs`; edits `Screens/Diagnostics.Inspect.Protocol.cs`, `Screens/Diagnostics.Inspect.cs`, `Screens/EvidenceReport.cs`, `Screens/EvidenceBundle.cs`, `docs/guide/agent-inspect.md` (the `state` kinds and a `downloads` verb section) | 1 for the staged door, 6 for the real engine | builds; `state kind=downloads value=mixed` replies; every `do=` of 13.2 replies; the diag link writes a snapshot |
| 8 Page | ui-page | new `Theming/Contracts/ViewKeys.Downloads.cs`, `Theming/Contracts/DownloadsProps.cs`, `Screens/DownloadsPage.Host.cs`, `Themes/Common/CommonDownloads.cs`, `Themes/Common/Rules/CommonDownloadsRules.cs`; edits `Themes/Common/Rules/Tiers.cs`, `Themes/Common/CommonBlocks.cs`, `Shell/Shell.cs` (enum member and route row), `assets/loc/en-US.json` (**all** strings of section 12.5, the settings ones included) | 1, and 7's staged door for its pictures | builds; runs 1 to 8, screenshots looked at in three themes and two sizes |
| 9 Settings | ui-settings | edits `Platform/Platform.cs` (the nine keys), `Screens/SettingsSpec.Storage.cs` (the group and the verbs), `Screens/Settings.Host.cs` (the download-location dialogs, beside the cache's at `403-446`) | 1, and 8's strings | builds; `setting category=storage` lists the nine dials; each `setting ... value=` writes its key and the snapshot's `policy` follows; the Storage page rendered at two sizes, lint clean |
| 10 AI lyrics on the engine | ai-lyrics | edits `AiLyrics/AiLyrics.Pack.cs`, `AiLyrics/AiLyrics.Host.cs`, `AiLyrics/AiLyrics.Rules.cs`, `AiLyrics/AiLyrics.cs`, `Themes/Classic/Structure/Views/Screens/ClassicSettings.AiLyrics.cs` (one function, named in 14.3), `docs/guide/ai-lyrics-pack.md` if it describes the downloader | 6, 7 | builds; runs 27 and 28; `git grep -n "FetchAsync\|SpeedMeter\|PartialDir\|ReadIdle" -- src/apps/Wavee/AiLyrics` finds nothing |
| 11 Ranged segments (optional, D5) | engine-worker | edits `Transfers/Transfers.Worker.cs`, `Transfers/Transfers.Disk.cs`, `Transfers/Transfers.Fixture.cs` | 10 shipped, and evidence | a fixture run with `percon:1m` on one 256 MiB file reaches about 4 MiB/s and commits with the right digest |
| 12 One home for the reserve rule (optional, D15) | owner decides | edits `Wavee.Sdk/Streams/ChunkDiskCache.cs`, `Spotify/Spotify.Audio.Stream.cs` | owner's yes | the three call sites read one function; the cache's status page shows the same reserve as before |
| Change file | orchestrator | new `changes/unreleased/<issue>-transfer-engine.md` (`kind: changed`, `contract: additive`, note: "`Pages.Downloads` and its props") | 8, 10 | the release runner's gate accepts it (`changes/README.md`) |

No package adds a test project, a test file or a harness. The fixture provider is product code behind developer
mode; it asserts nothing, it serves bytes.

### 14.2 Order

```
 wave A   WP-1                                  orchestrator builds
 wave B   WP-2 · WP-3 · WP-4 · WP-7(staged door only) · WP-8 · WP-9      in parallel, disjoint files; build; runs 1-8
 wave C   WP-5                                  build
 wave D   WP-6                                  build; runs 9, 16-23
 wave E   WP-7(real engine verbs)               build; runs 10-15, 18, 24-26
 wave F   WP-10                                 build; runs 27, 28; the grep
 then     the change file; WP-11 and WP-12 only on the owner's word
```

WP-7 is one owner in two visits so that the page (WP-8) can be drawn before the engine runs. WP-8 owns the whole
loc file change so WP-9 never touches it; WP-9 codes against the `Strings.*` names listed in section 12.5.

### 14.3 The AI-lyrics migration, concretely

What a pack file is today and what it becomes:

| Today (`AiLyrics/AiLyrics.Pack.cs`) | On the engine |
|---|---|
| `PackFile(Name, Bytes, Sha256, Parts, Url?, ...)`, `IsWheel => Url is not null` (`46-50`) | one `TransferRequest`, id `ai-lyrics:<sha256>`, payload = `Name` |
| a model's `Parts`, each `PackPart(Path, Bytes, Sha256)` (`42`), fetched in order from `modelBase + Path` (`392-398`) | `SourceUrl` per part with `Part = Sha256`, contiguous offsets |
| a wheel's single `Url` | one `SourceUrl`, no part digest |
| whole-file SHA-256 after the last byte (`372-377`) | `TransferPlan.Integrity` |
| `.partial\<sha256>.part`, re-hash on resume, cut back to the last good part (`299-317`, `386-390`) | the engine's staged file and step 5 of section 6.2 |
| `InstallOne`: move a model into `ModelsDir`, or unpack a wheel into `RuntimeDir` (`400-432`) | the body of `CommitAsync`, unchanged apart from taking the staged path |
| `installed.json` update after each file (`283-285`) | in `CommitAsync`, after `InstallOne` |
| `GetIsNetworkAvailable` and the free-space check before the loop (`260-265`) | the `Offline` and `Storage` gates; `CommitExtraBytes` carries `DiskNeed`'s multipliers (`241-246`) |
| `NeedsMeteredConfirm` and the confirm dialog (`AiLyrics.Rules.cs:97`, `166`) | unchanged; a confirmed download is enqueued with `GateOverride.Metered` |
| battery saver pause (`AiLyrics.Host.cs:619`) | the download half is the `BatterySaver` gate; the model-run half stays in AI lyrics |
| `Rules.SpeedMeter` (`AiLyrics.Rules.cs:288-308`) | `TransferRules.Meter` |

```csharp
// AiLyrics/AiLyrics.Pack.cs
internal sealed class PackProvider : ITransferProvider
{
    public const string ProviderId = "ai-lyrics", RootId = "ai-lyrics";
    public string Id => ProviderId;

    public TransferProviderFacts Facts { get; } = new()
    {
        WireClient = "ai-lyrics",                 // the client name the pack's HttpClient logs under today (AiLyrics.Pack.cs:180-193)
        CountsAgainstQuota = false,               // a pack is not offline music
        ResumesAfterRestart = false,              // a restart shows the card's Paused state, as an interrupted download does today
    };

    public static TransferRequest RequestOf(PackFile f, string group, string groupLabel, GateOverride gates) => new()
    {
        Id = new TransferId("ai-lyrics:" + f.Sha256), ProviderId = ProviderId, RootId = RootId,
        GroupId = group, GroupLabel = groupLabel, Label = f.IsWheel ? f.Label : f.Name,   // the label rule of today's loop (:272)
        LengthHint = f.Bytes, Override = gates, Payload = f.Name,
    };

    public ValueTask<TransferPlan> PlanTransferAsync(TransferRequest request, CancellationToken ct)
    {
        PackManifest m = PackManifest.Embedded;
        PackFile f = m.Find(request.Payload)
            ?? throw new TransferFaultException(TransferFault.Gone, "not in the manifest: " + request.Payload);
        var sources = new List<SourceUrl>(f.IsWheel ? 1 : f.Parts.Count);
        if (f.IsWheel) sources.Add(new SourceUrl { Url = new Uri(f.Url!), Offset = 0, Length = f.Bytes });
        else
        {
            long at = 0;
            foreach (PackPart p in f.Parts)
            {
                sources.Add(new SourceUrl { Url = new Uri(m.Base + p.Path), Offset = at, Length = p.Bytes, Part = Integrity.Sha256(p.Sha256) });
                at += p.Bytes;
            }
        }
        return new(new TransferPlan
        {
            Length = f.Bytes, Integrity = Integrity.Sha256(f.Sha256), Sources = sources, Stamp = f.Sha256,
            CommitExtraBytes = f.IsWheel ? f.Bytes * 2 : f.Bytes,     // DiskNeed counts 3x and 2x in total (:241-246); the file itself is one of them
        });
    }

    public ValueTask<CommitResult> CommitAsync(TransferRequest request, StagedFile staged, CancellationToken ct)
    {
        PackFile f = PackManifest.Embedded.Find(request.Payload)!;
        try
        {
            Pack.InstallOne(f, staged.Path);                          // today's body (:400-432) with the partial path as a parameter
            var installed = Pack.Installed();
            installed[f.Name] = f.Sha256;
            Pack.SaveInstalled(installed);
            return new(new CommitResult(CommitOutcome.Committed));
        }
        catch (InvalidDataException ex) { return new(new CommitResult(CommitOutcome.Corrupt, Detail: ex.Message)); }       // a wheel that does not open
        catch (IOException ex) when ((uint)ex.HResult is 0x80070020 or 0x80070021)
        { return new(new CommitResult(CommitOutcome.Busy, Detail: ex.Message)); }
    }

    public ValueTask<bool> IsCommittedAsync(TransferRequest request, CancellationToken ct)
        => new(Pack.Installed().TryGetValue(request.Payload, out string? sha)
               && request.Id.Value.EndsWith(sha, StringComparison.Ordinal));
}
```

`PackManifest.Find(name)` is a small new lookup; the manifest already answers `FilesFor` and `LanguageOfFile`
(`AiLyrics.Pack.cs:52-126`). That `Installed()` is a name-to-digest dictionary is its declared type (`AiLyrics.Pack.cs:198`).

The host (`AiLyrics/AiLyrics.Host.cs`). `StartDownload(languages, addLanguage)` keeps its guard and its phase write
(`295-305`); the `Task.Run` block that called `Pack.InstallAsync` (`306-369`) becomes:

```csharp
Task.Run(() =>
{
    var files = Pack.Missing(/* as today, :316 */);
    long already = /* as today: the bytes of the set an earlier run installed */;
    var requests = new TransferRequest[files.Count];
    for (int i = 0; i < files.Count; i++) requests[i] = PackProvider.RequestOf(files[i], group, groupLabel, gates);
    s_post(() =>
    {
        if (ticket != s_downloadTicket) return;                       // a newer start or a cancel won
        s_already = already; s_left = requests.Length;
        s_watch?.Dispose();
        s_watch = Transfers.Watch(group, s_observer);
        Transfers.Enqueue(requests);
    });
});

sealed class PackObserver : ITransferObserver
{
    public void OnProgress(in TransferGroupProgress p)                // UI thread, at most 4 times a second
    {
        if (Current.Peek().Phase != SetupPhase.Downloading) return;
        DownloadPhase phase = p.Phase switch
        {
            TransferPhase.Committing => DownloadPhase.Installing,
            TransferPhase.Verifying => DownloadPhase.Verifying,
            TransferPhase.Waiting => DownloadPhase.Checking,
            _ => DownloadPhase.Downloading,
        };
        Current.Value = Current.Peek() with
        {
            Download = new DownloadProgress(phase, s_already + p.DoneBytes, s_already + p.TotalBytes, p.BytesPerSecond,
                p.ActiveLabel, Rules.WaitingText(p.Blocked)),
        };
    }

    public void OnEnded(TransferRequest request, in TransferEnd end)
    {
        if (end.Kind == TransferEndKind.Committed)
        {
            if (--s_left == 0) Finish();                              // today's completion post (:321-335): SetLanguages, LoadModels(reload: true)
            return;
        }
        if (end.Kind == TransferEndKind.Cancelled) return;            // CancelDownload already wrote the phase (:337-348)
        Transfers.CancelGroup(request.GroupId);                       // one file failed for good: the set stops, as the loop's throw did
        FailDownload(Rules.SetupErrorOf(end.Fault), request.Payload); // today's failure post (:349-367), keyed by the file's name
    }
}
```

The three one-line verbs (`AiLyrics.Host.cs:371-373`) become `Transfers.PauseGroup(group, true)`,
`Transfers.PauseGroup(group, false)` and `Transfers.CancelGroup(group)`. `s_downloadCts` and `s_pauseRequested`
(`189-191`) go; a ticket counter replaces the token comparison at `:317`.

`Rules.SetupErrorOf` (in `AiLyrics.Rules.cs`, beside `ErrorKey` at `314-325`), so the card's existing error texts
keep working:

| `TransferFault` | `SetupError` (`AiLyrics.Rules.cs:24`) |
|---|---|
| `Gone` | `NotFound` |
| `HashMismatch`, `PartHashMismatch`, `CommitCorrupt` | `HashMismatch` |
| `DiskFull` | `DiskFull` |
| `Dns`, `Connect`, `Tls`, `Reset`, `EarlyEnd`, `Stall`, `Throttled`, `ServerBusy`, `ServerError`, `ClientError`, `LengthMismatch` | `Network` |
| `Cancelled` | `Cancelled` |
| everything else | `Unknown` |

Two behaviours change, both on purpose:

1. **Offline and a full disk no longer fail the download at once.** Today they throw before the first byte
   (`AiLyrics.Pack.cs:260-265`). Now the rows wait behind a gate and continue by themselves. The card must say so,
   which is why `DownloadProgress` gains a sixth member:
   `record DownloadProgress(DownloadPhase Phase, long Done, long Total, double BytesPerSecond, string Label, string Waiting = "")`
   (`AiLyrics.Pack.cs:40`). The default keeps the inspector's fabricated progress compiling unchanged
   (`Screens/Diagnostics.Inspect.AiLyrics.cs:111-115`). The one theme function that changes is `AiDownloadLine`
   (`Themes/Classic/Structure/Views/Screens/ClassicSettings.AiLyrics.cs:471`, bound at `:73` and `:104`): it returns `Waiting` when that is not
   empty and its present line otherwise. The words come from `Rules.WaitingText(BlockReason)`, which reuses the
   chip strings of section 12.5.
2. **Model parts are still fetched one after another**, but two pack files now download at once (the host's window
   starts at 2), so a language pack arrives sooner on a link that allows it.

Deleted outright from AI lyrics once this lands (no fallback path):

| Deleted | Was at |
|---|---|
| `Pack.Buffer`, `Pack.ReadIdle`, `Pack.Http` | `AiLyrics.Pack.cs:173`, `177`, `180-193` |
| `PartHashes` | `AiLyrics.Pack.cs:131-169` |
| `Pack.InstallAsync`, `FetchAsync`, `Stalled`, `CutBack`, `SegmentsOf` | `AiLyrics.Pack.cs:253-295`, `297-378`, `380-381`, `386-390`, `392-398` |
| `Rules.SpeedMeter` | `AiLyrics.Rules.cs:288-308` |
| `PartialDir` and the `.partial` folder | `AiLyrics/AiLyrics.cs:23`; a leftover `.partial` folder is deleted once at `AiLyrics.Install`, not migrated |
| `s_downloadCts`, `s_pauseRequested` | `AiLyrics.Host.cs:189-191` |

`SetupException` stays: runtime load, NPU and compile errors still use it (`SetupError`, `AiLyrics.Rules.cs:24`).

Known cost carried over, not introduced: `Current.Value = Current.Peek() with { Download = ... }` allocates a record
on every progress tick, as today's post does up to ten times a second (`AiLyrics.Host.cs:316-318`,
`AiLyrics.Rules.cs:288-308`); now it is four. Binding the card to the group's figures instead is a follow-up, and it
touches more of the Classic card than this plan should.

---

## 15. Risks and open questions

### Risks

| Risk | Why it matters | What contains it |
|---|---|---|
| The zero-allocation claim rests on the poster's wrapper being pooled for a cached delegate. | It was read from a comment (`Shell/Shell.Host.cs`, the planner's wake), not measured. | Run 5 is in the first UI wave. If it allocates, the fix is a dedicated per-frame pull: the page's `UseInterval(250 ms)` copies the front buffer itself and the engine posts nothing. |
| A `Prop.Of` thunk in a recycled row must re-subscribe when the row's live slot changes. | If it does not, a bar keeps following the previous transfer. | Run 6 and run 9 with the page mounted. Fallback: key the row's figure cell by live slot so it remounts on a slot change (an event, not a tick). |
| The fixture transport is in-process. | It proves the engine's logic, not TCP, TLS or HTTP/2 behaviour. AIMD constants are untested against a real CDN. | Run 28 and `host_stats` from real pack downloads; the constants are in one file. |
| `FlushToDisk` every 8 MiB. | On a slow disk it costs throughput. | Both numbers are constants; the inspector can shorten or lengthen them per run (`do=start flush=`). |
| One writer for `offline.db` shared with the offline manager. | A long transaction of theirs delays a resume-point batch. | It delays only; the file is flushed before the number is recorded, so a late number is safe. |
| Reading playback facts from the scheduler thread. | `Stats.Read()` and `Fetcher.Outstanding` were assumed safe from any thread. | Check before wiring; otherwise copy them into volatile fields from a UI-thread effect, as `Buffering` is. |
| File systems other than NTFS for a moved root. | FAT32 refuses files over 4 GiB (`ERROR_FILE_TOO_LARGE`), exFAT has large clusters, a network share has no drive facts. | `Prepare` of the move refuses a target whose facts cannot be read; the fault lands in `IoOther` and should get its own row if a provider ever has files that large. |
| Engine API signatures came from the checkout's index. | The release branch may build against a newer engine. | `fg.py api --root <lane>` before coding each UI file. |
| A restart of pack rows as paused (`ResumesAfterRestart = false`). | Today's behaviour after an interrupted pack download was inferred from the host's code, not observed. | Run 28 says what today's build does; match it. |

### Open questions for the owner

1. **Page visibility (D12).** Ship `downloads` developer-only until the first offline provider, or user-facing now
   with only pack rows?
2. **Default download root.** `<LocalFolder>\Offline\media` is inside the package's `LocalCache` in a packaged
   build and goes with an uninstall. Is that right for downloaded music, or should the default be a folder under
   the user's Music library?
3. **Ranged segments (D5).** Agree to leave them unbuilt until `host_stats` asks for them?
4. **Battery saver as a hard gate** with no setting, only the per-item "Download now". Local scanning has a setting
   for the same condition (`Platform/Platform.cs:199`).
5. **Captive portals.** The design detects one only from a response that should have been the file. A probe to a
   URL of our own would catch it earlier and is one more thing that phones home. Keep it response-only?
6. **Volume identity.** `Path.GetPathRoot` is wrong for a root on a mounted folder. Accept, or add
   `GetVolumePathNameW` to the P/Invokes in `Transfers.Disk.cs`?
7. **Reserve rule (D15).** Unify the three copies now (touches the playback cache) or leave the two old ones?
8. **Quota during a quality switch.** Strict (the switch can be refused with `Storage`) or allowed to overshoot
   until the old file is removed?
9. **`Done` rows and `Forget`.** Is it acceptable that the offline manager must call `Transfers.Forget` when it
   removes an asset, or should removal go through the engine?
10. **The AI card's waiting line** changes one function in a Classic view. Is that inside what this work may touch?
11. **Sidebar.** Where does Downloads sit once it is user-facing? Not designed here (the sidebar has its own skill
    and rules).
12. **`Fetch.Backoff`** has no jitter. Out of scope here; worth its own issue?
13. **Issue number.** Commits and the change file need one (`Fixes #n`); none was given.
