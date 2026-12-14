#!/usr/bin/env bash
# Smoke test for the ais10 realm. Expects Keycloak running (docker compose up --build -d --wait postgres keycloak).
#   bash infra/keycloak/smoke-test.sh
set -euo pipefail

KC_URL="${KC_URL:-http://localhost:8180}"
REALM_URL="$KC_URL/realms/ais10"
SECRET="${AGENTS_CLIENT_SECRET:-agents-dev-secret}"
PASSWORD="${TEST_USER_PASSWORD:-geslo-dev}"
failures=0

check() { # name, condition result (0 = ok)
  if [ "$2" -eq 0 ]; then echo "ok   $1"; else echo "FAIL $1"; failures=$((failures + 1)); fi
}

jwt_payload() {
  local p
  p=$(cut -d. -f2 <<<"$1" | tr '_-' '/+')
  while [ $(( ${#p} % 4 )) -ne 0 ]; do p="$p="; done
  base64 -d <<<"$p"
}

token_response() { # client_id, extra form fields...
  curl -s -X POST "$REALM_URL/protocol/openid-connect/token" -d "client_id=$1" "${@:2}"
}

discovery=$(curl -sf "$REALM_URL/.well-known/openid-configuration")
grep -q "\"issuer\":\"$REALM_URL\"" <<<"$discovery"; check "discovery: issuer is $REALM_URL" $?

response=$(token_response agents -d grant_type=client_credentials -d "client_secret=$SECRET")
token=$(sed -nE 's/.*"access_token":"([^"]+)".*/\1/p' <<<"$response")
[ -n "$token" ]; check "agents: client credentials issue a token" $?
payload=$(jwt_payload "$token" 2>/dev/null || true)
grep -q '"azp":"agents"' <<<"$payload"; check "agents: token azp is agents" $?
grep -qE '"realm_access":\{"roles":\[[^]]*"agent"' <<<"$payload"; check "agents: token carries realm role agent" $?

response=$(token_response agents -d grant_type=client_credentials -d client_secret=wrong)
grep -q '"error":"unauthorized_client"' <<<"$response"; check "agents: wrong secret is rejected" $?

response=$(token_response customer-portal -d grant_type=password -d username=stranka1 -d "password=$PASSWORD")
grep -q '"error":"unauthorized_client"' <<<"$response"; check "customer-portal: password grant is disabled" $?

response=$(token_response customer-portal -d grant_type=client_credentials)
grep -q '"error"' <<<"$response"; check "customer-portal: public client has no service account" $?

auth=$(curl -s -o /dev/null -w '%{http_code}' "$REALM_URL/protocol/openid-connect/auth?client_id=customer-portal&response_type=code&redirect_uri=http%3A%2F%2Flocalhost%3A4200%2F&scope=openid&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256")
[ "$auth" = "200" ]; check "customer-portal: authorization code with PKCE shows login page" $?

page=$(curl -s "$REALM_URL/protocol/openid-connect/auth?client_id=customer-portal&response_type=code&redirect_uri=http%3A%2F%2Flocalhost%3A4200%2F&scope=openid&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256&prompt=create")
grep -q 'kc-register-form' <<<"$page"; check "customer-portal: registration page (prompt=create) is enabled" $?

auth=$(curl -s -o /dev/null -w '%{http_code}' "$REALM_URL/protocol/openid-connect/auth?client_id=customer-portal&response_type=code&redirect_uri=http%3A%2F%2Fevil.example%2F&scope=openid&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256")
[ "$auth" = "400" ]; check "customer-portal: unknown redirect URI is rejected" $?

for client in connectors camunda-automation; do
  secret_var=$(echo "${client}_CLIENT_SECRET" | tr 'a-z-' 'A-Z_')
  default_secret=$([ "$client" = connectors ] && echo connectors-dev-secret || echo automation-dev-secret)
  response=$(token_response "$client" -d grant_type=client_credentials -d "client_secret=${!secret_var:-$default_secret}")
  payload=$(jwt_payload "$(sed -nE 's/.*"access_token":"([^"]+)".*/\1/p' <<<"$response")" 2>/dev/null || true)
  grep -q '"aud":"camunda"' <<<"$payload" && grep -q "\"client_id\":\"$client\"" <<<"$payload"
  check "$client: token for Camunda (audience camunda, client_id claim)" $?
done

response=$(token_response camunda -d grant_type=password -d username=tehnik1 -d "password=$PASSWORD")
grep -q '"error"' <<<"$response"; check "camunda: password grant is disabled (login only through the browser)" $?

echo
if [ "$failures" -eq 0 ]; then echo "All checks passed."; else echo "$failures check(s) failed."; exit 1; fi
