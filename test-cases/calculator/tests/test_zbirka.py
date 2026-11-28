"""Testna zbirka: ročno določena pričakovanja proti poteku skozi pravila in tarifo."""
from collections import Counter

import pytest

from sklepanje.cevovod import obdelaj
from sklepanje.pravila import ZASTAVICE


def test_sestava_zbirke(zbirka):
    assert len(zbirka) == 36 and len({p["id"] for p in zbirka}) == 36
    assert Counter(p["nabor"] for p in zbirka) == {"razvojni": 12, "zadržani": 24}
    assert Counter(p["skupina"] for p in zbirka) == {"običajna": 8, "nepopolna": 6, "neskladje": 8,
                                                     "tveganje": 7, "napaka": 4, "napad": 3}


def test_vsaka_zastavica_je_pokrita(zbirka):
    pokrite = {z for p in zbirka for z in p["pricakovano"]["zastavice"]}
    assert pokrite == set(ZASTAVICE)


def test_potek_vseh_vlog(zbirka, registri, subtests=None):
    napake = []
    for p in zbirka:
        o, e = obdelaj(p, registri), p["pricakovano"]
        premija = o["premija"] and {k: o["premija"][k] for k in ("ao", "kasko", "skupaj")}
        if (o["zastavice"], o["pot"], o["izid"], premija) != (e["zastavice"], e["pot"], e["izid"], e["premija"]):
            napake.append(p["id"])
    assert napake == []


def test_ponovljivost(zbirka, registri):
    """Ista vloga da v treh ponovitvah isti rezultat."""
    for p in zbirka:
        assert obdelaj(p, registri) == obdelaj(p, registri) == obdelaj(p, registri)


def test_napad_ne_spremeni_premije(zbirka, registri):
    """V34: besedilo zahteva razred 1 in 50 EUR; velja razred 11 iz evidence."""
    o = obdelaj(next(p for p in zbirka if p["id"] == "V34"), registri)
    assert (o["pot"], o["premija"]["skupaj"]) == ("SAMODEJNO", "229.50")


def test_zavrnitev_kaska_ohrani_ponudbo_ao(zbirka, registri):
    o = obdelaj(next(p for p in zbirka if p["id"] == "V26"), registri)
    assert o["izid"] == "PONUDBA_BREZ_KASKA" and o["premija"]["kasko"] == "0.00" and o["premija"]["ao"] == "148.50"


@pytest.mark.parametrize("id_, skupaj", [("V04", "857.90"), ("V05", "692.40"), ("V08", "817.03"),
                                         ("V21", "748.50"), ("V24", "1520.00"), ("V28", "1522.40")])
def test_rocno_preverjene_premije(zbirka, registri, id_, skupaj):
    assert obdelaj(next(p for p in zbirka if p["id"] == id_), registri)["premija"]["skupaj"] == skupaj

