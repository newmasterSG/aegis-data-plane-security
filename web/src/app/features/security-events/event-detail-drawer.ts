import { DIALOG_DATA } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CATEGORY_LABELS, Finding } from '../../core/domain/entity-types';
import { Decision, GatewayEvent } from '../../core/domain/gateway-events';
import { DrawerLayout } from '../../shared/overlay/panels';
import { Callout } from '../../shared/ui/callout';
import { CopyButton } from '../../shared/ui/copy-button';
import { formatDuration } from '../../shared/ui/format';
import { StatusBadge, StatusKind } from '../../shared/ui/status-badge';
import { Timestamp } from '../../shared/ui/timestamp';

const DECISION_EXPLANATIONS: Record<Decision, string> = {
  allowed: 'The request passed every check and the answer was returned unchanged.',
  redacted:
    'The request was served after Aegis edited sensitive values. See applied transformations.',
  blocked: 'Aegis refused this request or withheld the answer. Nothing sensitive left the company.',
  failed:
    'Policy allowed the request, but it was not served. Aegis fails closed, so nothing was forwarded unchecked.',
};

const ACTION_STATUS: Record<string, StatusKind> = {
  allow: 'allowed',
  redact: 'redacted',
  block: 'blocked',
};

/** Investigation view for one gateway decision (DESIGN.md §8 Security Events → event details). */
@Component({
  selector: 'aeg-event-detail-drawer',
  imports: [DrawerLayout, StatusBadge, Timestamp, CopyButton, Callout, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    :host {
      display: contents;
    }
  `,
  template: `
    <aeg-drawer-layout [heading]="event.eventType" [subheading]="subheading()">
      <ng-container panel-meta>
        <aeg-status-badge [status]="event.decision" srPrefix="Decision" />
        @if (event.statusCode) {
          <span class="num rounded border border-border px-1.5 text-meta text-fg-muted"
            >HTTP {{ event.statusCode }}</span
          >
        }
      </ng-container>

      <!-- Final decision -->
      <section aria-labelledby="final-decision">
        <h3 id="final-decision" class="mb-2 text-body font-semibold">Final decision</h3>
        <aeg-callout [tone]="decisionTone()" [heading]="decisionHeading()">
          {{ explanation() }}
        </aeg-callout>
      </section>

      <!-- Request -->
      <section class="mt-6" aria-labelledby="request-section">
        <h3 id="request-section" class="mb-2 text-body font-semibold">Request</h3>
        <dl class="grid grid-cols-[140px_minmax(0,1fr)] gap-x-4 gap-y-2.5 text-secondary">
          <dt class="text-fg-muted">Request ID</dt>
          <dd class="flex min-w-0 items-center gap-1">
            <span class="aeg-mono truncate text-fg">{{ event.requestId }}</span>
            <aeg-copy-button [value]="event.requestId" label="request ID" />
          </dd>
          <dt class="text-fg-muted">Time</dt>
          <dd><aeg-timestamp [value]="event.occurredAt" /></dd>
          <dt class="text-fg-muted">Model alias</dt>
          <dd class="aeg-mono text-fg">{{ event.model ?? '—' }}</dd>
          <dt class="text-fg-muted">Provider</dt>
          <dd class="text-fg">{{ event.provider ?? 'Not routed' }}</dd>
          <dt class="text-fg-muted">Latency</dt>
          <dd class="num text-fg">{{ latency() }}</dd>
        </dl>
      </section>

      <!-- Identity -->
      <section class="mt-6" aria-labelledby="identity-section">
        <h3 id="identity-section" class="mb-2 text-body font-semibold">Identity</h3>
        <dl class="grid grid-cols-[140px_minmax(0,1fr)] gap-x-4 gap-y-2.5 text-secondary">
          <dt class="text-fg-muted">Caller type</dt>
          <dd class="text-fg">
            {{
              event.principalType === 'user'
                ? 'Person (Keycloak)'
                : event.principalType === 'api_key'
                  ? 'Service (API key)'
                  : '—'
            }}
          </dd>
          @if (event.application) {
            <dt class="text-fg-muted">Application</dt>
            <dd class="text-fg">{{ event.application }}</dd>
          }
          @if (event.user) {
            <dt class="text-fg-muted">User</dt>
            <dd class="text-fg">{{ event.user }}</dd>
          }
          <dt class="text-fg-muted">Subject</dt>
          <dd class="flex min-w-0 items-center gap-1">
            <span class="aeg-mono truncate text-fg">{{ event.subject ?? '—' }}</span>
            @if (event.subject) {
              <aeg-copy-button [value]="event.subject" label="subject" />
            }
          </dd>
        </dl>
      </section>

      <!-- Policy evaluation -->
      <section class="mt-6" aria-labelledby="policy-section">
        <h3 id="policy-section" class="mb-2 text-body font-semibold">Policy evaluation</h3>
        <dl class="grid grid-cols-[140px_minmax(0,1fr)] gap-x-4 gap-y-2.5 text-secondary">
          <dt class="text-fg-muted">Policy version</dt>
          <dd>
            @if (event.policyVersion !== null) {
              <a class="aeg-link num" routerLink="/security/policies"
                >Version {{ event.policyVersion }}</a
              >
            } @else {
              <span class="text-fg-subtle">Not evaluated</span>
            }
          </dd>
          <dt class="text-fg-muted">Prompt</dt>
          <dd>
            @if (event.requestAction) {
              <aeg-status-badge
                [status]="actionStatus(event.requestAction)"
                [label]="actionLabel(event.requestAction, 'request')"
              />
            } @else {
              <span class="text-fg-subtle">Not evaluated</span>
            }
          </dd>
          <dt class="text-fg-muted">Answer</dt>
          <dd>
            @if (event.responseAction) {
              <aeg-status-badge
                [status]="actionStatus(event.responseAction)"
                [label]="actionLabel(event.responseAction, 'response')"
              />
            } @else {
              <span class="text-fg-subtle">Not evaluated</span>
            }
          </dd>
        </dl>
        @if (event.reasons.length) {
          <p class="mt-3 mb-1.5 text-meta font-medium text-fg-muted">Reasons</p>
          <ul class="space-y-1">
            @for (reason of event.reasons; track $index) {
              <li class="aeg-mono rounded-control bg-background px-2.5 py-1.5 text-fg">
                {{ reason }}
              </li>
            }
          </ul>
        }
        @if (event.error) {
          <p class="mt-3 text-secondary text-fg-muted">
            Error code <span class="aeg-mono text-fg">{{ event.error }}</span>
          </p>
        }
      </section>

      <!-- Detected entities -->
      <section class="mt-6" aria-labelledby="entities-section">
        <h3 id="entities-section" class="mb-2 text-body font-semibold">Detected entity types</h3>
        @if (findings().length) {
          <table class="aeg-table rounded-control border border-border">
            <thead>
              <tr>
                <th scope="col">Entity</th>
                <th scope="col">Category</th>
                <th scope="col">Found in</th>
                <th scope="col" class="text-right">Count</th>
              </tr>
            </thead>
            <tbody>
              @for (f of findings(); track f.where + f.type) {
                <tr>
                  <td class="text-fg">{{ f.label }}</td>
                  <td class="text-fg-muted">{{ categoryLabel(f) }}</td>
                  <td class="text-fg-muted">{{ f.where }}</td>
                  <td class="num text-right text-fg">{{ f.count }}</td>
                </tr>
              }
            </tbody>
          </table>
        } @else {
          <p class="text-secondary text-fg-muted">No sensitive entities were detected.</p>
        }
      </section>

      <!-- Transformations -->
      <section class="mt-6" aria-labelledby="transformations-section">
        <h3 id="transformations-section" class="mb-2 text-body font-semibold">
          Applied transformations
        </h3>
        @if (event.transformations.length) {
          <ul class="list-disc space-y-1 pl-5 text-secondary text-fg">
            @for (t of event.transformations; track $index) {
              <li>{{ t }}</li>
            }
          </ul>
        } @else {
          <p class="text-secondary text-fg-muted">None. Content was not modified.</p>
        }
      </section>

      <p class="mt-8 border-t border-border pt-4 text-meta text-fg-muted">
        Prompt and answer text are never stored. Aegis records entity types and counts and a SHA-256
        fingerprint of the prompt.
      </p>
    </aeg-drawer-layout>
  `,
})
export class EventDetailDrawer {
  protected readonly event = inject<GatewayEvent>(DIALOG_DATA);

  protected readonly subheading = computed(() =>
    [this.event.application ?? this.event.user, this.event.provider].filter(Boolean).join(' · '),
  );
  protected readonly latency = computed(() => formatDuration(this.event.latencyMs));
  protected readonly explanation = computed(() => DECISION_EXPLANATIONS[this.event.decision]);
  protected readonly decisionTone = computed(() =>
    this.event.decision === 'allowed'
      ? 'success'
      : this.event.decision === 'redacted'
        ? 'warning'
        : 'danger',
  );
  protected readonly decisionHeading = computed(() => {
    const labels: Record<Decision, string> = {
      allowed: 'Allowed',
      redacted: 'Allowed with redaction',
      blocked: 'Blocked',
      failed: 'Failed closed',
    };
    return labels[this.event.decision];
  });

  protected readonly findings = computed(() => [
    ...this.event.requestFindings.map((f) => ({ ...f, where: 'Prompt' })),
    ...this.event.responseFindings.map((f) => ({ ...f, where: 'Answer' })),
  ]);

  protected categoryLabel(f: Finding): string {
    return CATEGORY_LABELS[f.category];
  }

  protected actionStatus(action: string): StatusKind {
    return ACTION_STATUS[action] ?? 'info';
  }

  protected actionLabel(action: string, direction: 'request' | 'response'): string {
    if (action === 'redact') {
      return direction === 'request' ? 'Pseudonymized' : 'Redacted';
    }
    return action === 'block' ? 'Blocked' : 'Allowed';
  }
}
