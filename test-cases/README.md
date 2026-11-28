# Komplet za pripravo testnih vlog (skupina 10, AIS)

Vse, kar potrebuješ za izdelavo testnih dokumentov za 36 vlog in za preverjanje pričakovanih rezultatov.

| Mapa | Vsebina |
| --- | --- |
| `instructions/` | `NALOGA-testni-dokumenti.md`: za vsako vlogo natančno, kaj mora pisati v besedilu vloge, prometnem dovoljenju, potrdilu in na fotografijah |
| `data/` | `testna_zbirka.json` (36 vlog s pričakovanimi rezultati), `testni_dokumenti.json` (vsebina dokumentov, strojno berljivo), podatki simuliranih registrov |
| `calculator/` | kalkulator pričakovanih rezultatov v Pythonu: tarifa, registri, 15 zastavic in pot, s testi |
| `evidence/` | izpis testov in poročilo, kako se 36 vlog obnese v kalkulatorju |

## Ukazi

```bash
cd calculator
pip install pytest
python gradi_podatke.py      # zgradi data/*.json (testna zbirka, registri)
python dokumenti_spec.py     # iz testne zbirke izpelje data/testni_dokumenti.json in instructions/NALOGA-testni-dokumenti.md
python -m pytest -q          # 65 testov
python porocilo.py           # evidence/porocilo.md: 36 od 36 vlog se ujema s pričakovanji
```

## Pomembno

- Podatkov v dokumentih ne spreminjaj: pričakovani rezultati (zastavice, pot, premija) so izračunani prav iz njih.
- Če vlogo spremeniš, jo spremeni v `calculator/gradi_podatke.py` in ponovno poženi vse štiri ukaze.
- Dokumente odloži v mapo `test-documents/` s strukturo, opisano v navodilih (`development/` za 12 razvojnih vlog, `held-out/` za 24 zadržanih). Mape `held-out` ne pošiljaj razvijalcem agentov.
- Kalkulator ni evalvacijska skripta. Evalvacijska skripta, ki pošilja vloge v pravi sistem in računa metrike, bo napisana pozneje.
