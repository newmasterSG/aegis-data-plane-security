import { LiveAnnouncer } from '@angular/cdk/a11y';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { LucideDynamicIcon } from '@lucide/angular';
import { EMPTY, catchError, forkJoin, of, switchMap } from 'rxjs';
import { AegisApi } from '../../core/api/aegis-api';
import { toApiProblem } from '../../core/api/api-error';
import { PolicyVersionInfo } from '../../core/api/models';
import { analyzePolicy, diffPolicies } from '../../core/domain/policy-analysis';
import { ConnectionSettings } from '../../core/settings/connection-settings';
import { SessionStore } from '../../core/state/session.store';
import { Overlays } from '../../shared/overlay/overlays';
import { Button } from '../../shared/ui/button';
import { Callout } from '../../shared/ui/callout';
import { Card } from '../../shared/ui/card';
import { CopyButton } from '../../shared/ui/copy-button';
import { shortHash } from '../../shared/ui/format';
import { Icons } from '../../shared/ui/icons';
import { PageHeader } from '../../shared/ui/page-header';
import { EmptyState, ErrorState, LoadingState } from '../../shared/ui/states';
import { StatusBadge } from '../../shared/ui/status-badge';
import { Timestamp } from '../../shared/ui/timestamp';
import { PolicyDraftData, PolicyDraftModal } from './policy-draft-modal';
import { PolicyRules } from './policy-rules';
import { PolicyVersionDrawer, PolicyVersionDrawerData } from './policy-version-drawer';

interface Notice {
  tone: 'success' | 'danger';
  title: string;
  message: string;
}

/** Policies: versioned OPA policy, its rules, and activation / rollback (DESIGN.md §8 Policies). */
@Component({
  selector: 'aeg-policies-page',
  imports: [
    PageHeader,
    Card,
    Button,
    LucideDynamicIcon,
    StatusBadge,
    Timestamp,
    CopyButton,
    Callout,
    PolicyRules,
    LoadingState,
    EmptyState,
    ErrorState,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-page-header
      heading="Policies"
      description="The OPA policy that decides allow, block or redact for every prompt and answer. Versions are immutable; activation is explicit."
    >
      <button
        aegButton
        variant="primary"
        size="sm"
        [disabled]="!canAuthor()"
        [title]="authorBlockedReason() ?? ''"
        (click)="newDraft()"
      >
        <svg [lucideIcon]="icons.add" [size]="14" aria-hidden="true"></svg>
        New draft
      </button>
    </aeg-page-header>

    <div class="flex flex-col gap-4">
      @if (notice(); as n) {
        <aeg-callout [tone]="n.tone" [heading]="n.title">{{ n.message }}</aeg-callout>
      }
      @if (authorBlockedReason(); as reason) {
        <aeg-callout tone="neutral"
          >{{ reason }} Activation and rollback of existing versions are always
          available.</aeg-callout
        >
      }

      @if (versions.isLoading() && !versions.hasValue()) {
        <aeg-card><aeg-loading-state [rows]="6" label="Loading policies" /></aeg-card>
      } @else if (versions.error()) {
        <aeg-card><aeg-error-state [error]="versions.error()" (retry)="reload()" /></aeg-card>
      } @else if (versions.hasValue() && versions.value().length === 0) {
        <aeg-card
          ><aeg-empty-state
            heading="No policy versions"
            description="Aegis imports the bundled policy as version 1 on first start."
        /></aeg-card>
      } @else {
        <!-- Active policy -->
        <aeg-card
          heading="Active policy"
          description="Enforced by OPA for every request and answer"
          [flush]="true"
        >
          @if (active(); as a) {
            <div class="flex flex-wrap gap-x-10 gap-y-3 px-4 py-3.5 text-secondary">
              <div>
                <p class="text-meta text-fg-muted">Version</p>
                <p class="num mt-0.5 flex items-center gap-2 font-medium text-fg">
                  {{ a.version }} <aeg-status-badge status="active" />
                </p>
              </div>
              <div>
                <p class="text-meta text-fg-muted">Activated</p>
                <p class="mt-0.5 text-fg">
                  <aeg-timestamp [value]="a.activated_at" /> · {{ a.activated_by ?? '—' }}
                </p>
              </div>
              <div>
                <p class="text-meta text-fg-muted">SHA-256</p>
                <p class="mt-0.5 flex items-center gap-1">
                  <span class="aeg-mono text-fg">{{ short(a.sha256_hex) }}…</span
                  ><aeg-copy-button [value]="a.sha256_hex" label="SHA-256 hash" />
                </p>
              </div>
              <div class="min-w-0 flex-1">
                <p class="text-meta text-fg-muted">Notes</p>
                <p class="mt-0.5 truncate text-fg">{{ a.notes ?? '—' }}</p>
              </div>
            </div>
            @if (activeSummary(); as s) {
              <div class="border-t border-border">
                <aeg-policy-rules [summary]="s" />
              </div>
              <p class="border-t border-border px-4 py-2.5 text-meta text-fg-muted">
                Rules are summarized from the Rego source; OPA evaluates the policy itself. Block
                rules take priority over redaction.
              </p>
            } @else if (activeDoc.isLoading()) {
              <aeg-loading-state [rows]="4" label="Loading active policy rules" />
            }
          } @else {
            <aeg-empty-state
              heading="No active policy"
              description="Requests fail closed until a version is active."
              [icon]="icons.alert"
            />
          }
        </aeg-card>

        <!-- Versions -->
        <aeg-card
          heading="Versions"
          description="Drafts, the active version and archived versions you can roll back to"
          [flush]="true"
        >
          <div class="overflow-x-auto">
            <table class="aeg-table">
              <caption class="sr-only">
                Policy versions, newest first. Select a row to inspect.
              </caption>
              <thead>
                <tr>
                  <th scope="col" class="w-20">Version</th>
                  <th scope="col">Status</th>
                  <th scope="col">Notes</th>
                  <th scope="col">Created by</th>
                  <th scope="col">Last modified</th>
                  <th scope="col">SHA-256</th>
                  <th scope="col"><span class="sr-only">Actions</span></th>
                </tr>
              </thead>
              <tbody>
                @for (v of versions.value(); track v.id) {
                  <tr
                    class="is-interactive"
                    tabindex="0"
                    (click)="inspect(v)"
                    (keydown.enter)="inspect(v)"
                    [attr.aria-label]="
                      'Policy version ' + v.version + ', ' + v.status + '. Open details'
                    "
                  >
                    <td class="num font-medium text-fg">{{ v.version }}</td>
                    <td><aeg-status-badge [status]="v.status" /></td>
                    <td class="max-w-sm truncate text-fg">{{ v.notes ?? '—' }}</td>
                    <td class="text-fg-muted">{{ v.created_by }}</td>
                    <td class="text-fg-muted">
                      <aeg-timestamp [value]="v.activated_at ?? v.created_at" />
                    </td>
                    <td class="aeg-mono text-fg-muted">{{ short(v.sha256_hex) }}</td>
                    <td class="text-right">
                      @if (v.status !== 'active' && canActivate()) {
                        <button
                          aegButton
                          variant="ghost"
                          size="sm"
                          (click)="$event.stopPropagation(); activate(v)"
                          (keydown.enter)="$event.stopPropagation()"
                        >
                          {{ v.status === 'archived' ? 'Roll back' : 'Activate' }}
                        </button>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </aeg-card>
      }
    </div>
  `,
})
export class PoliciesPage {
  private readonly api = inject(AegisApi);
  private readonly settings = inject(ConnectionSettings);
  private readonly session = inject(SessionStore);
  private readonly overlays = inject(Overlays);
  private readonly announcer = inject(LiveAnnouncer);

  protected readonly icons = Icons;
  protected readonly notice = signal<Notice | null>(null);

  protected readonly versions = rxResource({
    params: () => ({ revision: this.settings.revision() }),
    stream: () => this.api.policies(),
  });
  protected readonly active = computed(() =>
    this.versions.hasValue()
      ? (this.versions.value().find((v) => v.status === 'active') ?? null)
      : null,
  );
  protected readonly activeDoc = rxResource({
    params: () => this.active()?.version,
    stream: ({ params }) => this.api.policy(params),
  });
  protected readonly activeSummary = computed(() =>
    this.activeDoc.hasValue() ? analyzePolicy(this.activeDoc.value().rego) : null,
  );

  protected readonly canActivate = computed(() => this.session.can('policy:activate'));
  protected readonly authorBlockedReason = computed(() => {
    if (!this.session.can('policy:write')) {
      return 'Creating drafts requires the policy:write permission.';
    }
    if (this.session.licenseLoaded() && !this.session.hasFeature('advanced_policies')) {
      return 'Custom policies are not included in the Community edition (feature advanced_policies).';
    }
    return null;
  });
  protected readonly canAuthor = computed(() => this.authorBlockedReason() === null);

  protected short = shortHash;

  protected reload(): void {
    this.versions.reload();
    this.activeDoc.reload();
  }

  protected inspect(info: PolicyVersionInfo): void {
    const data: PolicyVersionDrawerData = { info, canActivate: this.canActivate() };
    this.overlays.drawer(PolicyVersionDrawer, data, 720).closed.subscribe((result) => {
      if (result === 'activate') {
        this.activate(info);
      }
    });
  }

  protected newDraft(): void {
    const data: PolicyDraftData = {
      rego: this.activeDoc.hasValue() ? this.activeDoc.value().rego : 'package aegis.gateway\n',
      basedOn: this.active()?.version ?? null,
    };
    this.overlays
      .modal<PolicyDraftModal, PolicyDraftData, PolicyVersionInfo>(PolicyDraftModal, data, 760)
      .closed.subscribe((created) => {
        if (created) {
          this.show({
            tone: 'success',
            title: `Draft version ${created.version} saved`,
            message: 'It is not enforced until you activate it.',
          });
          this.versions.reload();
        }
      });
  }

  /** Explains the effect of activation (rule diff vs. the active version), confirms, then activates. */
  protected activate(info: PolicyVersionInfo): void {
    const activeVersion = this.active()?.version;
    forkJoin({
      candidate: this.api.policy(info.version),
      active: activeVersion
        ? this.api.policy(activeVersion).pipe(catchError(() => of(null)))
        : of(null),
    })
      .pipe(
        switchMap(({ candidate, active }) => {
          const changes = diffPolicies(
            active ? analyzePolicy(active.rego) : null,
            analyzePolicy(candidate.rego),
          );
          return this.overlays.confirm({
            title:
              info.status === 'archived'
                ? `Roll back to version ${info.version}?`
                : `Activate version ${info.version}?`,
            message: `OPA will enforce version ${info.version} for all new requests${activeVersion ? `, replacing version ${activeVersion}` : ''}. If OPA rejects it, version ${activeVersion ?? '—'} stays active.`,
            consequences: changes,
            confirmLabel: info.status === 'archived' ? 'Roll back' : 'Activate',
          });
        }),
        switchMap((confirmed) => (confirmed ? this.api.activatePolicy(info.version) : EMPTY)),
      )
      .subscribe({
        next: (result) => {
          this.show({
            tone: 'success',
            title:
              result.status === 'activated'
                ? `Version ${result.version} is active`
                : `Version ${result.version} was already active`,
            message: 'Every new decision records this policy version.',
          });
          this.reload();
        },
        error: (error: unknown) => {
          const problem = toApiProblem(error);
          this.show({ tone: 'danger', title: problem.title, message: problem.message });
          this.reload();
        },
      });
  }

  private show(notice: Notice): void {
    this.notice.set(notice);
    void this.announcer.announce(`${notice.title}. ${notice.message}`);
  }
}
