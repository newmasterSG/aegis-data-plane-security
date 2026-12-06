import { entityLabel } from './entity-types';

/**
 * A readable summary of an Aegis gateway policy (policies/aegis/gateway.rego), derived from its Rego source.
 * Heuristic and display-only: OPA compiles and evaluates the real policy. The UI says so wherever it shows this.
 */
export interface PolicyRule {
  id: string;
  name: string;
  condition: string;
  action: 'block' | 'pseudonymize / redact' | 'allow';
  /** Request = prompt, response = answer. */
  appliesTo: 'Prompt' | 'Answer' | 'Prompt and answer';
  /** Evaluation order: block rules win over redaction, which wins over the default allow. */
  priority: number;
  enabled: boolean;
}

export interface PolicySummary {
  packageName: string | null;
  hasDecision: boolean;
  restrictedPii: string[];
  rules: PolicyRule[];
}

export interface ValidationIssue {
  severity: 'error' | 'warning';
  message: string;
}

export function analyzePolicy(rego: string): PolicySummary {
  const packageName = /^\s*package\s+([\w.]+)/m.exec(rego)?.[1] ?? null;
  const hasDecision = /^\s*(default\s+)?decision\s*:?=/m.test(rego);
  const restrictedBlock = /restricted_pii\s*:=\s*\{([\s\S]*?)\}/.exec(rego)?.[1] ?? '';
  const restrictedPii = [...restrictedBlock.matchAll(/"([A-Z0-9_]+)"/g)].map((m) => m[1]);
  const passthrough = /pii_passthrough_permission\s*:=\s*"([^"]+)"/.exec(rego)?.[1] ?? null;

  const has = (pattern: RegExp) => pattern.test(rego);
  const injectionRequestOnly =
    /prompt_injection[\s\S]{0,200}?input\.direction\s*==\s*"request"|input\.direction\s*==\s*"request"[\s\S]{0,200}?prompt_injection/.test(
      rego,
    );

  const rules: PolicyRule[] = [
    {
      id: 'permission',
      name: 'Gateway permission',
      condition: 'Caller lacks chat:invoke',
      action: 'block',
      appliesTo: 'Prompt and answer',
      priority: 1,
      enabled: has(/not\s+"chat:invoke"\s+in\s+input\.caller\.permissions/),
    },
    {
      id: 'secrets',
      name: 'Secrets',
      condition: 'API keys, tokens, private keys, passwords or credentials in URIs',
      action: 'block',
      appliesTo: 'Prompt and answer',
      priority: 1,
      enabled: has(/f\.category\s*==\s*"secret"/),
    },
    {
      id: 'injection',
      name: 'Prompt injection',
      condition:
        'Instruction overrides, prompt extraction, jailbreak personas, forged role headers',
      action: 'block',
      appliesTo: injectionRequestOnly ? 'Prompt' : 'Prompt and answer',
      priority: 1,
      enabled: has(/f\.category\s*==\s*"prompt_injection"/),
    },
    {
      id: 'restricted',
      name: 'Restricted PII',
      condition: restrictedPii.length
        ? restrictedPii.map(entityLabel).join(', ')
        : 'No restricted types defined',
      action: 'block',
      appliesTo: 'Prompt and answer',
      priority: 1,
      enabled: restrictedPii.length > 0 && has(/f\.type\s+in\s+restricted_pii/),
    },
    {
      id: 'pii',
      name: 'Other PII',
      condition: 'Names, emails, phone numbers, IBAN, IP addresses, …',
      action: 'pseudonymize / redact',
      appliesTo: 'Prompt and answer',
      priority: 2,
      enabled: has(/redact_types\s+contains/),
    },
    {
      id: 'passthrough',
      name: 'PII passthrough',
      condition: passthrough
        ? `Caller has ${passthrough} (restricted PII is still blocked)`
        : 'Not defined',
      action: 'allow',
      appliesTo: 'Prompt and answer',
      priority: 2,
      enabled: !!passthrough && has(/not\s+pii_passthrough/),
    },
  ];

  return { packageName, hasDecision, restrictedPii, rules };
}

/** Client-side checks before a draft is sent. The API (and OPA, on activation) remain the authority. */
export function validatePolicy(rego: string): ValidationIssue[] {
  const issues: ValidationIssue[] = [];
  const summary = analyzePolicy(rego);
  if (!rego.trim()) {
    return [{ severity: 'error', message: 'The policy is empty.' }];
  }
  if (summary.packageName !== 'aegis.gateway') {
    issues.push({ severity: 'error', message: "The module must declare 'package aegis.gateway'." });
  }
  if (!summary.hasDecision) {
    issues.push({
      severity: 'error',
      message: "No 'decision' rule found. OPA would reject this version on activation.",
    });
  }
  if (/^\s*policy_version\s*:?=/m.test(rego)) {
    issues.push({
      severity: 'error',
      message: "Do not define 'policy_version'; Aegis appends it to every version.",
    });
  }
  for (const rule of summary.rules) {
    if (!rule.enabled && rule.action === 'block') {
      issues.push({ severity: 'warning', message: `${rule.name} would no longer be blocked.` });
    }
  }
  return issues;
}

/** Human-readable differences between the active policy and a candidate, for the activation dialog. */
export function diffPolicies(active: PolicySummary | null, candidate: PolicySummary): string[] {
  if (!active) {
    return ['This becomes the first active policy.'];
  }
  const changes: string[] = [];
  const before = new Set(active.restrictedPii);
  const after = new Set(candidate.restrictedPii);
  const added = [...after].filter((t) => !before.has(t));
  const removed = [...before].filter((t) => !after.has(t));
  if (added.length) {
    changes.push(`Starts blocking: ${added.map(entityLabel).join(', ')}.`);
  }
  if (removed.length) {
    changes.push(
      `Stops blocking (they will be pseudonymized instead): ${removed.map(entityLabel).join(', ')}.`,
    );
  }
  for (const rule of candidate.rules) {
    const previous = active.rules.find((r) => r.id === rule.id);
    if (previous && previous.enabled !== rule.enabled) {
      changes.push(`${rule.name}: ${rule.enabled ? 'enabled' : 'disabled'}.`);
    }
    if (previous && previous.enabled && rule.enabled && previous.appliesTo !== rule.appliesTo) {
      changes.push(`${rule.name}: now applies to ${rule.appliesTo.toLowerCase()}.`);
    }
  }
  return changes.length
    ? changes
    : ['No change to the rules this summary can detect. Review the Rego source.'];
}
