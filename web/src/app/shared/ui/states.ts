import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { LucideDynamicIcon, LucideIcon } from '@lucide/angular';
import { ApiProblem, toApiProblem } from '../../core/api/api-error';
import { Button } from './button';
import { Icons } from './icons';

/** Skeleton rows while data loads. Announces itself to screen readers once. */
@Component({
  selector: 'aeg-loading-state',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block', role: 'status', 'aria-live': 'polite' },
  template: `
    <span class="sr-only">{{ label() }}</span>
    <div class="flex flex-col gap-3" [class.p-4]="padded()" aria-hidden="true">
      @for (row of rowList(); track $index) {
        <div class="flex items-center gap-4">
          <div class="h-3 w-24 animate-pulse rounded bg-border-subtle"></div>
          <div
            class="h-3 flex-1 animate-pulse rounded bg-border-subtle"
            [style.max-width.%]="row"
          ></div>
          <div class="h-3 w-16 animate-pulse rounded bg-border-subtle"></div>
        </div>
      }
    </div>
  `,
})
export class LoadingState {
  readonly rows = input(5);
  readonly label = input('Loading…');
  readonly padded = input(true);

  protected readonly rowList = computed(() =>
    Array.from({ length: this.rows() }, (_, i) => 55 + ((i * 37) % 40)),
  );
}

/** Nothing to show: says why and, optionally, what to do (actions are projected). */
@Component({
  selector: 'aeg-empty-state',
  imports: [LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex flex-col items-center justify-center px-6 py-12 text-center' },
  template: `
    <svg
      [lucideIcon]="icon()"
      [size]="32"
      [strokeWidth]="1.5"
      class="text-fg-subtle"
      aria-hidden="true"
    ></svg>
    <p class="mt-3 text-body font-semibold text-fg">{{ heading() }}</p>
    @if (description()) {
      <p class="mt-1 max-w-md text-secondary text-fg-muted">{{ description() }}</p>
    }
    <div class="mt-4 flex gap-2 empty:hidden"><ng-content /></div>
  `,
})
export class EmptyState {
  readonly heading = input.required<string>();
  readonly description = input<string | null>(null);
  readonly icon = input<LucideIcon>(Icons.empty);
}

/** A failed request, explained, with a retry when it can help. */
@Component({
  selector: 'aeg-error-state',
  imports: [LucideDynamicIcon, Button],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'flex flex-col items-center justify-center px-6 py-12 text-center',
    role: 'alert',
  },
  template: `
    <svg
      [lucideIcon]="problem().status === 403 || problem().status === 401 ? icons.lock : icons.alert"
      [size]="32"
      [strokeWidth]="1.5"
      class="text-danger-fg"
      aria-hidden="true"
    ></svg>
    <p class="mt-3 text-body font-semibold text-fg">{{ problem().title }}</p>
    <p class="mt-1 max-w-md text-secondary text-fg-muted">{{ problem().message }}</p>
    <p class="aeg-mono mt-2 text-fg-subtle">{{ problem().code }}</p>
    @if (retryable()) {
      <button aegButton size="sm" class="mt-4" (click)="retry.emit()">
        <svg [lucideIcon]="icons.refresh" [size]="14" aria-hidden="true"></svg>
        Try again
      </button>
    }
  `,
})
export class ErrorState {
  readonly error = input.required<unknown>();
  readonly retry = output<void>();

  protected readonly icons = Icons;
  protected readonly problem = computed<ApiProblem>(() => toApiProblem(this.error()));
  protected readonly retryable = computed(() => ![401, 403, 404].includes(this.problem().status));
}
