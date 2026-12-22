import { computed, signal } from '@angular/core';
import { vi } from 'vitest';
import { AuthService } from '../app/core/auth/auth.service';
import { Customer } from '../app/core/models';

export const STRANKA1: Customer = { sub: 'sub-stranka1', username: 'stranka1', name: 'Sara Stranka', email: 'stranka1@ais10.test' };
export const NEW_CUSTOMER: Customer = { sub: 'sub-nina', username: 'nina', name: 'Nina Novak', email: 'nina@ais10.test' };

/** AuthService without Keycloak: the signed-in customer is set by the test. */
export const fakeAuth = (user: Customer | null = NEW_CUSTOMER) => {
  const current = signal<Customer | null>(user);
  return {
    user: current,
    signedIn: computed(() => current() !== null),
    error: signal<string | null>(null),
    init: vi.fn(async () => undefined),
    login: vi.fn(async () => undefined),
    register: vi.fn(async () => undefined),
    logout: vi.fn(async () => current.set(null)),
    freshToken: vi.fn(async () => (current() ? 'token' : null)),
  };
};

export const provideFakeAuth = (user: Customer | null = NEW_CUSTOMER) => {
  const auth = fakeAuth(user);
  return { auth, provider: { provide: AuthService, useValue: auth } };
};
