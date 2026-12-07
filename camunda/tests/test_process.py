"""Process test: applications run through the deployed process from submission to outcome.

Needs the whole stack, including the stub workers (`docker compose up --build -d --wait`):

    python -m pytest -q camunda/tests/test_process.py

For each application the test plays the customer and the underwriter: it submits the application, sends the
supplements the process asks for, completes the underwriter's task with the decision recorded in the test case and
accepts the offer. Steps without an implementation are run by the stubs (camunda/stubs). The resulting flags,
route, outcome and premium are compared with the test case.

Only development applications are used; the held-out applications are for the final evaluation. Paths that no
development application takes (rejection, supplement requested by the underwriter) are tested by giving a
development application a different underwriter decision. Timers (7 days without an answer, 24 hours without a
decision, 30 days for the offer) are fired by moving the engine clock (`PUT /v2/clock`), which is reset after each
test. Moving the clock is meant for local and CI environments only.
"""
from __future__ import annotations

import json
import time
import uuid
from datetime import timedelta
from pathlib import Path

import pytest

import applications

ROOT = Path(__file__).resolve().parents[2]
TEST_SET = {c["id"]: c for c in json.loads((ROOT / "test-cases" / "data" / "test_set.json").read_text(encoding="utf-8"))}
DEVELOPMENT = [c for c in TEST_SET.values() if c["split"] == "razvojni"]
END_EVENTS = {"E_sklenjeno": "PONUDBA", "E_zavrnjena": "ZAVRNJENA_NEVELJAVNA", "E_zaprta": "ZAPRTA_NEPOPOLNA",
              "E_potekla": "PONUDBA_POTEKLA"}
SUPPLEMENT_TIMEOUT, DECISION_TIMEOUT, OFFER_VALIDITY = timedelta(days=7), timedelta(hours=24), timedelta(days=30)
TIMEOUT = 120


@pytest.fixture(autouse=True)
def real_clock(camunda):
    """Every test starts and ends with the engine clock back on system time."""
    camunda.call("POST", "/v2/clock/reset", {})
    yield
    camunda.call("POST", "/v2/clock/reset", {})


def move_clock(camunda, by: timedelta) -> None:
    """Pins the engine clock `by` (plus a minute) after now, so timers due by then fire."""
    target = time.time() + by.total_seconds() + 60
    status, body = camunda.call("PUT", "/v2/clock", {"timestamp": int(target * 1000)})
    assert status == 204, f"clock: HTTP {status} {body}"


def variables_of(camunda, instance_key: str) -> dict:
    result = {}
    for item in camunda.search("variables", {"processInstanceKey": instance_key}):
        if item.get("isTruncated"):
            _, item = camunda.call("GET", f"/v2/variables/{item['variableKey']}")
        result[item["name"]] = json.loads(item["value"])
    return result


def completed_elements(camunda, instance_key: str) -> set[str]:
    return {e["elementId"] for e in camunda.search("element-instances",
                                                   {"processInstanceKey": instance_key, "state": "COMPLETED"})}


def review_of(case: dict) -> dict:
    technician = case["steps"]["technician"]
    corrections = technician.get("corrections", {})
    return {"decision": technician["decision"],
            "corrections": {"premiumClass": corrections.get("premium_class"), "value": corrections.get("value")},
            "comment": "procesni test"}


class Run:
    """Drives one application through the process; plays the customer and the underwriter."""

    def __init__(self, camunda, case: dict, review: dict | None = None, wait_for_decision: bool = False,
                 let_offer_expire: bool = False, customer_answers: bool = True):
        self.camunda, self.case = camunda, case
        self.review = review or (review_of(case) if case["steps"].get("technician") else None)
        self.no_answer = not customer_answers
        self.wait_for_decision, self.let_offer_expire = wait_for_decision, let_offer_expire
        self.application_id: str | None = None  # given by Applications on submission
        self.instance_key: str | None = None
        self.documents = 0  # documents uploaded to Applications
        self.supplement_rounds = 0  # supplement rounds with documents

    def submit(self, idempotency_key: str | None = None) -> None:
        """The customer submits the case's documents to Applications (step before the process starts)."""
        status, application = applications.submit(self.case["id"], idempotency_key)
        assert status in (200, 201), f"submission: HTTP {status} {application}"
        self.application_id = application["id"]
        self.documents = len(application["documents"])

    def publish(self, name: str, variables: dict | None = None) -> None:
        status, body = self.camunda.call("POST", "/v2/messages/publication", {
            "name": name, "correlationKey": self.application_id, "timeToLive": 60000, "variables": variables or {}})
        assert status == 200, body

    def outcome(self) -> tuple[str, dict]:
        """Returns (outcome, process variables)."""
        if self.application_id is None:
            self.submit()
        self.publish("application-received", {"applicationId": self.application_id, "testCase": self.case["id"]})
        handled, reviewed, alerted = set(), False, False
        deadline = time.monotonic() + TIMEOUT
        while time.monotonic() < deadline:
            time.sleep(1)
            if self.instance_key is None:
                found = self.camunda.search("variables", {"name": "applicationId",
                                                          "value": json.dumps(self.application_id)})
                if not found:
                    continue
                self.instance_key = found[0]["processInstanceKey"]
            key = self.instance_key

            incidents = self.camunda.search("incidents", {"processInstanceKey": key, "state": "ACTIVE"})
            assert not incidents, f"incident: {incidents[0].get('errorType')} {incidents[0].get('errorMessage')}"

            _, instance = self.camunda.call("GET", f"/v2/process-instances/{key}")
            if instance.get("state") == "COMPLETED":
                ended = [e for e in completed_elements(self.camunda, key) if e in END_EVENTS]
                if not ended:
                    continue  # history not exported yet
                variables = variables_of(self.camunda, key)
                outcome = END_EVENTS[ended[0]]
                if outcome == "PONUDBA" and (variables.get("review") or {}).get("decision") == "brez_kaska":
                    outcome = "PONUDBA_BREZ_KASKA"
                return outcome, variables

            for element in self.camunda.search("element-instances", {"processInstanceKey": key, "state": "ACTIVE"}):
                element_key, element_id = element["elementInstanceKey"], element["elementId"]
                if element_key in handled:
                    continue
                if element_id == "R_dop":
                    if reviewed:  # the underwriter asked the customer for more data: that is the outcome
                        return "CAKA_DOPOLNITEV", variables_of(self.camunda, key)
                    if self.no_answer:
                        move_clock(self.camunda, SUPPLEMENT_TIMEOUT)
                    else:
                        # the customer uploads the next supplement folder of the case, if it has one, and answers
                        sent = applications.supplement(self.application_id, self.case["id"],
                                                       self.supplement_rounds + 1)
                        if sent:
                            self.documents += sent
                            self.supplement_rounds += 1
                        self.publish("supplement-received")
                    handled.add(element_key)
                elif element_id == "G_odziv":  # the offer waits for the customer
                    if self.let_offer_expire:
                        move_clock(self.camunda, OFFER_VALIDITY)
                    else:
                        self.publish("offer-accepted")
                    handled.add(element_key)
                elif element_id == "U_pregled":
                    if self.wait_for_decision and not alerted:
                        move_clock(self.camunda, DECISION_TIMEOUT)
                        alerted = True
                        continue
                    if self.wait_for_decision and "E_vodja" not in completed_elements(self.camunda, key):
                        continue  # the manager alert has not run yet
                    tasks = self.camunda.search("user-tasks", {"processInstanceKey": key, "state": "CREATED"})
                    if not tasks:
                        continue
                    status, body = self.camunda.call("POST", f"/v2/user-tasks/{tasks[0]['userTaskKey']}/completion",
                                                     {"variables": {"review": self.review}})
                    assert status in (200, 204), body
                    handled.add(element_key)
                    reviewed = True
        pytest.fail(f"{self.case['id']} ({self.application_id}) did not reach an outcome within {TIMEOUT}s")

    def cancel(self) -> None:
        if self.instance_key:
            self.camunda.call("POST", f"/v2/process-instances/{self.instance_key}/cancellation", {})


def assert_matches_test_case(case: dict, outcome: str, variables: dict) -> None:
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


def assert_application_file(run: Run) -> None:
    """Applications holds the case file the process opened: all uploaded documents and the events in order."""
    application = applications.get(f"/api/v1/applications/{run.application_id}")
    events = applications.get(f"/api/v1/applications/{run.application_id}/events")["items"]
    assert application["status"] == "V_OBRAVNAVI"
    assert application["externalReference"] == run.case["id"]
    assert len(application["documents"]) == run.documents
    assert [e["type"] for e in events] == (["ApplicationSubmitted", "CaseFileCreated"]
                                           + ["SupplementReceived"] * run.supplement_rounds)
    assert events[1]["actor"] == "camunda"


@pytest.mark.parametrize("case", DEVELOPMENT, ids=[c["id"] for c in DEVELOPMENT])
def test_development_application(camunda, case):
    """All 12 development applications, with their real documents in Applications."""
    run = Run(camunda, case)
    outcome, variables = run.outcome()
    assert_matches_test_case(case, outcome, variables)
    assert_application_file(run)
    assert variables["caseFile"]["status"] == "V_OBRAVNAVI"


def test_duplicate_submission_creates_one_application_and_one_instance(camunda):
    """Path of held-out V32 (submitted twice), on development application V01."""
    key = f"V01-dup-{uuid.uuid4().hex}"
    first_status, first = applications.submit("V01", key)
    second_status, second = applications.submit("V01", key)
    assert (first_status, second_status) == (201, 200)
    assert first["id"] == second["id"]

    run = Run(camunda, TEST_SET["V01"])
    run.application_id = first["id"]
    run.publish("application-received", {"applicationId": run.application_id, "testCase": "V01"})
    run.publish("application-received", {"applicationId": run.application_id, "testCase": "V01"})
    time.sleep(5)
    instances = {v["processInstanceKey"] for v in camunda.search(
        "variables", {"name": "applicationId", "value": json.dumps(run.application_id)})}
    events = applications.get(f"/api/v1/applications/{run.application_id}/events")["items"]
    for key_ in instances:
        camunda.call("POST", f"/v2/process-instances/{key_}/cancellation", {})
    assert len(instances) == 1
    assert [e["type"] for e in events].count("ApplicationSubmitted") == 1


def test_application_closes_when_the_customer_does_not_answer_in_7_days(camunda):
    """Path of held-out V13, on development application V09 (asked for a supplement): closed as incomplete."""
    run = Run(camunda, TEST_SET["V09"], customer_answers=False)
    outcome, variables = run.outcome()
    done = completed_elements(camunda, run.instance_key)
    assert outcome == "ZAPRTA_NEPOPOLNA"
    assert "S_dop" in done and "T_preveri" not in done
    assert variables.get("premium") is None


def test_underwriter_rejects_invalid_application(camunda):
    """Path of held-out V16, on development application V15: rejection notice, no premium, no policy."""
    run = Run(camunda, TEST_SET["V15"], review={"decision": "zavrni_neveljavno", "corrections": {},
                                                "comment": "procesni test: zavrnitev"})
    outcome, variables = run.outcome()
    done = completed_elements(camunda, run.instance_key)
    assert outcome == "ZAVRNJENA_NEVELJAVNA"
    assert "S_zavrni" in done and "T_premija" not in done and "T_polica" not in done
    assert variables.get("premium") is None


def test_underwriter_requests_supplement(camunda):
    """Path of held-out V17 and V20, on development application V15: back to the customer, one more round."""
    run = Run(camunda, TEST_SET["V15"], review={"decision": "zahtevaj_dopolnitev", "corrections": {},
                                                "comment": "procesni test: dopolnitev"})
    try:
        outcome, variables = run.outcome()
        assert outcome == "CAKA_DOPOLNITEV"
        assert variables.get("supplementRound") == 1
        assert "S_dop" in completed_elements(camunda, run.instance_key)
        assert variables.get("premium") is None
    finally:
        run.cancel()  # the instance waits for the customer


def test_manager_is_alerted_after_24_hours_without_a_decision(camunda):
    """The alert does not interrupt the task: the underwriter decides afterwards and the offer goes out."""
    case = TEST_SET["V15"]
    run = Run(camunda, case, wait_for_decision=True)
    outcome, variables = run.outcome()
    assert "E_vodja" in completed_elements(camunda, run.instance_key)
    assert_matches_test_case(case, outcome, variables)


def test_offer_expires_after_30_days(camunda):
    """The customer does not accept the offer: no policy is issued."""
    run = Run(camunda, TEST_SET["V01"], let_offer_expire=True)
    outcome, variables = run.outcome()
    done = completed_elements(camunda, run.instance_key)
    assert outcome == "PONUDBA_POTEKLA"
    assert "T_polica" not in done and "E_sklenjeno" not in done
    assert variables["premium"]["total"] == TEST_SET["V01"]["expected"]["premium"]["total"]
