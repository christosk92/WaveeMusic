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
| `204` | accepted: one counter row incremented |
| `400` | `Content-Type` not `application/json…`; `Content-Length` over 256 bytes, or more than 256 bytes actually read; not UTF-8; not JSON; not an object with exactly those six keys; a value outside its set or of the wrong type (`"1"`, `true`, `1.5`, `"0.4"`, `"0.04.0"`); `n:1` without `w:1` and `m:1` |
| `404` | any path but `/v1/ping` |
| `405` | any method but `POST` (with `Allow: POST`) |
| `429` | more than 10 requests in 60 s from one IP (per Cloudflare location) |
| `500` | the D1 write failed (the app retries once an hour later; it records a count only on `204`) |

There are no CORS headers: the caller is the desktop app, not a browser.

## What it stores: counters in one D1 table

Each accepted ping adds to exactly one row of the table `usage_daily` in the Cloudflare D1 database
**`wavee-usage`** (binding `DB`, schema `migrations/0001_usage_daily.sql`):

| Column | Value |
|---|---|
| `day` | the UTC day the ping **arrived**, `yyyy-MM-dd` (the Worker's clock, not the app's) |
| `v` | `v` |
| `ch` | `ch` |
| `arch` | `arch` |
| `pings` | number of accepted pings with that (`day`, `v`, `ch`, `arch`): the daily active installs |
| `w`, `m`, `n` | the sums of those pings' `w`, `m` and `n` flags |

`(day, v, ch, arch)` is the primary key, and the write is one bound statement
(`INSERT … VALUES (…, 1, w, m, n) ON CONFLICT (day, v, ch, arch) DO UPDATE SET pings = pings + 1, w = w + excluded.w, …`):
the first ping of a combination on a day creates its row at 1, every later one adds to it. **No request is stored as
itself**: there is no per-request row, no time of day, and nothing that tells two pings of the same day and
combination apart. A day has at most 3 channels × 2 architectures × the versions in use rows.

Nothing else is kept. The connecting IP is read in exactly one place (`rateLimitKey`) and handed to the
rate-limiting binding; headers and body are read only to validate; the Worker has no `console.*` calls; Workers
Logs, traces, Logpush and Tail consumers are all off in `wrangler.toml` (see "Verify nothing is logged").

**Why D1 and not Analytics Engine.** The first version wrote one Workers Analytics Engine data point per ping. That
data can only be read back through the Analytics Engine SQL API, which takes an API token ("Account Analytics:
Read"): a token someone has to create by hand in the dashboard (wrangler's login cannot mint one), keep as a secret
on the crash Worker, and renew when it expires. D1 is read through a **binding**: the crash Worker binds the same
database (`USAGE_DB`) and queries it with no secret at all. It also stores less: daily counters instead of one
timestamped point per request, exact (Analytics Engine may sample), and with a retention we choose instead of a
fixed three months. A Durable Object or KV could hold counters too, but KV's read-modify-write loses increments under
concurrency, and either would need hand-written aggregation and its own read endpoint; D1's atomic upsert plus SQL
`GROUP BY` covers the write and every dashboard query.

## Prerequisites

- The Cloudflare account that holds the `cproducts.dev` zone (account id `b3fb8e5895b725d0f9381d2fa1d6d5f4`, zone
  id `054599fb24b3ff64ce89696b566d02cf`; the zone moved to Cloudflare in `ops/crash/README.md` step 0).
- **The D1 database `wavee-usage`** (created 2026-11-28, id `1cbc7c72-913d-46c4-9cd9-8dddcf8f0f1a`, in
  `wrangler.toml`). Recreating it from nothing: `npx wrangler d1 create wavee-usage`, paste the printed id into
  `database_id` here **and** in `ops/crash/worker/wrangler.toml` (`USAGE_DB`), then step 3 applies the schema.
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
env.DB (wavee-usage)             D1 Database
env.RATE (10 requests/60s)       Rate Limit
```

and the schedule `41 3 * * *` (the daily purge).

## 3. Deploy

```powershell
npx wrangler d1 migrations apply wavee-usage --remote   # the schema; "No migrations to apply!" once it is there
npm run deploy                                         # = wrangler deploy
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

**The rate limit.** The limiter is checked before anything else, so malformed bodies trip it without writing a row:
twelve in a row from one machine give `400` and then `429` (the binding is per Cloudflare location and eventually
consistent, so the first `429` may come a request or two after the tenth):

```powershell
1..12 | % { ('x' | curl.exe -s -o NUL -w "%{http_code} " -X POST $ping -H $ct --data-binary "@-") }
```

Smoke pings are real counts. Send them with `"v":"0.0.1"` (a version no release carries), then check them and take
them out again, so the real count starts at zero:

```powershell
npx wrangler d1 execute wavee-usage --remote --command "SELECT * FROM usage_daily"
npx wrangler d1 execute wavee-usage --remote --command "DELETE FROM usage_daily WHERE v = '0.0.1'"
```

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
- **D1 keeps no request data.** The Worker talks to D1 over the binding, so D1 never sees the caller. D1's
  *query insights* (`npx wrangler d1 insights wavee-usage`) keep per-statement statistics (the statement text with
  its `?n` placeholders, counts, durations), not the bound values; and *Time Travel* can restore the database to any
  minute of the last 7 days (Free) or 30 days (Paid), which only ever holds the same counter rows.
- `npx wrangler tail wavee-usage` is a live, unstored stream an account member can open by hand; nobody does in
  normal operation, and it shows nothing the Worker logs (it logs nothing), only the request line and outcome.

## 6. Querying the counts

The dashboard's Users page does all of this for you (`GET /v1/usage` on the crash Worker, which binds this database
as `USAGE_DB`: `ops/crash/README.md` step 4c). By hand, with wrangler's own login (no token), from
`ops/usage/worker`:

```powershell
npx wrangler d1 execute wavee-usage --remote --command "SELECT day, ch, SUM(pings) AS dau FROM usage_daily GROUP BY day, ch ORDER BY day"
```

Weeks are ISO weeks, starting **Monday**: in SQLite, `date(day, 'weekday 0', '-6 days')` is the Monday of `day`'s
week (`'weekday 0'` moves to the next Sunday, or stays on a Sunday).

**Daily active installs** per UTC day, by channel:

```sql
SELECT day, ch, SUM(pings) AS dau
FROM usage_daily
WHERE day >= date('now', '-29 days')
GROUP BY day, ch
ORDER BY day
```

**Weekly active installs** per ISO week (Monday):

```sql
SELECT date(day, 'weekday 0', '-6 days') AS week, ch, SUM(w) AS wau
FROM usage_daily
GROUP BY week, ch
ORDER BY week
```

**Monthly active installs** per calendar month:

```sql
SELECT strftime('%Y-%m', day) AS month, ch, SUM(m) AS mau
FROM usage_daily
GROUP BY month, ch
ORDER BY month
```

**New installs** per day: `SUM(n)` instead of `SUM(pings)` in the daily query.

**Splits.** Swap `ch` for `v` or `arch` in any of them (or group by two), e.g. yesterday's DAU by version:

```sql
SELECT v, SUM(pings) AS dau
FROM usage_daily
WHERE day = date('now', '-1 day')
GROUP BY v
ORDER BY dau DESC
```

Only whole periods are fully counted: today, this week and this month are still filling, and a month (or week)
that began before the 92-day retention horizon has lost its start. The dashboard shows whole months that start
inside the chosen range, plus always last month.

### What a count means, and where it is off by one

- **DAU** = installs that pinged on that UTC day (each install pings at most once per its own UTC date).
- **WAU** for a week = pings with `w = 1` that *landed* in that week: each install sends exactly one `w = 1` per
  ISO week, on its first ping of the week, so the sum counts each install active that week once — without the
  server ever knowing which install is which. **MAU** is the same with `m = 1` and calendar months; **new
  installs** with `n = 1`.
- The app decides `w`/`m`/`n` from **its own clock's UTC date**; the Worker files the ping under the UTC day it
  **arrives**. They agree except at the edges: a ping sent at 23:59:59 UTC on a Sunday that arrives after midnight is
  week N's `w = 1` counted in week N+1 — and the same install's Monday ping carries week N+1's own `w = 1`, so week
  N+1 counts it twice and week N not at all. The same holds for days and months, and for a PC whose clock is off
  (a clock an hour fast moves that install's day boundary by an hour). So the counts are exact up to clock skew
  and pings in flight across a UTC boundary: a handful per boundary, never a drift that grows.
- A ping the app could not send (offline, 429, Cloudflare unreachable) is not retried into a later day's flags by
  the server: the server only ever sees what arrives.

## Retention, limits and cost

- **Retention: 92 days.** The daily cron (`scheduled` → `purge`, 03:41 UTC) deletes rows whose `day` is older than
  the last 92 UTC days, today included (`RETENTION_DAYS`). That is the same three months the first version got from
  Analytics Engine, the dashboard's 92-day maximum range, and what `PRIVACY.md` says. Totals worth keeping longer
  are copied out by hand. Hence no "All time" range on the Users page.
- **Free tier** ([D1 pricing](https://developers.cloudflare.com/d1/platform/pricing/)): Workers Free includes 5
  million rows read and 100,000 rows written a day and 5 GB of storage; Workers Paid includes 25 billion read and
  50 million written a month. On Free nothing is ever billed: past a limit, queries fail until the next day. One
  ping = one upsert, about one row written, so the free tier holds up to ~100k pings a day. The table stays tiny:
  a day is at most a few dozen rows. One Users page load = one batch of 5 `SELECT`s over at most 92 days of rows.
- Workers itself: 100k requests/day on Free (shared with the crash Worker on the same account). Cron triggers: this
  one and the crash Worker's, of the 5 per account on Free. Rate-limiting bindings are free and "are not currently
  visible in the Cloudflare dashboard"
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
