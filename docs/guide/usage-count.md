# The anonymous usage count

Wavee sends one anonymous count a day so the owner can see how many people really use it across every install
channel (Microsoft Store, GitHub `.appinstaller`/`.msix`, zip), instead of guessing from download numbers. It is a
**condition of use** (owner decision, 2026-11-28): a new install accepts it in the setup wizard, an existing one is
asked once after the update, and declining quits. This page is the end-to-end reference; what users are told is
`PRIVACY.md` › "Anonymous usage count".

| Part | Where |
|---|---|
| The sender, the flags, the gates | `src/apps/Wavee/Platform/Usage.cs` |
| The acceptance (wizard Terms page, re-arm, decline) | `Screens/Setup.cs` (`WizardRules`, `Bootstrap.RearmForUsage`), `Screens/WizardModel.cs`, each theme's `*Setup.Pages.cs` |
| Settings › Privacy › Anonymous usage count | dials in `Screens/SettingsSpec.Account.cs`, facts `UsageCountFacts` (`Screens/SettingsFacts.cs`), each theme's privacy card |
| The receiving Worker (`ping.cproducts.dev`) and its D1 database `wavee-usage` | `ops/usage/worker`, runbook `ops/usage/README.md` |
| The dashboard's Users page | `ops/crash/dashboard/src/pages/Users`, data route `GET /v1/usage` in `ops/crash/worker/src/usage.ts` (`ops/crash/README.md` step 4c) |
| The build stamp | `WaveeUsagePingUrl` in `Wavee.csproj`, `pack-wavee-msix.ps1 -UsagePingUrl`, the release runner and `wavee-store-submit.ps1` |
| The headless proof | the `usage` inspector verb, `mount ... setup=true|update` |

## 1. What is sent

```
POST https://ping.cproducts.dev/v1/ping
User-Agent: Wavee
Content-Type: application/json; charset=utf-8

{"v":"0.4.0","ch":"store","arch":"x64","w":1,"m":0,"n":0}
```

- `v`: `Platform.Version.Core`, digits-only `MAJOR.MINOR.PATCH` (a beta sends its core version).
- `ch`: `Usage.ChannelOf(storeBuild, packaged)`. `store` = a package stamped `-Channel store` (the Store build);
  `github` = any other package (the `.appinstaller`/`.msix` from GitHub); `zip` = not packaged
  (`PackageIdentity.IsPackaged` false). The build-time channel stamp is what tells a Store package from a sideloaded one:
  both are packaged and signed, and only the Store build carries `store`.
- `arch`: the process architecture, `x64` or `arm64` (any other: never sent).
- `w`, `m`, `n`: 1 on the first count this ISO week, this calendar month, ever on this install (all UTC). `n:1` always
  carries `w:1, m:1`.

Nothing else: no install id (the crash install id is not reused), no account, Spotify, hardware, locale or cookie. The
client has no cookie container, follows no redirect, and adds no header but the User-Agent and the content type.

## 2. How the app decides

Local state, in the settings store (`Platform.Keys.Usage*`): the last UTC day / ISO week / month a count was
**accepted by the service** (204), the "pinged ever" bit, the last body and when (for Settings), and the accepted
policy version and date. `Usage.Decide(today, state)` is pure: due unless `lastDay == today`; `w`/`m` when the
stored week/month differ; `n` when never pinged.

The schedule (`Usage.Install`, from `App.cs`, GUI boot only):

1. **Gates** (`Usage.Blocked`, logged once as `usage.off reason=…`): `--fake`; `--headless`/`--inspect`; a dev build;
   no `WaveeUsagePingUrl` stamped (every `dotnet run`, verify build and local end-to-end package); a version that is not
   `MAJOR.MINOR.PATCH`; an architecture the service does not count.
2. **Not accepted yet** → `usage.waiting for the policy to be accepted`; the wizard's Accept calls `Usage.Accept`, which
   arms it.
3. **Armed** → one timer, `StartDelay` (2 min) after launch: a launch-and-quit within two minutes is not counted.
4. **Check** (UI thread): already counted today → wait for the next UTC midnight + 2 min (a Wavee left running is counted
   on each day it runs). Due → the POST runs on the thread pool.
5. **Settle**: 204 → `Usage.Record` stores day/week/month/ever, the body and the time (`usage.sent 204 {…}`). Offline,
   429 or 5xx → **one** retry an hour later (`usage.failed … — one retry later today`); a second failure, or any other
   4xx, waits for the next day. The flags are written only on 204, so a lost count is resent and never doubled.

## 3. The acceptance

- **Policy version**: `Usage.PolicyVersion` (1) and `Usage.PolicyDate` (2026-11-28). Accepting stores
  `usage.acceptedVersion` and `usage.acceptedOn`. Bump the version when what is sent (or its explanation) changes; every
  install is asked again, and `PRIVACY.md` gets a dated "What changed" entry.
- **Where**: the wizard's Terms page, now titled **Before you start**. The count comes first (title + Required pill, why,
  the exact body this build would send, what each field means, what is never sent, a link to the policy section), then
  the licence and terms, then the optional crash-report card. The footer says **Accept and continue** / **Decline**.
- **Decline** swaps the page body (keyed, the body's own enter/exit) for "Wavee can't run without the usage count", with
  "Back to the details"; the footer's second button becomes **Quit Wavee** (it glides to its new width,
  `Design.Reveal.Shift`). Quit calls `Tray.Host.Quit`; nothing was sent and the wizard stays armed.
- **Existing installs**: `Setup.Bootstrap.RearmForUsage` re-arms the wizard on the first launch after the update. A
  signed-in install gets the terms re-arm entry, a signed-out one the re-auth entry, but both start on the Terms page while
  the count is not accepted (`WizardRules.StartPage`). The page is titled **Before you continue** and leads with
  **What changed · 28 November 2026** (Before / Now). Unlike the terms, an older install is never grandfathered.
- **Escape** never closes the wizard plate any more (it used to dismiss a terms re-arm): every page that can be left has
  a button, and the Terms page asks for a condition of use.

## 4. Settings › Privacy & diagnostics

The Privacy group has **Anonymous usage count** (tag **Required**, no switch: "It can't be turned off: it's a condition of
using Wavee."), and inside it **See exactly what's sent** (the last body sent and "Last sent {date}", or "Not sent yet"
and the body the first count will be; a build that never sends says so), the acceptance line ("Accepted {date} · policy
version 1") and **How the usage count works** (the policy section). "What leaves this PC" lists the count, and its tag
reads **No tracking** (it used to say "No telemetry").

## 5. Verifying without the network

The inspector refuses every request and is itself a gate, so the proof is up to the socket:

```
python -I tools/inspect.py --exe <run>/Wavee.exe -c "usage sim=2026-11-28,2026-11-28,2026-11-29,2026-11-30,2026-12-01,2027-01-04 fresh=true"
```

`usage` answers `blocked` (why this process never sends), the endpoint, the acceptance, the stored state, today's
decision and exact body, the scheduler's next check and last outcome, and the last body sent. `sim=` walks UTC dates
through `Usage.Decide` from the stored (or, with `fresh=true`, an empty) state: the second 11-28 is not due, 11-29
(Sunday) sends `w:0,m:0`, 11-30 (Monday, a new ISO week) `w:1`, 12-01 `m:1`, 2027-01-04 `w:1,m:1`. `accept=true` and
`record=true` write the in-memory `--fake` store as the wizard and a 204 would, to draw Settings in each state.

Screens: `mount w=1440 h=960 theme=winui setup=true gpu=warp` (a new install) and `setup=update` (an existing install
after the update, with What changed); then `click key=setup:footer:secondary` (WinUI) or `zsetup:footer:secondary` (Zune)
for the declined answer. Settings: `mount ... route=settings arg=account`, `usage accept=true record=true`.

On a real release build the log shows the whole story: `usage.scheduled in 120 s (launch)`, `usage.sent 204 {…}`,
`usage.scheduled in … s (next day)`.

## 6. Reading the dashboard

`https://crash.cproducts.dev/users` (behind the same Cloudflare Access as the crash dashboard). The ping Worker keeps one
counter row per (UTC day, version, channel, architecture) in the D1 database `wavee-usage`; the crash Worker binds the same
database and sums the rows, so there is no token or secret to set (`ops/crash/README.md` step 4c):

- **Daily active** = sum of `pings` (every accepted count) per UTC day: installs that ran Wavee for at least two minutes that day.
  Today is still filling.
- **Weekly / monthly active** = sum of `w` / `m` per ISO week / calendar month: each install's first count in that
  period. Read last week's and last month's; the current ones are "so far".
- **New installs** = sum of `n`: first counts ever. A reinstall that wiped the settings (or a factory reset) counts as new.
- Every chart splits by channel; the version rollout and the tables split by version and architecture.

Where the numbers are off by a little: the app sets the flags from its own UTC date while the Worker files a count under
the UTC day it arrives, so a count sent just before a UTC boundary (or from a PC with a wrong clock) can land in the next
period; installs that never run two minutes are invisible; the count can be inflated by anyone who sends valid requests
(there is no install id to deduplicate on, by design); and the Worker deletes counter rows after 92 days, so the
dashboard's range stops there. Totals worth keeping longer have to be copied out by hand.

## 7. Deploying

`ops/usage/README.md`: dry run, schema (`wrangler d1 migrations apply wavee-usage --remote`), deploy (creates
`ping.cproducts.dev`), smoke, check that Workers Logs and Logpush are off; then deploy the crash Worker, whose `USAGE_DB`
binding is all the dashboard needs. Done on 2026-11-28: both Workers are live and the count stands at zero. The app side
ships with the next release: the release runner
stamps `-UsagePingUrl https://ping.cproducts.dev` into both feed packages and `wavee-store-submit.ps1` into the Store ones.
Deploy the Worker **before** that release goes out, or the first counts are lost (the app retries once, then waits a day).
