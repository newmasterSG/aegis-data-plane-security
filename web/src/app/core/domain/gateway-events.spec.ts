import { AuditEventRecord } from '../api/models';
import { categoryOf, entityLabel } from './entity-types';
import { decisionOf, keyNameIndex, toGatewayEvent } from './gateway-events';

function record(overrides: Partial<AuditEventRecord> = {}): AuditEventRecord {
  return {
    id: 'e1',
    occurred_at: '2026-12-06T10:00:00Z',
    request_id: 'req_1',
    tenant_id: null,
    principal_type: 'api_key',
    principal_subject: 'key-1',
    model: 'chat-default',
    provider: 'ollama',
    outcome: 'allowed',
    status_code: 200,
    latency_ms: 420,
    policy_version: 3,
    details: {
      request_action: 'allow',
      response_action: 'allow',
      request_findings: {},
      response_findings: {},
    },
    ...overrides,
  };
}

describe('decisionOf', () => {
  it('maps outcomes and redaction to the operator-facing decision', () => {
    expect(decisionOf(record())).toBe('allowed');
    expect(decisionOf(record({ outcome: 'blocked' }))).toBe('blocked');
    expect(decisionOf(record({ outcome: 'error' }))).toBe('failed');
    expect(decisionOf(record({ details: { request_action: 'redact' } }))).toBe('redacted');
    expect(decisionOf(record({ details: { response_action: 'redact' } }))).toBe('redacted');
  });
});

describe('toGatewayEvent', () => {
  const names = keyNameIndex([
    {
      id: 'key-1',
      tenant: 'dev',
      name: 'support-copilot',
      key_prefix: 'aeg_x',
      scopes: [],
      created_at: '',
      expires_at: null,
      revoked_at: null,
    },
  ]);

  it('resolves the application from the API key and leaves user empty for services', () => {
    const event = toGatewayEvent(record(), names);
    expect(event.application).toBe('support-copilot');
    expect(event.user).toBeNull();
    expect(event.eventType).toBe('Clean request');
  });

  it('shows people as users, not applications', () => {
    const event = toGatewayEvent(
      record({ principal_type: 'user', principal_subject: 'bob@acme.example' }),
      names,
    );
    expect(event.application).toBeNull();
    expect(event.user).toBe('bob@acme.example');
  });

  it('classifies by the most severe finding: secrets before PII', () => {
    const event = toGatewayEvent(
      record({
        outcome: 'blocked',
        details: {
          request_action: 'block',
          request_findings: { EMAIL_ADDRESS: 1, GITHUB_TOKEN: 1 },
          request_reasons: ['secret detected: GITHUB_TOKEN'],
        },
      }),
      names,
    );
    expect(event.eventType).toBe('Secret detected');
    expect(event.decision).toBe('blocked');
    expect(event.reasons).toEqual(['secret detected: GITHUB_TOKEN']);
  });

  it('describes pseudonymization as a transformation', () => {
    const event = toGatewayEvent(
      record({
        details: {
          request_action: 'redact',
          request_findings: { PERSON: 2 },
          pseudonymized_values: 2,
        },
      }),
      names,
    );
    expect(event.decision).toBe('redacted');
    expect(event.transformations[0]).toContain('pseudonymized 2 values (Person)');
  });

  it('labels guardrail outages as errors', () => {
    const event = toGatewayEvent(
      record({ outcome: 'error', details: { error: 'guardrail_unavailable', guardrail: 'opa' } }),
      names,
    );
    expect(event.eventType).toBe('Guardrail unavailable');
    expect(event.decision).toBe('failed');
  });
});

describe('entity types', () => {
  it('categorizes like gateway.rego', () => {
    expect(categoryOf('AWS_ACCESS_KEY_ID')).toBe('secret');
    expect(categoryOf('ENCODED_INSTRUCTION_OVERRIDE')).toBe('prompt_injection');
    expect(categoryOf('CREDIT_CARD')).toBe('restricted_pii');
    expect(categoryOf('EMAIL_ADDRESS')).toBe('pii');
  });

  it('produces readable labels', () => {
    expect(entityLabel('EMAIL_ADDRESS')).toBe('Email address');
    expect(entityLabel('US_PASSPORT')).toBe('US passport');
    expect(entityLabel('ENCODED_JAILBREAK_PERSONA')).toBe('Jailbreak persona (encoded)');
  });
});
