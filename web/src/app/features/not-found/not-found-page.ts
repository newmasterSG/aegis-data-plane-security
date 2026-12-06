import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Button } from '../../shared/ui/button';
import { Card } from '../../shared/ui/card';
import { Icons } from '../../shared/ui/icons';
import { EmptyState } from '../../shared/ui/states';

@Component({
  selector: 'aeg-not-found-page',
  imports: [Card, EmptyState, Button, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <aeg-card>
      <aeg-empty-state
        heading="Page not found"
        description="This address does not match any screen in the console."
        [icon]="icons.alert"
      >
        <a aegButton variant="primary" size="sm" routerLink="/overview">Go to Overview</a>
      </aeg-empty-state>
    </aeg-card>
  `,
})
export class NotFoundPage {
  protected readonly icons = Icons;
}
