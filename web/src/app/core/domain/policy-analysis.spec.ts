import { BUNDLED_POLICY_REGO } from '../mock/bundled-policy';
import { analyzePolicy, diffPolicies, validatePolicy } from './policy-analysis';

describe('analyzePolicy (bundled gateway.rego)', () => {
  const summary = analyzePolicy(BUNDLED_POLICY_REGO);

  it('reads package, decision rule and restricted PII', () => {
    expect(summary.packageName).toBe('aegis.gateway');
    expect(summary.hasDecision).toBe(true);
    expect(summary.restrictedPii).toContain('CREDIT_CARD');
    expect(summary.restrictedPii).toContain('US_SSN');
  });

  it('finds every rule enabled, with prompt injection on prompts only', () => {
    expect(summary.rules.every((r) => r.enabled)).toBe(true);
    expect(summary.rules.find((r) => r.id === 'injection')?.appliesTo).toBe('Prompt');
  });

  it('accepts the bundled policy', () => {
    expect(validatePolicy(BUNDLED_POLICY_REGO).filter((i) => i.severity === 'error')).toEqual([]);
  });
});

describe('validatePolicy', () => {
  it('rejects a wrong package and a missing decision', () => {
    const messages = validatePolicy('package other\n').map((i) => i.message);
    expect(messages.some((m) => m.includes('package aegis.gateway'))).toBe(true);
    expect(messages.some((m) => m.includes("'decision'"))).toBe(true);
  });

  it('warns when a block rule disappears', () => {
    const withoutSecrets = BUNDLED_POLICY_REGO.replace('f.category == "secret"', 'false');
    expect(
      validatePolicy(withoutSecrets).some(
        (i) => i.severity === 'warning' && i.message.startsWith('Secrets'),
      ),
    ).toBe(true);
  });
});

describe('diffPolicies', () => {
  it('explains restricted PII changes before activation', () => {
    const active = analyzePolicy(BUNDLED_POLICY_REGO);
    const candidate = analyzePolicy(
      BUNDLED_POLICY_REGO.replace('\t"CRYPTO",\n', '\t"CRYPTO",\n\t"MEDICAL_LICENSE",\n'),
    );
    expect(diffPolicies(active, candidate)).toEqual(['Starts blocking: Medical license.']);
  });

  it('says when nothing detectable changed', () => {
    const s = analyzePolicy(BUNDLED_POLICY_REGO);
    expect(diffPolicies(s, s)[0]).toContain('No change');
  });
});
