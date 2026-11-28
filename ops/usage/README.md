# Wavee usage count — deploy runbook

No CI touches this. Every step here is run by hand from a developer machine, like the crash service
(`ops/crash/README.md`). This document covers the Cloudflare Worker in `ops/usage/worker`: the endpoint behind
Wavee's anonymous daily "still in use" ping, `https://ping.cproducts.dev/v1/ping`. What the app sends and when,
and what the user is told: `docs/guide/usage-count.md` and `PRIVACY.md` "Usage count". The numbers are read back
by the crash dashboard's **Users** page through the crash Worker's `GET /v1/usage` (`ops/crash/README.md` "Usage
counts").

## The contract

At most once a day per install, the app sends:

```
POST https://ping.cproducts.dev/v1/ping
Content-Type: application/json
User-Agent: Wavee

{"v":"0.4.0","ch":"store","arch":"x64","w":1,"m":0,"n":0}
```

| Key | Values | Meaning |
|---|---|---|
| `v` | `MAJOR.MINOR.PATCH`, digits only, each part 1–4 digits, no leading zero (`0` itself is fine) | app version |
| `ch` | `store` \| `github` \| `zip` | distribution channel |
| `arch` | `x64` \| `arm64` | process architecture |
| `w` | `0` \| `1` | first ping this ISO week (UTC) on this install |
| `m` | `0` \| `1` | first ping this calendar month (UTC) |
| `n` | `0` \| `1` | first ping ever: a new install. `n:1` requires `w:1` and `m:1` |

No install id, nothing else. The Worker (`src/index.ts`) checks it strictly and answers with an **empty body**
every time:

| Answer | When |
|---|---|
| `204` | accepted: one data point written |
| `400` | `Content-Type` not `application/json…`; `Content-Length` over 256 bytes, or more than 256 bytes actually read; not UTF-8; not JSON; not an object with exactly those six keys; a value outside its set or of the wrong type (`"1"`, `true`, `1.5`, `"0.4"`, `"0.04.0"`); `n:1` without `w:1` and `m:1` |
| `404` | any path but `/v1/ping` |
| `405` | any method but `POST` (with `Allow: POST`) |
| `429` | more than 10 requests in 60 s from one IP (per Cloudflare location) |

There are no CORS headers: the caller is the desktop app, not a browser.

## What it stores: one Analytics Engine data point

Each accepted ping becomes exactly one row in the Workers Analytics Engine dataset **`wavee_usage`** (binding
`USAGE`):

| Column | Value |
|---|---|
| `blob1` | `ch` |
| `blob2` | `v` |
| `blob3` | `arch` |
| `double1` | `1` (one install active that day) |
| `double2` | `w` |
| `double3` | `m` |
| `double4` | `n` |
| `index1` | `ch` |
| `timestamp` | set by Analytics Engine: when the ping arrived (UTC) |

Nothing else is kept. The connecting IP is read in exactly one place (`rateLimitKey`) and handed to the
rate-limiting binding; headers and body are read only to validate; the Worker has no `console.*` calls; Workers
Logs, traces, Logpush and Tail consumers are all off in `wrangler.toml` (see "Verify nothing is logged").

**Why `index1` = channel.** Analytics Engine samples *per index value*: when points arrive too fast for one index
it keeps a fraction and records the rest as a larger `_sample_interval` on the kept rows, equalizing storage
across index values ([sampling](https://developers.cloudflare.com/analytics/analytics-engine/sampling/)). Indexing
by channel means a busy `store` channel is thinned on its own and never costs `github` or `zip` their precision; an
empty index would put every ping in one group. At Wavee's volume (hundreds to thousands of points a day) nothing
is sampled at all — the docs give no numeric threshold, only "if data points are written too quickly into one
index" — but the queries below multiply by `_sample_interval` anyway, so they stay right if it ever happens.
What sampling would cost: version and arch splits *within* a channel become estimates (exact totals per channel
stay unbiased). A per-install index would be the wrong choice twice over: there is no install id, and the docs
advise against a unique index per row.

## Prerequisites

- The Cloudflare account that holds the `cproducts.dev` zone (account id `b3fb8e5895b725d0f9381d2fa1d6d5f4`, zone
  id `054599fb24b3ff64ce89696b566d02cf`; the zone moved to Cloudflare in `ops/crash/README.md` step 0).
- **Analytics Engine.** The current docs list no switch to flip: "You do not need to manually create a dataset in
  the Cloudflare dashboard" — the dataset is created on its first write
  ([get started](https://developers.cloudflare.com/analytics/analytics-engine/get-started/)). If a deploy ever
  refuses the binding with an "Analytics Engine is not enabled" error (older accounts once needed it), open
  **Workers & Pages → Analytics Engine** in the dashboard once and press **Set up**, then deploy again.
- `node` + `npm`. `wrangler` is a devDependency (pinned with `@cloudflare/workers-types`), so every command below is
  `npx wrangler …` from `ops/usage/worker`, after `npm install` there.

## 1. Log in and check the account

```powershell
cd ops/usage/worker
npm install
npx wrangler whoami
# → lists account b3fb8e5895b725d0f9381d2fa1d6d5f4; if not, `npx wrangler login`
```

## 2. Dry run

```powershell
npm run typecheck
npx wrangler deploy --dry-run --outdir $env:TEMP\wavee-usage-dry
```

It must list exactly these two bindings and nothing else:

```
env.USAGE (wavee_usage)          Analytics Engine Dataset
env.RATE (10 requests/60s)       Rate Limit
```

## 3. Deploy

```powershell
npm run deploy      # = wrangler deploy
```

Uploads the Worker and attaches the Custom Domain `ping.cproducts.dev` from `routes` in `wrangler.toml`,
creating its DNS record and certificate in the `cproducts.dev` zone (the first deploy can take a minute or two
before the hostname answers). `workers_dev = false` and `preview_urls = false`: there is no `*.workers.dev` or
preview address, so the app's stamped URL is the only way in. There are no secrets and no `[vars]`.

## 4. Smoke

From PowerShell (`curl.exe`, not the `curl` alias). Each body is piped in (`--data-binary "@-"`), which sidesteps
how Windows PowerShell 5.1 and PowerShell 7 differ in passing quotes to a native program; the trailing newline the
pipe adds is JSON whitespace. Each line names the answer it must give:

```powershell
$ping = "https://ping.cproducts.dev/v1/ping"
$ct = "Content-Type: application/json"

# valid → 204, empty body
'{"v":"0.0.1","ch":"zip","arch":"x64","w":0,"m":0,"n":0}' | curl.exe -i -X POST $ping -H $ct -H "User-Agent: Wavee" --data-binary "@-"

# a flag as a string → 400
'{"v":"0.0.1","ch":"zip","arch":"x64","w":"1","m":0,"n":0}' | curl.exe -i -X POST $ping -H $ct --data-binary "@-"

# an extra key → 400
'{"v":"0.0.1","ch":"zip","arch":"x64","w":0,"m":0,"n":0,"id":"x"}' | curl.exe -i -X POST $ping -H $ct --data-binary "@-"

# a new install without w/m → 400
'{"v":"0.0.1","ch":"zip","arch":"x64","w":0,"m":0,"n":1}' | curl.exe -i -X POST $ping -H $ct --data-binary "@-"

# not JSON → 400
'hello' | curl.exe -i -X POST $ping -H $ct --data-binary "@-"

# wrong path → 404; wrong method → 405
'{}' | curl.exe -i -X POST https://ping.cproducts.dev/v1/pings -H $ct --data-binary "@-"
curl.exe -i $ping
```

Smoke pings are real data points. Send them with `"v":"0.0.1"`, `w`/`m`/`n` all `0` (as above), so they add only
to one day's DAU under a version no release carries, and filter `blob2 != '0.0.1'` if a day ever needs to be exact.
A minute later the valid one is visible in the SQL API (step 6).

## 5. Verify nothing is logged

- **Workers Logs off.** Dashboard → Workers & Pages → `wavee-usage` → **Settings → Observability**: Workers Logs
  and Traces both **disabled**, and the Worker's **Logs** tab says logs are not enabled. A new Worker has
  observability **on** by default, which is why `wrangler.toml` sets every switch off explicitly:

  ```toml
  logpush = false
  tail_consumers = []
  streaming_tail_consumers = []

  [observability]
  enabled = false
  head_sampling_rate = 0

  [observability.logs]
  enabled = false
  invocation_logs = false
  persist = false

  [observability.traces]
  enabled = false
  persist = false

  [observability.issues]
  enabled = false
  ```

  With Workers Logs on, each request would leave an invocation log (request and response metadata, enriched by
  Cloudflare) for 3 days on Workers Free, 7 on Paid
  ([Workers Logs](https://developers.cloudflare.com/workers/observability/logs/workers-logs/)).
- **No Logpush job.** Dashboard → Analytics & Logs → **Logpush**: no job with the dataset *Workers trace events*
  (account) and none on the `cproducts.dev` zone. `logpush = false` only stops this Worker from emitting trace
  events; a job is what would ship them anywhere.
- **No Tail Worker.** Settings → Observability (or the Worker's Settings → Bindings) lists no Tail consumer.
- `npx wrangler tail wavee-usage` is a live, unstored stream an account member can open by hand; nobody does in
  normal operation, and it shows nothing the Worker logs (it logs nothing), only the request line and outcome.

## 6. Querying the counts

The dashboard's Users page does all of this for you (`GET /v1/usage` on the crash Worker). By hand, with the
**Analytics Engine SQL API**
([docs](https://developers.cloudflare.com/analytics/analytics-engine/sql-api/)):

```powershell
$token = "<API token with Account → Account Analytics → Read>"
curl.exe -s -X POST "https://api.cloudflare.com/client/v4/accounts/b3fb8e5895b725d0f9381d2fa1d6d5f4/analytics_engine/sql" `
  -H "Authorization: Bearer $token" --data-binary "SELECT 1"
```

The body is the SQL text; the answer is JSON `{meta, data, rows}` (`FORMAT JSON`, the default). Always count with
`_sample_interval`: `SUM(_sample_interval * doubleN)`, never `COUNT()` or a bare `SUM(doubleN)`. Weeks:
`toStartOfWeek` starts weeks on **Monday**, matching ISO weeks
([date and time functions](https://developers.cloudflare.com/analytics/analytics-engine/sql-reference/date-time-functions/)).

**Daily active installs** per UTC day, by channel:

```sql
SELECT toStartOfDay(timestamp) AS day, blob1 AS channel, SUM(_sample_interval * double1) AS dau
FROM wavee_usage
WHERE timestamp >= NOW() - INTERVAL '30' DAY
GROUP BY day, channel
ORDER BY day
```

**Weekly active installs** per ISO week (Monday):

```sql
SELECT toStartOfWeek(timestamp) AS week, blob1 AS channel, SUM(_sample_interval * double2) AS wau
FROM wavee_usage
WHERE timestamp >= NOW() - INTERVAL '90' DAY
GROUP BY week, channel
ORDER BY week
```

**Monthly active installs** per calendar month:

```sql
SELECT toStartOfMonth(timestamp) AS month, blob1 AS channel, SUM(_sample_interval * double3) AS mau
FROM wavee_usage
WHERE timestamp >= NOW() - INTERVAL '90' DAY
GROUP BY month, channel
ORDER BY month
```

**New installs** per day:

```sql
SELECT toStartOfDay(timestamp) AS day, blob1 AS channel, SUM(_sample_interval * double4) AS new_installs
FROM wavee_usage
WHERE timestamp >= NOW() - INTERVAL '30' DAY
GROUP BY day, channel
ORDER BY day
```

**Splits.** Swap `blob1 AS channel` for `blob2 AS version` or `blob3 AS arch` in any of the four (or group by
two of them), e.g. yesterday's DAU by version:

```sql
SELECT blob2 AS version, SUM(_sample_interval * double1) AS dau
FROM wavee_usage
WHERE toStartOfDay(timestamp) = toStartOfDay(NOW() - INTERVAL '1' DAY)
GROUP BY version
ORDER BY dau DESC
```

Only whole periods are fully counted: today, this week and this month are still filling, and a month (or week)
that began before the 3-month retention horizon has lost its start. The dashboard shows whole months that start
inside the chosen range, plus always last month.

### What a count means, and where it is off by one

- **DAU** = installs that pinged on that UTC day (each install pings at most once per its own UTC date).
- **WAU** for a week = pings with `w = 1` that *landed* in that week: each install sends exactly one `w = 1` per
  ISO week, on its first ping of the week, so the sum counts each install active that week once — without the
  server ever knowing which install is which. **MAU** is the same with `m = 1` and calendar months; **new
  installs** with `n = 1`.
- The app decides `w`/`m`/`n` from **its own clock's UTC date**; Analytics Engine buckets by the **arrival
  time**. They agree except at the edges: a ping sent at 23:59:59 UTC on a Sunday that arrives after midnight is
  week N's `w = 1` counted in week N+1 — and the same install's Monday ping carries week N+1's own `w = 1`, so week
  N+1 counts it twice and week N not at all. The same holds for days and months, and for a PC whose clock is off
  (a clock an hour fast moves that install's day boundary by an hour). So the counts are exact up to clock skew
  and pings in flight across a UTC boundary: a handful per boundary, never a drift that grows.
- A ping the app could not send (offline, 429, Cloudflare unreachable) is not retried into a later day's flags by
  the server: the server only ever sees what arrives.

## Retention, limits and cost

- **Retention: three months.** "Data written to Workers Analytics Engine is stored for three months."
  ([limits](https://developers.cloudflare.com/analytics/analytics-engine/limits/)) There is nothing to purge and
  no lifecycle rule to set; older data points simply disappear. Hence no "All time" range on the Users page.
- **Per data point:** up to 20 blobs, 20 doubles and 1 index (≤ 96 bytes); blobs ≤ 16 KB together; ≤ 250 data
  points per Worker invocation (same page). This Worker writes 3 short blobs, 4 doubles, 1 index, once.
- **Free tier** ([pricing](https://developers.cloudflare.com/analytics/analytics-engine/pricing/)): Workers Free
  includes **100,000 data points written per day** and **10,000 read queries per day**; Workers Paid includes 10
  million written and 1 million read queries per month. "Currently, you will not be billed for your use of Workers
  Analytics Engine." One ping = one data point, so the free tier holds up to ~100k daily installs. One dashboard
  load of the Users page = 5 read queries (`ops/crash/worker/src/usage.ts`).
- Workers itself: 100k requests/day on Free (shared with the crash Worker on the same account). Rate-limiting
  bindings are free and "are not currently visible in the Cloudflare dashboard"
  ([rate limit binding](https://developers.cloudflare.com/workers/runtime-apis/bindings/rate-limit/)).

## What Cloudflare itself sees

Not stored by us is not the same as never seen. Honest list:

- **The IP in transit.** Every request reaches a Cloudflare edge from the user's IP; that is how the internet
  works. The Worker passes it to the rate-limiting binding only. The binding keeps short-lived per-location
  counters keyed by it (period 60 s), nothing a dashboard or API exposes.
- **Zone HTTP analytics** (`cproducts.dev` → Analytics & Logs → HTTP Traffic): aggregate counts by status, country,
  path and the like. Aggregates, no per-request rows on the Free plan.
- **Security Analytics** (zone → Security → Analytics): available on every plan, "shows all traffic, whether or
  not Cloudflare acted on it", sampled, filterable by **source IP**, for up to the last 31 days on Free
  ([security analytics](https://developers.cloudflare.com/waf/analytics/security-analytics/)). This is the one
  place in our own Cloudflare dashboard where a ping's client IP can be looked at (sampled, as a request property,
  next to the path `/v1/ping`). It is zone-wide, cannot be turned off per hostname, and keeps nothing we add; we
  never export from it. `PRIVACY.md` should say Cloudflare processes the IP to deliver the request.
- **Security Events** (zone → Security → Events): requests a security product *acted on or flagged* — WAF custom
  and managed rules, **rate limiting rules**, IP Access rules, Bot Fight Mode, HTTP DDoS protection — with their
  IPs, up to 31 days ([security events](https://developers.cloudflare.com/waf/analytics/security-events/)). The
  Workers rate-limiting **binding** used here is not a WAF rate limiting rule and the docs do not list it as a
  Security Events source, so a 429 from this Worker is not an event. Do **not** add a zone WAF/rate-limiting rule
  for `ping.cproducts.dev`: every request such a rule blocks or flags *would* be stored there with its IP. (If
  Cloudflare's own DDoS or Bot Fight Mode ever acts on a ping, that request lands there regardless.)
- **Logpush / Instant Logs** (per-request HTTP logs with client IP) are paid-plan zone features (Logpush of HTTP
  requests is Enterprise) and are not set up on the Free `cproducts.dev` zone; Workers trace-event Logpush is off for this Worker (step 5).
