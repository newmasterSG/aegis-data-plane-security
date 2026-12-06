import { DOCUMENT } from '@angular/common';
import { Injectable, inject, signal } from '@angular/core';

export type Theme = 'dark' | 'light';

const THEME_KEY = 'aegis.theme';

/**
 * Dark-first theme switch (DESIGN.md: "Dark-first, Light-mode supported"). Sets <html data-theme>.
 * The attribute is written synchronously with the signal, so anything that reads CSS variables when `theme()`
 * changes (charts) sees the new values.
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly document = inject(DOCUMENT);
  private readonly themeState = signal<Theme>(readTheme());

  readonly theme = this.themeState.asReadonly();

  constructor() {
    this.apply(this.themeState());
  }

  set(theme: Theme): void {
    this.apply(theme);
    this.themeState.set(theme);
  }

  toggle(): void {
    this.set(this.themeState() === 'dark' ? 'light' : 'dark');
  }

  private apply(theme: Theme): void {
    this.document.documentElement.dataset['theme'] = theme;
    try {
      localStorage.setItem(THEME_KEY, theme);
    } catch {
      // ignore: the preference simply is not persisted
    }
  }
}

function readTheme(): Theme {
  try {
    return localStorage.getItem(THEME_KEY) === 'light' ? 'light' : 'dark';
  } catch {
    return 'dark';
  }
}
