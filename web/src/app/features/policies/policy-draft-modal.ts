import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { AegisApi } from '../../core/api/aegis-api';
import { toApiProblem } from '../../core/api/api-error';
import { PolicyVersionInfo } from '../../core/api/models';
import { validatePolicy } from '../../core/domain/policy-analysis';
import { ModalLayout } from '../../shared/overlay/panels';
import { Button } from '../../shared/ui/button';
import { Callout } from '../../shared/ui/callout';

export interface PolicyDraftData {
  /** Starting point: the active policy's source. */
  rego: string;
  basedOn: number | null;
}

/** Create a policy draft. Drafts are stored, never enforced, until someone activates them. */
@Component({
  selector: 'aeg-policy-draft-modal',
  imports: [ModalLayout, Button, ReactiveFormsModule, Callout],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-modal-layout
      heading="New policy draft"
      [description]="
        'Based on version ' +
        (data.basedOn ?? '—') +
        '. Saving creates a draft; enforcement only changes when a draft is activated.'
      "
    >
      <form
        id="policy-draft-form"
        [formGroup]="form"
        (ngSubmit)="submit()"
        class="flex flex-col gap-4"
      >
        <div>
          <label for="pd-notes" class="aeg-label">Change notes</label>
          <input
            id="pd-notes"
            class="aeg-input"
            formControlName="notes"
            placeholder="What changes and why"
            aria-describedby="pd-notes-hint"
          />
          <p id="pd-notes-hint" class="aeg-hint">Shown in the version history and the audit log.</p>
        </div>

        <div>
          <label for="pd-rego" class="aeg-label">Rego source</label>
          <textarea
            id="pd-rego"
            class="aeg-input aeg-mono min-h-[340px] leading-5"
            formControlName="rego"
            spellcheck="false"
            autocomplete="off"
            aria-describedby="pd-rego-hint pd-validation"
          ></textarea>
          <p id="pd-rego-hint" class="aeg-hint">
            Package <span class="aeg-mono">aegis.gateway</span>, rule
            <span class="aeg-mono">decision</span>. Aegis appends
            <span class="aeg-mono">policy_version</span> itself.
          </p>
        </div>

        <div id="pd-validation" aria-live="polite" class="flex flex-col gap-2">
          @for (issue of issues(); track issue.message) {
            <aeg-callout [tone]="issue.severity === 'error' ? 'danger' : 'warning'">{{
              issue.message
            }}</aeg-callout>
          }
          @if (serverError(); as e) {
            <aeg-callout tone="danger" [heading]="e.title">{{ e.message }}</aeg-callout>
          }
        </div>
      </form>

      <ng-container panel-footer>
        <button aegButton type="button" (click)="ref.close()">Cancel</button>
        <button
          aegButton
          variant="primary"
          type="submit"
          form="policy-draft-form"
          [disabled]="saving() || hasErrors()"
        >
          {{ saving() ? 'Saving…' : 'Save draft' }}
        </button>
      </ng-container>
    </aeg-modal-layout>
  `,
})
export class PolicyDraftModal {
  protected readonly data = inject<PolicyDraftData>(DIALOG_DATA);
  protected readonly ref = inject<DialogRef<PolicyVersionInfo>>(DialogRef);
  private readonly api = inject(AegisApi);

  protected readonly form = new FormGroup({
    notes: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(500)] }),
    rego: new FormControl(this.data.rego, { nonNullable: true, validators: [Validators.required] }),
  });

  private readonly rego = toSignal(this.form.controls.rego.valueChanges, {
    initialValue: this.data.rego,
  });
  protected readonly issues = computed(() => validatePolicy(this.rego()));
  protected readonly hasErrors = computed(() => this.issues().some((i) => i.severity === 'error'));
  protected readonly saving = signal(false);
  protected readonly serverError = signal<ReturnType<typeof toApiProblem> | null>(null);

  protected submit(): void {
    if (this.hasErrors() || this.saving()) {
      return;
    }
    this.saving.set(true);
    this.serverError.set(null);
    const { rego, notes } = this.form.getRawValue();
    this.api.createPolicy(rego, notes.trim() || null).subscribe({
      next: (info) => this.ref.close(info),
      error: (error: unknown) => {
        this.saving.set(false);
        this.serverError.set(toApiProblem(error));
      },
    });
  }
}
