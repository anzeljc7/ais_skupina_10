"""Stand-in workers for process steps that have no implementation yet (agents and services still to be built).

They let the process run end to end on the test applications. Agent stubs return what the test case says the
agent should extract or assess (test-cases/data/test_set.json, looked up by applicationId = test case id); the
vehicle value comes from Registries, the way the real assessment agent will get it through its tool. Service
stubs complete their job without side effects. Each stub is replaced by the real agent or service later; the job
types are the contract (camunda/README.md).

Jobs are activated and completed through the Camunda REST API (/v2) with a Keycloak token. Standard library only.
"""
from __future__ import annotations

import json
import logging
import os
import time
import urllib.error
import urllib.parse
import urllib.request

CAMUNDA_URL = os.environ.get("CAMUNDA_URL", "http://camunda:8080").rstrip("/")
REGISTRIES_URL = os.environ.get("REGISTRIES_URL", "http://registries:8080").rstrip("/")
TOKEN_URL = os.environ.get("TOKEN_URL", "http://keycloak:8080/realms/ais10/protocol/openid-connect/token")
CLIENT_ID = os.environ.get("CLIENT_ID", "camunda-automation")
CLIENT_SECRET = os.environ.get("CLIENT_SECRET", "automation-dev-secret")
TEST_SET = os.environ.get("TEST_SET", "/data/test_set.json")
WORKER = "stubs"

logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(message)s")
log = logging.getLogger("stubs")

with open(TEST_SET, encoding="utf-8") as f:
    CASES = {case["id"]: case for case in json.load(f)}

_token: dict = {"value": "", "expires": 0.0}


def token() -> str:
    if time.time() > _token["expires"] - 30:
        form = urllib.parse.urlencode({"grant_type": "client_credentials", "client_id": CLIENT_ID,
                                       "client_secret": CLIENT_SECRET}).encode()
        with urllib.request.urlopen(urllib.request.Request(TOKEN_URL, data=form), timeout=10) as res:
            body = json.loads(res.read())
        _token.update(value=body["access_token"], expires=time.time() + body.get("expires_in", 60))
    return _token["value"]


def http(method: str, url: str, body: dict | None = None, auth: bool = False) -> tuple[int, dict]:
    headers = {"Content-Type": "application/json", "Accept": "application/json"}
    if auth:
        headers["Authorization"] = f"Bearer {token()}"
    data = None if body is None else json.dumps(body).encode()
    request = urllib.request.Request(url, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(request, timeout=30) as res:
            raw, status = res.read(), res.status
    except urllib.error.HTTPError as e:
        raw, status = e.read(), e.code
    return status, (json.loads(raw) if raw else {})


# --- agent stubs --------------------------------------------------------------------------------------------

def case_of(variables: dict) -> dict:
    """Test case by `testCase`, set by whoever submits a test application (camunda/tests/applications.py).
    The applicationId is the id Applications gave the submission, so it cannot name the test case."""
    case_id = variables.get("testCase") or variables.get("applicationId", "")
    case = CASES.get(case_id)
    if case is None:
        raise ValueError(f"no test case {case_id!r}")
    return case


def agent_intake(variables: dict) -> dict:
    """Agent za sprejem: structured application and missing data. Before the case's last supplement round the
    application is still incomplete, so the process asks the customer for a supplement."""
    case = case_of(variables)
    e, meta = case["steps"]["extraction"], case["steps"].get("meta", {})
    c, v, ins, cert = e["customer"], e["vehicle"], e["insurance"], e.get("certificate")
    application = {
        "applicationDate": case["application_date"],
        "customer": {"id": c["id"], "name": c.get("name"), "birthDate": c["birth_date"], "licenseDate": c["license_date"]},
        "vehicle": {"registration": v["registration"], "vin": v["vin"], "make": v.get("make"), "model": v.get("model"),
                    "firstRegistration": v["first_registration"], "powerKw": v["power_kw"], "km": v.get("km")},
        "insurance": {"type": ins["type"], "deductible": ins.get("deductible")},
        "certificate": None if cert is None else {"premiumClass": cert["premium_class"],
                                                  "claims5Years": cert["claims_5_years"], "foreign": cert.get("foreign", False)},
    }
    round_ = variables.get("supplementRound") or 0
    missing = e.get("missing", [])
    if round_ < meta.get("supplement_rounds", 0):
        missing = missing or ["simulirana manjkajoča priloga"]
    confidence = {k: val for k, val in meta.get("confidence", {}).items() if k != "valuation"}
    # registry and assessment failures come from those steps; any other error is the intake agent's (e.g. budget)
    error = meta.get("error") if meta.get("error") not in (None, "registri", "ocena") else None
    return {"application": application, "missing": missing, "confidence": min(confidence.values(), default=1.0),
            "error": error}


def agent_vehicle_assessment(variables: dict) -> dict:
    """Agent za oceno vozila: photo readings from the test case, value from the catalog in Registries."""
    case = case_of(variables)
    meta, photos, application = case["steps"].get("meta", {}), case["steps"].get("photos"), variables["application"]
    if meta.get("error") == "ocena":
        return {"assessment": None, "error": "ocena"}
    if photos is None:
        return {"assessment": None}
    value = None
    status, vehicle = http("GET", f"{REGISTRIES_URL}/api/v1/vehicles/{urllib.parse.quote(application['vehicle']['registration'])}")
    if status == 200:
        status, estimate = http("POST", f"{REGISTRIES_URL}/api/v1/value-estimates", {
            "make": vehicle["make"], "model": vehicle["model"], "firstRegistration": vehicle["firstRegistration"],
            "km": photos["km"], "condition": photos["condition"], "asOf": application["applicationDate"]})
        if status != 200:
            raise RuntimeError(f"value estimate failed with HTTP {status}: {estimate}")
        value = estimate["value"]
    km_application = application["vehicle"]["km"]
    confidence = min(variables.get("confidence") or 1.0, meta.get("confidence", {}).get("valuation", 1.0))
    return {"assessment": {
        "photoRegistrationMatch": photos["registration"] == application["vehicle"]["registration"],
        "kmDeviation": abs(photos["km"] - km_application) / km_application,
        "damages": photos.get("damages", []),
        "missingViews": photos.get("missing_views", []),
        "condition": photos.get("condition"),
        "value": value,
    }, "confidence": confidence}


def agent_offer_justification(variables: dict) -> dict:
    return {"justification": "Ponudba je pripravljena po tarifi in pravilih zavarovalnice (nadomestno besedilo)."}


# --- service stubs ------------------------------------------------------------------------------------------

def create_offer(variables: dict) -> dict:
    return {"offer": {"premium": variables.get("premium"), "rulesVersion": variables.get("rulesVersion"),
                      "justification": variables.get("justification")}}


def no_output(variables: dict) -> dict:
    return {}


HANDLERS = {
    "agent-intake": agent_intake,
    "request-supplement": no_output,
    "agent-vehicle-assessment": agent_vehicle_assessment,
    "agent-offer-justification": agent_offer_justification,
    "create-offer": create_offer,
    "send-offer": no_output,
    "issue-policy": no_output,
    "send-policy": no_output,
    "notify-rejection": no_output,
    "notify-manager": no_output,
}


def job_types() -> list[str]:
    """STUB_JOB_TYPES (comma separated) limits the stubs to these job types, so a real agent can take over the rest
    (docker-compose.agents.yml); unset means all of them."""
    configured = [t.strip() for t in os.environ.get("STUB_JOB_TYPES", "").split(",") if t.strip()]
    unknown = [t for t in configured if t not in HANDLERS]
    if unknown:
        raise SystemExit(f"STUB_JOB_TYPES names job types without a stub: {', '.join(unknown)}")
    return configured or list(HANDLERS)


def work_once(job_type: str) -> int:
    status, body = http("POST", f"{CAMUNDA_URL}/v2/jobs/activation", {
        # short request timeout: the default long poll (10 s) would make one idle job type block all others
        "type": job_type, "worker": WORKER, "timeout": 30000, "maxJobsToActivate": 20, "requestTimeout": 100},
        auth=True)
    if status != 200:
        log.warning("activation of %s failed: HTTP %s %s", job_type, status, body)
        return 0
    for job in body.get("jobs", []):
        key, variables = job["jobKey"], job.get("variables", {})
        try:
            result = HANDLERS[job_type](variables)
            status, answer = http("POST", f"{CAMUNDA_URL}/v2/jobs/{key}/completion", {"variables": result}, auth=True)
            log.info("%s %s -> completed (HTTP %s)", job_type, variables.get("applicationId"), status)
        except Exception as e:  # noqa: BLE001 - every stub failure becomes an incident in Operate
            http("POST", f"{CAMUNDA_URL}/v2/jobs/{key}/failure", {"retries": 0, "errorMessage": str(e)}, auth=True)
            log.error("%s %s -> failed: %s", job_type, variables.get("applicationId"), e)
    return len(body.get("jobs", []))


def main() -> None:
    types = job_types()
    log.info("stub workers for %s; %d test cases loaded", ", ".join(types), len(CASES))
    while True:
        try:
            if sum(work_once(t) for t in types) == 0:
                time.sleep(0.5)
        except (urllib.error.URLError, OSError) as e:
            log.warning("camunda or keycloak not reachable: %s", e)
            time.sleep(3)


if __name__ == "__main__":
    main()
