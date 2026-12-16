"""Tests without containers: the real server over HTTP, with a fake Keycloak (keys) and a fake Registries."""
from __future__ import annotations

import asyncio
import json
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import unquote

import httpx2
import jwt
import pytest
import uvicorn
from cryptography.hazmat.primitives.asymmetric import rsa
from mcp import Client
from mcp.client.streamable_http import streamable_http_client

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from common.keycloak_auth import KeycloakTokenVerifier  # noqa: E402
from registries.registries_client import RegistriesClient  # noqa: E402
from registries.server import create_app  # noqa: E402

ISSUER = "http://keycloak.test/realms/ais10"
KEY = rsa.generate_private_key(public_exponent=65537, key_size=2048)
OTHER_KEY = rsa.generate_private_key(public_exponent=65537, key_size=2048)
VEHICLE = {"registration": "LJ 11-TST", "vin": "SIM-SECRET-VIN", "make": "Test", "model": "Avto",
           "firstRegistration": "2023-03-14", "powerKw": 85, "owner": "S-SECRET", "user": None}
BREAKDOWN = {"value": 18600, "newPrice": 28000, "vehicleAge": 3, "ageFactor": 0.66, "kmFactor": 1.0, "conditionFactor": 1.0}


def make_token(key=KEY, *, without: tuple[str, ...] = (), **changes) -> str:
    """A token as Keycloak issues it to agent-assessment, with the given claims changed or left out."""
    claims = {"iss": ISSUER, "aud": ["mcp-registries", "mcp-applications"], "azp": "agent-assessment", "sub": "s1",
              "exp": int(time.time()) + 300, "resource_access": {"mcp-registries": {"roles": ["value:read"]}}} | changes
    return jwt.encode({k: v for k, v in claims.items() if k not in without}, key, algorithm="RS256", headers={"kid": "test"})


class FakeBackends(BaseHTTPRequestHandler):
    requests: list[tuple[str, dict | None]] = []

    def do_GET(self):
        if self.path == "/certs":
            jwk = json.loads(jwt.algorithms.RSAAlgorithm.to_jwk(KEY.public_key()))
            return self.answer(200, {"keys": [jwk | {"kid": "test", "use": "sig", "alg": "RS256"}]})
        registration = unquote(self.path.rsplit("/", 1)[1])
        self.requests.append((registration, None))
        if registration == "LJ 50-XXX":
            return self.answer(503, {"detail": "simulated"})
        if registration == "LJ 99-XXX":
            return self.answer(200, VEHICLE | {"model": "Unknown"})
        if registration != VEHICLE["registration"]:
            return self.answer(404, {"detail": f"No vehicle with registration '{registration}'."})
        return self.answer(200, VEHICLE)

    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        self.requests.append((self.path, body))
        if body["model"] == "Unknown":
            return self.answer(404, {"detail": "'Test Unknown' is not in the value catalog."})
        return self.answer(200, {"value": BREAKDOWN["value"], "breakdown": BREAKDOWN})

    def answer(self, status: int, body: dict):
        data = json.dumps(body).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, *_):
        pass


@pytest.fixture(scope="session")
def backends():
    server = ThreadingHTTPServer(("127.0.0.1", 0), FakeBackends)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    yield f"http://127.0.0.1:{server.server_port}"
    server.shutdown()


@pytest.fixture
def backend_requests():
    FakeBackends.requests.clear()
    return FakeBackends.requests


def serve(app):
    """Runs an ASGI app on a free port; yields its base URL."""
    server = uvicorn.Server(uvicorn.Config(app, host="127.0.0.1", port=0, log_level="warning"))
    thread = threading.Thread(target=server.run, daemon=True)
    thread.start()
    deadline = time.monotonic() + 10
    while not server.started:
        assert thread.is_alive() and time.monotonic() < deadline, "server did not start"
        time.sleep(0.02)
    yield f"http://127.0.0.1:{server.servers[0].sockets[0].getsockname()[1]}"
    server.should_exit = True
    thread.join(timeout=10)


@pytest.fixture(scope="session")
def server_url(backends):
    verifier = KeycloakTokenVerifier(issuer=ISSUER, jwks_url=f"{backends}/certs", audience="mcp-registries")
    yield from serve(create_app(verifier, RegistriesClient(backends), ISSUER))


@pytest.fixture(scope="session")
def server_url_without_backend(backends):
    verifier = KeycloakTokenVerifier(issuer=ISSUER, jwks_url=f"{backends}/certs", audience="mcp-registries")
    yield from serve(create_app(verifier, RegistriesClient("http://127.0.0.1:1"), ISSUER))


def post_mcp(url: str, token: str | None, **headers) -> httpx2.Response:
    """A plain MCP request, to see the HTTP status of refused calls."""
    headers = {"Accept": "application/json, text/event-stream"} | headers
    if token is not None:
        headers["Authorization"] = f"Bearer {token}"
    return httpx2.post(f"{url}/mcp", headers=headers, json={"jsonrpc": "2.0", "id": 1, "method": "tools/list"})


def with_client(url: str, token: str, action):
    """Runs action(client) with the MCP client of the SDK, as an agent would."""
    async def run():
        async with httpx2.AsyncClient(headers={"Authorization": f"Bearer {token}"}, timeout=30) as http:
            async with Client(streamable_http_client(f"{url}/mcp", http_client=http)) as client:
                return await action(client)
    return asyncio.run(run())


def call(url: str, token: str, tool: str, arguments: dict):
    return with_client(url, token, lambda client: client.call_tool(tool, arguments))


def call_tool(url: str, token: str, **arguments):
    return call(url, token, "oceni_vrednost", arguments)
