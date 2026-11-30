# Keycloak for the ais10 realm, built in optimized (production) mode.
# Build-time options are baked in by `kc.sh build`; runtime options (DB URL, credentials,
# hostname) come from the environment in docker-compose.yml.

FROM quay.io/keycloak/keycloak:26.8.2 AS builder
ENV KC_DB=postgres \
    KC_HEALTH_ENABLED=true \
    KC_METRICS_ENABLED=true
RUN /opt/keycloak/bin/kc.sh build

FROM quay.io/keycloak/keycloak:26.8.2
COPY --from=builder /opt/keycloak/ /opt/keycloak/
# Imported on start-up with --import-realm; an existing realm is not overwritten.
COPY realm/ /opt/keycloak/data/import/
ENTRYPOINT ["/opt/keycloak/bin/kc.sh"]
CMD ["start", "--optimized", "--import-realm"]
