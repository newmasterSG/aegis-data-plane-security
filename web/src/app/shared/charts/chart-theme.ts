import { DOCUMENT } from '@angular/common';
import { Injectable, computed, inject } from '@angular/core';
import { ThemeService } from '../../core/theme/theme.service';
import { Decision } from '../../core/domain/gateway-events';

/** Chart colors, read from the CSS design tokens of the current theme (never hardcoded here). */
export interface ChartPalette {
  fg: string;
  fgMuted: string;
  fgSubtle: string;
  surface: string;
  surfaceElevated: string;
  border: string;
  grid: string;
  primary: string;
  decisions: Record<Decision, string>;
  fontFamily: string;
  fontMono: string;
  reducedMotion: boolean;
}

/**
 * Decision series use status hues validated for color-vision deficiency on each theme's surface
 * (--aeg-chart-*). They are always paired with a legend, tooltips and a fixed stack order; Blocked also gets a
 * hatch texture, so identity never depends on color alone.
 */
@Injectable({ providedIn: 'root' })
export class ChartTheme {
  private readonly document = inject(DOCUMENT);
  private readonly theme = inject(ThemeService);

  readonly palette = computed<ChartPalette>(() => {
    this.theme.theme(); // re-read tokens when the theme changes
    const style = getComputedStyle(this.document.documentElement);
    const v = (name: string) => style.getPropertyValue(name).trim();
    return {
      fg: v('--aeg-fg'),
      fgMuted: v('--aeg-fg-muted'),
      fgSubtle: v('--aeg-fg-subtle'),
      surface: v('--aeg-surface'),
      surfaceElevated: v('--aeg-surface-elevated'),
      border: v('--aeg-border'),
      grid: v('--aeg-chart-grid'),
      primary: v('--aeg-chart-primary'),
      decisions: {
        allowed: v('--aeg-chart-allowed'),
        redacted: v('--aeg-chart-redacted'),
        blocked: v('--aeg-chart-blocked'),
        failed: v('--aeg-fg-subtle'),
      },
      fontFamily: "'Inter Variable', ui-sans-serif, system-ui, sans-serif",
      fontMono: "'JetBrains Mono Variable', ui-monospace, monospace",
      reducedMotion:
        this.document.defaultView?.matchMedia('(prefers-reduced-motion: reduce)').matches ?? false,
    };
  });
}
