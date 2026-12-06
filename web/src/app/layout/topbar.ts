import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ConnectionSettings } from '../core/settings/connection-settings';
import { GatewayHealthStore } from '../core/state/gateway-health.store';
import { SessionStore } from '../core/state/session.store';
import { ThemeService } from '../core/theme/theme.service';
import { Button } from '../shared/ui/button';
import { Icons } from '../shared/ui/icons';
import { StatusBadge } from '../shared/ui/status-badge';

/**
 * Top bar: section breadcrumb, data source, live gateway health (always visible: DESIGN.md §1 principle 6),
 * theme switch and the signed-in principal.
 */
@Component({
  selector: 'aeg-topbar',
  imports: [Button, LucideDynamicIcon, RouterLink, StatusBadge],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class:
      'flex h-topbar shrink-0 items-center gap-3 border-b border-border bg-background px-4 md:px-6',
  },
  template: `
    @if (showMenuButton()) {
      <button
        aegButton
        variant="ghost"
        size="sm"
        [iconOnly]="true"
        aria-label="Open navigation"
        (click)="menu.emit()"
      >
        <svg [lucideIcon]="icons.menu" [size]="18" aria-hidden="true"></svg>
      </button>
    }

    <nav aria-label="Breadcrumb" class="min-w-0 flex-1">
      <ol class="flex items-center gap-1.5 text-secondary">
        @if (section()) {
          <li class="hidden text-fg-muted sm:block">{{ section() }}</li>
          <li class="hidden text-fg-subtle sm:block" aria-hidden="true">/</li>
        }
        <li class="truncate font-medium text-fg" aria-current="page">{{ pageTitle() }}</li>
      </ol>
    </nav>

    <div class="flex items-center gap-2">
      @if (settings.isDemo()) {
        <a
          routerLink="/management/settings"
          class="hidden h-6 items-center gap-1.5 rounded border border-dashed border-border px-2 text-meta text-fg-muted transition-colors duration-150 hover:text-fg md:inline-flex"
          title="Showing demo data. Switch to the live API in Settings."
        >
          Demo data
        </a>
      }

      <a
        routerLink="/overview"
        class="inline-flex items-center gap-2 rounded-control px-1.5 py-1 transition-colors duration-150 hover:bg-surface-hover"
        [attr.aria-label]="healthLabel()"
        [title]="healthLabel()"
      >
        <span class="hidden text-meta text-fg-muted lg:inline">Gateway</span>
        @if (health.state(); as state) {
          <aeg-status-badge [status]="state" />
        } @else {
          <span class="h-5 w-16 animate-pulse rounded bg-border-subtle"></span>
        }
      </a>

      <span class="mx-1 hidden h-5 w-px bg-border sm:block" aria-hidden="true"></span>

      <button
        aegButton
        variant="ghost"
        size="sm"
        [iconOnly]="true"
        [attr.aria-label]="
          theme.theme() === 'dark' ? 'Switch to light theme' : 'Switch to dark theme'
        "
        [title]="theme.theme() === 'dark' ? 'Light theme' : 'Dark theme'"
        (click)="theme.toggle()"
      >
        <svg
          [lucideIcon]="theme.theme() === 'dark' ? icons.sun : icons.moon"
          [size]="18"
          aria-hidden="true"
        ></svg>
      </button>

      <div class="hidden items-center gap-2.5 pl-1 sm:flex">
        <span
          class="flex size-7 items-center justify-center rounded-full border border-border bg-surface text-meta font-semibold text-fg"
          aria-hidden="true"
          >{{ initials() }}</span
        >
        <div class="hidden leading-tight xl:block">
          <p class="text-secondary font-medium text-fg">{{ session.displayName() }}</p>
          <p class="text-meta text-fg-muted">{{ principalCaption() }}</p>
        </div>
      </div>
    </div>
  `,
})
export class Topbar {
  readonly section = input<string | null>(null);
  readonly pageTitle = input.required<string>();
  readonly showMenuButton = input(false);
  readonly menu = output<void>();

  protected readonly settings = inject(ConnectionSettings);
  protected readonly health = inject(GatewayHealthStore);
  protected readonly session = inject(SessionStore);
  protected readonly theme = inject(ThemeService);
  protected readonly icons = Icons;

  protected readonly healthLabel = computed(() => {
    const state = this.health.state();
    return state ? `Gateway ${state}. Open Overview for details.` : 'Checking gateway health';
  });

  protected readonly initials = computed(() => {
    const name = this.session.displayName();
    const parts = name
      .replace(/@.*/, '')
      .split(/[\s._-]+/)
      .filter(Boolean);
    return (parts[0]?.[0] ?? '?').toUpperCase() + (parts[1]?.[0] ?? '').toUpperCase();
  });

  protected readonly principalCaption = computed(() => {
    const me = this.session.me();
    if (!me) {
      return this.session.meError() ? 'Not authenticated' : '';
    }
    const role = me.roles[0] ?? (me.principal_type === 'api_key' ? 'API key' : 'user');
    return me.tenant ? `${role} · ${me.tenant}` : role;
  });
}
