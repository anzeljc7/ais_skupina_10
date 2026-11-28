"""Facts, flags and handling route. Reference implementation of the DMN tables (oracle for tests)."""
from __future__ import annotations

from datetime import date

from .registries import Registries
from .tariff import STARTING_CLASS, full_years, is_young_driver

RULES_VERSION = "pravila-v1"
CLAIMS_3_YEARS_THRESHOLD = 3
VALUE_THRESHOLD = 40_000
CASCO_AGE_THRESHOLD = 10
KM_DEVIATION_THRESHOLD = 0.10
CONFIDENCE_THRESHOLD = 0.80
MAX_SUPPLEMENT_ROUNDS = 3

# flag descriptions stay in Slovenian: they are shown to the underwriter
FLAGS = {
    "N1": "vozila ni v registru ali se VIN ne ujema",
    "N2": "vlagatelj ni lastnik niti vpisani uporabnik vozila",
    "N3": "potrdilo o škodnem dogajanju se ne ujema z evidenco",
    "N4": "moč motorja ali datum prve registracije se ne ujemata z registrom",
    "N5": "registrska oznaka na fotografiji ni enaka oznaki v vlogi",
    "N6": "odčitani kilometri odstopajo od navedenih za več kot 10 %",
    "T1": "tri ali več škod v zadnjih treh letih",
    "T2": "vrednost vozila nad 40.000 EUR",
    "T3": "na fotografijah je zaznana poškodba",
    "T4": "vozilo je starejše od 10 let",
    "T5": "tuje potrdilo ali potrdilo brez zapisa v evidenci",
    "Z1": "zanesljivost agenta pod 0,80 ali neveljavna oblika ključnega polja",
    "Z2": "fotografije so nezadostne",
    "S1": "agent ali orodje ni uspelo",
    "D1": "vloga po treh krogih dopolnitev ni popolna",
}


def determine_facts(case: dict, registries: Registries) -> dict:
    """Deterministic comparisons over agent outputs and registries. No judgement."""
    s = case["steps"]
    application, photos, meta = s["extraction"], s.get("photos"), s.get("meta", {})
    on_date = date.fromisoformat(case["application_date"])
    casco = application["insurance"]["type"] == "AO+KASKO"
    error = meta.get("error")
    f: dict = {"casco": casco, "error": error,
               "supplement_rounds": meta.get("supplement_rounds", 0), "missing": application.get("missing", []),
               "confidence": min(meta.get("confidence", {"all": 1.0}).values())}
    customer = application["customer"]
    f["young_driver"] = is_young_driver(date.fromisoformat(customer["birth_date"]),
                                        date.fromisoformat(customer["license_date"]), on_date)
    f["registries_available"] = error != "registri"
    if f["registries_available"]:
        v = registries.find_vehicle(application["vehicle"]["registration"])
        f["vehicle_in_register"] = v is not None
        if v:
            f["vin_match"] = v["vin"] == application["vehicle"]["vin"]
            f["applicant_eligible"] = customer["id"] in (v["owner"], v.get("user"))
            f["technical_match"] = (v["power_kw"] == application["vehicle"]["power_kw"]
                                    and v["first_registration"] == application["vehicle"]["first_registration"])
            f["vehicle"] = v
            f["vehicle_age"] = full_years(date.fromisoformat(v["first_registration"]), on_date)
        ch = registries.claims_history(customer["id"], on_date)
        f["claims_history"] = ch
        f["premium_class"] = ch["premium_class"] if ch["exists"] else STARTING_CLASS
        cert = application.get("certificate")
        f["certificate_submitted"] = cert is not None
        f["certificate_foreign_or_unrecorded"] = bool(cert) and (cert.get("foreign", False) or not ch["exists"])
        f["certificate_match"] = (not cert or cert.get("foreign", False) or not ch["exists"]
                                  or (cert["premium_class"] == ch["premium_class"]
                                      and cert["claims_5_years"] == ch["claims_5"]))
    f["valuation_available"] = casco and photos is not None and error != "ocena"
    if f["valuation_available"]:
        f["photo_registration_match"] = photos["registration"] == application["vehicle"]["registration"]
        km_application = application["vehicle"]["km"]
        f["km_deviation"] = abs(photos["km"] - km_application) / km_application
        f["damages"] = photos["damages"]
        f["missing_views"] = photos.get("missing_views", [])
        if f.get("vehicle"):
            v = f["vehicle"]
            f["value"] = registries.estimate_value(v["make"], v["model"], date.fromisoformat(v["first_registration"]),
                                                   photos["km"], photos["condition"], on_date)
    return f


def determine_flags(f: dict) -> list[str]:
    """DMN table "Flags" (hit policy COLLECT): every row adds one flag."""
    flags: list[str] = []
    if f["registries_available"]:
        in_register = f["vehicle_in_register"]
        if not in_register or not f["vin_match"]:
            flags.append("N1")
        if in_register and not f["applicant_eligible"]:
            flags.append("N2")
        if not f["certificate_match"]:
            flags.append("N3")
        if in_register and not f["technical_match"]:
            flags.append("N4")
    if f["valuation_available"]:
        if not f["photo_registration_match"]:
            flags.append("N5")
        if f["km_deviation"] > KM_DEVIATION_THRESHOLD:
            flags.append("N6")
    if f["registries_available"] and f["claims_history"]["claims_3"] >= CLAIMS_3_YEARS_THRESHOLD:
        flags.append("T1")
    if f["valuation_available"]:
        if f.get("value") is not None and f["value"] > VALUE_THRESHOLD:
            flags.append("T2")
        if f["damages"]:
            flags.append("T3")
    if f["casco"] and f.get("vehicle_age", 0) > CASCO_AGE_THRESHOLD:
        flags.append("T4")
    if f["registries_available"] and f["certificate_foreign_or_unrecorded"]:
        flags.append("T5")
    if f["confidence"] < CONFIDENCE_THRESHOLD:
        flags.append("Z1")
    if f["valuation_available"] and f["missing_views"]:
        flags.append("Z2")
    if f["error"]:
        flags.append("S1")
    if f["supplement_rounds"] >= MAX_SUPPLEMENT_ROUNDS and f["missing"]:
        flags.append("D1")
    return flags


def determine_route(flags: list[str]) -> str:
    """DMN table "Route" (hit policy FIRST): any flag means underwriter review."""
    return "PREGLED" if flags else "SAMODEJNO"
