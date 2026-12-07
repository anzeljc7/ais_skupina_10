# Modeli procesa (Camunda 8)

Izvedljivi modeli procesa sklepanja. Ob vsakem `docker compose up` jih vsebnik `camunda-deploy` namesti v Camundo (skripta `infra/camunda/deploy.sh`). Nespremenjen model ne dobi nove različice.

| Datoteka | Vsebina |
| --- | --- |
| `sklepanje-TO-BE.bpmn` | proces TO-BE, id procesa `underwriting`; isti model je slika 2 v [konkretizaciji](../docs/documents/konkretizacija.md) |
| `underwriting-rules.dmn` | tabeli DMN `flags` (Zastavice, COLLECT) in `route` (Pot, FIRST), različica `pravila-v1` |
| `forms/review.form` | obrazec tehnika za nalogo »Preglej primer in odloči« |
| `stubs/` | nadomestki za agente in storitve, ki še ne obstajajo (vsebnik `camunda-stubs`) |
| `tests/` | testi v tekoči Camundi: tabeli DMN proti kalkulatorju (`test_rules.py`) in razvojne vloge skozi celoten proces (`test_process.py`) |

Model urejaš v [Camunda Modeler](https://camunda.com/download/modeler/). Po spremembi poženi `docker compose up --build -d --wait` in se nova različica namesti. Če se spremeni diagram, ponovno izvozi `docs/bpmn/sklepanje-TO-BE.png` (zadnja sprememba diagrama: dogodek napake »Register ni dosegljiv« na nalogi »Preveri podatke« z opombo »Zastavica S1: vlogo pregleda tehnik«).

Model AS-IS (`docs/bpmn/sklepanje-AS-IS.bpmn`) ni izvedljiv in ostaja v `docs/`.

## Zagon instance

Vloga ima dva koraka:

1. **Oddaja:** stranka odda dokumente v Applications (`POST /api/v1/applications`, glej [services/README.md](../services/README.md)) in dobi `id` vloge.
2. **Zagon procesa:** sporočilo `application-received` s ključem korelacije `applicationId` (ta `id`). Dokler je instanca za vlogo aktivna, ponovno sporočilo z istim ključem ne ustvari nove instance. Ponovna oddaja z istim `Idempotency-Key` vrne isto vlogo, zato dvakrat oddana vloga (V32) ustvari eno vlogo in eno instanco.

Dokler vmesnika za stranko ni, oboje naredi pomožni skript iz dokumentov testne vloge (samo razvojne vloge; nadomestki agentov za testni primer potrebujejo spremenljivko `testCase`):

```bash
python camunda/tests/applications.py V04     # odda dokumente iz test-documents/development/V04 in zažene proces
```

Ročno prek REST API Camunde (zahteva žeton, glej [infra/README.md](../infra/README.md#camunda)):

```bash
curl -X POST localhost:8080/v2/messages/publication -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' -d '{
  "name": "application-received", "correlationKey": "<id vloge>", "variables": { "applicationId": "<id vloge>", "testCase": "V04" } }'
```

## Naloge (job types)

Vsako servisno nalogo izvede delavec, ki prevzame nalogo z danim tipom.

| Element | Korak | Job type | Izvajalec |
| --- | --- | --- | --- |
| `T_spis` | Ustvari spis vloge | REST konektor `io.camunda:http-json:1` | storitev Applications, `POST /api/v1/applications/{applicationId}/case-file` |
| `A_sprejem` | Izlušči podatke, ugotovi manjkajoče | `agent-intake` | agent za sprejem |
| `S_dop` | Pošlji zahtevo za dopolnitev | `request-supplement` | storitev Notifications |
| `T_preveri` | Preveri podatke, zaznaj neskladja | REST konektor `io.camunda:http-json:1` | storitev Registries, `POST /api/v1/verifications` |
| `A_ocena` | Oceni vozilo na podlagi fotografij | `agent-vehicle-assessment` | agent za oceno vozila |
| `T_premija` | Izračunaj premijo | REST konektor `io.camunda:http-json:1` | storitev Premium, `POST /api/v1/premiums/calculate` |
| `A_utemelji` | Utemelji ponudbo | `agent-offer-justification` | agent za utemeljitev |
| `T_ponudba` | Sestavi in preveri ponudbo | `create-offer` | storitev Offers |
| `I_ponudba` | Ponudba poslana | `send-offer` | storitev Notifications |
| `T_polica` | Izdaj polico | `issue-policy` | storitev Policies |
| `E_sklenjeno` | Zavarovanje sklenjeno (polica stranki) | `send-policy` | storitev Notifications |
| `S_zavrni` | Obvesti stranko o zavrnitvi | `notify-rejection` | storitev Notifications |
| `E_vodja` | Opozorilo vodji (24 h brez odločitve) | `notify-manager` | storitev Notifications |

Naloge, ki kličejo storitve .NET, izvede REST konektor Camunde (vsebnik `connectors`); zahtevek in rezultat sta zapisana v modelu (vhod `body`, glava `resultExpression`). Ko bodo Applications, Offers, Policies in Notifications izvedene, dobijo njihovi koraki konektor enako. Ostale naloge zdaj izvajajo nadomestki (glej spodaj).

**Spis** odpre konektor na `T_spis`: Applications vlogo prestavi v stanje `V_OBRAVNAVI` in zapiše dogodek `CaseFileCreated` (klicatelj `camunda`); ponoven klic ne spremeni ničesar. Rezultat je `caseFile` (stanje in seznam dokumentov: `id`, `round`, `kind`, `view`). Neznan `applicationId` je incident.

**Preverba** pošlje podatke iz `application` in rezultat zapiše v `verification`. Odziv 503 (nedosegljiv register, vloga V30) konektor pretvori v napako BPMN `REGISTRY_UNAVAILABLE`, ki jo ujame dogodek `B_register`: nastavi `error = "registri"` in `verification = null`, proces gre naprej do pravil in dobi zastavico S1.

**Premija** sestavi zahtevek tako kot kalkulator: moč in prvo registracijo iz registra (iz `verification.mismatches`, če se razlikujeta od vloge), premijski razred iz evidence (`verification.premiumClass`) ali popravka tehnika (`review.corrections.premiumClass`), kasko samo pri `AO+KASKO`, če tehnik ni izbral `brez_kaska`, z zavarovalno vsoto iz ocene vozila ali popravka tehnika. Rezultat je v `premium`.

`D_pot` (Določi zastavice in pot) izvede Camunda sama s tabelo DMN `route` (zahteva tabelo `flags`). `U_pregled` (Preglej primer in odloči) je uporabniška naloga za skupino `tehnik` v Tasklistu z obrazcem `review`: povzetek vloge, zastavice z razlogi, neskladja z dokazi in ocena vozila; tehnik izbere odločitev, po potrebi vnese popravka (premijski razred, vrednost vozila) in utemeljitev. Rezultat je `review` (`decision`, `corrections`, `comment`).

## Sporočila

| Sporočilo | Element | Ključ korelacije |
| --- | --- | --- |
| `application-received` | začetek procesa | `applicationId` (en aktiven proces na vlogo) |
| `supplement-received` | `R_dop` Počakaj na dopolnitev | `=applicationId` |
| `offer-accepted` | `I_sprejem` Ponudba sprejeta | `=applicationId` |

## Spremenljivke, od katerih je odvisna pot

| Spremenljivka | Kdo jo nastavi | Kje se uporabi |
| --- | --- | --- |
| `applicationId` | sporočilo `application-received` | ključ korelacije sporočil |
| `missing` (seznam) | agent za sprejem | `G_dop`: dopolnitev, če ni prazen in je bilo manj kot 3 krogov |
| `supplementRound` (število) | izhod naloge `S_dop`, +1 na krog | `G_dop` |
| `application.insurance.type` | agent za sprejem | `G_kasko`: `"AO+KASKO"` pomeni oceno vozila |
| `flags`, `route`, `rulesVersion` | tabela DMN `route` (izhod `routing`) | `G_zast`: `route = "PREGLED"` gre k tehniku; `flags` je seznam `{code, reason}`, prazen, če zastavic ni |
| `review.decision` | obrazec tehnika | `G_odl`: `potrdi` ali `brez_kaska` → premija, `zahtevaj_dopolnitev` → dopolnitev, `zavrni_neveljavno` → zavrnitev |

Časovniki: 7 dni na dopolnitev (`B_7dni`), 24 ur za odločitev tehnika (`B_24h`, ne prekine naloge), 30 dni za sprejem ponudbe (`I_potek`).

## Tabeli DMN

`route` zahteva `flags`, zato proces kliče samo `route` (naloga `D_pot`, rezultat v `routing`). Opisi zastavic in pragovi so iz razdelka 4.4 konkretizacije; referenčna izvedba je `test-cases/calculator/underwriting/rules.py`.

Vhodi tabele `flags` so spremenljivke procesa:

| Spremenljivka | Kdo jo nastavi | Zastavice |
| --- | --- | --- |
| `verification` | odziv `POST /api/v1/verifications` (Registries); `null`, če register ni dosegljiv | N1–N4, T1, T4, T5 |
| `assessment` (`photoRegistrationMatch`, `kmDeviation`, `damages`, `missingViews`, `value`) | agent za oceno vozila (kasko); `null` brez ocene | N5, N6, T2, T3, Z2 |
| `application.insurance.type` | agent za sprejem | T4 (samo kasko) |
| `confidence` | najnižja zanesljivost, ki jo vrneta agenta | Z1 (< 0,80) |
| `error` | proces, ko agent ali orodje ne uspe | S1 |
| `supplementRound`, `missing` | proces in agent za sprejem | D1 (3 krogi in še manjka) |

Sprememba pragov ali vrstic je nova različica pravil: spremeni tudi `rulesVersion` v tabeli `route` (in kalkulator, z dovoljenjem).

```bash
python -m pytest -q camunda/tests      # Camunda mora teči
```

## Nadomestki (`stubs/`)

Vsebnik `camunda-stubs` izvaja naloge, ki še nimajo izvajalca: `agent-intake`, `request-supplement`, `agent-vehicle-assessment`, `agent-offer-justification`, `create-offer`, `send-offer`, `issue-policy`, `send-policy`, `notify-rejection`, `notify-manager`. Vsak nadomestek zamenja pravi agent ali storitev z istim job type.

- Agenta za sprejem in oceno vozila vrneta, kar za vlogo določa testni primer (`test-cases/data/test_set.json`, samo branje). Testni primer izbere spremenljivka `testCase`, ki jo nastavi oddaja testne vloge (`tests/applications.py`); `applicationId` je `id` iz Applications in testnega primera ne pove. Vrednost vozila agent za oceno dobi iz Registries (`/value-estimates`), kot jo bo dobil pravi agent prek orodja.
- Pred zadnjim krogom dopolnitve testnega primera vrne agent za sprejem nepopolno vlogo, zato proces vpraša stranko.
- Napaka agenta za sprejem iz testnega primera (V33) nastavi `error`; napaka agenta za oceno (V31) nastavi `error = "ocena"` brez ocene. Ko bodo agenti pravi, napake postanejo dogodki napake v modelu, tako kot pri preverbi.
- Storitve, ki še ne obstajajo (ponudba, polica, obvestila), nalogo samo zaključijo.

## Procesni test

`tests/test_process.py` pošlje vseh 12 razvojnih vlog skozi celoten proces: odda prave dokumente vloge v Applications, ob vsaki dopolnitvi naloži dokumente iz mape `supplement_<n>` (če obstaja) in pošlje odgovor, zaključi nalogo tehnika z odločitvijo iz testnega primera in sprejme ponudbo. Primerja zastavice, pot, izid in premijo s pričakovanimi, nato v Applications preveri spis: stanje `V_OBRAVNAVI`, vse naložene dokumente in dnevnik dogodkov (`ApplicationSubmitted`, `CaseFileCreated`, nato `SupplementReceived` za vsak krog z dokumenti).

Poti, ki jih nobena razvojna vloga ne prehodi (imajo jih samo zadržane vloge), test preveri tako, da razvojni vlogi da drugačno odločitev tehnika ali stranke; testni podatki se ne spremenijo:

| Pot | Kot zadržana vloga | Preverjeno na |
| --- | --- | --- |
| tehnik zavrne neveljavno vlogo | V16 | V15 z odločitvijo `zavrni_neveljavno` |
| tehnik zahteva dopolnitev | V17, V20 | V15 z odločitvijo `zahtevaj_dopolnitev` |
| stranka ne odgovori 7 dni | V13 | V09 brez odgovora na zahtevo za dopolnitev |
| vloga oddana dvakrat (ista vloga, ena instanca) | V32 | V01, oddana in zagnana dvakrat |
| tehnik ne odloči v 24 urah (opozorilo vodji) | – | V15 |
| stranka ne sprejme ponudbe v 30 dneh | – | V01 |

Časovnike test sproži s premikom ure Camunde (`PUT /v2/clock`) in jo po vsakem testu ponastavi. Premik ure je v tej sliki Camunde dovoljen; to je primerno samo za lokalno okolje in CI.

```bash
python -m pytest -q camunda/tests/test_process.py   # potreben je celoten sklad z nadomestki
```

## Stanje

| Del | Stanje |
| --- | --- |
| Model se namesti, instanca se zažene, prijava prek Keycloaka | izvedeno, `infra/camunda/smoke_test.py` |
| Tabeli DMN `flags` in `route` | izvedeno, `tests/test_rules.py`: 35 vlog se ujema s kalkulatorjem (V13 se zapre pred pravili) |
| REST konektorji do Registries, Premium in Applications (spis vloge) | izvedeno; razvojne vloge oddajo prave dokumente, test preveri spis in dnevnik dogodkov |
| Zastavica S1, ko register ni dosegljiv (dogodek napake »Register ni dosegljiv« z opombo na diagramu) | izvedeno |
| Obrazec za tehnika | izvedeno (`forms/review.form`) |
| Nadomestki za agente in storitve, ki še ne obstajajo | izvedeno (`stubs/`) |
| Razvojne vloge skozi celoten proces | izvedeno, `tests/test_process.py`: vseh 12, izid in premija na cent |
| Zavrnitev, dopolnitev po pregledu, časovniki 7 dni, 24 ur in 30 dni | izvedeno, `tests/test_process.py` |
| Zastavica S1 ob napaki pravega agenta (dogodki napake na agentnih nalogah) | z agenti |
