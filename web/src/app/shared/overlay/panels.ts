import { CdkDialogContainer, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { LucideDynamicIcon } from '@lucide/angular';
import { Button } from '../ui/button';
import { Icons } from '../ui/icons';

let nextId = 0;

/** Names the CDK dialog (the element with role="dialog") after the panel's visible title. */
function labelDialog(ref: DialogRef, id: string): void {
  (ref.containerInstance as unknown as CdkDialogContainer)._addAriaLabelledBy?.(id);
}

/**
 * Frame for drawer content: sticky header with title and close button, scrolling body, optional footer
 * (`[panel-footer]`). Header extras (badges) go in `[panel-meta]`.
 */
@Component({
  selector: 'aeg-drawer-layout',
  imports: [Button, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'flex h-full flex-col border-l border-border bg-surface-elevated text-fg',
  },
  template: `
    <header class="flex items-start justify-between gap-4 border-b border-border px-5 py-4">
      <div class="min-w-0">
        <h2 [id]="titleId" class="text-section-title font-semibold">{{ heading() }}</h2>
        @if (subheading()) {
          <p class="mt-0.5 text-secondary text-fg-muted">{{ subheading() }}</p>
        }
        <div class="mt-2 flex flex-wrap items-center gap-2 empty:hidden">
          <ng-content select="[panel-meta]" />
        </div>
      </div>
      <button
        aegButton
        variant="ghost"
        size="sm"
        [iconOnly]="true"
        aria-label="Close"
        (click)="ref.close()"
      >
        <svg [lucideIcon]="icons.close" [size]="18" aria-hidden="true"></svg>
      </button>
    </header>
    <div class="min-h-0 flex-1 overflow-y-auto px-5 py-5">
      <ng-content />
    </div>
    <footer class="flex justify-end gap-2 border-t border-border px-5 py-3 empty:hidden">
      <ng-content select="[panel-footer]" />
    </footer>
  `,
})
export class DrawerLayout {
  readonly heading = input.required<string>();
  readonly subheading = input<string | null>(null);

  protected readonly ref = inject(DialogRef);
  protected readonly icons = Icons;
  protected readonly titleId = `aeg-drawer-title-${nextId++}`;

  constructor() {
    labelDialog(this.ref, this.titleId);
  }
}

/** Frame for modal content: title, optional description, body, and a footer with actions (`[panel-footer]`). */
@Component({
  selector: 'aeg-modal-layout',
  imports: [Button, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class:
      'flex max-h-[calc(100vh-64px)] flex-col rounded-card border border-border bg-surface-elevated text-fg',
  },
  template: `
    <header class="flex items-start justify-between gap-4 px-5 pt-4 pb-3">
      <div>
        <h2 [id]="titleId" class="text-section-title font-semibold">{{ heading() }}</h2>
        @if (description()) {
          <p class="mt-1 text-secondary text-fg-muted">{{ description() }}</p>
        }
      </div>
      <button
        aegButton
        variant="ghost"
        size="sm"
        [iconOnly]="true"
        aria-label="Close"
        (click)="ref.close()"
      >
        <svg [lucideIcon]="icons.close" [size]="18" aria-hidden="true"></svg>
      </button>
    </header>
    <div class="min-h-0 flex-1 overflow-y-auto px-5 pb-4">
      <ng-content />
    </div>
    <footer class="flex justify-end gap-2 border-t border-border px-5 py-3 empty:hidden">
      <ng-content select="[panel-footer]" />
    </footer>
  `,
})
export class ModalLayout {
  readonly heading = input.required<string>();
  readonly description = input<string | null>(null);

  protected readonly ref = inject(DialogRef);
  protected readonly icons = Icons;
  protected readonly titleId = `aeg-modal-title-${nextId++}`;

  constructor() {
    labelDialog(this.ref, this.titleId);
  }
}
