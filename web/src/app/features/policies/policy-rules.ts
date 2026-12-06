import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { PolicySummary } from '../../core/domain/policy-analysis';
import { StatusBadge, StatusKind } from '../../shared/ui/status-badge';

const ACTION_STATUS: Record<string, StatusKind> = {
  block: 'blocked',
  'pseudonymize / redact': 'redacted',
  allow: 'allowed',
};

const ACTION_LABEL: Record<string, string> = {
  block: 'Block',
  'pseudonymize / redact': 'Pseudonymize / redact',
  allow: 'Allow',
};

/** Rules of a policy as a table: priority, condition, action, scope, state. */
@Component({
  selector: 'aeg-policy-rules',
  imports: [StatusBadge],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="overflow-x-auto">
      <table class="aeg-table">
        <caption class="sr-only">
          Policy rules in evaluation order
        </caption>
        <thead>
          <tr>
            <th scope="col" class="w-20">Priority</th>
            <th scope="col">Rule</th>
            <th scope="col">Condition</th>
            <th scope="col">Action</th>
            <th scope="col">Applies to</th>
            <th scope="col">State</th>
          </tr>
        </thead>
        <tbody>
          @for (rule of summary().rules; track rule.id) {
            <tr [class.opacity-60]="!rule.enabled">
              <td class="num text-fg-muted">{{ rule.priority }}</td>
              <td class="font-medium text-fg">{{ rule.name }}</td>
              <td class="max-w-md truncate text-fg-muted" [title]="rule.condition">
                {{ rule.condition }}
              </td>
              <td>
                <aeg-status-badge
                  [status]="actionStatus[rule.action]"
                  [label]="actionLabel[rule.action]"
                />
              </td>
              <td class="text-fg-muted">{{ rule.appliesTo }}</td>
              <td><aeg-status-badge [status]="rule.enabled ? 'enabled' : 'disabled'" /></td>
            </tr>
          }
          <tr>
            <td class="num text-fg-muted">3</td>
            <td class="font-medium text-fg">Default</td>
            <td class="text-fg-muted">Nothing above matched</td>
            <td><aeg-status-badge status="allowed" label="Allow" /></td>
            <td class="text-fg-muted">Prompt and answer</td>
            <td><aeg-status-badge status="enabled" /></td>
          </tr>
        </tbody>
      </table>
    </div>
  `,
})
export class PolicyRules {
  readonly summary = input.required<PolicySummary>();
  protected readonly actionStatus = ACTION_STATUS;
  protected readonly actionLabel = ACTION_LABEL;
}
