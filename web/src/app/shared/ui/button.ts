import { Directive, computed, input } from '@angular/core';

/** `danger-ghost`: a quiet destructive action in table rows; the solid `danger` is for confirmation buttons. */
export type ButtonVariant = 'primary' | 'secondary' | 'ghost' | 'danger' | 'danger-ghost';
export type ButtonSize = 'sm' | 'md';

const BASE =
  'inline-flex shrink-0 items-center justify-center gap-2 rounded-control font-medium whitespace-nowrap ' +
  'transition-colors duration-150 select-none focus-visible:outline-2 focus-visible:outline-offset-2 ' +
  'focus-visible:outline-focus disabled:pointer-events-none disabled:opacity-50 aria-disabled:pointer-events-none ' +
  'aria-disabled:opacity-50';

const VARIANTS: Record<ButtonVariant, string> = {
  primary: 'bg-accent text-accent-fg hover:bg-accent-hover active:brightness-95',
  secondary:
    'border border-border bg-surface text-fg hover:bg-surface-hover active:bg-border-subtle',
  ghost: 'text-fg-muted hover:bg-surface-hover hover:text-fg active:bg-border-subtle',
  danger: 'bg-danger text-white hover:brightness-110 active:brightness-95',
  'danger-ghost': 'text-danger-fg hover:bg-danger-tint active:bg-danger-tint',
};

const SIZES: Record<ButtonSize, string> = {
  sm: 'h-8 px-3 text-secondary',
  md: 'h-9 px-4 text-body',
};

const ICON_SIZES: Record<ButtonSize, string> = {
  sm: 'size-8 text-secondary',
  md: 'size-9 text-body',
};

/**
 * Button styles on native <button>/<a> elements, so semantics, focus and keyboard behaviour stay native.
 * Use one primary action per section (DESIGN.md §6). Icon-only buttons need an aria-label.
 *
 * <button aegButton variant="primary">Create key</button>
 */
@Directive({
  selector: 'button[aegButton], a[aegButton]',
  host: { '[class]': 'classes()' },
})
export class Button {
  readonly variant = input<ButtonVariant>('secondary');
  readonly size = input<ButtonSize>('md');
  /** Square icon-only button. */
  readonly iconOnly = input(false);

  protected readonly classes = computed(
    () =>
      `${BASE} ${VARIANTS[this.variant()]} ${this.iconOnly() ? ICON_SIZES[this.size()] : SIZES[this.size()]}`,
  );
}
