#!/bin/sh
# Deploys every model in camunda/ (BPMN, DMN, forms) in one deployment.
# Runs as the one-shot compose service camunda-deploy after Camunda is healthy; also usable from the host:
#   CAMUNDA_URL=http://localhost:8080 MODELS_DIR=camunda sh infra/camunda/deploy.sh
# Deploying an unchanged model does not create a new version.
set -eu

CAMUNDA_URL="${CAMUNDA_URL:-http://camunda:8080}"
MODELS_DIR="${MODELS_DIR:-/models}"

set --
for f in "$MODELS_DIR"/*.bpmn "$MODELS_DIR"/*.dmn "$MODELS_DIR"/*.form "$MODELS_DIR"/forms/*.form; do
  [ -f "$f" ] && set -- "$@" -F "resources=@$f"
done
[ "$#" -gt 0 ] || { echo "no models found in $MODELS_DIR" >&2; exit 1; }

echo "deploying $(($# / 2)) resource(s) from $MODELS_DIR to $CAMUNDA_URL"
response=$(curl -sS -w '\n%{http_code}' -X POST "$CAMUNDA_URL/v2/deployments" "$@")
status=$(printf '%s' "$response" | tail -n 1)
body=$(printf '%s' "$response" | sed '$d')
echo "$body"
[ "$status" = "200" ] || { echo "deployment failed with HTTP $status" >&2; exit 1; }
