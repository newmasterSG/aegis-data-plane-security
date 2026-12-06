import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { formatDate, formatDateTime, formatRelative } from './format';

/** A <time> element: local time with tabular numerals; the exact UTC instant is in the tooltip. */
@Component({
  selector: 'aeg-timestamp',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (iso()) {
      <time class="num" [attr.datetime]="iso()" [title]="iso()">{{ text() }}</time>
    } @else {
      <span class="text-fg-subtle">—</span>
    }
  `,
})
export class Timestamp {
  readonly value = input.required<Date | string | null | undefined>();
  readonly format = input<'datetime' | 'date' | 'relative'>('datetime');

  protected readonly iso = computed(() => {
    const v = this.value();
    return v ? new Date(v).toISOString() : null;
  });

  protected readonly text = computed(() => {
    switch (this.format()) {
      case 'date':
        return formatDate(this.value());
      case 'relative':
        return formatRelative(this.value());
      default:
        return formatDateTime(this.value());
    }
  });
}
