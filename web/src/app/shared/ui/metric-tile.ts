import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon, LucideIcon } from '@lucide/angular';
import { Tone } from './status-badge';

const ICON_TONES: Record<Tone, string> = {
  success: 'text-success-fg',
  warning: 'text-warning-fg',
  danger: 'text-danger-fg',
  info: 'text-info-fg',
  neutral: 'text-fg-muted',
};

/**
 * One headline number with its unit and time window. A metric never appears without the range it covers
 * (DESIGN.md §8). Optional `link` makes the tile a navigation target (e.g. Blocked -> filtered events).
 */
@Component({
  selector: 'aeg-metric-tile',
  imports: [LucideDynamicIcon, RouterLink, NgTemplateOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block min-w-0' },
  template: `
    <ng-template #body>
      <div class="flex items-center justify-between gap-2">
        <span class="truncate text-secondary text-fg-muted">{{ label() }}</span>
        @if (icon()) {
          <svg [lucideIcon]="icon()!" [size]="16" [class]="iconTone()" aria-hidden="true"></svg>
        }
      </div>
      <div class="mt-2 flex items-baseline gap-1.5">
        @if (loading()) {
          <span class="h-7 w-20 animate-pulse rounded bg-border-subtle" aria-hidden="true"></span>
          <span class="sr-only">Loading</span>
        } @else {
          <span class="num text-[24px] leading-7 font-semibold tracking-tight text-fg">{{
            value()
          }}</span>
          @if (unit()) {
            <span class="text-secondary text-fg-muted">{{ unit() }}</span>
          }
        }
      </div>
      <p
        class="num mt-1.5 truncate text-meta font-medium"
        [class]="detailTone()"
        [title]="detail() ?? ''"
      >
        {{ detailText() }}
      </p>
      <p class="mt-0.5 truncate text-meta text-fg-muted">{{ caption() }}</p>
    </ng-template>

    @if (link()) {
      <a
        [routerLink]="link()"
        [queryParams]="linkParams()"
        class="block h-full rounded-card border border-border bg-surface p-4 transition-colors duration-150 hover:border-fg-subtle hover:bg-surface-hover"
      >
        <ng-container [ngTemplateOutlet]="body" />
      </a>
    } @else {
      <div class="h-full rounded-card border border-border bg-surface p-4">
        <ng-container [ngTemplateOutlet]="body" />
      </div>
    }
  `,
})
export class MetricTile {
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  readonly unit = input<string | null>(null);
  /** The window this value covers, e.g. "Last 24 hours". Required by design. */
  readonly caption = input.required<string>();
  readonly detail = input<string | null>(null);
  readonly tone = input<Tone>('neutral');
  readonly icon = input<LucideIcon | null>(null);
  readonly loading = input(false);
  readonly link = input<string | null>(null);
  readonly linkParams = input<Record<string, string> | null>(null);

  protected readonly iconTone = computed(() => ICON_TONES[this.tone()]);
  /** A non-breaking space keeps every tile the same height when there is no detail line. */
  protected readonly detailText = computed(() => this.detail() ?? ' ');
  protected readonly detailTone = computed(() =>
    this.tone() === 'neutral' ? 'text-fg-muted' : ICON_TONES[this.tone()],
  );
}
