import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { AegisApi } from '../../core/api/aegis-api';
import { PolicyVersionInfo } from '../../core/api/models';
import { analyzePolicy } from '../../core/domain/policy-analysis';
import { DrawerLayout } from '../../shared/overlay/panels';
import { Button } from '../../shared/ui/button';
import { CopyButton } from '../../shared/ui/copy-button';
import { ErrorState, LoadingState } from '../../shared/ui/states';
import { StatusBadge } from '../../shared/ui/status-badge';
import { Timestamp } from '../../shared/ui/timestamp';
import { PolicyRules } from './policy-rules';

export interface PolicyVersionDrawerData {
  info: PolicyVersionInfo;
  canActivate: boolean;
}

/** Closes with 'activate' when the user asks to activate this version; the page runs the confirmation. */
@Component({
  selector: 'aeg-policy-version-drawer',
  imports: [
    DrawerLayout,
    StatusBadge,
    Timestamp,
    CopyButton,
    Button,
    PolicyRules,
    LoadingState,
    ErrorState,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    :host {
      display: contents;
    }
  `,
  template: `
    <aeg-drawer-layout [heading]="'Policy version ' + info.version" [subheading]="info.notes">
      <ng-container panel-meta>
        <aeg-status-badge [status]="info.status" />
      </ng-container>

      <dl class="grid grid-cols-[140px_minmax(0,1fr)] gap-x-4 gap-y-2.5 text-secondary">
        <dt class="text-fg-muted">SHA-256</dt>
        <dd class="flex min-w-0 items-center gap-1">
          <span class="aeg-mono truncate text-fg">{{ info.sha256_hex }}</span>
          <aeg-copy-button [value]="info.sha256_hex" label="SHA-256 hash" />
        </dd>
        <dt class="text-fg-muted">Created</dt>
        <dd class="text-fg"><aeg-timestamp [value]="info.created_at" /> · {{ info.created_by }}</dd>
        <dt class="text-fg-muted">Activated</dt>
        <dd class="text-fg">
          @if (info.activated_at) {
            <aeg-timestamp [value]="info.activated_at" /> · {{ info.activated_by }}
          } @else {
            <span class="text-fg-subtle">Never</span>
          }
        </dd>
      </dl>

      @if (doc.isLoading()) {
        <aeg-loading-state class="mt-6" [rows]="6" [padded]="false" label="Loading policy source" />
      } @else if (doc.error()) {
        <aeg-error-state [error]="doc.error()" (retry)="doc.reload()" />
      } @else if (summary(); as s) {
        <section class="mt-6" aria-labelledby="rules-heading">
          <h3 id="rules-heading" class="text-body font-semibold">Rules</h3>
          <p class="mt-0.5 mb-2 text-meta text-fg-muted">
            Summarized from the Rego source. OPA evaluates the policy itself.
          </p>
          <div class="rounded-control border border-border"><aeg-policy-rules [summary]="s" /></div>
        </section>

        <section class="mt-6" aria-labelledby="source-heading">
          <div class="mb-2 flex items-center justify-between">
            <h3 id="source-heading" class="text-body font-semibold">Rego source</h3>
            <aeg-copy-button [value]="doc.value()!.rego" label="Rego source" />
          </div>
          <pre
            class="aeg-mono max-h-[420px] overflow-auto rounded-control border border-border bg-background p-3 leading-5 text-fg"
            tabindex="0"
            aria-label="Rego source"
            >{{ doc.value()!.rego }}</pre>
        </section>
      }

      <ng-container panel-footer>
        <button aegButton (click)="ref.close()">Close</button>
        @if (info.status !== 'active') {
          <button
            aegButton
            variant="primary"
            [disabled]="!data.canActivate"
            [title]="data.canActivate ? '' : 'Requires the policy:activate permission'"
            (click)="ref.close('activate')"
          >
            {{ info.status === 'archived' ? 'Roll back to this version' : 'Review and activate' }}
          </button>
        }
      </ng-container>
    </aeg-drawer-layout>
  `,
})
export class PolicyVersionDrawer {
  protected readonly data = inject<PolicyVersionDrawerData>(DIALOG_DATA);
  protected readonly ref = inject<DialogRef<'activate'>>(DialogRef);
  private readonly api = inject(AegisApi);

  protected readonly info = this.data.info;
  protected readonly doc = rxResource({ stream: () => this.api.policy(this.info.version) });
  protected readonly summary = computed(() =>
    this.doc.hasValue() ? analyzePolicy(this.doc.value().rego) : null,
  );
}
