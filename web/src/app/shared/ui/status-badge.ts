import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { LucideDynamicIcon, LucideIcon } from '@lucide/angular';
import { Icons } from './icons';

/**
 * Every status the console can show. Each one has a fixed tone, icon and label, so a state never depends on
 * color alone (DESIGN.md §2, §6 Badges, §12).
 */
export type StatusKind =
  // gateway decisions
  | 'allowed'
  | 'redacted'
  | 'blocked'
  | 'failed'
  // health
  | 'healthy'
  | 'degraded'
  | 'offline'
  // severity
  | 'critical'
  | 'high'
  | 'medium'
  | 'low'
  | 'info'
  // lifecycle
  | 'active'
  | 'draft'
  | 'archived'
  | 'revoked'
  | 'expired'
  | 'expiring'
  | 'warning'
  | 'enabled'
  | 'disabled'
  | 'not-licensed';

export type Tone = 'success' | 'warning' | 'danger' | 'info' | 'neutral';

interface StatusSpec {
  tone: Tone;
  icon: LucideIcon;
  label: string;
}

export const STATUS_SPECS: Record<StatusKind, StatusSpec> = {
  allowed: { tone: 'success', icon: Icons.allowed, label: 'Allowed' },
  redacted: { tone: 'warning', icon: Icons.redacted, label: 'Redacted' },
  blocked: { tone: 'danger', icon: Icons.blocked, label: 'Blocked' },
  failed: { tone: 'danger', icon: Icons.failed, label: 'Failed' },

  healthy: { tone: 'success', icon: Icons.healthy, label: 'Healthy' },
  degraded: { tone: 'warning', icon: Icons.degraded, label: 'Degraded' },
  offline: { tone: 'danger', icon: Icons.offline, label: 'Offline' },

  critical: { tone: 'danger', icon: Icons.critical, label: 'Critical' },
  high: { tone: 'danger', icon: Icons.high, label: 'High' },
  medium: { tone: 'warning', icon: Icons.warning, label: 'Medium' },
  low: { tone: 'info', icon: Icons.info, label: 'Low' },
  info: { tone: 'neutral', icon: Icons.info, label: 'Info' },

  active: { tone: 'success', icon: Icons.allowed, label: 'Active' },
  draft: { tone: 'info', icon: Icons.neutral, label: 'Draft' },
  archived: { tone: 'neutral', icon: Icons.inactive, label: 'Archived' },
  revoked: { tone: 'danger', icon: Icons.blocked, label: 'Revoked' },
  expired: { tone: 'neutral', icon: Icons.inactive, label: 'Expired' },
  expiring: { tone: 'warning', icon: Icons.warning, label: 'Expiring soon' },
  warning: { tone: 'warning', icon: Icons.warning, label: 'Warning' },
  enabled: { tone: 'success', icon: Icons.allowed, label: 'Enabled' },
  disabled: { tone: 'neutral', icon: Icons.inactive, label: 'Disabled' },
  'not-licensed': { tone: 'neutral', icon: Icons.lock, label: 'Not licensed' },
};

export const TONE_CLASSES: Record<Tone, string> = {
  success: 'bg-success-tint text-success-fg',
  warning: 'bg-warning-tint text-warning-fg',
  danger: 'bg-danger-tint text-danger-fg',
  info: 'bg-info-tint text-info-fg',
  neutral: 'bg-neutral-tint text-fg-muted',
};

/** Compact semantic status badge: icon + label on a tinted background. */
@Component({
  selector: 'aeg-status-badge',
  imports: [LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'inline-flex' },
  template: `
    <span
      class="inline-flex h-5 items-center gap-1 rounded px-1.5 text-meta font-medium whitespace-nowrap"
      [class]="toneClass()"
    >
      <svg [lucideIcon]="spec().icon" [size]="12" [strokeWidth]="2.25" aria-hidden="true"></svg>
      @if (srPrefix()) {
        <span class="sr-only">{{ srPrefix() }}:</span>
      }
      {{ label() ?? spec().label }}
    </span>
  `,
})
export class StatusBadge {
  readonly status = input.required<StatusKind>();
  /** Overrides the default label, e.g. "Failed closed (503)". */
  readonly label = input<string | null>(null);
  /** Context for screen readers, e.g. "Decision" reads "Decision: Blocked". */
  readonly srPrefix = input<string | null>(null);

  protected readonly spec = computed(() => STATUS_SPECS[this.status()]);
  protected readonly toneClass = computed(() => TONE_CLASSES[this.spec().tone]);
}
