# Modeli procesa (Camunda 8)

Izvedljivi modeli procesa sklepanja. Ob vsakem `docker compose up` jih vsebnik `camunda-deploy` namesti v Camundo (skripta `infra/camunda/deploy.sh`). Nespremenjen model ne dobi nove različice.

| Datoteka | Vsebina |
| --- | --- |
| `sklepanje-TO-BE.bpmn` | proces TO-BE, id procesa `underwriting`; isti model je slika 2 v [konkretizaciji](../docs/documents/konkretizacija.md) |
| `underwriting-rules.dmn` | tabeli DMN `flags` (Zastavice, COLLECT) in `route` (Pot, FIRST), različica `pravila-v1` |
| `forms/review.form` | obrazec tehnika za nalogo »Preglej primer in odloči« |
| `stubs/` | nadomestki za agente (vsebnik `camunda-stubs`) |
| `tests/` | testi v tekoči Camundi: tabeli DMN proti kalkulatorju (`test_rules.py`), razvojne vloge skozi celoten proces (`test_process.py`) in pot stranke prek prehoda (`test_customer_journey.py`, odjemalec portala v `portal.py`) |

Model urejaš v [Camunda Modeler](https://camunda.com/download/modeler/). Po spremembi poženi `docker compose up --build -d --wait` in se nova različica namesti. Če se spremeni diagram, ponovno izvozi `docs/bpmn/sklepanje-TO-BE.png`.

Model AS-IS (`docs/bpmn/sklepanje-AS-IS.bpmn`) ni izvedljiv in ostaja v `docs/`.

## Zagon instance

Proces zažene Applications:

1. **Oddaja:** stranka odda dokumente v Applications (portal: `POST /api/v1/me/applications`; testni skript: `POST /api/v1/applications`, glej [services/README.md](../services/README.md)) in dobi `id` vloge.
2. **Zagon procesa:** dispečer outboxa v Applications za dogodek `ApplicationSubmitted` objavi sporočilo `application-received` s ključem korelacije in spremenljivko `applicationId` (ta `id`). Dokler je instanca za vlogo aktivna, ponovno sporočilo z istim ključem ne ustvari nove instance. Ponovna oddaja z istim `Idempotency-Key` vrne isto vlogo, zato dvakrat oddana vloga (V32) ustvari eno vlogo in eno instanco.

Testno vlogo odda pomožni skript iz njenih dokumentov (samo razvojne vloge). Za zunanjo oznako vloge vzame id testnega primera, iz katere nadomestki agentov vedo, za kateri primer odgovarjajo:

```bash
python camunda/tests/applications.py V04     # odda dokumente iz test-documents/development/V04; Applications zažene proces
```

## Naloge (job types)

Vsako servisno nalogo izvede delavec, ki prevzame nalogo z danim tipom.

| Element | Korak | Job type | Izvajalec |
| --- | --- | --- | --- |
| `T_spis` | Ustvari spis vloge | REST konektor `io.camunda:http-json:1` | storitev Applications, `POST /api/v1/applications/{applicationId}/case-file` |
| `A_sprejem` | Izlušči podatke, ugotovi manjkajoče | `agent-intake` | agent za sprejem |
| `S_dop` | Pošlji zahtevo za dopolnitev | REST konektor `io.camunda:http-json:1` | storitev Applications, `POST .../{applicationId}/supplement-request` |
| `T_preveri` | Preveri podatke, zaznaj neskladja | REST konektor `io.camunda:http-json:1` | storitev Registries, `POST /api/v1/verifications` |
| `A_ocena` | Oceni vozilo na podlagi fotografij | `agent-vehicle-assessment` | agent za oceno vozila |
| `T_dok_seznam`, `T_dok_prenos` | podproces `P_dokumenti` Pripravi dokumente za pregled | REST konektor `io.camunda:http-json:1` | storitev Applications, `GET .../{applicationId}/documents` in `GET .../documents/{id}/content` |
| `T_premija` | Izračunaj premijo | REST konektor `io.camunda:http-json:1` | storitev Premium, `POST /api/v1/premiums/calculate` |
| `A_utemelji` | Utemelji ponudbo | `agent-offer-justification` | agent za utemeljitev |
| `T_ponudba` | Sestavi in preveri ponudbo | REST konektor `io.camunda:http-json:1` | storitev Offers, `POST /api/v1/offers` |
| `I_ponudba` | Ponudba poslana | REST konektor `io.camunda:http-json:1` | storitev Applications, `POST .../{applicationId}/offer` |
| `T_polica` | Izdaj polico | REST konektor `io.camunda:http-json:1` | storitev Policies, `POST /api/v1/policies` |
| `E_sklenjeno` | Zavarovanje sklenjeno (polica stranki) | REST konektor `io.camunda:http-json:1` | storitev Applications, `POST .../{applicationId}/policy` |
| `S_zavrni` | Obvesti stranko o zavrnitvi | REST konektor `io.camunda:http-json:1` | storitev Applications, `POST .../{applicationId}/rejection` |
| `E_zaprta` | Vloga zaprta (7 dni brez odgovora) | REST konektor `io.camunda:http-json:1` | storitev Applications, `POST .../{applicationId}/closure` |
| `E_potekla` | Ponudba ni sprejeta (30 dni) | REST konektor `io.camunda:http-json:1` | storitev Applications, `POST .../{applicationId}/offer-expiry` |
| `E_vodja` | Opozorilo vodji (24 h brez odločitve) | REST konektor `io.camunda:http-json:1` | storitev Applications, `POST .../{applicationId}/review-overdue` |

Naloge, ki kličejo storitve .NET, izvede REST konektor Camunde (vsebnik `connectors`); zahtevek in rezultat sta zapisana v modelu (vhod `body`, glava `resultExpression`). Agente privzeto izvajajo nadomestki (glej spodaj); prava agenta za sprejem in oceno vozila tečeta z dodatno datoteko `docker-compose.agents.yml` ([agents/README.md](../agents/README.md)).

**Mejniki za stranko** (`S_dop`, `I_ponudba`, `E_sklenjeno`, `S_zavrni`, `E_zaprta`, `E_potekla`, `E_vodja`) gredo v Applications, ki preveri prehod stanja, shrani posnetek in zapiše dogodek (klicatelj `camunda`); iz Applications jih bo stranka videla v portalu, iz dnevnika dogodkov pa jih bo prebrala Notifications. Ponovljen mejnik z enakimi podatki je brez učinka, nedovoljen prehod je 409 (incident). Zahteva za dopolnitev pove krog, manjkajoče dokumente agenta (`missing`) in, če jo zahteva tehnik, njegov komentar (`requestedBy: tehnik`; to si zapomni izhod naloge `U_pregled` v `supplementRequestedBy`). Zavrnitev stranki pove privzet razlog; komentar tehnika je interni.

**Ponudbo** sestavi Offers iz `premium`, `justification` in `rulesVersion`, z lastnikom vloge (`caseFile.owner`, iz spisa), imenom stranke in vozilom iz `application`; rezultat je `offer` (številka, veljavnost, zneski, `considered`, utemeljitev). Sprejem ponudbe stranka sporoči Offers, ki objavi `offer-accepted`. **Polico** izda Policies za sprejeto ponudbo; rezultat je `policy` (številka, obdobje, ime datoteke). Ker Offers sporočilo procesu objavi pred zapisom sprejema, `T_polica` poskusi 5-krat na 30 s (ostali konektorji 3-krat na 2 s): če zapis sprejema spodleti, ga stranka do takrat ponovi.

**Spis** odpre konektor na `T_spis`: Applications vlogo prestavi v stanje `V_OBRAVNAVI` in zapiše dogodek `CaseFileCreated` (klicatelj `camunda`); ponoven klic ne spremeni ničesar. Rezultat je `caseFile` (stanje, lastnik `owner`, številka stranke `customerNumber`, datum vloge `applicationDate`, zunanja oznaka `externalReference`, kritje, ki ga je stranka izbrala v portalu, `cover` (`type`, `deductible`; `null` pri testnih oddajah), in seznam dokumentov: `id`, `round`, `kind`, `view`). Neznan `applicationId` je incident.

**Številka stranke in datum vloge** nista v dokumentih, zato ju agent za sprejem pusti prazna. Izhod naloge `A_sprejem` ju vpiše v `application` iz spisa (`caseFile`), tudi če bi ju agent vrnil; vsi poznejši koraki berejo `application`. Nova stranka številke nima: `application.customer.id` je »brez številke«, preverba je ne najde kot lastnika vozila in vloga gre k tehniku (zastavica N2, ali N1, če vozila ni v registru).

**Preverba** pošlje podatke iz `application` in rezultat zapiše v `verification`. Odziv 503 (nedosegljiv register, vloga V30) konektor pretvori v napako BPMN `REGISTRY_UNAVAILABLE`, ki jo ujame dogodek `B_register`: nastavi `error = "registri"` in `verification = null`, proces gre naprej do pravil in dobi zastavico S1.

Odziv 400 pomeni, da vlogi manjkajo podatki za preverbo: agent za sprejem ni uspel ali vloga po treh krogih še ni popolna. Konektor ga pretvori v napako `APPLICATION_INCOMPLETE`, ki jo ujame dogodek `B_nepopolno`: `verification = null`, vloga gre k tehniku z zastavico S1 oziroma D1. Če razloga še ni (`error` in `missing` sta prazna), nastavi `error = "nepopolni_podatki"`, da vloga brez preverbe nikoli ne gre po samodejni poti.

**Premija** sestavi zahtevek tako kot kalkulator: moč in prvo registracijo iz registra (iz `verification.mismatches`, če se razlikujeta od vloge), premijski razred iz evidence (`verification.premiumClass`) ali popravka tehnika (`review.corrections.premiumClass`), kasko samo pri `AO+KASKO` (kritje stranke iz portala ima prednost pred izluščenim), če tehnik ni izbral `brez_kaska`, s franšizo iz istega kritja, z zavarovalno vsoto iz ocene vozila ali popravka tehnika. Rezultat je v `premium`.

`D_pot` (Določi zastavice in pot) izvede Camunda sama s tabelo DMN `route` (zahteva tabelo `flags`). `U_pregled` (Preglej primer in odloči) je uporabniška naloga za skupino `tehnik` v Tasklistu z obrazcem `review`: povzetek vloge, zastavice z razlogi, neskladja z dokazi, ocena vozila (vrednost, stanje, registrska oznaka, kilometri, manjkajoči pogledi, poškodbe), fotografije in dokumenti stranke; tehnik izbere odločitev, po potrebi vnese popravka (premijski razred, vrednost vozila) in utemeljitev. Rezultat je `review` (`decision`, `corrections`, `comment`).

**Dokumenti v obrazcu.** Tasklist pokaže samo dokumente iz Camundine shrambe, slike z drugih naslovov blokira. Zato podproces `P_dokumenti` pred nalogo tehnika prebere seznam dokumentov vloge (vključno z dopolnitvami, ki jih v `caseFile.documents` ni) in vsakega prenese v shrambo (vhod konektorja `storeResponse`). Rezultat je `reviewDocuments`: seznam `{kind, view, round, document}`. Konektor dokumentu ne pripiše imena, obrazec pa brez njega predogleda ne pokaže, zato ime doda model (`metadata.fileName`). Fotografije in PDF so vidni v obrazcu, besedilo vloge je za prenos.

Če priprava po treh poskusih ne uspe, jo prekine dogodek `B_dokumenti` (napaka BPMN `DOCUMENTS_UNAVAILABLE`): `reviewDocuments` je prazen, tehnik nalogo vseeno dobi, obrazec pa pove, da predogleda ni. Izvirniki ostanejo v Applications; kopije so v volumnu `camunda-documents` ([infra/README.md](../infra/README.md#camunda)).

## Sporočila

| Sporočilo | Element | Ključ korelacije | Objavi |
| --- | --- | --- | --- |
| `application-received` | začetek procesa | `applicationId` (en aktiven proces na vlogo) | Applications (dispečer, po `ApplicationSubmitted`) |
| `supplement-received` | `R_dop` Počakaj na dopolnitev | `=applicationId` | Applications (dispečer, po `SupplementReceived`) |
| `offer-accepted` | `I_sprejem` Ponudba sprejeta | `=applicationId` | Offers (sprejem stranke) |

Storitvi objavljata s svojima odjemalcema v Keycloaku (`applications`, `offers`; vloga Camunde `connectors`). Dispečer dogodek označi šele, ko Camunda sporočilo sprejme; ob izpadu Camunde poskuša znova, po vrsti dogodkov.

## Spremenljivke, od katerih je odvisna pot

| Spremenljivka | Kdo jo nastavi | Kje se uporabi |
| --- | --- | --- |
| `applicationId` | sporočilo `application-received` | ključ korelacije sporočil |
| `missing` (seznam) | agent za sprejem | `G_dop`: dopolnitev, če ni prazen in je bilo manj kot 3 krogov |
| `supplementRound` (število) | izhod naloge `S_dop`, +1 na krog | `G_dop` |
| `supplementRequestedBy` | izhod naloge `U_pregled` (`tehnik` ob odločitvi `zahtevaj_dopolnitev`); `S_dop` ga pobriše | `S_dop`: kdo zahteva dopolnitev |
| `caseFile.cover` (`type`, `deductible`) | `T_spis` iz Applications: kritje, ki ga je stranka izbrala v portalu; `null` pri testnih oddajah | ima prednost pred `application.insurance` v `G_kasko`, `D_pot` in `T_premija` |
| `application.insurance.type` | agent za sprejem (iz besedila vloge) | `G_kasko`: `"AO+KASKO"` pomeni oceno vozila (če stranka kritja ni izbrala) |
| `flags`, `route`, `rulesVersion` | tabela DMN `route` (izhod `routing`) | `G_zast`: `route = "PREGLED"` gre k tehniku; `flags` je seznam `{code, reason}`, prazen, če zastavic ni |
| `reviewDocuments` | podproces `P_dokumenti` | obrazec `review`: fotografije in dokumenti; na pot ne vpliva |
| `missingForPremium` (seznam) | vhod naloge `U_pregled` | obrazec `review`: če ni prazen, premije ni mogoče izračunati, zato `potrdi` in `brez_kaska` nista med možnostmi |
| `review.decision` | obrazec tehnika | `G_odl`: `potrdi` ali `brez_kaska` → premija, `zahtevaj_dopolnitev` → dopolnitev (obrazec jo ponudi samo pred tretjim krogom), `zavrni_neveljavno` → zavrnitev |

Časovniki: 7 dni na dopolnitev (`B_7dni`), 24 ur za odločitev tehnika (`B_24h`, ne prekine naloge), 30 dni za sprejem ponudbe (`I_potek`: ob začetku dneva po `validUntil` ponudbe po slovenskem času, zato ponudba velja ves zadnji dan, kot piše v ponudbi in sporočilu stranki).

## Tabeli DMN

`route` zahteva `flags`, zato proces kliče samo `route` (naloga `D_pot`, rezultat v `routing`). Opisi zastavic in pragovi so iz razdelka 4.4 konkretizacije; referenčna izvedba je `test-cases/calculator/underwriting/rules.py`.

Vhodi tabele `flags` so spremenljivke procesa:

| Spremenljivka | Kdo jo nastavi | Zastavice |
| --- | --- | --- |
| `verification` | odziv `POST /api/v1/verifications` (Registries); `null`, če register ni dosegljiv | N1–N4, T1, T4, T5 |
| `assessment` (`photoRegistrationMatch`, `kmDeviation`, `damages`, `missingViews`, `value`) | agent za oceno vozila (kasko); `null` brez ocene | N5, N6, T2, T3, Z2 |
| `application.insurance.type` | agent za sprejem; `D_pot` ga nadomesti s kritjem stranke (`caseFile.cover`), če ga je izbrala | T4 (samo kasko) |
| `confidence` | najnižja zanesljivost, ki jo vrneta agenta | Z1 (< 0,80) |
| `error` | proces, ko agent ali orodje ne uspe | S1 |
| `supplementRound`, `missing` | proces in agent za sprejem | D1 (3 krogi in še manjka) |

Sprememba pragov ali vrstic je nova različica pravil: spremeni tudi `rulesVersion` v tabeli `route` (in kalkulator, z dovoljenjem).

```bash
python -m pytest -q camunda/tests      # Camunda mora teči
```

## Nadomestki (`stubs/`)

Vsebnik `camunda-stubs` izvaja naloge agentov: `agent-intake`, `agent-vehicle-assessment`, `agent-offer-justification`. Vsak nadomestek zamenja pravi agent z istim job type: z `docker-compose.agents.yml` nadomestek izvaja samo še `agent-offer-justification` (nastavitev `STUB_JOB_TYPES`), prvi dve nalogi pa prava agenta. Privzeto in v CI tečejo nadomestki, zato so procesni testi ponovljivi.

- Agenta za sprejem in oceno vozila vrneta, kar za vlogo določa testni primer (`test-cases/data/test_set.json`, samo branje). Testni primer je zunanja oznaka vloge (`caseFile.externalReference`), ki jo nastavi oddaja testne vloge (`tests/applications.py`); prednost ima spremenljivka procesa `testCase`. Vloga iz portala zunanje oznake nima, zato je zanjo do pravih agentov incident, razen če ji test nastavi `testCase` (`tests/test_customer_journey.py`). Vrednost vozila agent za oceno dobi iz Registries (`/value-estimates`), kot jo bo dobil pravi agent prek orodja.
- Pred zadnjim krogom dopolnitve testnega primera vrne agent za sprejem nepopolno vlogo, zato proces vpraša stranko.
- Napaka agenta za sprejem iz testnega primera (V33) nastavi `error`; napaka agenta za oceno (V31) nastavi `error = "ocena"` brez ocene. Prava agenta naredita enako: ob napaki modela nalogo zaključita z `error` (npr. `model_ocena`), zato dogodki napake v modelu niso potrebni.

## Procesni test

`tests/test_process.py` pošlje vseh 12 razvojnih vlog skozi celoten proces: odda prave dokumente vloge v Applications (ta zažene proces), ob vsaki zahtevi za dopolnitev naloži dokumente iz mape `supplement_<n>` (Applications nadaljuje proces), zaključi nalogo tehnika z odločitvijo iz testnega primera in sprejme ponudbo prek Offers (notranja pot, testne vloge nimajo lastnika). Primerja zastavice, pot, izid in premijo s pričakovanimi, nato preveri, kar vidi stranka: v Applications končno stanje (npr. `SKLENJENO`), vse naložene dokumente in dnevnik dogodkov (`ApplicationSubmitted`, `CaseFileCreated`, za vsak krog `SupplementRequested` in `SupplementReceived`, nato mejniki izida, npr. `OfferSent`, `OfferAccepted`, `PolicyIssued`), v Offers sprejeto ponudbo s premijo procesa in v Policies polico zanjo. Pri vlogah s pregledom preveri še, da ima obrazec tehnika vse dokumente vloge z enako vsebino.

Številke stranke in datuma ni v dokumentih, zato ju `tests/applications.py` ob oddaji pošlje iz testnega primera. Datum mora biti iz testnega primera: starosti in obdobja se štejejo od njega, zato bi se z današnjim datumom pričakovani rezultati sčasoma spremenili (prvi januarja 2027).

Poti, ki jih nobena razvojna vloga ne prehodi (imajo jih samo zadržane vloge), test preveri tako, da razvojni vlogi da drugačno odločitev tehnika ali stranke; testni podatki se ne spremenijo:

| Pot | Kot zadržana vloga | Preverjeno na |
| --- | --- | --- |
| tehnik zavrne neveljavno vlogo | V16 | V15 z odločitvijo `zavrni_neveljavno` |
| tehnik zahteva dopolnitev | V17, V20 | V15 z odločitvijo `zahtevaj_dopolnitev` |
| stranka ne odgovori 7 dni | V13 | V09 brez odgovora na zahtevo za dopolnitev |
| vloga oddana dvakrat (ista vloga, ena instanca) | V32 | V01, oddana in zagnana dvakrat |
| tehnik ne odloči v 24 urah (opozorilo vodji) | – | V15 |
| stranka ne sprejme ponudbe v 30 dneh | – | V01 |
| dokumentov za obrazec ni mogoče pripraviti | – | instanca, zagnana pri `P_dokumenti` z neznano vlogo |
| nova stranka brez številke gre v pregled | – | V01, oddana brez `customerNumber` |
| vlogi manjkajo podatki za preverbo (agent odpove, trije krogi, brez razloga) | – | instanca, zagnana pri `T_preveri` z nepopolno vlogo |

Časovnike test sproži s premikom ure Camunde (`PUT /v2/clock`) in jo po vsakem testu ponastavi. Premik ure je v tej sliki Camunde dovoljen; to je primerno samo za lokalno okolje in CI.

```bash
python -m pytest -q camunda/tests/test_process.py   # potreben je celoten sklad z nadomestki
```

## Pot stranke prek prehoda

`tests/test_customer_journey.py` gre skozi vlogo V04 tako kot portal, vse prek prehoda `http://localhost:8090`:

1. stranka `stranka1` se prijavi v Keycloak (authorization code s PKCE) in se poveže na hub `/hubs/customer` (negotiate, nato WebSocket z žetonom v poizvedbi);
2. odda dokumente iz `test-documents/development/V04/submission` (`/api/v1/me/applications`); v obrazcu izbere samo AO, čeprav besedilo vloge prosi za AO in kasko;
3. test instanci nastavi `testCase = V04`; če je nadomestek nalogo prevzel prej, razreši njegov incident;
4. v živo dobi korak `spis`, `OfferReady` samo za AO (premija AO iz testnega primera, kasko 0,00) in sporočilo `offer`, prenese ponudbo kot PDF (Offers) in jo sprejme;
5. dobi `PolicyIssued` in sporočilo `policy`, prenese polico kot PDF (Policies), vloga je `SKLENJENO`, sporočili sta po vrsti (najnovejše prvo) in eno označi kot prebrano;
6. proces se konča.

Koraka `podatki` in `vozilo` nastaneta iz zapisov agentov (prek MCP), ki jih nadomestki ne pišejo, zato ju test še ne pričakuje. Drugi test preveri, da prehod brez žetona vrne 401 in da interne poti ne spusti (404).

```bash
python -m pytest -q camunda/tests/test_customer_journey.py   # celoten sklad, tudi prehod
```

## Stanje

| Del | Stanje |
| --- | --- |
| Model se namesti, Applications zažene instanco ob oddaji, prijava prek Keycloaka | izvedeno, `infra/camunda/smoke_test.py` |
| Tabeli DMN `flags` in `route` | izvedeno, `tests/test_rules.py`: 35 vlog se ujema s kalkulatorjem (V13 se zapre pred pravili) |
| REST konektorji do Registries, Premium, Applications (spis vloge in mejniki), Offers in Policies | izvedeno; razvojne vloge oddajo prave dokumente, test preveri stanje, dnevnik dogodkov, ponudbo in polico |
| Applications zažene in nadaljuje proces (dispečer outboxa), Offers sporoči sprejem ponudbe | izvedeno |
| Zastavica S1, ko register ni dosegljiv (dogodek napake »Register ni dosegljiv« z opombo na diagramu) | izvedeno |
| Obrazec za tehnika s fotografijami in dokumenti | izvedeno (`forms/review.form`, podproces `P_dokumenti`), `tests/test_process.py` |
| Nadomestki za agente | izvedeno (`stubs/`) |
| Razvojne vloge skozi celoten proces | izvedeno, `tests/test_process.py`: vseh 12, izid in premija na cent |
| Zavrnitev, dopolnitev po pregledu, časovniki 7 dni, 24 ur in 30 dni | izvedeno, `tests/test_process.py` |
| Pot stranke prek prehoda (prijava, hub SignalR, oddaja, ponudba, sprejem, polica, sporočila) | izvedeno, `tests/test_customer_journey.py` |
| Prava agenta za sprejem in oceno vozila | izvedeno (`agents/`), ob napaki zaključita nalogo z `error` in vloga dobi zastavico S1; agent za utemeljitev ponudbe še ni |
