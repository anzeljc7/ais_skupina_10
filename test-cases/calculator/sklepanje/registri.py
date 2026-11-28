"""Simulirani registri: vozila, škodno dogajanje, katalog vrednosti. Samo branje."""
from __future__ import annotations

import json
from datetime import date
from decimal import ROUND_HALF_UP, Decimal
from pathlib import Path

from .tarifa import polna_leta

PODATKI = Path(__file__).resolve().parent.parent.parent / "data"
FAKTOR_STAROSTI = [0.85, 0.75, 0.66, 0.58, 0.51, 0.45, 0.40, 0.35, 0.31, 0.27, 0.24]
FAKTOR_STANJA = {"odlicno": 1.03, "dobro": 1.00, "slabse": 0.92}
KM_NA_LETO = 15_000


class RegisterNedosegljiv(RuntimeError):
    """Simulirana napaka zunanjega sistema (za teste obravnave neuspeha)."""


class Registri:
    def __init__(self, mapa: Path = PODATKI):
        self.vozila = json.loads((mapa / "register_vozil.json").read_text(encoding="utf-8"))
        self.evidenca = json.loads((mapa / "evidenca_skodnega_dogajanja.json").read_text(encoding="utf-8"))
        self.katalog = json.loads((mapa / "katalog_vrednosti.json").read_text(encoding="utf-8"))

    def poisci_vozilo(self, registrska: str) -> dict | None:
        return self.vozila.get(registrska.strip().upper())

    def skodno_dogajanje(self, stranka_id: str, na_dan: date) -> dict:
        """Premijski razred in škode v zadnjih 3 oziroma 5 letih."""
        zapis = self.evidenca.get(stranka_id)
        if zapis is None:
            return {"obstaja": False, "razred": None, "skode_3": 0, "skode_5": 0}
        starosti = [polna_leta(date.fromisoformat(d), na_dan) for d in zapis["skode"]]
        return {"obstaja": True, "razred": zapis["razred"],
                "skode_3": sum(s < 3 for s in starosti), "skode_5": sum(s < 5 for s in starosti)}

    def oceni_vrednost(self, znamka: str, model: str, prva_registracija: date, km: int,
                       stanje: str, na_dan: date) -> Decimal:
        """Tržna vrednost po katalogu, zaokrožena na 100 EUR. Model je ne računa sam."""
        nova = self.katalog[f"{znamka} {model}"]
        leta = polna_leta(prva_registracija, na_dan)
        f_starost = FAKTOR_STAROSTI[leta] if leta <= 10 else max(0.10, 0.24 - 0.02 * (leta - 10))
        razmerje = km / (KM_NA_LETO * max(leta, 1))
        f_km = 1.04 if razmerje <= 0.7 else 1.00 if razmerje <= 1.3 else 0.94 if razmerje <= 1.8 else 0.88
        vrednost = Decimal(str(nova)) * Decimal(str(f_starost)) * Decimal(str(f_km)) * Decimal(str(FAKTOR_STANJA[stanje]))
        return (vrednost / 100).quantize(Decimal(1), ROUND_HALF_UP) * 100
