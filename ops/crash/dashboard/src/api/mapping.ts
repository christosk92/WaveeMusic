import { USAGE_CHANNELS } from "./types";
import type {
  AppUsage,
  AppUsageBucket,
  AppUsageShare,
  AppUsageSplitDay,
  ChannelCounts,
  UsageChannel,
  WireUsage,
  AppBreakdownEntry,
  AppDeleteReportResult,
  AppFrame,
  AppIssue,
  AppIssueBreakdowns,
  AppIssueDetail,
  AppOccurrence,
  AppReport,
  AppReportDetail,
  AppReportsPage,
  AppRetentionResult,
  AppSparklineDay,
  AppStats,
  AppSymbol,
  AppThisInstall,
  AppVersionCount,
  WireBreakdownEntry,
  WireDeleteReportResponse,
  WireFrame,
  WireIssueBreakdowns,
  WireIssueDetailResponse,
  WireIssueRow,
  WireOccurrenceRow,
  WireReportDetailResponse,
  WireReportRow,
  WireReportsPageResponse,
  WireRetentionRunResponse,
  WireSparklineDay,
  WireStats,
  WireSymbolRow,
  WireThisInstall,
  WireVersionCount,
} from "./types";

function bool(n: number): boolean {
  return n !== 0;
}

/** A `*_json` frames column: an array of frames, or null when absent/empty-string/malformed. */
function parseFramesJson(json: string | null | undefined): AppFrame[] | null {
  if (!json) return null;
  try {
    const parsed = JSON.parse(json) as unknown;
    return Array.isArray(parsed) ? (parsed as WireFrame[]).map(mapFrame) : null;
  } catch {
    return null;
  }
}

function parseVersionsJson(json: string): Record<string, number> {
  try {
    const parsed = JSON.parse(json) as unknown;
    if (parsed && typeof parsed === "object") return parsed as Record<string, number>;
    return {};
  } catch {
    return {};
  }
}

export function mapFrame(w: WireFrame): AppFrame {
  return { rva: w.rva, offset: w.offset, name: w.name };
}

export function mapStats(w: WireStats): AppStats {
  return {
    reports: w.reports,
    openIssues: w.openIssues,
    installs: w.installs,
    hangs: w.hangs,
    native: w.native,
    perDay: w.perDay.map((d) => ({ day: d.day, crash: d.crash, hang: d.hang, closed: d.closed })),
    perKind: w.perKind,
  };
}

export function mapIssue(w: WireIssueRow): AppIssue {
  return {
    fingerprint: w.fingerprint,
    title: w.title,
    kind: w.kind,
    firstSeen: w.first_seen,
    lastSeen: w.last_seen,
    count: w.count,
    installs: w.installs,
    versions: parseVersionsJson(w.versions_json),
    status: w.status,
    githubIssue: w.github_issue,
    regressedAt: w.regressed_at ?? null,
    regressions: w.regressions ?? 0,
    resolvedAt: w.resolved_at ?? null,
    // The Worker's `maxSemver` yields "" when no version was recorded — same meaning as null here.
    resolvedVersion: w.resolved_version || null,
    lastFrames: parseFramesJson(w.last_frames_json),
    fpVersion: w.fp_version ?? 1,
  };
}

export function mapReport(w: WireReportRow): AppReport {
  const frames = parseFramesJson(w.frames_json) ?? [];
  return {
    id: w.id,
    installId: w.install_id,
    sessionId: w.session_id,
    kind: w.kind,
    quad: w.quad,
    semver: w.semver,
    commitSha: w.commit_sha,
    channel: w.channel,
    arch: w.arch,
    osBuild: w.os_build,
    gpu: w.gpu,
    gpuTier: w.gpu_tier,
    softwareAdapter: bool(w.software_adapter),
    packaged: bool(w.packaged),
    locale: w.locale,
    uptimeMs: w.uptime_ms,
    beforeFirstFrame: bool(w.before_first_frame),
    lastRoute: w.last_route,
    exceptionType: w.exception_type,
    exceptionMessage: w.exception_message,
    exitCode: w.exit_code,
    hasDump: bool(w.has_dump),
    dumpBytes: w.dump_bytes,
    frames,
    fingerprint: w.fingerprint,
    receivedAt: w.received_at,
    debugId: w.debug_id,
    exceptionCode: w.exception_code ?? 0,
    faultModule: w.fault_module ?? "",
    faultOffset: w.fault_offset ?? 0,
    fpVersion: w.fp_version ?? 1,
    collection: w.collection,
  };
}

export function mapOccurrence(w: WireOccurrenceRow): AppOccurrence {
  return {
    id: w.id,
    receivedAt: w.received_at,
    arch: w.arch,
    gpu: w.gpu,
    hasDump: bool(w.has_dump),
    dumpBytes: w.dump_bytes,
  };
}

export function mapSparklineDay(w: WireSparklineDay): AppSparklineDay {
  return { day: w.day, count: w.count };
}

function mapBreakdownEntry(w: WireBreakdownEntry): AppBreakdownEntry {
  return { label: w.label, count: w.count };
}

export function mapBreakdowns(w: WireIssueBreakdowns): AppIssueBreakdowns {
  return {
    version: w.version.map(mapBreakdownEntry),
    arch: w.arch.map(mapBreakdownEntry),
    gpuTier: w.gpu_tier.map(mapBreakdownEntry),
  };
}

export function mapIssueDetail(w: WireIssueDetailResponse): AppIssueDetail {
  return {
    issue: mapIssue(w.issue),
    reports: w.reports.map(mapReport),
    frames: w.frames ? w.frames.map(mapFrame) : null,
    occurrences: w.occurrences.map(mapOccurrence),
    sparkline14d: w.sparkline14d.map(mapSparklineDay),
    breakdowns: mapBreakdowns(w.breakdowns),
  };
}

export function mapVersionCount(w: WireVersionCount): AppVersionCount {
  return { semver: w.semver, quad: w.quad, arch: w.arch, kind: w.kind, count: w.count };
}

export function mapSymbol(w: WireSymbolRow): AppSymbol {
  return { quad: w.quad, arch: w.arch, debugId: w.debug_id, uploadedAt: w.uploaded_at, entries: w.entries };
}

export function mapThisInstall(w: WireThisInstall): AppThisInstall {
  return { reports30d: w.reports_30d, firstSeenQuad: w.first_seen_quad };
}

export function mapReportDetail(w: WireReportDetailResponse): AppReportDetail {
  return { report: mapReport(w.report), thisInstall: mapThisInstall(w.this_install) };
}

export function mapReportsPage(w: WireReportsPageResponse): AppReportsPage {
  return { reports: w.reports.map(mapReport), nextCursor: w.nextCursor };
}

export function mapDeleteReportResult(w: WireDeleteReportResponse): AppDeleteReportResult {
  return { deleted: w.deleted, fingerprint: w.fingerprint };
}

export function mapRetentionResult(w: WireRetentionRunResponse): AppRetentionResult {
  return { deleted: w.deleted, batches: w.batches, more: w.more };
}

// ── GET /v1/usage ────────────────────────────────────────────────────────────────────────────────────

const DAY_MS = 24 * 60 * 60 * 1000;

function zeroChannels(): ChannelCounts {
  return { store: 0, github: 0, zip: 0 };
}

function isUsageChannel(c: string): c is UsageChannel {
  return (USAGE_CHANNELS as readonly string[]).includes(c);
}

function dayMs(day: string): number {
  return Date.parse(`${day}T00:00:00Z`);
}

function isoDay(ms: number): string {
  return new Date(ms).toISOString().slice(0, 10);
}

/** The Monday (UTC) of a "yyyy-MM-dd" day — Analytics Engine's `toStartOfWeek` also starts weeks on Monday. */
export function mondayOf(day: string): string {
  const ms = dayMs(day);
  return isoDay(ms - ((new Date(ms).getUTCDay() + 6) % 7) * DAY_MS);
}

function prevMonth(month: string): string {
  const [y, m] = month.split("-").map(Number) as [number, number];
  return m === 1 ? `${y - 1}-12` : `${y}-${String(m - 1).padStart(2, "0")}`;
}

function nextMonth(month: string): string {
  const [y, m] = month.split("-").map(Number) as [number, number];
  return m === 12 ? `${y + 1}-01` : `${y}-${String(m + 1).padStart(2, "0")}`;
}

/** Digits-only semver ("0.3.12") — newest first. */
export function compareSemverDesc(a: string, b: string): number {
  const pa = a.split(".").map(Number);
  const pb = b.split(".").map(Number);
  for (let i = 0; i < 3; i++) {
    const d = (pb[i] ?? 0) - (pa[i] ?? 0);
    if (d !== 0) return d;
  }
  return a < b ? 1 : a > b ? -1 : 0;
}

function emptyBucket(key: string): AppUsageBucket {
  return { key, byChannel: zeroChannels(), total: 0, newByChannel: zeroChannels(), newInstalls: 0 };
}

/** One bucket per key from `first` to `last` (inclusive, stepping with `next`), filled from the rows. */
function bucketsOf<R extends { channel: string; newInstalls: number }>(
  rows: R[],
  keyOf: (r: R) => string,
  valueOf: (r: R) => number,
  first: string,
  last: string,
  next: (key: string) => string,
): AppUsageBucket[] {
  const map = new Map<string, AppUsageBucket>();
  for (let k = first, guard = 0; k <= last && guard < 400; k = next(k), guard++) map.set(k, emptyBucket(k));
  for (const r of rows) {
    const b = map.get(keyOf(r));
    if (!b || !isUsageChannel(r.channel)) continue;
    const v = valueOf(r);
    b.byChannel[r.channel] += v;
    b.total += v;
    b.newByChannel[r.channel] += r.newInstalls;
    b.newInstalls += r.newInstalls;
  }
  return [...map.values()];
}

function splitDays<R extends { day: string; dau: number }>(
  rows: R[],
  labelOf: (r: R) => string,
  days: string[],
): AppUsageSplitDay[] {
  const map = new Map<string, AppUsageSplitDay>(days.map((d) => [d, { day: d, counts: {} }]));
  for (const r of rows) {
    const entry = map.get(r.day);
    if (!entry) continue;
    const label = labelOf(r);
    entry.counts[label] = (entry.counts[label] ?? 0) + r.dau;
  }
  return [...map.values()];
}

function shares(counts: Record<string, number>, order: (a: string, b: string) => number): AppUsageShare[] {
  const total = Object.values(counts).reduce((a, b) => a + b, 0);
  return Object.entries(counts)
    .filter(([, n]) => n > 0)
    .sort(([a], [b]) => order(a, b))
    .map(([label, count]) => ({ label, count, share: total > 0 ? Math.round((count / total) * 1000) / 10 : 0 }));
}

/** The Worker's flat rows → one bucket per day/week/month over the whole range (missing ones as zeros), plus the
 *  numbers the stat tiles show. "Latest full day" is yesterday (UTC): today's bucket is still filling. */
export function mapUsage(w: WireUsage): AppUsage {
  const todayMs = dayMs(w.today);
  const firstMs = todayMs - (w.days - 1) * DAY_MS;
  const dayKeys = Array.from({ length: w.days }, (_, i) => isoDay(firstMs + i * DAY_MS));
  const firstDay = dayKeys[0] ?? w.today;
  const latestFullDay = isoDay(todayMs - DAY_MS);
  const weekBefore = isoDay(todayMs - 8 * DAY_MS);

  const daily = bucketsOf(w.daily, (r) => r.day, (r) => r.dau, firstDay, w.today, (k) => isoDay(dayMs(k) + DAY_MS));
  const thisWeek = mondayOf(w.today);
  const lastWeek = isoDay(dayMs(thisWeek) - 7 * DAY_MS);
  const firstWeek = [mondayOf(firstDay), lastWeek].sort()[0]!;
  const weekly = bucketsOf(w.weekly, (r) => r.week, (r) => r.wau, firstWeek, thisWeek, (k) => isoDay(dayMs(k) + 7 * DAY_MS));
  const thisMonth = w.today.slice(0, 7);
  const lastMonth = prevMonth(thisMonth);
  // The Worker's rule (usage.ts `usageCutoffs`): the first month that starts inside the range, or last month.
  const firstWholeMonth = firstDay.endsWith("-01") ? firstDay.slice(0, 7) : nextMonth(firstDay.slice(0, 7));
  const firstMonth = [firstWholeMonth, lastMonth].sort()[0]!;
  const monthly = bucketsOf(w.monthly, (r) => r.month, (r) => r.mau, firstMonth, thisMonth, nextMonth);

  const dailyByVersion = splitDays(w.dailyByVersion, (r) => r.version, dayKeys);
  const dailyByArch = splitDays(w.dailyByArch, (r) => r.arch, dayKeys);
  const versions = [...new Set(w.dailyByVersion.map((r) => r.version))].sort(compareSemverDesc);

  const day = (key: string) => daily.find((b) => b.key === key);
  const latest = day(latestFullDay) ?? emptyBucket(latestFullDay);
  const latestVersions = dailyByVersion.find((d) => d.day === latestFullDay)?.counts ?? {};
  const latestArch = dailyByArch.find((d) => d.day === latestFullDay)?.counts ?? {};
  const channelOrder = (a: string, b: string) =>
    USAGE_CHANNELS.indexOf(a as UsageChannel) - USAGE_CHANNELS.indexOf(b as UsageChannel);

  return {
    days: w.days,
    today: w.today,
    daily,
    weekly,
    monthly,
    versions,
    dailyByVersion,
    dailyByArch,
    latestFullDay,
    dau: latest.total,
    dauWeekBefore: day(weekBefore)?.total ?? 0,
    wauThisWeek: weekly.find((b) => b.key === thisWeek)?.total ?? 0,
    wauLastWeek: weekly.find((b) => b.key === lastWeek)?.total ?? 0,
    mauThisMonth: monthly.find((b) => b.key === thisMonth)?.total ?? 0,
    mauLastMonth: monthly.find((b) => b.key === lastMonth)?.total ?? 0,
    newInRange: daily.reduce((n, b) => n + b.newInstalls, 0),
    byChannel: shares(latest.byChannel, channelOrder),
    byVersion: shares(latestVersions, compareSemverDesc),
    byArch: shares(latestArch, (a, b) => (a < b ? 1 : a > b ? -1 : 0)),
  };
}
