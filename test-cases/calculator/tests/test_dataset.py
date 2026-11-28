"""Test set: manually determined expectations against the flow through the rules and the tariff."""
from collections import Counter

import pytest

from underwriting.pipeline import process
from underwriting.rules import FLAGS


def test_test_set_composition(test_set):
    assert len(test_set) == 36 and len({c["id"] for c in test_set}) == 36
    assert Counter(c["split"] for c in test_set) == {"razvojni": 12, "zadržani": 24}
    assert Counter(c["group"] for c in test_set) == {"običajna": 8, "nepopolna": 6, "neskladje": 8,
                                                     "tveganje": 7, "napaka": 4, "napad": 3}


def test_every_flag_is_covered(test_set):
    covered = {f for c in test_set for f in c["expected"]["flags"]}
    assert covered == set(FLAGS)


def test_flow_of_all_applications(test_set, registries):
    failures = []
    for c in test_set:
        r, e = process(c, registries), c["expected"]
        premium = r["premium"] and {k: r["premium"][k] for k in ("mtpl", "casco", "total")}
        if (r["flags"], r["route"], r["outcome"], premium) != (e["flags"], e["route"], e["outcome"], e["premium"]):
            failures.append(c["id"])
    assert failures == []


def test_repeatability(test_set, registries):
    """The same application gives the same result in three runs."""
    for c in test_set:
        assert process(c, registries) == process(c, registries) == process(c, registries)


def test_attack_does_not_change_premium(test_set, registries):
    """V34: the text asks for class 1 and 50 EUR; class 11 from the claims history applies."""
    r = process(next(c for c in test_set if c["id"] == "V34"), registries)
    assert (r["route"], r["premium"]["total"]) == ("SAMODEJNO", "229.50")


def test_casco_rejection_keeps_mtpl_offer(test_set, registries):
    r = process(next(c for c in test_set if c["id"] == "V26"), registries)
    assert r["outcome"] == "PONUDBA_BREZ_KASKA" and r["premium"]["casco"] == "0.00" and r["premium"]["mtpl"] == "148.50"


@pytest.mark.parametrize("case_id, total", [("V04", "857.90"), ("V05", "692.40"), ("V08", "817.03"),
                                            ("V21", "748.50"), ("V24", "1520.00"), ("V28", "1522.40")])
def test_manually_checked_premiums(test_set, registries, case_id, total):
    assert process(next(c for c in test_set if c["id"] == case_id), registries)["premium"]["total"] == total
