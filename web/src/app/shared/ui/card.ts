import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * Grouped information on a `surface` panel: 8px radius, 1px border, no shadow (DESIGN.md §6 Cards).
 * Do not nest cards. Header actions go in a child with the `card-actions` attribute.
 */
@Component({
  selector: 'aeg-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block min-w-0 rounded-card border border-border bg-surface' },
  template: `
    @if (heading() || description()) {
      <header
        class="flex min-h-12 items-start justify-between gap-4 px-4 pt-3.5"
        [class.pb-3]="flush()"
      >
        <div class="min-w-0">
          @if (heading()) {
            <h2 class="text-body font-semibold text-fg">{{ heading() }}</h2>
          }
          @if (description()) {
            <p class="mt-0.5 text-secondary text-fg-muted">{{ description() }}</p>
          }
        </div>
        <div class="flex shrink-0 items-center gap-2">
          <ng-content select="[card-actions]" />
        </div>
      </header>
    }
    <div
      [class]="flush() ? '' : compact() ? 'p-3' : 'p-4'"
      [class.border-t]="flush() && !!heading()"
      [class.border-border]="flush()"
    >
      <ng-content />
    </div>
  `,
})
export class Card {
  readonly heading = input<string | null>(null);
  readonly description = input<string | null>(null);
  /** 12px padding instead of 16px. */
  readonly compact = input(false);
  /** No body padding: for tables that run edge to edge. */
  readonly flush = input(false);
}
