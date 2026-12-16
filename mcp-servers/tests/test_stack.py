"""mcp-registries in the running stack: real Keycloak tokens and real Registries (docker compose up --build -d --wait)."""
from __future__ import annotations

import json
import os
from pathlib import Path

import httpx2
import pytest
from conftest import call_tool, post_mcp

pytestmark = pytest.mark.stack

ROOT = Path(__file__).resolve().parents[2]
URL = os.environ.get("MCP_REGISTRIES_URL", "http://localhost:8084")
TOKEN_URL = os.environ.get("TOKEN_URL", "http://localhost:8180/realms/ais10/protocol/openid-connect/token")


def agent_token(client_id: str) -> str:
    secret = os.environ.get(client_id.upper().replace("-", "_") + "_CLIENT_SECRET", f"{client_id}-dev-secret")
    response = httpx2.post(TOKEN_URL, data={"grant_type": "client_credentials", "client_id": client_id, "client_secret": secret})
    response.raise_for_status()
    return response.json()["access_token"]


def development_values() -> list:
    """Vehicle values of the development cases, as calculated by the reference calculator."""
    development = {path.name for path in (ROOT / "test-documents" / "development").iterdir()}
    data = ROOT / "test-cases" / "data"
    cases = {case["id"]: case for case in json.loads((data / "test_set.json").read_text(encoding="utf-8"))}
    reference = json.loads((data / "service_reference.json").read_text(encoding="utf-8"))["valueEstimates"]
    return [pytest.param(cases[r["case"]]["steps"]["extraction"]["vehicle"]["registration"], r["request"], r["expected"]["value"],
                         id=r["case"]) for r in reference if r["case"] in development]


@pytest.mark.parametrize(("registration", "request_", "value"), development_values())
def test_value_matches_the_calculator(registration, request_, value):
    result = call_tool(URL, agent_token("agent-assessment"), registration=registration, km=request_["km"],
                       condition=request_["condition"], asOf=request_["asOf"])
    assert not result.is_error, result.content
    assert result.structured_content["value"] == value


@pytest.mark.parametrize(("registration", "code"), [("LJ 00-XXX", "VEHICLE_NOT_FOUND"), ("LJ 40-TBD", "REGISTRY_UNAVAILABLE")])
def test_register_errors(registration, code):
    result = call_tool(URL, agent_token("agent-assessment"), registration=registration, km=1000, condition="dobro", asOf="2026-11-16")
    assert result.is_error and code in result.content[0].text


@pytest.mark.parametrize("client_id", ["agent-intake", "agent-justification"])
def test_other_agents_are_refused(client_id):
    assert post_mcp(URL, agent_token(client_id)).status_code == 401  # the token is not meant for this server
