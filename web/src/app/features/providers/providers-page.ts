import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ComponentHealth, PROVIDER_LABELS, consequenceOf } from '../../core/domain/health';
import { percentile } from '../../core/domain/metrics';
import { timeRange } from '../../core/domain/time-range';
import { GatewayHealthStore } from '../../core/state/gateway-health.store';
import { TrafficStore } from '../../core/state/traffic.store';
import { Chart } from '../../shared/charts/chart';
import {
  LatencyRow,
  latencyPercentileOption,
  rankedBarOption,
} from '../../shared/charts/chart-options';
import { ChartTheme } from '../../shared/charts/chart-theme';
import { Button } from '../../shared/ui/button';
import { Callout } from '../../shared/ui/callout';
import { Card } from '../../shared/ui/card';
import { formatDuration, formatInt } from '../../shared/ui/format';
import { Icons } from '../../shared/ui/icons';
import { PageHeader } from '../../shared/ui/page-header';
import { EmptyState, LoadingState } from '../../shared/ui/states';
import { StatusBadge } from '../../shared/ui/status-badge';

const WINDOW = timeRange('7d');

/** Settings section each provider reads on the server (appsettings, environment or vault). */
const CONFIG_SECTIONS: Record<string, string> = {
  ollama: 'Aegis:Providers:Ollama',
  vllm: 'Aegis:Providers:Vllm',
  bedrock: 'Aegis:Providers:Bedrock',
};

/** Providers outside Community need the more_providers license feature (README "Editions"). */
const LICENSED_PROVIDERS = new Set(['vllm', 'bedrock']);

interface ProviderRow {
  name: string;
  label: string;
  health: ComponentHealth | null;
  models: string[];
  requests: number;
  served: number;
  p50: number | null;
  p95: number | null;
  p99: number | null;
  configSection: string;
  licensed: boolean;
}

/** AI Providers: connection status, models in use, traffic and latency per provider (DESIGN.md §8). */
@Component({
  selector: 'aeg-providers-page',
  imports: [
    PageHeader,
    Card,
    Button,
    LucideDynamicIcon,
    StatusBadge,
    Chart,
    Callout,
    RouterLink,
    LoadingState,
    EmptyState,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-page-header
      heading="AI Providers"
      description="Model backends the gateway forwards to, with live health and the traffic they served."
    >
      <button aegButton size="sm" (click)="refresh()">
        <svg [lucideIcon]="icons.refresh" [size]="14" aria-hidden="true"></svg>
        Refresh
      </button>
    </aeg-page-header>

    <div class="flex flex-col gap-4">
      <aeg-callout tone="neutral" heading="Configured on the server">
        Provider endpoints and credentials are read from server configuration or your secret vault.
        Aegis never sends provider secrets to the console, and the admin API does not change them.
      </aeg-callout>

      <aeg-card
        heading="Providers"
        [description]="'Health is live; traffic covers ' + window.caption.toLowerCase()"
        [flush]="true"
      >
        @if (health.loading() || traffic.loading()) {
          <aeg-loading-state [rows]="3" label="Loading providers" />
        } @else if (rows().length === 0) {
          <aeg-empty-state
            heading="No providers"
            description="No provider health checks or traffic were found. Enable a provider in the server configuration."
            [icon]="icons.unplugged"
          />
        } @else {
          <div class="overflow-x-auto">
            <table class="aeg-table">
              <caption class="sr-only">
                AI providers
              </caption>
              <thead>
                <tr>
                  <th scope="col">Provider</th>
                  <th scope="col">Connection</th>
                  <th scope="col">Models in use</th>
                  <th scope="col" class="text-right">Requests</th>
                  <th scope="col" class="text-right">p95 latency</th>
                  <th scope="col">Configuration</th>
                </tr>
              </thead>
              <tbody>
                @for (p of rows(); track p.name) {
                  <tr>
                    <td>
                      <p class="font-medium text-fg">{{ p.label }}</p>
                      @if (p.licensed) {
                        <p class="text-meta text-fg-muted">Requires more_providers</p>
                      }
                    </td>
                    <td class="py-2.5 whitespace-normal">
                      @if (p.health; as h) {
                        <aeg-status-badge [status]="h.state" />
                        @if (h.description) {
                          <p class="mt-1 max-w-64 text-meta text-fg-muted">{{ h.description }}</p>
                        }
                        @if (consequence(h); as text) {
                          <p class="mt-0.5 max-w-64 text-meta text-fg-muted">{{ text }}</p>
                        }
                      } @else {
                        <aeg-status-badge status="disabled" label="Not enabled" />
                      }
                    </td>
                    <td>
                      <span class="flex flex-wrap gap-1">
                        @for (m of p.models; track m) {
                          <a
                            [routerLink]="'/infrastructure/routing'"
                            class="aeg-mono rounded border border-border px-1.5 py-px text-[11px] text-fg-muted hover:text-fg"
                            >{{ m }}</a
                          >
                        } @empty {
                          <span class="text-fg-subtle">—</span>
                        }
                      </span>
                    </td>
                    <td class="num text-right text-fg">
                      <a
                        class="aeg-link"
                        routerLink="/security/events"
                        [queryParams]="{ provider: p.name, range: '7d' }"
                        >{{ fmt(p.requests) }}</a
                      >
                    </td>
                    <td class="num text-right text-fg">{{ duration(p.p95) }}</td>
                    <td class="aeg-mono text-fg-muted">{{ p.configSection }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </aeg-card>

      <div class="grid grid-cols-1 gap-4 xl:grid-cols-2">
        <aeg-card
          heading="Provider usage"
          [description]="window.caption + ' · requests routed to each provider'"
        >
          @if (traffic.loading()) {
            <aeg-loading-state [rows]="4" [padded]="false" label="Loading provider usage" />
          } @else if (usage().length === 0) {
            <aeg-empty-state
              heading="No routed traffic"
              [description]="
                'No requests reached a provider in ' + window.caption.toLowerCase() + '.'
              "
            />
          } @else {
            <aeg-chart [option]="usageOption()" [height]="220" [ariaLabel]="usageAria()" />
          }
        </aeg-card>
        <aeg-card
          heading="Latency percentiles"
          [description]="window.caption + ' · served requests, end to end through Aegis'"
        >
          @if (traffic.loading()) {
            <aeg-loading-state [rows]="4" [padded]="false" label="Loading latency" />
          } @else if (latencyRows().length === 0) {
            <aeg-empty-state
              heading="No served requests"
              [description]="'Nothing was served in ' + window.caption.toLowerCase() + '.'"
            />
          } @else {
            <aeg-chart [option]="latencyOption()" [height]="220" [ariaLabel]="latencyAria()" />
          }
        </aeg-card>
      </div>
    </div>
  `,
})
export class ProvidersPage {
  protected readonly health = inject(GatewayHealthStore);
  protected readonly traffic = inject(TrafficStore);
  private readonly chartTheme = inject(ChartTheme);

  protected readonly icons = Icons;
  protected readonly window = WINDOW;

  protected readonly rows = computed<ProviderRow[]>(() => {
    const from = this.traffic.now() - WINDOW.durationMs;
    const events = this.traffic
      .events()
      .filter((e) => e.occurredAt.getTime() >= from && e.provider);
    const components = (this.health.health()?.components ?? []).filter(
      (c) => c.kind === 'provider',
    );
    const names = [
      ...new Set([...components.map((c) => c.name), ...events.map((e) => e.provider as string)]),
    ];

    return names
      .map((name) => {
        const own = events.filter((e) => e.provider === name);
        const served = own.filter((e) => e.decision === 'allowed' || e.decision === 'redacted');
        const latencies = served
          .map((e) => e.latencyMs)
          .filter((v): v is number => v !== null)
          .sort((a, b) => a - b);
        return {
          name,
          label: PROVIDER_LABELS[name] ?? name,
          health: components.find((c) => c.name === name) ?? null,
          models: [...new Set(own.map((e) => e.model).filter((m): m is string => !!m))].sort(),
          requests: own.length,
          served: served.length,
          p50: percentile(latencies, 50),
          p95: percentile(latencies, 95),
          p99: percentile(latencies, 99),
          configSection: CONFIG_SECTIONS[name] ?? `Aegis:Providers:${name}`,
          licensed: LICENSED_PROVIDERS.has(name),
        };
      })
      .sort((a, b) => b.requests - a.requests);
  });

  protected readonly usage = computed(() =>
    this.rows()
      .filter((r) => r.requests > 0)
      .map((r) => ({ name: r.label, count: r.requests })),
  );
  protected readonly latencyRows = computed<LatencyRow[]>(() =>
    this.rows()
      .filter((r) => r.served > 0)
      .map((r) => ({ name: r.label, p50: r.p50, p95: r.p95, p99: r.p99 })),
  );

  protected readonly usageOption = computed(() =>
    rankedBarOption(this.chartTheme.palette(), this.usage(), 'requests'),
  );
  protected readonly latencyOption = computed(() =>
    latencyPercentileOption(this.chartTheme.palette(), this.latencyRows()),
  );
  protected readonly usageAria = computed(
    () =>
      'Provider usage, last 7 days: ' +
      this.usage()
        .map((u) => `${u.name} ${u.count} requests`)
        .join(', '),
  );
  protected readonly latencyAria = computed(
    () =>
      'Latency percentiles, last 7 days: ' +
      this.latencyRows()
        .map(
          (r) =>
            `${r.name} p50 ${formatDuration(r.p50)}, p95 ${formatDuration(r.p95)}, p99 ${formatDuration(r.p99)}`,
        )
        .join('; '),
  );

  protected consequence = consequenceOf;
  protected fmt = formatInt;
  protected duration = formatDuration;

  protected refresh(): void {
    this.health.refresh();
    this.traffic.refresh();
  }
}
