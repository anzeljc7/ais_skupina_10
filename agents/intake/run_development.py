"""Runs the development applications through the real intake agent and checks phase 2 of the plan.

Needs the stack with the agent: docker compose -f docker-compose.yml -f docker-compose.agents.yml up --build -d --wait
Then, from the repository root (with pytest installed, for the Camunda helper in camunda/tests):

    python agents/intake/run_development.py            # all development applications
    python agents/intake/run_development.py V01 V04    # some of them

Each application is submitted like a customer would (camunda/tests/applications.py) and the script waits until the task
A_sprejem is done. An application fails if its job failed (incident on A_sprejem), if the agent ended with an error (e.g.
the model was unavailable) or if a VIN or registration is not the one in the documents. Every field is then compared
with test-cases/data/test_set.json (read only; comparison.py); applications with an agent error are left out of the table
because their extraction is incomplete. Only development applications: held-out ones are refused by the submit helper.
"""
from __future__ import annotations

import json
import re
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "camunda" / "tests"))

import comparison  # noqa: E402  (agents/intake/comparison.py)
import applications  # noqa: E402  (camunda/tests/applications.py)
from conftest import Camunda  # noqa: E402  (camunda/tests/conftest.py)

DEVELOPMENT = sorted(p.name for p in (ROOT / "test-documents" / "development").iterdir() if p.is_dir())
CASES = {c["id"]: c for c in json.loads((ROOT / "test-cases/data/test_set.json").read_text(encoding="utf-8"))}
WAIT_S = 2 * 3600


def compact(value: str | None) -> str | None:
    return None if value is None else re.sub(r"[\s\-]", "", value).upper()


def start(camunda: Camunda, case_id: str) -> str:
    status, application = applications.submit(case_id)
    if status != 201:
        raise RuntimeError(f"{case_id}: submission failed with HTTP {status}: {application}")
    status, body = camunda.call("POST", "/v2/messages/publication", {
        "name": "application-received", "correlationKey": application["id"],
        "variables": {"applicationId": application["id"], "testCase": case_id}})
    if status != 200:
        raise RuntimeError(f"{case_id}: process not started: HTTP {status} {body}")
    return application["id"]


def instance_of(camunda: Camunda, application_id: str) -> str | None:
    _, body = camunda.call("POST", "/v2/variables/search", {
        "filter": {"name": "applicationId", "value": json.dumps(application_id)}})
    items = body.get("items", [])
    return items[0]["processInstanceKey"] if items else None


def intake_state(camunda: Camunda, instance: str) -> str | None:
    """COMPLETED once the agent finished, INCIDENT if its job failed, None while it runs."""
    _, incidents = camunda.call("POST", "/v2/incidents/search", {
        "filter": {"processInstanceKey": instance, "elementId": "A_sprejem"}})
    if incidents.get("items"):
        return "INCIDENT: " + incidents["items"][0].get("errorMessage", "")[:200]
    _, elements = camunda.call("POST", "/v2/element-instances/search", {
        "filter": {"processInstanceKey": instance, "elementId": "A_sprejem"}})
    return "COMPLETED" if any(e["state"] == "COMPLETED" for e in elements.get("items", [])) else None


def variable(camunda: Camunda, instance: str, name: str):
    """A variable of the process itself; a later connector task has its own local variable "error"."""
    _, body = camunda.call("POST", "/v2/variables/search", {
        "filter": {"processInstanceKey": instance, "scopeKey": instance, "name": name}})
    items = body.get("items", [])
    return json.loads(items[0]["value"]) if items else None


def check(case_id: str, application_id: str, state: str, camunda: Camunda, instance: str) -> tuple[bool, str, dict | None]:
    """(passed, line to print, comparison with the reference or None if the extraction is incomplete)."""
    if state != "COMPLETED":
        return False, state, None
    if error := variable(camunda, instance, "error"):
        return False, f"agent error {error}", None
    data = applications.get(f"/api/v1/applications/{application_id}/extraction")["data"]
    reference = CASES[case_id]["steps"]["extraction"]
    vehicle, expected = data.get("vehicle") or {}, reference["vehicle"]
    invented = [field for field in ("vin", "registration")
                if vehicle.get(field) is not None and compact(vehicle[field]) != compact(expected[field])]
    letter = (applications.case_folder(case_id) / "submission" / "vloga.txt").read_text(encoding="utf-8")
    compared = comparison.compare(data, reference, letter)
    line = f"confidence={data.get('confidence')} missing={data.get('missing', [])}"
    if invented:
        line = f"INVENTED {', '.join(invented)}; {line}"
    for field, (result, got, wanted) in compared.items():
        if result in (comparison.EMPTY, comparison.WRONG):
            line += f"\n       {result} {field}: got {got!r}, expected {wanted!r}"
    return not invented, line, compared


def main() -> int:
    cases = sys.argv[1:] or DEVELOPMENT
    if not set(cases) <= set(DEVELOPMENT):
        print(f"only development applications: {', '.join(DEVELOPMENT)}")
        return 2
    camunda = Camunda()
    started = {case: start(camunda, case) for case in cases}
    print(f"submitted {len(started)} applications; waiting for the intake agent", flush=True)
    results: dict[str, tuple[bool, str, dict | None]] = {}
    instances: dict[str, str] = {}
    begin = time.monotonic()
    while len(results) < len(started) and time.monotonic() - begin < WAIT_S:
        for case, application_id in started.items():
            if case in results:
                continue
            instance = instances.get(case) or instance_of(camunda, application_id)
            if instance is None:
                continue
            instances[case] = instance
            if (state := intake_state(camunda, instance)) is not None:
                results[case] = check(case, application_id, state, camunda, instance)
                ok, line, _ = results[case]
                print(f"{case} {'ok  ' if ok else 'FAIL'} {time.monotonic() - begin:6.0f} s  {line}", flush=True)
        time.sleep(5)
    for case in started:
        if case not in results:
            results[case] = (False, "not finished in time", None)
            print(f"{case} FAIL not finished in time")
    compared = [c for _, _, c in results.values() if c is not None]
    print(f"\ncomparison with test_set.json, {len(compared)} of {len(results)} applications")
    print(comparison.table(compared) + "\n")
    passed = sum(ok for ok, _, _ in results.values())
    print(f"{passed} of {len(results)} applications: agent finished without an error and invented no VIN or "
          f"registration")
    return 0 if passed == len(results) else 1


if __name__ == "__main__":
    sys.exit(main())
