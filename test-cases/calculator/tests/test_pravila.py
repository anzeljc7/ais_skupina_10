"""Vsaka zastavica posebej: čisto vlogo (V04) pokvarimo na enem mestu."""
import pytest

from sklepanje.pravila import ZASTAVICE, doloci_dejstva, doloci_pot, doloci_zastavice


def zastavice(primer, registri):
    return doloci_zastavice(doloci_dejstva(primer, registri))


def test_cista_vloga_nima_zastavic(primer, registri):
    assert zastavice(primer, registri) == []
    assert doloci_pot([]) == "SAMODEJNO"


def _vin(p): p["koraki"]["ekstrakcija"]["vozilo"]["vin"] = "SIM00000000000009"
def _registrska(p): p["koraki"]["ekstrakcija"]["vozilo"]["registrska"] = "XX 00-000"; p["koraki"]["fotografije"]["registrska"] = "XX 00-000"
def _tuja_stranka(p): p["koraki"]["ekstrakcija"]["stranka"]["id"] = "S-0000"; p["koraki"]["ekstrakcija"]["potrdilo"] = None
def _razred(p): p["koraki"]["ekstrakcija"]["potrdilo"]["razred"] = 4
def _skode(p): p["koraki"]["ekstrakcija"]["potrdilo"]["skode_5_let"] = 1
def _moc(p): p["koraki"]["ekstrakcija"]["vozilo"]["moc_kw"] = 81
def _datum(p): p["koraki"]["ekstrakcija"]["vozilo"]["prva_registracija"] = "2022-03-14"
def _foto_reg(p): p["koraki"]["fotografije"]["registrska"] = "MB 77-XYZ"
def _km(p): p["koraki"]["fotografije"]["km"] = 60000
def _poskodba(p): p["koraki"]["fotografije"]["poskodbe"] = [{"del": "pokrov", "vrsta": "praska", "resnost": "lažja"}]
def _tuje(p): p["koraki"]["ekstrakcija"]["potrdilo"]["tuje"] = True
def _zanesljivost(p): p["koraki"]["meta"]["zanesljivost"] = {"ekstrakcija": 0.95, "ocena": 0.79}
def _pogled(p): p["koraki"]["fotografije"]["pogledi_manjkajo"] = ["stevec"]
def _napaka(p): p["koraki"]["meta"]["napaka"] = "proracun_preverjanje"
def _krogi(p): p["koraki"]["meta"]["krogi_dopolnitve"] = 3; p["koraki"]["ekstrakcija"]["manjka"] = ["datum_izpita"]


@pytest.mark.parametrize("pokvari, pricakovano", [
    (_vin, ["N1"]), (_registrska, ["N1"]), (_tuja_stranka, ["N2"]), (_razred, ["N3"]), (_skode, ["N3"]),
    (_moc, ["N4"]), (_datum, ["N4"]), (_foto_reg, ["N5"]), (_km, ["N6"]), (_poskodba, ["T3"]),
    (_tuje, ["T5"]), (_zanesljivost, ["Z1"]), (_pogled, ["Z2"]), (_napaka, ["S1"]), (_krogi, ["D1"]),
])
def test_ena_napaka_ena_zastavica(primer, registri, pokvari, pricakovano):
    pokvari(primer)
    z = zastavice(primer, registri)
    assert z == pricakovano
    assert doloci_pot(z) == "PREGLED"


@pytest.mark.parametrize("km, zastavica", [(46200, False), (46201, True), (37800, False), (37799, True)])
def test_prag_kilometrov_je_10_odstotkov(primer, registri, km, zastavica):
    primer["koraki"]["fotografije"]["km"] = km          # v vlogi 42.000 km
    assert ("N6" in zastavice(primer, registri)) is zastavica


def test_prag_zanesljivosti(primer, registri):
    primer["koraki"]["meta"]["zanesljivost"] = {"ocena": 0.80}
    assert zastavice(primer, registri) == []


def test_pragovi_iz_zbirke(zbirka, registri):
    """T1, T2 in T4 potrebujejo druge registrske podatke, zato jih preverimo na primerih zbirke."""
    po_id = {p["id"]: p for p in zbirka}
    assert zastavice(po_id["V23"], registri) == ["T1"]      # tri škode v treh letih
    assert zastavice(po_id["V18"], registri) == ["N3"]      # dve škodi: T1 se ne sproži
    assert zastavice(po_id["V24"], registri) == ["T2"]      # 45.000 EUR
    assert doloci_dejstva(po_id["V28"], registri)["vrednost"] == 42300
    assert zastavice(po_id["V26"], registri) == ["T4"]      # 13 let
    assert zastavice(po_id["V06"], registri) == []          # 6 let: brez zastavice


def test_nedosegljiv_register_ne_sprozi_laznih_neskladij(primer, registri):
    primer["koraki"]["meta"]["napaka"] = "registri"
    primer["koraki"]["ekstrakcija"]["vozilo"]["vin"] = "SIM00000000000009"
    assert zastavice(primer, registri) == ["S1"]


def test_vse_zastavice_so_opisane():
    assert len(ZASTAVICE) == 15
