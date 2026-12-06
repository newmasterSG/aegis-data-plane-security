import { Routes } from '@angular/router';
import { PageData, Shell } from './layout/shell';

const page = (title: string, section?: string): { title: string; data: PageData } => ({
  title: `${title} · Aegis`,
  data: { title, section },
});

/** Every screen is lazy-loaded; ECharts only ships with the screens that draw charts. */
export const routes: Routes = [
  {
    path: '',
    component: Shell,
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'overview' },
      {
        path: 'overview',
        ...page('Overview'),
        loadComponent: () =>
          import('./features/overview/overview-page').then((m) => m.OverviewPage),
      },
      {
        path: 'security',
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'events' },
          {
            path: 'events',
            ...page('Security Events', 'Security'),
            loadComponent: () =>
              import('./features/security-events/security-events-page').then(
                (m) => m.SecurityEventsPage,
              ),
          },
          {
            path: 'policies',
            ...page('Policies', 'Security'),
            loadComponent: () =>
              import('./features/policies/policies-page').then((m) => m.PoliciesPage),
          },
          {
            path: 'data-protection',
            ...page('Data Protection', 'Security'),
            loadComponent: () =>
              import('./features/data-protection/data-protection-page').then(
                (m) => m.DataProtectionPage,
              ),
          },
        ],
      },
      {
        path: 'infrastructure',
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'applications' },
          {
            path: 'applications',
            ...page('Applications', 'AI Infrastructure'),
            loadComponent: () =>
              import('./features/applications/applications-page').then((m) => m.ApplicationsPage),
          },
          {
            path: 'providers',
            ...page('AI Providers', 'AI Infrastructure'),
            loadComponent: () =>
              import('./features/providers/providers-page').then((m) => m.ProvidersPage),
          },
          {
            path: 'routing',
            ...page('Model Routing', 'AI Infrastructure'),
            loadComponent: () =>
              import('./features/model-routing/model-routing-page').then((m) => m.ModelRoutingPage),
          },
        ],
      },
      {
        path: 'management',
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'api-keys' },
          {
            path: 'api-keys',
            ...page('API Keys', 'Management'),
            loadComponent: () =>
              import('./features/api-keys/api-keys-page').then((m) => m.ApiKeysPage),
          },
          {
            path: 'audit-logs',
            ...page('Audit Logs', 'Management'),
            loadComponent: () =>
              import('./features/audit-logs/audit-logs-page').then((m) => m.AuditLogsPage),
          },
          {
            path: 'deployments',
            ...page('Deployments', 'Management'),
            loadComponent: () =>
              import('./features/deployments/deployments-page').then((m) => m.DeploymentsPage),
          },
          {
            path: 'settings',
            ...page('Settings', 'Management'),
            loadComponent: () =>
              import('./features/settings/settings-page').then((m) => m.SettingsPage),
          },
          {
            path: 'license',
            ...page('License', 'Management'),
            loadComponent: () =>
              import('./features/license/license-page').then((m) => m.LicensePage),
          },
        ],
      },
      {
        path: '**',
        ...page('Not found'),
        loadComponent: () =>
          import('./features/not-found/not-found-page').then((m) => m.NotFoundPage),
      },
    ],
  },
];
