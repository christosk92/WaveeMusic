import { tokens, type BadgeProps } from "@fluentui/react-components";
import type { Kind } from "../api/types";

/** `Badge`'s stock `color` tokens (plan §0.1: no hand-rolled colour — everything through the
 *  component's own intent tokens). */
export function kindBadgeColor(kind: string): NonNullable<BadgeProps["color"]> {
  switch (kind as Kind) {
    case "Managed":
      return "danger";
    case "Native":
      return "severe";
    case "Hang":
      return "warning";
    case "ExitCode":
      return "important";
    case "UncleanExit":
      return "subtle";
    default:
      return "informative";
  }
}

export function kindLabel(kind: string): string {
  switch (kind as Kind) {
    case "Managed":
      return "Managed exception";
    case "Native":
      return "Native crash";
    case "Hang":
      return "Hang";
    case "ExitCode":
      return "Exit code";
    case "UncleanExit":
      return "Unclean exit";
    default:
      return kind;
  }
}

/** Chart series colours, drawn from theme tokens so charts stay correct across light/dark
 *  (plan §3 Overview: "colours from `tokens.colorBrandBackground`, …"). */
export const chartColors = {
  crash: tokens.colorPaletteRedForeground1,
  hang: tokens.colorPaletteMarigoldBackground3,
  closed: tokens.colorNeutralStroke1,
  brand: tokens.colorBrandBackground,
} as const;

export function statusBadgeColor(status: string): NonNullable<BadgeProps["color"]> {
  switch (status) {
    case "open":
      return "danger";
    case "resolved":
      return "success";
    case "ignored":
      return "subtle";
    default:
      return "informative";
  }
}

/** Usage (Users page) series colours — one fixed hue per entity, never by rank, so a range change never repaints
 *  a channel. Theme tokens that sit in the chart lightness band in BOTH themes, and the three together pass the
 *  categorical checks (lightness, chroma, colour-blind separation, contrast vs the card) in light and dark:
 *  blue `#0f6cbd`/`#479ef5`, orange `#da3b01`, grape `#881798`/`#b55fc1`. No fourth token passes beside them, so a
 *  split with more than three values keeps three and folds the rest into a neutral "Older"/"Other". */
export const usageSeriesColors = [
  tokens.colorBrandForeground1,
  tokens.colorPaletteDarkOrangeBackground3,
  tokens.colorPaletteGrapeBorderActive,
] as const;

export const usageOtherColor = tokens.colorNeutralStrokeAccessible;

export const channelColors: Record<"store" | "github" | "zip", string> = {
  store: usageSeriesColors[0],
  github: usageSeriesColors[1],
  zip: usageSeriesColors[2],
};
