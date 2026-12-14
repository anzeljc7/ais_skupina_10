import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../core/auth/auth.service';
import { DraftService } from '../core/draft.service';
import { ApplicationStore } from '../core/store/application.store';
import { ToastService } from '../core/ui/toast.service';
import { firstName } from '../core/application';

/** Return from Keycloak: completes the sign-in and, if the guest signed in to submit, submits the saved draft. */
@Component({
  selector: 'app-auth-callback',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `<div class="container narrow">
    @if (error()) {
      <div class="card empty">{{ error() }} <a routerLink="/">Nazaj na začetno stran</a></div>
    } @else {
      <div class="loading">Prijavljamo vas …</div>
    }
  </div>`,
})
export class AuthCallbackPage implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly draft = inject(DraftService);
  private readonly store = inject(ApplicationStore);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);
  protected readonly error = signal<string | null>(null);

  async ngOnInit(): Promise<void> {
    let state;
    try {
      state = await this.auth.completeSignIn();
    } catch {
      this.error.set('Prijava ni uspela ali je potekla.');
      return;
    }
    const welcome = `Dobrodošli, ${firstName(this.auth.user()?.name ?? '')}.`;
    if (!state.submitDraft) {
      this.toast.show('Prijava uspešna', welcome, undefined, 'check');
      await this.router.navigateByUrl(state.returnUrl || '/', { replaceUrl: true });
      return;
    }
    try {
      const application = await this.store.submit(await this.draft.toSubmission());
      this.draft.reset();
      this.toast.show('Vlogo smo prejeli', welcome, undefined, 'check');
      await this.router.navigate(['/vloga', application.id], { queryParams: { oddana: 1 }, replaceUrl: true });
    } catch {
      // the draft stays; the customer can submit again from the wizard (same Idempotency-Key)
      this.toast.show('Vloge nismo mogli oddati', 'Poskusite znova.', undefined, 'alert');
      await this.router.navigateByUrl('/nova', { replaceUrl: true });
    }
  }
}
