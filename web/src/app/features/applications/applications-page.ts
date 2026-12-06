import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { apiKeyState } from '../../core/domain/api-keys';
import { share } from '../../core/domain/metrics';
import { timeRange } from '../../core/domain/time-range';
import { TrafficStore } from '../../core/state/traffic.store';
import { Button } from '../../shared/ui/button';
import { Card } from '../../shared/ui/card';
import { formatInt } from '../../shared/ui/format';
import { Icons } from '../../shared/ui/icons';
import { PageHeader } from '../../shared/ui/page-header';
import { EmptyState, ErrorState, LoadingState } from '../../shared/ui/states';
import { StatusBadge } from '../../shared/ui/status-badge';
import { SortHeader, TableSort } from '../../shared/ui/table-sort';
import { Timestamp } from '../../shared/ui/timestamp';

const WINDOW = timeRange('7d');

type Column = 'name' | 'requests' | 'blocked' | 'redacted' | 'lastSeen';

interface AppRow {
  id: string;
  name: string;
  state: ReturnType<typeof apiKeyState>;
  piiPassthrough: boolean;
  requests: number;
  blocked: number;
  redacted: number;
  lastSeen: Date | null;
}

/**
 * Applications: services and agents calling the gateway, one per API key with chat:invoke, with what Aegis did
 * to their traffic. People signing in through Keycloak appear in Security Events under User.
 */
@Component({
  selector: 'aeg-applications-page',
  imports: [
    PageHeader,
    Card,
    Button,
    LucideDynamicIcon,
    StatusBadge,
    Timestamp,
    SortHeader,
    RouterLink,
    LoadingState,
    EmptyState,
    ErrorState,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-page-header
      heading="Applications"
      description="Services and agents that call the gateway with an API key, and how their traffic was handled."
    >
      <a aegButton size="sm" routerLink="/management/api-keys">
        <svg [lucideIcon]="icons.apiKeys" [size]="14" aria-hidden="true"></svg>
        Manage keys
      </a>
    </aeg-page-header>

    <aeg-card
      [heading]="'Applications'"
      [description]="'Traffic columns cover ' + window.caption.toLowerCase()"
      [flush]="true"
    >
      @if (traffic.loading()) {
        <aeg-loading-state [rows]="6" label="Loading applications" />
      } @else if (traffic.error()) {
        <aeg-error-state [error]="traffic.error()" (retry)="traffic.refresh()" />
      } @else if (rows().length === 0) {
        <aeg-empty-state
          heading="No applications"
          description="Applications appear here once an API key with the chat:invoke scope exists. Listing keys needs apikey:manage."
          [icon]="icons.applications"
        >
          <a aegButton size="sm" routerLink="/management/api-keys">Go to API Keys</a>
        </aeg-empty-state>
      } @else {
        <div class="overflow-x-auto">
          <table class="aeg-table">
            <caption class="sr-only">
              Applications and their gateway traffic,
              {{
                window.caption
              }}
            </caption>
            <thead>
              <tr>
                <th scope="col" [attr.aria-sort]="sort.ariaSort('name')">
                  <aeg-sort-header [sort]="sort" column="name" label="Application" />
                </th>
                <th scope="col">Key status</th>
                <th scope="col">Data handling</th>
                <th scope="col" class="text-right" [attr.aria-sort]="sort.ariaSort('requests')">
                  <aeg-sort-header [sort]="sort" column="requests" label="Requests" />
                </th>
                <th scope="col" class="text-right" [attr.aria-sort]="sort.ariaSort('blocked')">
                  <aeg-sort-header [sort]="sort" column="blocked" label="Blocked" />
                </th>
                <th scope="col" class="text-right" [attr.aria-sort]="sort.ariaSort('redacted')">
                  <aeg-sort-header [sort]="sort" column="redacted" label="Redacted" />
                </th>
                <th scope="col" [attr.aria-sort]="sort.ariaSort('lastSeen')">
                  <aeg-sort-header [sort]="sort" column="lastSeen" label="Last request" />
                </th>
              </tr>
            </thead>
            <tbody>
              @for (app of rows(); track app.id) {
                <tr>
                  <td class="font-medium text-fg">{{ app.name }}</td>
                  <td><aeg-status-badge [status]="app.state" /></td>
                  <td>
                    @if (app.piiPassthrough) {
                      <aeg-status-badge status="warning" label="PII passthrough" />
                    } @else {
                      <span class="text-fg-muted">PII pseudonymized</span>
                    }
                  </td>
                  <td class="num text-right">
                    <a
                      class="aeg-link"
                      routerLink="/security/events"
                      [queryParams]="{ application: app.name, range: '7d' }"
                      >{{ fmt(app.requests) }}</a
                    >
                  </td>
                  <td
                    class="num text-right"
                    [class.text-danger-fg]="app.blocked > 0"
                    [class.text-fg-muted]="app.blocked === 0"
                  >
                    {{ fmt(app.blocked) }}
                    <span class="text-meta text-fg-muted">{{
                      pct(app.blocked, app.requests)
                    }}</span>
                  </td>
                  <td
                    class="num text-right"
                    [class.text-warning-fg]="app.redacted > 0"
                    [class.text-fg-muted]="app.redacted === 0"
                  >
                    {{ fmt(app.redacted) }}
                    <span class="text-meta text-fg-muted">{{
                      pct(app.redacted, app.requests)
                    }}</span>
                  </td>
                  <td class="text-fg-muted">
                    @if (app.lastSeen) {
                      <aeg-timestamp [value]="app.lastSeen" format="relative" />
                    } @else {
                      No traffic
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    </aeg-card>
  `,
})
export class ApplicationsPage {
  protected readonly traffic = inject(TrafficStore);
  protected readonly icons = Icons;
  protected readonly window = WINDOW;

  protected readonly sort = new TableSort<AppRow, Column>(
    {
      name: (a) => a.name,
      requests: (a) => a.requests,
      blocked: (a) => a.blocked,
      redacted: (a) => a.redacted,
      lastSeen: (a) => a.lastSeen?.getTime() ?? 0,
    },
    'requests',
  );

  protected readonly rows = computed(() => {
    const now = this.traffic.now();
    const from = now - WINDOW.durationMs;
    const events = this.traffic
      .events()
      .filter((e) => e.principalType === 'api_key' && e.occurredAt.getTime() >= from);

    const rows = this.traffic
      .keys()
      .filter((k) => k.scopes.includes('chat:invoke'))
      .map<AppRow>((key) => {
        const own = events.filter((e) => e.subject === key.id);
        return {
          id: key.id,
          name: key.name,
          state: apiKeyState(key, now),
          piiPassthrough: key.scopes.includes('pii:allow'),
          requests: own.length,
          blocked: own.filter((e) => e.decision === 'blocked').length,
          redacted: own.filter((e) => e.decision === 'redacted').length,
          lastSeen: own[0]?.occurredAt ?? null,
        };
      });
    return this.sort.apply(rows);
  });

  protected fmt = formatInt;

  protected pct(part: number, total: number): string {
    return total ? share(part, total) : '';
  }
}
