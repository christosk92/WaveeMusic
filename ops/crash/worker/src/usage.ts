// `GET /v1/usage?days=<n>` — the dashboard's Users page. The anonymous daily ping (`ops/usage/worker`) lands in
// the Workers Analytics Engine dataset `wavee_usage` (blobs [ch, v, arch], doubles [1, w, m, n]); this reads it
// back through the Analytics Engine SQL API, server side, with the `USAGE_SQL_TOKEN` secret (an API token with
// "Account Analytics: Read" — ops/crash/README.md "Usage counts"). The token never reaches the browser.
//
// The SQL is a fixed set of five statements. The only values spliced into it are the dataset name from
// wrangler.toml [vars] (checked against an identifier pattern) and Unix-second cutoffs computed here from the
// clamped integer `days` — never a string from the request.

import type { Env } from "./types.js";

const DAY_MS = 24 * 60 * 60 * 1000;
/** Analytics Engine keeps three months; a longer range would only return empty days. */
export const USAGE_MAX_DAYS = 92;
const USAGE_DEFAULT_DAYS = 30;
const DATASET_NAME = /^[A-Za-z_][A-Za-z0-9_]{0,63}$/;

export interface UsageDailyRow {
  day: string; // "yyyy-MM-dd" (UTC)
  channel: string;
  /** Installs that pinged that day: SUM(_sample_interval * double1). */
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
  week: string; // Monday "yyyy-MM-dd" (UTC) — Analytics Engine's toStartOfWeek starts weeks on Monday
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

/** The three cutoffs (Unix seconds) the statements filter on. */
export function usageCutoffs(days: number, nowMs: number): { daily: number; weekly: number; monthly: number } {
  const today = utcMidnight(nowMs);
  const first = today - (days - 1) * DAY_MS;
  const weekly = Math.min(mondayOf(first), mondayOf(today) - 7 * DAY_MS);
  // Whole months only: the first month that starts inside the range (a month that started before it may predate
  // Analytics Engine's retention and come back as a stub), but always last month in full, for the MAU tile.
  const lastMonth = firstOfMonth(firstOfMonth(today) - DAY_MS);
  const firstWholeMonth = firstOfMonth(first) === first ? first : firstOfMonth(firstOfMonth(first) + 32 * DAY_MS);
  const monthly = Math.min(firstWholeMonth, lastMonth);
  return { daily: first / 1000, weekly: weekly / 1000, monthly: monthly / 1000 };
}

function statements(dataset: string, c: ReturnType<typeof usageCutoffs>): string[] {
  const from = (since: number) => `FROM ${dataset} WHERE timestamp >= toDateTime(${since})`;
  return [
    `SELECT toStartOfDay(timestamp) AS t, blob1 AS ch, SUM(_sample_interval * double1) AS dau, ` +
      `SUM(_sample_interval * double4) AS fresh ${from(c.daily)} GROUP BY t, ch ORDER BY t FORMAT JSON`,
    `SELECT toStartOfDay(timestamp) AS t, blob2 AS v, SUM(_sample_interval * double1) AS dau ` +
      `${from(c.daily)} GROUP BY t, v ORDER BY t FORMAT JSON`,
    `SELECT toStartOfDay(timestamp) AS t, blob3 AS arch, SUM(_sample_interval * double1) AS dau ` +
      `${from(c.daily)} GROUP BY t, arch ORDER BY t FORMAT JSON`,
    `SELECT toStartOfWeek(timestamp) AS t, blob1 AS ch, SUM(_sample_interval * double2) AS wau, ` +
      `SUM(_sample_interval * double4) AS fresh ${from(c.weekly)} GROUP BY t, ch ORDER BY t FORMAT JSON`,
    `SELECT toStartOfMonth(timestamp) AS t, blob1 AS ch, SUM(_sample_interval * double3) AS mau, ` +
      `SUM(_sample_interval * double4) AS fresh ${from(c.monthly)} GROUP BY t, ch ORDER BY t FORMAT JSON`,
  ];
}

type Row = Record<string, unknown>;

export class UsageQueryError extends Error {
  constructor(public readonly status: number) {
    super(`analytics engine sql ${status}`);
  }
}

async function runSql(env: Env, token: string, sql: string): Promise<Row[]> {
  const res = await fetch(
    `https://api.cloudflare.com/client/v4/accounts/${encodeURIComponent(env.CF_ACCOUNT_ID)}/analytics_engine/sql`,
    { method: "POST", headers: { Authorization: `Bearer ${token}` }, body: sql },
  );
  if (!res.ok) throw new UsageQueryError(res.status);
  const body = (await res.json()) as { data?: unknown };
  return Array.isArray(body.data) ? (body.data as Row[]) : [];
}

/** A DateTime cell ("2026-11-01 00:00:00", or ISO) → "2026-11-01". */
function dayOf(cell: unknown): string {
  return String(cell ?? "").slice(0, 10);
}

/** Sums of `_sample_interval * double` are floats (and a 64-bit integer may arrive quoted): round to a count. */
function count(cell: unknown): number {
  const n = Number(cell);
  return Number.isFinite(n) ? Math.round(n) : 0;
}

export async function queryUsage(env: Env, token: string, days: number, nowMs: number): Promise<UsageResult> {
  const dataset = env.USAGE_DATASET;
  if (!DATASET_NAME.test(dataset)) throw new UsageQueryError(500);
  const [daily, byVersion, byArch, weekly, monthly] = await Promise.all(
    statements(dataset, usageCutoffs(days, nowMs)).map((sql) => runSql(env, token, sql)),
  );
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
