import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { LucideDynamicIcon } from '@lucide/angular';
import { Icons } from './icons';
import { Tone } from './status-badge';

const STYLES: Record<Tone, { box: string; icon: string }> = {
  success: { box: 'border-success/30 bg-success-tint', icon: 'text-success-fg' },
  warning: { box: 'border-warning/35 bg-warning-tint', icon: 'text-warning-fg' },
  danger: { box: 'border-danger/35 bg-danger-tint', icon: 'text-danger-fg' },
  info: { box: 'border-info/30 bg-info-tint', icon: 'text-info-fg' },
  neutral: { box: 'border-border bg-surface', icon: 'text-fg-muted' },
};

const ICONS = {
  success: Icons.allowed,
  warning: Icons.warning,
  danger: Icons.alert,
  info: Icons.info,
  neutral: Icons.info,
};

/** Inline notice with an icon and a heading, for states that need attention (never color alone). */
@Component({
  selector: 'aeg-callout',
  imports: [LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block', '[attr.role]': "tone() === 'danger' ? 'alert' : null" },
  template: `
    <div class="flex gap-3 rounded-card border px-4 py-3" [class]="style().box">
      <svg
        [lucideIcon]="icon()"
        [size]="16"
        class="mt-0.5 shrink-0"
        [class]="style().icon"
        aria-hidden="true"
      ></svg>
      <div class="min-w-0 text-secondary">
        @if (heading()) {
          <p class="font-semibold text-fg">{{ heading() }}</p>
        }
        <div
          class="text-fg-muted [&_a]:text-accent [&_a]:underline-offset-2 [&_a:hover]:underline"
          [class.mt-0.5]="!!heading()"
        >
          <ng-content />
        </div>
      </div>
    </div>
  `,
})
export class Callout {
  readonly tone = input<Tone>('info');
  readonly heading = input<string | null>(null);

  protected readonly style = computed(() => STYLES[this.tone()]);
  protected readonly icon = computed(() => ICONS[this.tone()]);
}
