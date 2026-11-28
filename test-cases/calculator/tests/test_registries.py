"""Simulated registries: vehicle value and the claims history window."""
from datetime import date
from decimal import Decimal as D

DAY = date(2026, 11, 16)


def test_value_manual_calculation(registries):
    # Octavia: 32,000 * 0.58 (3 years) * 1.00 (km) * 1.00 (good) = 18,560 -> 18,600
    assert registries.estimate_value("Škoda", "Octavia", date(2023, 3, 14), 42300, "dobro", DAY) == D(18600)
    # Yaris: 22,000 * 0.75 * 1.00 * 1.03 = 16,995 -> 17,000
    assert registries.estimate_value("Toyota", "Yaris", date(2025, 5, 5), 14200, "odlicno", DAY) == D(17000)
    # Sportage, high mileage: 36,000 * 0.40 * 0.94 = 13,536 -> 13,500
    assert registries.estimate_value("Kia", "Sportage", date(2020, 5, 20), 148000, "dobro", DAY) == D(13500)
    # Golf, 13 years: 30,000 * 0.18 * 1.00 * 0.92 = 4,968 -> 5,000
    assert registries.estimate_value("VW", "Golf", date(2013, 4, 4), 190500, "slabse", DAY) == D(5000)


def test_more_km_or_worse_condition_never_increases_value(registries):
    v = lambda km, condition: registries.estimate_value("Škoda", "Octavia", date(2021, 6, 6), km, condition, DAY)
    assert v(40000, "dobro") >= v(80000, "dobro") >= v(120000, "dobro") >= v(160000, "dobro")
    assert v(80000, "odlicno") >= v(80000, "dobro") >= v(80000, "slabse")


def test_claims_history_three_and_five_year_window(registries, test_set):
    cid = lambda i: next(c for c in test_set if c["id"] == i)["steps"]["extraction"]["customer"]["id"]
    assert registries.claims_history(cid("V23"), DAY) == {"exists": True, "premium_class": 18, "claims_3": 3, "claims_5": 3}
    assert registries.claims_history(cid("V08"), DAY) == {"exists": True, "premium_class": 12, "claims_3": 0, "claims_5": 1}
    assert registries.claims_history(cid("V02"), DAY)["exists"] is False


def test_find_vehicle(registries, test_set):
    reg = next(c for c in test_set if c["id"] == "V01")["steps"]["extraction"]["vehicle"]["registration"]
    assert registries.find_vehicle(reg.lower())["model"] == "Clio"   # case insensitive
    assert registries.find_vehicle("XX 00-000") is None
