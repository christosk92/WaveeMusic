import { ApiError } from "./client";
import type {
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
  AppVersionCount,
  IssuesFilter,
  Kind,
  ReportPart,
  ReportsFilter,
  WireUsage,
} from "./types";

// ── Mock-mode switches (plan §4 `api/mock.ts`) ──────────────────────────────────────────────────────
// `VITE_MOCK=1` turns mock mode on. `VITE_MOCK_STATE=loading|empty|error|refetching` forces a state so
// every state is reviewable without a real backend; `?mockState=` in the URL overrides it for one page
// load (this is what `shots/take.mjs` uses to capture all states from a single running server).
// `VITE_MOCK_DELAY` (ms) adds latency for realism; also overridable with `?mockDelay=`.
//
// `refetching` is not a data shape — it's a *timing* state (plan: skeleton only on the very first load;
// a later refetch keeps the current content and shows `PageHeader`'s pinned `ProgressBar` instead). It
// resolves data normally but also makes `hooks.ts` set a short `refetchInterval`, so react-query cycles
// between "has data" and "isFetching" the whole time the page is open — `shots/take.mjs` waits for the
// `ProgressBar` to appear rather than racing a fixed delay.

export type MockState = "loading" | "empty" | "error" | "refetching" | null;

const MOCK_STATES: readonly MockState[] = ["loading", "empty", "error", "refetching"];

function readParam(name: string): string | null {
  if (typeof window === "undefined") return null;
  return new URLSearchParams(window.location.search).get(name);
}

export function isMockEnabled(): boolean {
  return import.meta.env.VITE_MOCK === "1" || import.meta.env.VITE_MOCK === "true";
}

export function getMockState(): MockState {
  const fromUrl = readParam("mockState");
  if (MOCK_STATES.includes(fromUrl as MockState)) return fromUrl as MockState;
  const fromEnv = import.meta.env.VITE_MOCK_STATE as string | undefined;
  if (MOCK_STATES.includes(fromEnv as MockState)) return fromEnv as MockState;
  return null;
}

/** `hooks.ts`'s cue to poll in the background so `refetching` has something to demonstrate — a fixed,
 *  fairly quick interval so `shots/take.mjs` never waits long for the `ProgressBar` to appear. */
export const MOCK_REFETCH_INTERVAL_MS = 900;

function getMockDelay(): number {
  const fromUrl = readParam("mockDelay");
  if (fromUrl && Number.isFinite(Number(fromUrl))) return Number(fromUrl);
  const fromEnv = import.meta.env.VITE_MOCK_DELAY as string | undefined;
  if (fromEnv && Number.isFinite(Number(fromEnv))) return Number(fromEnv);
  return 250;
}

function delay(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

/** Every mock endpoint funnels through this: `loading` never resolves, `error` rejects after the
 *  delay, `empty` resolves with the caller's zero-row variant, otherwise the real generated data. */
async function mockResult<T>(normal: () => T, empty: () => T): Promise<T> {
  const state = getMockState();
  if (state === "loading") return new Promise<T>(() => {});
  await delay(getMockDelay());
  if (state === "error") throw new Error("The crash service could not be reached. Check your connection and retry.");
  if (state === "empty") return empty();
  return normal();
}

// ── Deterministic seeded generator ──────────────────────────────────────────────────────────────────

function mulberry32(seed: number): () => number {
  let s = seed;
  return function next() {
    s |= 0;
    s = (s + 0x6d2b79f5) | 0;
    let t = Math.imul(s ^ (s >>> 15), 1 | s);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const rng = mulberry32(0xc0ffee);

function pick<T>(arr: readonly T[]): T {
  return arr[Math.floor(rng() * arr.length)]!;
}

function randInt(min: number, max: number): number {
  return min + Math.floor(rng() * (max - min + 1));
}

const QUADS = [
  { semver: "0.3.2", quad: "0.3.2-stable", channel: "stable" },
  { semver: "0.3.2", quad: "0.3.2-beta", channel: "beta" },
  { semver: "0.3.1", quad: "0.3.1-stable", channel: "stable" },
  { semver: "0.3.0", quad: "0.3.0-stable", channel: "stable" },
] as const;
const ARCHES = ["x64", "arm64"] as const;
const GPUS = [
  { gpu: "NVIDIA GeForce RTX 3060", tier: "high" },
  { gpu: "AMD Radeon RX 6600", tier: "high" },
  { gpu: "Intel Iris Xe Graphics", tier: "mid" },
  { gpu: "NVIDIA GeForce GTX 1660", tier: "mid" },
  { gpu: "Microsoft Basic Render Driver", tier: "software" },
  { gpu: "Qualcomm Adreno 690", tier: "mid" },
] as const;
const OS_BUILDS = ["10.0.22631", "10.0.26100", "10.0.26340"] as const;
const LOCALES = ["en-US", "en-GB", "de-DE", "fr-FR", "pl-PL"] as const;
const ROUTES = ["/", "/album/4aawyAB9vmqN3uQ7FjRGTy", "/artist/06HL4z0CvFAxyc27GXpf02", "/playlist/37i9dQZF1DXcBWIGoYBM5M", "/search"];

interface IssueDef {
  title: string;
  kind: Kind;
  count: number;
  installs: number;
  status: "open" | "resolved" | "ignored";
  exceptionType: string;
  exceptionMessage: string;
  frameName: string | null;
  exitCode: number;
  githubIssue: number | null;
  /** The fault the native hook captured (Native only) — `exceptionCode`/`faultModule`/`faultOffset`. */
  native?: { code: number; module: string; offset: number };
  /** Resolved, then reopened by a report from a newer semver than `resolvedVersion` (status stays "open"). */
  regressed?: { regressions: number; resolvedVersion: string };
  /** Every report is past the 90-day retention: none are generated, the issue keeps its lifetime counts,
   *  versions and `lastFrames` (what the Worker's purge leaves behind). */
  purged?: { firstSeenDaysAgo: number; lastSeenDaysAgo: number; versions: Record<string, number>; frames: AppFrame[] };
}

// The 24 issues (plan §4): four named anchors with the exact sample counts, plus 19 filler issues whose
// counts were chosen so the grand total is exactly 128 reports — the number `mock.ts` is meant to seed —
// plus one purged issue (last) whose reports are all past retention, so it contributes no reports.
// Lifecycle coverage: [4] regressed, [7] resolved (resolvedVersion = its newest semver), [11] ignored;
// the Native issues carry fault facts and use the Worker's grouping-v2 title shape.
const ISSUE_DEFS: IssueDef[] = [
  {
    title: "NullReferenceException · Detail.UI.Hero.Render",
    kind: "Managed",
    count: 67,
    installs: 19,
    status: "open",
    exceptionType: "System.NullReferenceException",
    exceptionMessage: "Object reference not set to an instance of an object.",
    frameName: "Detail.UI.Hero.Render",
    exitCode: 0,
    githubIssue: 214,
  },
  {
    title: "Hang · Shell.Routes.Artist",
    kind: "Hang",
    count: 9,
    installs: 6,
    status: "open",
    exceptionType: "Hang",
    exceptionMessage: "UI thread unresponsive for 31s while navigating to /artist/…",
    frameName: "Shell.Routes.Artist",
    exitCode: 0,
    githubIssue: null,
  },
  {
    title: "ACCESS_VIOLATION in nvwgf2umx.dll+0x2f10c",
    kind: "Native",
    count: 3,
    installs: 3,
    status: "open",
    exceptionType: "AccessViolation",
    exceptionMessage: "Access violation at nvwgf2umx.dll+0x2f10c",
    frameName: null,
    exitCode: 0,
    githubIssue: null,
    native: { code: 0xc0000005, module: "nvwgf2umx.dll", offset: 0x2f10c },
  },
  {
    title: "ExitCode 0xC0000409",
    kind: "ExitCode",
    count: 4,
    installs: 4,
    status: "open",
    exceptionType: "",
    exceptionMessage: "",
    frameName: null,
    exitCode: 0xc0000409,
    githubIssue: 227,
  },
  {
    title: "InvalidOperationException · Queue.Advance",
    kind: "Managed",
    count: 5,
    installs: 4,
    status: "open",
    exceptionType: "System.InvalidOperationException",
    exceptionMessage: "Collection was modified; enumeration operation may not execute.",
    frameName: "Playback.Queue.Advance",
    exitCode: 0,
    githubIssue: null,
    regressed: { regressions: 2, resolvedVersion: "0.3.1" },
  },
  {
    title: "ArgumentNullException · Sidebar.Planner.Bind",
    kind: "Managed",
    count: 5,
    installs: 3,
    status: "open",
    exceptionType: "System.ArgumentNullException",
    exceptionMessage: "Value cannot be null. (Parameter 'source')",
    frameName: "Sidebar.Planner.Bind",
    exitCode: 0,
    githubIssue: null,
  },
  {
    title: "IndexOutOfRangeException · Library.Rows.Layout",
    kind: "Managed",
    count: 4,
    installs: 3,
    status: "open",
    exceptionType: "System.IndexOutOfRangeException",
    exceptionMessage: "Index was outside the bounds of the array.",
    frameName: "Library.Rows.Layout",
    exitCode: 0,
    githubIssue: null,
  },
  {
    title: "Hang · Shell.Routes.Album",
    kind: "Hang",
    count: 4,
    installs: 3,
    status: "resolved",
    exceptionType: "Hang",
    exceptionMessage: "UI thread unresponsive for 12s while navigating to /album/…",
    frameName: "Shell.Routes.Album",
    exitCode: 0,
    githubIssue: 198,
  },
  {
    title: "UnauthorizedAccessException · Diagnostics.Log.Rotate",
    kind: "Managed",
    count: 3,
    installs: 2,
    status: "open",
    exceptionType: "System.UnauthorizedAccessException",
    exceptionMessage: "Access to the path is denied.",
    frameName: "Diagnostics.Log.Rotate",
    exitCode: 0,
    githubIssue: null,
  },
  {
    title: "ACCESS_VIOLATION in dxgi.dll+0x4410",
    kind: "Native",
    count: 3,
    installs: 3,
    status: "open",
    exceptionType: "AccessViolation",
    exceptionMessage: "Access violation at dxgi.dll+0x4410",
    frameName: null,
    exitCode: 0,
    githubIssue: null,
    native: { code: 0xc0000005, module: "dxgi.dll", offset: 0x4410 },
  },
  {
    title: "ExitCode 0xC0000005",
    kind: "ExitCode",
    count: 3,
    installs: 3,
    status: "open",
    exceptionType: "",
    exceptionMessage: "",
    frameName: null,
    exitCode: 0xc0000005,
    githubIssue: null,
  },
  {
    title: "Unclean exit",
    kind: "UncleanExit",
    count: 2,
    installs: 2,
    status: "ignored",
    exceptionType: "",
    exceptionMessage: "",
    frameName: null,
    exitCode: 0,
    githubIssue: null,
  },
  {
    title: "NullReferenceException · Playback.Queue.Seed",
    kind: "Managed",
    count: 2,
    installs: 1,
    status: "open",
    exceptionType: "System.NullReferenceException",
    exceptionMessage: "Object reference not set to an instance of an object.",
    frameName: "Playback.Queue.Seed",
    exitCode: 0,
    githubIssue: null,
  },
  {
    title: "Hang · Detail.Album.WhitespaceLayout",
    kind: "Hang",
    count: 2,
    installs: 2,
    status: "open",
    exceptionType: "Hang",
    exceptionMessage: "UI thread unresponsive for 8s while measuring the hero.",
    frameName: "Detail.Album.WhitespaceLayout",
    exitCode: 0,
    githubIssue: null,
  },
  {
    title: "InvalidCastException · Video.Host.Bind",
    kind: "Managed",
    count: 2,
    installs: 1,
    status: "open",
    exceptionType: "System.InvalidCastException",
    exceptionMessage: "Unable to cast object of type 'VideoSurface' to type 'IVideoHost'.",
    frameName: "Video.Host.Bind",
    exitCode: 0,
    githubIssue: null,
  },
  {
    title: "ACCESS_VIOLATION in igd10iumd64.dll+0x9a2",
    kind: "Native",
    count: 2,
    installs: 2,
    status: "open",
    exceptionType: "AccessViolation",
    exceptionMessage: "Access violation at igd10iumd64.dll+0x9a2",
    frameName: null,
    exitCode: 0,
    githubIssue: null,
    native: { code: 0xc0000005, module: "igd10iumd64.dll", offset: 0x9a2 },
  },
  {
    title: "ExitCode 0xC0000135",
    kind: "ExitCode",
    count: 2,
    installs: 1,
    status: "open",
    exceptionType: "",
    exceptionMessage: "",
    frameName: null,
    exitCode: 0xc0000135,
    githubIssue: null,
  },
  {
    title: "STACK_OVERFLOW in wavee.exe · Scroll.WheelModel.Replan",
    kind: "Native",
    count: 1,
    installs: 1,
    status: "open",
    exceptionType: "System.StackOverflowException",
    exceptionMessage: "Stack overflow while re-planning the wheel curve.",
    frameName: "Scroll.WheelModel.Replan",
    exitCode: 0,
    githubIssue: null,
    native: { code: 0xc00000fd, module: "wavee.exe", offset: 0x1a2b40 },
  },
  {
    title: "NullReferenceException · WordsRail.Layout",
    kind: "Managed",
    count: 1,
    installs: 1,
    status: "open",
    exceptionType: "System.NullReferenceException",
    exceptionMessage: "Object reference not set to an instance of an object.",
    frameName: "WordsRail.Layout",
    exitCode: 0,
    githubIssue: null,
  },
  {
    title: "Hang · Onboarding.SetupWizard.Advance",
    kind: "Hang",
    count: 1,
    installs: 1,
    status: "open",
    exceptionType: "Hang",
    exceptionMessage: "UI thread unresponsive for 6s during setup.",
    frameName: "Onboarding.SetupWizard.Advance",
    exitCode: 0,
    githubIssue: null,
  },
  {
    title: "Unclean exit",
    kind: "UncleanExit",
    count: 1,
    installs: 1,
    status: "open",
    exceptionType: "",
    exceptionMessage: "",
    frameName: null,
    exitCode: 0,
    githubIssue: null,
  },
  {
    title: "TaskCanceledException · Symbolicate.Resolve",
    kind: "Managed",
    count: 1,
    installs: 1,
    status: "open",
    exceptionType: "System.Threading.Tasks.TaskCanceledException",
    exceptionMessage: "A task was canceled.",
    frameName: "Symbolicate.Resolve",
    exitCode: 0,
    githubIssue: null,
  },
  {
    title: "ExitCode 0xC000041D",
    kind: "ExitCode",
    count: 1,
    installs: 1,
    status: "open",
    exceptionType: "",
    exceptionMessage: "",
    frameName: null,
    exitCode: 0xc000041d,
    githubIssue: null,
  },
  {
    title: "System.ObjectDisposedException · Wavee_Wavee_Playback_Engine__Dispose",
    kind: "Managed",
    count: 6,
    installs: 3,
    status: "open",
    exceptionType: "System.ObjectDisposedException",
    exceptionMessage: "Cannot access a disposed object.",
    frameName: "Wavee_Wavee_Playback_Engine__Dispose",
    exitCode: 0,
    githubIssue: null,
    purged: {
      firstSeenDaysAgo: 161,
      lastSeenDaysAgo: 104,
      versions: { "0.2.9": 4, "0.2.8": 2 },
      frames: [
        { rva: 0x3a2f10, offset: 0x2c, name: "Wavee_Wavee_Playback_Engine__Dispose" },
        { rva: 0x3a1c88, offset: 0x91, name: "Wavee_Wavee_Playback_Session__Stop" },
        { rva: 0x1f0e04, offset: 0x18, name: "S_P_CoreLib_System_Threading_Tasks_Task__ExecuteWithThreadLocal" },
      ],
    },
  },
];

function fingerprintFor(index: number, def: IssueDef): string {
  const slug = def.title
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, "-")
    .replace(/(^-|-$)/g, "");
  return `fp-${String(index).padStart(2, "0")}-${slug}`.slice(0, 64);
}

function isoDaysAgo(days: number, hourJitter: number): string {
  const ms = Date.now() - days * 24 * 60 * 60 * 1000 - hourJitter * 60 * 60 * 1000;
  return new Date(ms).toISOString();
}

interface GeneratedIssue {
  def: IssueDef;
  fingerprint: string;
  reports: AppReport[];
}

function frameFor(def: IssueDef): AppFrame[] {
  if (!def.frameName) return [{ rva: randInt(0x1000, 0x9fffff), offset: randInt(0, 512), name: null }];
  return [
    { rva: randInt(0x1000, 0x9fffff), offset: randInt(0, 512), name: def.frameName },
    { rva: randInt(0x1000, 0x9fffff), offset: randInt(0, 512), name: "Fluent.Render.Frame" },
    { rva: randInt(0x1000, 0x9fffff), offset: randInt(0, 512), name: "Fluent.App.Run" },
  ];
}

function generateAll(): { issues: GeneratedIssue[]; allReports: AppReport[] } {
  const issues: GeneratedIssue[] = [];
  const allReports: AppReport[] = [];

  ISSUE_DEFS.forEach((def, defIndex) => {
    const fingerprint = fingerprintFor(defIndex, def);
    if (def.purged) {
      // No reports (and no RNG draws, so every other generated value stays exactly what it was).
      issues.push({ def, fingerprint, reports: [] });
      return;
    }
    const installIds = Array.from({ length: def.installs }, (_, i) => `install-${defIndex.toString(16)}${i.toString(16)}-${rng().toString(16).slice(2, 8)}`);
    const reports: AppReport[] = [];
    for (let i = 0; i < def.count; i++) {
      const build = pick(QUADS);
      const arch = pick(ARCHES);
      const gpu = pick(GPUS);
      const installId = installIds[i % installIds.length]!;
      const days = randInt(0, 29);
      const hourJitter = randInt(0, 23);
      const reportId = `${fingerprint}-r${i.toString(16).padStart(3, "0")}`;
      const report: AppReport = {
        id: reportId,
        installId,
        sessionId: `sess-${reportId}`,
        kind: def.kind,
        quad: build.quad,
        semver: build.semver,
        commitSha: "a1b2c3d",
        channel: build.channel,
        arch,
        osBuild: pick(OS_BUILDS),
        gpu: gpu.gpu,
        gpuTier: gpu.tier,
        softwareAdapter: gpu.tier === "software",
        packaged: true,
        locale: pick(LOCALES),
        uptimeMs: randInt(2_000, 7_200_000),
        beforeFirstFrame: false,
        lastRoute: pick(ROUTES),
        exceptionType: def.exceptionType,
        exceptionMessage: def.exceptionMessage,
        exitCode: def.exitCode,
        hasDump: def.kind === "Native" || def.kind === "Managed",
        dumpBytes: def.kind === "Native" || def.kind === "Managed" ? randInt(200_000, 4_200_000) : 0,
        frames: frameFor(def),
        fingerprint,
        receivedAt: isoDaysAgo(days, hourJitter),
        debugId: "3F2504E0-4F89-11D3-9A0C-0305E82C3301",
        exceptionCode: def.native?.code ?? 0,
        faultModule: def.native?.module ?? "",
        faultOffset: def.native?.offset ?? 0,
        fpVersion: 2,
      };
      reports.push(report);
      allReports.push(report);
    }
    reports.sort((a, b) => (a.receivedAt < b.receivedAt ? 1 : -1));
    issues.push({ def, fingerprint, reports });
  });

  allReports.sort((a, b) => (a.receivedAt < b.receivedAt ? 1 : -1));
  return { issues, allReports };
}

const GENERATED = generateAll();

/** Numeric dotted compare — enough for the mock's plain `0.3.2`-style semvers. */
function compareSemver(a: string, b: string): number {
  const pa = a.split(".").map(Number);
  const pb = b.split(".").map(Number);
  for (let i = 0; i < Math.max(pa.length, pb.length); i++) {
    const d = (pa[i] ?? 0) - (pb[i] ?? 0);
    if (d !== 0) return d;
  }
  return 0;
}

const HOUR_MS = 60 * 60 * 1000;

type Lifecycle = Pick<AppIssue, "regressedAt" | "regressions" | "resolvedAt" | "resolvedVersion">;

/** The Worker's lifecycle columns for a def: resolving records the newest semver seen; a regression keeps
 *  `resolvedAt`/`resolvedVersion` and stamps `regressedAt` with the reopening report's time (here: the
 *  newest one, resolved three days before it). */
function lifecycleFor(def: IssueDef, versions: Record<string, number>, lastSeen: string): Lifecycle {
  if (def.regressed) {
    return {
      regressedAt: lastSeen,
      regressions: def.regressed.regressions,
      resolvedAt: new Date(Date.parse(lastSeen) - 72 * HOUR_MS).toISOString(),
      resolvedVersion: def.regressed.resolvedVersion,
    };
  }
  if (def.status === "resolved") {
    const newest = Object.keys(versions).sort(compareSemver).pop() ?? null;
    return {
      regressedAt: null,
      regressions: 0,
      resolvedAt: new Date(Math.min(Date.now(), Date.parse(lastSeen) + 26 * HOUR_MS)).toISOString(),
      resolvedVersion: newest,
    };
  }
  return { regressedAt: null, regressions: 0, resolvedAt: null, resolvedVersion: null };
}

function issueRowFor(g: GeneratedIssue): AppIssue {
  const { def } = g;
  const versions: Record<string, number> = { ...def.purged?.versions };
  for (const r of g.reports) versions[r.semver] = (versions[r.semver] ?? 0) + 1;
  const receivedTimes = g.reports.map((r) => r.receivedAt).sort();
  const firstSeen = def.purged ? isoDaysAgo(def.purged.firstSeenDaysAgo, 0) : (receivedTimes[0] ?? isoDaysAgo(29, 0));
  const lastSeen = def.purged
    ? isoDaysAgo(def.purged.lastSeenDaysAgo, 0)
    : (receivedTimes[receivedTimes.length - 1] ?? isoDaysAgo(0, 0));
  return {
    fingerprint: g.fingerprint,
    title: def.title,
    kind: def.kind,
    firstSeen,
    lastSeen,
    count: def.count,
    installs: def.installs,
    versions,
    status: def.status,
    githubIssue: def.githubIssue,
    ...lifecycleFor(def, versions, lastSeen),
    // The Worker rewrites last_frames_json on every occurrence, so it's the newest report's frames.
    lastFrames: g.reports[0]?.frames ?? def.purged?.frames ?? null,
    fpVersion: 2,
  };
}

export const MOCK_ISSUES: AppIssue[] = GENERATED.issues.map(issueRowFor);
export const MOCK_REPORTS: AppReport[] = GENERATED.allReports;

export const MOCK_SYMBOLS: AppSymbol[] = QUADS.flatMap(({ quad }) =>
  ARCHES.map((arch, i) => ({
    quad,
    arch,
    debugId: quad === "0.3.0-stable" && arch === "arm64" ? null : "3F2504E0-4F89-11D3-9A0C-0305E82C3301",
    uploadedAt: quad === "0.3.0-stable" && arch === "arm64" ? null : isoDaysAgo(randInt(1, 40), i),
    entries: quad === "0.3.0-stable" && arch === "arm64" ? null : randInt(8_000, 42_000),
  })),
);

export const MOCK_VERSIONS: AppVersionCount[] = (() => {
  const grouped = new Map<string, AppVersionCount>();
  for (const r of MOCK_REPORTS) {
    const key = `${r.semver}|${r.quad}|${r.arch}|${r.kind}`;
    const existing = grouped.get(key);
    if (existing) existing.count += 1;
    else grouped.set(key, { semver: r.semver, quad: r.quad, arch: r.arch, kind: r.kind, count: 1 });
  }
  return [...grouped.values()].sort((a, b) => (a.semver < b.semver ? 1 : -1));
})();

function statsForReports(reports: AppReport[]): AppStats {
  const perDayMap = new Map<string, { crash: number; hang: number; closed: number }>();
  const perKind: Record<string, number> = {};
  const installs = new Set<string>();
  let hangs = 0;
  let native = 0;
  for (const r of reports) {
    installs.add(r.installId);
    perKind[r.kind] = (perKind[r.kind] ?? 0) + 1;
    if (r.kind === "Hang") hangs += 1;
    if (r.kind === "Native") native += 1;
    const day = r.receivedAt.slice(0, 10);
    const bucket = perDayMap.get(day) ?? { crash: 0, hang: 0, closed: 0 };
    if (r.kind === "Managed" || r.kind === "Native" || r.kind === "ExitCode") bucket.crash += 1;
    else if (r.kind === "Hang") bucket.hang += 1;
    else if (r.kind === "UncleanExit") bucket.closed += 1;
    perDayMap.set(day, bucket);
  }
  const perDay = [...perDayMap.entries()]
    .sort(([a], [b]) => (a < b ? -1 : 1))
    .map(([day, b]) => ({ day, ...b }));
  const openIssues = MOCK_ISSUES.filter((i) => i.status === "open").length;
  return {
    reports: reports.length,
    openIssues,
    installs: installs.size,
    hangs,
    native,
    perDay,
    perKind,
  };
}

export const MOCK_STATS_30D: AppStats = statsForReports(MOCK_REPORTS);

// ── Endpoint functions (mirror `api/hooks.ts`'s calls) ──────────────────────────────────────────────

export function mockStats(since?: string): Promise<AppStats> {
  return mockResult(
    () => {
      if (!since) return MOCK_STATS_30D;
      const cutoff = since;
      return statsForReports(MOCK_REPORTS.filter((r) => r.receivedAt >= cutoff));
    },
    () => ({ reports: 0, openIssues: 0, installs: 0, hangs: 0, native: 0, perDay: [], perKind: {} }),
  );
}

export function mockIssues(filter: IssuesFilter): Promise<AppIssue[]> {
  return mockResult(
    () => {
      let rows = MOCK_ISSUES;
      if (filter.status) rows = rows.filter((i) => i.status === filter.status);
      if (filter.since) rows = rows.filter((i) => i.lastSeen >= filter.since!);
      if (filter.version) rows = rows.filter((i) => filter.version! in i.versions);
      return rows;
    },
    () => [],
  );
}

export function mockIssue(fingerprint: string): Promise<AppIssueDetail | null> {
  return mockResult(
    () => {
      const g = GENERATED.issues.find((x) => x.fingerprint === fingerprint);
      if (!g) return null;
      const issue = issueRowFor(g);
      const occurrences: AppOccurrence[] = g.reports.slice(0, 50).map((r) => ({
        id: r.id,
        receivedAt: r.receivedAt,
        arch: r.arch,
        gpu: r.gpu,
        hasDump: r.hasDump,
        dumpBytes: r.dumpBytes,
      }));
      const fourteenDaysAgo = isoDaysAgo(14, 0);
      const sparklineMap = new Map<string, number>();
      for (const r of g.reports) {
        if (r.receivedAt < fourteenDaysAgo) continue;
        const day = r.receivedAt.slice(0, 10);
        sparklineMap.set(day, (sparklineMap.get(day) ?? 0) + 1);
      }
      const sparkline14d: AppSparklineDay[] = [...sparklineMap.entries()]
        .sort(([a], [b]) => (a < b ? -1 : 1))
        .map(([day, count]) => ({ day, count }));

      function group(selector: (r: AppReport) => string) {
        const m = new Map<string, number>();
        for (const r of g!.reports) m.set(selector(r), (m.get(selector(r)) ?? 0) + 1);
        return [...m.entries()].map(([label, count]) => ({ label, count })).sort((a, b) => b.count - a.count);
      }
      const breakdowns: AppIssueBreakdowns = {
        version: group((r) => r.semver),
        arch: group((r) => r.arch),
        gpuTier: group((r) => r.gpuTier),
      };
      return {
        issue,
        reports: g.reports,
        // Same fallback as the Worker: no reports left (purged) → the issue's own last_frames_json.
        frames: g.reports[0]?.frames ?? issue.lastFrames,
        occurrences,
        sparkline14d,
        breakdowns,
      };
    },
    () => null,
  );
}

export function mockReportsPage(filter: ReportsFilter): Promise<AppReportsPage> {
  return mockResult(
    () => {
      let rows = MOCK_REPORTS;
      if (filter.kind) rows = rows.filter((r) => r.kind === filter.kind);
      if (filter.quad) rows = rows.filter((r) => r.quad === filter.quad);
      if (filter.since) rows = rows.filter((r) => r.receivedAt >= filter.since!);
      // Real ids are dash-less hex and the page strips `-` from the query; the mock's ids keep their
      // readable dashes, so compare dash-less on both sides.
      const q = filter.q?.replace(/-/g, "");
      if (q) rows = rows.filter((r) => r.id.replace(/-/g, "").startsWith(q) || r.installId.replace(/-/g, "").startsWith(q));
      const limit = filter.limit ?? 50;
      return { reports: rows.slice(0, limit), nextCursor: rows.length > limit ? "mock-cursor" : null };
    },
    () => ({ reports: [], nextCursor: null }),
  );
}

export function mockReport(id: string): Promise<AppReportDetail | null> {
  return mockResult(
    () => {
      const report = MOCK_REPORTS.find((r) => r.id === id);
      if (!report) return null;
      const installReports = MOCK_REPORTS.filter((r) => r.installId === report.installId);
      const firstForInstall = [...installReports].sort((a, b) => (a.receivedAt < b.receivedAt ? -1 : 1))[0];
      return {
        report,
        thisInstall: { reports30d: installReports.length, firstSeenQuad: firstForInstall?.quad ?? null },
      };
    },
    () => null,
  );
}

export function mockVersions(): Promise<AppVersionCount[]> {
  return mockResult(
    () => MOCK_VERSIONS,
    () => [],
  );
}

export function mockSymbols(): Promise<AppSymbol[]> {
  return mockResult(
    () => MOCK_SYMBOLS,
    () => [],
  );
}

/** `GET /v1/reports/:id/:part` stand-in: a short transcript built only from fields the report already has,
 *  with no wall-clock timestamps so it is stable in tests and screenshots. */
export function mockReportPartText(part: ReportPart, report: AppReport): string {
  if (part === "report") {
    const lines = [
      `commit=${report.commitSha}`,
      `quad=${report.quad}`,
      `arch=${report.arch}`,
      `kind=${report.kind}`,
      `module=Wavee.exe base=0x140000000 size=0x2400000`,
      `exception=${report.exceptionType || "(none)"}`,
      report.exceptionMessage ? `message=${report.exceptionMessage}` : null,
      `exitCode=0x${report.exitCode.toString(16)}`,
      report.faultModule ? `fault=${report.faultModule}+0x${report.faultOffset.toString(16)}` : null,
      "",
      "Frames (RVA)",
      ...(report.frames.length > 0
        ? report.frames.map(
            (f) => `   at Wavee!<BaseAddress>+0x${f.rva.toString(16)}${f.name ? `  (${f.name}+0x${f.offset.toString(16)})` : ""}`,
          )
        : ["   (no frames recorded)"]),
    ].filter((l): l is string => l !== null);
    return lines.join("\n");
  }
  return Array.from(
    { length: 24 },
    (_, i) => `[t+${String(i).padStart(3, "0")}s] route=${report.lastRoute} locale=${report.locale} — mock log line ${i + 1}`,
  ).join("\n");
}

// ── Mutations ────────────────────────────────────────────────────────────────────────────────────────
// Mock mode has no server state to change: these answer with the Worker's response shape (after the same
// delay as the reads) and leave the generated data as it is, so every run stays deterministic.

/** `DELETE /v1/reports/:id` → `{deleted: 1, fingerprint}`, or the Worker's 404 for an unknown id. */
export async function mockDeleteReport(id: string): Promise<AppDeleteReportResult> {
  await delay(getMockDelay());
  const report = MOCK_REPORTS.find((r) => r.id === id);
  if (!report) throw new ApiError(404, "not found");
  return { deleted: 1, fingerprint: report.fingerprint };
}

/** What `POST /v1/retention/run` answers in mock mode (the generated reports are all inside 30 days, so
 *  this stands for an earlier backlog rather than anything visible on the pages). */
export const MOCK_RETENTION_RESULT: AppRetentionResult = { deleted: 12, batches: 1, more: false };

export async function mockRunRetention(): Promise<AppRetentionResult> {
  await delay(getMockDelay());
  return MOCK_RETENTION_RESULT;
}

// ── GET /v1/usage (the Users page) ───────────────────────────────────────────────────────────────────
// 92 days of the anonymous ping, as the Worker would sum it out of Analytics Engine: a few hundred daily
// installs growing slowly, a weekend dip, store > github > zip, the 0.3.13 and 0.4.0 rollouts over 0.3.12 (and a
// 0.3.11 tail), ~11% arm64, a handful of new installs a day. The w/m flags follow from the calendar: every ping
// on a Monday is an install's first of the week, fewer each day after (same for the month). Its own seeded PRNG,
// re-seeded per call, so the values depend only on the day — not on how many times the page fetched. Today is the
// partial day the real dataset would show (55% of a full one).

const USAGE_DAY_MS = 24 * 60 * 60 * 1000;
const USAGE_RETAINED_DAYS = 92;
const USAGE_CHANNEL_SHARE = { store: 0.6, github: 0.28, zip: 0.12 } as const;

function usageIsoDay(ms: number): string {
  return new Date(ms).toISOString().slice(0, 10);
}

function logistic(daysSinceRelease: number): number {
  if (daysSinceRelease < 0) return 0;
  return 0.92 / (1 + Math.exp(-(daysSinceRelease - 5) / 1.8));
}

function generateUsage(days: number, nowMs: number): WireUsage {
  const r = mulberry32(0x05a9e);
  const todayMs = Math.floor(nowMs / USAGE_DAY_MS) * USAGE_DAY_MS;
  const firstMs = todayMs - (days - 1) * USAGE_DAY_MS;
  const mondayMs = (ms: number) => ms - ((new Date(ms).getUTCDay() + 6) % 7) * USAGE_DAY_MS;
  const monthStartMs = (ms: number) => {
    const d = new Date(ms);
    return Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), 1);
  };
  // The Worker's own cutoffs (worker/src/usage.ts `usageCutoffs`).
  const weeklyFrom = Math.min(mondayMs(firstMs), mondayMs(todayMs) - 7 * USAGE_DAY_MS);
  const firstWholeMonthMs = monthStartMs(firstMs) === firstMs ? firstMs : monthStartMs(monthStartMs(firstMs) + 32 * USAGE_DAY_MS);
  const monthlyFrom = Math.min(firstWholeMonthMs, monthStartMs(monthStartMs(todayMs) - USAGE_DAY_MS));

  const out: WireUsage = {
    days,
    today: usageIsoDay(todayMs),
    generatedAt: new Date(nowMs).toISOString(),
    daily: [],
    dailyByVersion: [],
    dailyByArch: [],
    weekly: [],
    monthly: [],
  };
  const weekly = new Map<string, { wau: number; newInstalls: number }>();
  const monthly = new Map<string, { mau: number; newInstalls: number }>();

  for (let i = 0; i < USAGE_RETAINED_DAYS; i++) {
    const ms = todayMs - (USAGE_RETAINED_DAYS - 1 - i) * USAGE_DAY_MS;
    const date = new Date(ms);
    const dow = (date.getUTCDay() + 6) % 7; // Monday = 0
    const dom = date.getUTCDate() - 1;
    const partial = ms === todayMs ? 0.55 : 1;
    const weekend = dow >= 5 ? 0.84 : 1;
    const base = (300 + 240 * (i / (USAGE_RETAINED_DAYS - 1))) * weekend * (0.95 + r() * 0.1) * partial;
    const fresh = (5 + 0.08 * i) * (0.7 + r() * 0.6) * partial;
    const day = usageIsoDay(ms);
    const inDaily = ms >= firstMs;

    for (const [channel, share] of Object.entries(USAGE_CHANNEL_SHARE)) {
      const dau = Math.round(base * share * (0.94 + r() * 0.12));
      const newInstalls = Math.min(dau, Math.round(fresh * share * (0.8 + r() * 0.4)));
      const w1 = Math.max(newInstalls, Math.round(dau * 0.62 ** dow));
      const m1 = Math.max(newInstalls, Math.round(dau * 0.78 ** dom));
      if (inDaily) out.daily.push({ day, channel, dau, newInstalls });
      if (ms >= weeklyFrom) {
        const key = `${usageIsoDay(mondayMs(ms))}|${channel}`;
        const w = weekly.get(key) ?? { wau: 0, newInstalls: 0 };
        w.wau += w1;
        w.newInstalls += newInstalls;
        weekly.set(key, w);
      }
      if (ms >= monthlyFrom) {
        const key = `${day.slice(0, 7)}|${channel}`;
        const m = monthly.get(key) ?? { mau: 0, newInstalls: 0 };
        m.mau += m1;
        m.newInstalls += newInstalls;
        monthly.set(key, m);
      }
    }
    if (!inDaily) continue;

    const total = out.daily.filter((d) => d.day === day).reduce((n, d) => n + d.dau, 0);
    const s040 = logistic(i - 78);
    const s0313 = logistic(i - 24) * (1 - s040);
    const s0311 = 0.04 * Math.max(0, 1 - i / 40);
    const versionShares: [string, number][] = [
      ["0.4.0", s040],
      ["0.3.13", s0313],
      ["0.3.11", s0311],
    ];
    let left = total;
    for (const [version, share] of versionShares) {
      const dau = Math.min(left, Math.round(total * share));
      if (dau > 0) out.dailyByVersion.push({ day, version, dau });
      left -= dau;
    }
    if (left > 0) out.dailyByVersion.push({ day, version: "0.3.12", dau: left });
    const arm = Math.round(total * (0.1 + 0.025 * (i / USAGE_RETAINED_DAYS)));
    out.dailyByArch.push({ day, arch: "x64", dau: total - arm }, { day, arch: "arm64", dau: arm });
  }
  for (const [key, v] of weekly) {
    const [week, channel] = key.split("|") as [string, string];
    out.weekly.push({ week, channel, ...v });
  }
  for (const [key, v] of monthly) {
    const [month, channel] = key.split("|") as [string, string];
    out.monthly.push({ month, channel, ...v });
  }
  return out;
}

/** `GET /v1/usage?days=` stand-in. `empty` is a dataset with no pings yet (a fresh deploy). */
export function mockUsage(days: number): Promise<WireUsage> {
  return mockResult(
    () => generateUsage(days, Date.now()),
    () => ({
      days,
      today: usageIsoDay(Date.now()),
      generatedAt: new Date().toISOString(),
      daily: [],
      dailyByVersion: [],
      dailyByArch: [],
      weekly: [],
      monthly: [],
    }),
  );
}
