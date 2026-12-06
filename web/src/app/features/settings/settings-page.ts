import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DataSource, ConnectionSettings } from '../../core/settings/connection-settings';
import { SessionStore } from '../../core/state/session.store';
import { Theme, ThemeService } from '../../core/theme/theme.service';
import { Button } from '../../shared/ui/button';
import { Callout } from '../../shared/ui/callout';
import { Card } from '../../shared/ui/card';
import { PageHeader } from '../../shared/ui/page-header';

interface Choice<T> {
  value: T;
  label: string;
  description: string;
}

/** Console settings: appearance, connection to the Aegis API, and the signed-in principal. */
@Component({
  selector: 'aeg-settings-page',
  imports: [PageHeader, Card, Button, FormsModule, Callout],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-page-header
      heading="Settings"
      description="Preferences for this browser and the connection to the Aegis API."
    />

    <div class="grid grid-cols-1 gap-4 xl:grid-cols-2">
      <!-- Appearance -->
      <aeg-card heading="Appearance">
        <fieldset>
          <legend class="aeg-label">Theme</legend>
          <div class="grid grid-cols-2 gap-3">
            @for (choice of themes; track choice.value) {
              <label
                class="flex cursor-pointer flex-col gap-1 rounded-control border p-3 transition-colors duration-150 hover:bg-surface-hover"
                [class.border-accent]="theme.theme() === choice.value"
                [class.border-border]="theme.theme() !== choice.value"
              >
                <span class="flex items-center gap-2 text-body font-medium text-fg">
                  <input
                    type="radio"
                    name="theme"
                    class="accent-[var(--aeg-accent)]"
                    [value]="choice.value"
                    [checked]="theme.theme() === choice.value"
                    (change)="theme.set(choice.value)"
                  />
                  {{ choice.label }}
                </span>
                <span class="text-meta text-fg-muted">{{ choice.description }}</span>
              </label>
            }
          </div>
        </fieldset>
      </aeg-card>

      <!-- Signed-in principal -->
      <aeg-card heading="Session" description="As reported by GET /v1/me">
        @if (session.me(); as me) {
          <dl class="grid grid-cols-[120px_minmax(0,1fr)] gap-x-4 gap-y-2.5 text-secondary">
            <dt class="text-fg-muted">Name</dt>
            <dd class="text-fg">{{ me.name ?? '—' }}</dd>
            <dt class="text-fg-muted">Subject</dt>
            <dd class="aeg-mono truncate text-fg">{{ me.subject ?? '—' }}</dd>
            <dt class="text-fg-muted">Caller type</dt>
            <dd class="text-fg">{{ me.principal_type === 'user' ? 'Person' : 'API key' }}</dd>
            <dt class="text-fg-muted">Tenant</dt>
            <dd class="text-fg">{{ me.tenant ?? '—' }}</dd>
            <dt class="text-fg-muted">Roles</dt>
            <dd class="text-fg">{{ me.roles.join(', ') || '—' }}</dd>
            <dt class="text-fg-muted">Permissions</dt>
            <dd class="flex flex-wrap gap-1">
              @for (p of me.permissions; track p) {
                <span
                  class="aeg-mono rounded border border-border px-1.5 py-px text-[11px] text-fg-muted"
                  >{{ p }}</span
                >
              } @empty {
                <span class="text-fg-muted">None</span>
              }
            </dd>
          </dl>
        } @else {
          <p class="text-secondary text-fg-muted">
            Not authenticated. Add a credential under Connection to use the live API.
          </p>
        }
      </aeg-card>

      <!-- Connection -->
      <aeg-card
        class="xl:col-span-2"
        heading="Connection"
        description="Where the console reads data from"
      >
        <fieldset>
          <legend class="aeg-label">Data source</legend>
          <div class="grid grid-cols-1 gap-3 md:grid-cols-2">
            @for (choice of sources; track choice.value) {
              <label
                class="flex cursor-pointer flex-col gap-1 rounded-control border p-3 transition-colors duration-150 hover:bg-surface-hover"
                [class.border-accent]="settings.dataSource() === choice.value"
                [class.border-border]="settings.dataSource() !== choice.value"
              >
                <span class="flex items-center gap-2 text-body font-medium text-fg">
                  <input
                    type="radio"
                    name="source"
                    class="accent-[var(--aeg-accent)]"
                    [value]="choice.value"
                    [checked]="settings.dataSource() === choice.value"
                    (change)="settings.setDataSource(choice.value)"
                  />
                  {{ choice.label }}
                </span>
                <span class="text-meta text-fg-muted">{{ choice.description }}</span>
              </label>
            }
          </div>
        </fieldset>

        <div class="mt-6 max-w-2xl">
          <label for="conn-token" class="aeg-label">API credential</label>
          @if (settings.hasToken() && !editingToken()) {
            <div class="flex items-center gap-3">
              <span
                class="aeg-mono flex h-9 flex-1 items-center rounded-control border border-border bg-background px-3 text-fg-muted"
                >{{ settings.maskedToken() }}</span
              >
              <button aegButton size="sm" (click)="editingToken.set(true)">Replace</button>
              <button aegButton variant="danger-ghost" size="sm" (click)="settings.clearToken()">
                Remove
              </button>
            </div>
            <p class="aeg-hint">
              Stored for this browser tab only. It is never displayed again in full.
            </p>
          } @else {
            <div class="flex items-center gap-3">
              <input
                id="conn-token"
                type="password"
                class="aeg-input aeg-mono flex-1"
                autocomplete="off"
                placeholder="aeg_… or a Keycloak access token"
                [ngModel]="tokenDraft()"
                (ngModelChange)="tokenDraft.set($event)"
                aria-describedby="conn-token-hint"
              />
              <button
                aegButton
                variant="primary"
                size="sm"
                [disabled]="!tokenDraft().trim()"
                (click)="saveToken()"
              >
                Save
              </button>
              @if (settings.hasToken()) {
                <button aegButton size="sm" (click)="editingToken.set(false); tokenDraft.set('')">
                  Cancel
                </button>
              }
            </div>
            <p id="conn-token-hint" class="aeg-hint">
              Sent as a Bearer token on /v1 requests only. Kept in session storage and cleared when
              the tab closes.
            </p>
          }
        </div>

        <aeg-callout class="mt-6" tone="neutral" heading="For development">
          Live mode calls the API through the dev-server proxy (<span class="aeg-mono"
            >proxy.conf.json</span
          >, default <span class="aeg-mono">http://localhost:5146</span>). Production deployments
          should replace the pasted credential with an OIDC sign-in flow.
        </aeg-callout>
      </aeg-card>
    </div>
  `,
})
export class SettingsPage {
  protected readonly theme = inject(ThemeService);
  protected readonly settings = inject(ConnectionSettings);
  protected readonly session = inject(SessionStore);

  protected readonly editingToken = signal(false);
  protected readonly tokenDraft = signal('');

  protected readonly themes: Choice<Theme>[] = [
    {
      value: 'dark',
      label: 'Dark',
      description: 'Default. Designed for operations rooms and long sessions.',
    },
    {
      value: 'light',
      label: 'Light',
      description: 'Light surfaces with the same semantic colors.',
    },
  ];

  protected readonly sources: Choice<DataSource>[] = [
    {
      value: 'demo',
      label: 'Demo data',
      description: 'Synthetic data in the browser. Nothing is sent anywhere.',
    },
    {
      value: 'live',
      label: 'Aegis API',
      description: 'Your Aegis deployment, using the credential below.',
    },
  ];

  protected saveToken(): void {
    this.settings.setToken(this.tokenDraft());
    this.tokenDraft.set('');
    this.editingToken.set(false);
  }
}
