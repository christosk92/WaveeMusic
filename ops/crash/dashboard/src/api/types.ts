// Wire shapes exactly as `ops/crash/worker` returns them (snake_case D1 rows verbatim; see
// worker/src/types.ts + worker/src/store.ts + worker/src/index.ts). App* types below are the
// camelCase shapes the dashboard's components consume; `mapping.ts` converts one to the other.

export const KINDS = ["Managed", "Native", "Hang", "ExitCode", "UncleanExit"] as const;
export type Kind = (typeof KINDS)[number];

/** Optional client diagnostic facts from the report's R2 summary. */
export interface CollectionFacts {
  parentPid: number | null;
  reporterPid: number | null;
  localDumpCreated: boolean | null;
  localDumpBytes: number | null;
  /** Client claim; WireReportRow.has_dump alone determines download availability. */
  dumpIncluded: boolean | null;
  dumpOmissionReason: "consent" | "missing" | "read-failed" | "size-cap" | null;
}

export interface WireFrame {
  rva: number;
  offset: number;
  name: string | null;
}

export interface WireDayBucket {
  day: string; // "yyyy-MM-dd"
  crash: number;
  hang: number;
  closed: number;
}

export interface WireStats {
  reports: number;
  openIssues: number;
  installs: number;
  hangs: number;
  native: number;
  perDay: WireDayBucket[];
  perKind: Record<string, number>;
}

/** `issues` row. The fields after `github_issue` came with the Worker's retention/alerts/grouping-v2
 *  migration; they are optional here so a row from before it (or a fixture without them) still maps. */
export interface WireIssueRow {
  fingerprint: string;
  title: string;
  kind: string;
  first_seen: string;
  last_seen: string;
  count: number;
  installs: number;
  versions_json: string;
  /** `open` | `resolved` | `ignored` — a regression reopens to `open` and sets `regressed_at`. */
  status: string;
  github_issue: number | null;
  regressed_at?: string | null;
  regressions?: number;
  resolved_at?: string | null;
  /** The newest semver seen when the issue was resolved; only a report from a newer one reopens it. */
  resolved_version?: string | null;
  /** The newest report's frames, kept on the issue so the stack outlives the 90-day report purge. */
  last_frames_json?: string | null;
  fp_version?: number;
}

export interface WireReportRow {
  id: string;
  install_id: string;
  session_id: string;
  kind: string;
  quad: string;
  semver: string;
  commit_sha: string;
  channel: string;
  arch: string;
  os_build: string;
  gpu: string;
  gpu_tier: string;
  software_adapter: number;
  packaged: number;
  locale: string;
  uptime_ms: number;
  before_first_frame: number;
  last_route: string;
  exception_type: string;
  exception_message: string;
  exit_code: number;
  /** Server-derived from the uploaded dump part, never the client's own claim. */
  has_dump: number;
  dump_bytes: number;
  frames_json: string;
  fingerprint: string;
  received_at: string;
  debug_id: string | null;
  // Native fault facts + grouping version (optional: rows from before the migration lack them).
  /** NTSTATUS as an unsigned 32-bit integer (0xC0000005 = 3221225477); 0 when not a native fault. */
  exception_code?: number;
  /** Faulting module's lower-case base name (`nvwgf2umx.dll`); "" when unknown. */
  fault_module?: string;
  fault_offset?: number;
  fp_version?: number;
  /** Included on report detail; absent on list rows and older Workers. */
  collection?: CollectionFacts;
}

export interface WireOccurrenceRow {
  id: string;
  received_at: string;
  arch: string;
  gpu: string;
  has_dump: number;
  dump_bytes: number;
}

export interface WireSparklineDay {
  day: string;
  count: number;
}

export interface WireBreakdownEntry {
  label: string;
  count: number;
}

export interface WireIssueBreakdowns {
  version: WireBreakdownEntry[];
  arch: WireBreakdownEntry[];
  gpu_tier: WireBreakdownEntry[];
}

export interface WireVersionCount {
  semver: string;
  quad: string;
  arch: string;
  kind: string;
  count: number;
}

export interface WireSymbolRow {
  quad: string;
  arch: string;
  debug_id: string | null;
  uploaded_at: string | null;
  entries: number | null;
}

export interface WireThisInstall {
  reports_30d: number;
  first_seen_quad: string | null;
}

// ── /v1/issues, /v1/issues/:fp ──────────────────────────────────────────────────────────────────────

export interface WireIssuesListResponse {
  issues: WireIssueRow[];
}

export interface WireIssueDetailResponse {
  issue: WireIssueRow;
  reports: WireReportRow[];
  frames: WireFrame[] | null;
  occurrences: WireOccurrenceRow[];
  sparkline14d: WireSparklineDay[];
  breakdowns: WireIssueBreakdowns;
}

// ── /v1/reports, /v1/reports/:id ────────────────────────────────────────────────────────────────────

export interface WireReportsPageResponse {
  reports: WireReportRow[];
  nextCursor: string | null;
}

export interface WireReportDetailResponse {
  report: WireReportRow;
  this_install: WireThisInstall;
}

export interface WireVersionsResponse {
  versions: WireVersionCount[];
}

export interface WireSymbolsResponse {
  symbols: WireSymbolRow[];
}

// ── DELETE /v1/reports/:id, POST /v1/retention/run ──────────────────────────────────────────────────

export interface WireDeleteReportResponse {
  deleted: number;
  /** The issue the report belonged to — recomputed (or deleted, when this was its last report). */
  fingerprint: string;
}

export interface WireRetentionRunResponse {
  deleted: number;
  batches: number;
  /** The run hit its batch cap with expired reports left; the next run (or the daily cron) continues. */
  more: boolean;
}

// ── App (camelCase) shapes used inside the dashboard's components ─────────────────────────────────────

export interface AppFrame {
  rva: number;
  offset: number;
  name: string | null;
}

export interface AppDayBucket {
  day: string;
  crash: number;
  hang: number;
  closed: number;
}

export interface AppStats {
  reports: number;
  openIssues: number;
  installs: number;
  hangs: number;
  native: number;
  perDay: AppDayBucket[];
  perKind: Record<string, number>;
}

export interface AppIssue {
  fingerprint: string;
  title: string;
  kind: string;
  firstSeen: string;
  lastSeen: string;
  count: number;
  installs: number;
  versions: Record<string, number>;
  status: string;
  githubIssue: number | null;
  /** When a report from a newer semver than `resolvedVersion` reopened it (status is `open` again). */
  regressedAt: string | null;
  regressions: number;
  resolvedAt: string | null;
  /** "Resolved in ≤ this version"; null when never resolved or resolved before any version was recorded. */
  resolvedVersion: string | null;
  /** The stack kept on the issue itself — what the Stack tab shows once every report has been purged. */
  lastFrames: AppFrame[] | null;
  fpVersion: number;
}

export interface AppReport {
  id: string;
  installId: string;
  sessionId: string;
  kind: string;
  quad: string;
  semver: string;
  commitSha: string;
  channel: string;
  arch: string;
  osBuild: string;
  gpu: string;
  gpuTier: string;
  softwareAdapter: boolean;
  packaged: boolean;
  locale: string;
  uptimeMs: number;
  beforeFirstFrame: boolean;
  lastRoute: string;
  exceptionType: string;
  exceptionMessage: string;
  exitCode: number;
  hasDump: boolean;
  dumpBytes: number;
  frames: AppFrame[];
  fingerprint: string;
  receivedAt: string;
  debugId: string | null;
  exceptionCode: number;
  faultModule: string;
  faultOffset: number;
  fpVersion: number;
  collection?: CollectionFacts;
}

export interface AppOccurrence {
  id: string;
  receivedAt: string;
  arch: string;
  gpu: string;
  hasDump: boolean;
  dumpBytes: number;
}

export interface AppSparklineDay {
  day: string;
  count: number;
}

export interface AppBreakdownEntry {
  label: string;
  count: number;
}

export interface AppIssueBreakdowns {
  version: AppBreakdownEntry[];
  arch: AppBreakdownEntry[];
  gpuTier: AppBreakdownEntry[];
}

export interface AppIssueDetail {
  issue: AppIssue;
  reports: AppReport[];
  frames: AppFrame[] | null;
  occurrences: AppOccurrence[];
  sparkline14d: AppSparklineDay[];
  breakdowns: AppIssueBreakdowns;
}

export interface AppVersionCount {
  semver: string;
  quad: string;
  arch: string;
  kind: string;
  count: number;
}

export interface AppSymbol {
  quad: string;
  arch: string;
  debugId: string | null;
  uploadedAt: string | null;
  entries: number | null;
}

export interface AppThisInstall {
  reports30d: number;
  firstSeenQuad: string | null;
}

export interface AppReportDetail {
  report: AppReport;
  thisInstall: AppThisInstall;
}

export interface AppReportsPage {
  reports: AppReport[];
  nextCursor: string | null;
}

export interface AppDeleteReportResult {
  deleted: number;
  fingerprint: string;
}

export interface AppRetentionResult {
  deleted: number;
  batches: number;
  more: boolean;
}

/** The plain-text parts `GET /v1/reports/:id/:part` serves that the dashboard renders. */
export type ReportPart = "report" | "tail";

// ── Filters (query params the hooks build) ─────────────────────────────────────────────────────────

export interface IssuesFilter {
  since?: string;
  version?: string;
  status?: string;
  [key: string]: string | number | undefined;
}

export interface ReportsFilter {
  since?: string;
  kind?: string;
  quad?: string;
  q?: string;
  limit?: number;
  cursor?: string;
  [key: string]: string | number | undefined;
}

export interface IssuePatch {
  status?: string;
  githubIssue?: number;
}

// ── GET /v1/usage?days=<n> (the Users page; worker/src/usage.ts) ────────────────────────────────────
// The anonymous daily ping's D1 counter rows (`usage_daily`), summed per day / ISO week / month. Every date is UTC.

export interface WireUsageDailyRow {
  day: string; // "yyyy-MM-dd"
  channel: string;
  dau: number;
  newInstalls: number;
}

export interface WireUsageDailyVersionRow {
  day: string;
  version: string;
  dau: number;
}

export interface WireUsageDailyArchRow {
  day: string;
  arch: string;
  dau: number;
}

export interface WireUsageWeeklyRow {
  week: string; // the Monday, "yyyy-MM-dd"
  channel: string;
  /** Pings with w = 1 that landed in that week — each install once per ISO week. */
  wau: number;
  newInstalls: number;
}

export interface WireUsageMonthlyRow {
  month: string; // "yyyy-MM"
  channel: string;
  /** Pings with m = 1 that landed in that month. */
  mau: number;
  newInstalls: number;
}

export interface WireUsage {
  days: number;
  /** Today's UTC date: the newest day, week and month are partial. */
  today: string;
  generatedAt: string;
  daily: WireUsageDailyRow[];
  dailyByVersion: WireUsageDailyVersionRow[];
  dailyByArch: WireUsageDailyArchRow[];
  weekly: WireUsageWeeklyRow[];
  monthly: WireUsageMonthlyRow[];
}

export const USAGE_CHANNELS = ["store", "github", "zip"] as const;
export type UsageChannel = (typeof USAGE_CHANNELS)[number];

export type ChannelCounts = Record<UsageChannel, number>;

/** One bucket (a day, an ISO week or a month), split by channel. */
export interface AppUsageBucket {
  key: string;
  byChannel: ChannelCounts;
  total: number;
  newByChannel: ChannelCounts;
  newInstalls: number;
}

/** One day split by an open-ended dimension (version, arch). */
export interface AppUsageSplitDay {
  day: string;
  counts: Record<string, number>;
}

export interface AppUsageShare {
  label: string;
  count: number;
  /** 0–100, of the latest full day's total. */
  share: number;
}

export interface AppUsage {
  days: number;
  today: string;
  /** Every day of the range, oldest first, missing days as zeros; the last one is today (partial). */
  daily: AppUsageBucket[];
  /** ISO weeks (Monday keys) from the range's first week (and at least last week), the current partial one last. */
  weekly: AppUsageBucket[];
  /** Months ("yyyy-MM") from the first one that starts inside the range (and at least last month), the current
   *  partial one last. */
  monthly: AppUsageBucket[];
  /** Versions newest first (semver order). */
  versions: string[];
  dailyByVersion: AppUsageSplitDay[];
  dailyByArch: AppUsageSplitDay[];
  /** The newest full UTC day (yesterday). */
  latestFullDay: string;
  dau: number;
  /** The same weekday one week earlier, for the delta. */
  dauWeekBefore: number;
  wauThisWeek: number;
  wauLastWeek: number;
  mauThisMonth: number;
  mauLastMonth: number;
  newInRange: number;
  /** Shares of the latest full day. */
  byChannel: AppUsageShare[];
  byVersion: AppUsageShare[];
  byArch: AppUsageShare[];
}
