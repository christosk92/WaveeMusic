import {
  Badge,
  Caption1,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  makeStyles,
  type BadgeProps,
} from "@fluentui/react-components";
import { DonutChart, VerticalStackedBarChart } from "@fluentui/react-charts";
import type { AppUsageBucket, AppUsageShare, AppUsageSplitDay } from "../../api/types";
import { USAGE_CHANNELS, type UsageChannel } from "../../api/types";
import { channelColors, usageOtherColor, usageSeriesColors } from "../../lib/colors";
import { formatCount, pctChange } from "../../lib/format";

const useStyles = makeStyles({
  chartHost: {
    minHeight: "220px",
  },
  statFooterText: {
    overflow: "hidden",
    textOverflow: "ellipsis",
    whiteSpace: "nowrap",
    minWidth: 0,
  },
  numeric: {
    fontVariantNumeric: "tabular-nums",
  },
});

export const CHANNEL_LABEL: Record<UsageChannel, string> = {
  store: "Store",
  github: "GitHub",
  zip: "Zip",
};

const MONTH_FORMAT = new Intl.DateTimeFormat("en", { month: "short", year: "numeric", timeZone: "UTC" });
const MONTH_LONG = new Intl.DateTimeFormat("en", { month: "long", timeZone: "UTC" });
const DAY_FORMAT = new Intl.DateTimeFormat("en", { month: "short", day: "numeric", timeZone: "UTC" });

/** "Oct 2026" for "2026-10". */
export function monthLabel(month: string): string {
  return MONTH_FORMAT.format(new Date(`${month}-01T00:00:00Z`));
}

/** "October" for "2026-10". */
export function monthName(month: string): string {
  return MONTH_LONG.format(new Date(`${month}-01T00:00:00Z`));
}

/** "Nov 27" for "2026-11-27". */
export function dayLabel(day: string): string {
  return DAY_FORMAT.format(new Date(`${day}T00:00:00Z`));
}

/** Day axes label Mondays only ("11-23"): a fixed weekly rhythm at 30 and at 90 days, never a crowd of dates
 *  thinned unevenly by the chart's own overlap check. */
function mondayTicks(days: string[]): string[] {
  return days.filter((d) => new Date(`${d}T00:00:00Z`).getUTCDay() === 1).map((d) => d.slice(5));
}

// ── Stat tile captions ───────────────────────────────────────────────────────────────────────────────

/** The DAU tile's footer: change vs the same weekday a week earlier. More users is the good direction here
 *  (Overview's `DeltaCaption` is for crashes, where up is bad). */
export function UsageDeltaCaption({ current, previous }: { current: number; previous: number }) {
  const styles = useStyles();
  const pct = pctChange(current, previous);
  if (pct === null || previous === 0) {
    return <Caption1 className={styles.statFooterText}>No earlier day to compare</Caption1>;
  }
  const color: NonNullable<BadgeProps["color"]> = pct > 0 ? "success" : pct < 0 ? "danger" : "informative";
  return (
    <>
      <Badge appearance="tint" color={color} size="small">
        {pct > 0 ? `+${pct}%` : `${pct}%`}
      </Badge>
      <Caption1 className={styles.statFooterText}>vs. a week earlier</Caption1>
    </>
  );
}

// ── Charts ───────────────────────────────────────────────────────────────────────────────────────────

/** One stacked bar per bucket, a segment per channel (fixed colours, `channelColors`). `value` picks the
 *  channel counts (active, or new installs). The newest bucket is still filling; its callout says so. */
function ChannelBars({
  buckets,
  label,
  callout,
  value,
  tickValues,
}: {
  buckets: AppUsageBucket[];
  label: (key: string) => string;
  callout: (key: string, isLast: boolean) => string;
  value: (b: AppUsageBucket) => Record<UsageChannel, number>;
  tickValues?: string[];
}) {
  const styles = useStyles();
  const data = buckets.map((b, i) => {
    const counts = value(b);
    return {
      xAxisPoint: label(b.key),
      xAxisCalloutData: callout(b.key, i === buckets.length - 1),
      chartData: USAGE_CHANNELS.map((c) => ({ legend: CHANNEL_LABEL[c], data: counts[c], color: channelColors[c] })),
    };
  });
  return (
    <div className={styles.chartHost}>
      <VerticalStackedBarChart
        data={data}
        height={220}
        barCornerRadius={2}
        barWidth="auto"
        maxBarWidth={28}
        hideTickOverlap
        isCalloutForStack
        tickValues={tickValues}
      />
    </div>
  );
}

export function DailyActiveChart({ daily }: { daily: AppUsageBucket[] }) {
  return (
    <ChannelBars
      buckets={daily}
      label={(k) => k.slice(5)}
      callout={(k, last) => (last ? `${dayLabel(k)} (today, so far)` : dayLabel(k))}
      value={(b) => b.byChannel}
      tickValues={mondayTicks(daily.map((b) => b.key))}
    />
  );
}

export function WeeklyActiveChart({ weekly }: { weekly: AppUsageBucket[] }) {
  return (
    <ChannelBars
      buckets={weekly}
      label={(k) => k.slice(5)}
      callout={(k, last) => `Week of ${dayLabel(k)}${last ? " (so far)" : ""}`}
      value={(b) => b.byChannel}
    />
  );
}

export function MonthlyActiveChart({ monthly }: { monthly: AppUsageBucket[] }) {
  return (
    <ChannelBars
      buckets={monthly}
      label={monthLabel}
      callout={(k, last) => `${monthLabel(k)}${last ? " (so far)" : ""}`}
      value={(b) => b.byChannel}
    />
  );
}

export function NewInstallsChart({ weekly }: { weekly: AppUsageBucket[] }) {
  return (
    <ChannelBars
      buckets={weekly}
      label={(k) => k.slice(5)}
      callout={(k, last) => `New installs, week of ${dayLabel(k)}${last ? " (so far)" : ""}`}
      value={(b) => b.newByChannel}
    />
  );
}

export function ChannelDonut({ shares }: { shares: AppUsageShare[] }) {
  const styles = useStyles();
  const chartData = shares.map((s) => ({
    legend: CHANNEL_LABEL[s.label as UsageChannel] ?? s.label,
    data: s.count,
    color: channelColors[s.label as UsageChannel] ?? usageOtherColor,
  }));
  return (
    <div className={styles.chartHost}>
      <DonutChart data={{ chartData }} height={220} innerRadius={44} hideLabels={false} />
    </div>
  );
}

/** How many versions keep their own colour in the rollout chart; older ones fold into "Older" (grey). Three is
 *  as many hues as pass the colour checks together (`usageSeriesColors`). */
const ROLLOUT_VERSIONS = 3;

/** Daily active installs stacked by version — the newest three, the rest as "Older". */
export function VersionRolloutChart({ days, versions }: { days: AppUsageSplitDay[]; versions: string[] }) {
  const styles = useStyles();
  const named = versions.slice(0, ROLLOUT_VERSIONS);
  const hasOlder = versions.length > ROLLOUT_VERSIONS;
  const data = days.map((d, i) => {
    const older = Object.entries(d.counts)
      .filter(([v]) => !named.includes(v))
      .reduce((n, [, c]) => n + c, 0);
    return {
      xAxisPoint: d.day.slice(5),
      xAxisCalloutData: i === days.length - 1 ? `${dayLabel(d.day)} (today, so far)` : dayLabel(d.day),
      chartData: [
        ...named.map((v, vi) => ({ legend: v, data: d.counts[v] ?? 0, color: usageSeriesColors[vi]! })),
        ...(hasOlder ? [{ legend: "Older", data: older, color: usageOtherColor }] : []),
      ],
    };
  });
  return (
    <div className={styles.chartHost}>
      <VerticalStackedBarChart
        data={data}
        height={220}
        barCornerRadius={2}
        barWidth="auto"
        maxBarWidth={28}
        hideTickOverlap
        isCalloutForStack
        tickValues={mondayTicks(days.map((d) => d.day))}
      />
    </div>
  );
}

// ── Tables ───────────────────────────────────────────────────────────────────────────────────────────

export function VersionTable({ shares }: { shares: AppUsageShare[] }) {
  const styles = useStyles();
  return (
    <Table size="small" aria-label="Daily active installs by version">
      <TableHeader>
        <TableRow>
          <TableHeaderCell>Version</TableHeaderCell>
          <TableHeaderCell>Daily active</TableHeaderCell>
          <TableHeaderCell>Share</TableHeaderCell>
        </TableRow>
      </TableHeader>
      <TableBody>
        {shares.map((s) => (
          <TableRow key={s.label}>
            <TableCell>{s.label}</TableCell>
            <TableCell className={styles.numeric}>{formatCount(s.count)}</TableCell>
            <TableCell className={styles.numeric}>{s.share.toFixed(1)}%</TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}

export function ChannelArchTable({ channels, arches }: { channels: AppUsageShare[]; arches: AppUsageShare[] }) {
  const styles = useStyles();
  const rows = [
    ...channels.map((s) => ({ dimension: "Channel", label: CHANNEL_LABEL[s.label as UsageChannel] ?? s.label, s })),
    ...arches.map((s) => ({ dimension: "Architecture", label: s.label, s })),
  ];
  return (
    <Table size="small" aria-label="Daily active installs by channel and architecture">
      <TableHeader>
        <TableRow>
          <TableHeaderCell>Dimension</TableHeaderCell>
          <TableHeaderCell>Value</TableHeaderCell>
          <TableHeaderCell>Daily active</TableHeaderCell>
          <TableHeaderCell>Share</TableHeaderCell>
        </TableRow>
      </TableHeader>
      <TableBody>
        {rows.map((row) => (
          <TableRow key={`${row.dimension}-${row.label}`}>
            <TableCell>{row.dimension}</TableCell>
            <TableCell>{row.label}</TableCell>
            <TableCell className={styles.numeric}>{formatCount(row.s.count)}</TableCell>
            <TableCell className={styles.numeric}>{row.s.share.toFixed(1)}%</TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}
