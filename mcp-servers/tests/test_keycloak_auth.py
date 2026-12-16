"""Which tokens mcp-registries accepts: 401 for an invalid token, 403 for a valid one without the role."""
from __future__ import annotations

import time

import jwt
import pytest
from conftest import ISSUER, KEY, OTHER_KEY, make_token, post_mcp

from common.keycloak_auth import KeycloakTokenVerifier


def test_valid_token_is_accepted(server_url):
    assert post_mcp(server_url, make_token()).status_code not in (401, 403)


def unsigned_token() -> str:
    return jwt.encode(jwt.decode(make_token(), options={"verify_signature": False}), None, algorithm="none",
                      headers={"kid": "test"})


def token_signed_with_public_key() -> str:
    """Algorithm confusion: HS256 with the public key as the shared secret."""
    import base64
    import hashlib
    import hmac

    from cryptography.hazmat.primitives.serialization import Encoding, PublicFormat
    encode = lambda b: base64.urlsafe_b64encode(b).rstrip(b"=")  # noqa: E731
    payload = make_token().split(".")[1].encode()
    signed = encode(b'{"alg":"HS256","typ":"JWT","kid":"test"}') + b"." + payload
    secret = KEY.public_key().public_bytes(Encoding.PEM, PublicFormat.SubjectPublicKeyInfo)
    return (signed + b"." + encode(hmac.new(secret, signed, hashlib.sha256).digest())).decode()


@pytest.mark.parametrize("token", [
    pytest.param(lambda: None, id="missing"),
    pytest.param(lambda: "not-a-token", id="malformed"),
    pytest.param(lambda: make_token(exp=int(time.time()) - 60), id="expired"),
    pytest.param(lambda: make_token(OTHER_KEY), id="forged-signature"),
    pytest.param(unsigned_token, id="unsigned"),
    pytest.param(token_signed_with_public_key, id="algorithm-confusion"),
    pytest.param(lambda: make_token(iss="http://evil.test/realms/ais10"), id="wrong-issuer"),
    pytest.param(lambda: make_token(aud="mcp-applications"), id="other-mcp-server"),
    pytest.param(lambda: make_token(without=("aud",)), id="no-audience"),
    pytest.param(lambda: make_token(without=("exp",)), id="no-expiry"),
])
def test_invalid_token_is_refused(server_url, token):
    assert post_mcp(server_url, token()).status_code == 401


@pytest.mark.parametrize("access", [
    pytest.param({}, id="no-roles"),
    pytest.param({"mcp-registries": {"roles": ["other"]}}, id="another-role"),
    pytest.param({"mcp-applications": {"roles": ["value:read"]}}, id="role-of-another-server"),
])
def test_token_without_the_role_is_refused(server_url, access):
    assert post_mcp(server_url, make_token(resource_access=access)).status_code == 403


def test_token_is_refused_when_the_keys_are_not_reachable():
    import asyncio
    verifier = KeycloakTokenVerifier(issuer=ISSUER, jwks_url="http://127.0.0.1:1/certs", audience="mcp-registries")
    assert asyncio.run(verifier.verify_token(make_token())) is None
