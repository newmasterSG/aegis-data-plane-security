import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { AegisApi } from '../../core/api/aegis-api';
import {
  CATEGORY_LABELS,
  EntityCategory,
  ORDINARY_PII_TYPES,
  PROMPT_INJECTION_TYPES,
  RESTRICTED_PII_TYPES,
  SECRET_TYPES,
  categoryOf,
  entityLabel,
} from '../../core/domain/entity-types';
import { analyzePolicy } from '../../core/domain/policy-analysis';
import { timeRange } from '../../core/domain/time-range';
import { ConnectionSettings } from '../../core/settings/connection-settings';
import { GatewayHealthStore } from '../../core/state/gateway-health.store';
import { TrafficStore } from '../../core/state/traffic.store';
import { Callout } from '../../shared/ui/callout';
import { Card } from '../../shared/ui/card';
import { formatInt } from '../../shared/ui/format';
import { PageHeader } from '../../shared/ui/page-header';
import { LoadingState } from '../../shared/ui/states';
import { StatusBadge, StatusKind } from '../../shared/ui/status-badge';

const WINDOW = timeRange('7d');

interface Handling {
  status: StatusKind;
  label: string;
}

interface EntityRow {
  type: string;
  label: string;
  category: EntityCategory;
  prompt: Handling;
  answer: Handling;
  detections: number;
}

const BLOCK: Handling = { status: 'blocked', label: 'Block' };

/** Data Protection: what Aegis detects, what it does with each entity type, and what it stores. */
@Component({
  selector: 'aeg-data-protection-page',
  imports: [PageHeader, Card, StatusBadge, Callout, RouterLink, LoadingState],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-page-header
      heading="Data Protection"
      description="Detectors that inspect every prompt and answer, and how each kind of sensitive data is handled."
    />

    <div class="flex flex-col gap-4">
      <aeg-callout tone="success" heading="Prompts and answers are never stored">
        The audit trail keeps entity types, counts, the policy decision and a SHA-256 fingerprint of
        the prompt. Pseudonym mappings live only for the duration of a request.
      </aeg-callout>

      <!-- Detectors -->
      <section aria-label="Detectors" class="grid grid-cols-1 gap-4 lg:grid-cols-3">
        <aeg-card
          heading="PII detection"
          description="Microsoft Presidio: NER, pattern and checksum recognizers"
        >
          <div class="flex items-center justify-between">
            <span class="text-secondary text-fg-muted">Status</span>
            @if (presidio(); as p) {
              <aeg-status-badge [status]="p.state" />
            } @else {
              <aeg-status-badge status="disabled" label="Not configured" />
            }
          </div>
          <p class="mt-3 text-meta text-fg-muted">
            If Presidio is unreachable, requests fail closed with 503 rather than skipping
            inspection.
          </p>
        </aeg-card>
        <aeg-card
          heading="Secret detection"
          description="In-process, prefix-anchored token patterns"
        >
          <div class="flex items-center justify-between">
            <span class="text-secondary text-fg-muted">Status</span>
            <aeg-status-badge status="enabled" label="Always on" />
          </div>
          <p class="mt-3 text-meta text-fg-muted">
            AWS, GitHub, OpenAI, Anthropic, Stripe, Slack, Google and Aegis keys, JWTs, private
            keys, password assignments and credentials in URIs.
          </p>
        </aeg-card>
        <aeg-card
          heading="Prompt injection"
          description="In-process heuristics mapped to OWASP LLM01"
        >
          <div class="flex items-center justify-between">
            <span class="text-secondary text-fg-muted">Status</span>
            <aeg-status-badge status="enabled" label="Always on" />
          </div>
          <p class="mt-3 text-meta text-fg-muted">
            Decodes obfuscation (homoglyphs, zero-width, leetspeak, base64, ROT13). Not covered:
            paraphrases, split payloads and adversarial suffixes.
          </p>
        </aeg-card>
      </section>

      <!-- Entity handling -->
      <aeg-card
        heading="Entity handling"
        [description]="
          'From the active policy' +
          (policyVersion() ? ' (version ' + policyVersion() + ')' : '') +
          '. Detections cover ' +
          window.caption.toLowerCase() +
          '.'
        "
        [flush]="true"
      >
        <a card-actions routerLink="/security/policies" class="aeg-link text-secondary"
          >View policy</a
        >
        @if (activePolicy.isLoading() && !activePolicy.hasValue()) {
          <aeg-loading-state [rows]="8" label="Loading entity handling" />
        } @else {
          <div class="overflow-x-auto">
            <table class="aeg-table">
              <caption class="sr-only">
                How each entity type is handled in prompts and answers
              </caption>
              <thead>
                <tr>
                  <th scope="col">Entity</th>
                  <th scope="col">Category</th>
                  <th scope="col">In prompts</th>
                  <th scope="col">In answers</th>
                  <th scope="col" class="text-right">Detections</th>
                </tr>
              </thead>
              <tbody>
                @for (row of rows(); track row.type) {
                  <tr>
                    <td>
                      <span class="text-fg">{{ row.label }}</span>
                      <span class="aeg-mono ml-2 text-fg-subtle">{{ row.type }}</span>
                    </td>
                    <td class="text-fg-muted">{{ categoryLabel(row.category) }}</td>
                    <td>
                      <aeg-status-badge [status]="row.prompt.status" [label]="row.prompt.label" />
                    </td>
                    <td>
                      <aeg-status-badge [status]="row.answer.status" [label]="row.answer.label" />
                    </td>
                    <td class="num text-right" [class.text-fg-subtle]="row.detections === 0">
                      {{ fmt(row.detections) }}
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <p class="border-t border-border px-4 py-2.5 text-meta text-fg-muted">
            Callers with the <span class="aeg-mono">pii:allow</span> permission send ordinary PII
            unmodified. Restricted PII is blocked for everyone.
          </p>
        }
      </aeg-card>
    </div>
  `,
})
export class DataProtectionPage {
  private readonly api = inject(AegisApi);
  private readonly settings = inject(ConnectionSettings);
  private readonly health = inject(GatewayHealthStore);
  private readonly traffic = inject(TrafficStore);

  protected readonly window = WINDOW;

  protected readonly activePolicy = rxResource({
    params: () => ({ revision: this.settings.revision() }),
    stream: () => this.api.activePolicy(),
  });
  protected readonly policyVersion = computed(() =>
    this.activePolicy.hasValue() ? this.activePolicy.value().info.version : null,
  );

  protected readonly presidio = computed(
    () => this.health.health()?.components.find((c) => c.name === 'presidio') ?? null,
  );

  private readonly detections = computed(() => {
    const from = this.traffic.now() - WINDOW.durationMs;
    const counts = new Map<string, number>();
    for (const e of this.traffic.events()) {
      if (e.occurredAt.getTime() < from) {
        continue;
      }
      for (const f of [...e.requestFindings, ...e.responseFindings]) {
        counts.set(f.type, (counts.get(f.type) ?? 0) + f.count);
      }
    }
    return counts;
  });

  protected readonly rows = computed<EntityRow[]>(() => {
    // The active policy decides which PII is restricted; fall back to the bundled list.
    const restricted = this.activePolicy.hasValue()
      ? new Set(analyzePolicy(this.activePolicy.value().rego).restrictedPii)
      : RESTRICTED_PII_TYPES;
    const detections = this.detections();

    const piiTypes = [...new Set([...ORDINARY_PII_TYPES, ...RESTRICTED_PII_TYPES, ...restricted])];
    const encoded = [...detections.keys()].filter((t) => t.startsWith('ENCODED_'));
    const types = [...SECRET_TYPES, ...PROMPT_INJECTION_TYPES, ...encoded, ...piiTypes];

    const handling = (type: string): [Handling, Handling, EntityCategory] => {
      const base = categoryOf(type);
      if (base === 'secret') {
        return [BLOCK, BLOCK, base];
      }
      if (base === 'prompt_injection') {
        return [BLOCK, { status: 'allowed', label: 'Allow' }, base];
      }
      if (restricted.has(type)) {
        return [BLOCK, BLOCK, 'restricted_pii'];
      }
      return [
        { status: 'redacted', label: 'Pseudonymize' },
        { status: 'redacted', label: 'Redact' },
        'pii',
      ];
    };

    return types.map((type) => {
      const [prompt, answer, category] = handling(type);
      return {
        type,
        label: entityLabel(type),
        category,
        prompt,
        answer,
        detections: detections.get(type) ?? 0,
      };
    });
  });

  protected fmt = formatInt;

  protected categoryLabel(category: EntityCategory): string {
    return CATEGORY_LABELS[category];
  }
}
