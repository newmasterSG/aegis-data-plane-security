import { ApiKeyInfo, Permission } from '../api/models';

export type ApiKeyState = 'active' | 'expiring' | 'expired' | 'revoked';

const EXPIRING_WINDOW_MS = 14 * 24 * 60 * 60 * 1000;

export function apiKeyState(key: ApiKeyInfo, now: number): ApiKeyState {
  if (key.revoked_at) {
    return 'revoked';
  }
  if (key.expires_at) {
    const expires = new Date(key.expires_at).getTime();
    if (expires <= now) {
      return 'expired';
    }
    if (expires - now <= EXPIRING_WINDOW_MS) {
      return 'expiring';
    }
  }
  return 'active';
}

/** What each scope allows, worded for the create-key form (README "Permissions and default roles"). */
export const SCOPE_DESCRIPTIONS: Record<Permission, string> = {
  'chat:invoke': 'Send chat completions through the gateway.',
  'pii:allow':
    'Send ordinary PII to models without pseudonymization. Restricted PII (cards, SSNs, …) is still blocked.',
  'audit:read': 'Read audit and security events.',
  'policy:read': 'Read policy versions.',
  'policy:write': 'Create policy drafts.',
  'policy:activate': 'Activate or roll back policy versions.',
  'apikey:manage': 'Create, list and revoke API keys.',
  'license:manage': 'View and install the license.',
};

/** Scopes that change what reaches a model or who controls Aegis; the form flags them. */
export const SENSITIVE_SCOPES: ReadonlySet<Permission> = new Set([
  'pii:allow',
  'policy:activate',
  'apikey:manage',
  'license:manage',
]);
