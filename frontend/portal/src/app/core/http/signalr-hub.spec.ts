import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { HUB_CONNECTION, SignalRHub } from './signalr-hub';

describe('SignalRHub', () => {
  let callbacks: Record<'reconnecting' | 'reconnected' | 'close', () => void>;
  let connection: { start: ReturnType<typeof vi.fn>; stop: ReturnType<typeof vi.fn>; on: ReturnType<typeof vi.fn> };
  let hub: SignalRHub;

  beforeEach(() => {
    vi.useFakeTimers();
    callbacks = {} as typeof callbacks;
    connection = { start: vi.fn(async () => undefined), stop: vi.fn(async () => callbacks.close()), on: vi.fn() };
    const useValue = {
      ...connection,
      onreconnecting: (f: () => void) => (callbacks.reconnecting = f),
      onreconnected: (f: () => void) => (callbacks.reconnected = f),
      onclose: (f: () => void) => (callbacks.close = f),
    };
    TestBed.configureTestingModule({ providers: [{ provide: HUB_CONNECTION, useValue }] });
    hub = TestBed.inject(SignalRHub);
  });

  afterEach(() => vi.useRealTimers());

  it('connects once and disconnects on stop', async () => {
    await hub.start();
    await hub.start();
    expect(connection.start).toHaveBeenCalledTimes(1);
    expect(hub.state()).toBe('Connected');
    await hub.stop();
    await vi.runAllTimersAsync();
    expect(hub.state()).toBe('Disconnected');
    expect(connection.start).toHaveBeenCalledTimes(1);
  });

  it('retries the first connection until it succeeds', async () => {
    connection.start.mockRejectedValueOnce(new Error('503')).mockRejectedValueOnce(new Error('503'));
    const started = hub.start();
    await vi.advanceTimersByTimeAsync(1000);
    expect(hub.state()).toBe('Connecting');
    await vi.runAllTimersAsync();
    await started;
    expect(connection.start).toHaveBeenCalledTimes(3);
    expect(hub.state()).toBe('Connected');
  });

  it('gives up retrying when the customer signs out', async () => {
    connection.start.mockRejectedValue(new Error('503'));
    const started = hub.start();
    await vi.advanceTimersByTimeAsync(100);
    await hub.stop();
    await vi.runAllTimersAsync();
    await started;
    expect(connection.start).toHaveBeenCalledTimes(1);
    expect(hub.state()).toBe('Disconnected');
  });

  it('tells the app after a reconnect, also when the server closed the connection', async () => {
    const again = vi.fn();
    hub.onReconnected(again);
    await hub.start();
    callbacks.reconnecting();
    expect(hub.state()).toBe('Reconnecting');
    callbacks.reconnected();
    expect(hub.state()).toBe('Connected');
    callbacks.close();
    expect(hub.state()).toBe('Reconnecting');
    await vi.runAllTimersAsync();
    expect(hub.state()).toBe('Connected');
    expect(again).toHaveBeenCalledTimes(2);
  });
});
