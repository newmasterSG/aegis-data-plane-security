import { ChangeDetectionStrategy, Component, computed, input, model } from '@angular/core';
import { LucideDynamicIcon } from '@lucide/angular';
import { Button } from './button';
import { formatInt } from './format';
import { Icons } from './icons';

/** "1–25 of 312" with previous/next. `page` is zero-based. */
@Component({
  selector: 'aeg-pagination',
  imports: [Button, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex items-center justify-between gap-4 border-t border-border px-4 py-2.5' },
  template: `
    <p class="num text-secondary text-fg-muted" aria-live="polite">
      @if (total() === 0) {
        No results
      } @else {
        {{ from() }}–{{ to() }} of {{ totalText() }}
      }
    </p>
    <nav class="flex items-center gap-1" aria-label="Pagination">
      <button
        aegButton
        variant="ghost"
        size="sm"
        [iconOnly]="true"
        aria-label="Previous page"
        [disabled]="page() === 0"
        (click)="page.set(page() - 1)"
      >
        <svg [lucideIcon]="icons.previous" [size]="16" aria-hidden="true"></svg>
      </button>
      <span class="num px-1 text-secondary text-fg-muted"
        >{{ page() + 1 }} / {{ pageCount() }}</span
      >
      <button
        aegButton
        variant="ghost"
        size="sm"
        [iconOnly]="true"
        aria-label="Next page"
        [disabled]="page() >= pageCount() - 1"
        (click)="page.set(page() + 1)"
      >
        <svg [lucideIcon]="icons.next" [size]="16" aria-hidden="true"></svg>
      </button>
    </nav>
  `,
})
export class Pagination {
  readonly page = model.required<number>();
  readonly pageSize = input(25);
  readonly total = input.required<number>();

  protected readonly icons = Icons;
  protected readonly pageCount = computed(() =>
    Math.max(1, Math.ceil(this.total() / this.pageSize())),
  );
  protected readonly from = computed(() => this.page() * this.pageSize() + 1);
  protected readonly to = computed(() =>
    Math.min(this.total(), (this.page() + 1) * this.pageSize()),
  );
  protected readonly totalText = computed(() => formatInt(this.total()));
}
