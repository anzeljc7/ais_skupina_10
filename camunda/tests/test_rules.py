"""DMN tables `flags` and `route` (camunda/underwriting-rules.dmn) against the Python calculator, on all test cases.

Evaluated by the real engine in the running Camunda (`docker compose up --build -d --wait`):

    python -m pytest -q camunda/tests

Inputs are built the way the process will have them:
- `verification` is the response of Registries.Api for the case, as exported in test-cases/data/service_reference.json
  (absent when the registry is unavailable, V30);
- `assessment`, `confidence`, `error`, `missing`, `supplementRound` come from the calculator's facts, i.e. what the
  agents and the process counters will provide.
Expected flags and route come from the calculator (underwriting.rules), which is only read here, never changed.
"""
from __future__ import annotations

import json
import os
import sys
import urllib.error
import urllib.parse
import urllib.request
from decimal import Decimal
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "test-cases" / "calculator"))
from underwriting.registries import Registries  # noqa: E402
from underwriting.rules import RULES_VERSION, determine_facts, determine_flags, determine_route  # noqa: E402

CAMUNDA_URL = os.environ.get("CAMUNDA_URL", "http://localhost:8080").rstrip("/")
TOKEN_URL = os.environ.get("TOKEN_URL", "http://localhost:8180/realms/ais10/protocol/openid-connect/token")
CLIENT_ID = os.environ.get("CLIENT_ID", "camunda-automation")
CLIENT_SECRET = os.environ.get("CAMUNDA_AUTOMATION_CLIENT_SECRET", "automation-dev-secret")
DATA = ROOT / "test-cases" / "data"
TEST_SET = json.loads((DATA / "test_set.json").read_text(encoding="utf-8"))
VERIFICATIONS = {v["case"]: v["expected"] for v in
                 json.loads((DATA / "service_reference.json").read_text(encoding="utf-8"))["verifications"]}
REGISTRIES = Registries()

# V13: the customer never answers, the application is closed before the rules are evaluated
EVALUATED = [c for c in TEST_SET if not c["steps"].get("meta", {}).get("customer_no_response")]


def _number(value):
    return float(value) if isinstance(value, Decimal) else value


def process_variables(case: dict, facts: dict) -> dict:
    variables: dict = {
        "application": {"insurance": {"type": case["steps"]["extraction"]["insurance"]["type"]}},
        "verification": VERIFICATIONS.get(case["id"]) if facts["registries_available"] else None,
        "assessment": None,
        "confidence": facts["confidence"],
        "error": facts["error"],
        "missing": facts["missing"],
        "supplementRound": facts["supplement_rounds"],
    }
    if facts["valuation_available"]:
        variables["assessment"] = {
            "photoRegistrationMatch": facts["photo_registration_match"],
            "kmDeviation": facts["km_deviation"],
            "damages": facts["damages"],
            "missingViews": facts["missing_views"],
            "value": _number(facts.get("value")),
        }
    return variables


@pytest.fixture(scope="module")
def token() -> str:
    """The REST API of Camunda requires a token: client credentials of camunda-automation from Keycloak."""
    form = urllib.parse.urlencode({"grant_type": "client_credentials", "client_id": CLIENT_ID,
                                   "client_secret": CLIENT_SECRET}).encode()
    try:
        with urllib.request.urlopen(urllib.request.Request(TOKEN_URL, data=form), timeout=15) as response:
            return json.loads(response.read())["access_token"]
    except urllib.error.URLError as e:
        pytest.fail(f"Keycloak not reachable at {TOKEN_URL} ({e}); run docker compose up --build -d --wait")


def evaluate(decision_id: str, variables: dict, token: str) -> dict:
    body = json.dumps({"decisionDefinitionId": decision_id, "variables": variables}).encode()
    request = urllib.request.Request(f"{CAMUNDA_URL}/v2/decision-definitions/evaluation", data=body, method="POST",
                                     headers={"Content-Type": "application/json", "Authorization": f"Bearer {token}"})
    try:
        with urllib.request.urlopen(request, timeout=15) as response:
            return json.loads(response.read())
    except urllib.error.URLError as e:
        pytest.fail(f"Camunda not reachable at {CAMUNDA_URL} ({e}); run docker compose up --build -d --wait")


def test_every_case_with_registry_data_has_an_exported_verification():
    for case in EVALUATED:
        if determine_facts(case, REGISTRIES)["registries_available"]:
            assert case["id"] in VERIFICATIONS, case["id"]


@pytest.mark.parametrize("case", EVALUATED, ids=[c["id"] for c in EVALUATED])
def test_dmn_matches_calculator(case, token):
    facts = determine_facts(case, REGISTRIES)
    expected_flags = determine_flags(facts)
    expected_route = determine_route(expected_flags)

    result = evaluate("route", process_variables(case, facts), token)
    output = json.loads(result["output"]) if isinstance(result["output"], str) else result["output"]

    assert sorted(f["code"] for f in output["flags"]) == sorted(expected_flags)
    assert output["route"] == expected_route
    assert output["rulesVersion"] == RULES_VERSION
    # and the calculator itself agrees with the test case
    assert sorted(expected_flags) == sorted(case["expected"]["flags"])
    assert expected_route == case["expected"]["route"]


def test_every_flag_is_covered_by_the_test_set():
    produced = {code for case in EVALUATED for code in determine_flags(determine_facts(case, REGISTRIES))}
    assert len(produced) == 15, sorted(produced)
