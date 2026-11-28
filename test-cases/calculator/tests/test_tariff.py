"""Tariff component: expected values are calculated by hand."""
from datetime import date
from decimal import Decimal as D

import pytest

from underwriting.tariff import calculate_premium, class_factor, full_years, is_young_driver


@pytest.mark.parametrize("kw, premium_class, young, expected", [
    (55, 8, False, "154.00"),    # 220 * 0.70
    (56, 14, False, "270.00"),   # power band boundary: 56 kW is already the second band
    (85, 14, False, "330.00"),   # new insurance: class 14 = 100 %
    (51, 14, True, "286.00"),    # 220 * 1.30 (young driver)
    (110, 5, False, "225.50"),   # 410 * 0.55
    (130, 5, False, "225.50"),   # 130 kW is still the fourth power band
    (131, 5, False, "286.00"),   # 520 * 0.55
    (208, 1, False, "234.00"),   # 520 * 0.45 (highest bonus)
    (81, 18, False, "561.00"),   # 330 * 1.70 (malus)
    (81, 20, True, "858.00"),    # 330 * 2.00 * 1.30
])
def test_mtpl(kw, premium_class, young, expected):
    p = calculate_premium(power_kw=kw, premium_class=premium_class, young_driver=young)
    assert (p.mtpl, p.casco, p.total) == (D(expected), D("0.00"), D(expected))


@pytest.mark.parametrize("value, age, deductible, young, expected", [
    (18600, 3, 1, False, "632.40"),   # 18,600 * 3.4 %
    (24000, 2, 2, False, "604.80"),   # 24,000 * 2.8 % * 0.90
    (24000, 3, 2, False, "734.40"),   # the third year already has a higher rate
    (13300, 4, 0, False, "520.03"),   # 13,300 * 3.4 % * 1.15 = 520.030
    (8400, 10, 1, False, "352.80"),   # 10 years is still the 4.2 % rate
    (5000, 11, 0, True, "388.70"),    # 5,000 * 5.2 % * 1.15 * 1.30
    (18333, 3, 1, True, "810.32"),    # 810.3186 -> rounded once, at the end
])
def test_casco(value, age, deductible, young, expected):
    p = calculate_premium(power_kw=85, premium_class=14, young_driver=young, casco=True,
                          vehicle_value=value, vehicle_age=age, deductible=deductible)
    assert p.casco == D(expected)
    assert p.total == p.mtpl + p.casco


def test_class_scale_is_monotonic_and_bounded():
    factors = [class_factor(c) for c in range(1, 21)]
    assert factors == sorted(factors)
    assert (factors[0], factors[13], factors[19]) == (D("0.45"), D("1"), D("2"))


def test_round_half_up():
    # 270 * 0.45 * 1.30 = 157.95; 220 * 0.65 * 1.30 = 185.90; no binary floating point errors
    assert calculate_premium(power_kw=60, premium_class=1, young_driver=True).mtpl == D("157.95")
    assert calculate_premium(power_kw=50, premium_class=7, young_driver=True).mtpl == D("185.90")


@pytest.mark.parametrize("arguments", [
    dict(power_kw=0, premium_class=14, young_driver=False),
    dict(power_kw=85, premium_class=0, young_driver=False),
    dict(power_kw=85, premium_class=21, young_driver=False),
    dict(power_kw=85, premium_class=14, young_driver=False, casco=True),  # value is missing
    dict(power_kw=85, premium_class=14, young_driver=False, casco=True, vehicle_value=10000, vehicle_age=3, deductible=5),
])
def test_invalid_inputs_are_rejected(arguments):
    with pytest.raises(ValueError):
        calculate_premium(**arguments)


def test_young_driver_and_years():
    day = date(2026, 11, 16)
    assert full_years(date(2002, 11, 16), day) == 24 and full_years(date(2002, 11, 17), day) == 23
    assert is_young_driver(date(2002, 11, 17), date(2021, 1, 1), day)        # 23 years old
    assert not is_young_driver(date(2002, 11, 16), date(2021, 1, 1), day)    # turns 24 today
    assert is_young_driver(date(1980, 1, 1), date(2023, 11, 17), day)        # licence for less than 3 years
    assert not is_young_driver(date(1980, 1, 1), date(2023, 11, 16), day)
