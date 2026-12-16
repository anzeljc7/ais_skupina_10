# Načrt izvedbe strežnikov MCP

Stanje (16. 12. 2026): faze 1, 2 in 3 so izvedene, ostali sta načrtovani. Podlaga so razdelki 4.2, 4.3, 4.5 in 5.2 [konkretizacije](konkretizacija.md).

Izvedemo dva strežnika v Pythonu (MCP SDK), ki agentom odpreta orodja nad obstoječima storitvama REST: `mcp-registries` in `mcp-applications`. Začnemo z `mcp-registries`, ker ima eno samo orodje in le bere. Na njem enkrat uredimo žetone, Docker in teste, nato vzorec ponovimo.

## Odločitve

| Vprašanje | Odločitev |
| --- | --- |
| Identiteta agentov | trije odjemalci v Keycloaku, po eden na agenta; nadomestijo skupnega odjemalca `agents` |
| Pravice agentov | »obsegi žetona« iz konkretizacije so vloge odjemalcev (client roles) `mcp-applications` in `mcp-registries` v Keycloaku; žeton jih nosi v `resource_access`, strežnik pa v `aud`. Lastni client scopes bi zahtevali prepis vseh vgrajenih v datoteko realma |
| Transport | Streamable HTTP |
| Različica SDK | `mcp==2.3.0` |
| Mapa | `mcp-servers/` v korenu (`registries/`, `applications/`, `common/` za žetone); vsak strežnik svoj vsebnik, ločen od storitve .NET; ista instanca streže vsem agentom |
| `applicationId` | določi ga koda agenta iz naloge Camunde, nikoli model |
| Premija in utemeljitev | predlog: zapisa v Applications, izvedena zadnja (faza 4) |

**Zakaj premija in utemeljitev tudi zunaj Camunde.** Za sam potek procesa to ni nujno, ker sta obe že spremenljivki procesa. Razlogi za zapis:

- orodje `preberi_premijo` potrebuje vir; branje iz Camunde bi strežniku MCP odprlo dostop do procesnega stroja;
- preverjanje zneskov v utemeljitvi dobi nespremenljiv zapis z različico;
- dnevnik dogodkov v Applications vsebuje vse korake vloge.

Preprostejša možnost: delavec dobi premijo iz naloge Camunde in utemeljitev vrne ob zaključku naloge. Shramba potem ni potrebna, odpadeta pa dve orodji iz konkretizacije. Ko bo izvedena storitev Offers, bo lastnica končne ponudbe; zapisa ostaneta kot dokaz, kaj je agent videl in napisal.

## Orodja

| Strežnik | Orodje | Agent | Zaledje |
| --- | --- | --- | --- |
| `mcp-registries` | `oceni_vrednost` | ocena vozila | obstaja: `GET /vehicles/{registration}`, `POST /value-estimates` |
| `mcp-applications` | `preberi_vlogo` | sprejem | obstaja: dokumenti in vsebina |
| `mcp-applications` | `zapisi_izluscene_podatke` | sprejem | obstaja: `PUT /extraction` |
| `mcp-applications` | `preberi_podatke` | ocena vozila, utemeljitev | obstaja: `GET /extraction` |
| `mcp-applications` | `preberi_fotografije` | ocena vozila | obstaja: dokumenti vrste `fotografija` |
| `mcp-applications` | `zapisi_oceno_vozila` | ocena vozila | obstaja: `PUT /vehicle-assessment` |
| `mcp-applications` | `preberi_premijo` | utemeljitev | **manjka** (faza 4) |
| `mcp-applications` | `predlagaj_utemeljitev` | utemeljitev | **manjka** (faza 4) |

Preverba podatkov, škodno dogajanje in izračun premije namenoma niso orodja.

## Faza 1: Keycloak

| Odjemalec | Vloge `mcp-applications` | Vloge `mcp-registries` |
| --- | --- | --- |
| `agent-intake` | `documents:read`, `extraction:write` | – |
| `agent-assessment` | `extraction:read`, `photos:read`, `assessment:write` | `value:read` |
| `agent-justification` | `extraction:read`, `premium:read`, `justification:write` | – |

- [x] Trije odjemalci (client credentials), vsak s svojo skrivnostjo in vlogo `agent`; odstranjen `agents`.
- [x] Vloge za orodja in občinstvo za vsak strežnik. Žeton agenta velja samo pri strežnikih, kjer ima agent vloge (pri `agent-assessment` torej pri obeh).
- [x] Posodobljeni `ais10-realm.json`, `docker-compose.yml`, `.env.example`, `infra/keycloak/smoke-test.sh`, `infra/README.md`.

**Končano, ko** smoke test potrdi, da vsak odjemalec dobi svoje vloge in nobene druge.

> Ponovni uvoz realma zahteva `docker compose down -v`, ki **pobriše vse lokalne podatke** (PostgreSQL in Camunda). To morajo narediti vsi člani ekipe.

## Faza 2: `mcp-registries`

- [x] Skupni modul za žetone: podpis, izdajatelj, občinstvo, veljavnost in vloga ob vsakem klicu. Ključi se berejo prek `http://keycloak:8080`, izdajatelj ostane `http://localhost:8180/realms/ais10`.
- [x] Orodje `oceni_vrednost(registration, km, condition, asOf)`: poišče vozilo, nato pokliče `/value-estimates`.
- [x] Dockerfile, storitev v Compose, preverjanje zdravja, opravilo v CI.
- [x] Rezultati testov v `test-cases/evidence/`.

**Končano, ko** uspejo testi: pravilna vrednost, neznano vozilo, nedosegljiv register (503), manjkajoč ali potekel žeton, napačno občinstvo, manjkajoča vloga.

## Faza 3: `mcp-applications`, prvih pet orodij

- [x] Branje: `preberi_vlogo`, `preberi_podatke`, `preberi_fotografije`.
- [x] Pisanje: `zapisi_izluscene_podatke`, `zapisi_oceno_vozila`.
- [x] `preberi_vlogo` vrne vsebino dokumentov, za fotografije pa samo seznam priloženih pogledov (agent za sprejem preverja prisotnost, ne kakovosti).
- [x] Fotografije in skeni se vrnejo kot slikovna vsebina; prevelike se pomanjšajo (najdaljša stranica 2000 px). Stran PDF z besedilom se vrne kot besedilo, stran brez njega kot slika.
- [x] `X-Actor` se nastavi iz preverjenega žetona, ne iz argumenta orodja.
- [x] Testi samo na razvojnih vlogah, nikoli na `held-out/`.

**Končano, ko** je vsaka kombinacija agenta in orodja preizkušena kot dovoljena ali zavrnjena in ponovljen zapis ne ustvari nove različice.

## Faza 4: premija in utemeljitev

- [ ] Migracija `0002_…` z novima vrstama zapisa, endpointi, validacija, dogodki in testi xUnit.
- [ ] Korak procesa za »Izračunaj premijo«, ki premijo zapiše v Applications. Spremeni se diagram BPMN, zato ponovno izvozi `docs/bpmn/sklepanje-TO-BE.png`.
- [ ] Orodji `preberi_premijo` in `predlagaj_utemeljitev`.

**Končano, ko** vseh 12 razvojnih vlog še vedno uspešno preide celoten proces in je premija v dnevniku dogodkov.

## Faza 5: zaprtje obvoza in dokumentacija

Storitve .NET sprejemajo klice brez žetona, zato bi agent lahko strežnika MCP obšel.

- [ ] Agenti v ločenem omrežju Docker: dosežejo strežnika MCP, Keycloak, Camundo in LLM gateway, storitev .NET pa ne.
- [ ] Posodobljeni README-ji, `CLAUDE.md` in preglednica stanja v konkretizaciji.

## Potem

Prvi pravi agent nadomesti nadomestek `agent-intake` z istim job type. Vsaka faza je svoj pull request.
