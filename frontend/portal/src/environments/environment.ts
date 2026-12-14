export const environment = {
  /** Keycloak realm ais10 (docker compose, :8180); public client customer-portal with PKCE. */
  keycloak: {
    authority: 'http://localhost:8180/realms/ais10',
    clientId: 'customer-portal',
  },
  /**
   * Backend in the browser (core/sim) for the services that do not exist yet. While it is on, the demo panel
   * ("Demo", bottom right) raises the events the backend will push over SignalR.
   */
  simulator: true,
};
