"""Tool oceni_vrednost against a fake Registries."""
from __future__ import annotations

import httpx2
import pytest
from conftest import BREAKDOWN, call_tool, make_token, post_mcp, with_client

VALID = {"registration": "LJ 11-TST", "km": 42300, "condition": "dobro", "asOf": "2026-11-16"}


def test_value_with_breakdown(server_url, backend_requests):
    result = call_tool(server_url, make_token(), **VALID)
    assert not result.is_error
    assert result.structured_content == BREAKDOWN
    # make, model and first registration come from the register, not from the agent
    assert backend_requests == [("LJ 11-TST", None), ("/api/v1/value-estimates", {
        "make": "Test", "model": "Avto", "firstRegistration": "2023-03-14", "km": 42300, "condition": "dobro",
        "asOf": "2026-11-16"})]


def test_owner_and_vin_are_not_returned(server_url):
    assert "SECRET" not in call_tool(server_url, make_token(), **VALID).model_dump_json()


@pytest.mark.parametrize(("registration", "code"), [
    ("LJ 00-XXX", "VEHICLE_NOT_FOUND"), ("LJ 99-XXX", "MODEL_NOT_IN_CATALOG"), ("LJ 50-XXX", "REGISTRY_UNAVAILABLE")])
def test_errors_have_distinct_codes(server_url, registration, code):
    result = call_tool(server_url, make_token(), **VALID | {"registration": registration})
    assert result.is_error
    assert code in result.content[0].text


def test_unreachable_registries(server_url_without_backend):
    result = call_tool(server_url_without_backend, make_token(), **VALID)
    assert result.is_error and "REGISTRY_UNAVAILABLE" in result.content[0].text


@pytest.mark.parametrize("change", [
    {"km": -1}, {"condition": "super"}, {"asOf": "yesterday"}, {"registration": ""}, {"registration": ".."},
    {"registration": "../customers/S-1001/claims-history"}, {"registration": "LJ 11-TST?x=1"}])
def test_invalid_input_does_not_reach_the_registries(server_url, backend_requests, change):
    assert call_tool(server_url, make_token(), **VALID | change).is_error
    assert backend_requests == []


def test_only_one_tool_is_offered(server_url):
    tools = with_client(server_url, make_token(), lambda client: client.list_tools()).tools
    assert [tool.name for tool in tools] == ["oceni_vrednost"]


def test_health_needs_no_token(server_url):
    assert httpx2.get(f"{server_url}/health/live").status_code == 200


def test_unknown_host_is_refused(server_url):
    assert post_mcp(server_url, make_token(), Host="evil.test").status_code == 421
    assert post_mcp(server_url, make_token(), Host="mcp-registries:8080").status_code != 421
