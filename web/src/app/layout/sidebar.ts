import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { SessionStore } from '../core/state/session.store';
import { Icons } from '../shared/ui/icons';
import { NAVIGATION } from './navigation';

/**
 * Left navigation. Expanded: 248px with group labels. Collapsed: 64px, icons only, each link keeps its
 * accessible name and a tooltip.
 */
@Component({
  selector: 'aeg-sidebar',
  imports: [RouterLink, RouterLinkActive, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'flex h-full flex-col border-r border-border bg-surface transition-[width] duration-200',
    '[class.w-sidebar]': '!collapsed()',
    '[class.w-sidebar-collapsed]': 'collapsed()',
  },
  template: `
    <div
      class="flex h-topbar shrink-0 items-center gap-2.5 border-b border-border px-4"
      [class.justify-center]="collapsed()"
      [class.px-0]="collapsed()"
    >
      <span
        class="flex size-8 shrink-0 items-center justify-center rounded-control bg-accent text-accent-fg"
      >
        <svg
          [lucideIcon]="icons.security"
          [size]="18"
          [strokeWidth]="2.25"
          aria-hidden="true"
        ></svg>
      </span>
      @if (!collapsed()) {
        <div class="min-w-0 leading-tight">
          <p class="text-body font-semibold tracking-tight text-fg">Aegis</p>
          <p class="truncate text-meta text-fg-muted">AI Security Platform</p>
        </div>
      }
    </div>

    <nav class="min-h-0 flex-1 overflow-y-auto px-3 py-3" aria-label="Main">
      @for (group of navigation; track group.label) {
        <div [class.mt-5]="!$first && !collapsed()" [class.mt-3]="!$first && collapsed()">
          @if (group.label) {
            @if (collapsed()) {
              <div
                class="mx-2 mb-3 border-t border-border"
                role="separator"
                [attr.aria-label]="group.label"
              ></div>
            } @else {
              <p class="mb-1 px-2.5 text-meta font-medium text-fg-subtle">{{ group.label }}</p>
            }
          }
          <ul class="flex flex-col gap-0.5">
            @for (item of group.items; track item.path) {
              <li>
                <a
                  [routerLink]="item.path"
                  routerLinkActive="is-active"
                  ariaCurrentWhenActive="page"
                  [attr.aria-label]="collapsed() ? item.label : null"
                  [title]="collapsed() ? item.label : ''"
                  (click)="navigate.emit()"
                  class="group relative flex h-9 items-center gap-3 rounded-control px-2.5 text-body text-fg-muted transition-colors duration-150 hover:bg-surface-hover hover:text-fg [&.is-active]:bg-surface-hover [&.is-active]:font-medium [&.is-active]:text-fg"
                  [class.justify-center]="collapsed()"
                >
                  <span
                    class="absolute top-1.5 bottom-1.5 left-0 w-0.5 rounded-full bg-accent opacity-0 group-[.is-active]:opacity-100"
                    [class.-left-3]="!collapsed()"
                    [class.-left-1.5]="collapsed()"
                    aria-hidden="true"
                  ></span>
                  <svg
                    [lucideIcon]="item.icon"
                    [size]="18"
                    class="shrink-0 group-[.is-active]:text-accent"
                    aria-hidden="true"
                  ></svg>
                  @if (!collapsed()) {
                    <span class="truncate">{{ item.label }}</span>
                  }
                </a>
              </li>
            }
          </ul>
        </div>
      }
    </nav>

    <div class="shrink-0 border-t border-border p-3">
      @if (!collapsed()) {
        <div class="mb-2 flex items-center justify-between px-2.5 text-meta">
          <span class="text-fg-muted">Edition</span>
          <span class="rounded border border-border px-1.5 py-0.5 font-medium text-fg">{{
            session.editionLabel()
          }}</span>
        </div>
      }
      @if (collapsible()) {
        <button
          type="button"
          class="flex h-9 w-full items-center gap-3 rounded-control px-2.5 text-secondary text-fg-muted transition-colors duration-150 hover:bg-surface-hover hover:text-fg"
          [class.justify-center]="collapsed()"
          [attr.aria-label]="collapsed() ? 'Expand sidebar' : 'Collapse sidebar'"
          [attr.aria-expanded]="!collapsed()"
          (click)="toggle.emit()"
        >
          <svg
            [lucideIcon]="collapsed() ? icons.expand : icons.collapse"
            [size]="18"
            aria-hidden="true"
          ></svg>
          @if (!collapsed()) {
            <span>Collapse</span>
          }
        </button>
      }
    </div>
  `,
})
export class Sidebar {
  readonly collapsed = input(false);
  readonly collapsible = input(true);
  readonly toggle = output<void>();
  /** Fired when a link is followed, so the mobile drawer can close. */
  readonly navigate = output<void>();

  protected readonly session = inject(SessionStore);
  protected readonly navigation = NAVIGATION;
  protected readonly icons = Icons;
}
