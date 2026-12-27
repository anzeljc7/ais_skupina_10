"""mcp-applications in the running stack: real tokens, Applications and documents of development cases."""
from __future__ import annotations

import importlib.util
import json
import os
from pathlib import Path

import pytest
from conftest import call, post_mcp
from test_applications import ASSESSMENT, EXTRACTION, TOOLS, blocks
from test_stack import agent_token

pytestmark = pytest.mark.stack

URL = os.environ.get("MCP_APPLICATIONS_URL", "http://localhost:8085")


def load_applications_helper():
    """camunda/tests/applications.py, the helper that submits development cases the way the portal will."""
    path = Path(__file__).resolve().parents[2] / "camunda" / "tests" / "applications.py"
    spec = importlib.util.spec_from_file_location("submit_applications", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


applications = load_applications_helper()


@pytest.fixture(scope="module")
def submitted():
    """Submits a development case once; returns its application id."""
    ids: dict[str, str] = {}

    def submit(case: str) -> str:
        if case not in ids:
            status, application = applications.submit(case)
            assert status == 201, application
            ids[case] = application["id"]
        return ids[case]
    return submit


@pytest.fixture(scope="module")
def tokens():
    return {agent: agent_token(agent) for agent in ("agent-intake", "agent-assessment", "agent-justification")}


def test_pdfs_arrive_as_text(submitted, tokens):
    result = call(URL, tokens["agent-intake"], "preberi_vlogo", {"applicationId": submitted("V01")})
    assert not result.is_error, result.content
    assert all(block.type == "text" for block in result.content)
    assert any("SIM00000000000001" in str(item) for item in blocks(result))
    assert "V01" not in result.model_dump_json()  # the case id must not reach the agent


def test_scans_arrive_as_images(submitted, tokens):
    result = call(URL, tokens["agent-intake"], "preberi_vlogo", {"applicationId": submitted("V04")})
    assert sum(block.type == "image" for block in result.content) == 2  # registration document and certificate
    assert json.loads(result.content[0].text)["missingPhotoViews"] == []


def test_photos(submitted, tokens):
    result = call(URL, tokens["agent-assessment"], "preberi_fotografije", {"applicationId": submitted("V04")})
    assert sum(block.type == "image" for block in result.content) == 5


def test_records_are_stored_once_and_logged_with_the_agent(submitted, tokens):
    application = submitted("V04")
    for agent, tool, argument, data in [("agent-intake", "zapisi_izluscene_podatke", "data", EXTRACTION),
                                        ("agent-assessment", "zapisi_oceno_vozila", "assessment", ASSESSMENT)]:
        arguments = {"applicationId": application, argument: data}
        assert call(URL, tokens[agent], tool, arguments).structured_content == {"version": 1, "changed": True}
        assert call(URL, tokens[agent], tool, arguments).structured_content == {"version": 1, "changed": False}
    for agent in ("agent-assessment", "agent-justification"):
        stored = call(URL, tokens[agent], "preberi_podatke", {"applicationId": application})
        assert stored.structured_content == {"version": 1, "data": EXTRACTION}
    events = applications.get(f"/api/v1/applications/{application}/events")["items"]
    # the process runs at the same time (the submission starts it) and adds its own events
    assert [(e["type"], e["actor"]) for e in events if e["type"].endswith("Recorded")] == [
        ("ExtractedDataRecorded", "agent-intake"), ("VehicleAssessmentRecorded", "agent-assessment")]


@pytest.mark.parametrize("tool", TOOLS)
def test_permissions_with_real_tokens(submitted, tokens, tool):
    arguments, allowed = TOOLS[tool]
    for agent in set(tokens) - allowed:
        result = call(URL, tokens[agent], tool, {"applicationId": submitted("V04")} | arguments)
        assert result.is_error and "FORBIDDEN" in result.content[0].text, agent


def test_no_token():
    assert post_mcp(URL, None).status_code == 401
