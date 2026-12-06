import { BreakpointObserver } from '@angular/cdk/layout';
import { A11yModule } from '@angular/cdk/a11y';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRouteSnapshot, NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter, map, startWith } from 'rxjs';
import { Sidebar } from './sidebar';
import { Topbar } from './topbar';

const COLLAPSED_KEY = 'aegis.sidebarCollapsed';

/** Route data every page declares, used for the breadcrumb and document title. */
export interface PageData {
  title: string;
  section?: string;
}

/**
 * Application shell (DESIGN.md §4, §13):
 * - desktop (≥1280px): full sidebar, collapsible
 * - tablet (768–1279px): collapsed sidebar by default, expandable
 * - mobile (<768px): sidebar hidden behind a menu button, opened as an overlay drawer
 */
@Component({
  selector: 'aeg-shell',
  imports: [RouterOutlet, Sidebar, Topbar, A11yModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'flex h-dvh overflow-hidden bg-background',
    '(document:keydown.escape)': 'mobileOpen.set(false)',
  },
  template: `
    <a
      href="#main"
      class="sr-only z-50 rounded-control bg-accent px-3 py-2 text-accent-fg focus:not-sr-only focus:fixed focus:top-3 focus:left-3"
      >Skip to main content</a
    >

    @if (!isMobile()) {
      <aeg-sidebar class="shrink-0" [collapsed]="collapsed()" (toggle)="toggleCollapsed()" />
    } @else if (mobileOpen()) {
      <div
        class="aeg-dialog-backdrop fixed inset-0 z-40"
        (click)="mobileOpen.set(false)"
        aria-hidden="true"
      ></div>
      <aeg-sidebar
        class="fixed inset-y-0 left-0 z-50"
        role="dialog"
        aria-modal="true"
        aria-label="Navigation"
        cdkTrapFocus
        [cdkTrapFocusAutoCapture]="true"
        [collapsible]="false"
        (navigate)="mobileOpen.set(false)"
      />
    }

    <div class="flex min-w-0 flex-1 flex-col">
      <aeg-topbar
        [pageTitle]="page().title"
        [section]="page().section ?? null"
        [showMenuButton]="isMobile()"
        (menu)="mobileOpen.set(true)"
      />
      <main id="main" tabindex="-1" class="min-h-0 flex-1 overflow-y-auto focus:outline-none">
        <div class="mx-auto w-full max-w-[1600px] p-4 md:p-6">
          <router-outlet />
        </div>
      </main>
    </div>
  `,
})
export class Shell {
  private readonly router = inject(Router);
  private readonly breakpoints = inject(BreakpointObserver);

  private readonly width = toSignal(
    this.breakpoints
      .observe(['(min-width: 768px)', '(min-width: 1280px)'])
      .pipe(
        map((state) =>
          state.breakpoints['(min-width: 1280px)']
            ? 'desktop'
            : state.breakpoints['(min-width: 768px)']
              ? 'tablet'
              : 'mobile',
        ),
      ),
    { initialValue: 'desktop' as const },
  );

  private readonly userCollapsed = signal<boolean | null>(readCollapsed());

  protected readonly mobileOpen = signal(false);
  protected readonly isMobile = computed(() => this.width() === 'mobile');
  protected readonly collapsed = computed(() => this.userCollapsed() ?? this.width() === 'tablet');

  protected readonly page = toSignal(
    this.router.events.pipe(
      filter((e) => e instanceof NavigationEnd),
      startWith(null),
      map(() => deepestData(this.router.routerState.snapshot.root)),
    ),
    { initialValue: { title: '' } as PageData },
  );

  protected toggleCollapsed(): void {
    const next = !this.collapsed();
    this.userCollapsed.set(next);
    try {
      localStorage.setItem(COLLAPSED_KEY, String(next));
    } catch {
      // not persisted
    }
  }
}

function deepestData(route: ActivatedRouteSnapshot): PageData {
  let current = route;
  while (current.firstChild) {
    current = current.firstChild;
  }
  return (current.data as PageData | undefined)?.title
    ? (current.data as PageData)
    : { title: 'Aegis' };
}

function readCollapsed(): boolean | null {
  try {
    const value = localStorage.getItem(COLLAPSED_KEY);
    return value === null ? null : value === 'true';
  } catch {
    return null;
  }
}
