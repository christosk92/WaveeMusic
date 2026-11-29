# Wavee privacy

Wavee is an independent Spotify desktop client. It is **not affiliated with, endorsed by, or sponsored by
Spotify AB**. Spotify and the Spotify logo are trademarks of Spotify AB.

Wavee has **no analytics and no tracking**. It sends **one anonymous count a day** so we know how many people
use it; the count carries no id and no account data, and nothing we store can be linked to you or your PC. It
is described in full, down to the exact bytes, under "Anonymous usage count" below. The only other thing the
author of Wavee can receive from your installation is an **opt-in, off-by-default crash report** you choose to
send (see "Crash reports (opt-in)").

## What changed

**28 November 2026 (Wavee 0.4.0):**

- **Before:** Wavee sent nothing to its author unless you chose to send a crash report. This page said "not a
  ping, not usage data".
- **After:** Wavee also sends one anonymous count a day to `ping.cproducts.dev`, so the author can count how many
  copies are in use across the Microsoft Store, GitHub and zip downloads. It is a condition of using Wavee: a new
  install accepts it in the setup wizard, and an existing install is asked once, on the first launch after the
  update, before Wavee continues. Declining quits Wavee, and nothing is sent. Everything else on this page is
  unchanged.

## What stays on your machine

Everything Wavee stores lives under `%LOCALAPPDATA%\Wavee` and never leaves the device unless you copy it
out yourself:

| What | Where | Notes |
|---|---|---|
| Your Spotify credential | `store.json` | Protected at rest with Windows DPAPI (per-user, per-machine). It is the reusable credential Spotify issues at login — never your password. |
| Library database | `library.db` | Albums, artists, playlists, sync state, and the metadata cache. |
| Encrypted audio cache | `Wavee\Cache` (relocatable in Settings › Storage) | Encrypted CDN chunks and saved license keys, so you do not re-download tracks you already streamed. |
| Image cache | `cache\images` | Album art and other artwork, keyed by URL hash. |
| Fetched app media | `cache\whatsnew`, `cache\media` | What's new notes and pictures of other releases, and the animations and explanation clips fetched from Wavee's media host (below), so each is downloaded once. |
| Logs | `logs\wavee-<date>.log` | A new file each day or at 10 MB; kept 7 days, up to 250 MB. Written to disk only, never uploaded. |
| Crash reports | `logs\crash\<stamp>-<kind>\` | A folder per crash: the error and a redacted log excerpt, optionally a memory snapshot. Sending it anywhere is off by default and always your choice — see "Crash reports (opt-in)" below. |
| Playback session & navigation history | `session.json` | So Wavee reopens where you left off. |
| Local play log | under `%LOCALAPPDATA%\Wavee` | Powers the local "recently played" surfaces. |
| Settings | Windows registry, `HKCU` | Typed keys only. |
| Usage count state | Settings (above) | The last UTC day, week and month a usage count was sent, whether one ever was, the last body sent and when, and the date you accepted the count. See "Anonymous usage count". |
| On-device AI lyrics | `ai\lyrics\` | Only when you turn on word-by-word lyrics with on-device AI: the downloaded models and runtime, their compiled NPU caches, and for each song you played its lyric lines and their word timing (so a replay needs no NPU), plus the songs where you chose AI timing over a provider's. Settings › Appearance › Lyrics removes them. |
| Dealer WebSocket archive | off by default | A debugging capture of Spotify's push frames, enabled only in Settings › Privacy & diagnostics › Tools › Realtime capture. Local file. |

## What leaves your machine

Only these, and only to the parties named:

- **Spotify.** Everything you would expect a Spotify client to send: login, catalog and playlist requests,
  playlist edits, Connect device state, and audio streaming. This includes **play telemetry to Spotify's
  event receiver ("gabo")** — the same events the official client sends. This is not optional: it is what
  makes Recently Played, play counts, and your listening history work at all. If Wavee did not send it,
  your Spotify account would simply stop recording what you played.
- **Lyrics providers**, when a track has no Spotify lyrics and you have lyrics enabled. Wavee queries them
  with the track title, artist, and duration — not your account. The providers are: `lrclib.net`,
  the AMLL TTML database on `raw.githubusercontent.com`, `apic-desktop.musixmatch.com` (Musixmatch),
  `lyrics.kugou.com` (KuGou), `music.163.com` (NetEase), and `y.qq.com` / `c.y.qq.com` (QQ Music).
- **GitHub**, for update checks and release notes. Wavee fetches a static `.appinstaller` file from the
  `wavee-stable` release at `github.com/christosk92/WaveeMusic/releases/download/wavee-stable/`, reads the
  version number in it, and — when you choose to update — asks Windows to download and install that release's
  `.msix` package. It also fetches the "What's new" notes (and the public issue titles they reference) from the
  same repository. It sends no identifiers; GitHub sees ordinary anonymous file downloads (your IP and user
  agent, as with any download).
- **Wavee's media host** at `media.cproducts.dev` (a Cloudflare R2 bucket the author runs), for the pictures and short clips
  that are not inside the installed app: a What's new animation the first time its card is shown (the GitHub release of that
  version is the fallback), and a settings explanation clip the first time you open its tip. Only those public files are
  requested, by an address made of the Wavee version and the file name; the request carries no identifier, no cookie and
  nothing about your account, only a `Wavee/<version>` user agent. Each file is then kept on your PC (`cache\`, above), so it
  is fetched once. Cloudflare, as the host, sees your IP address and user agent the way any web server does. These are
  anonymous file downloads, like the GitHub ones.
- **Spotify's image CDN**, to fetch album art.
- **The AI model hosts**, only when you turn on word-by-word lyrics with on-device AI and confirm the
  download: the model files from `models.cproducts.dev` (a Cloudflare R2 bucket the author runs) and the ONNX
  Runtime and Qualcomm QNN runtime from `files.pythonhosted.org` (PyPI). These are anonymous file downloads.
  The song and its lyrics are processed on this PC's NPU and are never uploaded; this feature does not use
  Windows AI or Copilot services.
  To time a song, Wavee fetches that song's audio from Spotify's CDN once more (about 10 MB, the same encrypted
  file the player uses at that quality), decodes it in memory and discards it. It does not do this on a metered
  connection; a song that was timed before replays from the saved result without fetching anything.
- **Wavee's usage count** at `https://ping.cproducts.dev`: one small anonymous request a day, described exactly
  under "Anonymous usage count" below. No id, no account data.
- **Wavee's own crash-reporting service** at `https://crash.cproducts.dev` (below), and only when you have
  set crash reporting to Automatic, or when you press Send on a specific report by hand. Off by default;
  nothing is sent until you opt in.

Nothing else. In particular: there is no third-party analytics, advertising, or crash SDK anywhere in the
app — the usage count and the crash-reporting service above are code in this repository (`ops/usage/`,
`ops/crash/`), not a vendor's SDK, and nothing reaches the crash service unless you've chosen Automatic or
pressed Send.

## Anonymous usage count

Once a day, a couple of minutes after Wavee starts, it sends one request to `https://ping.cproducts.dev/v1/ping`
so the author can count how many copies of Wavee are in use, and where people got them. Download counts can't
tell that: the Store, GitHub and the zip each count differently, and a download is not a person still using the
app. This count is a **condition of using Wavee**: the setup wizard shows it before anything else, with the exact
body below, and Wavee does not continue until you accept it. There is no switch to turn it off; if you don't
want it sent, don't use Wavee (declining in the wizard quits, and nothing is sent).

**Exactly what is sent.** A `POST` with the header `User-Agent: Wavee`, the content type, and this JSON body,
nothing else:

```json
{"v":"0.4.0","ch":"store","arch":"x64","w":1,"m":0,"n":0}
```

| Field | Meaning | Values |
|---|---|---|
| `v` | the Wavee version | `MAJOR.MINOR.PATCH`, e.g. `0.4.0` |
| `ch` | where this copy came from | `store` (Microsoft Store), `github` (the .appinstaller / .msix from GitHub), `zip` (not installed as a package) |
| `arch` | the build's processor architecture | `x64` or `arm64` |
| `w` | this is the first count this week (ISO week, UTC) | `1` or `0` |
| `m` | this is the first count this calendar month (UTC) | `1` or `0` |
| `n` | this is the first count ever from this installation | `1` or `0` |

From these alone the service can add up how many installations were used each day (every request), each week
(`w`), each month (`m`) and how many are new (`n`), split by channel, version and architecture, without ever
knowing which installation sent which request.

**How Wavee decides the three flags.** It keeps four values in its local settings: the last UTC day, ISO week
and month a count was accepted, and whether one ever was. That is all; they never leave your PC except as the
three 0/1 flags above. A count is sent at most once per UTC day; if it fails (offline, or the service is busy),
Wavee tries once more an hour later and otherwise waits for the next day. **Settings › Privacy & diagnostics ›
Anonymous usage count › See exactly what's sent** shows the last body that was sent and when (or "Not sent
yet"), and the date you accepted the count.

**Never sent:** no install id or any other identifier (the crash reports' random install id is not reused), no
Spotify account, username or anything about what you play, no hardware details or device name, no Windows
version, language, time zone or location, no cookies.

**What the service stores.** The service is a Cloudflare Worker whose source is in this repository
(`ops/usage/worker`). It keeps no record of individual requests. For each valid request it adds one to a daily
counter in a Cloudflare D1 database: the counter for that UTC day, version (`v`), channel (`ch`) and
architecture (`arch`), together with running sums of the `w`, `m` and `n` flags. It stores nothing else: no IP
address, no request headers, no raw body, not even the time of day, and request logging is turned off for the
Worker. The daily counters are deleted after **three months** (92 days); the author keeps only the totals read
from them (for example "1,234 people used Wavee in November").

**What Cloudflare sees in transit.** Like any web server, Cloudflare's network sees your IP address while it
delivers the request. The Worker uses it once, only to rate-limit abuse (a short-lived counter inside
Cloudflare that is not stored by us), and never writes it anywhere. One caveat, so this page stays exact:
Cloudflare's own security dashboard for the `cproducts.dev` domain shows a *sample* of recent requests to every
site on that domain, with their IP addresses, for up to 31 days. That is Cloudflare's platform, not the
service; it cannot be switched off per address, and the author does not export, combine or use it for the count.
Cloudflare's handling of traffic is covered by [Cloudflare's privacy policy](https://www.cloudflare.com/privacypolicy/).

**When nothing is sent at all:** before you accept the count; in builds you compile yourself, developer and
test builds (only release builds carry the service's address); and in Wavee's offline demo and test modes.

A future change to what is sent will be listed under "What changed" above, and Wavee will ask you to accept it
again before it continues.


## Crash reports (opt-in)

Wavee can send a report when it crashes or stops responding, to help find and fix bugs. **This is off by
default.** You are asked once, in the setup wizard, and can change your mind at any time in **Settings ›
Privacy & diagnostics**. Both offer the same choices:

- **Off** (the default) and **Ask each time** — every time Wavee crashes or stops responding, it shows you a
  prompt on this PC where you can read the full report and choose to send it. Nothing is uploaded unless you
  click Send.
- **Automatic** — reports are sent without asking. If you're offline, the report waits on your PC and goes
  out once you're back online. Automatic is only offered by builds that can send reports at all; a build
  without the crash service's address (for example one you compiled yourself) offers only Off and Ask each
  time.

A report contains, and only contains:

- The error and where it happened — the exception type and message, and the crashing call stack
  (resolved to method names against that exact build's symbols on our server; nothing about your code or
  data, only Wavee's own).
- For a crash inside native code that isn't Wavee's own (a Windows library, or a driver loaded into Wavee):
  the Windows exception code, the **name of the program file** the fault happened in — for example a
  graphics driver's DLL; the file name only, never its folder — and the offset inside that file. Because
  that file can belong to other software, its name may reveal a piece of software installed on your PC
  (most often your graphics driver).
- Wavee's version, build commit, update channel, processor architecture (x64 or ARM64) and whether it is the
  installed package; your Windows build and display language; your GPU model and driver tier, and whether
  Windows fell back to software rendering.
- How that run went: how long Wavee had been running, whether its window had appeared yet, the Wavee page
  you were on (its address inside Wavee — for example an artist page and that artist's Spotify id), the
  process exit code, and a random id for that app session (a new one every launch).
- Technical identifiers of the Wavee program file itself — where Windows loaded it, its size and its build
  id — so the call stack can be matched to that exact build.
- The last 300 lines of that session's log, with personal details removed before anything leaves your
  machine: file paths, account and device identifiers, emails, tokens, and IP addresses are all stripped.
  Track, album, and playlist ids from the last few minutes are kept (they help reproduce the crash) — never
  your Spotify username, email, or password.
- A random **install id** — a GUID generated on this PC and stored with your local settings. It identifies
  this *installation*, not you: it carries no account or hardware information, and it is wiped by
  **Settings › Storage › Factory reset**.
- Optionally, a small memory snapshot (a Windows minidump) — only when you have explicitly ticked "Include
  a memory snapshot," or for a single report you send by hand and choose to include one. It holds thread
  stacks, loaded modules and the small blocks of memory those stacks point at, never the whole process heap.
  Those blocks can hold fragments of whatever Wavee was working on at the moment of the crash, which is why
  the snapshot is opt-in and never sent without that choice.
- What the app was doing just before the crash: a list of recent app events (pages opened by their kind, not
  their address; a track starting or being skipped, without saying which; the window being minimized or
  restored; a graphics-card reset or switch; memory clean-ups), which native component a thread was inside, the
  graphics driver's version, whether Wavee runs in a virtual machine, and the file names of add-on programs
  loaded into Wavee that are neither part of Windows nor of Wavee (for example an on-screen overlay).

**Never sent:** your Spotify account, password, or display name; any file on disk other than the
redacted log excerpt above; and your IP address is never stored by the service (see below) even though,
like any web request, it is visible to the network in transit.

**Where it goes:** our own crash-reporting service at `https://crash.cproducts.dev`, source code in
`ops/crash/` of this repository, running on Cloudflare's infrastructure (a Cloudflare Worker, with
Cloudflare D1 and R2 for storage) — not a third-party crash SDK or analytics vendor. Cloudflare is a
global network; which of its facilities physically handles a given request is not something Wavee
controls or guarantees, so no specific jurisdiction (EU or otherwise) is promised. The service does not
read, log, or store the connection address a report arrives from — it sees your IP the way any web
server briefly does while handling the request, and never writes it to a database row, a file, or a log
line.

**Alerts:** when the service sees a new kind of crash, or a bug that was marked fixed comes back in a newer
Wavee version, it posts a short notice to the maintainer's private Discord channel. The notice holds the
crash type and the Wavee code location it happened in (for a native crash, also the program file named
above), the Wavee version, architecture and release channel, and how many reports and installs that issue
has — never the exception message, any report or install id, or the log.

**Retention:** every crash report — its database row and its files, including any memory snapshot — is
deleted **90 days** after upload by a daily clean-up job on the service, with a Cloudflare R2 lifecycle
rule on the files as a backstop (see `ops/crash/README.md`). What is kept after that are the grouped
statistics of each issue (an issue collects every report of the same bug): how many reports and installs
it has had, which Wavee versions, when it was first and last seen, its crash type, and the latest Wavee
code location it crashed in — method names inside Wavee itself (for a native crash, also the program file
it happened in). These statistics never hold report contents: no exception message, log, install id, or
memory snapshot. They are kept to track whether a bug has been fixed.

**Seeing, copying, deleting, or sending a report by hand:** every crash report Wavee has saved is listed
in **Settings › Privacy & diagnostics › Crash reports › Saved reports**, whether or not you have crash
reporting turned on, each with its short report id. Each report's **…** menu offers four actions, which work
regardless of your general setting: **View** opens it in Notepad; **Copy** puts the redacted report — exactly
what would be sent — on your clipboard; **Send** shows you the report first and uploads it only when you
confirm — a single explicit action; **Delete** removes it from your PC, and a report deleted before it was
sent is never uploaded. Deleting a report from your PC does not remove a copy that was already sent: that copy is
deleted after 90 days (see "Retention"), or straight away with "Delete my data…" below. The underlying files live
in your `logs\crash` folder (see the table above) if you would rather inspect or delete them directly on disk.

### Your rights

Every report the crash service holds is tied to that random install id and nothing else, so deleting it
is straightforward:

- **In the app:** **Settings › Privacy & diagnostics** shows your install id and a **"Delete my data…"**
  button. Confirming it first drops any report still waiting to send on this PC, then deletes every report
  the service has ever received from this install — the report contents, the memory snapshot when one was
  sent, all of it — usually within moments. The service keeps only a note that the old install id was
  erased (the id and when), so a report still carrying that id can never be stored again: it is refused
  instead. Wavee then starts using a brand-new install id, so anything sent afterward (if reporting stays
  on) can't be tied to what was deleted.
- **After you've uninstalled Wavee**, or if you'd rather ask a person: the install id was shown in that
  same Settings row while Wavee was installed — if you copied it down (or still have it in an old crash
  report on disk), open an issue at <https://github.com/christosk92/WaveeMusic/issues> or use the address
  under "Contact" below with that id, and it will be deleted by hand on the same terms as the in-app
  button.
- **Automatically, either way:** every report is deleted **90 days** after it was sent, whether or not you
  ever ask — see "Retention" above.

## Your Spotify account

Your relationship with Spotify — including what Spotify does with the requests above — is governed by
[Spotify's own privacy policy](https://www.spotify.com/legal/privacy-policy/). Wavee is a client; it does
not change what Spotify collects.

## How to erase everything

**Settings › Storage › Factory reset** signs you out and permanently deletes all local Wavee data on the
PC — login, library, metadata, settings, caches, and history — and restarts Wavee on the first-launch
screen. The app itself stays installed. Individual caches can also be cleared on their own from the same
page, and **Settings › About › Open data folder** shows you exactly what is there.

## Contact

Questions or a privacy problem: open an issue at
<https://github.com/christosk92/WaveeMusic/issues>.
