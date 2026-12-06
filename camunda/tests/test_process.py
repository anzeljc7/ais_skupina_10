"""Process test: the development applications run through the deployed process from submission to outcome.

Needs the whole stack, including the stub workers (`docker compose up --build -d --wait`):

    python -m pytest -q camunda/tests/test_process.py

For each application the test plays the customer and the underwriter: it submits the application, sends the
supplements the process asks for, completes the underwriter's task with the decision recorded in the test case and
accepts the offer. Steps without an implementation are run by the stubs (camunda/stubs). The resulting flags,
route, outcome and premium are compared with the test case. Only development applications are used; the held-out
applications are for the final evaluation.
"""
from __future__ import annotations

import json
import time
import uuid
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[2]
TEST_SET = json.loads((ROOT / "test-cases" / "data" / "test_set.json").read_text(encoding="utf-8"))
# V13 (customer never answers) needs a 7-day timer; not part of this test
DEVELOPMENT = [c for c in TEST_SET if c["split"] == "razvojni" and not c["steps"]["meta"].get("customer_no_response")]
END_EVENTS = {"E_sklenjeno": "PONUDBA", "E_zavrnjena": "ZAVRNJENA_NEVELJAVNA", "E_zaprta": "ZAPRTA_NEPOPOLNA",
              "E_potekla": "PONUDBA_POTEKLA"}
TIMEOUT = 120


def variables_of(camunda, instance_key: str) -> dict:
    result = {}
    for item in camunda.search("variables", {"processInstanceKey": instance_key}):
        if item.get("isTruncated"):
            _, item = camunda.call("GET", f"/v2/variables/{item['variableKey']}")
        result[item["name"]] = json.loads(item["value"])
    return result


def review_of(case: dict) -> dict:
    technician = case["steps"]["technician"]
    corrections = technician.get("corrections", {})
    return {"decision": technician["decision"],
            "corrections": {"premiumClass": corrections.get("premium_class"), "value": corrections.get("value")},
            "comment": "procesni test"}


def run(camunda, case: dict) -> tuple[str, dict]:
    """Drives one application to its outcome; returns (outcome, process variables)."""
    application_id = f"{case['id']}-{uuid.uuid4().hex[:8]}"
    status, body = camunda.call("POST", "/v2/messages/publication", {
        "name": "application-received", "correlationKey": application_id,
        "variables": {"applicationId": application_id, "testCase": case["id"]}})
    assert status == 200, body

    instance_key, handled, reviewed = None, set(), False
    deadline = time.monotonic() + TIMEOUT
    while time.monotonic() < deadline:
        time.sleep(1)
        if instance_key is None:
            found = camunda.search("variables", {"name": "applicationId", "value": json.dumps(application_id)})
            if not found:
                continue
            instance_key = found[0]["processInstanceKey"]

        incidents = camunda.search("incidents", {"processInstanceKey": instance_key, "state": "ACTIVE"})
        assert not incidents, f"incident: {incidents[0].get('errorType')} {incidents[0].get('errorMessage')}"

        _, instance = camunda.call("GET", f"/v2/process-instances/{instance_key}")
        if instance.get("state") == "COMPLETED":
            ended = [e["elementId"] for e in camunda.search(
                "element-instances", {"processInstanceKey": instance_key, "state": "COMPLETED"})
                if e["elementId"] in END_EVENTS]
            if not ended:
                continue  # history not exported yet
            variables = variables_of(camunda, instance_key)
            outcome = END_EVENTS[ended[0]]
            if outcome == "PONUDBA" and (variables.get("review") or {}).get("decision") == "brez_kaska":
                outcome = "PONUDBA_BREZ_KASKA"
            return outcome, variables

        for element in camunda.search("element-instances", {"processInstanceKey": instance_key, "state": "ACTIVE"}):
            key, element_id = element["elementInstanceKey"], element["elementId"]
            if key in handled:
                continue
            if element_id == "R_dop":
                if reviewed:  # the underwriter asked the customer for more data: that is the outcome
                    return "CAKA_DOPOLNITEV", variables_of(camunda, instance_key)
                status, body = camunda.call("POST", "/v2/messages/publication", {
                    "name": "supplement-received", "correlationKey": application_id, "timeToLive": 60000, "variables": {}})
                assert status == 200, body
                handled.add(key)
            elif element_id == "G_odziv":  # waiting for the customer to accept the offer
                status, body = camunda.call("POST", "/v2/messages/publication", {
                    "name": "offer-accepted", "correlationKey": application_id, "timeToLive": 60000, "variables": {}})
                assert status == 200, body
                handled.add(key)
            elif element_id == "U_pregled":
                tasks = camunda.search("user-tasks", {"processInstanceKey": instance_key, "state": "CREATED"})
                if not tasks:
                    continue
                status, body = camunda.call("POST", f"/v2/user-tasks/{tasks[0]['userTaskKey']}/completion",
                                            {"variables": {"review": review_of(case)}})
                assert status in (200, 204), body
                handled.add(key)
                reviewed = True
    pytest.fail(f"{case['id']} ({application_id}) did not reach an outcome within {TIMEOUT}s")


@pytest.mark.parametrize("case", DEVELOPMENT, ids=[c["id"] for c in DEVELOPMENT])
def test_development_application(camunda, case):
    outcome, variables = run(camunda, case)
    expected = case["expected"]

    assert sorted(f["code"] for f in variables.get("flags", [])) == sorted(expected["flags"])
    assert variables.get("route") == expected["route"]
    assert outcome == expected["outcome"]
    if expected["premium"] is None:
        assert variables.get("premium") is None
    else:
        premium = variables["premium"]
        assert {k: premium[k] for k in ("mtpl", "casco", "total")} == expected["premium"]
        assert premium["tariff"] == "tarifa-v1"
