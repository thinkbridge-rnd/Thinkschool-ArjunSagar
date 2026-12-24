import {
  ChangeDetectionStrategy,
  Component,
  afterNextRender,
  effect,
  inject,
  untracked,
  viewChild,
} from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AuthService } from './auth.service';
import { resolveReturnUrl } from './return-url';
import { SignInForm } from './sign-in-form';

/** /sign-in: where authGuard sends signed-out visitors. Lazy-loaded. */
@Component({
  selector: 'app-sign-in-page',
  imports: [RouterLink, SignInForm],
  templateUrl: './sign-in-page.html',
  styleUrl: './sign-in-page.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SignInPage {
  private readonly form = viewChild.required(SignInForm);

  constructor() {
    const auth = inject(AuthService);
    const router = inject(Router);
    const route = inject(ActivatedRoute);

    // Reacts to the session rather than to this page's form, so signing in through the header's dialog continues too.
    // replaceUrl: Back from the quote goes to the list, not to a sign-in page that is no longer needed.
    effect(() => {
      if (!auth.isSignedIn()) return;
      untracked(() => {
        const destination = resolveReturnUrl(router, route.snapshot.queryParamMap.get('returnUrl'));
        void router.navigateByUrl(destination, { replaceUrl: true });
      });
    });

    afterNextRender(() => this.form().focusEmail());
  }
}
