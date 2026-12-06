import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { EMPTY, switchMap } from 'rxjs';
import { AegisApi } from '../../core/api/aegis-api';
import { ApiProblem, toApiProblem } from '../../core/api/api-error';
import { LicenseStatus } from '../../core/api/models';
import { SessionStore } from '../../core/state/session.store';
import { Overlays } from '../../shared/overlay/overlays';
import { Button } from '../../shared/ui/button';
import { Callout } from '../../shared/ui/callout';
import { Card } from '../../shared/ui/card';
import { CopyButton } from '../../shared/ui/copy-button';
import { PageHeader } from '../../shared/ui/page-header';
import { LoadingState } from '../../shared/ui/states';
import { StatusBadge, StatusKind } from '../../shared/ui/status-badge';
import { Timestamp } from '../../shared/ui/timestamp';

/**
 * License features (ee/src/Aegis.Licensing/LicenseFeature.cs). `built: false` features are sold but not
 * implemented yet; they are never shown as available, even when the license includes them.
 */
const FEATURES: {
  key: string;
  label: string;
  edition: 'Professional' | 'Enterprise';
  built: boolean;
  description: string;
}[] = [
  {
    key: 'multiple_administrators',
    label: 'Multiple administrators',
    edition: 'Professional',
    built: true,
    description: 'More than one administrator may create API keys.',
  },
  {
    key: 'team_management',
    label: 'Team management',
    edition: 'Professional',
    built: true,
    description: 'People (Keycloak / OIDC) may use the gateway, not only API keys.',
  },
  {
    key: 'advanced_policies',
    label: 'Custom policies',
    edition: 'Professional',
    built: true,
    description: 'Author OPA policies. Activation and rollback are never licensed.',
  },
  {
    key: 'more_providers',
    label: 'More providers',
    edition: 'Professional',
    built: true,
    description: 'Providers beyond Community, such as vLLM.',
  },
  {
    key: 'rbac',
    label: 'Role-based access',
    edition: 'Professional',
    built: true,
    description: 'Roles come from Keycloak; not enforced separately.',
  },
  {
    key: 'policy_versioning',
    label: 'Policy versioning',
    edition: 'Professional',
    built: true,
    description: 'New versions need custom policies; rollback always works.',
  },
  {
    key: 'advanced_audit',
    label: 'Advanced audit',
    edition: 'Professional',
    built: false,
    description: 'Not built yet.',
  },
  {
    key: 'advanced_routing',
    label: 'Advanced routing',
    edition: 'Professional',
    built: false,
    description: 'Not built yet.',
  },
  {
    key: 'sensitive_data',
    label: 'Sensitive data',
    edition: 'Professional',
    built: false,
    description: 'Not built yet. Secret detection stays on in every edition.',
  },
  {
    key: 'multi_tenant',
    label: 'Multiple tenants',
    edition: 'Enterprise',
    built: true,
    description: 'API keys for more than one tenant.',
  },
  {
    key: 'sso',
    label: 'SSO (SAML, SCIM)',
    edition: 'Enterprise',
    built: false,
    description: 'Not built yet. Keycloak sign-in is not part of it.',
  },
  {
    key: 'mcp_gateway',
    label: 'MCP gateway',
    edition: 'Enterprise',
    built: false,
    description: 'Not built yet.',
  },
  {
    key: 'agent_identity',
    label: 'Agent identity',
    edition: 'Enterprise',
    built: false,
    description: 'Not built yet.',
  },
  {
    key: 'siem',
    label: 'SIEM integration',
    edition: 'Enterprise',
    built: false,
    description: 'Not built yet.',
  },
  {
    key: 'high_availability',
    label: 'High availability',
    edition: 'Enterprise',
    built: false,
    description: 'Not built yet.',
  },
];

const STATUS: Record<LicenseStatus, { kind: StatusKind; label: string; explanation: string }> = {
  valid: { kind: 'active', label: 'Valid', explanation: 'All licensed features are available.' },
  grace: {
    kind: 'expiring',
    label: 'Grace period',
    explanation: 'Expired, but every feature keeps working until the grace period ends. Renew now.',
  },
  expired: {
    kind: 'expired',
    label: 'Expired',
    explanation:
      'Aegis runs as Community. Security enforcement, existing keys and the active policy are unaffected.',
  },
  invalid: {
    kind: 'blocked',
    label: 'Invalid',
    explanation: 'The installed token does not verify. Aegis runs as Community.',
  },
  missing: {
    kind: 'disabled',
    label: 'No license',
    explanation: 'Aegis Community. Install a license to enable paid features.',
  },
  not_loaded: {
    kind: 'draft',
    label: 'Loading',
    explanation: 'The license state has not been read yet.',
  },
};

/** License: edition, validity and features; install an offline token (license:manage). */
@Component({
  selector: 'aeg-license-page',
  imports: [
    PageHeader,
    Card,
    Button,
    FormsModule,
    StatusBadge,
    Timestamp,
    CopyButton,
    Callout,
    LoadingState,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-page-header
      heading="License"
      description="Edition in force and the features it includes. A license never weakens security: when it lapses, Aegis falls back to Community."
    />

    <div class="flex flex-col gap-4">
      @if (!session.licenseLoaded()) {
        <aeg-card><aeg-loading-state [rows]="4" label="Loading license" /></aeg-card>
      } @else if (license(); as l) {
        @if (notice(); as n) {
          <aeg-callout [tone]="n.tone" [heading]="n.title">{{ n.message }}</aeg-callout>
        }
        <aeg-card heading="Current license">
          <div class="grid grid-cols-1 gap-x-10 gap-y-4 sm:grid-cols-2 xl:grid-cols-4">
            <div>
              <p class="text-meta text-fg-muted">Edition</p>
              <p class="mt-1 text-section-title font-semibold capitalize text-fg">
                {{ l.edition }}
              </p>
            </div>
            <div>
              <p class="text-meta text-fg-muted">Status</p>
              <p class="mt-1.5">
                <aeg-status-badge [status]="status().kind" [label]="status().label" />
              </p>
            </div>
            <div>
              <p class="text-meta text-fg-muted">Expires</p>
              <p class="mt-1 text-body text-fg">
                <aeg-timestamp [value]="l.expires_at" format="date" />
              </p>
              @if (l.grace_until) {
                <p class="text-meta text-fg-muted">
                  Grace until <aeg-timestamp [value]="l.grace_until" format="date" />
                </p>
              }
            </div>
            <div>
              <p class="text-meta text-fg-muted">Customer</p>
              <p class="mt-1 text-body text-fg">{{ l.customer ?? '—' }}</p>
            </div>
          </div>
          <p class="mt-4 text-secondary text-fg-muted">{{ status().explanation }}</p>
          @if (l.error) {
            <aeg-callout class="mt-3" tone="danger" heading="Verification error">{{
              l.error
            }}</aeg-callout>
          }
          <dl
            class="mt-4 grid grid-cols-[140px_minmax(0,1fr)] gap-x-4 gap-y-2 border-t border-border pt-4 text-secondary"
          >
            <dt class="text-fg-muted">Deployment ID</dt>
            <dd class="flex min-w-0 items-center gap-1">
              <span class="aeg-mono truncate text-fg">{{ l.deployment_id ?? '—' }}</span>
              @if (l.deployment_id) {
                <aeg-copy-button [value]="l.deployment_id" label="deployment ID" />
              }
            </dd>
            <dt class="text-fg-muted">License ID</dt>
            <dd class="aeg-mono truncate text-fg-muted">{{ l.license_id ?? '—' }}</dd>
          </dl>
        </aeg-card>

        <aeg-card
          heading="Features"
          description="What this license enables. Anything not included answers 403 feature_not_licensed."
          [flush]="true"
        >
          <div class="overflow-x-auto">
            <table class="aeg-table">
              <caption class="sr-only">
                License features
              </caption>
              <thead>
                <tr>
                  <th scope="col">Feature</th>
                  <th scope="col">Edition</th>
                  <th scope="col">Description</th>
                  <th scope="col">Status</th>
                </tr>
              </thead>
              <tbody>
                @for (f of features; track f.key) {
                  <tr [class.opacity-70]="!f.built">
                    <td>
                      <span class="text-fg">{{ f.label }}</span>
                      <span class="aeg-mono ml-2 text-fg-subtle">{{ f.key }}</span>
                    </td>
                    <td class="text-fg-muted">{{ f.edition }}</td>
                    <td class="max-w-md truncate text-fg-muted" [title]="f.description">
                      {{ f.description }}
                    </td>
                    <td>
                      @if (!f.built) {
                        <aeg-status-badge status="disabled" label="Not available yet" />
                      } @else if (session.hasFeature(f.key)) {
                        <aeg-status-badge status="enabled" label="Included" />
                      } @else {
                        <aeg-status-badge status="not-licensed" label="Not included" />
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </aeg-card>

        <aeg-card
          heading="Install an offline license"
          description="For air-gapped deployments: send the deployment ID to your vendor and paste the token you receive."
        >
          @if (canManage()) {
            <label for="lic-token" class="aeg-label">License token</label>
            <textarea
              id="lic-token"
              class="aeg-input aeg-mono min-h-24"
              [ngModel]="token()"
              (ngModelChange)="token.set($event)"
              placeholder="eyJhbGciOiJFUzI1NiIs…"
              spellcheck="false"
              autocomplete="off"
              aria-describedby="lic-token-hint"
            ></textarea>
            <p id="lic-token-hint" class="aeg-hint">
              Verified against the vendor's public key and this deployment ID before it takes
              effect. Offline tokens cannot be revoked before they expire.
            </p>
            <div class="mt-3 flex justify-end">
              <button
                aegButton
                variant="primary"
                size="sm"
                [disabled]="!token().trim() || installing()"
                (click)="install()"
              >
                {{ installing() ? 'Verifying…' : 'Install license' }}
              </button>
            </div>
          } @else {
            <p class="text-secondary text-fg-muted">
              Installing a license requires the license:manage permission.
            </p>
          }
        </aeg-card>
      } @else {
        <aeg-card heading="Aegis Community">
          <p class="text-secondary text-fg-muted">
            This deployment runs Aegis Community: the license module is not part of this build, or
            your credentials cannot read it (license:manage). PII detection and redaction, secret
            blocking, allow/block/edit decisions and the audit trail are fully available. Paid
            features are not shown as available.
          </p>
        </aeg-card>
      }
    </div>
  `,
})
export class LicensePage {
  protected readonly session = inject(SessionStore);
  private readonly api = inject(AegisApi);
  private readonly overlays = inject(Overlays);

  protected readonly features = FEATURES;
  protected readonly license = this.session.license;
  protected readonly status = computed(
    () => STATUS[this.license()?.status ?? 'missing'] ?? STATUS.missing,
  );
  protected readonly canManage = computed(() => this.session.can('license:manage'));

  protected readonly token = signal('');
  protected readonly installing = signal(false);
  protected readonly notice = signal<{
    tone: 'success' | 'danger';
    title: string;
    message: string;
  } | null>(null);

  protected install(): void {
    this.overlays
      .confirm({
        title: 'Install this license?',
        message:
          'The token replaces the installed license if it verifies. Features follow the new license immediately.',
        consequences: [
          'A license.installed event is written to the audit log.',
          'If verification fails, the current license stays in force.',
        ],
        confirmLabel: 'Install',
      })
      .pipe(
        switchMap((ok) => {
          if (!ok) {
            return EMPTY;
          }
          this.installing.set(true);
          return this.api.installLicense(this.token().trim());
        }),
      )
      .subscribe({
        next: (info) => {
          this.installing.set(false);
          this.token.set('');
          this.notice.set({
            tone: 'success',
            title: 'License installed',
            message: `Edition: ${info.edition}.`,
          });
          this.session.reloadLicense();
        },
        error: (error: unknown) => {
          this.installing.set(false);
          const p: ApiProblem = toApiProblem(error);
          this.notice.set({ tone: 'danger', title: p.title, message: p.message });
        },
      });
  }
}
