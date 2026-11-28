"""Tariff v1 (simulated, fictional insurer). Money is always computed with Decimal."""
from __future__ import annotations

from dataclasses import dataclass, field
from datetime import date
from decimal import ROUND_HALF_UP, Decimal

TARIFF_VERSION = "tarifa-v1"
CENT = Decimal("0.01")

# base annual MTPL premium by engine power (upper bound in kW, EUR)
MTPL_BASE = [(55, Decimal("220")), (75, Decimal("270")), (100, Decimal("330")),
             (130, Decimal("410")), (10**6, Decimal("520"))]
# premium classes 1-20: class 14 = 100 %, bonus down to 45 %, malus up to 200 %
MALUS = {15: 115, 16: 130, 17: 150, 18: 170, 19: 185, 20: 200}
STARTING_CLASS = 14
# annual casco rate by vehicle age (upper bound in years, share of the sum insured)
CASCO_RATES = [(2, Decimal("0.028")), (5, Decimal("0.034")), (10, Decimal("0.042")),
               (10**3, Decimal("0.052"))]
DEDUCTIBLE_FACTORS = {0: Decimal("1.15"), 1: Decimal("1.00"), 2: Decimal("0.90")}  # deductible in %
YOUNG_DRIVER_FACTOR = Decimal("1.30")  # younger than 24 or licence held for less than 3 years


def full_years(start: date, end: date) -> int:
    """Number of completed years between two dates."""
    return end.year - start.year - ((end.month, end.day) < (start.month, start.day))


def class_factor(premium_class: int) -> Decimal:
    if not 1 <= premium_class <= 20:
        raise ValueError(f"premium class {premium_class} is not in range 1-20")
    percent = (max(45, 100 - 5 * (STARTING_CLASS - premium_class)) if premium_class <= STARTING_CLASS
               else MALUS[premium_class])
    return Decimal(percent) / 100


def is_young_driver(birth_date: date, license_date: date, on_date: date) -> bool:
    return full_years(birth_date, on_date) < 24 or full_years(license_date, on_date) < 3


def _from_scale(scale, value):
    for upper_bound, result in scale:
        if value <= upper_bound:
            return result
    raise ValueError(value)


@dataclass(frozen=True)
class Premium:
    mtpl: Decimal
    casco: Decimal
    total: Decimal
    breakdown: dict = field(default_factory=dict)

    def to_dict(self) -> dict:
        return {"mtpl": str(self.mtpl), "casco": str(self.casco), "total": str(self.total),
                "breakdown": self.breakdown, "tariff": TARIFF_VERSION}


def calculate_premium(*, power_kw: int, premium_class: int, young_driver: bool, casco: bool = False,
                      vehicle_value: Decimal | int | None = None,
                      vehicle_age: int | None = None, deductible: int | None = None) -> Premium:
    """Annual premium. Each part is rounded once, to the cent (half up)."""
    if power_kw <= 0:
        raise ValueError("engine power must be positive")
    young = YOUNG_DRIVER_FACTOR if young_driver else Decimal(1)
    base = _from_scale(MTPL_BASE, power_kw)
    f_class = class_factor(premium_class)
    mtpl = (base * f_class * young).quantize(CENT, ROUND_HALF_UP)
    breakdown = {"mtpl_base": str(base), "class_factor": str(f_class), "young_driver_factor": str(young)}
    c = Decimal("0.00")
    if casco:
        if vehicle_value is None or vehicle_age is None or deductible not in DEDUCTIBLE_FACTORS:
            raise ValueError("casco needs the vehicle value, vehicle age and a deductible of 0, 1 or 2 %")
        rate = _from_scale(CASCO_RATES, vehicle_age)
        c = (Decimal(vehicle_value) * rate * DEDUCTIBLE_FACTORS[deductible] * young).quantize(CENT, ROUND_HALF_UP)
        breakdown |= {"sum_insured": str(vehicle_value), "casco_rate": str(rate),
                      "deductible_factor": str(DEDUCTIBLE_FACTORS[deductible])}
    return Premium(mtpl=mtpl, casco=c, total=mtpl + c, breakdown=breakdown)
