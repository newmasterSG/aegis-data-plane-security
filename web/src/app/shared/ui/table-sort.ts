import {
  ChangeDetectionStrategy,
  Component,
  WritableSignal,
  computed,
  input,
  signal,
} from '@angular/core';
import { LucideDynamicIcon } from '@lucide/angular';
import { Icons } from './icons';

export type SortDirection = 'asc' | 'desc';

type Accessor<T> = (row: T) => string | number | null | undefined;

/**
 * Sort state for one table. Holds the active column and direction; `apply` sorts a copy of the rows.
 * Put `[attr.aria-sort]="sort.ariaSort('col')"` on the <th> and an <aeg-sort-header> inside it.
 */
export class TableSort<T, K extends string> {
  readonly key: WritableSignal<K>;
  readonly direction: WritableSignal<SortDirection>;
  private readonly accessors: Record<K, Accessor<T>>;

  constructor(
    accessors: Record<K, Accessor<T>>,
    initialKey: K,
    initialDirection: SortDirection = 'desc',
  ) {
    this.accessors = accessors;
    this.key = signal(initialKey);
    this.direction = signal(initialDirection);
  }

  toggle(key: K): void {
    if (this.key() === key) {
      this.direction.update((d) => (d === 'asc' ? 'desc' : 'asc'));
    } else {
      this.key.set(key);
      this.direction.set('asc');
    }
  }

  ariaSort(key: K): 'ascending' | 'descending' | 'none' {
    if (this.key() !== key) {
      return 'none';
    }
    return this.direction() === 'asc' ? 'ascending' : 'descending';
  }

  apply(rows: readonly T[]): T[] {
    const accessor = this.accessors[this.key()];
    const factor = this.direction() === 'asc' ? 1 : -1;
    return [...rows].sort((a, b) => {
      const x = accessor(a);
      const y = accessor(b);
      if (x === y) {
        return 0;
      }
      if (x === null || x === undefined) {
        return 1;
      }
      if (y === null || y === undefined) {
        return -1;
      }
      return (
        (typeof x === 'number' && typeof y === 'number'
          ? x - y
          : String(x).localeCompare(String(y))) * factor
      );
    });
  }
}

/** Header button for a sortable column. */
@Component({
  selector: 'aeg-sort-header',
  imports: [LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <button
      type="button"
      class="-mx-1 inline-flex items-center gap-1 rounded px-1 py-0.5 transition-colors duration-150 hover:text-fg"
      [class.text-fg]="active()"
      (click)="sort().toggle(column())"
    >
      {{ label() }}
      <svg
        [lucideIcon]="icon()"
        [size]="12"
        aria-hidden="true"
        [class.opacity-50]="!active()"
      ></svg>
    </button>
  `,
})
export class SortHeader<K extends string> {
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  readonly sort = input.required<TableSort<any, K>>();
  readonly column = input.required<K>();
  readonly label = input.required<string>();

  protected readonly active = computed(() => this.sort().key() === this.column());
  protected readonly icon = computed(() =>
    !this.active()
      ? Icons.sortNone
      : this.sort().direction() === 'asc'
        ? Icons.sortAsc
        : Icons.sortDesc,
  );
}
