# Mikrostoritve zavarovalnice (.NET)

Storitve iz dokumenta [»Konkretizacija problema, ciljev in tehničnih zahtev«](../docs/documents/konkretizacija.md) (razdelka 4.2 in 6.1), ki so že izvedene:

| Storitev | Vloga v procesu TO-BE | Podatki | Port (Compose) |
| --- | --- | --- | --- |
| `Registries.Api` | simulirani registri (register vozil, evidenca škodnega dogajanja, katalog vrednosti) in **korak 4: preverba podatkov** | JSON v `src/Registries.Api/Data/`, samo branje, brez baze | 8081 |
| `Premium.Api` | **korak 8: izračun premije** po tarifi `tarifa-v1` | brez stanja, brez baze | 8082 |
| `Offers.Api` | **korak »Sestavi in preveri ponudbo«**: ponudba iz zapisa premije in utemeljitve agenta, sprejem stranke, PDF ponudbe | PostgreSQL (baza `offers`) | 8086 |
| `Policies.Api` | **korak »Izdaj polico«**: polica za sprejeto ponudbo (prebrano iz Offers), PDF police | PostgreSQL (baza `policies`) | 8087 |
| `Applications.Api` | **korak 1: spis vloge**: oddaje in dopolnitve stranke z dokumenti, spis, izluščeni podatki, dnevnik dogodkov; vloge stranke, kot jih vidi v portalu (`/api/v1/me`) | PostgreSQL (baza `applications`), dokumenti v `bytea` | 8083 |
| `Notifications.Api` | sporočila stranki in dogodki v živo za portal (SignalR) iz dogodkov vloge, ki jih Applications objavi v Kafko | PostgreSQL (baza `notifications`), Kafka | 8088 |

Portal storitev ne kliče neposredno, ampak prek prehoda na `http://localhost:8090` ([infra/README.md](../infra/README.md#prehod-za-portal)): poti stranke `/api/v1/me/...` in hub `/hubs/customer` razdeli po storitvah, interne poti ostanejo v omrežju Docker.

Skupna koda je v knjižnicah (niso storitve, nimajo svojega vsebnika):

- `src/Insurance.Common`: migracije sheme, zdravje, dokumentacija API, preverjanje žetona stranke, sporočila procesu v Camundo, slovensko oblikovanje zneskov in datumov;
- `src/Insurance.Documents`: dokumenti za stranko v PDF (QuestPDF, licenca Community), skupna postavitev ponudbe in police;
- `src/Insurance.Events`: dogodek vloge na Kafki (tema `application-events`) in njegov objavljalnik;
- `tests/Insurance.TestSupport`: testni žetoni stranke, lažni proces in lažni objavljalnik dogodkov.

Imena v kodi, poti API in polja JSON so v angleščini. Vrednosti šifrantov (`dobro`, `odlicno`, `slabse`, `tarifa-v1`) ostanejo slovenske, kot v modelu procesa in tabelah DMN.

## Zagon

```bash
# testi (iz mape services/); Applications.Tests, Offers.Tests, Policies.Tests in Notifications.Tests zaženejo PostgreSQL
# (Notifications.Tests tudi Kafko) v vsebniku (Testcontainers), zato mora teči Docker
dotnet test Insurance.slnx

# vsebniki (iz korena repozitorija)
docker compose up --build -d --wait
docker compose ps        # oba vsebnika »healthy«
```

## API

Interaktivna dokumentacija (Scalar) je na korenu storitve: <http://localhost:8081> (Registries) in <http://localhost:8082> (Premium); `/` preusmeri na `/scalar/v1`. Tam so vsi endpointi s shemami zahtevkov in odzivov, primeri klicev (npr. `curl`) in gumb za poskusni klic. Dokument OpenAPI, iz katerega se stran zgradi: `GET /openapi/v1.json`. Zdravje: `GET /health/live`, `GET /health/ready`. Napake so v obliki ProblemDetails (RFC 9457); validacijske napake (400) naštejejo vsa napačna polja.

### Registries (`http://localhost:8081`)

| Metoda | Pot | Opis |
| --- | --- | --- |
| GET | `/api/v1/vehicles/{registration}` | vozilo po registrski oznaki (velikost črk in presledki na robu niso pomembni); 404, če ga ni |
| GET | `/api/v1/vehicles?vin=…` | vozila z danim VIN (druga poizvedba, ko se oznaka ne ujema) |
| GET | `/api/v1/customers/{customerId}/claims-history?asOf=yyyy-MM-dd` | premijski razred in število škod v zadnjih 3 in 5 letih |
| POST | `/api/v1/value-estimates` | tržna vrednost po katalogu, zaokrožena na 100 EUR, z razčlenitvijo |
| POST | `/api/v1/verifications` | primerja izluščeno vlogo z registri: **dejstva** za tabelo DMN »Zastavice« in **neskladja z dokazi** za tehnika |

Preverba ne določa zastavic ali poti; to naredita tabeli DMN. Koda je v mapi `Verification/` in je odvisna le od `IRegistryRepository`, zato jo lahko pozneje brez sprememb premaknemo v ločeno storitev.

```bash
curl -s -X POST localhost:8081/api/v1/verifications -H 'Content-Type: application/json' -d '{
  "applicationDate": "2026-11-16",
  "customer": { "id": "S-1001" },
  "vehicle": { "registration": "LJ 11-TAA", "vin": "SIM00000000000009", "powerKw": 55, "firstRegistration": "2019-06-10" },
  "certificate": { "premiumClass": 8, "claims5Years": 0, "foreign": false }
}'
# -> "vinMatch": false, "mismatches": [{ "field": "vin", "applicationValue": "SIM00000000000009", "registerValue": "SIM00000000000001", ... }]
```

**Simulacija nedosegljivega registra (vloga V30):** oznake v nastavitvi `Simulation:UnavailableRegistrations` vrnejo 503. V `docker-compose.yml` je nastavljena oznaka `LJ 40-TBD`.

### Premium (`http://localhost:8082`)

`POST /api/v1/premiums/calculate`

```json
{
  "calculationDate": "2026-11-16",
  "driver": { "birthDate": "1988-11-02", "licenseDate": "2007-01-15" },
  "vehicle": { "powerKw": 110, "firstRegistration": "2023-03-14" },
  "premiumClass": 5,
  "casco": { "sumInsured": 18600, "deductible": 1 }
}
```

Odziv: `{ "mtpl": "225.50", "casco": "632.40", "total": "857.90", "breakdown": { … }, "tariff": "tarifa-v1" }`.

- Zneski so nizi z dvema decimalkama, da se pri prenosu ne izgubi natančnost. Računamo z `decimal` in zaokrožimo vsak del enkrat, na cent (polovica navzgor).
- Mladega voznika (mlajši od 24 let ali izpit manj kot 3 leta) in starost vozila storitev izračuna sama iz datumov, zato ju odjemalec ne more podtakniti.
- `premiumClass` je neobvezen; brez njega velja začetni razred 14. `casco` izpustimo pri ponudbi samo za AO.

### Applications (`http://localhost:8083`)

Spis vloge. Stranka odda dokumente v portalu (poti `/api/v1/me`, z žetonom) ali testni harness na interni poti; proces nato v koraku »Ustvari spis vloge« odpre spis.

**Poti stranke** zahtevajo žeton dostopa iz Keycloaka (realm `ais10`, odjemalec `customer-portal`, občinstvo `applications`, vloga realma `stranka`). Lastnik vloge je subjekt žetona (`sub`); tuja vloga je 404, ne 403. Brez žetona 401, brez vloge `stranka` 403.

**Številka stranke in datum vloge.** Preverba in premija potrebujeta oba, v dokumentih stranke pa ju ni, zato ju da spis (`customerNumber`, `applicationDate`), ne agent. Številko pri zavarovalnici (npr. `S-1004`) Applications prebere iz žetona (`customer_number`, [infra/README.md](../infra/README.md#keycloak)), stranka je ne more vpisati; nova stranka je še nima (`null`). Datum je dan oddaje po slovenskem času.

| Metoda | Pot | Opis |
| --- | --- | --- |
| GET | `/api/v1/me/applications` | vloge stranke `{items:[…]}`, najnovejše najprej |
| GET | `/api/v1/me/applications/{id}` | vloga, kot jo vidi stranka: `reference` (`VL-2026-0001`), kritje, vozilo, stanje, `progress` (samo v `ODDANA`/`V_OBRAVNAVI`: `spis`, `podatki`, `vozilo`), dokumenti, zgodovina v slovenščini |
| POST | `/api/v1/me/applications` | oddaja: kot interna, poleg tega `insuranceType` (`AO`, `AO+KASKO`) in `deductible` (0, 1, 2; samo kasko); `prometno_dovoljenje` je obvezno; polja testnih vlog (`externalReference`, `customerNumber`, `applicationDate`) niso dovoljena |
| POST | `/api/v1/me/applications/{id}/supplements` | dopolnitev, samo ko vloga čaka nanjo (`CAKA_DOPOLNITEV`) in pred rokom, sicer 409; vloga gre nazaj v `V_OBRAVNAVI` |
| GET | `/api/v1/me/applications/{id}/documents/{documentId}/content` | dokument stranke, kot je bil oddan |

**Interne poti** (proces, orodja agentov, testi) so brez žetona in vezane na `127.0.0.1`:

| Metoda | Pot | Opis |
| --- | --- | --- |
| POST | `/api/v1/applications` | oddaja: `multipart/form-data`, en del na dokument, ime dela je reža (spodaj); glava `Idempotency-Key` je obvezna; neobvezna polja testne vloge: `externalReference` (npr. `V04`), `customerNumber` (npr. `S-1004`), `applicationDate` (`2026-11-16`, privzeto danes) |
| GET | `/api/v1/applications?externalReference=…` | seznam vlog, najnovejše najprej |
| GET | `/api/v1/applications/{id}` | spis: stanje, številka stranke, datum vloge, metapodatki dokumentov, trenutni različici izluščenih podatkov in ocene vozila |
| POST | `/api/v1/applications/{id}/supplements` | dopolnitev stranke (naslednji krog), enaka oblika in `Idempotency-Key`; kot pri stranki samo v `CAKA_DOPOLNITEV` in pred rokom, sicer 409 |
| POST | `/api/v1/applications/{id}/case-file` | korak procesa »Ustvari spis vloge«: stanje `ODDANA` → `V_OBRAVNAVI`; ponoven klic ne spremeni ničesar |
| GET | `/api/v1/applications/{id}/documents?kind=&round=` | metapodatki dokumentov, brez vsebine |
| GET | `/api/v1/applications/{id}/documents/{documentId}/content` | vsebina dokumenta, kot je bil oddan; `ETag` je SHA-256 |
| GET | `/api/v1/applications/{id}/events?after=` | dnevnik dogodkov vloge po vrsti |
| PUT / GET | `/api/v1/applications/{id}/extraction` | izluščeni podatki (agent za sprejem); GET vrne zadnjo različico ali `?version=` |
| PUT / GET | `/api/v1/applications/{id}/vehicle-assessment` | ocena vozila (agent za oceno vozila); enako kot zgoraj |

**Mejniki procesa** (interne poti, JSON): vsak preveri prehod stanja (nedovoljen je 409), ponovljen klic ne spremeni ničesar (`changed: false`), stanje, posnetek in dogodek se zapišejo v isti transakciji. Odgovor je `{ id, status, changed }`.

| Pot (`POST /api/v1/applications/{id}/…`) | Element procesa | Prehod | Telo |
| --- | --- | --- | --- |
| `supplement-request` | `S_dop` | `V_OBRAVNAVI` → `CAKA_DOPOLNITEV` | `{ round, missing: [kode agenta], comment?, requestedBy?: agent \| tehnik }`; rok 7 dni |
| `offer` | `I_ponudba` | `V_OBRAVNAVI` → `PONUDBA` | ponudba iz Offers (`number`, `mtpl`, `casco`, `total`, `validUntil`, `tariff`, `rulesVersion`, `considered`, `justification`, `vehicle?`, `reviewed?`) |
| `offer-acceptance` | Offers | `PONUDBA` → `SPREJETA` | `{ offerNumber }` |
| `policy` | `E_sklenjeno` | `SPREJETA` ali `PONUDBA` → `SKLENJENO` | `{ number, validFrom, validTo, fileName }` |
| `rejection` | `S_zavrni` | `V_OBRAVNAVI` → `ZAVRNJENA` | `{ reason? }` |
| `closure` | `E_zaprta` | `CAKA_DOPOLNITEV` → `ZAPRTA`; tudi iz `V_OBRAVNAVI`, če je zadnji dogodek dopolnitev, ki je proces ni več prevzel (časovnik odloči) | – |
| `offer-expiry` | `E_potekla` | `PONUDBA` → `POTEKLA` | – |
| `review-overdue` | `E_vodja` | brez spremembe, samo zapis v dnevnik | – |

Kode manjkajočih dokumentov se preslikajo v reže: `potrdilo` → `potrdilo_o_skodnem_dogajanju`, `prometno_dovoljenje`, `fotografija_<pogled>` → `foto_<pogled>`, neznana koda → `priloga` z besedilom kode kot razlogom (vse neznane kode v eni reži). Isti krog zahteve je ponovitev v vsakem stanju; starejši krog je 409.

Reže (imena delov): `vloga`, `prometno_dovoljenje`, `potrdilo_o_skodnem_dogajanju`, `foto_spredaj`, `foto_zadaj`, `foto_levo`, `foto_desno`, `foto_stevec`, `sporocilo`, `priloga`. `vloga` in `sporocilo` sta lahko tudi navadno besedilo. Dovoljeni tipi: PDF, JPEG, PNG, besedilo; največ 10 MB na datoteko in 50 MB na oddajo.

- **Idempotentnost:** isti `Idempotency-Key` z enako vsebino vrne obstoječo vlogo (200, brez novega dogodka; vloga V32), z drugačno vsebino ali od druge stranke 409.
- **Zapisi agentov** (izluščeni podatki, ocena vozila) se samo dodajajo, z različicami. Zapis z enako vsebino kot trenutna različica je brez učinka (`changed: false`, brez dogodka), zato ponovljen klic orodja ne ustvari dvojnika. Izluščeni podatki imajo obliko spremenljivke procesa `application` (`applicationDate`, `customer`, `vehicle`, `insurance`, `certificate`) ter `missing` in `confidence`; vrednost `null` pomeni »manjka«. Stanje vozila je `odlicno`, `dobro` ali `slabse`, pogledi `spredaj`, `zadaj`, `levo`, `desno`, `stevec`.
- **Dnevnik dogodkov:** `ApplicationSubmitted`, `SupplementReceived`, `CaseFileCreated`, `ExtractedDataRecorded`, `VehicleAssessmentRecorded`, mejniki `SupplementRequested`, `OfferSent`, `OfferAccepted`, `PolicyIssued`, `ApplicationRejected`, `ApplicationClosed`, `OfferExpired`, `ReviewOverdue`. Vsaka sprememba in njen dogodek se zapišeta v isti transakciji; tabela `events` je hkrati »outbox« za Kafko (`published_at`) in za proces (`process_published_at`). Vsak od obeh dispečerjev teče naenkrat samo enkrat (zaklep PostgreSQL), tudi pri več instancah storitve.
- **Zagon in nadaljevanje procesa:** dispečer outboxa (`Integration/ProcessDispatcher`) po vrsti dogodkov objavi Camundi `application-received` za vsak `ApplicationSubmitted` (s spremenljivko `applicationId`, brez čakanja: dokler instanca teče, drugi start nima učinka) in `supplement-received` za vsak `SupplementReceived` (`messageId` je id dogodka, sporočilo počaka do 1 ure, če proces na dopolnitev še ne čaka). Dogodek označi šele, ko Camunda sporočilo sprejme; če Camunda ni dosegljiva, poskuša znova vsakih 5 s in ne preskoči nobenega dogodka. Storitev ima svoj odjemalec v Keycloaku (`applications`; `Camunda:ClientId`, `Camunda:ClientSecret`); `Process:Dispatch=false` dispečer izklopi (testi).
- **Objava v Kafko:** dispečer (`Integration/EventDispatcher`) po vrsti dnevnika objavi vsak dogodek v temo `application-events` (ključ je id vloge) skupaj s tem, kar bralec potrebuje brez klica nazaj: lastnik, številka vloge, stanje in korak obdelave po dogodku, besedilo zgodovine za stranko in vozilo. Dogodek označi (`published_at`) šele, ko ga broker potrdi, zato ga po izpadu lahko objavi še enkrat (bralci ponovitve prepoznajo po id). Brez `Kafka:BootstrapServers` ne objavlja (testi).
- **Shema** je v `src/Applications.Api/Data/Migrations/` (navadni skripti SQL), ki se ob zagonu izvedejo po vrsti, vsak enkrat. Uporabljenega skripta ne spreminjaj, dodaj novega z naslednjo številko. `0002_customer` doda lastnika, številko vloge (obstoječe vloge oštevilči po času oddaje), kritje, vsa stanja in posnetke (dopolnitev, ponudba, polica, zavrnitev). `0003_process_dispatch` označi obstoječe dogodke kot že poslane procesu (pred dispečerjem je proces zagnal testni skript). `0004_customer_number` doda številko stranke in datum vloge (obstoječim vlogam dan oddaje).
- **Klicatelj:** neobvezna glava `X-Actor` (npr. `camunda`, `agent-intake`) se zapiše v dnevnik; pozneje bo prišel iz žetona.

```bash
curl -X POST localhost:8083/api/v1/applications -H "Idempotency-Key: demo-1" \
  -F vloga=@test-documents/development/V01/submission/vloga.txt \
  -F prometno_dovoljenje=@test-documents/development/V01/submission/prometno_dovoljenje.pdf \
  -F potrdilo_o_skodnem_dogajanju=@test-documents/development/V01/submission/potrdilo_o_skodnem_dogajanju.pdf
```

### Offers (`http://localhost:8086`)

Korak procesa »Sestavi in preveri ponudbo« (`T_ponudba`) in sprejem ponudbe. Ena ponudba na vlogo, številka `PON-llll-nnnn`, velja 30 dni, do vključno dneva `validUntil` po slovenskem času (časovnik `I_potek` se sproži ob začetku naslednjega dne).

| Metoda | Pot | Kdo | Opis |
| --- | --- | --- | --- |
| POST | `/api/v1/offers` | proces | `{ applicationId, owner?, premium (odgovor Premium), justification?, rulesVersion, customer?, vehicle?, reviewed? }` → 201; ponovni klic za isto vlogo vrne obstoječo ponudbo (200) |
| GET | `/api/v1/offers/{number}` | Policies, testi | ponudba z lastnikom in stanjem (`PONUDBA`, `SPREJETA`) |
| POST | `/api/v1/me/applications/{id}/offer/acceptance` | stranka | `{ offerNumber, termsAccepted: true }` → 204; pošlje sporočilo `offer-accepted` procesu in sporoči sprejem v Applications |
| POST | `/api/v1/offers/{number}/acceptance` | testi | enak sprejem brez žetona in lastnika, za vloge brez lastnika (procesni test) |
| GET | `/api/v1/me/applications/{id}/offer/document` | stranka | PDF ponudbe (`ponudba-PON-….pdf`) |

- **Preverba:** deli se morajo sešteti v skupno premijo (sicer 422). `considered` je iz razčlenitve premije (razred, moč motorja, mladi voznik, starost in vrednost vozila, franšiza). Vsak znesek v utemeljitvi agenta (število z valuto pred ali za njim, tudi `evrov`, `eur`, z eno ali dvema decimalkama, ali število z dvema decimalkama) mora biti vrednost iz zapisa premije; sicer ponudba dobi nevtralno besedilo iz predloge (`justificationSource: predloga`), besedilo agenta pa ostane zapisano za sled.
- **Sprejem:** 400 brez sprejetih pogojev, 404 za tujo vlogo, 409 za drugo številko ali potečeno ponudbo, ponovljen sprejem 204 brez novega sporočila. Če Camunda ali Keycloak nista dosegljiva ali ne odgovorita v 10 s, je odgovor 503 in se nič ne spremeni. Sporočilo ima `messageId` `offer-accepted:<številka>`, zato je ponovitev brez učinka. Sporočilo gre procesu pred zapisom sprejema; če zapis nato spodleti, stranka sprejem ponovi, `T_polica` pa do takrat poskuša znova (5-krat na 30 s), ker Policies izda polico samo za sprejeto ponudbo.
- **Camunda:** storitev ima svoj odjemalec v Keycloaku (`Camunda:ClientId`, `Camunda:ClientSecret`; žeton z občinstvom `camunda`).

### Policies (`http://localhost:8087`)

Korak procesa »Izdaj polico« (`T_polica`). Ena polica na vlogo, številka `POL-llll-nnnn`.

| Metoda | Pot | Kdo | Opis |
| --- | --- | --- | --- |
| POST | `/api/v1/policies` | proces | `{ applicationId, offerNumber }` → 201: prebere ponudbo iz Offers in izda polico samo za sprejeto ponudbo te vloge (sicer 409; neznana ponudba 422; Offers nedosegljiv 503); ponovni klic vrne obstoječo polico (200), ne da bi spraševal Offers |
| GET | `/api/v1/policies/{number}` | testi, diagnostika | polica |
| GET | `/api/v1/me/applications/{id}/policy/document` | stranka | PDF police (`polica-POL-….pdf`) |

Polica velja od 0.00 naslednjega dne do 24.00 istega dne čez eno leto (izdana 21. 12. 2026: od 22. 12. 2026 do 21. 12. 2027). Kritje, premija, zavarovalec in vozilo so prevzeti iz ponudbe. Odgovor (`number`, `validFrom`, `validTo`, `fileName`) je hkrati posnetek za mejnik `policy` v Applications.

### Notifications (`http://localhost:8088`)

Sporočila stranki in dogodki v živo za portal. Bere temo `application-events` (skupina `notifications`) in vsak dogodek obdela enkrat: sporočilo in oznaka »obdelan« se zapišeta v isti transakciji, ponovljen dogodek iz Kafke nima učinka. Vloge brez lastnika (testne) nimajo komu sporočiti.

| Metoda | Pot | Opis |
| --- | --- | --- |
| GET | `/api/v1/me/messages` | sporočila stranke `{items:[…]}`, najnovejša najprej: `id`, `at`, `applicationId`, `kind`, `read`, `subject`, `body` |
| POST / DELETE | `/api/v1/me/messages/{id}/read` | označi prebrano / neprebrano; 204, idempotentno; tuje ali neznano sporočilo 404 |
| WebSocket | `/hubs/customer` | hub SignalR: povezava se pridruži skupini `customer:{sub}`, dogodki gredo samo lastniku vloge; brskalnik pošlje žeton v poizvedbi `access_token` (samo na tej poti) |

Žeton stranke ima občinstvo `notifications` (odjemalec `customer-portal`, vloga `stranka`).

| Dogodek vloge | Dogodek SignalR | Sporočilo (`kind`) |
| --- | --- | --- |
| `CaseFileCreated`, `ExtractedDataRecorded`, `VehicleAssessmentRecorded` | `ApplicationUpdated` (`progress` `spis`, `podatki`, `vozilo`; vozilo, ko je znano) | – |
| `SupplementRequested` | `SupplementRequested` | `supplement`: kaj manjka in rok |
| `OfferSent` | `OfferReady` | `offer`: kritje, letna premija, veljavnost |
| `PolicyIssued` | `PolicyIssued` | `policy`: obdobje zavarovanja |
| `ApplicationRejected` | `ApplicationRejected` | `rejection`: razlog |
| `ApplicationClosed` | `ApplicationClosed` | `closed` |
| `OfferExpired` | `OfferExpired` | `expired` |

Za vsakim sporočilom pride še `MessageReceived`. Česar je stranka naredila sama (oddaja, dopolnitev, sprejem ponudbe), hub ne vrne: portal to že prikaže iz odgovora REST, ponovljen vnos v zgodovini bi bil podvojen. SignalR dogodkov ne hrani; po ponovni povezavi portal znova prebere vloge in sporočila. Če baza ni dosegljiva, porabnik isti dogodek poskuša znova (vsakih 5 s); neberljiv zapis v temi zapiše v dnevnik in preskoči.

## Testi

| Projekt | Kaj preverja |
| --- | --- |
| `Premium.Tests` | 25 ročno izračunanih premij, meje lestvic, zaokroževanje, neveljavni vhodi, API (200/400, OpenAPI, zdravje) in **premije vseh 32 ponudb testne zbirke na cent** proti kalkulatorju |
| `Applications.Tests` | oddaja z dokumenti vloge V04 (vsebina bajt za bajtom, SHA-256), idempotentnost in konflikt ključa, dopolnitve po krogih samo na zahtevo, dispečer procesu (start enkrat, dopolnitev za njim, nič označeno ob izpadu Camunde), dispečer v Kafko (vsak dogodek enkrat in po vrsti, stanje, korak, besedilo in vozilo po dogodku, vloga brez lastnika, nič označeno ob izpadu Kafke), odprtje spisa, dnevnik dogodkov, izluščeni podatki in ocena vozila z različicami, validacija (400/404), migracije sheme in številčenje obstoječih vlog; poti stranke: žeton (401 brez, z napačnim občinstvom, izdajateljem, potečen ali ponarejen; 403 brez vloge `stranka`), lastništvo (tuja vloga 404), kritje, zgodovina, `progress`, vozilo iz izluščenih podatkov, dopolnitev samo na zahtevo; mejniki procesa (cela pot do police, nedovoljeni prehodi 409, ponovitve brez učinka, validacija, slovar manjkajočih dokumentov); proti pravemu PostgreSQL 18.7 v vsebniku |
| `Offers.Tests` | sestava ponudbe iz premije V04 (zneski, `considered`, veljavnost), ponovni klic, predloga ob tujem znesku, samo AO, 422 in 400, sprejem (sporočilo procesu enkrat, Applications, pogoji, tuja vloga, druga številka, potečena ponudba, Camunda nedosegljiva, notranja pot brez lastnika), PDF s slovenskimi znaki (PdfPig), zneski v besedilu (tudi `evrov`, ena decimalka, valuta spredaj), odjemalec Camunde (žeton v predpomnilniku, 409 kot uspeh, počasen odgovor in neberljiv žeton kot nedosegljivo, prekinitev klicatelja ni nedosegljivost); proti pravemu PostgreSQL |
| `Policies.Tests` | izdaja za sprejeto ponudbo (številka, obdobje, prevzeto kritje), ponovni klic brez Offers, 409 za nesprejeto ali tujo ponudbo in drugo ponudbo iste vloge, 422 in 503, 400, PDF stranke (PdfPig) in 404/401 za druge, obdobje čez prestopno leto, odjemalec Offers; proti pravemu PostgreSQL |
| `Notifications.Tests` | sporočila in dogodki za vsako vrsto dogodka vloge (besedila, kritje, zneski in datumi po slovensko, rok v slovenskem času, vozilo pred izluščenjem), kar stranka naredi sama in vloge brez lastnika brez obvestila, slab zapis ni uganjen; poti sporočil (vrstni red, polja pogodbe, prebrano/neprebrano idempotentno, tuje 404, 401/403, ponovljen dogodek eno sporočilo); hub prek WebSocketa z žetonom v poizvedbi (samo lastniku, ponovitev nič, 401 brez žetona); cela pot objavljalnik → Kafka → porabnik → sporočilo (enkrat, neberljiv zapis preskočen); proti pravemu PostgreSQL in Kafki 4.4 v vsebnikih |
| `Registries.Tests` | ročno izračunane vrednosti in okna škod, vsaka vrsta neskladja posebej, API (200/400/404/503), **35 škodnih dogajanj, 34 preverb in 14 ocen vrednosti** proti kalkulatorju ter enakost kopije podatkov z `test-cases/data` |

Referenčni primeri so v `test-cases/data/service_reference.json`. Izvozi jih kalkulator v Pythonu (`python test-cases/calculator/export_reference.py`), test pytest pa preveri, da je datoteka aktualna. Zahtevki se v testih pošljejo točno tako, kot so izvoženi, zato je preverjena tudi pogodba REST.

Če spremenite podatke registrov v `test-cases/data`, jih ponovno kopirajte v `src/Registries.Api/Data/`; test `DataConsistencyTests` sicer pade.
