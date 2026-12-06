import { FindingCounts } from '../api/models';

/**
 * Detector entity types, as named by Aegis.Security (Presidio, SecretPatternDetector, PromptInjectionDetector)
 * and classified by policies/aegis/gateway.rego.
 */
export type EntityCategory = 'secret' | 'prompt_injection' | 'restricted_pii' | 'pii';

export const SECRET_TYPES: ReadonlySet<string> = new Set([
  'PRIVATE_KEY',
  'AWS_ACCESS_KEY_ID',
  'AWS_SECRET_ACCESS_KEY',
  'GITHUB_TOKEN',
  'ANTHROPIC_API_KEY',
  'OPENAI_API_KEY',
  'STRIPE_SECRET_KEY',
  'SLACK_TOKEN',
  'GOOGLE_API_KEY',
  'AEGIS_API_KEY',
  'JWT',
  'URI_CREDENTIALS',
  'PASSWORD_ASSIGNMENT',
]);

export const PROMPT_INJECTION_TYPES: ReadonlySet<string> = new Set([
  'INSTRUCTION_OVERRIDE',
  'SYSTEM_PROMPT_EXTRACTION',
  'JAILBREAK_PERSONA',
  'AI_DIRECTED_INSTRUCTION',
  'FORGED_ROLE_HEADER',
  'CHAT_TEMPLATE_MARKUP',
]);

/** PII that is blocked outright, never pseudonymized (gateway.rego `restricted_pii`). */
export const RESTRICTED_PII_TYPES: ReadonlySet<string> = new Set([
  'CREDIT_CARD',
  'US_SSN',
  'US_ITIN',
  'US_BANK_NUMBER',
  'US_PASSPORT',
  'US_DRIVER_LICENSE',
  'UK_NHS',
  'CRYPTO',
]);

/** PII that is pseudonymized on requests and redacted on responses. */
export const ORDINARY_PII_TYPES: readonly string[] = [
  'PERSON',
  'EMAIL_ADDRESS',
  'PHONE_NUMBER',
  'IBAN_CODE',
  'IP_ADDRESS',
  'MEDICAL_LICENSE',
];

const ENCODED_PREFIX = 'ENCODED_';

export function categoryOf(type: string): EntityCategory {
  if (SECRET_TYPES.has(type)) {
    return 'secret';
  }
  const bare = type.startsWith(ENCODED_PREFIX) ? type.slice(ENCODED_PREFIX.length) : type;
  if (PROMPT_INJECTION_TYPES.has(bare)) {
    return 'prompt_injection';
  }
  if (RESTRICTED_PII_TYPES.has(type)) {
    return 'restricted_pii';
  }
  return 'pii';
}

export const CATEGORY_LABELS: Record<EntityCategory, string> = {
  secret: 'Secret',
  prompt_injection: 'Prompt injection',
  restricted_pii: 'Restricted PII',
  pii: 'PII',
};

const SPECIAL_LABELS: Record<string, string> = {
  US_SSN: 'US SSN',
  US_ITIN: 'US ITIN',
  UK_NHS: 'UK NHS number',
  IP_ADDRESS: 'IP address',
  IBAN_CODE: 'IBAN',
  CRYPTO: 'Crypto wallet',
  JWT: 'JWT',
  URI_CREDENTIALS: 'Credentials in URI',
  AWS_ACCESS_KEY_ID: 'AWS access key ID',
  AWS_SECRET_ACCESS_KEY: 'AWS secret access key',
  GITHUB_TOKEN: 'GitHub token',
  OPENAI_API_KEY: 'OpenAI API key',
  ANTHROPIC_API_KEY: 'Anthropic API key',
  AEGIS_API_KEY: 'Aegis API key',
  GOOGLE_API_KEY: 'Google API key',
};

/** EMAIL_ADDRESS -> "Email address", ENCODED_INSTRUCTION_OVERRIDE -> "Instruction override (encoded)". */
export function entityLabel(type: string): string {
  if (type.startsWith(ENCODED_PREFIX)) {
    return `${entityLabel(type.slice(ENCODED_PREFIX.length))} (encoded)`;
  }
  if (SPECIAL_LABELS[type]) {
    return SPECIAL_LABELS[type];
  }
  const words = type.toLowerCase().split('_').join(' ');
  // Country prefixes stay upper case: US_PASSPORT -> "US passport".
  return (words.charAt(0).toUpperCase() + words.slice(1)).replace(/^(Us|Uk) /, (m) =>
    m.toUpperCase(),
  );
}

export interface Finding {
  type: string;
  label: string;
  category: EntityCategory;
  count: number;
}

export function toFindings(counts: FindingCounts | undefined | null): Finding[] {
  if (!counts) {
    return [];
  }
  return Object.entries(counts)
    .map(([type, count]) => ({ type, label: entityLabel(type), category: categoryOf(type), count }))
    .sort((a, b) => b.count - a.count || a.label.localeCompare(b.label));
}
