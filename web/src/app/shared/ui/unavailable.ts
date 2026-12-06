import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { LucideDynamicIcon, LucideIcon } from '@lucide/angular';
import { Icons } from './icons';

/**
 * Explains why a capability is not usable here (not in the edition, or not exposed by the API yet) instead of
 * rendering controls that do nothing (DESIGN.md §7, §14 rule 9).
 */
@Component({
  selector: 'aeg-unavailable',
  imports: [LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block rounded-card border border-dashed border-border bg-surface px-6 py-10' },
  template: `
    <div class="mx-auto flex max-w-lg flex-col items-center text-center">
      <svg
        [lucideIcon]="icon()"
        [size]="32"
        [strokeWidth]="1.5"
        class="text-fg-subtle"
        aria-hidden="true"
      ></svg>
      <p class="mt-3 text-body font-semibold text-fg">{{ heading() }}</p>
      <p class="mt-1 text-secondary text-fg-muted">{{ reason() }}</p>
      <div class="mt-3 text-secondary text-fg-muted empty:hidden"><ng-content /></div>
    </div>
  `,
})
export class Unavailable {
  readonly heading = input.required<string>();
  readonly reason = input.required<string>();
  readonly icon = input<LucideIcon>(Icons.lock);
}
