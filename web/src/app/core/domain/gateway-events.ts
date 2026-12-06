import { ApiKeyInfo, AuditEventRecord, WirePolicyAction } from '../api/models';
import { EntityCategory, Finding, toFindings } from './entity-types';

/**
 * The final decision on one gateway request, as an operator reads it.
 * - allowed:  served unchanged
 * - redacted: served, with PII pseudonymized in the prompt and/or redacted in the answer
 * - blocked:  refused by Aegis; nothing reached the model, or the answer was withheld
 * - failed:   allowed by policy but not served (guardrail unavailable, provider error, cancelled); fails closed
 */
export type Decision = 'allowed' | 'redacted' | 'blocked' | 'failed';

export const DECISIONS: readonly Decision[] = ['allowed', 'redacted', 'blocked', 'failed'];

/** One row of the Security Events screen: an audit_events record joined with the API key that sent it. */
export interface GatewayEvent {
  id: string;
  requestId: string;
  occurredAt: Date;
  /** API key name for service callers; null for people. */
  application: string | null;
  principalType: 'api_key' | 'user' | null;
  subject: string | null;
  /** Person (OIDC subject) for user callers; null for API keys. */
  user: string | null;
  provider: string | null;
  model: string | null;
  eventType: string;
  eventCategory: EntityCategory | 'clean' | 'access' | 'error';
  decision: Decision;
  statusCode: number | null;
  latencyMs: number | null;
  policyVersion: number | null;
  requestFindings: Finding[];
  responseFindings: Finding[];
  requestAction: WirePolicyAction | null;
  responseAction: WirePolicyAction | null;
  reasons: string[];
  transformations: string[];
  error: string | null;
}

export function decisionOf(record: AuditEventRecord): Decision {
  if (record.outcome === 'blocked') {
    return 'blocked';
  }
  if (record.outcome === 'error') {
    return 'failed';
  }
  const d = record.details;
  return d?.request_action === 'redact' || d?.response_action === 'redact' ? 'redacted' : 'allowed';
}

const ERROR_LABELS: Record<string, string> = {
  guardrail_unavailable: 'Guardrail unavailable',
  provider_error: 'Provider error',
  provider_not_enabled: 'Provider not enabled',
  client_cancelled: 'Client cancelled',
};

const CATEGORY_EVENT_LABELS: Record<EntityCategory, string> = {
  secret: 'Secret detected',
  prompt_injection: 'Prompt injection',
  restricted_pii: 'Restricted PII',
  pii: 'PII detected',
};

const CATEGORY_PRECEDENCE: readonly EntityCategory[] = [
  'secret',
  'prompt_injection',
  'restricted_pii',
  'pii',
];

function classify(
  record: AuditEventRecord,
  requestFindings: Finding[],
  responseFindings: Finding[],
): Pick<GatewayEvent, 'eventType' | 'eventCategory'> {
  const d = record.details ?? {};
  if (d.error) {
    return { eventType: ERROR_LABELS[d.error] ?? 'Gateway error', eventCategory: 'error' };
  }

  const reasons = d.reasons ?? [];
  if (reasons.includes('unknown model alias')) {
    return { eventType: 'Unknown model', eventCategory: 'access' };
  }
  if (reasons.includes('provider not licensed')) {
    return { eventType: 'Provider not licensed', eventCategory: 'access' };
  }
  if ((d.request_reasons ?? []).some((r) => r.startsWith('caller lacks permission'))) {
    return { eventType: 'Missing permission', eventCategory: 'access' };
  }

  for (const category of CATEGORY_PRECEDENCE) {
    if (requestFindings.some((f) => f.category === category)) {
      return { eventType: CATEGORY_EVENT_LABELS[category], eventCategory: category };
    }
    if (responseFindings.some((f) => f.category === category)) {
      return {
        eventType: `${CATEGORY_EVENT_LABELS[category]} in response`,
        eventCategory: category,
      };
    }
  }

  return { eventType: 'Clean request', eventCategory: 'clean' };
}

function transformationsOf(
  record: AuditEventRecord,
  requestFindings: Finding[],
  responseFindings: Finding[],
): string[] {
  const d = record.details ?? {};
  const result: string[] = [];
  const editable = (f: Finding) => f.category === 'pii';

  if (d.request_action === 'redact') {
    const types = requestFindings.filter(editable).map((f) => f.label);
    const count = d.pseudonymized_values;
    result.push(
      `Prompt: pseudonymized ${count ?? 'detected'} value${count === 1 ? '' : 's'}` +
        (types.length ? ` (${types.join(', ')})` : '') +
        '; originals restored in the answer',
    );
  }
  if (d.response_action === 'redact') {
    const types = responseFindings.filter(editable).map((f) => f.label);
    result.push(`Answer: redacted one-way` + (types.length ? ` (${types.join(', ')})` : ''));
  }
  return result;
}

/** Maps API key id -> key name, so events can show the application instead of a GUID. */
export function keyNameIndex(keys: readonly ApiKeyInfo[] | undefined): ReadonlyMap<string, string> {
  return new Map((keys ?? []).map((k) => [k.id, k.name]));
}

export function toGatewayEvent(
  record: AuditEventRecord,
  keyNames: ReadonlyMap<string, string>,
): GatewayEvent {
  const d = record.details ?? {};
  const requestFindings = toFindings(d.request_findings);
  const responseFindings = toFindings(d.response_findings);
  const isKey = record.principal_type === 'api_key';

  return {
    id: record.id,
    requestId: record.request_id,
    occurredAt: new Date(record.occurred_at),
    application: isKey
      ? (keyNames.get(record.principal_subject ?? '') ?? shortId(record.principal_subject))
      : null,
    principalType: record.principal_type,
    subject: record.principal_subject,
    user: isKey ? null : record.principal_subject,
    provider: record.provider,
    model: record.model,
    ...classify(record, requestFindings, responseFindings),
    decision: decisionOf(record),
    statusCode: record.status_code,
    latencyMs: record.latency_ms,
    policyVersion: record.policy_version ?? d.policy_version ?? null,
    requestFindings,
    responseFindings,
    requestAction: d.request_action ?? null,
    responseAction: d.response_action ?? null,
    reasons: [...(d.request_reasons ?? []), ...(d.response_reasons ?? []), ...(d.reasons ?? [])],
    transformations: transformationsOf(record, requestFindings, responseFindings),
    error: d.error ?? null,
  };
}

function shortId(id: string | null): string | null {
  return id ? `key ${id.slice(0, 8)}` : null;
}
