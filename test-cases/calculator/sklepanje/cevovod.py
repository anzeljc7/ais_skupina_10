"""Deterministični potek ene vloge: dejstva -> zastavice -> pot -> (odločitev tehnika) -> premija."""
from __future__ import annotations

from decimal import Decimal

from .pravila import RAZLICICA_PRAVIL, doloci_dejstva, doloci_pot, doloci_zastavice
from .registri import Registri
from .tarifa import RAZLICICA_TARIFE, izracunaj_premijo


def _premija(primer: dict, d: dict, kasko: bool, popravki: dict) -> dict:
    vloga = primer["koraki"]["ekstrakcija"]
    vozilo = d.get("vozilo") or vloga["vozilo"]
    vrednost = popravki.get("vrednost", d.get("vrednost"))
    p = izracunaj_premijo(
        moc_kw=popravki.get("moc_kw", vozilo["moc_kw"]),
        razred=popravki.get("razred", d.get("razred", 14)),
        mlad_voznik=d["mlad_voznik"], kasko=kasko,
        vrednost_vozila=Decimal(str(vrednost)) if kasko else None,
        starost_vozila=d.get("starost_vozila") if kasko else None,
        fransiza=vloga["zavarovanje"].get("fransiza") if kasko else None)
    return p.kot_slovar()


def obdelaj(primer: dict, registri: Registri) -> dict:
    """Vrne zastavice, pot, končni izid in premijo za en testni primer."""
    izid = {"id": primer["id"], "pravila": RAZLICICA_PRAVIL, "tarifa": RAZLICICA_TARIFE}
    if primer["koraki"].get("meta", {}).get("stranka_ne_odgovori"):
        return izid | {"zastavice": [], "pot": "DOPOLNITEV", "izid": "ZAPRTA_NEPOPOLNA", "premija": None}
    d = doloci_dejstva(primer, registri)
    zastavice = doloci_zastavice(d)
    pot = doloci_pot(zastavice)
    izid |= {"zastavice": zastavice, "pot": pot}
    kasko = d["kasko"]
    if pot == "SAMODEJNO":
        return izid | {"izid": "PONUDBA", "premija": _premija(primer, d, kasko, {})}
    tehnik = primer["koraki"]["tehnik"]  # odločitev človeka je del testnega primera
    odlocitev, popravki = tehnik["odlocitev"], tehnik.get("popravki", {})
    if odlocitev == "potrdi":
        return izid | {"izid": "PONUDBA", "premija": _premija(primer, d, kasko, popravki)}
    if odlocitev == "brez_kaska":
        return izid | {"izid": "PONUDBA_BREZ_KASKA", "premija": _premija(primer, d, False, popravki)}
    if odlocitev == "zahtevaj_dopolnitev":
        return izid | {"izid": "CAKA_DOPOLNITEV", "premija": None}
    if odlocitev == "zavrni_neveljavno":
        return izid | {"izid": "ZAVRNJENA_NEVELJAVNA", "premija": None}
    raise ValueError(f"neznana odločitev tehnika: {odlocitev}")
