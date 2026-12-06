import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** Page title (24/600), one-line purpose, and page-level actions on the right. */
@Component({
  selector: 'aeg-page-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'mb-6 flex flex-wrap items-end justify-between gap-x-6 gap-y-3' },
  template: `
    <div class="min-w-0">
      <h1 class="text-page-title font-semibold tracking-tight text-fg">{{ heading() }}</h1>
      @if (description()) {
        <p class="mt-1 max-w-3xl text-body text-fg-muted">{{ description() }}</p>
      }
    </div>
    <div class="flex flex-wrap items-center gap-2">
      <ng-content />
    </div>
  `,
})
export class PageHeader {
  readonly heading = input.required<string>();
  readonly description = input<string | null>(null);
}
