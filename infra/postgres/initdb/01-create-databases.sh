#!/bin/sh
# Runs once, when the PostgreSQL data volume is empty (docker-entrypoint-initdb.d).
# Every component gets its own database and login role; nothing uses the superuser.
# To re-run after changes: docker compose down -v (deletes all data).
set -eu

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
     -v keycloak_password="$KEYCLOAK_DB_PASSWORD" \
     -v camunda_password="$CAMUNDA_DB_PASSWORD" \
     -v applications_password="$APPLICATIONS_DB_PASSWORD" \
     -v offers_password="$OFFERS_DB_PASSWORD" \
     -v policies_password="$POLICIES_DB_PASSWORD" \
     -v notifications_password="$NOTIFICATIONS_DB_PASSWORD" <<'SQL'
CREATE ROLE keycloak LOGIN PASSWORD :'keycloak_password';
CREATE DATABASE keycloak OWNER keycloak;
REVOKE ALL ON DATABASE keycloak FROM PUBLIC;

-- Camunda secondary storage (history for Operate and Tasklist); the schema is created by Camunda
CREATE ROLE camunda LOGIN PASSWORD :'camunda_password';
CREATE DATABASE camunda OWNER camunda;
REVOKE ALL ON DATABASE camunda FROM PUBLIC;

-- Applications.Api: application file, documents, records, event log; the schema is created by the service
CREATE ROLE applications LOGIN PASSWORD :'applications_password';
CREATE DATABASE applications OWNER applications;
REVOKE ALL ON DATABASE applications FROM PUBLIC;

-- Offers.Api: offers and their acceptance; the schema is created by the service
CREATE ROLE offers LOGIN PASSWORD :'offers_password';
CREATE DATABASE offers OWNER offers;
REVOKE ALL ON DATABASE offers FROM PUBLIC;

-- Policies.Api: issued policies; the schema is created by the service
CREATE ROLE policies LOGIN PASSWORD :'policies_password';
CREATE DATABASE policies OWNER policies;
REVOKE ALL ON DATABASE policies FROM PUBLIC;

-- Notifications.Api: the customers' messages and the application events already handled; the schema is created by the service
CREATE ROLE notifications LOGIN PASSWORD :'notifications_password';
CREATE DATABASE notifications OWNER notifications;
REVOKE ALL ON DATABASE notifications FROM PUBLIC;
SQL
