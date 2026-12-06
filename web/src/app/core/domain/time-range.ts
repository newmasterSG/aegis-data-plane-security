/** Time windows offered by metric screens. Every metric states its window (DESIGN.md §8, §9). */
export type TimeRangeId = '1h' | '24h' | '7d' | '30d';

export interface TimeRange {
  id: TimeRangeId;
  label: string;
  /** Short form for chips and metric captions, e.g. "Last 24 hours". */
  caption: string;
  durationMs: number;
  bucketMs: number;
  /** Unit of one chart bucket, for axis names: "requests / hour". */
  bucketLabel: string;
}

const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;

export const TIME_RANGES: readonly TimeRange[] = [
  {
    id: '1h',
    label: '1h',
    caption: 'Last hour',
    durationMs: HOUR,
    bucketMs: 5 * MINUTE,
    bucketLabel: '5 min',
  },
  {
    id: '24h',
    label: '24h',
    caption: 'Last 24 hours',
    durationMs: DAY,
    bucketMs: HOUR,
    bucketLabel: 'hour',
  },
  {
    id: '7d',
    label: '7d',
    caption: 'Last 7 days',
    durationMs: 7 * DAY,
    bucketMs: 6 * HOUR,
    bucketLabel: '6 h',
  },
  {
    id: '30d',
    label: '30d',
    caption: 'Last 30 days',
    durationMs: 30 * DAY,
    bucketMs: DAY,
    bucketLabel: 'day',
  },
];

export const TIME_RANGE_OPTIONS = TIME_RANGES.map((r) => ({
  value: r.id,
  label: r.label,
  ariaLabel: r.caption,
}));

export function timeRange(id: TimeRangeId): TimeRange {
  return TIME_RANGES.find((r) => r.id === id) ?? TIME_RANGES[1];
}

/** Bucket start times covering [now - duration, now], aligned to the bucket size. */
export function bucketStarts(range: TimeRange, now: number): number[] {
  const end = Math.floor(now / range.bucketMs) * range.bucketMs;
  const count = Math.ceil(range.durationMs / range.bucketMs);
  return Array.from({ length: count }, (_, i) => end - (count - 1 - i) * range.bucketMs);
}
