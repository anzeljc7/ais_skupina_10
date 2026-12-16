"""Verification of Keycloak access tokens, shared by the MCP servers.

A token is accepted when its signature, issuer, expiry and audience (this MCP server) are valid. The permissions are
the client roles the agent has on this server (resource_access.<server>.roles); they are handed to the SDK as scopes,
so AuthSettings.required_scopes works with them.
"""
from __future__ import annotations

import logging

import anyio.to_thread
import jwt
from mcp.server.auth.middleware.auth_context import get_access_token
from mcp.server.auth.provider import AccessToken
from mcp.server.mcpserver.exceptions import ToolError

log = logging.getLogger("keycloak_auth")


class KeycloakTokenVerifier:
    """Implements mcp.server.auth.provider.TokenVerifier."""

    def __init__(self, *, issuer: str, jwks_url: str, audience: str):
        # The issuer is the public URL of Keycloak, the keys are read through the container network.
        self._issuer = issuer
        self._audience = audience
        self._keys = jwt.PyJWKClient(jwks_url, timeout=5)

    async def verify_token(self, token: str) -> AccessToken | None:
        # PyJWKClient blocks while it fetches the keys
        return await anyio.to_thread.run_sync(self._verify, token)

    def _verify(self, token: str) -> AccessToken | None:
        try:
            key = self._keys.get_signing_key_from_jwt(token)
            claims = jwt.decode(token, key, algorithms=["RS256"], issuer=self._issuer, audience=self._audience,
                                options={"require": ["exp", "iss", "aud", "azp"]})
        except jwt.PyJWKClientConnectionError as e:
            log.error("token refused, Keycloak keys are not reachable: %s", e)
            return None
        except jwt.PyJWTError as e:
            log.warning("token refused: %s", e)
            return None
        roles = claims.get("resource_access", {}).get(self._audience, {}).get("roles", [])
        return AccessToken(token=token, client_id=claims["azp"], scopes=roles, expires_at=claims["exp"],
                           subject=claims.get("sub"), claims=claims)


def require_role(role: str) -> str:
    """For servers whose tools need different roles; returns the calling agent (its Keycloak client id)."""
    caller = get_access_token()
    if caller is None or role not in caller.scopes:
        log.warning("tool call refused: client=%s lacks role %s", caller.client_id if caller else None, role)
        raise ToolError(f"FORBIDDEN: this tool needs the role {role}")
    return caller.client_id
