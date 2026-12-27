#!/usr/bin/env bash
# Smoke test for the ais10 realm. Expects Keycloak running (docker compose up --build -d --wait postgres keycloak).
#   bash infra/keycloak/smoke-test.sh
set -euo pipefail

KC_URL="${KC_URL:-http://localhost:8180}"
REALM_URL="$KC_URL/realms/ais10"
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

# --- agents: one client per agent; permissions for MCP tools are client roles of the MCP servers ---
sorted() { tr ' ,' '\n\n' <<<"$1" | tr -d '"' | sort | xargs; }

roles_for() { # token payload, MCP server
  sed -nE "s/.*\"$2\":\{\"roles\":\[([^]]*)\].*/\1/p" <<<"$1"
}

check_agent() { # client_id, mcp-applications roles, mcp-registries roles (may be empty)
  local client=$1 secret_var response payload audience result
  secret_var=$(echo "${client}_CLIENT_SECRET" | tr 'a-z-' 'A-Z_')
  response=$(token_response "$client" -d grant_type=client_credentials -d "client_secret=${!secret_var:-$client-dev-secret}")
  payload=$(jwt_payload "$(sed -nE 's/.*"access_token":"([^"]+)".*/\1/p' <<<"$response")" 2>/dev/null || true)

  { grep -q "\"azp\":\"$client\"" <<<"$payload" && grep -qE '"realm_access":\{"roles":\["agent"\]\}' <<<"$payload"; } && result=0 || result=1
  check "$client: token has azp $client and only the realm role agent" $result

  # exact match: an additional role fails too
  [ "$(sorted "$(roles_for "$payload" mcp-applications)")" = "$(sorted "$2")" ] && result=0 || result=1
  check "$client: roles for mcp-applications are exactly: $2" $result
  [ "$(sorted "$(roles_for "$payload" mcp-registries)")" = "$(sorted "$3")" ] && result=0 || result=1
  check "$client: roles for mcp-registries are exactly: ${3:-none}" $result

  audience=$(sed -nE 's/.*"aud":(\[[^]]*\]|"[^"]*").*/\1/p' <<<"$payload" | tr -d '[]')
  [ "$(sorted "$audience")" = "$(sorted "mcp-applications${3:+ mcp-registries}")" ] && result=0 || result=1
  check "$client: token audience is exactly: mcp-applications${3:+, mcp-registries}" $result

  response=$(token_response "$client" -d grant_type=client_credentials -d client_secret=wrong)
  grep -q '"error":"unauthorized_client"' <<<"$response" && result=0 || result=1
  check "$client: wrong secret is rejected" $result
}

check_agent agent-intake "documents:read extraction:write" ""
check_agent agent-assessment "extraction:read photos:read assessment:write" "value:read"
check_agent agent-justification "extraction:read premium:read justification:write" ""

response=$(token_response customer-portal -d grant_type=password -d username=stranka1 -d "password=$PASSWORD")
grep -q '"error":"unauthorized_client"' <<<"$response"; check "customer-portal: password grant is disabled" $?

response=$(token_response customer-portal -d grant_type=client_credentials)
grep -q '"error"' <<<"$response"; check "customer-portal: public client has no service account" $?

auth=$(curl -s -o /dev/null -w '%{http_code}' "$REALM_URL/protocol/openid-connect/auth?client_id=customer-portal&response_type=code&redirect_uri=http%3A%2F%2Flocalhost%3A4200%2F&scope=openid&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256")
[ "$auth" = "200" ]; check "customer-portal: authorization code with PKCE shows login page" $?

page=$(curl -s "$REALM_URL/protocol/openid-connect/auth?client_id=customer-portal&response_type=code&redirect_uri=http%3A%2F%2Flocalhost%3A4200%2F&scope=openid&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256&prompt=create")
grep -q 'kc-register-form' <<<"$page"; check "customer-portal: registration page (prompt=create) is enabled" $?
# only the insurer assigns the customer's number: whoever could set it could apply for somebody else's vehicle
! grep -q 'customerNumber' <<<"$page"; check "customer-portal: a new customer cannot enter a customer number" $?

auth=$(curl -s -o /dev/null -w '%{http_code}' "$REALM_URL/protocol/openid-connect/auth?client_id=customer-portal&response_type=code&redirect_uri=http%3A%2F%2Fevil.example%2F&scope=openid&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256")
[ "$auth" = "400" ]; check "customer-portal: unknown redirect URI is rejected" $?

# customer signs in through the browser (authorization code + PKCE; RFC 7636 example verifier and challenge)
jar=$(mktemp)
login=$(curl -s -c "$jar" -b "$jar" "$REALM_URL/protocol/openid-connect/auth?client_id=customer-portal&response_type=code&redirect_uri=http%3A%2F%2Flocalhost%3A4200%2F&scope=openid&state=smoke&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256" \
  | sed -nE 's/.*id="kc-form-login"[^>]*action="([^"]+)".*/\1/p; s/.*action="([^"]+)"[^>]*id="kc-form-login".*/\1/p' | head -n 1 | sed 's/&amp;/\&/g')
code=$(curl -s -c "$jar" -b "$jar" -o /dev/null -w '%{redirect_url}' -X POST "$login" -d username=stranka1 --data-urlencode "password=$PASSWORD" \
  | sed -nE 's/.*[?&]code=([^&]+).*/\1/p')
rm -f "$jar"
response=$(token_response customer-portal -d grant_type=authorization_code -d "code=$code" -d redirect_uri=http://localhost:4200/ \
  -d code_verifier=dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk)
payload=$(jwt_payload "$(sed -nE 's/.*"access_token":"([^"]+)".*/\1/p' <<<"$response")" 2>/dev/null || true)
grep -qE '"realm_access":\{"roles":\[[^]]*"stranka"' <<<"$payload" && grep -q '"preferred_username":"stranka1"' <<<"$payload"
check "customer-portal: stranka1 signs in with PKCE and gets the realm role stranka" $?
audience=$(sed -nE 's/.*"aud":(\[[^]]*\]|"[^"]*").*/\1/p' <<<"$payload" | tr -d '[]')
[ "$(sorted "$audience")" = "$(sorted "applications notifications offers policies")" ]
check "customer-portal: token audience is exactly: applications, offers, policies, notifications" $?
grep -q '"customer_number":"S-1004"' <<<"$payload"
check "customer-portal: token of stranka1 carries the customer number (S-1004)" $?

# connectors and test scripts; Applications (dispatcher) and Offers (acceptance) publish messages to the process
for client in connectors camunda-automation applications offers; do
  secret_var=$(echo "${client}_CLIENT_SECRET" | tr 'a-z-' 'A-Z_')
  default_secret=$([ "$client" = camunda-automation ] && echo automation-dev-secret || echo "$client-dev-secret")
  response=$(token_response "$client" -d grant_type=client_credentials -d "client_secret=${!secret_var:-$default_secret}")
  payload=$(jwt_payload "$(sed -nE 's/.*"access_token":"([^"]+)".*/\1/p' <<<"$response")" 2>/dev/null || true)
  grep -q '"aud":"camunda"' <<<"$payload" && grep -q "\"client_id\":\"$client\"" <<<"$payload"
  check "$client: token for Camunda (audience camunda, client_id claim)" $?
done

response=$(token_response camunda -d grant_type=password -d username=tehnik1 -d "password=$PASSWORD")
grep -q '"error"' <<<"$response"; check "camunda: password grant is disabled (login only through the browser)" $?

echo
if [ "$failures" -eq 0 ]; then echo "All checks passed."; else echo "$failures check(s) failed."; exit 1; fi
