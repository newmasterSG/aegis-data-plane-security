import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  linkedSignal,
  signal,
} from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { AegisApi } from '../../core/api/aegis-api';
import { SecurityEventRecord, SecuritySeverity } from '../../core/api/models';
import {
  EVENT_TYPE_LABELS,
  SEVERITIES,
  actorOf,
  eventTypeLabel,
  summarize,
} from '../../core/domain/control-events';
import { TIME_RANGE_OPTIONS, TimeRangeId, timeRange } from '../../core/domain/time-range';
import { ConnectionSettings } from '../../core/settings/connection-settings';
import { Overlays } from '../../shared/overlay/overlays';
import { Button } from '../../shared/ui/button';
import { Card } from '../../shared/ui/card';
import { Icons } from '../../shared/ui/icons';
import { PageHeader } from '../../shared/ui/page-header';
import { Pagination } from '../../shared/ui/pagination';
import { SegmentedControl } from '../../shared/ui/segmented-control';
import { EmptyState, ErrorState, LoadingState } from '../../shared/ui/states';
import { STATUS_SPECS, StatusBadge } from '../../shared/ui/status-badge';
import { Timestamp } from '../../shared/ui/timestamp';
import { AuditEventDrawer } from './audit-event-drawer';

const PAGE_SIZE = 25;

/**
 * Audit Logs: the security_events trail (/v1/admin/security-events). Who signed in or failed to, who changed
 * keys and policies, and when guardrails were down. Type, severity and window are filtered by the API.
 */
@Component({
  selector: 'aeg-audit-logs-page',
  imports: [
    PageHeader,
    Card,
    Button,
    LucideDynamicIcon,
    FormsModule,
    SegmentedControl,
    StatusBadge,
    Timestamp,
    Pagination,
    LoadingState,
    EmptyState,
    ErrorState,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-page-header
      heading="Audit Logs"
      description="Authentication, access, key, policy, guardrail and license events. Never contains prompts, secrets or full keys."
    >
      <aeg-segmented-control [options]="rangeOptions" [(value)]="rangeId" ariaLabel="Time range" />
      <button aegButton size="sm" (click)="events.reload()" [disabled]="events.isLoading()">
        <svg
          [lucideIcon]="icons.refresh"
          [size]="14"
          [class.animate-spin]="events.isLoading()"
          aria-hidden="true"
        ></svg>
        Refresh
      </button>
    </aeg-page-header>

    <aeg-card [flush]="true">
      <div
        class="flex flex-wrap items-end gap-3 border-b border-border p-4"
        role="search"
        aria-label="Filter audit events"
      >
        <div class="relative w-full sm:w-64">
          <label for="al-search" class="sr-only">Search</label>
          <svg
            [lucideIcon]="icons.search"
            [size]="16"
            class="pointer-events-none absolute top-2.5 left-3 text-fg-subtle"
            aria-hidden="true"
          ></svg>
          <input
            id="al-search"
            type="search"
            class="aeg-input pl-9"
            placeholder="Actor, IP, request ID"
            [ngModel]="query()"
            (ngModelChange)="query.set($event); page.set(0)"
          />
        </div>
        <div class="w-56">
          <label for="al-type" class="aeg-label">Event type</label>
          <select
            id="al-type"
            class="aeg-input"
            [ngModel]="type()"
            (ngModelChange)="type.set($event); page.set(0)"
          >
            <option value="">All event types</option>
            @for (t of types; track t[0]) {
              <option [value]="t[0]">{{ t[1] }}</option>
            }
          </select>
        </div>
        <div class="w-44">
          <label for="al-severity" class="aeg-label">Minimum severity</label>
          <select
            id="al-severity"
            class="aeg-input"
            [ngModel]="severity()"
            (ngModelChange)="severity.set($event); page.set(0)"
          >
            <option value="">Any severity</option>
            @for (s of severities; track s) {
              <option [value]="s">{{ severityLabel(s) }}</option>
            }
          </select>
        </div>
        <p class="num ml-auto self-center text-secondary text-fg-muted" aria-live="polite">
          {{ filtered().length }} events · {{ range().caption }}
        </p>
      </div>

      @if (events.isLoading() && !events.hasValue()) {
        <aeg-loading-state [rows]="8" label="Loading audit events" />
      } @else if (events.error()) {
        <aeg-error-state [error]="events.error()" (retry)="events.reload()" />
      } @else if (filtered().length === 0) {
        <aeg-empty-state
          heading="No audit events"
          [description]="'Nothing matches in ' + range().caption.toLowerCase() + '.'"
        />
      } @else {
        <div class="max-h-[calc(100vh-330px)] min-h-80 overflow-auto">
          <table class="aeg-table">
            <caption class="sr-only">
              Audit events, newest first. Select a row for details.
            </caption>
            <thead>
              <tr>
                <th scope="col">Timestamp</th>
                <th scope="col">Event</th>
                <th scope="col">Severity</th>
                <th scope="col">Actor</th>
                <th scope="col">Source IP</th>
                <th scope="col">Summary</th>
              </tr>
            </thead>
            <tbody>
              @for (e of pageRows(); track e.id) {
                <tr
                  class="is-interactive"
                  tabindex="0"
                  (click)="open(e)"
                  (keydown.enter)="open(e)"
                  (keydown.space)="$event.preventDefault(); open(e)"
                  [attr.aria-label]="label(e.event_type) + ', ' + e.severity + '. Open details'"
                >
                  <td class="text-fg-muted"><aeg-timestamp [value]="e.occurred_at" /></td>
                  <td class="text-fg">{{ label(e.event_type) }}</td>
                  <td><aeg-status-badge [status]="e.severity" /></td>
                  <td class="aeg-mono max-w-56 truncate text-fg-muted">{{ actor(e) ?? '—' }}</td>
                  <td class="aeg-mono text-fg-muted">{{ e.source_ip ?? '—' }}</td>
                  <td class="max-w-md truncate text-fg-muted" [title]="summary(e)">
                    {{ summary(e) || '—' }}
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <aeg-pagination [(page)]="page" [pageSize]="pageSize" [total]="filtered().length" />
      }
    </aeg-card>
  `,
})
export class AuditLogsPage {
  private readonly api = inject(AegisApi);
  private readonly settings = inject(ConnectionSettings);
  private readonly overlays = inject(Overlays);

  protected readonly icons = Icons;
  protected readonly rangeOptions = TIME_RANGE_OPTIONS;
  protected readonly types = Object.entries(EVENT_TYPE_LABELS);
  protected readonly severities = SEVERITIES;
  protected readonly pageSize = PAGE_SIZE;

  protected readonly rangeId = signal<TimeRangeId>('7d');
  protected readonly range = computed(() => timeRange(this.rangeId()));
  protected readonly type = signal('');
  protected readonly severity = signal<SecuritySeverity | ''>('');
  protected readonly query = signal('');
  /** Back to the first page whenever the window changes. */
  protected readonly page = linkedSignal({ source: this.rangeId, computation: () => 0 });

  protected readonly events = rxResource({
    params: () => ({
      revision: this.settings.revision(),
      type: this.type() || undefined,
      severity: this.severity() || undefined,
      since: new Date(Date.now() - this.range().durationMs).toISOString(),
    }),
    stream: ({ params }) =>
      this.api.securityEvents({
        type: params.type,
        severity: params.severity,
        since: params.since,
        limit: 1000,
      }),
  });

  protected readonly filtered = computed(() => {
    if (!this.events.hasValue()) {
      return [];
    }
    const q = this.query().trim().toLowerCase();
    return this.events
      .value()
      .filter(
        (e) =>
          !q ||
          [actorOf(e), e.source_ip, e.request_id, e.subject].some((v) =>
            v?.toLowerCase().includes(q),
          ),
      );
  });

  protected readonly pageRows = computed(() =>
    this.filtered().slice(this.page() * PAGE_SIZE, (this.page() + 1) * PAGE_SIZE),
  );

  protected label = eventTypeLabel;
  protected actor = actorOf;
  protected summary = summarize;

  protected severityLabel(s: SecuritySeverity): string {
    return `${STATUS_SPECS[s].label} or higher`;
  }

  protected open(event: SecurityEventRecord): void {
    this.overlays.drawer(AuditEventDrawer, event);
  }
}
