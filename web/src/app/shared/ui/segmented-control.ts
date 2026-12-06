import { ChangeDetectionStrategy, Component, input, model } from '@angular/core';

export interface SegmentOption<T extends string> {
  value: T;
  label: string;
  /** Accessible name when the label is terse, e.g. "Last 24 hours" for "24h". */
  ariaLabel?: string;
}

/** A small single-choice switch, e.g. the time range selector. Keyboard: Tab to focus, Enter/Space to choose. */
@Component({
  selector: 'aeg-segmented-control',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'inline-flex' },
  template: `
    <div
      role="group"
      [attr.aria-label]="ariaLabel()"
      class="inline-flex h-8 items-center gap-0.5 rounded-control border border-border bg-surface p-0.5"
    >
      @for (option of options(); track option.value) {
        <button
          type="button"
          class="num h-full rounded px-2.5 text-secondary font-medium transition-colors duration-150"
          [class]="
            option.value === value()
              ? 'bg-surface-elevated text-fg shadow-[inset_0_0_0_1px_var(--aeg-border)]'
              : 'text-fg-muted hover:text-fg'
          "
          [attr.aria-pressed]="option.value === value()"
          [attr.aria-label]="option.ariaLabel ?? null"
          (click)="value.set(option.value)"
        >
          {{ option.label }}
        </button>
      }
    </div>
  `,
})
export class SegmentedControl<T extends string> {
  readonly options = input.required<readonly SegmentOption<T>[]>();
  readonly value = model.required<T>();
  readonly ariaLabel = input.required<string>();
}
