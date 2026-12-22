import { Injectable, computed, effect, inject, untracked } from '@angular/core';
import { CustomerHub } from './api/apis';
import { vehicleName } from './application';
import { AuthService } from './auth/auth.service';
import { money } from './format';
import { ApplicationStore } from './store/application.store';
import { APP_EVENTS } from './store/events';
import { ToastService } from './ui/toast.service';

/**
 * Ties the signed-in session together: after sign-in it loads the customer's data and opens the live
 * connection (/hubs/customer); on sign-out it closes it. Live events go to the store and, where the customer
 * should notice, to a toast. After a reconnect the data is read again, because SignalR does not replay events.
 */
@Injectable({ providedIn: 'root' })
export class SessionService {
  private readonly auth = inject(AuthService);
  private readonly hub = inject(CustomerHub);
  private readonly store = inject(ApplicationStore);
  private readonly toast = inject(ToastService);

  readonly connection = this.hub.state;

  constructor() {
    for (const name of APP_EVENTS) this.hub.on(name, (e) => this.store.apply(name, e));
    this.hub.on('MessageReceived', (m) => this.store.apply('MessageReceived', m));

    this.hub.on('SupplementRequested', (e) =>
      this.notify(e.applicationId, 'Potrebujemo dopolnitev', (name) =>
        `${name}: ${e.request.missing.map((m) => m.label.toLowerCase()).join(', ')}.`, 'file'),
    );
    this.hub.on('OfferReady', (e) =>
      this.notify(e.applicationId, 'Ponudba je pripravljena', (name) => `${name}: ${money(e.offer.total)} na leto.`, 'shield'),
    );
    this.hub.on('PolicyIssued', (e) =>
      this.notify(e.applicationId, 'Vozilo je zavarovano', () => `Polica ${e.policy.number} je pripravljena.`, 'check'),
    );
    this.hub.on('ApplicationRejected', (e) =>
      this.notify(e.applicationId, 'Vloge ne moremo obravnavati', (name) => name, 'alert'),
    );
    this.hub.onReconnected(() => {
      void this.store.reload();
      this.toast.show('Povezava vzpostavljena', 'Podatki so osveženi.');
    });

    // by customer, not by token: a renewed token must not load everything again
    const customer = computed(() => this.auth.user()?.sub);
    effect(() => {
      const signedIn = customer() !== undefined;
      untracked(() => void (signedIn ? this.open() : this.close()));
    });
  }

  private async open(): Promise<void> {
    void this.store.reload();
    await this.hub.start();
    // events between the first read and the connection were missed
    if (this.hub.state() === 'Connected') void this.store.reload();
  }

  private close(): void {
    void this.hub.stop();
    this.store.clear();
    this.toast.clear();
  }

  private notify(
    applicationId: string,
    title: string,
    text: (vehicle: string) => string,
    icon: 'file' | 'shield' | 'check' | 'alert',
  ): void {
    const a = this.store.application(applicationId);
    if (a) this.toast.show(title, text(vehicleName(a)), `/vloga/${a.id}`, icon);
  }
}
