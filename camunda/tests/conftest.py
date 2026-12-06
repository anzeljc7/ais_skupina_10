"""Shared access to the running Camunda for the tests in camunda/tests (REST API /v2 with a Keycloak token)."""
from __future__ import annotations

import json
import os
import time
import urllib.error
import urllib.parse
import urllib.request

import pytest

CAMUNDA_URL = os.environ.get("CAMUNDA_URL", "http://localhost:8080").rstrip("/")
TOKEN_URL = os.environ.get("TOKEN_URL", "http://localhost:8180/realms/ais10/protocol/openid-connect/token")
CLIENT_ID = os.environ.get("CLIENT_ID", "camunda-automation")
CLIENT_SECRET = os.environ.get("CAMUNDA_AUTOMATION_CLIENT_SECRET", "automation-dev-secret")


def fetch_token() -> tuple[str, float]:
    """Client credentials of camunda-automation (Camunda role admin) from Keycloak; returns (token, expiry)."""
    form = urllib.parse.urlencode({"grant_type": "client_credentials", "client_id": CLIENT_ID,
                                   "client_secret": CLIENT_SECRET}).encode()
    try:
        with urllib.request.urlopen(urllib.request.Request(TOKEN_URL, data=form), timeout=15) as response:
            body = json.loads(response.read())
    except urllib.error.URLError as e:
        pytest.fail(f"Keycloak not reachable at {TOKEN_URL} ({e}); run docker compose up --build -d --wait")
    return body["access_token"], time.monotonic() + body.get("expires_in", 300)


class Camunda:
    """REST client; renews the token before it expires (tokens of the realm live 5 minutes)."""

    def __init__(self):
        self._token, self._expires = fetch_token()

    @property
    def token(self) -> str:
        if time.monotonic() > self._expires - 30:
            self._token, self._expires = fetch_token()
        return self._token

    def call(self, method: str, path: str, body: dict | None = None) -> tuple[int, dict]:
        data = None if body is None else json.dumps(body).encode()
        request = urllib.request.Request(f"{CAMUNDA_URL}{path}", data=data, method=method, headers={
            "Content-Type": "application/json", "Accept": "application/json", "Authorization": f"Bearer {self.token}"})
        try:
            with urllib.request.urlopen(request, timeout=30) as response:
                raw, status = response.read(), response.status
        except urllib.error.HTTPError as e:
            raw, status = e.read(), e.code
        return status, (json.loads(raw) if raw else {})

    def search(self, resource: str, filter_: dict) -> list[dict]:
        status, body = self.call("POST", f"/v2/{resource}/search", {"filter": filter_, "page": {"limit": 1000}})
        assert status == 200, f"search {resource}: HTTP {status} {body}"
        return body.get("items", [])


@pytest.fixture(scope="session")
def camunda() -> Camunda:
    return Camunda()
