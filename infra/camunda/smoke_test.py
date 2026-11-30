"""Smoke test for Camunda and the deployed process model. Expects `docker compose up --build -d --wait`.

    python infra/camunda/smoke_test.py

Checks that the cluster is up, the model `underwriting` is deployed, a submitted application starts exactly one
instance (a second submission with the same applicationId does not, test case V32) and the instance waits at the
first task. The test instance is cancelled at the end. Standard library only.
"""
from __future__ import annotations

import json
import os
import sys
import time
import urllib.error
import urllib.request
import uuid

BASE = os.environ.get("CAMUNDA_URL", "http://localhost:8080").rstrip("/")
PROCESS_ID = "underwriting"
failures = 0


def call(method: str, path: str, body: dict | None = None) -> tuple[int, dict | str]:
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method,
                                 headers={"Content-Type": "application/json", "Accept": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=15) as res:
            raw = res.read().decode()
            status = res.status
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


def check(name: str, ok: bool, detail: str = "") -> None:
    global failures
    print(f"{'ok  ' if ok else 'FAIL'} {name}" + (f" ({detail})" if detail and not ok else ""))
    failures += 0 if ok else 1


def main() -> int:
    status, topology = call("GET", "/v2/topology")
    check("cluster: topology responds with at least one broker",
          status == 200 and isinstance(topology, dict) and len(topology.get("brokers", [])) > 0, str(status))

    definitions = eventually(lambda: search("/v2/process-definitions/search", {"processDefinitionId": PROCESS_ID}))
    check(f"model: process '{PROCESS_ID}' is deployed", bool(definitions))

    application_id = f"SMOKE-{uuid.uuid4().hex[:8]}"
    message = {"name": "application-received", "correlationKey": application_id,
               "variables": {"applicationId": application_id}}
    status, _ = call("POST", "/v2/messages/publication", message)
    check("start: message application-received is accepted", status == 200, str(status))
    call("POST", "/v2/messages/publication", message)  # same application submitted twice (V32)

    def instances() -> list[str]:
        variables = search("/v2/variables/search", {"name": "applicationId", "value": json.dumps(application_id)})
        return sorted({v["processInstanceKey"] for v in variables})

    keys = eventually(instances)
    time.sleep(3)  # give a possible duplicate time to appear
    keys = instances()
    check("start: one instance per application, a duplicate submission is ignored", len(keys) == 1, f"{len(keys)} instances")

    if keys:
        key = keys[0]
        waiting = eventually(lambda: search("/v2/element-instances/search",
                                            {"processInstanceKey": key, "elementId": "T_spis", "state": "ACTIVE"}))
        check("flow: instance waits at the first task (T_spis, job type create-application)", bool(waiting))
        status, _ = call("POST", f"/v2/process-instances/{key}/cancellation", {})
        check("cleanup: test instance is cancelled", status in (200, 204), str(status))

    for app in ("operate", "tasklist"):
        status, _ = call("GET", f"/{app}")
        check(f"ui: /{app} responds", status in (200, 302), str(status))

    print()
    print("All checks passed." if failures == 0 else f"{failures} check(s) failed.")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
