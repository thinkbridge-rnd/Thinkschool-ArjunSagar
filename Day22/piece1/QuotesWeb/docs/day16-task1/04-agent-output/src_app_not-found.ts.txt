import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';

/** Any URL that is not a route of this app. */
@Component({
  selector: 'app-not-found',
  imports: [RouterLink],
  template: `
    <div class="message">
      <h2>Page not found</h2>
      <p>There is nothing at this address.</p>
      <a class="button" routerLink="/quotes">Back to quotes</a>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NotFound {}
