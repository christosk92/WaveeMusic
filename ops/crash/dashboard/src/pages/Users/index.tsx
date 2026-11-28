import { Dropdown, InfoLabel, Option, Tooltip, ToolbarButton, makeStyles, tokens } from "@fluentui/react-components";
import { ArrowClockwise24Regular, PeopleCommunity24Regular, PlugDisconnected24Regular } from "@fluentui/react-icons";
import { useState } from "react";
import { ApiError } from "../../api/client";
import { useUsage } from "../../api/hooks";
import { PageBody } from "../../scene/PageBody";
import { PageHeader, type HeaderCommand } from "../../scene/PageHeader";
import { Panel } from "../../scene/Panel";
import { EmptyState } from "../../scene/EmptyState";
import { ErrorBar } from "../../scene/ErrorBar";
import { ChartSkeleton, GridSkeleton, StatsSkeleton } from "../../scene/skeletons";
import { formatCount } from "../../lib/format";
import { StatCaption, StatTile } from "../Overview/parts";
import {
  ChannelArchTable,
  ChannelDonut,
  DailyActiveChart,
  MonthlyActiveChart,
  NewInstallsChart,
  UsageDeltaCaption,
  VersionRolloutChart,
  VersionTable,
  WeeklyActiveChart,
  dayLabel,
  monthName,
} from "./parts";

const useStyles = makeStyles({
  // Four tiles across when there is room, otherwise as many 170px tiles as fit per row (the Overview rule).
  statsRow: {
    display: "grid",
    gridTemplateColumns: "repeat(auto-fit, minmax(170px, 1fr))",
    gap: tokens.spacingHorizontalL,
    gridColumn: "span 12",
  },
});

// Analytics Engine keeps three months, so there is no "All time" (ops/usage/README.md).
const RANGE_OPTIONS = [
  { key: "30", label: "Last 30 days" },
  { key: "90", label: "Last 90 days" },
] as const;
type RangeKey = (typeof RANGE_OPTIONS)[number]["key"];

/** Users: the anonymous daily "still in use" ping (`ops/usage/worker` → Analytics Engine → `GET /v1/usage`).
 *  Counts of installs, never of people or ids: an install that pinged on a day is one daily active; its first
 *  ping of an ISO week / calendar month (UTC) counts it once for that week / month. All four states come from one
 *  `useUsage(days)` query; a Worker without its SQL token (503) gets its own "not set up" state. */
export default function UsersPage() {
  const styles = useStyles();
  const [range, setRange] = useState<RangeKey>("30");
  const days = Number(range);
  const usageQuery = useUsage(days);

  const isLoading = usageQuery.isLoading;
  const isRefetching = !isLoading && usageQuery.isFetching;
  const error = usageQuery.error;
  const usage = usageQuery.data;
  const notConfigured = error instanceof ApiError && error.status === 503;
  const isEmpty =
    !isLoading &&
    !error &&
    !!usage &&
    usage.daily.every((b) => b.total === 0) &&
    usage.weekly.every((b) => b.total === 0) &&
    usage.monthly.every((b) => b.total === 0);
  const rangeLabel = RANGE_OPTIONS.find((r) => r.key === range)?.label ?? "";

  function refetch() {
    void usageQuery.refetch();
  }

  const filters: HeaderCommand[] = [
    {
      id: "range",
      node: (
        <Dropdown
          aria-label="Range"
          value={rangeLabel}
          selectedOptions={[range]}
          onOptionSelect={(_e, data) => {
            if (data.optionValue) setRange(data.optionValue as RangeKey);
          }}
          style={{ minWidth: "160px" }}
        >
          {RANGE_OPTIONS.map((r) => (
            <Option key={r.key} value={r.key}>
              {r.label}
            </Option>
          ))}
        </Dropdown>
      ),
    },
  ];

  return (
    <>
      <PageHeader
        title="Users"
        subtitle={`${rangeLabel} · installs that sent the anonymous daily ping · UTC days`}
        filters={filters}
        rightCommands={
          <Tooltip content="Refresh" relationship="label">
            <ToolbarButton icon={<ArrowClockwise24Regular />} onClick={refetch} aria-label="Refresh" />
          </Tooltip>
        }
        isFetching={isRefetching}
      />
      <PageBody isFetching={isRefetching}>
        {notConfigured ? (
          <div style={{ gridColumn: "span 12" }}>
            <EmptyState
              icon={<PlugDisconnected24Regular />}
              title="Usage counts aren't set up"
              hint="The crash Worker has no USAGE_SQL_TOKEN secret yet — see ops/crash/README.md, “Usage counts”."
            />
          </div>
        ) : error ? (
          <div style={{ gridColumn: "span 12" }}>
            <ErrorBar error={error} onRetry={refetch} title="Couldn't load usage" />
          </div>
        ) : isLoading || !usage ? (
          <>
            <StatsSkeleton count={4} />
            <ChartSkeleton title="Daily active installs" span={8} />
            <ChartSkeleton title="By channel" span={4} />
            <ChartSkeleton title="Weekly active installs" span={6} />
            <ChartSkeleton title="Monthly active installs" span={6} />
            <ChartSkeleton title="New installs per week" span={6} />
            <ChartSkeleton title="Version rollout" span={6} />
            <GridSkeleton title="By version" span={6} rows={4} cols={3} />
            <GridSkeleton title="By channel and architecture" span={6} rows={5} cols={4} />
          </>
        ) : isEmpty ? (
          <div style={{ gridColumn: "span 12" }}>
            <EmptyState
              icon={<PeopleCommunity24Regular />}
              title="No pings yet"
              hint="Once Wavee installs send their daily ping, the counts show up here. Analytics Engine keeps three months."
            />
          </div>
        ) : (
          <>
            <div className={styles.statsRow}>
              <StatTile
                label={`Daily active · ${dayLabel(usage.latestFullDay)}`}
                value={usage.dau}
                caption={<UsageDeltaCaption current={usage.dau} previous={usage.dauWeekBefore} />}
              />
              <StatTile
                label="Weekly active · last week"
                value={usage.wauLastWeek}
                caption={<StatCaption>{formatCount(usage.wauThisWeek)} so far this week</StatCaption>}
              />
              <StatTile
                label={`Monthly active · ${monthName(prevMonthKey(usage.today))}`}
                value={usage.mauLastMonth}
                caption={
                  <StatCaption>
                    {formatCount(usage.mauThisMonth)} so far in {monthName(usage.today.slice(0, 7))}
                  </StatCaption>
                }
              />
              <StatTile
                label="New installs"
                value={usage.newInRange}
                caption={<StatCaption>{rangeLabel.toLowerCase()}</StatCaption>}
              />
            </div>

            <Panel title="Daily active installs" description="By channel · today is still filling" span={8}>
              <DailyActiveChart daily={usage.daily} />
            </Panel>

            <Panel title="By channel" description={dayLabel(usage.latestFullDay)} span={4}>
              <ChannelDonut shares={usage.byChannel} />
            </Panel>

            <Panel
              title="Weekly active installs"
              description="ISO weeks, Monday to Sunday (UTC)"
              span={6}
              action={<InfoLabel info="An install counts once in a week: the ping that was its first that week (w = 1)." />}
            >
              <WeeklyActiveChart weekly={usage.weekly} />
            </Panel>

            <Panel
              title="Monthly active installs"
              description="Calendar months (UTC) that start inside the range"
              span={6}
              action={<InfoLabel info="An install counts once in a month: the ping that was its first that month (m = 1)." />}
            >
              <MonthlyActiveChart monthly={usage.monthly} />
            </Panel>

            <Panel title="New installs per week" description="First ping ever (n = 1), by channel" span={6}>
              <NewInstallsChart weekly={usage.weekly} />
            </Panel>

            <Panel title="Version rollout" description="Daily active installs by version" span={6}>
              <VersionRolloutChart days={usage.dailyByVersion} versions={usage.versions} />
            </Panel>

            <Panel title="By version" description={dayLabel(usage.latestFullDay)} span={6}>
              <VersionTable shares={usage.byVersion} />
            </Panel>

            <Panel title="By channel and architecture" description={dayLabel(usage.latestFullDay)} span={6}>
              <ChannelArchTable channels={usage.byChannel} arches={usage.byArch} />
            </Panel>
          </>
        )}
      </PageBody>
    </>
  );
}

function prevMonthKey(today: string): string {
  const [y, m] = today.slice(0, 7).split("-").map(Number) as [number, number];
  return m === 1 ? `${y - 1}-12` : `${y}-${String(m - 1).padStart(2, "0")}`;
}
