"""Shared by the run_development.py scripts of the agents: development applications through the real process.

Not part of the image. Uses the helpers of the process tests (camunda/tests), so pytest has to be installed. Only
development applications: held-out ones are refused by the submit helper.
"""
from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "camunda" / "tests"))

import applications  # noqa: E402  (camunda/tests/applications.py)
from conftest import Camunda  # noqa: E402  (camunda/tests/conftest.py)

__all__ = ["CASES", "Camunda", "DEVELOPMENT", "ROOT", "WAIT_S", "applications", "compact", "incident", "instance_of",
           "start", "task", "variable"]

DEVELOPMENT = sorted(p.name for p in (ROOT / "test-documents" / "development").iterdir() if p.is_dir())
CASES = {c["id"]: c for c in json.loads((ROOT / "test-cases/data/test_set.json").read_text(encoding="utf-8"))}
WAIT_S = 2 * 3600


def compact(value: str | None) -> str | None:
    return None if value is None else re.sub(r"[\s\-]", "", value).upper()


def start(case_id: str) -> str:
    """Submits the application; Applications starts the process."""
    status, application = applications.submit(case_id)
    if status != 201:
        raise RuntimeError(f"{case_id}: submission failed with HTTP {status}: {application}")
    return application["id"]


def instance_of(camunda: Camunda, application_id: str) -> str | None:
    _, body = camunda.call("POST", "/v2/variables/search", {
        "filter": {"name": "applicationId", "value": json.dumps(application_id)}})
    items = body.get("items", [])
    return items[0]["processInstanceKey"] if items else None


def incident(camunda: Camunda, instance: str, element: str | None = None) -> str | None:
    """Message of an incident on the element, or on any if none is given."""
    _, incidents = camunda.call("POST", "/v2/incidents/search", {
        "filter": {"processInstanceKey": instance} | ({"elementId": element} if element else {})})
    if not (items := incidents.get("items")):
        return None
    return f"INCIDENT on {items[0].get('elementId')}: {items[0].get('errorMessage', '')[:200]}"


def task(camunda: Camunda, instance: str, element: str, state: str = "COMPLETED") -> dict | None:
    """Latest instance of the element in this state."""
    _, elements = camunda.call("POST", "/v2/element-instances/search", {
        "filter": {"processInstanceKey": instance, "elementId": element}})
    found = [e for e in elements.get("items", []) if e["state"] == state]
    return max(found, key=lambda e: int(e["elementInstanceKey"]), default=None)


def variable(camunda: Camunda, instance: str, name: str):
    """A variable of the process itself; a later connector task has its own local variable "error"."""
    _, body = camunda.call("POST", "/v2/variables/search", {
        "filter": {"processInstanceKey": instance, "scopeKey": instance, "name": name}})
    items = body.get("items", [])
    return json.loads(items[0]["value"]) if items else None
