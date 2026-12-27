"""The customer's whole path through the gateway (http://localhost:8090), the way the portal goes: login (Keycloak),
live events on the SignalR hub, submission, the offer and its PDF, acceptance, the policy and its PDF, the messages.
Test case V04 (automatic route to the offer). Its text asks for AO + kasko, but the customer chooses AO only in the
form: the process prices the cover chosen in the portal, so the offer is AO only (the premium of the test case's AO part).

The agent stubs find a test case by the application's external reference, which a customer's submission does not have;
the test names the case in the process variable testCase, which the stubs read first (camunda/stubs). If a stub
takes the job before the variable is set, its incident is resolved and the job runs again. Needs the whole stack
(docker compose up --build -d --wait) and test-documents/development/V04 (read only).
"""
from __future__ import annotations

import json
import time
import uuid

import pytest

import applications
import portal

CASE = "V04"
CUSTOMER = "stranka1"
TIMEOUT = 180


class Instance:
    """The process instance of the customer's application, found by applicationId."""

    def __init__(self, camunda, application_id: str):
        self.camunda, self.application_id, self.key = camunda, application_id, None

    def tend(self) -> None:
        """Names the test case for the stubs once the instance exists; resolves an incident of a stub that took its
        job before that. Any other incident fails the test."""
        if self.key is None:
            found = self.camunda.search("variables", {"name": "applicationId", "value": json.dumps(self.application_id)})
            if not found:
                return
            self.key = found[0]["processInstanceKey"]
            status, body = self.camunda.call("PUT", f"/v2/element-instances/{self.key}/variables",
                                             {"variables": {"testCase": CASE}})
            assert status in (200, 204), f"testCase variable: HTTP {status} {body}"
        for incident in self.camunda.search("incidents", {"processInstanceKey": self.key, "state": "ACTIVE"}):
            message = incident.get("errorMessage") or ""
            assert "no test case" in message, f"incident: {incident.get('errorType')} {message}"
            status, body = self.camunda.call("PATCH", f"/v2/jobs/{incident['jobKey']}", {"changeset": {"retries": 1}})
            assert status in (200, 204), f"job retries: HTTP {status} {body}"
            status, body = self.camunda.call("POST", f"/v2/incidents/{incident['incidentKey']}/resolution", {})
            assert status in (200, 204, 404), f"incident resolution: HTTP {status} {body}"

    def state(self) -> str | None:
        if self.key is None:
            return None
        _, instance = self.camunda.call("GET", f"/v2/process-instances/{self.key}")
        return instance.get("state")

    def cancel(self) -> None:
        if self.key and self.state() == "ACTIVE":
            self.camunda.call("POST", f"/v2/process-instances/{self.key}/cancellation", {})


def until(condition, instance: Instance, what: str):
    """Polls condition() (while tending the instance) until it returns something truthy."""
    deadline = time.monotonic() + TIMEOUT
    while time.monotonic() < deadline:
        instance.tend()
        result = condition()
        if result:
            return result
        time.sleep(1)
    pytest.fail(f"{what} did not happen within {TIMEOUT}s")


def expected_mtpl() -> str:
    case = next(c for c in json.loads((applications.ROOT / "test-cases" / "data" / "test_set.json").read_text(encoding="utf-8"))
                if c["id"] == CASE)
    assert case["steps"]["extraction"]["insurance"]["type"] == "AO+KASKO"  # what the text asks for
    return case["expected"]["premium"]["mtpl"]


def submission() -> tuple[bytes, str]:
    """The case's submission folder; in the form the customer chooses AO only."""
    files = applications.files_of(applications.case_folder(CASE) / "submission")
    return applications.multipart(files, {"insuranceType": "AO", "deductible": "0"})


def test_gateway_passes_only_customer_routes():
    assert portal.call("GET", "/api/v1/me/applications").status == 401
    assert portal.call("POST", "/hubs/customer/negotiate?negotiateVersion=1").status == 401
    internal = portal.call("GET", "/api/v1/applications")
    assert internal.status == 404 and internal.headers["Content-Type"].startswith("application/problem+json")


def test_customer_gets_offer_and_policy_through_the_gateway(camunda):
    token = portal.login(CUSTOMER)
    hub = portal.Hub(token)
    instance = None
    try:
        body, content_type = submission()
        submitted = portal.call("POST", "/api/v1/me/applications", token, body,
                                {"Content-Type": content_type, "Idempotency-Key": f"journey-{uuid.uuid4().hex}"})
        assert submitted.status == 201, f"submission: HTTP {submitted.status} {submitted.body[:300]!r}"
        application = submitted.json()
        application_id = application["id"]
        assert submitted.headers["Location"] == f"/api/v1/me/applications/{application_id}"
        assert application["status"] == "ODDANA" and len(application["documents"]) == 8
        instance = Instance(camunda, application_id)
        mine = lambda e: e["applicationId"] == application_id  # noqa: E731

        # the process runs to the offer; the customer sees its steps live
        offer = until(lambda: hub.wait("OfferReady", mine), instance, "OfferReady")["offer"]
        mtpl = expected_mtpl()
        assert {k: offer[k] for k in ("mtpl", "casco", "total")} == {"mtpl": mtpl, "casco": "0.00", "total": mtpl}
        # podatki and vozilo follow the agents' records (through MCP); the stubs record none, so only the case file shows
        steps = [e["progress"] for name, e in hub.events if name == "ApplicationUpdated" and mine(e)]
        assert steps[:1] == ["spis"], steps
        assert hub.wait("MessageReceived", lambda m: mine(m) and m["kind"] == "offer", timeout=10)

        current = portal.call("GET", f"/api/v1/me/applications/{application_id}", token).json()
        assert current["status"] == "PONUDBA" and current["offer"]["number"] == offer["number"]
        assert current["insuranceType"] == "AO"
        assert current["vehicle"]["registration"] == "LJ 14-TAD"
        document = portal.call("GET", f"/api/v1/me/applications/{application_id}/offer/document", token)
        assert document.status == 200 and document.body.startswith(b"%PDF")
        assert f"ponudba-{offer['number']}.pdf" in document.headers["Content-Disposition"]

        # the customer accepts; the process issues the policy
        accepted = portal.send_json("POST", f"/api/v1/me/applications/{application_id}/offer/acceptance", token,
                                    {"offerNumber": offer["number"], "termsAccepted": True})
        assert accepted.status == 204, f"acceptance: HTTP {accepted.status} {accepted.body[:300]!r}"
        policy = until(lambda: hub.wait("PolicyIssued", mine), instance, "PolicyIssued")["policy"]
        assert hub.wait("MessageReceived", lambda m: mine(m) and m["kind"] == "policy", timeout=10)

        current = portal.call("GET", f"/api/v1/me/applications/{application_id}", token).json()
        assert current["status"] == "SKLENJENO" and current["policy"]["number"] == policy["number"]
        document = portal.call("GET", f"/api/v1/me/applications/{application_id}/policy/document", token)
        assert document.status == 200 and document.body.startswith(b"%PDF")
        assert policy["fileName"] in document.headers["Content-Disposition"]
        listed = portal.call("GET", "/api/v1/me/applications", token).json()["items"]
        assert any(a["id"] == application_id and a["status"] == "SKLENJENO" for a in listed)

        # the messages: newest first, marked read
        messages = [m for m in portal.call("GET", "/api/v1/me/messages", token).json()["items"] if mine(m)]
        assert [m["kind"] for m in messages] == ["policy", "offer"] and not any(m["read"] for m in messages)
        assert portal.call("POST", f"/api/v1/me/messages/{messages[1]['id']}/read", token).status == 204
        read = {m["id"]: m["read"] for m in portal.call("GET", "/api/v1/me/messages", token).json()["items"]}
        assert read[messages[1]["id"]] and not read[messages[0]["id"]]

        until(lambda: instance.state() == "COMPLETED", instance, "end of the process")
    finally:
        hub.close()
        if instance:
            instance.cancel()
