import { Injectable, InjectionToken, inject, signal } from '@angular/core';
import { HubConnection, HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { CustomerHub, HubState } from '../api/apis';
import { AuthService } from '../auth/auth.service';
import { HubEventName, HubEvents } from '../models';

/** Pause before the next attempt: at once, 2 s, 10 s, then every 30 s for as long as the customer is signed in. */
export const retryDelay = (attempt: number): number => [0, 2000, 10000][attempt] ?? 30000;

const sleep = (ms: number) => new Promise<void>((r) => setTimeout(r, ms));

/** The SignalR connection; a token so that tests can replace it. */
export const HUB_CONNECTION = new InjectionToken<HubConnection>('HUB_CONNECTION', {
  providedIn: 'root',
  factory: () => {
    const auth = inject(AuthService);
    return new HubConnectionBuilder()
      .withUrl('/hubs/customer', { accessTokenFactory: async () => (await auth.freshToken()) ?? '' })
      .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (c) => retryDelay(c.previousRetryCount) })
      .configureLogging(LogLevel.Warning)
      .build();
  },
});

/**
 * Live events from Notifications (/hubs/customer). SignalR reconnects a lost connection by itself, but neither
 * retries the first connection nor returns after the server closed it; connect() covers both.
 */
@Injectable({ providedIn: 'root' })
export class SignalRHub extends CustomerHub {
  readonly state = signal<HubState>('Disconnected');

  private readonly connection = inject(HUB_CONNECTION);
  private readonly reconnected: (() => void)[] = [];
  /** Changes with every start and stop; an older connect() gives up. */
  private run = 0;

  constructor() {
    super();
    this.connection.onreconnecting(() => this.state.set('Reconnecting'));
    this.connection.onreconnected(() => this.connectedAgain());
    this.connection.onclose(() => void this.closed());
  }

  on<K extends HubEventName>(name: K, handler: (event: HubEvents[K]) => void): void {
    this.connection.on(name, handler);
  }

  onReconnected(handler: () => void): void {
    this.reconnected.push(handler);
  }

  /** Resolves when connected, or when stop() was called in the meantime. */
  async start(): Promise<void> {
    if (this.state() !== 'Disconnected') return;
    this.state.set('Connecting');
    if (await this.connect(++this.run)) this.state.set('Connected');
  }

  async stop(): Promise<void> {
    this.run++;
    this.state.set('Disconnected');
    await this.connection.stop();
  }

  private async connect(run: number): Promise<boolean> {
    for (let attempt = 1; run === this.run; attempt++) {
      try {
        await this.connection.start();
        return run === this.run;
      } catch {
        await sleep(retryDelay(attempt));
      }
    }
    return false;
  }

  /** Closed by the server, not by stop(). */
  private async closed(): Promise<void> {
    if (this.state() === 'Disconnected') return;
    this.state.set('Reconnecting');
    if (await this.connect(++this.run)) this.connectedAgain();
  }

  private connectedAgain(): void {
    this.state.set('Connected');
    this.reconnected.forEach((h) => h());
  }
}
