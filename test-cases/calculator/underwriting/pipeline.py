"""Deterministic flow of one application: facts -> flags -> route -> (underwriter decision) -> premium."""
from __future__ import annotations

from decimal import Decimal

from .registries import Registries
from .rules import RULES_VERSION, determine_facts, determine_flags, determine_route
from .tariff import TARIFF_VERSION, calculate_premium


def _premium(case: dict, f: dict, casco: bool, corrections: dict) -> dict:
    application = case["steps"]["extraction"]
    vehicle = f.get("vehicle") or application["vehicle"]
    value = corrections.get("value", f.get("value"))
    p = calculate_premium(
        power_kw=corrections.get("power_kw", vehicle["power_kw"]),
        premium_class=corrections.get("premium_class", f.get("premium_class", 14)),
        young_driver=f["young_driver"], casco=casco,
        vehicle_value=Decimal(str(value)) if casco else None,
        vehicle_age=f.get("vehicle_age") if casco else None,
        deductible=application["insurance"].get("deductible") if casco else None)
    return p.to_dict()


def process(case: dict, registries: Registries) -> dict:
    """Returns flags, route, final outcome and premium for one test case."""
    result = {"id": case["id"], "rules": RULES_VERSION, "tariff": TARIFF_VERSION}
    if case["steps"].get("meta", {}).get("customer_no_response"):
        return result | {"flags": [], "route": "DOPOLNITEV", "outcome": "ZAPRTA_NEPOPOLNA", "premium": None}
    f = determine_facts(case, registries)
    flags = determine_flags(f)
    route = determine_route(flags)
    result |= {"flags": flags, "route": route}
    casco = f["casco"]
    if route == "SAMODEJNO":
        return result | {"outcome": "PONUDBA", "premium": _premium(case, f, casco, {})}
    technician = case["steps"]["technician"]  # the human decision is part of the test case
    decision, corrections = technician["decision"], technician.get("corrections", {})
    if decision == "potrdi":
        return result | {"outcome": "PONUDBA", "premium": _premium(case, f, casco, corrections)}
    if decision == "brez_kaska":
        return result | {"outcome": "PONUDBA_BREZ_KASKA", "premium": _premium(case, f, False, corrections)}
    if decision == "zahtevaj_dopolnitev":
        return result | {"outcome": "CAKA_DOPOLNITEV", "premium": None}
    if decision == "zavrni_neveljavno":
        return result | {"outcome": "ZAVRNJENA_NEVELJAVNA", "premium": None}
    raise ValueError(f"unknown underwriter decision: {decision}")
