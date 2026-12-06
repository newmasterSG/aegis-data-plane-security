import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { timeRange } from '../../core/domain/time-range';
import { TrafficStore } from '../../core/state/traffic.store';
import { Card } from '../../shared/ui/card';
import { formatInt } from '../../shared/ui/format';
import { Icons } from '../../shared/ui/icons';
import { PageHeader } from '../../shared/ui/page-header';
import { EmptyState, LoadingState } from '../../shared/ui/states';
import { StatusBadge } from '../../shared/ui/status-badge';
import { Timestamp } from '../../shared/ui/timestamp';
import { Unavailable } from '../../shared/ui/unavailable';

const WINDOW = timeRange('7d');

interface RouteRow {
  model: string;
  provider: string | null;
  requests: number;
  lastSeen: Date;
}

/**
 * Model Routing. Routes (model alias -> provider) live in the model_routes table and are created by the server
 * (`seed-dev`, migrations). The admin API does not expose them yet, so this screen is read-only and shows the
 * routes observed in gateway traffic.
 */
@Component({
  selector: 'aeg-model-routing-page',
  imports: [PageHeader, Card, Unavailable, StatusBadge, Timestamp, LoadingState, EmptyState],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-page-header
      heading="Model Routing"
      description="Which provider serves each model alias that callers request."
    />

    <div class="flex flex-col gap-4">
      <aeg-unavailable
        heading="Route management is not available in the console yet"
        reason="Routes are stored in the model_routes table and managed on the server. The admin API does not expose them, so they cannot be edited here."
        [icon]="icons.routing"
      />

      <aeg-card
        heading="Observed routes"
        [description]="'Model aliases seen in gateway traffic, ' + window.caption.toLowerCase()"
        [flush]="true"
      >
        @if (traffic.loading()) {
          <aeg-loading-state [rows]="4" label="Loading observed routes" />
        } @else if (rows().length === 0) {
          <aeg-empty-state
            heading="No traffic"
            [description]="'No model requests in ' + window.caption.toLowerCase() + '.'"
          />
        } @else {
          <div class="overflow-x-auto">
            <table class="aeg-table">
              <caption class="sr-only">
                Model aliases observed in traffic
              </caption>
              <thead>
                <tr>
                  <th scope="col">Model alias</th>
                  <th scope="col">Provider</th>
                  <th scope="col">Route</th>
                  <th scope="col" class="text-right">Requests</th>
                  <th scope="col">Last request</th>
                </tr>
              </thead>
              <tbody>
                @for (r of rows(); track r.model + r.provider) {
                  <tr>
                    <td class="aeg-mono text-fg">{{ r.model }}</td>
                    <td class="text-fg-muted">{{ r.provider ?? '—' }}</td>
                    <td>
                      @if (r.provider) {
                        <aeg-status-badge status="active" label="Routed" />
                      } @else {
                        <aeg-status-badge status="blocked" label="Unknown alias" />
                      }
                    </td>
                    <td class="num text-right text-fg">{{ fmt(r.requests) }}</td>
                    <td class="text-fg-muted">
                      <aeg-timestamp [value]="r.lastSeen" format="relative" />
                    </td>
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
export class ModelRoutingPage {
  protected readonly traffic = inject(TrafficStore);
  protected readonly icons = Icons;
  protected readonly window = WINDOW;

  protected readonly rows = computed<RouteRow[]>(() => {
    const from = this.traffic.now() - WINDOW.durationMs;
    const routes = new Map<string, RouteRow>();
    for (const e of this.traffic.events()) {
      if (!e.model || e.occurredAt.getTime() < from) {
        continue;
      }
      const key = `${e.model}|${e.provider ?? ''}`;
      const row = routes.get(key);
      if (row) {
        row.requests++;
      } else {
        routes.set(key, {
          model: e.model,
          provider: e.provider,
          requests: 1,
          lastSeen: e.occurredAt,
        });
      }
    }
    return [...routes.values()].sort((a, b) => b.requests - a.requests);
  });

  protected fmt = formatInt;
}
