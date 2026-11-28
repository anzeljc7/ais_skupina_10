"""Simulirani registri: vrednost vozila in okno škodnega dogajanja."""
from datetime import date
from decimal import Decimal as D

DAN = date(2026, 11, 16)


def test_vrednost_rocni_izracun(registri):
    # Octavia: 32.000 * 0,58 (3 leta) * 1,00 (km) * 1,00 (dobro) = 18.560 -> 18.600
    assert registri.oceni_vrednost("Škoda", "Octavia", date(2023, 3, 14), 42300, "dobro", DAN) == D(18600)
    # Yaris: 22.000 * 0,75 * 1,00 * 1,03 = 16.995 -> 17.000
    assert registri.oceni_vrednost("Toyota", "Yaris", date(2025, 5, 5), 14200, "odlicno", DAN) == D(17000)
    # Sportage, veliko kilometrov: 36.000 * 0,40 * 0,94 = 13.536 -> 13.500
    assert registri.oceni_vrednost("Kia", "Sportage", date(2020, 5, 20), 148000, "dobro", DAN) == D(13500)
    # Golf, 13 let: 30.000 * 0,18 * 1,00 * 0,92 = 4.968 -> 5.000
    assert registri.oceni_vrednost("VW", "Golf", date(2013, 4, 4), 190500, "slabse", DAN) == D(5000)


def test_vec_kilometrov_ali_slabse_stanje_ne_zvisa_vrednosti(registri):
    v = lambda km, stanje: registri.oceni_vrednost("Škoda", "Octavia", date(2021, 6, 6), km, stanje, DAN)
    assert v(40000, "dobro") >= v(80000, "dobro") >= v(120000, "dobro") >= v(160000, "dobro")
    assert v(80000, "odlicno") >= v(80000, "dobro") >= v(80000, "slabse")


def test_skodno_dogajanje_okno_treh_in_petih_let(registri, zbirka):
    sid = lambda i: next(p for p in zbirka if p["id"] == i)["koraki"]["ekstrakcija"]["stranka"]["id"]
    assert registri.skodno_dogajanje(sid("V23"), DAN) == {"obstaja": True, "razred": 18, "skode_3": 3, "skode_5": 3}
    assert registri.skodno_dogajanje(sid("V08"), DAN) == {"obstaja": True, "razred": 12, "skode_3": 0, "skode_5": 1}
    assert registri.skodno_dogajanje(sid("V02"), DAN)["obstaja"] is False


def test_iskanje_vozila(registri, zbirka):
    reg = next(p for p in zbirka if p["id"] == "V01")["koraki"]["ekstrakcija"]["vozilo"]["registrska"]
    assert registri.poisci_vozilo(reg.lower())["model"] == "Clio"   # neobčutljivo na velikost črk
    assert registri.poisci_vozilo("XX 00-000") is None
