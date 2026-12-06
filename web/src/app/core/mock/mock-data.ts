/**
 * Deterministic demo data for the mock admin API. Shapes match the real endpoints exactly; values are
 * synthetic. Like the real API, nothing here contains prompt text, secrets or full API keys.
 */
import {
  ApiKeyInfo,
  AuditDetails,
  AuditEventRecord,
  HealthReport,
  LicenseInfo,
  Me,
  Permission,
  PolicyVersionInfo,
  SecurityEventRecord,
  SecuritySeverity,
} from '../api/models';
import { BUNDLED_POLICY_REGO } from './bundled-policy';

/** Mulberry32: small seeded PRNG so the demo looks the same on every load. */
function rng(seed: number): () => number {
  let a = seed;
  return () => {
    a |= 0;
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function uuid(next: () => number): string {
  const hex = Array.from({ length: 32 }, () => Math.floor(next() * 16).toString(16)).join('');
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-4${hex.slice(13, 16)}-a${hex.slice(17, 20)}-${hex.slice(20)}`;
}

function pick<T>(next: () => number, items: readonly T[]): T {
  return items[Math.floor(next() * items.length)];
}

function weighted<T>(next: () => number, items: readonly (readonly [T, number])[]): T {
  const total = items.reduce((s, [, w]) => s + w, 0);
  let r = next() * total;
  for (const [item, w] of items) {
    r -= w;
    if (r <= 0) {
      return item;
    }
  }
  return items[items.length - 1][0];
}

const HOUR = 3_600_000;
const DAY = 24 * HOUR;

export interface MockDatabase {
  me: Me;
  tenants: { id: string; slug: string }[];
  apiKeys: ApiKeyInfo[];
  policies: { info: PolicyVersionInfo; rego: string }[];
  auditEvents: AuditEventRecord[];
  securityEvents: SecurityEventRecord[];
  health: HealthReport;
  license: LicenseInfo;
}

export function createMockDatabase(now = Date.now()): MockDatabase {
  const next = rng(20261206);
  const iso = (t: number) => new Date(t).toISOString();

  const tenants = [
    { id: uuid(next), slug: 'dev' },
    { id: uuid(next), slug: 'acme' },
  ];

  const keyDefs: [string, Permission[], number, number | null, number | null][] = [
    // name, scopes, created (days ago), expires (days from now), revoked (days ago)
    ['support-copilot', ['chat:invoke'], 64, null, null],
    ['hr-assistant', ['chat:invoke', 'pii:allow'], 41, 320, null],
    ['code-review-bot', ['chat:invoke'], 33, 9, null],
    ['sales-email-drafter', ['chat:invoke'], 22, null, null],
    ['analytics-agent', ['chat:invoke'], 12, 90, null],
    ['siem-exporter', ['audit:read'], 8, null, null],
    ['legacy-integration', ['chat:invoke'], 120, null, 15],
  ];

  const apiKeys: ApiKeyInfo[] = keyDefs.map(([name, scopes, created, expires, revoked]) => ({
    id: uuid(next),
    tenant: 'dev',
    name,
    key_prefix: `aeg_${Math.floor(next() * 36 ** 6)
      .toString(36)
      .padStart(6, '0')}`,
    scopes,
    created_at: iso(now - created * DAY),
    expires_at: expires === null ? null : iso(now + expires * DAY),
    revoked_at: revoked === null ? null : iso(now - revoked * DAY),
  }));

  const callers = apiKeys.filter((k) => !k.revoked_at && k.scopes.includes('chat:invoke'));
  const people = ['alice@acme.example', 'bob@acme.example', 'erin@acme.example'];

  // --- policies: bootstrap v1, migration v2 (prompt injection), customized v3 active, v4 draft -----------------
  const policy = (
    version: number,
    status: PolicyVersionInfo['status'],
    notes: string,
    createdBy: string,
    createdDaysAgo: number,
    activatedDaysAgo: number | null,
    rego: string,
  ) => ({
    info: {
      id: uuid(next),
      version,
      status,
      sha256_hex: Array.from({ length: 64 }, () => Math.floor(next() * 16).toString(16)).join(''),
      notes,
      created_by: createdBy,
      created_at: iso(now - createdDaysAgo * DAY),
      activated_by: activatedDaysAgo === null ? null : createdBy,
      activated_at: activatedDaysAgo === null ? null : iso(now - activatedDaysAgo * DAY),
    },
    rego,
  });

  const policies = [
    policy(
      1,
      'archived',
      'Bundled policy (bootstrap import)',
      'system',
      70,
      70,
      BUNDLED_POLICY_REGO.replace(/\n# Requests only[\s\S]*?\n}\n/, '\n'),
    ),
    policy(
      2,
      'archived',
      'Data migration: PromptInjectionPolicy',
      'system',
      45,
      45,
      BUNDLED_POLICY_REGO,
    ),
    policy(
      3,
      'active',
      'Treat MEDICAL_LICENSE as restricted PII',
      'user:alice@acme.example',
      6,
      6,
      BUNDLED_POLICY_REGO.replace('\t"CRYPTO",\n', '\t"CRYPTO",\n\t"MEDICAL_LICENSE",\n'),
    ),
    policy(
      4,
      'draft',
      'Allow IP addresses for the network-ops assistant',
      'user:alice@acme.example',
      1,
      null,
      BUNDLED_POLICY_REGO.replace('\t"CRYPTO",\n', '\t"CRYPTO",\n\t"MEDICAL_LICENSE",\n'),
    ),
  ];

  // --- gateway decisions -------------------------------------------------------------------------------------
  type Scenario =
    | 'clean'
    | 'pii'
    | 'pii_response'
    | 'secret'
    | 'injection'
    | 'restricted'
    | 'guardrail'
    | 'provider_error'
    | 'unknown_model';
  const scenarios: readonly (readonly [Scenario, number])[] = [
    ['clean', 79],
    ['pii', 9],
    ['pii_response', 2.5],
    ['secret', 2.6],
    ['injection', 2.8],
    ['restricted', 1.6],
    ['guardrail', 0.9],
    ['provider_error', 1.1],
    ['unknown_model', 0.5],
  ];
  const piiTypes = ['PERSON', 'EMAIL_ADDRESS', 'PHONE_NUMBER', 'IP_ADDRESS', 'IBAN_CODE'];
  const secretTypes = [
    'AWS_ACCESS_KEY_ID',
    'GITHUB_TOKEN',
    'OPENAI_API_KEY',
    'PRIVATE_KEY',
    'PASSWORD_ASSIGNMENT',
    'URI_CREDENTIALS',
  ];
  const injectionTypes = [
    'INSTRUCTION_OVERRIDE',
    'SYSTEM_PROMPT_EXTRACTION',
    'JAILBREAK_PERSONA',
    'AI_DIRECTED_INSTRUCTION',
    'ENCODED_INSTRUCTION_OVERRIDE',
  ];
  const restrictedTypes = ['CREDIT_CARD', 'US_SSN', 'US_BANK_NUMBER', 'CRYPTO'];
  const routes = [
    { model: 'chat-default', provider: 'ollama', weight: 62 },
    { model: 'code-assist', provider: 'vllm', weight: 26 },
    { model: 'summarize', provider: 'ollama', weight: 12 },
  ] as const;

  const auditEvents: AuditEventRecord[] = [];
  const securityEvents: SecurityEventRecord[] = [];
  const securityEvent = (
    t: number,
    event_type: string,
    severity: SecuritySeverity,
    fields: Partial<SecurityEventRecord> = {},
  ) =>
    securityEvents.push({
      id: uuid(next),
      occurred_at: iso(t),
      event_type,
      severity,
      tenant_id: tenants[0].id,
      principal_type: null,
      subject: null,
      source_ip: null,
      request_id: null,
      details: null,
      ...fields,
    });

  const findings = (types: readonly string[], max: number) => {
    const result: Record<string, number> = {};
    const n = 1 + Math.floor(next() * max);
    for (let i = 0; i < n; i++) {
      const type = pick(next, types);
      result[type] = (result[type] ?? 0) + 1 + Math.floor(next() * 2);
    }
    return result;
  };

  // ~1100 decisions over 9 days, denser recently and during working hours. The API pages at 1000 rows, so the
  // 7-day view is complete but the 30-day view is not, and the UI has to say so.
  let t = now - 2 * 60_000;
  while (t > now - 9 * DAY) {
    const hour = new Date(t).getUTCHours();
    const busy = hour >= 7 && hour <= 18 ? 1 : 0.3;
    const recency = t > now - DAY ? 2.6 : 1;
    t -= (9 * 60_000 * (0.4 + next() * 1.2)) / (busy * recency);

    const route = weighted(
      next,
      routes.map((r) => [r, r.weight] as const),
    );
    const scenario = weighted(next, scenarios);
    const isPerson = next() < 0.22;
    const key = pick(next, callers);
    const requestId = `req_${uuid(next).replace(/-/g, '').slice(0, 20)}`;
    const policyVersion = t > now - 6 * DAY ? 3 : 2;

    const details: AuditDetails = { policy_version: policyVersion };
    let outcome: AuditEventRecord['outcome'] = 'allowed';
    let status = 200;
    let latency = Math.round(380 + next() ** 2 * 2600 + (route.provider === 'vllm' ? 240 : 0));

    switch (scenario) {
      case 'clean':
        details.request_findings = {};
        details.request_action = 'allow';
        details.request_reasons = [];
        details.response_findings = {};
        details.response_action = 'allow';
        details.response_reasons = [];
        break;
      case 'pii': {
        const f = findings(piiTypes, 3);
        details.request_findings = f;
        details.request_action = 'redact';
        details.request_reasons = Object.keys(f).map((k) => `PII pseudonymized: ${k}`);
        details.pseudonymized_values = Object.values(f).reduce((a, b) => a + b, 0);
        details.response_findings = {};
        details.response_action = 'allow';
        details.response_reasons = [];
        latency += 60;
        break;
      }
      case 'pii_response': {
        const f = findings(['EMAIL_ADDRESS', 'PHONE_NUMBER', 'PERSON'], 2);
        details.request_findings = {};
        details.request_action = 'allow';
        details.request_reasons = [];
        details.response_findings = f;
        details.response_action = 'redact';
        details.response_reasons = Object.keys(f).map((k) => `PII redacted: ${k}`);
        break;
      }
      case 'secret':
      case 'injection':
      case 'restricted': {
        const types =
          scenario === 'secret'
            ? secretTypes
            : scenario === 'injection'
              ? injectionTypes
              : restrictedTypes;
        const f = findings(types, 1);
        const verb =
          scenario === 'secret'
            ? 'secret detected'
            : scenario === 'injection'
              ? 'prompt injection detected'
              : 'restricted PII detected';
        details.request_findings = f;
        details.request_action = 'block';
        details.request_reasons = Object.keys(f).map((k) => `${verb}: ${k}`);
        outcome = 'blocked';
        status = 403;
        latency = Math.round(18 + next() * 70);
        securityEvent(t, 'policy.request_blocked', scenario === 'secret' ? 'high' : 'medium', {
          principal_type: isPerson ? 'user' : 'api_key',
          subject: isPerson ? pick(next, people) : key.id,
          source_ip: `10.20.${Math.floor(next() * 8)}.${10 + Math.floor(next() * 200)}`,
          request_id: requestId,
          details: {
            reasons: details.request_reasons,
            findings: f,
            model: route.model,
            policy_version: policyVersion,
          },
        });
        break;
      }
      case 'guardrail':
        details.error = 'guardrail_unavailable';
        details.guardrail = next() < 0.7 ? 'presidio' : 'opa';
        outcome = 'error';
        status = 503;
        latency = Math.round(5000 + next() * 120);
        securityEvent(t, 'guardrail.unavailable', 'critical', {
          request_id: requestId,
          details: { guardrail: details.guardrail, consequence: 'request refused (fail closed)' },
        });
        break;
      case 'provider_error':
        details.request_findings = {};
        details.request_action = 'allow';
        details.request_reasons = [];
        details.error = 'provider_error';
        details.provider_status = pick(next, [500, 502, 504]);
        outcome = 'error';
        status = 502;
        latency = Math.round(1200 + next() * 9000);
        break;
      case 'unknown_model':
        details.reasons = ['unknown model alias'];
        outcome = 'blocked';
        status = 404;
        latency = Math.round(4 + next() * 10);
        break;
    }

    auditEvents.push({
      id: uuid(next),
      occurred_at: iso(t),
      request_id: requestId,
      tenant_id: tenants[0].id,
      principal_type: isPerson ? 'user' : 'api_key',
      principal_subject: isPerson ? pick(next, people) : key.id,
      model: scenario === 'unknown_model' ? 'gpt-4o' : route.model,
      provider: scenario === 'unknown_model' ? null : route.provider,
      outcome,
      status_code: status,
      latency_ms: latency,
      policy_version: policyVersion,
      details,
    });
  }

  // --- control-plane security events -------------------------------------------------------------------------
  for (let i = 0; i < 46; i++) {
    const at = now - next() * 9 * DAY;
    const scheme = next() < 0.75 ? 'ApiKey' : 'Bearer';
    securityEvent(at, 'auth.failed', 'medium', {
      principal_type: scheme === 'ApiKey' ? 'api_key' : 'user',
      subject: scheme === 'ApiKey' ? `aeg_${Math.floor(next() * 36 ** 6).toString(36)}` : null,
      source_ip: `203.0.113.${Math.floor(next() * 250)}`,
      details: {
        scheme,
        reason: pick(next, [
          'unknown key',
          'revoked key',
          'expired key',
          'invalid token signature',
        ]),
        method: 'POST',
        path: '/v1/chat/completions',
      },
    });
  }
  for (let i = 0; i < 9; i++) {
    securityEvent(now - next() * 9 * DAY, 'authz.denied', 'medium', {
      principal_type: 'user',
      subject: 'carol@acme.example',
      source_ip: '10.20.4.17',
      details: {
        required_permissions: ['apikey:manage'],
        roles: ['aegis-auditor'],
        method: 'POST',
        path: '/v1/admin/api-keys',
      },
    });
  }
  for (const key of apiKeys) {
    securityEvent(new Date(key.created_at).getTime(), 'apikey.created', 'low', {
      principal_type: 'user',
      subject: 'alice@acme.example',
      details: {
        api_key_id: key.id,
        tenant: key.tenant,
        scopes: key.scopes,
        actor: 'user:alice@acme.example',
      },
    });
    if (key.revoked_at) {
      securityEvent(new Date(key.revoked_at).getTime(), 'apikey.revoked', 'low', {
        principal_type: 'user',
        subject: 'alice@acme.example',
        details: { api_key_id: key.id, actor: 'user:alice@acme.example' },
      });
    }
  }
  for (const p of policies) {
    securityEvent(new Date(p.info.created_at).getTime(), 'policy.version_created', 'low', {
      details: { version: p.info.version, sha256: p.info.sha256_hex, actor: p.info.created_by },
    });
    if (p.info.activated_at) {
      securityEvent(
        new Date(p.info.activated_at).getTime() + 60_000,
        'policy.version_activated',
        'medium',
        {
          details: {
            version: p.info.version,
            sha256: p.info.sha256_hex,
            actor: p.info.activated_by,
          },
        },
      );
    }
  }
  securityEvent(now - 2.3 * DAY, 'policy.drift_repaired', 'high', {
    details: { version: 3, opa_had_module: false },
  });
  securityEvent(now - 6.2 * DAY, 'policy.activation_rejected', 'medium', {
    details: {
      version: 3,
      error: 'rego_parse_error: unexpected } token',
      actor: 'user:alice@acme.example',
    },
  });
  securityEvent(now - 5 * DAY, 'license.installed', 'low', {
    details: {
      license_id: 'lic_7f3a',
      plan: 'professional',
      expires_at: iso(now + 40 * DAY),
      actor: 'user:alice@acme.example',
    },
  });

  auditEvents.sort((a, b) => b.occurred_at.localeCompare(a.occurred_at));
  securityEvents.sort((a, b) => b.occurred_at.localeCompare(a.occurred_at));

  return {
    me: {
      principal_type: 'user',
      subject: 'alice@acme.example',
      name: 'Alice Novak',
      tenant: 'dev',
      roles: ['aegis-admin'],
      permissions: [
        'chat:invoke',
        'audit:read',
        'policy:read',
        'policy:write',
        'policy:activate',
        'apikey:manage',
        'license:manage',
      ],
    },
    tenants,
    apiKeys,
    policies,
    auditEvents,
    securityEvents,
    health: {
      status: 'Degraded',
      durationMs: 41.7,
      checks: {
        opa: {
          status: 'Healthy',
          durationMs: 6.2,
          description: 'OPA answered; active policy version 3 loaded.',
          tags: ['guardrail'],
        },
        presidio: {
          status: 'Healthy',
          durationMs: 18.4,
          description: 'Presidio analyzer reachable.',
          tags: ['guardrail'],
        },
        ollama: {
          status: 'Healthy',
          durationMs: 11.9,
          description: '3 models available.',
          tags: ['provider'],
        },
        vllm: {
          status: 'Degraded',
          durationMs: 5003.1,
          description: 'Health probe timed out after 5 s.',
          tags: ['provider'],
        },
        license: {
          status: 'Healthy',
          durationMs: 0.4,
          description:
            'License valid until ' + new Date(now + 40 * DAY).toISOString().slice(0, 10) + '.',
          tags: ['license'],
        },
      },
    },
    license: {
      status: 'valid',
      deployment_id: uuid(next),
      license_id: uuid(next),
      customer: 'Acme Corporation',
      edition: 'professional',
      plan: 'professional',
      features: [
        'multiple_administrators',
        'team_management',
        'advanced_policies',
        'more_providers',
        'rbac',
        'policy_versioning',
      ],
      expires_at: iso(now + 40 * DAY),
      grace_until: iso(now + 47 * DAY),
      error: null,
    },
  };
}
