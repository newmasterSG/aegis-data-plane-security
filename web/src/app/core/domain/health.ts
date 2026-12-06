import { HealthReport, HealthStatusWire } from '../api/models';

/** Health as shown in the console (DESIGN.md badge set: Healthy / Degraded / Offline). */
export type HealthState = 'healthy' | 'degraded' | 'offline';

export type ComponentKind = 'guardrail' | 'provider' | 'license' | 'infrastructure';

export interface ComponentHealth {
  name: string;
  label: string;
  kind: ComponentKind;
  state: HealthState;
  description: string | null;
  durationMs: number;
}

export interface GatewayHealth {
  state: HealthState;
  components: ComponentHealth[];
  checkedAt: Date;
}

const LABELS: Record<string, string> = {
  opa: 'Policy engine (OPA)',
  presidio: 'PII detector (Presidio)',
  license: 'License',
  ollama: 'Ollama',
  vllm: 'vLLM',
  bedrock: 'Amazon Bedrock',
  openai: 'OpenAI',
};

export function toHealthState(status: HealthStatusWire): HealthState {
  switch (status) {
    case 'Healthy':
      return 'healthy';
    case 'Degraded':
      return 'degraded';
    default:
      return 'offline';
  }
}

function kindOf(tags: readonly string[]): ComponentKind {
  if (tags.includes('guardrail')) {
    return 'guardrail';
  }
  if (tags.includes('provider')) {
    return 'provider';
  }
  if (tags.includes('license')) {
    return 'license';
  }
  return 'infrastructure';
}

export function toGatewayHealth(report: HealthReport): GatewayHealth {
  return {
    state: toHealthState(report.status),
    checkedAt: new Date(),
    components: Object.entries(report.checks).map(([name, check]) => ({
      name,
      label: LABELS[name] ?? name,
      kind: kindOf(check.tags),
      state: toHealthState(check.status),
      description: check.description,
      durationMs: check.durationMs,
    })),
  };
}

/** What a failing component means for traffic: guardrails fail closed, so an outage blocks everything. */
export function consequenceOf(component: ComponentHealth): string | null {
  if (component.state === 'healthy') {
    return null;
  }
  switch (component.kind) {
    case 'guardrail':
      return 'Requests fail closed with 503 guardrail_unavailable until it recovers.';
    case 'provider':
      return 'Routes to this provider fail; other providers are unaffected.';
    case 'license':
      return 'Licensed features may fall back to Community. Security enforcement is unaffected.';
    default:
      return null;
  }
}

export const PROVIDER_LABELS = LABELS;
