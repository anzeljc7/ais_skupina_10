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

import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "common"))

import comparison  # noqa: E402  (agents/intake/comparison.py)
from development import (CASES, DEVELOPMENT, WAIT_S, Camunda, applications, compact, incident, instance_of,  # noqa: E402
                         start, task, variable)


def intake_state(camunda: Camunda, instance: str) -> str | None:
    """COMPLETED once the agent finished, INCIDENT if its job failed, None while it runs."""
    return incident(camunda, instance, "A_sprejem") or ("COMPLETED" if task(camunda, instance, "A_sprejem") else None)


def check(case_id: str, application_id: str, state: str, camunda: Camunda, instance: str) -> tuple[bool, str, dict | None]:
    """(passed, line to print, comparison with the reference or None if the extraction is incomplete)."""
    if state != "COMPLETED":
        return False, state, None
    # the verification may already have run and set its own error (V30: the register is unavailable)
    if (error := variable(camunda, instance, "error")) and error != "registri":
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
    started = {case: start(case) for case in cases}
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
