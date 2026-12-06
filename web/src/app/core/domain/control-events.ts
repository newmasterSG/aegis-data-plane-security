import { SecurityEventRecord, SecuritySeverity } from '../api/models';

/** Human labels for the stable, dotted security event types (Aegis.Contracts/Security/SecurityEvent.cs). */
export const EVENT_TYPE_LABELS: Record<string, string> = {
  'auth.failed': 'Authentication failed',
  'authz.denied': 'Permission denied',
  'policy.request_blocked': 'Request blocked',
  'policy.response_blocked': 'Response blocked',
  'guardrail.unavailable': 'Guardrail unavailable',
  'apikey.created': 'API key created',
  'apikey.revoked': 'API key revoked',
  'policy.version_created': 'Policy version created',
  'policy.version_activated': 'Policy version activated',
  'policy.activation_rejected': 'Policy activation rejected',
  'policy.drift_repaired': 'Policy drift repaired',
  'license.installed': 'License installed',
  'license.status_changed': 'License status changed',
};

export const SEVERITIES: readonly SecuritySeverity[] = [
  'info',
  'low',
  'medium',
  'high',
  'critical',
];

export function eventTypeLabel(type: string): string {
  return EVENT_TYPE_LABELS[type] ?? type;
}

/** Who did it: the actor recorded in details for admin actions, otherwise the principal. */
export function actorOf(event: SecurityEventRecord): string | null {
  const actor = event.details?.['actor'];
  if (typeof actor === 'string' && actor) {
    return actor;
  }
  if (event.principal_type && event.subject) {
    return `${event.principal_type}:${event.subject}`;
  }
  return event.subject;
}

/** A one-line summary of the details object, so the table is readable without opening each row. */
export function summarize(event: SecurityEventRecord): string {
  const d = event.details ?? {};
  const str = (k: string) =>
    typeof d[k] === 'string' || typeof d[k] === 'number' ? String(d[k]) : null;
  const list = (k: string) => (Array.isArray(d[k]) ? (d[k] as unknown[]).join(', ') : null);

  switch (event.event_type) {
    case 'auth.failed':
      return [str('scheme'), str('reason')].filter(Boolean).join(': ');
    case 'authz.denied':
      return `Needs ${list('required_permissions') ?? 'a permission'} on ${str('method') ?? ''} ${str('path') ?? ''}`.trim();
    case 'policy.request_blocked':
    case 'policy.response_blocked':
      return list('reasons') ?? '';
    case 'guardrail.unavailable':
      return [str('guardrail'), str('consequence')].filter(Boolean).join(': ');
    case 'apikey.created':
      return `Scopes: ${list('scopes') ?? '—'}`;
    case 'policy.version_created':
    case 'policy.version_activated':
      return `Version ${str('version') ?? '?'}`;
    case 'policy.activation_rejected':
      return `Version ${str('version') ?? '?'}: ${str('error') ?? 'rejected by OPA'}`;
    case 'license.status_changed':
      return `${str('from') ?? '?'} → ${str('to') ?? '?'}`;
    default:
      return '';
  }
}
