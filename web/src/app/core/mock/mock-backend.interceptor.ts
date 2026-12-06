import {
  HttpErrorResponse,
  HttpInterceptorFn,
  HttpRequest,
  HttpResponse,
} from '@angular/common/http';
import { inject } from '@angular/core';
import { Observable, delay, dematerialize, materialize, of, throwError } from 'rxjs';
import {
  ALL_PERMISSIONS,
  ApiErrorBody,
  CreateApiKeyRequest,
  CreatedApiKey,
  Permission,
  PolicyVersionInfo,
  SecuritySeverity,
} from '../api/models';
import { ConnectionSettings } from '../settings/connection-settings';
import { MockDatabase, createMockDatabase } from './mock-data';

let database: MockDatabase | null = null;

function db(): MockDatabase {
  return (database ??= createMockDatabase());
}

const SEVERITY_ORDER: readonly SecuritySeverity[] = ['info', 'low', 'medium', 'high', 'critical'];

/**
 * Answers Aegis admin API calls from in-memory demo data while the data source is `demo`.
 * Mirrors the real endpoints' routes, status codes and error body, so screens behave the same against both.
 */
export const mockBackendInterceptor: HttpInterceptorFn = (req, next) => {
  if (
    !inject(ConnectionSettings).isDemo() ||
    !(req.url.startsWith('/v1/') || req.url === '/health')
  ) {
    return next(req);
  }

  // Realistic latency so loading states are visible; materialize so errors get the same delay.
  return handle(req).pipe(materialize(), delay(180 + Math.random() * 260), dematerialize());
};

function ok<T>(body: T, status = 200): Observable<HttpResponse<T>> {
  return of(new HttpResponse({ status, body }));
}

function problem(status: number, code: string, message: string): Observable<never> {
  const error: ApiErrorBody = { error: { message, type: 'invalid_request_error', code } };
  return throwError(() => new HttpErrorResponse({ status, statusText: code, error }));
}

function handle(req: HttpRequest<unknown>): Observable<HttpResponse<unknown>> {
  const data = db();
  const path = req.url.split('?')[0];
  const method = req.method;
  let match: RegExpMatchArray | null;

  if (method === 'GET' && path === '/health') {
    return ok(data.health);
  }
  if (method === 'GET' && path === '/v1/me') {
    return ok(data.me);
  }

  // --- policies ----------------------------------------------------------------------------------------------
  if (method === 'GET' && path === '/v1/admin/policies') {
    return ok([...data.policies].map((p) => p.info).sort((a, b) => b.version - a.version));
  }
  if (method === 'GET' && path === '/v1/admin/policies/active') {
    const active = data.policies.find((p) => p.info.status === 'active');
    return active ? ok(active) : problem(404, 'not_found', 'No active policy.');
  }
  if (method === 'GET' && (match = path.match(/^\/v1\/admin\/policies\/(\d+)$/))) {
    const doc = data.policies.find((p) => p.info.version === Number(match![1]));
    return doc ? ok(doc) : problem(404, 'not_found', 'Policy version not found.');
  }
  if (method === 'POST' && path === '/v1/admin/policies') {
    const body = req.body as { rego?: string; notes?: string | null };
    const rego = body.rego ?? '';
    if (!/^\s*package\s+aegis\.gateway\b/m.test(rego)) {
      return problem(400, 'invalid_policy', "The module must declare 'package aegis.gateway'.");
    }
    const info: PolicyVersionInfo = {
      id: crypto.randomUUID(),
      version: Math.max(...data.policies.map((p) => p.info.version)) + 1,
      status: 'draft',
      sha256_hex: randomHex(64),
      notes: body.notes?.trim() || null,
      created_by: `user:${data.me.subject}`,
      created_at: new Date().toISOString(),
      activated_by: null,
      activated_at: null,
    };
    data.policies.push({ info, rego });
    pushSecurityEvent('policy.version_created', 'low', {
      version: info.version,
      sha256: info.sha256_hex,
      actor: info.created_by,
    });
    return ok(info, 201);
  }
  if (method === 'POST' && (match = path.match(/^\/v1\/admin\/policies\/(\d+)\/activate$/))) {
    const version = Number(match[1]);
    const target = data.policies.find((p) => p.info.version === version);
    if (!target) {
      return problem(404, 'not_found', 'Policy version not found.');
    }
    if (target.info.status === 'active') {
      return ok({ status: 'alreadyactive', version });
    }
    if (!/\bdecision\s*:?=/.test(target.rego)) {
      pushSecurityEvent('policy.activation_rejected', 'medium', {
        version,
        error: "rule 'decision' is not defined",
      });
      return problem(
        422,
        'policy_rejected',
        `OPA rejected version ${version}; the previous version is still active. rule 'decision' is not defined`,
      );
    }
    for (const p of data.policies) {
      if (p.info.status === 'active') {
        p.info = { ...p.info, status: 'archived' };
      }
    }
    target.info = {
      ...target.info,
      status: 'active',
      activated_by: `user:${data.me.subject}`,
      activated_at: new Date().toISOString(),
    };
    pushSecurityEvent('policy.version_activated', 'medium', {
      version,
      sha256: target.info.sha256_hex,
      actor: target.info.activated_by,
    });
    return ok({ status: 'activated', version });
  }

  // --- API keys ----------------------------------------------------------------------------------------------
  if (method === 'GET' && path === '/v1/admin/api-keys') {
    const tenant = req.params.get('tenant');
    return ok(data.apiKeys.filter((k) => !tenant || k.tenant === tenant));
  }
  if (method === 'POST' && path === '/v1/admin/api-keys') {
    const body = req.body as Partial<CreateApiKeyRequest>;
    if (!body.tenant?.trim() || !body.name?.trim()) {
      return problem(400, 'invalid_request', "'tenant' and 'name' are required.");
    }
    const scopes = body.scopes ?? ['chat:invoke'];
    const unknown = scopes.filter((s) => !ALL_PERMISSIONS.includes(s as Permission));
    if (unknown.length) {
      return problem(400, 'invalid_scopes', `Unknown scopes: ${unknown.join(', ')}.`);
    }
    const days = body.expires_in_days;
    if (days !== undefined && days !== null && (days <= 0 || days > 3650)) {
      return problem(400, 'invalid_request', "'expires_in_days' must be between 1 and 3650.");
    }
    if (!data.tenants.some((t) => t.slug === body.tenant)) {
      return problem(404, 'tenant_not_found', `Tenant '${body.tenant}' does not exist.`);
    }
    const secret = randomBase32(40);
    const prefix = `aeg_${secret.slice(0, 6)}`;
    const created: CreatedApiKey = {
      id: crypto.randomUUID(),
      key: `aeg_${secret}`,
      key_prefix: prefix,
      tenant: body.tenant,
      scopes: [...new Set(scopes)],
      expires_at: days ? new Date(Date.now() + days * 86_400_000).toISOString() : null,
    };
    data.apiKeys.unshift({
      id: created.id,
      tenant: created.tenant,
      name: body.name.trim(),
      key_prefix: prefix,
      scopes: created.scopes,
      created_at: new Date().toISOString(),
      expires_at: created.expires_at,
      revoked_at: null,
    });
    pushSecurityEvent('apikey.created', 'low', {
      api_key_id: created.id,
      tenant: created.tenant,
      scopes: created.scopes,
      actor: `user:${data.me.subject}`,
    });
    return ok(created, 201);
  }
  if (method === 'POST' && (match = path.match(/^\/v1\/admin\/api-keys\/([0-9a-f-]+)\/revoke$/))) {
    const key = data.apiKeys.find((k) => k.id === match![1]);
    if (!key) {
      return problem(404, 'not_found', 'API key not found.');
    }
    if (!key.revoked_at) {
      key.revoked_at = new Date().toISOString();
      pushSecurityEvent('apikey.revoked', 'low', {
        api_key_id: key.id,
        actor: `user:${data.me.subject}`,
      });
    }
    return ok(null, 204);
  }

  // --- events ------------------------------------------------------------------------------------------------
  if (method === 'GET' && path === '/v1/admin/security-events') {
    const type = req.params.get('type');
    const severity = req.params.get('severity') as SecuritySeverity | null;
    const since = req.params.get('since');
    const limit = clampLimit(req.params.get('limit'));
    const minIndex = severity ? SEVERITY_ORDER.indexOf(severity) : 0;
    return ok(
      data.securityEvents
        .filter((e) => !type || e.event_type === type)
        .filter((e) => SEVERITY_ORDER.indexOf(e.severity) >= minIndex)
        .filter((e) => !since || e.occurred_at >= new Date(since).toISOString())
        .slice(0, limit),
    );
  }
  if (method === 'GET' && path === '/v1/admin/audit-events') {
    return ok(data.auditEvents.slice(0, clampLimit(req.params.get('limit'))));
  }

  // --- license -----------------------------------------------------------------------------------------------
  if (method === 'GET' && path === '/v1/admin/license') {
    return ok(data.license);
  }
  if (method === 'PUT' && path === '/v1/admin/license') {
    return problem(
      422,
      'license_rejected',
      'Demo mode: license tokens cannot be verified without the Aegis API.',
    );
  }

  return problem(404, 'not_found', `Demo API has no route for ${method} ${path}.`);
}

function pushSecurityEvent(
  event_type: string,
  severity: SecuritySeverity,
  details: Record<string, unknown>,
): void {
  const data = db();
  data.securityEvents.unshift({
    id: crypto.randomUUID(),
    occurred_at: new Date().toISOString(),
    event_type,
    severity,
    tenant_id: data.tenants[0].id,
    principal_type: 'user',
    subject: data.me.subject,
    source_ip: '127.0.0.1',
    request_id: null,
    details,
  });
}

function clampLimit(value: string | null): number {
  const n = Number(value ?? 100);
  return Math.min(1000, Math.max(1, Number.isFinite(n) ? n : 100));
}

function randomHex(length: number): string {
  const bytes = crypto.getRandomValues(new Uint8Array(length / 2));
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
}

function randomBase32(length: number): string {
  const alphabet = 'abcdefghijklmnopqrstuvwxyz234567';
  return Array.from(crypto.getRandomValues(new Uint8Array(length)), (b) => alphabet[b % 32]).join(
    '',
  );
}
