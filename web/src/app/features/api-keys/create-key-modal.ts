import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormArray, FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { AegisApi } from '../../core/api/aegis-api';
import { ApiProblem, toApiProblem } from '../../core/api/api-error';
import { ALL_PERMISSIONS, CreatedApiKey, Permission } from '../../core/api/models';
import { SCOPE_DESCRIPTIONS, SENSITIVE_SCOPES } from '../../core/domain/api-keys';
import { ModalLayout } from '../../shared/overlay/panels';
import { Button } from '../../shared/ui/button';
import { Callout } from '../../shared/ui/callout';
import { CopyButton } from '../../shared/ui/copy-button';
import { Icons } from '../../shared/ui/icons';

export interface CreateKeyData {
  tenant: string;
}

const EXPIRY_OPTIONS = [
  { value: '30', label: '30 days' },
  { value: '90', label: '90 days' },
  { value: '365', label: '1 year' },
  { value: '', label: 'No expiry' },
];

/**
 * Create an API key. The secret is shown exactly once, after creation; only its prefix is ever shown again.
 * Closes with `true` when a key was created.
 */
@Component({
  selector: 'aeg-create-key-modal',
  imports: [ModalLayout, Button, ReactiveFormsModule, Callout, CopyButton, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (created(); as key) {
      <aeg-modal-layout
        heading="Copy your API key"
        description="This is the only time the full key is shown. Aegis stores a hash, not the key."
      >
        <aeg-callout tone="warning" heading="Store it now">
          Put the key in your secret manager before closing this dialog. If it is lost, revoke it
          and create a new one.
        </aeg-callout>
        <label for="ck-secret" class="aeg-label mt-4">API key</label>
        <div class="flex items-center gap-2">
          <input
            id="ck-secret"
            class="aeg-input aeg-mono"
            [value]="key.key"
            readonly
            (focus)="$any($event.target).select()"
          />
          <aeg-copy-button [value]="key.key" label="API key" />
        </div>
        <dl class="mt-4 grid grid-cols-[120px_1fr] gap-y-2 text-secondary">
          <dt class="text-fg-muted">Prefix</dt>
          <dd class="aeg-mono text-fg">{{ key.key_prefix }}</dd>
          <dt class="text-fg-muted">Tenant</dt>
          <dd class="text-fg">{{ key.tenant }}</dd>
          <dt class="text-fg-muted">Scopes</dt>
          <dd class="aeg-mono text-fg">{{ key.scopes.join(', ') }}</dd>
        </dl>
        <ng-container panel-footer>
          <button aegButton variant="primary" (click)="ref.close(true)">
            I have stored the key
          </button>
        </ng-container>
      </aeg-modal-layout>
    } @else {
      <aeg-modal-layout
        heading="Create API key"
        description="Keys identify a service or agent calling the gateway. Grant the fewest scopes it needs."
      >
        <form
          id="create-key-form"
          [formGroup]="form"
          (ngSubmit)="submit()"
          class="flex flex-col gap-4"
          novalidate
        >
          <div>
            <label for="ck-name" class="aeg-label">Name</label>
            <input
              id="ck-name"
              class="aeg-input"
              formControlName="name"
              placeholder="e.g. support-copilot"
              [attr.aria-invalid]="showNameError()"
              aria-describedby="ck-name-hint ck-name-error"
            />
            @if (showNameError()) {
              <p id="ck-name-error" class="aeg-error-text">Enter a name of 2–100 characters.</p>
            } @else {
              <p id="ck-name-hint" class="aeg-hint">Shown as the application in Security Events.</p>
            }
          </div>

          <div class="grid grid-cols-2 gap-3">
            <div>
              <label for="ck-tenant" class="aeg-label">Tenant</label>
              <input id="ck-tenant" class="aeg-input" formControlName="tenant" />
            </div>
            <div>
              <label for="ck-expiry" class="aeg-label">Expires</label>
              <select id="ck-expiry" class="aeg-input" formControlName="expiry">
                @for (o of expiryOptions; track o.value) {
                  <option [value]="o.value">{{ o.label }}</option>
                }
              </select>
            </div>
          </div>

          <fieldset>
            <legend class="aeg-label">Scopes</legend>
            <div
              class="flex flex-col divide-y divide-border-subtle rounded-control border border-border"
            >
              @for (scope of scopes; track scope; let i = $index) {
                <label class="flex cursor-pointer gap-3 px-3 py-2.5 hover:bg-surface-hover">
                  <input
                    type="checkbox"
                    class="mt-0.5 size-4 accent-[var(--aeg-accent)]"
                    [formControl]="scopeControls.at(i)"
                  />
                  <span class="min-w-0">
                    <span class="flex items-center gap-2">
                      <span class="aeg-mono text-fg">{{ scope }}</span>
                      @if (sensitive.has(scope)) {
                        <span class="inline-flex items-center gap-1 text-meta text-warning-fg">
                          <svg [lucideIcon]="icons.warning" [size]="12" aria-hidden="true"></svg>
                          Sensitive
                        </span>
                      }
                    </span>
                    <span class="mt-0.5 block text-meta text-fg-muted">{{
                      descriptions[scope]
                    }}</span>
                  </span>
                </label>
              }
            </div>
            @if (showScopeError()) {
              <p class="aeg-error-text">Select at least one scope.</p>
            }
          </fieldset>

          @if (error(); as e) {
            <aeg-callout tone="danger" [heading]="e.title">{{ e.message }}</aeg-callout>
          }
        </form>
        <ng-container panel-footer>
          <button aegButton type="button" (click)="ref.close(false)">Cancel</button>
          <button
            aegButton
            variant="primary"
            type="submit"
            form="create-key-form"
            [disabled]="saving()"
          >
            {{ saving() ? 'Creating…' : 'Create key' }}
          </button>
        </ng-container>
      </aeg-modal-layout>
    }
  `,
})
export class CreateKeyModal {
  private readonly data = inject<CreateKeyData>(DIALOG_DATA);
  protected readonly ref = inject<DialogRef<boolean>>(DialogRef);
  private readonly api = inject(AegisApi);

  protected readonly icons = Icons;
  protected readonly scopes = ALL_PERMISSIONS;
  protected readonly descriptions = SCOPE_DESCRIPTIONS;
  protected readonly sensitive = SENSITIVE_SCOPES;
  protected readonly expiryOptions = EXPIRY_OPTIONS;

  protected readonly scopeControls = new FormArray(
    ALL_PERMISSIONS.map((s) => new FormControl(s === 'chat:invoke', { nonNullable: true })),
  );
  protected readonly form = new FormGroup({
    name: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.minLength(2), Validators.maxLength(100)],
    }),
    tenant: new FormControl(this.data.tenant, {
      nonNullable: true,
      validators: [Validators.required],
    }),
    expiry: new FormControl('90', { nonNullable: true }),
    scopes: this.scopeControls,
  });

  protected readonly saving = signal(false);
  protected readonly submitted = signal(false);
  protected readonly error = signal<ApiProblem | null>(null);
  protected readonly created = signal<CreatedApiKey | null>(null);

  protected showNameError(): boolean {
    const c = this.form.controls.name;
    return c.invalid && (c.touched || this.submitted());
  }

  protected showScopeError(): boolean {
    return this.submitted() && this.selectedScopes().length === 0;
  }

  private selectedScopes(): Permission[] {
    return ALL_PERMISSIONS.filter((_, i) => this.scopeControls.at(i).value);
  }

  protected submit(): void {
    this.submitted.set(true);
    if (this.form.invalid || this.selectedScopes().length === 0 || this.saving()) {
      return;
    }
    const { name, tenant, expiry } = this.form.getRawValue();
    this.saving.set(true);
    this.error.set(null);
    this.api
      .createApiKey({
        name: name.trim(),
        tenant: tenant.trim(),
        scopes: this.selectedScopes(),
        expires_in_days: expiry ? Number(expiry) : null,
      })
      .subscribe({
        next: (key) => {
          this.saving.set(false);
          this.created.set(key);
        },
        error: (e: unknown) => {
          this.saving.set(false);
          this.error.set(toApiProblem(e));
        },
      });
  }
}
