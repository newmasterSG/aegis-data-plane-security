import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { Button } from '../ui/button';
import { ModalLayout } from './panels';

export interface ConfirmOptions {
  title: string;
  message: string;
  /** What will happen, one line each. Shown as a list so consequences are explicit. */
  consequences?: string[];
  confirmLabel: string;
  tone?: 'primary' | 'danger';
}

/** Confirmation for destructive or security-relevant actions (DESIGN.md §6 Forms, Modals). */
@Component({
  selector: 'aeg-confirm-dialog',
  imports: [ModalLayout, Button],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-modal-layout [heading]="data.title">
      <p class="text-body text-fg">{{ data.message }}</p>
      @if (data.consequences?.length) {
        <ul class="mt-3 list-disc space-y-1 pl-5 text-secondary text-fg-muted">
          @for (line of data.consequences; track line) {
            <li>{{ line }}</li>
          }
        </ul>
      }
      <div panel-footer class="contents">
        <button aegButton (click)="ref.close(false)">Cancel</button>
        <button aegButton [variant]="data.tone ?? 'primary'" (click)="ref.close(true)">
          {{ data.confirmLabel }}
        </button>
      </div>
    </aeg-modal-layout>
  `,
})
export class ConfirmDialog {
  protected readonly data = inject<ConfirmOptions>(DIALOG_DATA);
  protected readonly ref = inject<DialogRef<boolean>>(DialogRef);
}
