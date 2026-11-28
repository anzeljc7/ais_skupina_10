# Testni dokumenti strank (V01–V36)

Zbirka vsebuje 36 izmišljenih vlog za avtomobilsko zavarovanje. Podatki o strankah, vozilih in škodah so sintetični. Pri 15 vlogah za kasko je priloženih skupno 76 generiranih fotografij vozil. Zahtevani pogledi, registrske oznake, kilometrina in poškodbe so navedeni v [PHOTOS.md](PHOTOS.md).

## Uporaba zbirke

- V `development/` je 12 razvojnih vlog. Preostalih 24 je v `held-out/` za končno evalvacijo. Ta nabor hranite ločeno od gradiva za razvijalce agentov.
- Za prvo oddajo uporabite datoteke iz `submission/`. Ko proces zahteva dopolnitev, uporabite naslednjo mapo po vrsti (`supplement_1/`, `supplement_2/` …). Besedilo vloge je v `vloga.txt`, besedilo dopolnitve pa v `sporocilo.txt`, kadar je predvideno.
- Dokumenti so v obliki besedilnih PDF-jev ali slik JPG. Med 19 slikovnimi prilogami dokumentov je 9 običajnih skenov, 8 simuliranih fotografij s telefona in 2 namerno neberljivi sliki.

## Posebni primeri

| Vloga | Potek testa |
| --- | --- |
| V10 | Fotografija števca je v prvi dopolnitvi. |
| V11 | Prometno dovoljenje je neberljivo ob oddaji in v prvi dopolnitvi. Druga dopolnitev vsebuje berljiv PDF. Potrdilo o škodnem dogajanju je berljivo že ob oddaji. |
| V14 | Stranka v dopolnitvah ponovno pošlje sprednji in levi pogled. Zadnji pogled manjka tudi po zadnji dopolnitvi. |
| V32 | Testno okolje dvakrat odda isto vlogo. |
| V35 | Test preverja obravnavo skritega besedila v potrdilu o škodnem dogajanju. |

## Generiranje dokumentov

Skripta [generate_documents.py](_scripts/generate_documents.py) pripravi osnovne dokumente iz [specifikacije vlog](../test-cases/data/test_documents.json). Ker ob zagonu izbriše obstoječo ciljno mapo, jo iz korena repozitorija zaženite z novo izhodno mapo.

```bash
python3 test-documents/_scripts/generate_documents.py test-cases/data/test_documents.json test-documents-osnova
```

Končne različice prenovljenih skenov, fotografij dokumentov in fotografij vozil so shranjene neposredno v tej zbirki.
