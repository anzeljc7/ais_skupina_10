import { Injectable, computed, signal } from '@angular/core';
import { ErrorResponse, User, UserManager, WebStorageStateStore } from 'oidc-client-ts';
import { environment } from '../../../environments/environment';
import { Customer } from '../models';

/** Kept through the Keycloak redirect in the OIDC state. */
export interface SignInState {
  returnUrl: string;
  /** Submit the wizard draft after signing in (register-and-submit, login-and-submit). */
  submitDraft?: boolean;
}

export const CALLBACK_PATH = '/auth/callback';

/**
 * Sign-in through Keycloak (realm ais10, client customer-portal, authorization code + PKCE).
 * Registration is the same flow with prompt=create. Tokens are kept in sessionStorage.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly manager = new UserManager({
    authority: environment.keycloak.authority,
    client_id: environment.keycloak.clientId,
    redirect_uri: location.origin + CALLBACK_PATH,
    post_logout_redirect_uri: location.origin + '/',
    response_type: 'code',
    scope: 'openid profile email',
    userStore: new WebStorageStateStore({ store: sessionStorage }),
    automaticSilentRenew: true,
  });

  private readonly oidcUser = signal<User | null>(null);
  /** Set when Keycloak could not be reached. */
  readonly error = signal<string | null>(null);

  readonly user = computed<Customer | null>(() => {
    const u = this.oidcUser();
    if (!u) return null;
    const p = u.profile;
    const name = [p.given_name, p.family_name].filter(Boolean).join(' ') || p.name || p.preferred_username || '';
    return { sub: p.sub, username: p.preferred_username ?? '', name, email: p.email ?? '' };
  });

  readonly signedIn = computed(() => this.user() !== null);

  constructor() {
    this.manager.events.addUserLoaded((u) => this.oidcUser.set(u));
    this.manager.events.addUserUnloaded(() => this.oidcUser.set(null));
    this.manager.events.addSilentRenewError(() => void this.manager.removeUser());
  }

  /** On start: the stored session, renewed with the refresh token if the access token expired. */
  async init(): Promise<void> {
    if (location.pathname === CALLBACK_PATH) return;
    let user = await this.manager.getUser();
    if (user?.expired) {
      user = await this.manager.signinSilent().catch(() => null);
      if (!user) await this.manager.removeUser();
    }
    this.oidcUser.set(user && !user.expired ? user : null);
  }

  private renewing: Promise<string | null> | null = null;

  /**
   * The access token for a request. Tokens live 5 minutes and are renewed in the background, but a sleeping
   * computer or tab misses that, so an expired one is renewed here first (once for all waiting requests).
   */
  async freshToken(): Promise<string | null> {
    const user = this.oidcUser();
    if (!user) return null;
    if (!user.expired) return user.access_token;
    return (this.renewing ??= this.renew().finally(() => (this.renewing = null)));
  }

  private async renew(): Promise<string | null> {
    try {
      return (await this.manager.signinSilent())?.access_token ?? null;
    } catch (e) {
      // Keycloak refused: the session is over; if it was only unreachable, the customer stays signed in
      if (e instanceof ErrorResponse) await this.manager.removeUser();
      return null;
    }
  }

  login(state: SignInState): Promise<void> {
    return this.redirect(state);
  }

  register(state: SignInState): Promise<void> {
    return this.redirect(state, { prompt: 'create' });
  }

  /** Completes the redirect back from Keycloak; returns the state given to login or register. */
  async completeSignIn(): Promise<SignInState> {
    const user = await this.manager.signinRedirectCallback();
    this.oidcUser.set(user);
    return (user.state as SignInState | undefined) ?? { returnUrl: '/' };
  }

  async logout(): Promise<void> {
    const idToken = this.oidcUser()?.id_token;
    await this.manager.removeUser();
    this.oidcUser.set(null);
    await this.manager.signoutRedirect({ id_token_hint: idToken }).catch(() => location.assign('/'));
  }

  private async redirect(state: SignInState, extraQueryParams?: Record<string, string>): Promise<void> {
    this.error.set(null);
    try {
      await this.manager.signinRedirect({ state, extraQueryParams });
    } catch {
      this.error.set('Prijava trenutno ni na voljo. Poskusite znova čez nekaj trenutkov.');
    }
  }
}
