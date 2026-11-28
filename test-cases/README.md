# Komplet za pripravo testnih vlog (skupina 10, AIS)

Vse, kar potrebuješ za izdelavo testnih dokumentov za 36 vlog in za preverjanje pričakovanih rezultatov.

| Mapa | Vsebina |
| --- | --- |
| `instructions/` | `TASK-test-documents.md`: za vsako vlogo natančno, kaj mora pisati v besedilu vloge, prometnem dovoljenju, potrdilu in na fotografijah |
| `data/` | `test_set.json` (36 vlog s pričakovanimi rezultati), `test_documents.json` (vsebina dokumentov, strojno berljivo), podatki simuliranih registrov (`vehicle_register.json`, `claims_history.json`, `value_catalog.json`) in `service_reference.json` (referenčni primeri za storitvi .NET) |
| `calculator/` | kalkulator pričakovanih rezultatov v Pythonu (paket `underwriting`): tarifa, registri, 15 zastavic in pot, s testi |
| `evidence/` | izpis testov in poročilo, kako se 36 vlog obnese v kalkulatorju |

## Ukazi

```bash
cd calculator
pip install pytest
python build_data.py         # zgradi data/*.json (testna zbirka, registri)
python document_spec.py      # iz testne zbirke izpelje data/test_documents.json in instructions/TASK-test-documents.md
python export_reference.py   # data/service_reference.json: referenčni zahtevki in odzivi za storitvi .NET
python -m pytest -q          # 67 testov
python report.py             # evidence/report.md: 36 od 36 vlog se ujema s pričakovanji
```

## Pomembno

- Podatkov v dokumentih ne spreminjaj: pričakovani rezultati (zastavice, pot, premija) so izračunani prav iz njih.
- Če vlogo spremeniš, jo spremeni v `calculator/build_data.py` in ponovno poženi vseh pet ukazov.
- Dokumente odloži v mapo `test-documents/` s strukturo, opisano v navodilih (`development/` za 12 razvojnih vlog, `held-out/` za 24 zadržanih). Mape `held-out` ne pošiljaj razvijalcem agentov.
- Kalkulator ni evalvacijska skripta. Evalvacijska skripta, ki pošilja vloge v pravi sistem in računa metrike, bo napisana pozneje.
- Imena v kodi in ključi JSON so v angleščini, vrednosti (npr. `PONUDBA`, `SAMODEJNO`, `potrdi`, `dobro`) in besedila dokumentov pa ostanejo slovenski.
