"""Exports reference cases for the .NET services (Registries, Premium) from the expected results calculator.

data/service_reference.json holds requests in REST API shape together with the expected responses.
xUnit tests read it and check that the services give the same result as the calculator for the same input.

    python export_reference.py           # writes the file
    python export_reference.py --check   # exits with 1 when the file is out of date
"""
from __future__ import annotations

import json
import sys
from datetime import date
from pathlib import Path

from underwriting.pipeline import process
from underwriting.registries import Registries
from underwriting.rules import determine_facts
from underwriting.tariff import STARTING_CLASS

DATA_DIR = Path(__file__).resolve().parent.parent / "data"
TARGET = DATA_DIR / "service_reference.json"


def _claims_history(ch: dict) -> dict:
    return {"exists": ch["exists"], "premiumClass": ch["premium_class"],
            "claims3Years": ch["claims_3"], "claims5Years": ch["claims_5"]}


def _verification_request(case: dict) -> dict:
    a = case["steps"]["extraction"]
    cert = a.get("certificate")
    return {"applicationDate": case["application_date"],
            "customer": {"id": a["customer"]["id"]},
            "vehicle": {"registration": a["vehicle"]["registration"], "vin": a["vehicle"]["vin"],
                        "powerKw": a["vehicle"]["power_kw"], "firstRegistration": a["vehicle"]["first_registration"]},
            "certificate": None if cert is None else {"premiumClass": cert["premium_class"],
                                                      "claims5Years": cert["claims_5_years"],
                                                      "foreign": cert.get("foreign", False)}}


def _verification_response(f: dict) -> dict:
    return {"vehicleInRegister": f["vehicle_in_register"],
            "vinMatch": f.get("vin_match"),
            "applicantEligible": f.get("applicant_eligible"),
            "technicalMatch": f.get("technical_match"),
            "vehicleAge": f.get("vehicle_age"),
            "claimsHistory": _claims_history(f["claims_history"]),
            "premiumClass": f["premium_class"],
            "certificateSubmitted": f["certificate_submitted"],
            "certificateForeignOrUnrecorded": f["certificate_foreign_or_unrecorded"],
            "certificateMatch": f["certificate_match"]}


def _premium_request(case: dict, f: dict, outcome: str) -> dict:
    """The same input pipeline.py gives the tariff, as a REST request (dates instead of derived factors)."""
    s = case["steps"]
    application, technician = s["extraction"], s.get("technician") or {}
    corrections = technician.get("corrections", {})
    vehicle = f.get("vehicle") or application["vehicle"]
    casco = f["casco"] and outcome != "PONUDBA_BREZ_KASKA"
    return {"calculationDate": case["application_date"],
            "driver": {"birthDate": application["customer"]["birth_date"],
                       "licenseDate": application["customer"]["license_date"]},
            "vehicle": {"powerKw": corrections.get("power_kw", vehicle["power_kw"]),
                        "firstRegistration": vehicle["first_registration"]},
            "premiumClass": corrections.get("premium_class", f.get("premium_class", STARTING_CLASS)),
            "casco": {"sumInsured": int(corrections.get("value", f.get("value"))),
                      "deductible": application["insurance"]["deductible"]} if casco else None}


def build() -> dict:
    registries = Registries()
    test_set = json.loads((DATA_DIR / "test_set.json").read_text(encoding="utf-8"))
    ref: dict = {"source": "test-cases/calculator (export_reference.py)", "claimsHistory": [],
                 "valueEstimates": [], "verifications": [], "premiums": []}
    for c in test_set:
        if c["steps"].get("meta", {}).get("customer_no_response"):
            continue
        on_date = date.fromisoformat(c["application_date"])
        application, photos = c["steps"]["extraction"], c["steps"].get("photos")
        f = determine_facts(c, registries)
        cid = application["customer"]["id"]
        ref["claimsHistory"].append({"case": c["id"], "customerId": cid, "asOf": c["application_date"],
                                     "expected": _claims_history(registries.claims_history(cid, on_date))})
        if f["registries_available"]:
            ref["verifications"].append({"case": c["id"], "request": _verification_request(c),
                                         "expected": _verification_response(f)})
        if f.get("value") is not None:
            v = f["vehicle"]
            ref["valueEstimates"].append({"case": c["id"], "request": {
                "make": v["make"], "model": v["model"], "firstRegistration": v["first_registration"],
                "km": photos["km"], "condition": photos["condition"], "asOf": c["application_date"]},
                "expected": {"value": int(f["value"])}})
        r = process(c, registries)
        if r["premium"] is not None:
            expected = {k: r["premium"][k] for k in ("mtpl", "casco", "total")}
            assert expected == c["expected"]["premium"], c["id"]
            ref["premiums"].append({"case": c["id"], "outcome": r["outcome"],
                                    "request": _premium_request(c, f, r["outcome"]),
                                    "expected": expected | {"tariff": r["tariff"]}})
    return ref


def text() -> str:
    return json.dumps(build(), ensure_ascii=False, indent=1) + "\n"


if __name__ == "__main__":
    new = text()
    if "--check" in sys.argv:
        ok = TARGET.exists() and TARGET.read_text(encoding="utf-8") == new
        print("reference is up to date" if ok else "reference is OUT OF DATE: run python export_reference.py")
        sys.exit(0 if ok else 1)
    TARGET.write_text(new, encoding="utf-8", newline="\n")
    print({k: len(v) for k, v in json.loads(new).items() if isinstance(v, list)})
