import { GatewayEvent } from './gateway-events';
import { percentile, share, summarizeTraffic } from './metrics';
import { timeRange } from './time-range';

const NOW = Date.UTC(2026, 11, 6, 12, 0, 0);

function event(
  minutesAgo: number,
  decision: GatewayEvent['decision'],
  latencyMs = 500,
): GatewayEvent {
  return {
    id: `${minutesAgo}-${decision}`,
    requestId: 'r',
    occurredAt: new Date(NOW - minutesAgo * 60_000),
    application: 'app',
    principalType: 'api_key',
    subject: 'k',
    user: null,
    provider: 'ollama',
    model: 'chat-default',
    eventType: decision === 'allowed' ? 'Clean request' : 'PII detected',
    eventCategory: decision === 'allowed' ? 'clean' : 'pii',
    decision,
    statusCode: 200,
    latencyMs,
    policyVersion: 1,
    requestFindings: [],
    responseFindings: [],
    requestAction: null,
    responseAction: null,
    reasons: [],
    transformations: [],
    error: null,
  };
}

describe('summarizeTraffic', () => {
  it('counts only events inside the window and buckets them', () => {
    const events = [
      event(5, 'allowed'),
      event(30, 'blocked'),
      event(50, 'redacted'),
      event(90, 'allowed'),
    ];
    const summary = summarizeTraffic(events, timeRange('1h'), NOW, 1000);

    expect(summary.totals).toEqual({ total: 3, allowed: 1, redacted: 1, blocked: 1, failed: 0 });
    expect(summary.buckets.reduce((sum, b) => sum + b.total, 0)).toBe(3);
    expect(summary.truncated).toBe(false);
  });

  it('flags a window the API page could not cover', () => {
    // A full page (limit 2) whose oldest row is newer than the 24h window start.
    const summary = summarizeTraffic(
      [event(10, 'allowed'), event(20, 'allowed')],
      timeRange('24h'),
      NOW,
      2,
    );
    expect(summary.truncated).toBe(true);
    expect(summary.coveredFrom?.getTime()).toBe(NOW - 20 * 60_000);
  });

  it('lists event types without clean requests', () => {
    const summary = summarizeTraffic(
      [event(1, 'allowed'), event(2, 'redacted')],
      timeRange('1h'),
      NOW,
      1000,
    );
    expect(summary.eventTypes).toEqual([{ name: 'PII detected', count: 1 }]);
  });
});

describe('percentile and share', () => {
  it('uses nearest-rank percentiles', () => {
    const sorted = Array.from({ length: 100 }, (_, i) => i + 1);
    expect(percentile(sorted, 50)).toBe(50);
    expect(percentile(sorted, 95)).toBe(95);
    expect(percentile([], 95)).toBeNull();
  });

  it('formats shares', () => {
    expect(share(1, 3)).toBe('33%');
    expect(share(1, 40)).toBe('2.5%');
    expect(share(0, 0)).toBe('0%');
  });
});
