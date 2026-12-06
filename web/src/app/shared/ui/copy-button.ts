import { LiveAnnouncer } from '@angular/cdk/a11y';
import { Clipboard } from '@angular/cdk/clipboard';
import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { LucideDynamicIcon } from '@lucide/angular';
import { Icons } from './icons';

/** Icon button that copies a technical identifier and announces the result. */
@Component({
  selector: 'aeg-copy-button',
  imports: [LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <button
      type="button"
      class="inline-flex size-6 items-center justify-center rounded text-fg-subtle transition-colors duration-150 hover:bg-surface-hover hover:text-fg"
      [attr.aria-label]="'Copy ' + label()"
      [title]="copied() ? 'Copied' : 'Copy ' + label()"
      (click)="copy($event)"
    >
      <svg [lucideIcon]="copied() ? icons.check : icons.copy" [size]="14" aria-hidden="true"></svg>
    </button>
  `,
})
export class CopyButton {
  readonly value = input.required<string>();
  /** What is being copied, for the accessible name, e.g. "request ID". */
  readonly label = input('value');

  protected readonly icons = Icons;
  protected readonly copied = signal(false);

  private readonly clipboard = inject(Clipboard);
  private readonly announcer = inject(LiveAnnouncer);

  protected copy(event: Event): void {
    event.stopPropagation();
    if (this.clipboard.copy(this.value())) {
      this.copied.set(true);
      void this.announcer.announce(`Copied ${this.label()}`);
      setTimeout(() => this.copied.set(false), 1500);
    }
  }
}
