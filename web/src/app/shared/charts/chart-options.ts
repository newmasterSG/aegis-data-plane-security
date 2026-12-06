import type { EChartsCoreOption } from 'echarts/core';
import { DECISIONS, Decision } from '../../core/domain/gateway-events';
import { CountByName, DecisionBucket } from '../../core/domain/metrics';
import { STATUS_SPECS } from '../ui/status-badge';
import { formatDuration, formatInt } from '../ui/format';
import { ChartPalette } from './chart-theme';

/**
 * ECharts option builders for the console. Conventions (DESIGN.md §9 + data-viz rules):
 * one y-axis, units on the axis, recessive grid, 2px lines, thin bars with a 2px surface gap between stacked
 * segments, a legend whenever there are two or more series, and a tooltip on every chart.
 */

const DECISION_LABELS: Record<Decision, string> = {
  allowed: STATUS_SPECS.allowed.label,
  redacted: STATUS_SPECS.redacted.label,
  blocked: STATUS_SPECS.blocked.label,
  failed: STATUS_SPECS.failed.label,
};

function base(p: ChartPalette): EChartsCoreOption {
  return {
    animation: !p.reducedMotion,
    animationDuration: 300,
    animationDurationUpdate: 200,
    textStyle: { fontFamily: p.fontFamily, color: p.fgMuted, fontSize: 12 },
    grid: { left: 4, right: 8, top: 36, bottom: 4, containLabel: true },
    tooltip: {
      backgroundColor: p.surfaceElevated,
      borderColor: p.border,
      borderWidth: 1,
      padding: [8, 10],
      textStyle: { color: p.fg, fontSize: 12, fontFamily: p.fontFamily },
      extraCssText: 'border-radius:6px;box-shadow:none;font-variant-numeric:tabular-nums;',
    },
  };
}

function valueAxis(
  p: ChartPalette,
  name: string,
  formatter?: (v: number) => string,
): EChartsCoreOption {
  return {
    type: 'value',
    name,
    nameLocation: 'end',
    nameGap: 12,
    nameTextStyle: { color: p.fgSubtle, fontSize: 11, align: 'left', padding: [0, 0, 0, -28] },
    minInterval: 1,
    splitNumber: 4,
    axisLabel: {
      color: p.fgMuted,
      fontSize: 11,
      formatter: formatter ?? ((v: number) => formatInt(v)),
    },
    splitLine: { lineStyle: { color: p.grid } },
    axisLine: { show: false },
    axisTick: { show: false },
  };
}

function timeAxis(p: ChartPalette): EChartsCoreOption {
  return {
    type: 'time',
    axisLine: { lineStyle: { color: p.border } },
    axisTick: { show: false },
    axisLabel: {
      color: p.fgMuted,
      fontSize: 11,
      hideOverlap: true,
      // Day boundaries read "Dec 6" instead of a bare "6".
      formatter: {
        year: '{yyyy}',
        month: '{MMM}',
        day: '{MMM} {d}',
        hour: '{HH}:{mm}',
        minute: '{HH}:{mm}',
        second: '{HH}:{mm}:{ss}',
      },
    },
    splitLine: { show: false },
  };
}

function legend(p: ChartPalette): EChartsCoreOption {
  return {
    top: 0,
    right: 0,
    icon: 'roundRect',
    itemWidth: 10,
    itemHeight: 10,
    itemGap: 14,
    textStyle: { color: p.fgMuted, fontSize: 12 },
    inactiveColor: p.fgSubtle,
  };
}

/** Request volume over time: one line, so no legend box (the card title names it). */
export function requestVolumeOption(
  p: ChartPalette,
  buckets: readonly DecisionBucket[],
  bucketLabel: string,
): EChartsCoreOption {
  return {
    ...base(p),
    tooltip: {
      ...(base(p)['tooltip'] as object),
      trigger: 'axis',
      axisPointer: { type: 'line', lineStyle: { color: p.border } },
    },
    xAxis: timeAxis(p),
    yAxis: valueAxis(p, `requests / ${bucketLabel}`),
    series: [
      {
        name: 'Requests',
        type: 'line',
        data: buckets.map((b) => [b.start, b.total]),
        showSymbol: false,
        symbolSize: 8,
        lineStyle: { width: 2, color: p.primary },
        itemStyle: { color: p.primary },
        emphasis: { focus: 'none', scale: true },
      },
    ],
  };
}

/** Allowed / Redacted / Blocked / Failed per bucket, stacked in that fixed order (bottom to top). */
export function decisionStackOption(
  p: ChartPalette,
  buckets: readonly DecisionBucket[],
  bucketLabel: string,
): EChartsCoreOption {
  return {
    ...base(p),
    legend: { ...legend(p), data: DECISIONS.map((d) => DECISION_LABELS[d]) },
    tooltip: {
      ...(base(p)['tooltip'] as object),
      trigger: 'axis',
      axisPointer: { type: 'shadow', shadowStyle: { color: p.grid, opacity: 0.6 } },
    },
    xAxis: timeAxis(p),
    yAxis: valueAxis(p, `requests / ${bucketLabel}`),
    series: DECISIONS.map((decision) => ({
      name: DECISION_LABELS[decision],
      type: 'bar',
      stack: 'decisions',
      barMaxWidth: 16,
      barCategoryGap: '30%',
      data: buckets.map((b) => [b.start, b[decision]]),
      itemStyle: {
        color: p.decisions[decision],
        borderColor: p.surface,
        borderWidth: 1,
        decal:
          decision === 'blocked'
            ? {
                symbol: 'rect',
                symbolSize: 1,
                dashArrayX: [1, 0],
                dashArrayY: [2, 3],
                rotation: -Math.PI / 4,
                color: 'rgba(255,255,255,0.4)',
              }
            : undefined,
      },
      emphasis: { focus: 'series' },
    })),
  };
}

/**
 * Horizontal bars for ranked counts (detections by type, requests by provider). Single series. Every bar is
 * labeled with its value, so the value axis is hidden; the caller states the unit in the card description.
 */
export function rankedBarOption(
  p: ChartPalette,
  rows: readonly CountByName[],
  unit: string,
): EChartsCoreOption {
  const ordered = [...rows].reverse(); // largest on top
  return {
    ...base(p),
    grid: { left: 4, right: 40, top: 8, bottom: 8, containLabel: true },
    tooltip: {
      ...(base(p)['tooltip'] as object),
      trigger: 'item',
      formatter: (x: { name: string; value: number }) =>
        `${x.name}<br/><b>${formatInt(x.value)}</b> ${unit}`,
    },
    xAxis: { type: 'value', show: false, minInterval: 1 },
    yAxis: {
      type: 'category',
      data: ordered.map((r) => r.name),
      axisLine: { show: false },
      axisTick: { show: false },
      axisLabel: { color: p.fg, fontSize: 12, width: 160, overflow: 'truncate' },
    },
    series: [
      {
        type: 'bar',
        data: ordered.map((r) => r.count),
        barMaxWidth: 14,
        itemStyle: { color: p.primary, borderRadius: [0, 4, 4, 0] },
        label: {
          show: true,
          position: 'right',
          color: p.fgMuted,
          fontSize: 11,
          formatter: (x: { value: number }) => formatInt(x.value),
        },
      },
    ],
  };
}

export interface LatencyRow {
  name: string;
  p50: number | null;
  p95: number | null;
  p99: number | null;
}

/** p50 / p95 / p99 per group: one hue, light to dark, because the percentiles are ordered. */
export function latencyPercentileOption(
  p: ChartPalette,
  rows: readonly LatencyRow[],
): EChartsCoreOption {
  const steps: [keyof Omit<LatencyRow, 'name'>, string, number][] = [
    ['p50', 'p50', 0.4],
    ['p95', 'p95', 0.7],
    ['p99', 'p99', 1],
  ];
  return {
    ...base(p),
    legend: { ...legend(p), data: steps.map(([, label]) => label) },
    tooltip: {
      ...(base(p)['tooltip'] as object),
      trigger: 'axis',
      axisPointer: { type: 'shadow', shadowStyle: { color: p.grid, opacity: 0.6 } },
      valueFormatter: (v: number) => formatDuration(v),
    },
    xAxis: {
      type: 'category',
      data: rows.map((r) => r.name),
      axisLine: { lineStyle: { color: p.border } },
      axisTick: { show: false },
      axisLabel: { color: p.fg, fontSize: 12 },
    },
    yAxis: valueAxis(p, 'latency, ms'),
    series: steps.map(([key, label, alpha]) => ({
      name: label,
      type: 'bar',
      barMaxWidth: 18,
      barGap: '15%',
      data: rows.map((r) => r[key]),
      itemStyle: { color: withAlpha(p.primary, alpha), borderRadius: [4, 4, 0, 0] },
    })),
  };
}

/** #rrggbb + alpha -> rgba(). */
export function withAlpha(hex: string, alpha: number): string {
  const m = /^#?([0-9a-f]{2})([0-9a-f]{2})([0-9a-f]{2})$/i.exec(hex.trim());
  if (!m) {
    return hex;
  }
  return `rgba(${parseInt(m[1], 16)}, ${parseInt(m[2], 16)}, ${parseInt(m[3], 16)}, ${alpha})`;
}
