"""Every flag on its own: a clean application (V04) is broken in exactly one place."""
import pytest

from underwriting.rules import FLAGS, determine_facts, determine_flags, determine_route


def flags(case, registries):
    return determine_flags(determine_facts(case, registries))


def test_clean_application_has_no_flags(case, registries):
    assert flags(case, registries) == []
    assert determine_route([]) == "SAMODEJNO"


def _vin(c): c["steps"]["extraction"]["vehicle"]["vin"] = "SIM00000000000009"
def _registration(c): c["steps"]["extraction"]["vehicle"]["registration"] = "XX 00-000"; c["steps"]["photos"]["registration"] = "XX 00-000"
def _other_customer(c): c["steps"]["extraction"]["customer"]["id"] = "S-0000"; c["steps"]["extraction"]["certificate"] = None
def _premium_class(c): c["steps"]["extraction"]["certificate"]["premium_class"] = 4
def _claims(c): c["steps"]["extraction"]["certificate"]["claims_5_years"] = 1
def _power(c): c["steps"]["extraction"]["vehicle"]["power_kw"] = 81
def _first_registration(c): c["steps"]["extraction"]["vehicle"]["first_registration"] = "2022-03-14"
def _photo_registration(c): c["steps"]["photos"]["registration"] = "MB 77-XYZ"
def _km(c): c["steps"]["photos"]["km"] = 60000
def _damage(c): c["steps"]["photos"]["damages"] = [{"part": "pokrov", "type": "praska", "severity": "lažja"}]
def _foreign(c): c["steps"]["extraction"]["certificate"]["foreign"] = True
def _confidence(c): c["steps"]["meta"]["confidence"] = {"extraction": 0.95, "valuation": 0.79}
def _view(c): c["steps"]["photos"]["missing_views"] = ["stevec"]
def _error(c): c["steps"]["meta"]["error"] = "proracun_preverjanje"
def _rounds(c): c["steps"]["meta"]["supplement_rounds"] = 3; c["steps"]["extraction"]["missing"] = ["datum_izpita"]


@pytest.mark.parametrize("breaker, expected", [
    (_vin, ["N1"]), (_registration, ["N1"]), (_other_customer, ["N2"]), (_premium_class, ["N3"]), (_claims, ["N3"]),
    (_power, ["N4"]), (_first_registration, ["N4"]), (_photo_registration, ["N5"]), (_km, ["N6"]), (_damage, ["T3"]),
    (_foreign, ["T5"]), (_confidence, ["Z1"]), (_view, ["Z2"]), (_error, ["S1"]), (_rounds, ["D1"]),
])
def test_one_defect_one_flag(case, registries, breaker, expected):
    breaker(case)
    f = flags(case, registries)
    assert f == expected
    assert determine_route(f) == "PREGLED"


@pytest.mark.parametrize("km, flagged", [(46200, False), (46201, True), (37800, False), (37799, True)])
def test_km_threshold_is_10_percent(case, registries, km, flagged):
    case["steps"]["photos"]["km"] = km          # the application states 42,000 km
    assert ("N6" in flags(case, registries)) is flagged


def test_confidence_threshold(case, registries):
    case["steps"]["meta"]["confidence"] = {"valuation": 0.80}
    assert flags(case, registries) == []


def test_thresholds_from_test_set(test_set, registries):
    """T1, T2 and T4 need other register data, so they are checked on test set cases."""
    by_id = {c["id"]: c for c in test_set}
    assert flags(by_id["V23"], registries) == ["T1"]      # three claims in three years
    assert flags(by_id["V18"], registries) == ["N3"]      # two claims: T1 is not raised
    assert flags(by_id["V24"], registries) == ["T2"]      # 45,000 EUR
    assert determine_facts(by_id["V28"], registries)["value"] == 42300
    assert flags(by_id["V26"], registries) == ["T4"]      # 13 years
    assert flags(by_id["V06"], registries) == []          # 6 years: no flag


def test_unavailable_register_raises_no_false_mismatches(case, registries):
    case["steps"]["meta"]["error"] = "registri"
    case["steps"]["extraction"]["vehicle"]["vin"] = "SIM00000000000009"
    assert flags(case, registries) == ["S1"]


def test_all_flags_are_described():
    assert len(FLAGS) == 15
