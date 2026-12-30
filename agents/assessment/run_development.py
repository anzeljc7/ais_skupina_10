"""Runs the development applications with casco through the real assessment agent and compares it with the reference.

Needs the stack with the agents: docker compose -f docker-compose.yml -f docker-compose.agents.yml up --build -d --wait
Then, from the repository root (with pytest installed, for the Camunda helper in camunda/tests):

    python agents/assessment/run_development.py            # all development applications with casco
    python agents/assessment/run_development.py V04 V21    # some of them

Each application is submitted like a customer would and goes through the whole process up to the decision table: the
intake agent reads the documents, the script answers its supplement requests with the files of the case (V14 has three
rounds), then the assessment agent reads the photos. An application passes if the agent ended without an error and every
reading, the views, the condition, the damages and the value are the ones in the reference (read only): test_set.json,
and for the value the calculator. The flags also depend on the intake agent, so they are only reported.
"""
from __future__ import annotations

import sys
import time
from datetime import date, datetime
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "common"))
sys.dont_write_bytecode = True  # nothing is written next to the calculator

from development import (CASES, DEVELOPMENT, ROOT, WAIT_S, Camunda, applications, compact, incident,  # noqa: E402
                         instance_of, start, task, variable)

sys.path.insert(0, str(ROOT / "test-cases" / "calculator"))
from underwriting.registries import Registries  # noqa: E402

CASCO = [c for c in DEVELOPMENT if CASES[c]["steps"].get("photos")]
FIELDS = ["registration", "km", "condition", "missingViews", "damages", "value"]


def reference(case_id: str) -> dict:
    case, registries = CASES[case_id], Registries()
    photos, on_date = case["steps"]["photos"], date.fromisoformat(case["application_date"])
    vehicle = registries.find_vehicle(case["steps"]["extraction"]["vehicle"]["registration"])
    value = None if vehicle is None else int(registries.estimate_value(
        vehicle["make"], vehicle["model"], date.fromisoformat(vehicle["first_registration"]), photos["km"],
        photos["condition"], on_date))
    return {"registration": compact(photos["registration"]), "km": photos["km"], "condition": photos["condition"],
            "missingViews": sorted(photos.get("missing_views", [])), "damages": len(photos["damages"]), "value": value}


def result_of(assessment: dict) -> dict:
    return {"registration": compact(assessment["readings"]["registration"]), "km": assessment["readings"]["km"],
            "condition": assessment["condition"], "missingViews": sorted(assessment["missingViews"]),
            "damages": len(assessment["damages"]), "value": assessment["value"]}


def seconds(element: dict) -> float:
    begin, end = (datetime.fromisoformat(element[key].replace("Z", "+00:00")) for key in ("startDate", "endDate"))
    return (end - begin).total_seconds()


class Run:
    """One application on its way to the decision table; plays the customer."""

    def __init__(self, case_id: str):
        self.case_id, self.application_id = case_id, start(case_id)
        self.instance: str | None = None
        self.answered: set[str] = set()  # supplement requests answered so far

    def step(self, camunda: Camunda) -> str | None:
        """None while the process runs, "" once the decision table was evaluated, otherwise what went wrong."""
        self.instance = self.instance or instance_of(camunda, self.application_id)
        if self.instance is None:
            return None
        if failure := incident(camunda, self.instance):
            return failure
        if task(camunda, self.instance, "D_pot"):
            return "" if task(camunda, self.instance, "A_ocena") else "the process did not reach the assessment (no casco?)"
        waiting = task(camunda, self.instance, "R_dop", state="ACTIVE")
        if waiting and waiting["elementInstanceKey"] not in self.answered:
            self.answered.add(waiting["elementInstanceKey"])
            if not applications.supplement(self.application_id, self.case_id, len(self.answered)):
                return ("not assessed, the intake agent did not read everything and the case has no such supplement: "
                        f"{variable(camunda, self.instance, 'missing')}")
        return None

    def check(self, camunda: Camunda) -> tuple[dict[str, bool] | None, bool, str]:
        """(field -> correct, or None without an assessment; flags as expected; lines to print)"""
        flags = sorted(f["code"] for f in variable(camunda, self.instance, "flags") or [])
        expected_flags = sorted(CASES[self.case_id]["expected"]["flags"])
        line = (f"{seconds(task(camunda, self.instance, 'A_ocena')):.0f} s, flags {flags}"
                + ("" if flags == expected_flags else f", expected {expected_flags}"))
        assessment, error = variable(camunda, self.instance, "assessment"), variable(camunda, self.instance, "error")
        if assessment is None:
            return None, flags == expected_flags, f"no assessment, error {error}; {line}"
        got, expected = result_of(assessment), reference(self.case_id)
        line += f", confidence {variable(camunda, self.instance, 'confidence')}" + (f", error {error}" if error else "")
        line += "\n       " + ", ".join(f"{field}={got[field]}" for field in FIELDS)
        line += "".join(f"\n       wrong {field}: got {got[field]!r}, expected {expected[field]!r}"
                        for field in FIELDS if got[field] != expected[field])
        line += "".join(f"\n       damage: {d['part']}: {d['type']} ({d['severity']})" for d in assessment["damages"])
        return {field: got[field] == expected[field] for field in FIELDS}, flags == expected_flags, line


def main() -> int:
    cases = sys.argv[1:] or CASCO
    if not set(cases) <= set(CASCO):
        print(f"only development applications with casco (the others have no photos): {', '.join(CASCO)}")
        return 2
    camunda = Camunda()
    runs = [Run(case) for case in cases]
    print(f"submitted {len(runs)} applications; waiting for the agents", flush=True)
    results: dict[str, tuple[dict[str, bool] | None, bool]] = {}
    begin = time.monotonic()
    while len(results) < len(runs) and time.monotonic() - begin < WAIT_S:
        for run in runs:
            if run.case_id in results or (failure := run.step(camunda)) is None:
                continue
            fields, flags, line = (None, False, failure) if failure else run.check(camunda)
            results[run.case_id] = fields, flags
            passed = fields is not None and all(fields.values())
            print(f"{run.case_id} {'ok  ' if passed else 'FAIL'} {line}", flush=True)
        time.sleep(3)
    for run in runs:
        if run.case_id not in results:
            results[run.case_id] = None, False
            print(f"{run.case_id} FAIL not finished in time")

    print("\ncorrect per field")
    for field in FIELDS:
        print(f"  {field:<14}{sum(bool(fields and fields[field]) for fields, _ in results.values())}/{len(results)}")
    print(f"  {'flags':<14}{sum(flags for _, flags in results.values())}/{len(results)}  (of the whole process)")
    passed = sum(fields is not None and all(fields.values()) for fields, _ in results.values())
    print(f"\n{passed} of {len(results)} applications assessed as in the reference")
    return 0 if passed == len(results) else 1


if __name__ == "__main__":
    sys.exit(main())
