import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  linkedSignal,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { DECISIONS, Decision, GatewayEvent } from '../../core/domain/gateway-events';
import { TIME_RANGE_OPTIONS, TimeRangeId, timeRange } from '../../core/domain/time-range';
import { TrafficStore } from '../../core/state/traffic.store';
import { Overlays } from '../../shared/overlay/overlays';
import { Button } from '../../shared/ui/button';
import { Card } from '../../shared/ui/card';
import { Icons } from '../../shared/ui/icons';
import { PageHeader } from '../../shared/ui/page-header';
import { Pagination } from '../../shared/ui/pagination';
import { SegmentedControl } from '../../shared/ui/segmented-control';
import { EmptyState, ErrorState, LoadingState } from '../../shared/ui/states';
import { STATUS_SPECS, StatusBadge } from '../../shared/ui/status-badge';
import { SortHeader, TableSort } from '../../shared/ui/table-sort';
import { Timestamp } from '../../shared/ui/timestamp';
import { EventDetailDrawer } from './event-detail-drawer';

type Column = 'time' | 'application' | 'user' | 'provider' | 'type' | 'decision';

const DECISION_ORDER: Record<Decision, number> = { blocked: 0, failed: 1, redacted: 2, allowed: 3 };
const PAGE_SIZE = 25;

/**
 * Security Events: every gateway decision, for investigation (DESIGN.md §8). Source: /v1/admin/audit-events.
 * Query params `decision`, `application`, `provider` and `range` preselect filters, so other screens can link here.
 */
@Component({
  selector: 'aeg-security-events-page',
  imports: [
    PageHeader,
    Card,
    Button,
    FormsModule,
    LucideDynamicIcon,
    SegmentedControl,
    StatusBadge,
    Timestamp,
    SortHeader,
    Pagination,
    LoadingState,
    EmptyState,
    ErrorState,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-page-header
      heading="Security Events"
      description="Every decision the gateway made: who called, what was found and what Aegis did about it."
    >
      <aeg-segmented-control [options]="rangeOptions" [(value)]="rangeId" ariaLabel="Time range" />
      <button aegButton size="sm" (click)="traffic.refresh()" [disabled]="traffic.refreshing()">
        <svg
          [lucideIcon]="icons.refresh"
          [size]="14"
          [class.animate-spin]="traffic.refreshing()"
          aria-hidden="true"
        ></svg>
        Refresh
      </button>
    </aeg-page-header>

    <aeg-card [flush]="true">
      <!-- Filters -->
      <div
        class="flex flex-wrap items-end gap-3 border-b border-border p-4"
        role="search"
        aria-label="Filter security events"
      >
        <div class="relative w-full sm:w-72">
          <label for="ev-search" class="sr-only">Search</label>
          <svg
            [lucideIcon]="icons.search"
            [size]="16"
            class="pointer-events-none absolute top-2.5 left-3 text-fg-subtle"
            aria-hidden="true"
          ></svg>
          <input
            id="ev-search"
            type="search"
            class="aeg-input pl-9"
            placeholder="Request ID, application, user, model"
            [ngModel]="query()"
            (ngModelChange)="query.set($event); page.set(0)"
          />
        </div>
        <div class="w-40">
          <label for="ev-decision" class="aeg-label">Decision</label>
          <select
            id="ev-decision"
            class="aeg-input"
            [ngModel]="decisionFilter()"
            (ngModelChange)="decisionFilter.set($event); page.set(0)"
          >
            <option value="">All decisions</option>
            @for (d of decisions; track d) {
              <option [value]="d">{{ decisionLabel(d) }}</option>
            }
          </select>
        </div>
        <div class="w-48">
          <label for="ev-type" class="aeg-label">Event type</label>
          <select
            id="ev-type"
            class="aeg-input"
            [ngModel]="typeFilter()"
            (ngModelChange)="typeFilter.set($event); page.set(0)"
          >
            <option value="">All event types</option>
            @for (t of eventTypes(); track t) {
              <option [value]="t">{{ t }}</option>
            }
          </select>
        </div>
        <div class="w-40">
          <label for="ev-provider" class="aeg-label">Provider</label>
          <select
            id="ev-provider"
            class="aeg-input"
            [ngModel]="providerFilter()"
            (ngModelChange)="providerFilter.set($event); page.set(0)"
          >
            <option value="">All providers</option>
            @for (p of providers(); track p) {
              <option [value]="p">{{ p }}</option>
            }
          </select>
        </div>
        @if (hasFilters()) {
          <button aegButton variant="ghost" size="sm" (click)="clearFilters()">
            Clear filters
          </button>
        }
        <p class="num ml-auto self-center text-secondary text-fg-muted" aria-live="polite">
          {{ filtered().length }} events · {{ range().caption }}
        </p>
      </div>

      @if (traffic.loading()) {
        <aeg-loading-state [rows]="8" label="Loading security events" />
      } @else if (traffic.error()) {
        <aeg-error-state [error]="traffic.error()" (retry)="traffic.refresh()" />
      } @else if (filtered().length === 0) {
        <aeg-empty-state
          heading="No events match"
          [description]="
            hasFilters()
              ? 'Try a wider time range or clear the filters.'
              : 'No gateway traffic in ' + range().caption.toLowerCase() + '.'
          "
        >
          @if (hasFilters()) {
            <button aegButton size="sm" (click)="clearFilters()">Clear filters</button>
          }
        </aeg-empty-state>
      } @else {
        <div class="max-h-[calc(100vh-330px)] min-h-80 overflow-auto">
          <table class="aeg-table">
            <caption class="sr-only">
              Security events,
              {{
                range().caption
              }}. Select a row for details.
            </caption>
            <thead>
              <tr>
                <th scope="col" [attr.aria-sort]="sort.ariaSort('time')">
                  <aeg-sort-header [sort]="sort" column="time" label="Timestamp" />
                </th>
                <th scope="col" [attr.aria-sort]="sort.ariaSort('application')">
                  <aeg-sort-header [sort]="sort" column="application" label="Application" />
                </th>
                <th scope="col" [attr.aria-sort]="sort.ariaSort('user')">
                  <aeg-sort-header [sort]="sort" column="user" label="User" />
                </th>
                <th scope="col" [attr.aria-sort]="sort.ariaSort('provider')">
                  <aeg-sort-header [sort]="sort" column="provider" label="Provider" />
                </th>
                <th scope="col" [attr.aria-sort]="sort.ariaSort('type')">
                  <aeg-sort-header [sort]="sort" column="type" label="Event type" />
                </th>
                <th scope="col" [attr.aria-sort]="sort.ariaSort('decision')">
                  <aeg-sort-header [sort]="sort" column="decision" label="Decision" />
                </th>
              </tr>
            </thead>
            <tbody>
              @for (event of pageRows(); track event.id) {
                <tr
                  class="is-interactive"
                  [class.is-selected]="selectedId() === event.id"
                  tabindex="0"
                  [attr.aria-label]="
                    event.eventType + ', ' + decisionLabel(event.decision) + '. Open details'
                  "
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
        <aeg-pagination [(page)]="page" [pageSize]="pageSize" [total]="filtered().length" />
      }
    </aeg-card>
  `,
})
export class SecurityEventsPage {
  // Query params (withComponentInputBinding)
  readonly decision = input<string | undefined>();
  readonly application = input<string | undefined>();
  readonly provider = input<string | undefined>();
  readonly rangeParam = input<string | undefined>(undefined, { alias: 'range' });

  protected readonly traffic = inject(TrafficStore);
  private readonly overlays = inject(Overlays);

  protected readonly icons = Icons;
  protected readonly decisions = DECISIONS;
  protected readonly rangeOptions = TIME_RANGE_OPTIONS;
  protected readonly pageSize = PAGE_SIZE;

  protected readonly rangeId = linkedSignal<TimeRangeId>(() => {
    const param = this.rangeParam();
    return isRange(param) ? (param as TimeRangeId) : '24h';
  });
  protected readonly range = computed(() => timeRange(this.rangeId()));
  protected readonly decisionFilter = linkedSignal(() => this.decision() ?? '');
  protected readonly typeFilter = signal('');
  protected readonly providerFilter = linkedSignal(() => this.provider() ?? '');
  protected readonly query = linkedSignal(() => this.application() ?? '');
  protected readonly page = signal(0);
  protected readonly selectedId = signal<string | null>(null);

  protected readonly sort = new TableSort<GatewayEvent, Column>(
    {
      time: (e) => e.occurredAt.getTime(),
      application: (e) => e.application,
      user: (e) => e.user,
      provider: (e) => e.provider,
      type: (e) => e.eventType,
      decision: (e) => DECISION_ORDER[e.decision],
    },
    'time',
  );

  protected readonly windowed = computed(() => {
    const from = this.traffic.now() - this.range().durationMs;
    return this.traffic.events().filter((e) => e.occurredAt.getTime() >= from);
  });

  protected readonly eventTypes = computed(() =>
    [...new Set(this.windowed().map((e) => e.eventType))].sort(),
  );
  protected readonly providers = computed(() =>
    [
      ...new Set(
        this.windowed()
          .map((e) => e.provider)
          .filter((p): p is string => !!p),
      ),
    ].sort(),
  );

  protected readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    const decision = this.decisionFilter();
    const type = this.typeFilter();
    const provider = this.providerFilter();
    return this.sort.apply(
      this.windowed().filter(
        (e) =>
          (!decision || e.decision === decision) &&
          (!type || e.eventType === type) &&
          (!provider || e.provider === provider) &&
          (!q ||
            e.requestId.toLowerCase().includes(q) ||
            (e.application ?? '').toLowerCase().includes(q) ||
            (e.user ?? '').toLowerCase().includes(q) ||
            (e.model ?? '').toLowerCase().includes(q)),
      ),
    );
  });

  protected readonly pageRows = computed(() =>
    this.filtered().slice(this.page() * PAGE_SIZE, (this.page() + 1) * PAGE_SIZE),
  );
  protected readonly hasFilters = computed(
    () => !!(this.query() || this.decisionFilter() || this.typeFilter() || this.providerFilter()),
  );

  constructor() {
    // Re-sorting or changing the window resets to the first page.
    effect(() => {
      this.sort.key();
      this.sort.direction();
      this.rangeId();
      this.page.set(0);
    });
  }

  protected decisionLabel(d: Decision): string {
    return STATUS_SPECS[d].label;
  }

  protected clearFilters(): void {
    this.query.set('');
    this.decisionFilter.set('');
    this.typeFilter.set('');
    this.providerFilter.set('');
    this.page.set(0);
  }

  protected open(event: GatewayEvent): void {
    this.selectedId.set(event.id);
    this.overlays
      .drawer(EventDetailDrawer, event)
      .closed.subscribe(() => this.selectedId.set(null));
  }
}

function isRange(value: string | undefined): boolean {
  return value === '1h' || value === '24h' || value === '7d' || value === '30d';
}
