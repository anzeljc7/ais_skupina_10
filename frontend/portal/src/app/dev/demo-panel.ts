// Demo tools of the simulator (button "Demo", bottom right): raise the events the backend will push over
// SignalR, drop the connection, reset the data. Shown only while environment.simulator is on; it goes away
// together with the simulator.
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { progressOrder, vehicleName } from '../core/application';
import { FINAL, STATUS } from '../core/labels';
import { Application } from '../core/models';
import { SimBackend } from '../core/sim/sim-backend';
import { ApplicationStore } from '../core/store/application.store';
import { ToastService } from '../core/ui/toast.service';

@Component({
  selector: 'app-demo-panel',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<button type="button" class="dev-toggle" data-action="toggle-simulator" title="Demo orodja (simulator)"
      (click)="open.set(!open())"><i [class.on]="state() === 'Connected'" [class.re]="state() === 'Reconnecting'"></i>Demo</button>
    @if (open()) {
      <aside class="dev" aria-label="Demo orodja">
        <p><b style="color:#fff">Demo orodja (simulator)</b><br />Gumbi sprožijo dogodke, ki jih bo strežnik pošiljal prek
          SignalR (<code>/hubs/customer</code>). Povezava: <code>{{ state() }}</code></p>
        @for (a of openApplications(); track a.id) {
          <h4>{{ name(a) }} · {{ label(a) }}</h4>
          <div class="row2">
            @if ((a.status === 'ODDANA' || a.status === 'V_OBRAVNAVI') && a.progress !== 'pregled') {
              <button type="button" data-action="sim" (click)="progress(a)">ApplicationUpdated (naslednji korak)</button>
              <button type="button" data-action="sim" (click)="sim.progress(a.id, 'pregled')">→ pregled pri tehniku</button>
            }
            @if (a.status === 'ODDANA' || a.status === 'V_OBRAVNAVI' || a.status === 'CAKA_DOPOLNITEV') {
              <button type="button" data-action="sim" (click)="sim.requestSupplement(a.id)">SupplementRequested</button>
              <button type="button" data-action="sim" (click)="sim.offer(a.id)">OfferReady</button>
              <button type="button" data-action="sim" (click)="sim.reject(a.id)">ApplicationRejected</button>
            }
            @if (a.status === 'CAKA_DOPOLNITEV') {
              <button type="button" data-action="sim" (click)="sim.close(a.id)">ApplicationClosed (7 dni)</button>
            }
            @if (a.status === 'PONUDBA') {
              <button type="button" data-action="sim" (click)="sim.expire(a.id)">OfferExpired (30 dni)</button>
            }
            @if (a.status === 'SPREJETA') {
              <button type="button" data-action="sim" (click)="sim.policy(a.id)">PolicyIssued</button>
            }
          </div>
        } @empty {
          <p>Ni odprtih vlog.</p>
        }
        <h4>Povezava in podatki</h4>
        <div class="row2">
          <button type="button" data-action="sim-drop" (click)="drop()">Prekini povezavo za 3 s</button>
          <button type="button" data-action="sim-reset" (click)="reset()">Ponastavi demo</button>
        </div>
      </aside>
    }`,
})
export class DemoPanel {
  protected readonly sim = inject(SimBackend);
  private readonly store = inject(ApplicationStore);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);

  protected readonly open = signal(false);
  protected readonly state = this.sim.hub.state;
  protected readonly openApplications = computed(() =>
    this.store.applications().filter((a) => !FINAL.includes(a.status)),
  );
  protected readonly name = vehicleName;
  protected label(a: Application): string {
    return STATUS[a.status].label;
  }

  protected progress(a: Application): void {
    const order = progressOrder(a);
    const next = !a.progress || a.status === 'ODDANA' ? 'spis' : order[Math.min(order.indexOf(a.progress) + 1, order.length - 1)];
    this.sim.progress(a.id, next);
    this.warnIfOffline();
  }

  protected drop(): void {
    void this.sim.hub.simulateDrop(3000);
  }

  protected async reset(): Promise<void> {
    this.sim.reset();
    await this.store.reload();
    void this.router.navigateByUrl('/');
  }

  private warnIfOffline(): void {
    if (this.state() !== 'Connected') this.toast.show('Simulacija', 'Povezava je prekinjena, dogodek se ni prenesel.');
  }
}
