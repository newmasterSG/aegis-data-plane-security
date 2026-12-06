import { DIALOG_DATA } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { SecurityEventRecord } from '../../core/api/models';
import { actorOf, eventTypeLabel } from '../../core/domain/control-events';
import { DrawerLayout } from '../../shared/overlay/panels';
import { CopyButton } from '../../shared/ui/copy-button';
import { StatusBadge } from '../../shared/ui/status-badge';
import { Timestamp } from '../../shared/ui/timestamp';

/** One audit / security event with its structured details. Events never contain prompts, secrets or full keys. */
@Component({
  selector: 'aeg-audit-event-drawer',
  imports: [DrawerLayout, StatusBadge, Timestamp, CopyButton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    :host {
      display: contents;
    }
  `,
  template: `
    <aeg-drawer-layout [heading]="label()" [subheading]="event.event_type">
      <ng-container panel-meta>
        <aeg-status-badge [status]="event.severity" srPrefix="Severity" />
      </ng-container>

      <dl class="grid grid-cols-[140px_minmax(0,1fr)] gap-x-4 gap-y-2.5 text-secondary">
        <dt class="text-fg-muted">Time</dt>
        <dd><aeg-timestamp [value]="event.occurred_at" /></dd>
        <dt class="text-fg-muted">Actor</dt>
        <dd class="aeg-mono truncate text-fg">{{ actor() ?? '—' }}</dd>
        <dt class="text-fg-muted">Principal type</dt>
        <dd class="text-fg">{{ event.principal_type ?? '—' }}</dd>
        <dt class="text-fg-muted">Source IP</dt>
        <dd class="aeg-mono text-fg">{{ event.source_ip ?? '—' }}</dd>
        <dt class="text-fg-muted">Request ID</dt>
        <dd class="flex min-w-0 items-center gap-1">
          @if (event.request_id) {
            <span class="aeg-mono truncate text-fg">{{ event.request_id }}</span>
            <aeg-copy-button [value]="event.request_id" label="request ID" />
          } @else {
            <span class="text-fg-subtle">—</span>
          }
        </dd>
        <dt class="text-fg-muted">Event ID</dt>
        <dd class="aeg-mono truncate text-fg-muted">{{ event.id }}</dd>
      </dl>

      <section class="mt-6" aria-labelledby="details-heading">
        <h3 id="details-heading" class="mb-2 text-body font-semibold">Details</h3>
        @if (entries().length) {
          <dl
            class="divide-y divide-border-subtle rounded-control border border-border text-secondary"
          >
            @for (entry of entries(); track entry.key) {
              <div class="grid grid-cols-[160px_minmax(0,1fr)] gap-4 px-3 py-2">
                <dt class="aeg-mono text-fg-muted">{{ entry.key }}</dt>
                <dd class="aeg-mono break-words whitespace-pre-wrap text-fg">{{ entry.value }}</dd>
              </div>
            }
          </dl>
        } @else {
          <p class="text-secondary text-fg-muted">No additional details.</p>
        }
      </section>
    </aeg-drawer-layout>
  `,
})
export class AuditEventDrawer {
  protected readonly event = inject<SecurityEventRecord>(DIALOG_DATA);
  protected readonly label = computed(() => eventTypeLabel(this.event.event_type));
  protected readonly actor = computed(() => actorOf(this.event));
  protected readonly entries = computed(() =>
    Object.entries(this.event.details ?? {}).map(([key, value]) => ({
      key,
      value: typeof value === 'string' ? value : JSON.stringify(value, null, 1),
    })),
  );
}
