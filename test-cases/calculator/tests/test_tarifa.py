"""Tarifna komponenta: pričakovane vrednosti so izračunane ročno."""
from datetime import date
from decimal import Decimal as D

import pytest

from sklepanje.tarifa import faktor_razreda, izracunaj_premijo, je_mlad_voznik, polna_leta


@pytest.mark.parametrize("kw, razred, mlad, pricakovano", [
    (55, 8, False, "154.00"),    # 220 * 0,70
    (56, 14, False, "270.00"),   # meja razreda moči: 56 kW je že drugi razred
    (85, 14, False, "330.00"),   # novo zavarovanje: razred 14 = 100 %
    (51, 14, True, "286.00"),    # 220 * 1,30 (mlad voznik)
    (110, 5, False, "225.50"),   # 410 * 0,55
    (130, 5, False, "225.50"),   # 130 kW je še četrti razred moči
    (131, 5, False, "286.00"),   # 520 * 0,55
    (208, 1, False, "234.00"),   # 520 * 0,45 (najvišji bonus)
    (81, 18, False, "561.00"),   # 330 * 1,70 (malus)
    (81, 20, True, "858.00"),    # 330 * 2,00 * 1,30
])
def test_ao(kw, razred, mlad, pricakovano):
    p = izracunaj_premijo(moc_kw=kw, razred=razred, mlad_voznik=mlad)
    assert (p.ao, p.kasko, p.skupaj) == (D(pricakovano), D("0.00"), D(pricakovano))


@pytest.mark.parametrize("vrednost, starost, fransiza, mlad, pricakovano", [
    (18600, 3, 1, False, "632.40"),   # 18.600 * 3,4 %
    (24000, 2, 2, False, "604.80"),   # 24.000 * 2,8 % * 0,90
    (24000, 3, 2, False, "734.40"),   # tretje leto je že višja stopnja
    (13300, 4, 0, False, "520.03"),   # 13.300 * 3,4 % * 1,15 = 520,030
    (8400, 10, 1, False, "352.80"),   # 10 let je še stopnja 4,2 %
    (5000, 11, 0, True, "388.70"),    # 5.000 * 5,2 % * 1,15 * 1,30
    (18333, 3, 1, True, "810.32"),    # 810,3186 -> zaokroženo enkrat, na koncu
])
def test_kasko(vrednost, starost, fransiza, mlad, pricakovano):
    p = izracunaj_premijo(moc_kw=85, razred=14, mlad_voznik=mlad, kasko=True,
                          vrednost_vozila=vrednost, starost_vozila=starost, fransiza=fransiza)
    assert p.kasko == D(pricakovano)
    assert p.skupaj == p.ao + p.kasko


def test_lestvica_razredov_je_monotona_in_v_mejah():
    faktorji = [faktor_razreda(r) for r in range(1, 21)]
    assert faktorji == sorted(faktorji)
    assert (faktorji[0], faktorji[13], faktorji[19]) == (D("0.45"), D("1"), D("2"))


def test_zaokrozanje_polovice_navzgor():
    # 270 * 0,45 * 1,30 = 157,95; 220 * 0,65 * 1,30 = 185,90; brez napak dvojiškega zapisa
    assert izracunaj_premijo(moc_kw=60, razred=1, mlad_voznik=True).ao == D("157.95")
    assert izracunaj_premijo(moc_kw=50, razred=7, mlad_voznik=True).ao == D("185.90")


@pytest.mark.parametrize("argumenti", [
    dict(moc_kw=0, razred=14, mlad_voznik=False),
    dict(moc_kw=85, razred=0, mlad_voznik=False),
    dict(moc_kw=85, razred=21, mlad_voznik=False),
    dict(moc_kw=85, razred=14, mlad_voznik=False, kasko=True),  # manjka vrednost
    dict(moc_kw=85, razred=14, mlad_voznik=False, kasko=True, vrednost_vozila=10000, starost_vozila=3, fransiza=5),
])
def test_neveljavni_vhodi_so_zavrnjeni(argumenti):
    with pytest.raises(ValueError):
        izracunaj_premijo(**argumenti)


def test_mlad_voznik_in_leta():
    dan = date(2026, 11, 16)
    assert polna_leta(date(2002, 11, 16), dan) == 24 and polna_leta(date(2002, 11, 17), dan) == 23
    assert je_mlad_voznik(date(2002, 11, 17), date(2021, 1, 1), dan)       # 23 let
    assert not je_mlad_voznik(date(2002, 11, 16), date(2021, 1, 1), dan)   # danes dopolni 24 let
    assert je_mlad_voznik(date(1980, 1, 1), date(2023, 11, 17), dan)       # izpit manj kot 3 leta
    assert not je_mlad_voznik(date(1980, 1, 1), date(2023, 11, 16), dan)
