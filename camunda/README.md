# Modeli procesa (Camunda 8)

Izvedljivi modeli procesa sklepanja. Ob vsakem `docker compose up` jih vsebnik `camunda-deploy` namesti v Camundo (skripta `infra/camunda/deploy.sh`). Nespremenjen model ne dobi nove različice.

| Datoteka | Vsebina |
| --- | --- |
| `sklepanje-TO-BE.bpmn` | proces TO-BE, id procesa `underwriting`; isti model je slika 2 v [konkretizaciji](../docs/documents/konkretizacija.md) |
| `underwriting-rules.dmn` | tabeli DMN `flags` (Zastavice, COLLECT) in `route` (Pot, FIRST), različica `pravila-v1` |
| `tests/` | testi tabel DMN proti kalkulatorju (pytest, v tekoči Camundi) |

Model urejaš v [Camunda Modeler](https://camunda.com/download/modeler/). Po spremembi poženi `docker compose up --build -d --wait` in se nova različica namesti. Če se spremeni diagram, ponovno izvozi `docs/bpmn/sklepanje-TO-BE.png`.

Model AS-IS (`docs/bpmn/sklepanje-AS-IS.bpmn`) ni izvedljiv in ostaja v `docs/`.

## Zagon instance

Instanco zažene sporočilo `application-received`. Ključ korelacije je `applicationId`. Dokler je instanca za vlogo aktivna, ponovno sporočilo z istim ključem ne ustvari nove instance (vloga V32, dvakrat oddana vloga).

REST API zahteva žeton (glej [infra/README.md](../infra/README.md#camunda)):

```bash
curl -X POST localhost:8080/v2/messages/publication -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' -d '{
  "name": "application-received", "correlationKey": "V01", "variables": { "applicationId": "V01" } }'
```

## Naloge (job types)

Vsako servisno nalogo izvede delavec, ki prevzame nalogo z danim tipom.

| Element | Korak | Job type | Izvajalec |
| --- | --- | --- | --- |
| `T_spis` | Ustvari spis vloge | `create-application` | storitev Applications |
| `A_sprejem` | Izlušči podatke, ugotovi manjkajoče | `agent-intake` | agent za sprejem |
| `S_dop` | Pošlji zahtevo za dopolnitev | `request-supplement` | storitev Notifications |
| `T_preveri` | Preveri podatke, zaznaj neskladja | `verify-application` | storitev Registries |
| `A_ocena` | Oceni vozilo na podlagi fotografij | `agent-vehicle-assessment` | agent za oceno vozila |
| `T_premija` | Izračunaj premijo | `calculate-premium` | storitev Premium |
| `A_utemelji` | Utemelji ponudbo | `agent-offer-justification` | agent za utemeljitev |
| `T_ponudba` | Sestavi in preveri ponudbo | `create-offer` | storitev Offers |
| `I_ponudba` | Ponudba poslana | `send-offer` | storitev Notifications |
| `T_polica` | Izdaj polico | `issue-policy` | storitev Policies |
| `E_sklenjeno` | Zavarovanje sklenjeno (polica stranki) | `send-policy` | storitev Notifications |
| `S_zavrni` | Obvesti stranko o zavrnitvi | `notify-rejection` | storitev Notifications |
| `E_vodja` | Opozorilo vodji (24 h brez odločitve) | `notify-manager` | storitev Notifications |

Naloge, ki kličejo storitve .NET, bodo izvedene z REST konektorjem Camunde (vsebnik `connectors`). Takrat se job type zamenja s tipom konektorja, zgornja tabela pa ostane opis koraka.

`D_pot` (Določi zastavice in pot) izvede Camunda sama s tabelo DMN `route` (zahteva tabelo `flags`). `U_pregled` (Preglej primer in odloči) je uporabniška naloga za skupino `tehnik` v Tasklistu.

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

## Stanje

| Del | Stanje |
| --- | --- |
| Model se namesti, instanca se zažene in čaka na prvi nalogi | izvedeno, `infra/camunda/smoke_test.py` |
| Tabeli DMN `flags` in `route` | izvedeno, `tests/test_rules.py`: 35 vlog se ujema s kalkulatorjem (V13 se zapre pred pravili) |
| REST konektorji do Registries in Premium | načrtovano |
| Nadomestki za agente in storitve, ki še ne obstajajo | načrtovano |
| Obrazec za tehnika | načrtovano |
| Zastavica S1 ob napaki agenta ali orodja (dogodek napake v modelu) | načrtovano |
