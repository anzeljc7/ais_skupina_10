# Načrt izvedbe agenta za sprejem

Stanje (20. 12. 2026): faza 1 izvedena (`agents/intake/`, `docker-compose.agents.yml`); fazi 2 in 3 še nista. Podlaga so razdelki 4.2, 4.3 in 5 [konkretizacije](konkretizacija.md) ter [načrt strežnikov MCP](nacrt-mcp.md).

Agent za sprejem je prvi pravi agent. Prevzame nalogo `A_sprejem` (job type `agent-intake`), ki jo zdaj izvaja nadomestek v `camunda/stubs/worker.py`. Iz dokumentov stranke izlušči podatke vloge, ugotovi manjkajoče in rezultat zapiše v Applications.

## Odločitve

| Vprašanje | Odločitev |
| --- | --- |
| Dostop do modela | API, združljiv z OpenAI (`/v1/chat/completions`). Model izberejo tri nastavitve: `LLM_BASE_URL`, `LLM_MODEL`, `LLM_API_KEY`. Zamenjava modela ali prehod na LLM gateway predmeta ne zahteva spremembe kode |
| Prva različica modela | OpenRouter, `qwen/qwen3.5-9b` (model z vidom); `LLM_BASE_URL=https://openrouter.ai/api/v1`, ključ `LLM_API_KEY` je v `.env` (primer v `.env.example`). Zahtevki gredo samo ponudnikom, ki podatkov ne zbirajo |
| Ogrodje | LangGraph 1.2 in `langchain-openai` (`ChatOpenAI` z `base_url`) |
| Mapa | `agents/intake/` v korenu; vsak agent svoj vsebnik |
| Izvajanje | delavec Camunde prek REST (`/v2/jobs/activation`, `/v2/jobs/{key}/completion`), enako kot nadomestek; ena naloga naenkrat |
| `applicationId` | iz spremenljivk naloge Camunde, nikoli iz modela |
| Orodja | samo `preberi_vlogo` in `zapisi_izluscene_podatke` prek `mcp-applications` z žetonom odjemalca `agent-intake` |
| Žeton za Camundo | delavec nalogo prevzame in zaključi z žetonom odjemalca `camunda-automation`, enako kot nadomestek. Odjemalec `agent-intake` ima občinstvo samo `mcp-applications`, zato ga za Camundo ni mogoče uporabiti. Lasten odjemalec za delavce agentov je mogoč pozneje (sprememba realma, `docker compose down -v`) |
| Izhod naloge | enak kot pri nadomestku: `application`, `missing`, `confidence`, `error`; model BPMN in tabele DMN se ne spremenijo |
| Šifrant manjkajočega | `missing` vsebuje samo kode z zaprtega seznama: dokumenti (`prometno_dovoljenje`, `potrdilo`), pogledi pri kasku (`fotografija_spredaj`, `fotografija_zadaj`, `fotografija_levo`, `fotografija_desno`, `fotografija_stevec`) in ključna polja, ki jih ni ali niso berljiva (imena polj sheme, npr. `vehicle.vin`). Kode so enake kot v testnih podatkih. Besedilo za stranko iz kod sestavi zahteva za dopolnitev (`request-supplement`), ne agent |
| Nadomestek in CI | agent teče samo z dodatno datoteko: `docker compose -f docker-compose.yml -f docker-compose.agents.yml up --build -d --wait`. Ta doda storitev `agent-intake` in nadomestku z nastavitvijo `STUB_JOB_TYPES` odvzame `agent-intake`. Brez nje (privzeto in v CI) nalogo izvaja nadomestek, zato procesni testi (`camunda/tests`) ostanejo ponovljivi. Agent ima svoje teste: enotske s ponarejenim modelom (tudi v CI) in merjenje C2 na računalniku z modelom |
| Čas naloge | 10 minut (`timeout` ob prevzemu naloge). Če agent v tem času ne zaključi, Camunda nalogo ponudi znova |
| Razvoj in merjenje | samo razvojne vloge (`test-documents/development/`), nikoli `held-out/` |

## Graf

Pot določa koda, model samo izpolni shemo (konkretizacija, 4.3).

| Vozlišče | Vrsta | Kaj naredi |
| --- | --- | --- |
| `preberi` | koda | pokliče `preberi_vlogo`; dokumente razvrsti po vrsti (vloga, prometno dovoljenje, potrdilo, sporočila) in krogu |
| `izlusci` | model | iz vsakega dokumenta izpolni del sheme `Extraction` (iz `mcp-servers/applications/records.py`); slike gredo modelu kot slike |
| `preveri` | koda | validacija sheme; vrednost, ki je ni v besedilnem dokumentu, postane `null`; ob neveljavnem izhodu ponovitev (največ 2) |
| `manjkajoce` | koda | sestavi seznam `missing` iz praznih ključnih polj in manjkajočih dokumentov; pri kasku doda manjkajoče poglede iz povzetka `preberi_vlogo` |
| `zapisi` | koda | pokliče `zapisi_izluscene_podatke` in vrne izhod naloge |

**Klici modela.** En klic na dokument (vloga s sporočili, prometno dovoljenje, potrdilo), kar je manjša shema in lažja naloga za majhen model. Koda šteje klice in ustavi agenta pri 6 na nalogo, ponovitve vključno.

**Preverjanje vrednosti.** Pri besedilnih dokumentih (`vloga.txt`, `sporocilo.txt`, PDF z besedilom) koda preveri, da se izluščena VIN, registrska oznaka in datumi (po normalizaciji zapisa) pojavijo v besedilu. Pri slikah tega ne more, zato se zanese na zanesljivost, ki jo vrne model.

**Neuspeh.** Neveljaven izhod po 2 ponovitvah, preseženih 6 klicev ali nedosegljiv model: naloga se konča z `error` (zastavica S1, pregled tehnika), ne z napako delavca. Nedosegljiv strežnik MCP ali Camunda: naloga se ne zaključi in Camunda jo po izteku časa ponudi znova.

**Vsebina dokumentov je podatek.** Sistemsko navodilo to pove izrecno; izhod je vedno samo shema, agent nima orodja, ki bi pisalo kamor koli razen v izluščene podatke.

## Faza 1: ogrodje brez modela

- [x] `agents/intake/`: delavec Camunde (žeton `camunda-automation`), žeton `agent-intake` za MCP, odjemalec MCP (Streamable HTTP, `mcp==2.3.0`), graf z nadomestnim modelom, ki vrne prazno shemo.
- [x] Dockerfile in storitev `agent-intake` v `docker-compose.agents.yml`. Nadomestek dobi nastavitev `STUB_JOB_TYPES` (privzeto vse naloge kot zdaj).
- [x] `LLM_BASE_URL`, `LLM_MODEL`, `LLM_API_KEY` v `.env.example`; skrivnosti `AGENT_INTAKE_CLIENT_SECRET` in `CAMUNDA_AUTOMATION_CLIENT_SECRET` že obstajata.
- [x] Testi grafa brez modela (pytest, ponarejen model in ponarejen strežnik MCP).

**Končano, ko** vloga V01 prek prave naloge Camunde, pravih orodij MCP in nadomestnega modela pride do zapisa v Applications in do dopolnitve (ker so vsi podatki prazni). Izvedeno: `test-cases/evidence/agent-intake-e2e.txt` (proces čaka na dopolnitev v `R_dop`), enotski testi v `test-cases/evidence/agent-intake-test.txt`.

## Faza 2: model

- [ ] Vozlišče `izlusci` s `ChatOpenAI` na `LLM_BASE_URL`; strukturiran izhod po shemi; slike kot `image_url` (base64).
- [ ] Preverjanje vrednosti, ponovitve, omejitev 6 klicev.
- [ ] Beleženje klicev in tokenov na vlogo (konkretizacija: poraba modela).

**Končano, ko** agent na vseh 12 razvojnih vlogah konča nalogo brez napake delavca in nobena vrednost VIN ali registrske oznake ni izmišljena.

## Faza 3: merjenje C2

- [ ] Skripta, ki razvojne vloge odda prek `camunda/tests/applications.py`, počaka na zapis izluščenih podatkov in ga primerja s pričakovanimi (`test-cases/data/test_set.json`, samo branje) na ključnih poljih iz konkretizacije.
- [ ] Rezultat v `test-cases/evidence/agent-intake-eval.txt` (model, čas na vlogo, delež pravilnih polj, polja z napako).

**Končano, ko** je rezultat zapisan. Cilj C2 je vsaj 95 %; z lokalnim 9B modelom ga morda ne dosežemo, rezultat pa pokaže, kje so napake.

## Faza 4: dokumentacija

- [ ] Posodobljeni `camunda/README.md`, `CLAUDE.md`, preglednica stanja v konkretizaciji in ta načrt.

## Odprta vprašanja

1. **Hitrost in razmišljanje.** Model teče pri ponudniku na OpenRouterju, zato je čas odvisen od ponudnika in ga je treba izmeriti. Model `qwen3.5` privzeto »razmišlja«; to izklopimo, če ne izboljša ekstrakcije.
2. **Strukturiran izhod.** OpenRouter podpira `response_format` s shemo JSON, vendar je vsi ponudniki ne uveljavijo strogo; LLM gateway predmeta je morda ne podpira. Agent zato izhod vedno validira sam s Pydanticom in ga ob napaki ponovi.

## Potem

Isti vzorec (delavec, graf, nastavitve modela) uporablja agent za oceno vozila; skupna koda je v `agents/common/` ([agents/README.md](../../agents/README.md)). Prevzame ga še agent za utemeljitev ponudbe.
