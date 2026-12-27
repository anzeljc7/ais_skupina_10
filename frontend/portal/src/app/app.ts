import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { environment } from '../environments/environment';
import { AuthService } from './core/auth/auth.service';
import { SessionService } from './core/session.service';
import { ApplicationStore } from './core/store/application.store';
import { DemoPanel } from './dev/demo-panel';
import { Header } from './layout/header';
import { Toasts } from './layout/toasts';

/** App shell: header, reconnect banner, page, footer, toasts and (with the simulator) the demo panel. */
@Component({
  selector: 'app-root',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterOutlet, Header, Toasts, DemoPanel],
  template: `<app-header />
    @if (reconnecting()) {
      <div class="banner" role="status">Povezava je bila prekinjena. Ponovno se povezujemo, podatki se bodo osvežili sami.</div>
    }
    @if (store.failed()) {
      <div class="banner" role="alert">Podatkov trenutno ne moremo osvežiti.
        <button type="button" class="btn link" data-action="retry-load" (click)="store.reload()">Poskusi znova</button></div>
    }
    <main><router-outlet /></main>
    <footer class="footer">Zavarovalnica AIS je izmišljena. Študijski prototip AIS, skupina 10; vsi podatki so izmišljeni.</footer>
    <app-toasts />
    @if (demo()) {<app-demo-panel />}`,
})
export class App {
  private readonly auth = inject(AuthService);
  private readonly session = inject(SessionService);
  protected readonly store = inject(ApplicationStore);

  protected readonly reconnecting = computed(() => this.session.connection() === 'Reconnecting');
  protected readonly demo = computed(() => environment.simulator && this.auth.signedIn());
}
