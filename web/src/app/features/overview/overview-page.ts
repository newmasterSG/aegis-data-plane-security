import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { GatewayEvent } from '../../core/domain/gateway-events';
import { consequenceOf } from '../../core/domain/health';
import { share, summarizeTraffic } from '../../core/domain/metrics';
import { TIME_RANGE_OPTIONS, TimeRangeId, timeRange } from '../../core/domain/time-range';
import { GatewayHealthStore } from '../../core/state/gateway-health.store';
import { AUDIT_PAGE_LIMIT, TrafficStore } from '../../core/state/traffic.store';
import { Chart } from '../../shared/charts/chart';
import {
  decisionStackOption,
  rankedBarOption,
  requestVolumeOption,
} from '../../shared/charts/chart-options';
import { ChartTheme } from '../../shared/charts/chart-theme';
import { Overlays } from '../../shared/overlay/overlays';
import { Button } from '../../shared/ui/button';
import { Callout } from '../../shared/ui/callout';
import { Card } from '../../shared/ui/card';
import { formatDateTime, formatDuration, formatInt } from '../../shared/ui/format';
import { Icons } from '../../shared/ui/icons';
import { MetricTile } from '../../shared/ui/metric-tile';
import { PageHeader } from '../../shared/ui/page-header';
import { SegmentedControl } from '../../shared/ui/segmented-control';
import { EmptyState, ErrorState, LoadingState } from '../../shared/ui/states';
import { STATUS_SPECS, StatusBadge } from '../../shared/ui/status-badge';
import { Timestamp } from '../../shared/ui/timestamp';
import { EventDetailDrawer } from '../security-events/event-detail-drawer';

/** Overview: the current security state of Aegis at a glance (DESIGN.md §8). */
@Component({
  selector: 'aeg-overview-page',
  imports: [
    PageHeader,
    SegmentedControl,
    Button,
    LucideDynamicIcon,
    MetricTile,
    Card,
    Chart,
    Callout,
    StatusBadge,
    Timestamp,
    RouterLink,
    LoadingState,
    EmptyState,
    ErrorState,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-page-header heading="Overview" description="Current security state of the Aegis gateway.">
      <aeg-segmented-control [options]="rangeOptions" [(value)]="rangeId" ariaLabel="Time range" />
      <button aegButton size="sm" (click)="refresh()" [disabled]="traffic.refreshing()">
        <svg
          [lucideIcon]="icons.refresh"
          [size]="14"
          [class.animate-spin]="traffic.refreshing()"
          aria-hidden="true"
        ></svg>
        Refresh
      </button>
    </aeg-page-header>

    <div class="flex flex-col gap-4">
      @if (guardrailsDown().length) {
        <aeg-callout tone="danger" heading="Guardrail offline: requests are failing closed">
          {{ guardrailsDown().join(', ') }} cannot be reached. Aegis refuses traffic with
          <span class="aeg-mono">503 guardrail_unavailable</span> instead of forwarding unchecked
          prompts.
        </aeg-callout>
      }
      @if (traffic.error()) {
        <aeg-card><aeg-error-state [error]="traffic.error()" (retry)="refresh()" /></aeg-card>
      }
      @if (summary()?.truncated) {
        <aeg-callout tone="info" heading="Partial window">
          Metrics cover the latest {{ pageLimit }} decisions, from {{ coveredFrom() }}. Older
          requests in {{ range().caption.toLowerCase() }} are not included.
        </aeg-callout>
      }

      <!-- Headline metrics -->
      <section
        aria-label="Key metrics"
        class="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-5"
      >
        <aeg-metric-tile
          label="Gateway health"
          [value]="healthValue()"
          [detail]="healthDetail()"
          [tone]="healthTone()"
          [icon]="healthIcon()"
          [caption]="healthCaption()"
          [loading]="health.loading()"
          link="/infrastructure/providers"
        />
        <aeg-metric-tile
          label="Total AI requests"
          [value]="fmt(summary()?.totals?.total)"
          [detail]="latencyDetail()"
          [icon]="icons.events"
          [caption]="range().caption"
          [loading]="traffic.loading()"
          link="/security/events"
          [linkParams]="{ range: rangeId() }"
        />
        <aeg-metric-tile
          label="Blocked requests"
          [value]="fmt(summary()?.totals?.blocked)"
          [detail]="shareOf('blocked')"
          tone="danger"
          [icon]="icons.blocked"
          [caption]="range().caption"
          [loading]="traffic.loading()"
          link="/security/events"
          [linkParams]="{ decision: 'blocked', range: rangeId() }"
        />
        <aeg-metric-tile
          label="Redacted requests"
          [value]="fmt(summary()?.totals?.redacted)"
          [detail]="shareOf('redacted')"
          tone="warning"
          [icon]="icons.redacted"
          [caption]="range().caption"
          [loading]="traffic.loading()"
          link="/security/events"
          [linkParams]="{ decision: 'redacted', range: rangeId() }"
        />
        <aeg-metric-tile
          label="Active providers"
          [value]="providersValue()"
          [detail]="providersDetail()"
          [tone]="providersTone()"
          [icon]="icons.providers"
          caption="Live health check"
          [loading]="health.loading()"
          link="/infrastructure/providers"
        />
      </section>

      <!-- Volume + components -->
      <div class="grid grid-cols-1 gap-4 xl:grid-cols-3">
        <aeg-card
          class="xl:col-span-2"
          heading="Request volume"
          [description]="range().caption + ' · requests per ' + range().bucketLabel"
        >
          @if (traffic.loading()) {
            <aeg-loading-state [rows]="6" [padded]="false" label="Loading request volume" />
          } @else if (summary(); as s) {
            <aeg-chart [option]="volumeOption()" [height]="260" [ariaLabel]="volumeAria()" />
          }
        </aeg-card>

        <aeg-card heading="Gateway components" description="Live from /health, polled every 30 s">
          @if (health.loading()) {
            <aeg-loading-state [rows]="5" [padded]="false" label="Loading component health" />
          } @else if (health.error()) {
            <aeg-callout tone="danger" heading="Health endpoint unreachable">
              The console cannot reach <span class="aeg-mono">/health</span>. Treat the gateway as
              offline.
            </aeg-callout>
          } @else {
            <ul class="-my-1 divide-y divide-border-subtle">
              @for (c of health.health()?.components ?? []; track c.name) {
                <li class="py-2.5">
                  <div class="flex items-center justify-between gap-3">
                    <div class="min-w-0">
                      <p class="truncate text-secondary font-medium text-fg">{{ c.label }}</p>
                      <p class="text-meta text-fg-muted capitalize">{{ c.kind }}</p>
                    </div>
                    <aeg-status-badge [status]="c.state" />
                  </div>
                  @if (consequence(c); as text) {
                    <p class="mt-1.5 text-meta text-fg-muted">{{ text }}</p>
                  }
                </li>
              }
            </ul>
          }
        </aeg-card>
      </div>

      <!-- Decisions + detections -->
      <div class="grid grid-cols-1 gap-4 xl:grid-cols-3">
        <aeg-card
          class="xl:col-span-2"
          heading="Decisions"
          [description]="
            range().caption + ' · requests per ' + range().bucketLabel + ' by final decision'
          "
        >
          @if (traffic.loading()) {
            <aeg-loading-state [rows]="6" [padded]="false" label="Loading decisions" />
          } @else if (summary()) {
            <aeg-chart [option]="decisionOption()" [height]="260" [ariaLabel]="decisionAria()" />
          }
        </aeg-card>

        <aeg-card
          heading="Detections by type"
          [description]="range().caption + ' · requests, excluding clean ones'"
        >
          @if (traffic.loading()) {
            <aeg-loading-state [rows]="6" [padded]="false" label="Loading detections" />
          } @else if (topEventTypes().length === 0) {
            <aeg-empty-state
              heading="No detections"
              [description]="
                'Nothing was blocked, redacted or failed in ' + range().caption.toLowerCase() + '.'
              "
              [icon]="icons.allowed"
            />
          } @else {
            <aeg-chart
              [option]="detectionsOption()"
              [height]="260"
              [ariaLabel]="detectionsAria()"
            />
          }
        </aeg-card>
      </div>

      <!-- Recent security events -->
      <aeg-card
        heading="Recent security events"
        description="Latest requests that were blocked, redacted or failed closed"
        [flush]="true"
      >
        <a card-actions routerLink="/security/events" class="aeg-link text-secondary">View all</a>
        @if (traffic.loading()) {
          <aeg-loading-state [rows]="6" label="Loading recent events" />
        } @else if (recent().length === 0) {
          <aeg-empty-state
            heading="No security events"
            description="Every request in this window was allowed unchanged."
            [icon]="icons.allowed"
          />
        } @else {
          <div class="overflow-x-auto">
            <table class="aeg-table">
              <caption class="sr-only">
                Recent security events. Select a row for details.
              </caption>
              <thead>
                <tr>
                  <th scope="col">Timestamp</th>
                  <th scope="col">Application</th>
                  <th scope="col">User</th>
                  <th scope="col">Provider</th>
                  <th scope="col">Event type</th>
                  <th scope="col">Decision</th>
                </tr>
              </thead>
              <tbody>
                @for (event of recent(); track event.id) {
                  <tr
                    class="is-interactive"
                    tabindex="0"
                    [attr.aria-label]="event.eventType + ', ' + label(event) + '. Open details'"
                    (click)="open(event)"
                    (keydown.enter)="open(event)"
                    (keydown.space)="$event.preventDefault(); open(event)"
                  >
                    <td class="text-fg-muted"><aeg-timestamp [value]="event.occurredAt" /></td>
                    <td class="max-w-56 truncate text-fg">{{ event.application ?? '—' }}</td>
                    <td class="max-w-56 truncate" [class.text-fg-subtle]="!event.user">
                      {{ event.user ?? 'Service' }}
                    </td>
                    <td class="text-fg-muted">{{ event.provider ?? '—' }}</td>
                    <td class="text-fg">{{ event.eventType }}</td>
                    <td><aeg-status-badge [status]="event.decision" /></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </aeg-card>
    </div>
  `,
})
export class OverviewPage {
  protected readonly traffic = inject(TrafficStore);
  protected readonly health = inject(GatewayHealthStore);
  private readonly chartTheme = inject(ChartTheme);
  private readonly overlays = inject(Overlays);

  protected readonly icons = Icons;
  protected readonly rangeOptions = TIME_RANGE_OPTIONS;
  protected readonly pageLimit = AUDIT_PAGE_LIMIT;
  protected readonly rangeId = signal<TimeRangeId>('24h');
  protected readonly range = computed(() => timeRange(this.rangeId()));

  protected readonly summary = computed(() =>
    this.traffic.ready()
      ? summarizeTraffic(this.traffic.events(), this.range(), this.traffic.now(), AUDIT_PAGE_LIMIT)
      : null,
  );

  protected readonly coveredFrom = computed(() => formatDateTime(this.summary()?.coveredFrom));

  // --- health tiles ------------------------------------------------------------------------------------------
  protected readonly healthValue = computed(() => {
    const state = this.health.state();
    return state ? STATUS_SPECS[state].label : '—';
  });
  protected readonly healthTone = computed(() => {
    const state = this.health.state();
    return state === 'healthy'
      ? 'success'
      : state === 'degraded'
        ? 'warning'
        : state === 'offline'
          ? 'danger'
          : 'neutral';
  });
  protected readonly healthIcon = computed(
    () => STATUS_SPECS[this.health.state() ?? 'healthy'].icon,
  );
  protected readonly healthDetail = computed(() => {
    const components = this.health.health()?.components ?? [];
    const unhealthy = components.filter((c) => c.state !== 'healthy').length;
    return components.length
      ? `${components.length - unhealthy}/${components.length} components healthy`
      : null;
  });
  protected readonly healthCaption = computed(() => {
    const at = this.health.health()?.checkedAt;
    return at
      ? `Checked ${at.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}`
      : 'Live health check';
  });
  protected readonly guardrailsDown = computed(() =>
    (this.health.health()?.components ?? [])
      .filter((c) => c.kind === 'guardrail' && c.state === 'offline')
      .map((c) => c.label),
  );

  private readonly providerComponents = computed(() =>
    (this.health.health()?.components ?? []).filter((c) => c.kind === 'provider'),
  );
  protected readonly providersValue = computed(() => {
    const all = this.providerComponents();
    return all.length ? `${all.filter((c) => c.state === 'healthy').length} / ${all.length}` : '—';
  });
  protected readonly providersDetail = computed(() => {
    const degraded = this.providerComponents().filter((c) => c.state !== 'healthy');
    return degraded.length ? `${degraded.map((c) => c.label).join(', ')} not healthy` : null;
  });
  protected readonly providersTone = computed(() =>
    this.providerComponents().some((c) => c.state !== 'healthy') ? 'warning' : 'neutral',
  );

  // --- traffic tiles -----------------------------------------------------------------------------------------
  protected readonly latencyDetail = computed(() => {
    const p95 = this.summary()?.latency.p95;
    return p95 === null || p95 === undefined ? null : `p95 ${formatDuration(p95)}`;
  });

  protected shareOf(key: 'blocked' | 'redacted'): string | null {
    const totals = this.summary()?.totals;
    return totals ? `${share(totals[key], totals.total)} of requests` : null;
  }

  protected fmt(value: number | undefined): string {
    return formatInt(value ?? null);
  }

  // --- charts ------------------------------------------------------------------------------------------------
  protected readonly volumeOption = computed(() =>
    requestVolumeOption(
      this.chartTheme.palette(),
      this.summary()?.buckets ?? [],
      this.range().bucketLabel,
    ),
  );
  protected readonly decisionOption = computed(() =>
    decisionStackOption(
      this.chartTheme.palette(),
      this.summary()?.buckets ?? [],
      this.range().bucketLabel,
    ),
  );
  protected readonly topEventTypes = computed(() => (this.summary()?.eventTypes ?? []).slice(0, 6));
  protected readonly detectionsOption = computed(() =>
    rankedBarOption(this.chartTheme.palette(), this.topEventTypes(), 'requests'),
  );

  protected readonly volumeAria = computed(() => {
    const s = this.summary();
    if (!s) {
      return 'Request volume';
    }
    const peak = Math.max(0, ...s.buckets.map((b) => b.total));
    return `Request volume, ${s.range.caption}: ${formatInt(s.totals.total)} requests, peak ${formatInt(peak)} per ${s.range.bucketLabel}.`;
  });
  protected readonly decisionAria = computed(() => {
    const t = this.summary()?.totals;
    return t
      ? `Decisions, ${this.range().caption}: ${formatInt(t.allowed)} allowed, ${formatInt(t.redacted)} redacted, ${formatInt(t.blocked)} blocked, ${formatInt(t.failed)} failed closed.`
      : 'Decisions';
  });
  protected readonly detectionsAria = computed(
    () =>
      `Detections by type, ${this.range().caption}: ` +
      this.topEventTypes()
        .map((r) => `${r.name} ${r.count}`)
        .join(', '),
  );

  // --- recent events -----------------------------------------------------------------------------------------
  protected readonly recent = computed(() => {
    const from = this.traffic.now() - this.range().durationMs;
    return this.traffic
      .events()
      .filter((e) => e.decision !== 'allowed' && e.occurredAt.getTime() >= from)
      .slice(0, 8);
  });

  protected consequence = consequenceOf;

  protected label(event: GatewayEvent): string {
    return STATUS_SPECS[event.decision].label;
  }

  protected refresh(): void {
    this.traffic.refresh();
    this.health.refresh();
  }

  protected open(event: GatewayEvent): void {
    this.overlays.drawer(EventDetailDrawer, event);
  }
}
