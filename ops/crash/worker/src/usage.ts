// `GET /v1/usage?days=<n>` — the dashboard's Users page. The anonymous daily ping (`ops/usage/worker`) keeps one
// counter row per (UTC day, v, ch, arch) in the D1 database `wavee-usage`, table `usage_daily` (pings, w, m, n:
// ops/usage/worker/migrations/0001_usage_daily.sql). This Worker binds that database as `USAGE_DB` and sums the rows
// here; no API token is involved (ops/crash/README.md "Usage counts").
//
// The SQL is a fixed set of five statements, sent as one D1 batch. The only values that reach them are three
// "yyyy-MM-dd" cutoffs computed here from the clamped integer `days`, bound as parameters — never a string from the
// request.

import type { Env } from "./types.js";

const DAY_MS = 24 * 60 * 60 * 1000;
/** The usage Worker keeps 92 days of rows (ops/usage/worker RETENTION_DAYS); a longer range would only return empty days. */
export const USAGE_MAX_DAYS = 92;
const USAGE_DEFAULT_DAYS = 30;

export interface UsageDailyRow {
  day: string; // "yyyy-MM-dd" (UTC)
  channel: string;
  /** Installs that pinged that day: SUM(pings). */
  dau: number;
  /** Of those, first ping ever (n = 1). */
  newInstalls: number;
}

export interface UsageDailyVersionRow {
  day: string;
  version: string;
  dau: number;
}

export interface UsageDailyArchRow {
  day: string;
  arch: string;
  dau: number;
}

export interface UsageWeeklyRow {
  week: string; // Monday "yyyy-MM-dd" (UTC): ISO weeks
  channel: string;
  /** Pings with w = 1 that landed in that week: each install counts once per ISO week. */
  wau: number;
  newInstalls: number;
}

export interface UsageMonthlyRow {
  month: string; // "yyyy-MM"
  channel: string;
  /** Pings with m = 1 that landed in that month. */
  mau: number;
  newInstalls: number;
}

export interface UsageResult {
  days: number;
  /** Today's UTC date — the newest `daily` day is partial; the newest full day is the one before. */
  today: string;
  generatedAt: string;
  daily: UsageDailyRow[];
  dailyByVersion: UsageDailyVersionRow[];
  dailyByArch: UsageDailyArchRow[];
  /** From the Monday of the range's first day, and always including last week in full. */
  weekly: UsageWeeklyRow[];
  /** From the first month that starts inside the range, and always including last month in full. */
  monthly: UsageMonthlyRow[];
}

export function clampUsageDays(param: string | null): number {
  if (!param || !/^[0-9]{1,4}$/.test(param)) return USAGE_DEFAULT_DAYS;
  return Math.min(USAGE_MAX_DAYS, Math.max(1, Number(param)));
}

function isoDay(ms: number): string {
  return new Date(ms).toISOString().slice(0, 10);
}

function utcMidnight(ms: number): number {
  return Math.floor(ms / DAY_MS) * DAY_MS;
}

function mondayOf(dayMs: number): number {
  const dow = (new Date(dayMs).getUTCDay() + 6) % 7; // Monday = 0
  return dayMs - dow * DAY_MS;
}

function firstOfMonth(dayMs: number): number {
  const d = new Date(dayMs);
  return Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), 1);
}

/** The three cutoffs ("yyyy-MM-dd", inclusive) the statements filter on. */
export function usageCutoffs(days: number, nowMs: number): { daily: string; weekly: string; monthly: string } {
  const today = utcMidnight(nowMs);
  const first = today - (days - 1) * DAY_MS;
  const weekly = Math.min(mondayOf(first), mondayOf(today) - 7 * DAY_MS);
  // Whole months only: the first month that starts inside the range (a month that started before it may predate
  // the 92-day retention and come back as a stub), but always last month in full, for the MAU tile.
  const lastMonth = firstOfMonth(firstOfMonth(today) - DAY_MS);
  const firstWholeMonth = firstOfMonth(first) === first ? first : firstOfMonth(firstOfMonth(first) + 32 * DAY_MS);
  const monthly = Math.min(firstWholeMonth, lastMonth);
  return { daily: isoDay(first), weekly: isoDay(weekly), monthly: isoDay(monthly) };
}

/** The Monday of a "yyyy-MM-dd" day in SQLite: 'weekday 0' moves to that ISO week's Sunday (a Sunday stays). */
const WEEK = "date(day, 'weekday 0', '-6 days')";
const MONTH = "strftime('%Y-%m-01', day)";

function statements(db: D1Database, c: ReturnType<typeof usageCutoffs>): D1PreparedStatement[] {
  const q = (sql: string, since: string) => db.prepare(sql).bind(since);
  return [
    q("SELECT day AS t, ch, SUM(pings) AS dau, SUM(n) AS fresh FROM usage_daily WHERE day >= ?1 GROUP BY t, ch ORDER BY t", c.daily),
    q("SELECT day AS t, v, SUM(pings) AS dau FROM usage_daily WHERE day >= ?1 GROUP BY t, v ORDER BY t", c.daily),
    q("SELECT day AS t, arch, SUM(pings) AS dau FROM usage_daily WHERE day >= ?1 GROUP BY t, arch ORDER BY t", c.daily),
    q(`SELECT ${WEEK} AS t, ch, SUM(w) AS wau, SUM(n) AS fresh FROM usage_daily WHERE day >= ?1 GROUP BY t, ch ORDER BY t`, c.weekly),
    q(`SELECT ${MONTH} AS t, ch, SUM(m) AS mau, SUM(n) AS fresh FROM usage_daily WHERE day >= ?1 GROUP BY t, ch ORDER BY t`, c.monthly),
  ];
}

type Row = Record<string, unknown>;

/** A "yyyy-MM-dd" cell (or anything longer that starts with one) → "yyyy-MM-dd". */
function dayOf(cell: unknown): string {
  return String(cell ?? "").slice(0, 10);
}

/** A SUM cell → a whole count (null for an empty group → 0). */
function count(cell: unknown): number {
  const n = Number(cell);
  return Number.isFinite(n) ? Math.round(n) : 0;
}

export async function queryUsage(db: D1Database, days: number, nowMs: number): Promise<UsageResult> {
  const results = await db.batch<Row>(statements(db, usageCutoffs(days, nowMs)));
  const [daily, byVersion, byArch, weekly, monthly] = results.map((r) => r.results ?? []);
  return {
    days,
    today: isoDay(nowMs),
    generatedAt: new Date(nowMs).toISOString(),
    daily: daily!.map((r) => ({ day: dayOf(r.t), channel: String(r.ch), dau: count(r.dau), newInstalls: count(r.fresh) })),
    dailyByVersion: byVersion!.map((r) => ({ day: dayOf(r.t), version: String(r.v), dau: count(r.dau) })),
    dailyByArch: byArch!.map((r) => ({ day: dayOf(r.t), arch: String(r.arch), dau: count(r.dau) })),
    weekly: weekly!.map((r) => ({ week: dayOf(r.t), channel: String(r.ch), wau: count(r.wau), newInstalls: count(r.fresh) })),
    monthly: monthly!.map((r) => ({
      month: dayOf(r.t).slice(0, 7),
      channel: String(r.ch),
      mau: count(r.mau),
      newInstalls: count(r.fresh),
    })),
  };
}
