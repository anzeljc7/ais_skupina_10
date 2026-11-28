"""Simulated registries: vehicles, claims history, value catalog. Read only."""
from __future__ import annotations

import json
from datetime import date
from decimal import ROUND_HALF_UP, Decimal
from pathlib import Path

from .tariff import full_years

DATA_DIR = Path(__file__).resolve().parent.parent.parent / "data"
AGE_FACTORS = [0.85, 0.75, 0.66, 0.58, 0.51, 0.45, 0.40, 0.35, 0.31, 0.27, 0.24]
CONDITION_FACTORS = {"odlicno": 1.03, "dobro": 1.00, "slabse": 0.92}
KM_PER_YEAR = 15_000


class RegistryUnavailable(RuntimeError):
    """Simulated failure of an external system (for failure handling tests)."""


class Registries:
    def __init__(self, data_dir: Path = DATA_DIR):
        self.vehicles = json.loads((data_dir / "vehicle_register.json").read_text(encoding="utf-8"))
        self.claims = json.loads((data_dir / "claims_history.json").read_text(encoding="utf-8"))
        self.catalog = json.loads((data_dir / "value_catalog.json").read_text(encoding="utf-8"))

    def find_vehicle(self, registration: str) -> dict | None:
        return self.vehicles.get(registration.strip().upper())

    def claims_history(self, customer_id: str, on_date: date) -> dict:
        """Premium class and number of claims in the last 3 and 5 years."""
        record = self.claims.get(customer_id)
        if record is None:
            return {"exists": False, "premium_class": None, "claims_3": 0, "claims_5": 0}
        ages = [full_years(date.fromisoformat(d), on_date) for d in record["claims"]]
        return {"exists": True, "premium_class": record["premium_class"],
                "claims_3": sum(a < 3 for a in ages), "claims_5": sum(a < 5 for a in ages)}

    def estimate_value(self, make: str, model: str, first_registration: date, km: int,
                       condition: str, on_date: date) -> Decimal:
        """Market value from the catalog, rounded to 100 EUR. The model never computes it itself."""
        new_price = self.catalog[f"{make} {model}"]
        years = full_years(first_registration, on_date)
        f_age = AGE_FACTORS[years] if years <= 10 else max(0.10, 0.24 - 0.02 * (years - 10))
        ratio = km / (KM_PER_YEAR * max(years, 1))
        f_km = 1.04 if ratio <= 0.7 else 1.00 if ratio <= 1.3 else 0.94 if ratio <= 1.8 else 0.88
        value = (Decimal(str(new_price)) * Decimal(str(f_age)) * Decimal(str(f_km))
                 * Decimal(str(CONDITION_FACTORS[condition])))
        return (value / 100).quantize(Decimal(1), ROUND_HALF_UP) * 100
