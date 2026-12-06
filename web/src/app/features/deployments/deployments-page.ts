import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { consequenceOf } from '../../core/domain/health';
import { GatewayHealthStore } from '../../core/state/gateway-health.store';
import { SessionStore } from '../../core/state/session.store';
import { Card } from '../../shared/ui/card';
import { CopyButton } from '../../shared/ui/copy-button';
import { formatDuration } from '../../shared/ui/format';
import { Icons } from '../../shared/ui/icons';
import { PageHeader } from '../../shared/ui/page-header';
import { LoadingState } from '../../shared/ui/states';
import { StatusBadge } from '../../shared/ui/status-badge';
import { Unavailable } from '../../shared/ui/unavailable';

/**
 * Deployments: this Aegis deployment and its components. Every deployment is administered on its own; the
 * console has no fleet view, and says so rather than showing one.
 */
@Component({
  selector: 'aeg-deployments-page',
  imports: [PageHeader, Card, StatusBadge, CopyButton, Unavailable, RouterLink, LoadingState],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-page-header
      heading="Deployments"
      description="The Aegis deployment this console is connected to."
    />

    <div class="flex flex-col gap-4">
      <aeg-card heading="This deployment">
        <dl class="grid grid-cols-1 gap-x-10 gap-y-4 text-secondary sm:grid-cols-2 xl:grid-cols-4">
          <div>
            <dt class="text-meta text-fg-muted">Deployment ID</dt>
            <dd class="mt-1 flex min-w-0 items-center gap-1">
              @if (deploymentId(); as id) {
                <span class="aeg-mono truncate text-fg">{{ id }}</span>
                <aeg-copy-button [value]="id" label="deployment ID" />
              } @else {
                <span class="text-fg-muted">Available with the license module</span>
              }
            </dd>
          </div>
          <div>
            <dt class="text-meta text-fg-muted">Edition</dt>
            <dd class="mt-1 text-fg">
              <a class="aeg-link" routerLink="/management/license">{{ session.editionLabel() }}</a>
            </dd>
          </div>
          <div>
            <dt class="text-meta text-fg-muted">Gateway</dt>
            <dd class="mt-1">
              @if (health.state(); as state) {
                <aeg-status-badge [status]="state" />
              } @else {
                <span class="text-fg-muted">Checking…</span>
              }
            </dd>
          </div>
          <div>
            <dt class="text-meta text-fg-muted">Tenant</dt>
            <dd class="mt-1 text-fg">{{ session.me()?.tenant ?? '—' }}</dd>
          </div>
        </dl>
      </aeg-card>

      <aeg-card heading="Components" description="Health checks reported by /health" [flush]="true">
        @if (health.loading()) {
          <aeg-loading-state [rows]="5" label="Loading components" />
        } @else {
          <div class="overflow-x-auto">
            <table class="aeg-table">
              <caption class="sr-only">
                Deployment components
              </caption>
              <thead>
                <tr>
                  <th scope="col">Component</th>
                  <th scope="col">Kind</th>
                  <th scope="col">Status</th>
                  <th scope="col" class="text-right">Check duration</th>
                  <th scope="col">Detail</th>
                </tr>
              </thead>
              <tbody>
                @for (c of components(); track c.name) {
                  <tr>
                    <td class="font-medium text-fg">{{ c.label }}</td>
                    <td class="text-fg-muted capitalize">{{ c.kind }}</td>
                    <td><aeg-status-badge [status]="c.state" /></td>
                    <td class="num text-right text-fg-muted">{{ duration(c.durationMs) }}</td>
                    <td class="max-w-md truncate text-fg-muted" [title]="c.description ?? ''">
                      {{ consequence(c) ?? c.description ?? '—' }}
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </aeg-card>

      <aeg-unavailable
        heading="Fleet management is not available"
        reason="Each Aegis deployment is administered from its own console. A license covers 3 deployments (Professional) or 10 (Enterprise); deployments are bound by their deployment ID."
        [icon]="icons.deployments"
      />
    </div>
  `,
})
export class DeploymentsPage {
  protected readonly session = inject(SessionStore);
  protected readonly health = inject(GatewayHealthStore);
  protected readonly icons = Icons;

  protected readonly deploymentId = computed(() => this.session.license()?.deployment_id ?? null);
  protected readonly components = computed(() => this.health.health()?.components ?? []);

  protected consequence = consequenceOf;
  protected duration = formatDuration;
}
