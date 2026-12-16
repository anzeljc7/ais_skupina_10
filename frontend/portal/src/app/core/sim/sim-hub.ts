import { Injectable, signal } from '@angular/core';
import { CustomerHub, HubState } from '../api/apis';
import { HubEventName, HubEvents } from '../models';

const sleep = (ms: number) => new Promise<void>((r) => setTimeout(r, ms));

/**
 * Stand-in for the SignalR connection to /hubs/customer. Same shape as the real client; the simulated backend
 * raises events with emit(). Like SignalR, a connection that is not Connected misses events: the app re-reads
 * its data on reconnect.
 */
@Injectable({ providedIn: 'root' })
export class SimHub extends CustomerHub {
  readonly state = signal<HubState>('Disconnected');
  connectMs = 400;

  private readonly handlers = new Map<HubEventName, ((event: never) => void)[]>();
  private readonly reconnected: (() => void)[] = [];

  on<K extends HubEventName>(name: K, handler: (event: HubEvents[K]) => void): void {
    this.handlers.set(name, [...(this.handlers.get(name) ?? []), handler as (event: never) => void]);
  }

  onReconnected(handler: () => void): void {
    this.reconnected.push(handler);
  }

  async start(): Promise<void> {
    if (this.state() !== 'Disconnected') return;
    this.state.set('Connecting');
    await sleep(this.connectMs);
    if (this.state() === 'Connecting') this.state.set('Connected');
  }

  async stop(): Promise<void> {
    this.state.set('Disconnected');
  }

  /** Simulator only: delivers an event; false if the connection is down and the event is lost. */
  emit<K extends HubEventName>(name: K, event: HubEvents[K]): boolean {
    if (this.state() !== 'Connected') return false;
    for (const handler of this.handlers.get(name) ?? []) handler(structuredClone(event) as never);
    return true;
  }

  /** Simulator only: drops the connection for a while, then reconnects (the app reloads its data). */
  async simulateDrop(ms = 3000): Promise<void> {
    if (this.state() !== 'Connected') return;
    this.state.set('Reconnecting');
    await sleep(ms);
    if (this.state() !== 'Reconnecting') return;
    this.state.set('Connected');
    this.reconnected.forEach((h) => h());
  }
}
