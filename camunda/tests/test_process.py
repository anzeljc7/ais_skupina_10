"""Process test: applications run through the deployed process from submission to outcome.

Needs the whole stack, including the stub workers (`docker compose up --build -d --wait`):

    python -m pytest -q camunda/tests/test_process.py

For each application the test plays the customer and the underwriter: it submits the application to Applications
(which starts the process), uploads the supplements the process asks for, completes the underwriter's task with the
decision recorded in the test case and accepts the offer through Offers. The agents are stubs (camunda/stubs); the
services' steps are REST connectors. The resulting flags, route, outcome and premium are compared with the test case,
and Applications, Offers and Policies must hold what the customer sees: status, event log, offer and policy.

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
from contextlib import contextmanager
from datetime import timedelta
from pathlib import Path

import pytest

import applications

ROOT = Path(__file__).resolve().parents[2]
TEST_SET = {c["id"]: c for c in json.loads((ROOT / "test-cases" / "data" / "test_set.json").read_text(encoding="utf-8"))}
DEVELOPMENT = [c for c in TEST_SET.values() if c["split"] == "razvojni"]
END_EVENTS = {"E_sklenjeno": "PONUDBA", "E_zavrnjena": "ZAVRNJENA_NEVELJAVNA", "E_zaprta": "ZAPRTA_NEPOPOLNA",
              "E_potekla": "PONUDBA_POTEKLA"}
# outcome -> (status in Applications, events after the case file and the supplement rounds)
APPLICATION_FILE = {
    "PONUDBA": ("SKLENJENO", ["OfferSent", "OfferAccepted", "PolicyIssued"]),
    "PONUDBA_BREZ_KASKA": ("SKLENJENO", ["OfferSent", "OfferAccepted", "PolicyIssued"]),
    "ZAVRNJENA_NEVELJAVNA": ("ZAVRNJENA", ["ApplicationRejected"]),
    "ZAPRTA_NEPOPOLNA": ("ZAPRTA", ["SupplementRequested", "ApplicationClosed"]),
    "PONUDBA_POTEKLA": ("POTEKLA", ["OfferSent", "OfferExpired"]),
    "CAKA_DOPOLNITEV": ("CAKA_DOPOLNITEV", ["SupplementRequested"]),
}
# the offer is valid through its 30th day (Slovenian time, Offers); its timer fires at the start of the next day
SUPPLEMENT_TIMEOUT, DECISION_TIMEOUT, OFFER_VALIDITY = timedelta(days=7), timedelta(hours=24), timedelta(days=31)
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
                 let_offer_expire: bool = False, customer_answers: bool = True, new_customer: bool = False):
        self.camunda, self.case = camunda, case
        self.review = review or (review_of(case) if case["steps"].get("technician") else None)
        self.no_answer = not customer_answers
        self.new_customer = new_customer
        self.wait_for_decision, self.let_offer_expire = wait_for_decision, let_offer_expire
        self.application_id: str | None = None  # given by Applications on submission
        self.instance_key: str | None = None
        self.documents = 0  # documents uploaded to Applications
        self.supplement_rounds = 0  # supplement rounds with documents

    def submit(self, idempotency_key: str | None = None) -> None:
        """The customer submits the case's documents to Applications (step before the process starts)."""
        status, application = applications.submit(self.case["id"], idempotency_key, new_customer=self.new_customer)
        assert status in (200, 201), f"submission: HTTP {status} {application}"
        self.application_id = application["id"]
        self.documents = len(application["documents"])

    def outcome(self) -> tuple[str, dict]:
        """Returns (outcome, process variables). Applications starts the process after the submission."""
        if self.application_id is None:
            self.submit()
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
                        # the customer uploads the next supplement folder of the case; Applications continues the process
                        sent = applications.supplement(self.application_id, self.case["id"],
                                                       self.supplement_rounds + 1)
                        assert sent, f"{self.case['id']}: no folder supplement_{self.supplement_rounds + 1}"
                        self.documents += sent
                        self.supplement_rounds += 1
                    handled.add(element_key)
                elif element_id == "G_odziv":  # the offer waits for the customer
                    if self.let_offer_expire:
                        move_clock(self.camunda, OFFER_VALIDITY)
                    else:
                        number = variables_of(self.camunda, key)["offer"]["number"]
                        assert applications.accept_offer(number) == 204, f"acceptance of {number}"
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


def assert_application_file(run: Run, outcome: str) -> list[dict]:
    """Applications holds what the customer sees: all uploaded documents, the status of the outcome and the event log
    in order (each milestone of the process once). Returns the events."""
    application = applications.get(f"/api/v1/applications/{run.application_id}")
    events = applications.get(f"/api/v1/applications/{run.application_id}/events")["items"]
    status, last = APPLICATION_FILE[outcome]
    assert application["status"] == status
    assert application["externalReference"] == run.case["id"]
    assert len(application["documents"]) == run.documents
    assert [e["type"] for e in events if e["type"] != "ReviewOverdue"] == (
        ["ApplicationSubmitted", "CaseFileCreated"] + ["SupplementRequested", "SupplementReceived"] * run.supplement_rounds + last)
    # milestones come from the process; supplements from the customer, the acceptance from Offers
    assert {e["actor"] for e in events[1:] if e["type"] not in ("SupplementReceived", "OfferAccepted")} == {"camunda"}
    return events


def assert_offer_and_policy(variables: dict) -> None:
    """Offers holds the accepted offer with the premium of the process; Policies the policy issued for it."""
    offer = applications.get(f"/api/v1/offers/{variables['offer']['number']}", applications.OFFERS_URL)
    policy = applications.get(f"/api/v1/policies/{variables['policy']['number']}", applications.POLICIES_URL)
    assert offer["status"] == "SPREJETA"
    assert {k: offer[k] for k in ("mtpl", "casco", "total")} == {k: variables["premium"][k] for k in ("mtpl", "casco", "total")}
    assert (policy["offerNumber"], policy["total"]) == (offer["number"], offer["total"])


def assert_review_documents(camunda, run: Run, variables: dict) -> None:
    """The underwriter's form shows every document of the application, supplements included: Camunda holds a copy of
    each with the file name (without it the form shows no preview) and the content from Applications."""
    documents = applications.get(f"/api/v1/applications/{run.application_id}")["documents"]
    copies = variables["reviewDocuments"]
    assert [(c["kind"], c["view"], c["round"], c["document"]["metadata"]["fileName"]) for c in copies] == [
        (d["kind"], d["view"], d["round"], d["fileName"]) for d in documents]
    # contentHash of the local document store is the SHA-256 of the content
    assert [(c["document"]["contentHash"], c["document"]["metadata"]["contentType"].split(";")[0]) for c in copies] == [
        (d["sha256"], d["mediaType"].split(";")[0]) for d in documents]


@pytest.mark.parametrize("case", DEVELOPMENT, ids=[c["id"] for c in DEVELOPMENT])
def test_development_application(camunda, case):
    """All 12 development applications, with their real documents in Applications."""
    run = Run(camunda, case)
    outcome, variables = run.outcome()
    assert_matches_test_case(case, outcome, variables)
    assert_application_file(run, outcome)
    assert variables["caseFile"]["status"] == "V_OBRAVNAVI"
    assert variables["application"]["customer"]["id"] == case["steps"]["extraction"]["customer"]["id"]
    assert variables["application"]["applicationDate"] == case["application_date"]
    assert_offer_and_policy(variables)
    if case["expected"]["route"] == "PREGLED":
        assert_review_documents(camunda, run, variables)


def test_duplicate_submission_creates_one_application_and_one_instance(camunda):
    """Path of held-out V32 (submitted twice), on development application V01."""
    key = f"V01-dup-{uuid.uuid4().hex}"
    first_status, first = applications.submit("V01", key)
    second_status, second = applications.submit("V01", key)
    assert (first_status, second_status) == (201, 200)
    assert first["id"] == second["id"]

    def instances() -> set[str]:
        return {v["processInstanceKey"] for v in camunda.search(
            "variables", {"name": "applicationId", "value": json.dumps(first["id"])})}

    deadline = time.monotonic() + 30
    while not instances() and time.monotonic() < deadline:
        time.sleep(1)
    time.sleep(5)  # a second start would show by now
    started = instances()
    events = applications.get(f"/api/v1/applications/{first['id']}/events")["items"]
    for key_ in started:
        camunda.call("POST", f"/v2/process-instances/{key_}/cancellation", {})
    assert len(started) == 1
    assert [e["type"] for e in events].count("ApplicationSubmitted") == 1


def test_application_closes_when_the_customer_does_not_answer_in_7_days(camunda):
    """Path of held-out V13, on development application V09 (asked for a supplement): closed as incomplete."""
    run = Run(camunda, TEST_SET["V09"], customer_answers=False)
    outcome, variables = run.outcome()
    done = completed_elements(camunda, run.instance_key)
    assert outcome == "ZAPRTA_NEPOPOLNA"
    assert "S_dop" in done and "T_preveri" not in done
    assert variables.get("premium") is None
    assert_application_file(run, outcome)


def test_underwriter_rejects_invalid_application(camunda):
    """Path of held-out V16, on development application V15: rejection notice, no premium, no policy."""
    run = Run(camunda, TEST_SET["V15"], review={"decision": "zavrni_neveljavno", "corrections": {},
                                                "comment": "procesni test: zavrnitev"})
    outcome, variables = run.outcome()
    done = completed_elements(camunda, run.instance_key)
    assert outcome == "ZAVRNJENA_NEVELJAVNA"
    assert "S_zavrni" in done and "T_premija" not in done and "T_polica" not in done
    assert variables.get("premium") is None
    assert_application_file(run, outcome)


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
        events = assert_application_file(run, outcome)
        # the customer is told that the underwriter asks, with the underwriter's comment
        assert events[-1]["payload"]["requestedBy"] == "tehnik"
        assert "procesni test: dopolnitev" in events[-1]["payload"]["message"]
    finally:
        run.cancel()  # the instance waits for the customer


def test_new_customer_without_a_number_is_reviewed(camunda):
    """A customer who registered in the portal has no number at the insurer, so nobody can tell whether the vehicle is
    theirs: flag N2. The stub returns the number of test case V01, so this also shows that the number the process uses
    comes from Applications, not from the agent."""
    run = Run(camunda, TEST_SET["V01"], new_customer=True, review={"decision": "zavrni_neveljavno", "corrections": {},
                                                                 "comment": "procesni test: nova stranka"})
    outcome, variables = run.outcome()
    assert variables["application"]["customer"]["id"] == "brez številke"
    assert "N2" in [f["code"] for f in variables["flags"]]
    assert variables["route"] == "PREGLED"
    assert outcome == "ZAVRNJENA_NEVELJAVNA"


@contextmanager
def started_at(camunda, element_id: str, variables: dict):
    """An instance that starts in the middle of the process, with an application that Applications does not know;
    cancelled at the end. Gives its key once the underwriter has the task."""
    _, found = camunda.call("POST", "/v2/process-definitions/search",
                            {"filter": {"processDefinitionId": "underwriting", "isLatestVersion": True}})
    status, instance = camunda.call("POST", "/v2/process-instances", {
        "processDefinitionKey": found["items"][0]["processDefinitionKey"],
        "startInstructions": [{"elementId": element_id}],
        "variables": {"applicationId": str(uuid.uuid4())} | variables})
    assert status == 200, instance
    key = instance["processInstanceKey"]
    try:
        deadline = time.monotonic() + 60
        tasks: list[dict] = []
        while not tasks and time.monotonic() < deadline:
            time.sleep(1)
            tasks = camunda.search("user-tasks", {"processInstanceKey": key, "state": "CREATED"})
        assert not camunda.search("incidents", {"processInstanceKey": key})
        assert [task["elementId"] for task in tasks] == ["U_pregled"]
        yield key
    finally:
        camunda.call("POST", f"/v2/process-instances/{key}/cancellation", {})


@pytest.mark.parametrize("error, missing, rounds, flags", [
    ("model_sprejem", [], None, ["S1"]),  # the model failed: nothing was extracted
    (None, ["vehicle.vin", "customer.birthDate"], 3, ["D1"]),  # still incomplete after three rounds
    (None, [], None, ["S1"]),  # incomplete without a reason: never the automatic route
])
def test_incomplete_application_is_reviewed_without_the_verification(camunda, error, missing, rounds, flags):
    """Registries refuses incomplete data (400); the application goes to the underwriter instead of stopping as an
    incident. The form then does not offer the confirmation, because the premium cannot be calculated."""
    application = {"applicationDate": "2026-11-16", "customer": {"id": "S-1001"}, "vehicle": None, "insurance": None,
                   "certificate": None}
    with started_at(camunda, "T_preveri", {
            "application": application, "caseFile": {"cover": {"type": "AO", "deductible": None}}, "missing": missing,
            "confidence": 1, "error": error, "supplementRound": rounds}) as key:
        variables = variables_of(camunda, key)
        assert "B_nepopolno" in completed_elements(camunda, key)
        assert [f["code"] for f in variables["flags"]] == flags
        assert variables["verification"] is None
        assert variables["missingForPremium"] == ["datum rojstva", "datum vozniškega izpita", "moč motorja"]


def test_review_opens_without_documents_when_they_are_not_available(camunda):
    """The underwriter gets the task even if the documents cannot be copied, after three attempts: the document list of
    an application that Applications does not know is a 404."""
    with started_at(camunda, "P_dokumenti", {}) as key:
        assert "B_dokumenti" in completed_elements(camunda, key)
        assert variables_of(camunda, key)["reviewDocuments"] == []


def test_manager_is_alerted_after_24_hours_without_a_decision(camunda):
    """The alert does not interrupt the task: the underwriter decides afterwards and the offer goes out."""
    case = TEST_SET["V15"]
    run = Run(camunda, case, wait_for_decision=True)
    outcome, variables = run.outcome()
    assert "E_vodja" in completed_elements(camunda, run.instance_key)
    assert_matches_test_case(case, outcome, variables)
    events = assert_application_file(run, outcome)
    assert [e["type"] for e in events].count("ReviewOverdue") == 1


def test_offer_expires_after_30_days(camunda):
    """The customer does not accept the offer: no policy is issued."""
    run = Run(camunda, TEST_SET["V01"], let_offer_expire=True)
    outcome, variables = run.outcome()
    done = completed_elements(camunda, run.instance_key)
    assert outcome == "PONUDBA_POTEKLA"
    assert "T_polica" not in done and "E_sklenjeno" not in done
    assert variables["premium"]["total"] == TEST_SET["V01"]["expected"]["premium"]["total"]
    assert_application_file(run, outcome)
