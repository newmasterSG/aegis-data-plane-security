import { Decision, GatewayEvent } from './gateway-events';
import { Finding } from './entity-types';
import { TimeRange, bucketStarts } from './time-range';

export interface DecisionTotals {
  total: number;
  allowed: number;
  redacted: number;
  blocked: number;
  failed: number;
}

export interface DecisionBucket extends DecisionTotals {
  start: number;
}

export interface LatencyPercentiles {
  p50: number | null;
  p95: number | null;
  p99: number | null;
  samples: number;
}

export interface CountByName {
  name: string;
  count: number;
}

export interface TrafficSummary {
  range: TimeRange;
  totals: DecisionTotals;
  buckets: DecisionBucket[];
  latency: LatencyPercentiles;
  providers: CountByName[];
  eventTypes: CountByName[];
  entityTypes: (CountByName & { category: Finding['category'] })[];
  /**
   * True when the API returned its maximum page and the oldest row is newer than the window start, so the
   * numbers cover only part of the window. The UI must say so instead of presenting partial totals as complete.
   */
  truncated: boolean;
  coveredFrom: Date | null;
}

function emptyTotals(): DecisionTotals {
  return { total: 0, allowed: 0, redacted: 0, blocked: 0, failed: 0 };
}

function add(totals: DecisionTotals, decision: Decision): void {
  totals.total++;
  totals[decision]++;
}

export function percentile(sorted: readonly number[], p: number): number | null {
  if (sorted.length === 0) {
    return null;
  }
  const index = Math.min(sorted.length - 1, Math.max(0, Math.ceil((p / 100) * sorted.length) - 1));
  return sorted[index];
}

function countBy<T>(items: readonly T[], key: (item: T) => string | null): CountByName[] {
  const counts = new Map<string, number>();
  for (const item of items) {
    const name = key(item);
    if (name) {
      counts.set(name, (counts.get(name) ?? 0) + 1);
    }
  }
  return [...counts.entries()]
    .map(([name, count]) => ({ name, count }))
    .sort((a, b) => b.count - a.count);
}

/**
 * Aggregates gateway decisions over a time window. Pure: takes `now` so it is testable.
 * @param pageLimit the `limit` the events were fetched with, to detect truncation.
 */
export function summarizeTraffic(
  events: readonly GatewayEvent[],
  range: TimeRange,
  now: number,
  pageLimit: number,
): TrafficSummary {
  const from = now - range.durationMs;
  const inRange = events.filter((e) => {
    const t = e.occurredAt.getTime();
    return t >= from && t <= now;
  });

  const totals = emptyTotals();
  const starts = bucketStarts(range, now);
  const buckets: DecisionBucket[] = starts.map((start) => ({ start, ...emptyTotals() }));
  const firstStart = starts[0];

  for (const event of inRange) {
    add(totals, event.decision);
    const index = Math.floor((event.occurredAt.getTime() - firstStart) / range.bucketMs);
    if (index >= 0 && index < buckets.length) {
      add(buckets[index], event.decision);
    }
  }

  const latencies = inRange
    .map((e) => e.latencyMs)
    .filter((v): v is number => typeof v === 'number')
    .sort((a, b) => a - b);

  const entityCounts = new Map<string, { count: number; category: Finding['category'] }>();
  for (const event of inRange) {
    for (const f of [...event.requestFindings, ...event.responseFindings]) {
      const entry = entityCounts.get(f.label) ?? { count: 0, category: f.category };
      entry.count += f.count;
      entityCounts.set(f.label, entry);
    }
  }

  const oldest = events.reduce<number | null>((min, e) => {
    const t = e.occurredAt.getTime();
    return min === null || t < min ? t : min;
  }, null);

  return {
    range,
    totals,
    buckets,
    latency: {
      p50: percentile(latencies, 50),
      p95: percentile(latencies, 95),
      p99: percentile(latencies, 99),
      samples: latencies.length,
    },
    providers: countBy(inRange, (e) => e.provider),
    eventTypes: countBy(
      inRange.filter((e) => e.eventCategory !== 'clean'),
      (e) => e.eventType,
    ),
    entityTypes: [...entityCounts.entries()]
      .map(([name, v]) => ({ name, count: v.count, category: v.category }))
      .sort((a, b) => b.count - a.count),
    truncated: events.length >= pageLimit && oldest !== null && oldest > from,
    coveredFrom: oldest === null ? null : new Date(Math.max(oldest, from)),
  };
}

/** Share of `part` in `total` as a percentage string, e.g. "4.2%". */
export function share(part: number, total: number): string {
  if (total === 0) {
    return '0%';
  }
  const value = (part / total) * 100;
  return `${value < 10 ? value.toFixed(1) : Math.round(value)}%`;
}
