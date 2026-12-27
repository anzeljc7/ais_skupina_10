"""The comparison with the reference: what counts as correct, empty, wrong or not in the documents."""
from __future__ import annotations

import pytest

from comparison import CASE, EMPTY, EXACT, FIELDS, NOT_IN_DOCUMENTS, WRONG, compare, table

REFERENCE = {
    "customer": {"id": "S-1", "name": "Ana Novak", "birth_date": "1981-02-03", "license_date": "1999-05-20"},
    "vehicle": {"registration": "LJ 11-TAA", "vin": "SIM00000000000001", "make": "Škoda", "model": "Octavia",
                "first_registration": "2019-06-10", "power_kw": 55, "km": 78000},
    "insurance": {"type": "AO"}, "certificate": None, "missing": ["b", "a"]}
WITH_KM, WITHOUT_KM = "stanje števca: približno 78.000 km", "Kaska ne potrebujem."


def extraction(**vehicle) -> dict:
    return {"customer": {"id": None, "name": "Ana Novak", "birthDate": "1981-02-03", "licenseDate": "1999-05-20"},
            "vehicle": {"registration": "LJ 11-TAA", "vin": "SIM00000000000001", "make": "ŠKODA", "model": "Octavia",
                        "firstRegistration": "2019-06-10", "powerKw": 55, "km": None} | vehicle,
            "insurance": {"type": "AO", "deductible": None}, "certificate": None, "missing": ["a", "b"]}


@pytest.mark.parametrize(("field", "vehicle", "letter", "result"), [
    ("vehicle.powerKw", {}, WITH_KM, EXACT),  # reference in snake case, extraction in camel case
    ("vehicle.make", {}, WITH_KM, CASE),
    ("vehicle.vin", {"vin": None}, WITH_KM, EMPTY),
    ("vehicle.vin", {"vin": "SIM00000000000002"}, WITH_KM, WRONG),
    ("vehicle.km", {}, WITH_KM, EMPTY),
    ("vehicle.km", {"km": 78000}, WITH_KM, EXACT),
    ("vehicle.km", {}, WITHOUT_KM, NOT_IN_DOCUMENTS),
    ("vehicle.km", {"km": 78000}, WITHOUT_KM, WRONG),  # made up, even if it happens to be right
    ("customer.id", {}, WITH_KM, NOT_IN_DOCUMENTS),
    ("insurance.deductible", {}, WITH_KM, EXACT),  # null in both
    ("certificate.premiumClass", {}, WITH_KM, EXACT),
    ("missing", {}, WITH_KM, EXACT)])  # the order does not matter
def test_result_of_a_field(field, vehicle, letter, result):
    assert compare(extraction(**vehicle), REFERENCE, letter)[field][0] == result


def test_table_has_every_field_and_both_rates():
    text = table([compare(extraction(), REFERENCE, WITHOUT_KM)])
    assert all(field in text for field in FIELDS)
    # 17 fields: make differs in case, customer.id and km are not in the documents
    assert "all fields: 14/17" in text and "case ignored: 15/15 (100.0 %)" in text


def test_table_without_applications():
    assert "no fields" in table([])
