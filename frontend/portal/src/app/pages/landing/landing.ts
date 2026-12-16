import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { Icon } from '../../shared/icons';

@Component({
  selector: 'app-landing',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon],
  template: `<div class="container"><section class="login">
    <div>
      <h1>Zavarujte avto, ne da bi kaj prepisovali</h1>
      <p class="lead">Oddajte vlogo z dokumenti in fotografijami. Ponudbo in polico dobite tukaj, brez obiska poslovalnice.</p>
      <div class="actions" style="margin-bottom:32px">
        <a class="btn primary big" routerLink="/nova" data-action="nav-new-application"><app-icon name="plus" />Zavaruj vozilo</a>
        <span class="muted small">Brez prijave; račun ustvarite ob oddaji.</span>
      </div>
      <ul class="benefits">
        <li><span class="ic-wrap"><app-icon name="file" /></span><div><b>Podatke preberemo sami</b><span class="muted">Iz prometnega dovoljenja in potrdila o škodnem dogajanju.</span></div></li>
        <li><span class="ic-wrap"><app-icon name="bolt" /></span><div><b>Hitro do ponudbe</b><span class="muted">Večino vlog obdelamo samodejno, zahtevnejše pregleda naš strokovnjak.</span></div></li>
        <li><span class="ic-wrap"><app-icon name="shield" /></span><div><b>Vse na enem mestu</b><span class="muted">Ponudbe, police in sporočila zavarovalnice.</span></div></li>
      </ul>
    </div>
    <div class="card">
      <h2>Že imate račun?</h2>
      <p class="muted">Prijavite se v Moj AIS za pregled vlog, ponudb in polic.</p>
      <button type="button" class="btn big" style="width:100%" data-action="login" (click)="login()">Prijava</button>
      <p class="small muted" style="margin:14px 0 0;text-align:center">Nimate računa?
        <button type="button" class="btn link" data-action="register" (click)="register()">Ustvarite ga</button></p>
      @if (error()) {<p class="error-note" role="alert">{{ error() }}</p>}
      <div class="secure"><app-icon name="lock" />Varna prijava. Podatki se prenašajo šifrirano.</div>
    </div>
  </section></div>`,
})
export class LandingPage {
  private readonly auth = inject(AuthService);
  protected readonly error = this.auth.error;

  protected login(): void {
    void this.auth.login({ returnUrl: '/' });
  }

  protected register(): void {
    void this.auth.register({ returnUrl: '/' });
  }
}
