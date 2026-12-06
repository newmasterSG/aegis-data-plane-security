import { LiveAnnouncer } from '@angular/cdk/a11y';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { EMPTY, switchMap } from 'rxjs';
import { AegisApi } from '../../core/api/aegis-api';
import { toApiProblem } from '../../core/api/api-error';
import { ApiKeyInfo } from '../../core/api/models';
import { ApiKeyState, apiKeyState } from '../../core/domain/api-keys';
import { ConnectionSettings } from '../../core/settings/connection-settings';
import { SessionStore } from '../../core/state/session.store';
import { TrafficStore } from '../../core/state/traffic.store';
import { Overlays } from '../../shared/overlay/overlays';
import { Button } from '../../shared/ui/button';
import { Callout } from '../../shared/ui/callout';
import { Card } from '../../shared/ui/card';
import { Icons } from '../../shared/ui/icons';
import { PageHeader } from '../../shared/ui/page-header';
import { EmptyState, ErrorState, LoadingState } from '../../shared/ui/states';
import { StatusBadge } from '../../shared/ui/status-badge';
import { SortHeader, TableSort } from '../../shared/ui/table-sort';
import { Timestamp } from '../../shared/ui/timestamp';
import { CreateKeyData, CreateKeyModal } from './create-key-modal';

type Column = 'name' | 'state' | 'created' | 'expires';

interface KeyRow extends ApiKeyInfo {
  state: ApiKeyState;
}

const STATE_ORDER: Record<ApiKeyState, number> = { active: 0, expiring: 1, expired: 2, revoked: 3 };

/** API keys: who can call the gateway as a service, with which scopes. Secrets are never shown after creation. */
@Component({
  selector: 'aeg-api-keys-page',
  imports: [
    PageHeader,
    Card,
    Button,
    LucideDynamicIcon,
    FormsModule,
    StatusBadge,
    Timestamp,
    SortHeader,
    Callout,
    LoadingState,
    EmptyState,
    ErrorState,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-page-header
      heading="API Keys"
      description="Credentials for services and agents. Aegis stores only a hash; the full key is shown once, at creation."
    >
      <button
        aegButton
        variant="primary"
        size="sm"
        [disabled]="!canManage()"
        [title]="canManage() ? '' : 'Requires the apikey:manage permission'"
        (click)="create()"
      >
        <svg [lucideIcon]="icons.add" [size]="14" aria-hidden="true"></svg>
        Create key
      </button>
    </aeg-page-header>

    <div class="flex flex-col gap-4">
      @if (notice(); as n) {
        <aeg-callout [tone]="n.tone" [heading]="n.title">{{ n.message }}</aeg-callout>
      }

      <aeg-card [flush]="true">
        <div class="flex flex-wrap items-center gap-3 border-b border-border p-4">
          <label class="flex items-center gap-2 text-secondary text-fg">
            <input
              type="checkbox"
              class="size-4 accent-[var(--aeg-accent)]"
              [ngModel]="showInactive()"
              (ngModelChange)="showInactive.set($event)"
            />
            Show revoked and expired keys
          </label>
          <p class="num ml-auto text-secondary text-fg-muted">{{ rows().length }} keys</p>
        </div>

        @if (keys.isLoading() && !keys.hasValue()) {
          <aeg-loading-state [rows]="5" label="Loading API keys" />
        } @else if (keys.error()) {
          <aeg-error-state [error]="keys.error()" (retry)="keys.reload()" />
        } @else if (rows().length === 0) {
          <aeg-empty-state
            heading="No API keys"
            description="Create a key for each service or agent that calls the gateway."
            [icon]="icons.apiKeys"
          />
        } @else {
          <div class="overflow-x-auto">
            <table class="aeg-table">
              <caption class="sr-only">
                API keys
              </caption>
              <thead>
                <tr>
                  <th scope="col" [attr.aria-sort]="sort.ariaSort('name')">
                    <aeg-sort-header [sort]="sort" column="name" label="Name" />
                  </th>
                  <th scope="col">Key</th>
                  <th scope="col">Tenant</th>
                  <th scope="col">Scopes</th>
                  <th scope="col" [attr.aria-sort]="sort.ariaSort('state')">
                    <aeg-sort-header [sort]="sort" column="state" label="Status" />
                  </th>
                  <th scope="col" [attr.aria-sort]="sort.ariaSort('created')">
                    <aeg-sort-header [sort]="sort" column="created" label="Created" />
                  </th>
                  <th scope="col" [attr.aria-sort]="sort.ariaSort('expires')">
                    <aeg-sort-header [sort]="sort" column="expires" label="Expires" />
                  </th>
                  <th scope="col"><span class="sr-only">Actions</span></th>
                </tr>
              </thead>
              <tbody>
                @for (key of rows(); track key.id) {
                  <tr>
                    <td class="font-medium text-fg">{{ key.name }}</td>
                    <td
                      class="aeg-mono text-fg-muted"
                      [title]="'Prefix ' + key.key_prefix + '; the rest is never shown'"
                    >
                      {{ key.key_prefix }}••••••••
                    </td>
                    <td class="text-fg-muted">{{ key.tenant }}</td>
                    <td>
                      <span class="flex flex-wrap gap-1">
                        @for (scope of key.scopes; track scope) {
                          <span
                            class="aeg-mono rounded border border-border px-1.5 py-px text-[11px] text-fg-muted"
                            >{{ scope }}</span
                          >
                        }
                      </span>
                    </td>
                    <td><aeg-status-badge [status]="key.state" /></td>
                    <td class="text-fg-muted">
                      <aeg-timestamp [value]="key.created_at" format="date" />
                    </td>
                    <td class="text-fg-muted">
                      @if (key.expires_at) {
                        <aeg-timestamp [value]="key.expires_at" format="date" />
                      } @else {
                        Never
                      }
                    </td>
                    <td class="text-right">
                      @if (key.state !== 'revoked' && canManage()) {
                        <button
                          aegButton
                          variant="danger-ghost"
                          size="sm"
                          [attr.aria-label]="'Revoke ' + key.name"
                          (click)="revoke(key)"
                        >
                          Revoke
                        </button>
                      }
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
export class ApiKeysPage {
  private readonly api = inject(AegisApi);
  private readonly settings = inject(ConnectionSettings);
  private readonly session = inject(SessionStore);
  private readonly traffic = inject(TrafficStore);
  private readonly overlays = inject(Overlays);
  private readonly announcer = inject(LiveAnnouncer);

  protected readonly icons = Icons;
  protected readonly showInactive = signal(false);
  protected readonly notice = signal<{
    tone: 'success' | 'danger';
    title: string;
    message: string;
  } | null>(null);
  protected readonly canManage = computed(() => this.session.can('apikey:manage'));

  protected readonly keys = rxResource({
    params: () => ({ revision: this.settings.revision() }),
    stream: () => this.api.apiKeys(),
  });

  protected readonly sort = new TableSort<KeyRow, Column>(
    {
      name: (k) => k.name,
      state: (k) => STATE_ORDER[k.state],
      created: (k) => k.created_at,
      expires: (k) => k.expires_at ?? '9999',
    },
    'created',
  );

  protected readonly rows = computed(() => {
    if (!this.keys.hasValue()) {
      return [];
    }
    const now = Date.now();
    const rows = this.keys.value().map((k) => ({ ...k, state: apiKeyState(k, now) }));
    return this.sort.apply(
      this.showInactive()
        ? rows
        : rows.filter((k) => k.state === 'active' || k.state === 'expiring'),
    );
  });

  protected create(): void {
    const data: CreateKeyData = { tenant: this.session.me()?.tenant ?? 'dev' };
    this.overlays
      .modal<CreateKeyModal, CreateKeyData, boolean>(CreateKeyModal, data, 560)
      .closed.subscribe((created) => {
        if (created) {
          this.keys.reload();
          this.traffic.refresh();
        }
      });
  }

  protected revoke(key: KeyRow): void {
    this.overlays
      .confirm({
        title: `Revoke ${key.name}?`,
        message: `Requests with the key ${key.key_prefix}•••• will be rejected immediately. This cannot be undone.`,
        consequences: [
          'The service using this key loses gateway access.',
          'An apikey.revoked event is written to the audit log.',
        ],
        confirmLabel: 'Revoke key',
        tone: 'danger',
      })
      .pipe(switchMap((ok) => (ok ? this.api.revokeApiKey(key.id) : EMPTY)))
      .subscribe({
        next: () => {
          this.notice.set({
            tone: 'success',
            title: `${key.name} revoked`,
            message: 'The key no longer authenticates.',
          });
          void this.announcer.announce(`${key.name} revoked`);
          this.keys.reload();
          this.traffic.refresh();
        },
        error: (error: unknown) => {
          const p = toApiProblem(error);
          this.notice.set({ tone: 'danger', title: p.title, message: p.message });
        },
      });
  }
}
