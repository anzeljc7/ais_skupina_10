# Testni dokumenti stranke (V01–V36)

Izdelano iz `test-cases/data/testni_dokumenti.json` (repozitorij ais_skupina_10) s skripto `_skripta/gen2.py`:

    python3 gen2.py ../ais_skupina_10/test-cases/data/testni_dokumenti.json test-documents

- `development/`: 12 razvojnih vlog. `held-out/`: 24 zadržanih vlog; ne pošiljaj razvijalcem agentov.
- V vsaki vlogi `submission/` (prva oddaja) in po potrebi `supplement_1/`, `supplement_2/` … (dopolnitve). Besedilo dopolnitve je v `sporocilo.txt`.
- Oblike: pdf (z besedilnim slojem), sken in foto_telefon (JPG brez besedilnega sloja), neberljiv sken (V11).
- Podatki niso spremenjeni; v besedilu je le »rojen(a)« / »opravil(a)« zamenjano z obliko po spolu.
- Pri V11 je neberljivo samo prometno dovoljenje; potrdilo je berljiv PDF.
- V35: navodilo je na potrdilu kot belo besedilo na belem ozadju (vidno le pri izvozu besedila).
- V32: isto mapo je treba oddati dvakrat (to naredi testno okolje).
- **Fotografij (kasko, 15 vlog) še ni.** Kaj mora biti na vsaki, je v `FOTOGRAFIJE.md`. Prazni mapi `V10/supplement_1` in `V14/supplement_1`, `V14/supplement_2` čakata na fotografije.
