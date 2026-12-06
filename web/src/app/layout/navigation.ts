import { LucideIcon } from '@lucide/angular';
import { Icons } from '../shared/ui/icons';

export interface NavItem {
  label: string;
  path: string;
  icon: LucideIcon;
}

export interface NavGroup {
  /** null for the ungrouped top entry (Overview). */
  label: string | null;
  items: NavItem[];
}

/** Main navigation (DESIGN.md §7). Shallow: groups and one level of items. */
export const NAVIGATION: readonly NavGroup[] = [
  {
    label: null,
    items: [{ label: 'Overview', path: '/overview', icon: Icons.overview }],
  },
  {
    label: 'Security',
    items: [
      { label: 'Security Events', path: '/security/events', icon: Icons.events },
      { label: 'Policies', path: '/security/policies', icon: Icons.policies },
      { label: 'Data Protection', path: '/security/data-protection', icon: Icons.dataProtection },
    ],
  },
  {
    label: 'AI Infrastructure',
    items: [
      { label: 'Applications', path: '/infrastructure/applications', icon: Icons.applications },
      { label: 'AI Providers', path: '/infrastructure/providers', icon: Icons.providers },
      { label: 'Model Routing', path: '/infrastructure/routing', icon: Icons.routing },
    ],
  },
  {
    label: 'Management',
    items: [
      { label: 'API Keys', path: '/management/api-keys', icon: Icons.apiKeys },
      { label: 'Audit Logs', path: '/management/audit-logs', icon: Icons.audit },
      { label: 'Deployments', path: '/management/deployments', icon: Icons.deployments },
      { label: 'Settings', path: '/management/settings', icon: Icons.settings },
      { label: 'License', path: '/management/license', icon: Icons.license },
    ],
  },
];
