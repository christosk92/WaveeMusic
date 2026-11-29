-- The usage count's only table (ops/usage/README.md "What it stores"). Applied with
--   npx wrangler d1 migrations apply wavee-usage --remote
-- from ops/usage/worker; wrangler tracks applied migrations in d1_migrations.
--
-- One row per (UTC arrival day, version, channel, architecture): counters, never a request. Each accepted ping adds 1
-- to `pings` and its 0/1 flags to `w`, `m` and `n` (src/index.ts, INSERT … ON CONFLICT DO UPDATE). There is no time
-- of day, no IP, no header, no body, no id: a row holds exactly what the dashboard sums. The daily cron deletes rows
-- older than 92 days (src/index.ts `purge`).

CREATE TABLE usage_daily (
  day   TEXT    NOT NULL,           -- "yyyy-MM-dd", the UTC day the ping arrived
  v     TEXT    NOT NULL,           -- app version, MAJOR.MINOR.PATCH
  ch    TEXT    NOT NULL,           -- store | github | zip
  arch  TEXT    NOT NULL,           -- x64 | arm64
  pings INTEGER NOT NULL DEFAULT 0, -- accepted pings that day: daily active installs
  w     INTEGER NOT NULL DEFAULT 0, -- of those, first of the ISO week (w = 1)
  m     INTEGER NOT NULL DEFAULT 0, -- of those, first of the calendar month (m = 1)
  n     INTEGER NOT NULL DEFAULT 0, -- of those, first ever: new installs (n = 1)
  PRIMARY KEY (day, v, ch, arch)
) WITHOUT ROWID;
