/**
 * Wire types of the Aegis admin API (src/Aegis.Api/Endpoints/AdminEndpoints.cs, ee/.../LicenseEndpoints.cs).
 * The API serializes with snake_case_lower, so these mirror the JSON exactly. Map them to view models in
 * core/domain, never in components.
 */

export type Permission =
  | 'chat:invoke'
  | 'pii:allow'
  | 'audit:read'
  | 'policy:read'
  | 'policy:write'
  | 'policy:activate'
  | 'apikey:manage'
  | 'license:manage';

export const ALL_PERMISSIONS: readonly Permission[] = [
  'chat:invoke',
  'pii:allow',
  'audit:read',
  'policy:read',
  'policy:write',
  'policy:activate',
  'apikey:manage',
  'license:manage',
];

/** GET /v1/me */
export interface Me {
  principal_type: 'api_key' | 'user' | null;
  subject: string | null;
  name: string | null;
  tenant: string | null;
  roles: string[];
  permissions: Permission[];
}

// --- Policies ----------------------------------------------------------------------------------------------

export type PolicyVersionStatus = 'draft' | 'active' | 'archived';

/** GET /v1/admin/policies (list item). */
export interface PolicyVersionInfo {
  id: string;
  version: number;
  status: PolicyVersionStatus;
  sha256_hex: string;
  notes: string | null;
  created_by: string;
  created_at: string;
  activated_by: string | null;
  activated_at: string | null;
}

/** GET /v1/admin/policies/{v} and /policies/active */
export interface PolicyVersionDocument {
  info: PolicyVersionInfo;
  rego: string;
}

/** POST /v1/admin/policies/{v}/activate */
export interface PolicyActivationResult {
  status: 'activated' | 'alreadyactive';
  version: number;
}

// --- API keys ----------------------------------------------------------------------------------------------

/** GET /v1/admin/api-keys (list item). The full key is never returned after creation. */
export interface ApiKeyInfo {
  id: string;
  tenant: string;
  name: string;
  key_prefix: string;
  scopes: Permission[];
  created_at: string;
  expires_at: string | null;
  revoked_at: string | null;
}

export interface CreateApiKeyRequest {
  tenant: string;
  name: string;
  scopes: Permission[];
  expires_in_days?: number | null;
}

/** POST /v1/admin/api-keys. `key` is shown exactly once. */
export interface CreatedApiKey {
  id: string;
  key: string;
  key_prefix: string;
  tenant: string;
  scopes: Permission[];
  expires_at: string | null;
}

// --- Security events ---------------------------------------------------------------------------------------

export type SecuritySeverity = 'info' | 'low' | 'medium' | 'high' | 'critical';

export type SecurityEventType =
  | 'auth.failed'
  | 'authz.denied'
  | 'policy.request_blocked'
  | 'policy.response_blocked'
  | 'guardrail.unavailable'
  | 'apikey.created'
  | 'apikey.revoked'
  | 'policy.version_created'
  | 'policy.version_activated'
  | 'policy.activation_rejected'
  | 'policy.drift_repaired'
  | 'license.installed'
  | 'license.status_changed';

/** GET /v1/admin/security-events. Never carries prompt text, secrets or full API keys. */
export interface SecurityEventRecord {
  id: string;
  occurred_at: string;
  event_type: SecurityEventType | string;
  severity: SecuritySeverity;
  tenant_id: string | null;
  principal_type: string | null;
  subject: string | null;
  source_ip: string | null;
  request_id: string | null;
  details: Record<string, unknown> | null;
}

export interface SecurityEventQuery {
  type?: string;
  severity?: SecuritySeverity;
  since?: string;
  limit?: number;
}

// --- Gateway audit trail -----------------------------------------------------------------------------------

export type AuditOutcome = 'allowed' | 'blocked' | 'error';

/** Policy action as written into audit details: request `redact` means reversible pseudonymization. */
export type WirePolicyAction = 'allow' | 'block' | 'redact';

/** Finding counts by entity type, e.g. { "EMAIL_ADDRESS": 2 }. Types and counts only, never values. */
export type FindingCounts = Record<string, number>;

/** Keys the gateway writes into audit_events.details (ChatCompletionPipeline). All optional. */
export interface AuditDetails {
  policy_version?: number;
  request_findings?: FindingCounts;
  request_action?: WirePolicyAction;
  request_reasons?: string[];
  pseudonymized_values?: number;
  response_findings?: FindingCounts;
  response_action?: WirePolicyAction;
  response_reasons?: string[];
  reasons?: string[];
  error?: string;
  guardrail?: string;
  provider_status?: number | null;
  [key: string]: unknown;
}

/** GET /v1/admin/audit-events: one gateway decision per row. */
export interface AuditEventRecord {
  id: string;
  occurred_at: string;
  request_id: string;
  tenant_id: string | null;
  principal_type: 'api_key' | 'user' | null;
  principal_subject: string | null;
  model: string | null;
  provider: string | null;
  outcome: AuditOutcome;
  status_code: number | null;
  latency_ms: number | null;
  policy_version: number | null;
  details: AuditDetails | null;
}

// --- Health ------------------------------------------------------------------------------------------------

export type HealthStatusWire = 'Healthy' | 'Degraded' | 'Unhealthy';

export interface HealthCheckEntry {
  status: HealthStatusWire;
  durationMs: number;
  description: string | null;
  tags: string[];
}

/** GET /health (HealthResponseWriter, camelCase). */
export interface HealthReport {
  status: HealthStatusWire;
  durationMs: number;
  checks: Record<string, HealthCheckEntry>;
}

// --- License (enterprise module) ---------------------------------------------------------------------------

export type LicenseStatus = 'not_loaded' | 'missing' | 'invalid' | 'valid' | 'grace' | 'expired';

/** GET /v1/admin/license. Only present when the API is built with ee/. */
export interface LicenseInfo {
  status: LicenseStatus;
  /** What the vendor needs to issue an offline license. */
  deployment_id: string | null;
  license_id: string | null;
  customer: string | null;
  edition: string;
  plan: string | null;
  features: string[];
  expires_at: string | null;
  grace_until: string | null;
  error: string | null;
}

// --- Errors ------------------------------------------------------------------------------------------------

/** Error body shared by the gateway and admin API. */
export interface ApiErrorBody {
  error: { message: string; type: string; code: string };
}
