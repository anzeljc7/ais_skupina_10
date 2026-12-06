#!/bin/sh
# Deploys every model in camunda/ (BPMN, DMN, forms) in one deployment.
# Runs as the one-shot compose service camunda-deploy after Camunda is healthy; also usable from the host:
#   CAMUNDA_URL=http://localhost:8080 TOKEN_URL=http://localhost:8180/realms/ais10/protocol/openid-connect/token \
#     MODELS_DIR=camunda sh infra/camunda/deploy.sh
# The REST API requires a token: client credentials of the Keycloak client camunda-automation (Camunda role admin).
# Deploying an unchanged model does not create a new version.
set -eu

CAMUNDA_URL="${CAMUNDA_URL:-http://camunda:8080}"
TOKEN_URL="${TOKEN_URL:-http://keycloak:8080/realms/ais10/protocol/openid-connect/token}"
CLIENT_ID="${CLIENT_ID:-camunda-automation}"
CLIENT_SECRET="${CAMUNDA_AUTOMATION_CLIENT_SECRET:-automation-dev-secret}"
MODELS_DIR="${MODELS_DIR:-/models}"

token=$(curl -sS -X POST "$TOKEN_URL" -d grant_type=client_credentials -d "client_id=$CLIENT_ID" \
          --data-urlencode "client_secret=$CLIENT_SECRET" | sed -n 's/.*"access_token":"\([^"]*\)".*/\1/p')
[ -n "$token" ] || { echo "no token from $TOKEN_URL for client $CLIENT_ID" >&2; exit 1; }

set --
for f in "$MODELS_DIR"/*.bpmn "$MODELS_DIR"/*.dmn "$MODELS_DIR"/*.form "$MODELS_DIR"/forms/*.form; do
  [ -f "$f" ] && set -- "$@" -F "resources=@$f"
done
[ "$#" -gt 0 ] || { echo "no models found in $MODELS_DIR" >&2; exit 1; }

echo "deploying $(($# / 2)) resource(s) from $MODELS_DIR to $CAMUNDA_URL"
response=$(curl -sS -w '\n%{http_code}' -X POST "$CAMUNDA_URL/v2/deployments" -H "Authorization: Bearer $token" "$@")
status=$(printf '%s' "$response" | tail -n 1)
body=$(printf '%s' "$response" | sed '$d')
echo "$body"
[ "$status" = "200" ] || { echo "deployment failed with HTTP $status" >&2; exit 1; }
