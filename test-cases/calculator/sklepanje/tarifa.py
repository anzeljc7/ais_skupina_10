"""Tarifa v1 (simulirana, izmišljena zavarovalnica). Denar vedno računamo z Decimal."""
from __future__ import annotations

from dataclasses import dataclass, field
from datetime import date
from decimal import ROUND_HALF_UP, Decimal

RAZLICICA_TARIFE = "tarifa-v1"
CENT = Decimal("0.01")

# osnovna letna premija AO po moči motorja (zgornja meja kW, EUR)
AO_OSNOVA = [(55, Decimal("220")), (75, Decimal("270")), (100, Decimal("330")),
             (130, Decimal("410")), (10**6, Decimal("520"))]
# premijski razredi 1-20: razred 14 = 100 %, bonus do 45 %, malus do 200 %
MALUS = {15: 115, 16: 130, 17: 150, 18: 170, 19: 185, 20: 200}
ZACETNI_RAZRED = 14
# letna stopnja kaska po starosti vozila (zgornja meja let, delež zavarovalne vsote)
KASKO_STOPNJA = [(2, Decimal("0.028")), (5, Decimal("0.034")), (10, Decimal("0.042")),
                 (10**3, Decimal("0.052"))]
FRANSIZA = {0: Decimal("1.15"), 1: Decimal("1.00"), 2: Decimal("0.90")}  # odbitna franšiza v %
MLAD_VOZNIK = Decimal("1.30")  # mlajši od 24 let ali izpit manj kot 3 leta


def polna_leta(od: date, do: date) -> int:
    """Število dopolnjenih let med datumoma."""
    return do.year - od.year - ((do.month, do.day) < (od.month, od.day))


def faktor_razreda(razred: int) -> Decimal:
    if not 1 <= razred <= 20:
        raise ValueError(f"premijski razred {razred} ni v območju 1-20")
    odstotek = max(45, 100 - 5 * (ZACETNI_RAZRED - razred)) if razred <= ZACETNI_RAZRED else MALUS[razred]
    return Decimal(odstotek) / 100


def je_mlad_voznik(datum_rojstva: date, datum_izpita: date, na_dan: date) -> bool:
    return polna_leta(datum_rojstva, na_dan) < 24 or polna_leta(datum_izpita, na_dan) < 3


def _iz_lestvice(lestvica, vrednost):
    for meja, rezultat in lestvica:
        if vrednost <= meja:
            return rezultat
    raise ValueError(vrednost)


@dataclass(frozen=True)
class Premija:
    ao: Decimal
    kasko: Decimal
    skupaj: Decimal
    razclenitev: dict = field(default_factory=dict)

    def kot_slovar(self) -> dict:
        return {"ao": str(self.ao), "kasko": str(self.kasko), "skupaj": str(self.skupaj),
                "razclenitev": self.razclenitev, "tarifa": RAZLICICA_TARIFE}


def izracunaj_premijo(*, moc_kw: int, razred: int, mlad_voznik: bool, kasko: bool = False,
                      vrednost_vozila: Decimal | int | None = None,
                      starost_vozila: int | None = None, fransiza: int | None = None) -> Premija:
    """Letna premija. Vsak del zaokrožimo enkrat, na cent (polovica navzgor)."""
    if moc_kw <= 0:
        raise ValueError("moč motorja mora biti pozitivna")
    mlad = MLAD_VOZNIK if mlad_voznik else Decimal(1)
    osnova = _iz_lestvice(AO_OSNOVA, moc_kw)
    f_razred = faktor_razreda(razred)
    ao = (osnova * f_razred * mlad).quantize(CENT, ROUND_HALF_UP)
    razclenitev = {"ao_osnova": str(osnova), "faktor_razreda": str(f_razred),
                   "faktor_mlad_voznik": str(mlad)}
    k = Decimal("0.00")
    if kasko:
        if vrednost_vozila is None or starost_vozila is None or fransiza not in FRANSIZA:
            raise ValueError("za kasko potrebujemo vrednost, starost vozila in franšizo 0, 1 ali 2 %")
        stopnja = _iz_lestvice(KASKO_STOPNJA, starost_vozila)
        k = (Decimal(vrednost_vozila) * stopnja * FRANSIZA[fransiza] * mlad).quantize(CENT, ROUND_HALF_UP)
        razclenitev |= {"zavarovalna_vsota": str(vrednost_vozila), "kasko_stopnja": str(stopnja),
                        "faktor_fransize": str(FRANSIZA[fransiza])}
    return Premija(ao=ao, kasko=k, skupaj=ao + k, razclenitev=razclenitev)
