export const environment = {
  /** Keycloak realm ais10 (docker compose, :8180); public client customer-portal with PKCE. */
  keycloak: {
    authority: 'http://localhost:8180/realms/ais10',
    clientId: 'customer-portal',
  },
  /**
   * false: the real services through the gateway (docker compose, :8090). true: a backend in the browser (core/sim)
   * for work on the portal without them; the demo panel ("Demo", bottom right) then raises the live events.
   */
  simulator: false as boolean,
};
