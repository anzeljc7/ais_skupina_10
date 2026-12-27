"""Smoke test for Camunda and the deployed process model. Expects `docker compose up --build -d --wait`.

    python infra/camunda/smoke_test.py

Checks that the REST API requires a token, the model `underwriting` is deployed, a submitted application starts
exactly one instance (Applications publishes application-received; a repeated message does not start a second one,
test case V32) and the instance runs through the first steps (stub workers, REST connector to Registries). Login to Operate and Tasklist goes through Keycloak: tehnik1 (role tehnik) gets access,
stranka1 does not. The test instance is cancelled at the end. Standard library only.
"""
from __future__ import annotations

import html
import http.cookiejar
import json
import os
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

BASE = os.environ.get("CAMUNDA_URL", "http://localhost:8080").rstrip("/")
APPLICATIONS_URL = os.environ.get("APPLICATIONS_URL", "http://localhost:8083").rstrip("/")
TOKEN_URL = os.environ.get("TOKEN_URL", "http://localhost:8180/realms/ais10/protocol/openid-connect/token")
CLIENT_ID = os.environ.get("CLIENT_ID", "camunda-automation")
CLIENT_SECRET = os.environ.get("CAMUNDA_AUTOMATION_CLIENT_SECRET", "automation-dev-secret")
TEST_USER_PASSWORD = os.environ.get("TEST_USER_PASSWORD", "geslo-dev")
PROCESS_ID = "underwriting"
failures = 0


def fetch_token() -> str:
    form = urllib.parse.urlencode({"grant_type": "client_credentials", "client_id": CLIENT_ID,
                                   "client_secret": CLIENT_SECRET}).encode()
    with urllib.request.urlopen(urllib.request.Request(TOKEN_URL, data=form), timeout=15) as res:
        return json.loads(res.read())["access_token"]


TOKEN = ""


def call(method: str, path: str, body: dict | None = None, token: str | None = None) -> tuple[int, dict | str]:
    headers = {"Content-Type": "application/json", "Accept": "application/json"}
    token = TOKEN if token is None else token
    if token:
        headers["Authorization"] = f"Bearer {token}"
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=15) as res:
            raw, status = res.read().decode(), res.status
    except urllib.error.HTTPError as e:
        raw, status = e.read().decode(), e.code
    try:
        return status, json.loads(raw) if raw else {}
    except json.JSONDecodeError:
        return status, raw


def search(path: str, filter_: dict) -> list[dict]:
    status, body = call("POST", path, {"filter": filter_})
    return body.get("items", []) if status == 200 and isinstance(body, dict) else []


def eventually(fn, timeout: float = 30.0):
    """Secondary storage is eventually consistent; poll until fn returns a truthy value."""
    deadline = time.monotonic() + timeout
    while True:
        result = fn()
        if result or time.monotonic() > deadline:
            return result
        time.sleep(1)


class LocalhostIsSecure(http.cookiejar.DefaultCookiePolicy):
    """Browsers send Secure cookies to http://localhost (a secure context); Python's cookiejar does not by default.
    Keycloak marks its login cookies Secure, so without this the login fails with cookie_not_found."""

    def return_ok_secure(self, cookie, request):
        return True if urllib.parse.urlparse(request.get_full_url()).hostname == "localhost" else             super().return_ok_secure(cookie, request)


def browser_login(username: str) -> dict:
    """Logs in like a browser: Camunda -> Keycloak login form -> back to Camunda. Returns /v2/authentication/me."""
    jar = http.cookiejar.CookieJar(policy=LocalhostIsSecure())
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))
    with opener.open(f"{BASE}/operate", timeout=15) as res:  # redirected to the Keycloak login page
        page = res.read().decode()
    action = re.search(r'<form[^>]*id="kc-form-login"[^>]*action="([^"]+)"', page)
    if not action:
        return {}
    form = urllib.parse.urlencode({"username": username, "password": TEST_USER_PASSWORD}).encode()
    try:
        opener.open(html.unescape(action.group(1)), data=form, timeout=15).read()
    except urllib.error.HTTPError:
        pass  # a user without access may end on an error page; /me below tells
    try:
        with opener.open(f"{BASE}/v2/authentication/me", timeout=15) as res:
            return json.loads(res.read())
    except urllib.error.HTTPError as e:
        return {"status": e.code}


def create_application() -> tuple[int, str]:
    """A minimal submission (text of the application only) to Applications, which starts the process; the external
    reference V01 tells the agent stubs which test case to answer for (camunda/stubs)."""
    boundary = f"----smoke{uuid.uuid4().hex}"
    crlf = "\r\n"
    body = (f'--{boundary}{crlf}Content-Disposition: form-data; name="externalReference"{crlf}{crlf}V01{crlf}'
            f'--{boundary}{crlf}Content-Disposition: form-data; name="vloga"{crlf}{crlf}'
            f"Smoke test: prosim za ponudbo AO.{crlf}--{boundary}--{crlf}").encode()
    req = urllib.request.Request(f"{APPLICATIONS_URL}/api/v1/applications", data=body, method="POST", headers={
        "Content-Type": f"multipart/form-data; boundary={boundary}", "Idempotency-Key": f"smoke-{uuid.uuid4().hex}"})
    try:
        with urllib.request.urlopen(req, timeout=15) as res:
            return res.status, json.loads(res.read())["id"]
    except urllib.error.HTTPError as e:
        return e.code, ""


def check(name: str, ok: bool, detail: str = "") -> None:
    global failures
    print(f"{'ok  ' if ok else 'FAIL'} {name}" + (f" ({detail})" if detail and not ok else ""))
    failures += 0 if ok else 1


def main() -> int:
    global TOKEN
    status, _ = call("GET", "/v2/topology", token="")
    check("security: REST API without a token is rejected", status == 401, str(status))

    TOKEN = fetch_token()
    status, topology = call("GET", "/v2/topology")
    check(f"cluster: topology responds to client {CLIENT_ID} (token from Keycloak)",
          status == 200 and isinstance(topology, dict) and len(topology.get("brokers", [])) > 0, str(status))

    definitions = eventually(lambda: search("/v2/process-definitions/search", {"processDefinitionId": PROCESS_ID}))
    check(f"model: process '{PROCESS_ID}' is deployed", bool(definitions))

    status, application_id = create_application()
    check("applications: submission is accepted (201)", status == 201, str(status))

    def instances() -> list[str]:
        variables = search("/v2/variables/search", {"name": "applicationId", "value": json.dumps(application_id)})
        return sorted({v["processInstanceKey"] for v in variables})

    keys = eventually(instances)
    check("start: Applications starts the process for the submission (message application-received)", bool(keys))
    # the same message again, as after a dispatcher restart or a second submission (V32)
    status, _ = call("POST", "/v2/messages/publication", {"name": "application-received", "correlationKey": application_id,
                                                          "variables": {"applicationId": application_id}})
    check("start: a repeated message application-received is accepted", status == 200, str(status))
    time.sleep(3)  # give a possible duplicate time to appear
    keys = instances()
    check("start: one instance per application, a duplicate submission is ignored", len(keys) == 1,
          f"{len(keys)} instances")

    if keys:
        key = keys[0]
        verified = eventually(lambda: search("/v2/element-instances/search",
                                             {"processInstanceKey": key, "elementId": "T_preveri", "state": "COMPLETED"}))
        check("flow: instance runs through the first steps up to the verification (stubs and REST connector)",
              bool(verified))
        status, _ = call("POST", f"/v2/process-instances/{key}/cancellation", {})
        check("cleanup: test instance is cancelled", status in (200, 204), str(status))

    me = browser_login("tehnik1")
    components = set(me.get("authorizedComponents", []))
    check("login: tehnik1 logs in through Keycloak and may use Operate and Tasklist",
          me.get("username") == "tehnik1" and bool(components & {"*", "tasklist"}) and bool(components & {"*", "operate"}),
          json.dumps(me)[:200])

    me = browser_login("stranka1")
    check("login: stranka1 (role stranka) logs in but gets no role and no access to Operate or Tasklist",
          me.get("username") == "stranka1" and not me.get("roles") and not me.get("authorizedComponents"),
          json.dumps(me)[:200])

    print()
    print("All checks passed." if failures == 0 else f"{failures} check(s) failed.")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
