"""Compares a stored extraction with the reference in test-cases/data/test_set.json, field by field (measure C2).

Upper and lower case do not count: the registration document has "RENAULT", the reference "Renault". The reference also
has values that no document contains: the customer number always, the mileage when the letter does not state it. For
these null is the right answer and any value is wrong, because the model must have made it up.
"""
from __future__ import annotations

import re
from collections import Counter
from typing import Any

FIELDS = [
    "customer.name", "customer.birthDate", "customer.licenseDate", "customer.id",
    "vehicle.registration", "vehicle.vin", "vehicle.make", "vehicle.model", "vehicle.firstRegistration",
    "vehicle.powerKw", "vehicle.km",
    "insurance.type", "insurance.deductible",
    "certificate.premiumClass", "certificate.claims5Years", "certificate.foreign",
    "missing"]

EXACT, CASE, EMPTY, WRONG, NOT_IN_DOCUMENTS = "exact", "case", "empty", "wrong", "not in docs"
RESULTS = [EXACT, CASE, EMPTY, WRONG, NOT_IN_DOCUMENTS]


def compare(extraction: dict, reference: dict, letter: str) -> dict[str, tuple[str, Any, Any]]:
    """field -> (result, extracted value, reference value); letter is the text of the customer's application."""
    got, expected = _flat(extraction), _flat(reference)
    absent = {"customer.id"} | (set() if _states_mileage(letter) else {"vehicle.km"})
    return {field: (_result(got.get(field), expected.get(field), field in absent), got.get(field), expected.get(field))
            for field in FIELDS}


def table(comparisons: list[dict[str, tuple[str, Any, Any]]]) -> str:
    """Results per field over all applications, then the two rates for C2."""
    lines = [f"{'field':<28}" + "".join(f"{name:>13}" for name in RESULTS)]
    total: Counter = Counter()
    for field in FIELDS:
        counts = Counter(comparison[field][0] for comparison in comparisons)
        total.update(counts)
        lines.append(f"{field:<28}" + "".join(f"{counts[name] or '':>13}" for name in RESULTS))
    lines.append(f"{'total':<28}" + "".join(f"{total[name]:>13}" for name in RESULTS))
    every, in_documents = sum(total.values()), sum(total.values()) - total[NOT_IN_DOCUMENTS]
    lines.append(f"exact match, all fields: {_rate(total[EXACT], every)}")
    lines.append(f"correct, fields in the documents, case ignored: {_rate(total[EXACT] + total[CASE], in_documents)}")
    return "\n".join(lines)


def _result(got: Any, expected: Any, absent: bool) -> str:
    if absent:
        return NOT_IN_DOCUMENTS if got is None else WRONG
    if got == expected:
        return EXACT
    if isinstance(got, str) and isinstance(expected, str) and got.casefold() == expected.casefold():
        return CASE
    return EMPTY if got is None else WRONG


def _rate(part: int, whole: int) -> str:
    return f"{part}/{whole} ({100 * part / whole:.1f} %)" if whole else "no fields"


def _states_mileage(letter: str) -> bool:
    return re.search(r"\d\s*km\b", letter, re.IGNORECASE) is not None


def _flat(data: dict | None, prefix: str = "") -> dict[str, Any]:
    """{"vehicle": {"power_kw": 55}} -> {"vehicle.powerKw": 55}; the reference is in snake case."""
    result: dict[str, Any] = {}
    for key, value in (data or {}).items():
        name = prefix + re.sub(r"_(\w)", lambda match: match[1].upper(), key)
        if isinstance(value, dict):
            result.update(_flat(value, name + "."))
        else:
            result[name] = sorted(value) if isinstance(value, list) else value
    return result
