# Microsoft Store onboarding (cproducts.dev)

Decision (2026-08-30): Wavee goes on the Microsoft Store as a **Company** listing under cproducts. The risk
assessment lives in `docs/plans/wavee/marketing-plan.md` §6; this is the how-to, taken from the current
(Sep 2025 policies / Jul 2026 docs) Partner Center flow.

## 1. The account — free, Company type, verified through cproducts.dev

Start ONLY at <https://storedeveloper.microsoft.com> ("Get started" → **Company account**). Any other entry point
(Partner Center directly, Visual Studio) shows the legacy paid flow. A Company account is required, not optional:
policy 10.14 — "cproducts" reads as a business, and the KvK/BTW numbers are on the site. Individual → Company
cannot be converted later.

Have ready before you start:

| Item | Use |
|---|---|
| Work mailbox on the domain, e.g. `christos@cproducts.dev` (or `hello@cproducts.dev`) | sign-in / "email for verification" — personal mailboxes are refused; the domain must match the business |
| KvK uittreksel (KvK 98954148) — or a DUNS number | business verification; DUNS is automatic, the KvK extract goes to manual review (2–5 business days) |
| Legal name + address exactly as on the KvK record (Western characters) | must match the registry |
| Passport or ID of the primary contact (you) | mandatory due diligence — blocking step |
| Support contact shown on the listing: `hello@cproducts.dev`, `https://cproducts.dev/contact` | policy 10.14 |
| Privacy policy URL `https://cproducts.dev/privacy` | policy 10.5.1 — required for every Desktop Bridge app |

Sign in with either a personal MSA or an Entra ID work account on the cproducts.dev tenant (tenant-wide
onboarding; only the onboarding user gets Owner). The verification summary shows due diligence → business →
employment; each allows three appeals, and editing name/address/domain restarts it. After "Publish to Store" the
Apps & Games workspace appears (allow ~30 min).

## 2. Reserve the name and read the identity

Partner Center → Apps & games → New product → MSIX → reserve **"Wavee"** (name reservations are unique
Store-wide; have "Wavee Music" ready as a fallback). Then Product management → **View app identity details**:

- `Package/Identity/Name` — `cproducts.Wavee` (reserved 2026-08-30; equals the sideload name).
- `Package/Identity/Publisher` — `CN=88D90E00-BEC4-41D6-8623-9F49F1AE2E9E`. **Not** our signing subject.
- Package Family Name `cproducts.Wavee_thwr6bfjtcshw`, Store ID **`9NJPVWTQPT9H`** (baked into the build as `WaveeStoreId`).
- Package SID `S-1-15-2-368211831-3534161536-959983934-995995205-4036165895-2946672076-447861987`, MSA app Id
  `e24d2383-af70-4d4f-ab6b-9c8b8f0bc39e` (from Product identity; needed only for WNS or MSA sign-in, unused today).
- Submission 1 (packages 1.2.102.0 x64+arm64, listing, trailer) entered certification **2026-08-30** and went **live 2026-09-01**: <https://apps.microsoft.com/detail/9NJPVWTQPT9H>.
- `Package/Properties/PublisherDisplayName` — `cproducts`.

The Store re-signs every MSIX with Microsoft's certificate, so the Store package carries the Store publisher. Two
consequences:

1. **The Store build is a different package family from the sideload build.** Same Name + different Publisher =
   Windows treats them as two apps; they install side by side and the Store cannot update a sideloaded install.
   Existing testers keep the `.appinstaller` feed; Store users are a new population. The app should import the
   sideload build's LocalCache (settings, library.db, sidebar layout) on first run of the Store build when present.
2. **Version rule.** Store packages must be `M.m.p.0` with the fourth field 0 (the Store owns it) and the first
   field ≥ 1. Ours is `0.2.1.<WaveeBuild>`. The Store submission needs its own quad — decide once: either move
   Wavee to `1.x` for the Store, or map `0.m.p.b` → `1.m.(p*100+b).0`. The feed quad and `AppUpdateVersion` are
   untouched by this; it is a pack-time parameter. Implemented: `StoreVersion.Quad` = `(M+1).m.(p*100+build).0`,
   and `pack-wavee-msix.ps1 -Channel store` computes it when `-Quad` is omitted.

## 3. The package

`pack-wavee-msix.ps1` already takes `-IdentityName`, `-Publisher`, `-NoSign`. A Store pack per architecture:

```powershell
# -Channel store implies -NoSign, the Store publisher and the Store quad (1.2.102.0 for 0.2.1 build 2)
powershell -File ops\build\pack-wavee-msix.ps1 -Arch x64   -Semver 0.2.1 -Channel store -Codename Breaker -Commit <sha7>
powershell -File ops\build\pack-wavee-msix.ps1 -Arch arm64 -Semver 0.2.1 -Channel store -Codename Breaker -Commit <sha7>
```

Wavee's automated release contract is one `.msixbundle` made with `makeappx bundle`, containing both `.msix`
files at the same version. Do not ZIP two standalone MSIX files into an upload. Unsigned is fine — the Store signs. Run the Windows App
Certification Kit on each package before uploading; it catches manifest/asset problems that otherwise cost a
certification round.

Manifest changes for the `store` channel (`ops/build/Wavee.AppxManifest.xml` + the pack script):

- **Drop `<rescap:Capability Name="packageManagement" />`.** It exists for the in-app "Update now"
  (`PackageManager.AddPackageByAppInstallerFileAsync`). It is a *restricted* capability: Store submissions must
  justify it on the Submission options page and testers approve or fail the submission. In the Store the update is
  the Store's job, so the capability has no justification. `runFullTrust` stays — it is the normal packaged-Win32
  capability and is approved for ordinary accounts (state in the notes that Wavee is a packaged desktop app).
- Keep `uap:Protocol wavee`, the toast COM activator and the startup task; they are fine.
- `Channel = store` must reach the app (it already ships as `AssemblyMetadata Channel`).

App behaviour when `Channel == "store"` (or `Package.Current.SignatureKind == Store`):

- No `.appinstaller` feed polling, no in-app apply; Settings › About shows "Updates come from the Microsoft Store"
  with a link `ms-windows-store://pdp/?productid=<StoreId>`; the update toasts and `AppUpdateToasts` states for
  the feed path are never armed.
- What's new still opens on the first launch of a new version (it reads the bundled `whatsnew.json`).
- Crash reports/symbols: the symbols zips still go to the GitHub release of the same commit; the Store's own crash
  analytics only work with an `.appxsym`, which our pack does not produce. Wavee's own opt-in crash reporting covers
  the Store build instead: `wavee-store-submit.ps1` stamps both Store packages with the crash ingest URL
  (`https://crash.cproducts.dev`) and key exactly like the feed release (the key read from 1Password unless
  `-CrashIngestKey` is passed; the `crash ingest` gate is hard for `store`), proves the stamp in the packed
  `Wavee.exe` (stamp evidence), and uploads `symbols/<storeQuad>/win-<arch>.symmap` so Store crash reports resolve
  to method names (`docs/guide/releasing-wavee.md` §5b). A hand-made Store pack (the §3 commands) is unstamped
  unless it passes `-CrashIngestUrl`/`-CrashIngestKey` itself, and its crashes can't be reported.
- The anonymous daily usage count (`docs/guide/usage-count.md`): `wavee-store-submit.ps1` stamps both Store packages
  with `-UsagePingUrl https://ping.cproducts.dev`, and the app reports `ch: store` from its `store` channel stamp. A
  hand-made Store pack without `-UsagePingUrl` never sends it, so its users are not counted.
- **Privacy wording for Partner Center** (Properties › privacy policy, the listing's Privacy paragraph and any
  "does your app collect data" answer): Wavee collects **no personal data**. It sends one anonymous count a day
  (the Wavee version, the install channel, x64/arm64 and three first-this-week / month / ever flags; no
  identifier, no account data, no IP stored), which the user accepts in the app before using it. The page at
  `https://cproducts.dev/privacy` must say the same as `PRIVACY.md` (its "Anonymous usage count" and "What
  changed" sections) before a build that sends the count is submitted.


## 4. The submission

**Pricing & availability**: free; leave all markets (Windows 11 only is expressed by the manifest `MinVersion` —
`10.0.19041.0` today; raise to `10.0.22000.0` if Windows 10 installs are unwanted).

**Properties**: category *Music*; privacy policy `https://cproducts.dev/privacy`; website `https://cproducts.dev`;
support `https://cproducts.dev/contact`. Declare "This app accesses the internet". Age rating: IARC questionnaire
(a music client showing other users' playlists → expect PEGI 3 / ESRB E with "users interact").

**Store listing** (per language; start with en-US):

- Name: `Wavee`. Short description and description that say, in the first lines, *third-party client for your
  own Spotify Premium account — not made by, endorsed by, or affiliated with Spotify AB*. Use "for Spotify" only
  nominatively; never the Spotify logo, green, or wordmark in icon, screenshots or tiles (policy 11.2 — this is
  exactly the trademark complaint that removed Spotimo).
- Screenshots: PNG, ≥1366×768 (1920×1080 or 2560×1440 native captures from
  `ops/release/tools/Capture-WaveeWindow.ps1`), 4–8 of them: home, artist page with lyrics, playlist with facts,
  library, queue + video, settings. Keep key content in the top two-thirds; no marketing text on them.
- Store logos: **1:1 app tile 300×300** (strongly recommended — otherwise the Store takes the package logo),
  optional 16:9 super-hero 1920×1080 with no text and no UI (needed for a trailer to sit at the top).
- Trailer (optional, later): MP4 H.264 1920×1080 ≤60 s + 1920×1080 PNG thumbnail.

**Submission options → Notes for certification** (policy 10.3.1 — testers need to sign in):

- A Spotify Premium test account (email + password) that is *not* your personal one, with the note that Premium
  is required and that a free account shows the sign-in error by design.
- "Packaged desktop application (runFullTrust). Third-party Spotify client; streams the signed-in user's own
  Premium content; no purchases; privacy policy at cproducts.dev/privacy."
- Restricted capabilities: none besides runFullTrust once `packageManagement` is dropped.
- On-device AI lyrics (optional, off by default): after the user turns it on and confirms, the app downloads
  about 700 MB of model files (models.cproducts.dev) and the ONNX Runtime + Qualcomm QNN runtime (PyPI) and runs
  them in-process on the NPU. No new capability (no `systemAIModels`, no Windows AI APIs); nothing is uploaded.

Certification usually takes 1–3 business days; failures come back as a report citing the policy number. Appeals
and questions: reportapp@microsoft.com.

## 5. After publish

- The Store product page gets a **Store ID** (`9N…`); put the official "Get it from Microsoft" badge
  (<https://apps.microsoft.com/store/app-badge/>) beside the installer buttons in the README and on the site.
- Every later release: run `powershell -File ops\release\wavee-store-submit.ps1` from the still-checked-out tag,
  right after the feed release verifies (§6; runbook walkthrough in `docs/guide/releasing-wavee.md` §5c). It packs
  the two `store`-channel packages from the tag commit and submits them with the en-US What's-new; the Store
  distributes to its own users, the feed to sideloaded ones. Manual fallback (msstore-cli broken, or the one
  Submission-1-style hand run): the §3 pack commands plus a hand upload in Partner Center still work.
- Watch the Partner Center *Health* and *Reviews* pages; a rights-holder complaint arrives as a removal notice
  by email with an appeal window — respond within it.

## 6. Automated submissions (msstore-cli)

Update submissions are scripted: `ops\release\wavee-store-submit.ps1` (walkthrough in
`docs/guide/releasing-wavee.md` §5c) packs both `store`-channel packages from the release tag into one SDK-built
`.msixbundle`, wraps that single bundle in a `.msixupload`, and drives the submission through the Store submission API via Microsoft's **msstore-cli** — a
preview tool (its app-update commands work for free products only; Wavee is free today). Before the bundle is built,
both packages are crash-stamped and checked (stamp evidence), and a `symbols` phase — after pack, before
`msixupload` — uploads each architecture's `symbols/<storeQuad>/win-<arch>.symmap` to the crash service's R2 bucket
with the crash Worker's `wrangler` (skipped under `-DryRun`; §3 above, `releasing-wavee.md` §5b).

Two preconditions and one hard rule:

- **Automation only works after Submission 1 is fully Published.** One completed manual submission is a
  requirement of the submission API itself; until then every `msstore` call against the product fails, and the
  script's preflight says so.
- **A one-time Microsoft Entra application** must be associated with the Partner Center account (below).
- **A submission created via the API/CLI must NEVER be edited in Partner Center afterwards.** Mixing the two can
  wedge the submission unrecoverably; if an API-created submission needs a change, delete it
  (`msstore submission delete`) and recreate it. The reverse also bites: `msstore publish` deletes any pending
  draft by design, so a hand-made Partner Center draft must be finished or deleted *there* before the script runs.

### One-time setup on the release box

1. Install the CLI: `winget install "Microsoft Store Developer CLI"` (it needs the .NET 9 Desktop Runtime).
2. Create the Entra app: Partner Center → **Account settings → User management → Microsoft Entra applications** →
   create (or add) an application with the **Manager** role, and give it a client secret. Record:

| Item | Value |
|---|---|
| Tenant ID | `2bc83c61-9370-4d4d-8474-c1da08643e30` (the ckarapasias1outlook.onmicrosoft.com tenant — no cproducts.dev tenant exists) |
| Seller ID | `95884590` |
| Client ID | `f1fbbf8d-37cc-44aa-8158-56f370264ee8` ("Wavee Store Submission" app, created 2026-09-01) |

The client secret is deliberately **not** recorded in this repo — it lives only in msstore-cli's per-user
credential cache on the release box. It expires per Entra policy; when it does, create a new secret in Entra and
run `msstore reconfigure` again.

3. Configure the CLI once:

```powershell
msstore reconfigure --tenantId <tenant> --sellerId <seller> --clientId <client> --clientSecret <secret>
```

Sanity check: `msstore apps get 9NJPVWTQPT9H` must return the product with Package Family Name
`cproducts.Wavee_thwr6bfjtcshw` — the script's preflight runs exactly this, and an authentication failure here
usually means the client secret expired.

4. Crash stamping and symbol maps need the same two things as the feed release (`releasing-wavee.md` §2): the crash
   Worker's `wrangler`, installed with `npm --prefix ops/crash/worker ci` and logged in with `npx wrangler login`
   inside `ops/crash/worker` (preflight runs `wrangler whoami`), and an unlocked 1Password CLI for the ingest key
   (`op read "op://Personal/Wavee crash ingest key/credential" --account my.1password.eu`), unless `-CrashIngestKey`
   is passed. The key is never logged or written to `store-state.json`.

## References

- Open a developer account (free flow, Company verification): learn.microsoft.com/windows/apps/publish/partner-center/open-a-developer-account
- Store Policies v7.19 (10.3.1 test account, 10.5.1 privacy, 10.14 account type, 11.2 IP): learn.microsoft.com/windows/apps/publish/store-policies
- App package requirements (Store signing, version rules, bundles): learn.microsoft.com/windows/apps/publish/publish-your-app/msix/app-package-requirements
- Screenshots and images: learn.microsoft.com/windows/apps/publish/publish-your-app/msix/screenshots-and-images
- Restricted capabilities (packageManagement, runFullTrust): learn.microsoft.com/windows/uwp/packaging/app-capability-declarations
