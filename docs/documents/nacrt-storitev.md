# Načrt izvedbe storitev .NET: Applications za stranko, Offers, Policies, Notifications

Stanje (21. 12. 2026): načrt sprejet, izvedba po fazah spodaj. Podlaga so razdelki 3.5, 4.2, 4.3 in 4.5 [konkretizacije](konkretizacija.md), model procesa [`camunda/sklepanje-TO-BE.bpmn`](../../camunda/sklepanje-TO-BE.bpmn) in pogodba portala za stranko (API-CONTRACT.md, ekipa frontenda; akcije v [`frontend/mock/actions.md`](../../frontend/mock/actions.md)).

## Odločitve

| Vprašanje | Odločitev |
| --- | --- |
| Kdo sestavi objekt `Application` za portal | **Applications.** Proces mu sporoči vsak mejnik, ki ga vidi stranka (dopolnitev, ponudba, polica, zavrnitev, zaprtje, potek); sprejem ponudbe mu sporoči Offers. Ponudba in polica sta v vlogi nespremenljiv posnetek (dogodek), lastnika ostaneta Offers (sprejem, PDF) in Policies (PDF). Dnevnik dogodkov v Applications je tako cela sled vloge (razdelek 4.5). |
| Dogodki do Notifications | **Kafka**, kot v razdelkih 4.2 in 4.6: dispečer outboxa v Applications pošlje vsak dogodek v temo `application-events`, Notifications jo bere. |
| Poti za stranko | **Vse pod `/api/v1/me/...`** z žetonom stranke in preverjanjem lastnika (tuja vloga je 404). Interne poti (`/api/v1/applications/...`, `/api/v1/offers`, `/api/v1/policies`) ostanejo za proces, agente in testni skript; tudi poslej brez žetona, zaprte z omrežjem (načrt MCP, faza 5). |
| Žeton stranke | Keycloak, odjemalec `customer-portal`; storitev preveri podpis, izdajatelja, veljavnost, vlogo `stranka` in občinstvo s svojim imenom (`applications`, `offers`, `policies`, `notifications`). Lastnik vloge je zahtevek `sub`. |
| Zagon in nadaljevanje procesa | Dispečer outboxa v Applications objavi `application-received` (po `ApplicationSubmitted`) in `supplement-received` (po `SupplementReceived`). Testni skript procesa sam ne objavlja več. |
| Koraki procesa za storitve | REST konektor `io.camunda:http-json:1`, kot pri obstoječih storitvah; nadomestki ostanejo samo za agente. |
| Skupna koda storitev | knjižnica `services/src/Insurance.Common`: migracije sheme, preverjanje žetona stranke, odjemalec Camunde (sporočila), preverjanje zdravja. |
| PDF ponudbe in police | QuestPDF (licenca Community, primerna za študijski projekt). |
| Pot portala do storitev | prehod (nginx) na `localhost:8090`: `/api/v1/me/...` in `/hubs/` razdeli po storitvah; portal ima en izvor, zato CORS ni potreben. |

## Tok vloge

| Korak procesa | Element | Klic | Stanje vloge | Dogodek v Applications | Notifications (hub, sporočilo) |
| --- | --- | --- | --- | --- | --- |
| oddaja stranke | – | `POST /me/applications` | `ODDANA` | `ApplicationSubmitted` | – |
| zagon procesa | – | dispečer → Camunda `application-received` | | | |
| Ustvari spis vloge | `T_spis` | Applications `case-file` (obstaja) | `V_OBRAVNAVI` | `CaseFileCreated` | `ApplicationUpdated` (`spis`) |
| izluščeni podatki, ocena vozila | agenta | Applications `extraction`, `vehicle-assessment` (obstaja) | | `ExtractedDataRecorded`, `VehicleAssessmentRecorded` | `ApplicationUpdated` (`podatki` z vozilom, `vozilo`) |
| Pošlji zahtevo za dopolnitev | `S_dop` | Applications `supplement-request` | `CAKA_DOPOLNITEV` | `SupplementRequested` | `SupplementRequested`, sporočilo `supplement` |
| dopolnitev stranke | – | `POST /me/applications/{id}/supplements`; dispečer → `supplement-received` | `V_OBRAVNAVI` | `SupplementReceived` | `ApplicationUpdated` |
| Sestavi in preveri ponudbo | `T_ponudba` | Offers `POST /offers` | | | |
| Ponudba poslana | `I_ponudba` | Applications `offer` (posnetek) | `PONUDBA` | `OfferSent` | `OfferReady`, sporočilo `offer` |
| sprejem stranke | – | Offers `POST /me/.../offer/acceptance` → Camunda `offer-accepted`, Applications `offer-acceptance` | `SPREJETA` | `OfferAccepted` | `ApplicationUpdated` |
| Izdaj polico | `T_polica` | Policies `POST /policies` (prebere sprejeto ponudbo iz Offers) | | | |
| Zavarovanje sklenjeno | `E_sklenjeno` | Applications `policy` (posnetek) | `SKLENJENO` | `PolicyIssued` | `PolicyIssued`, sporočilo `policy` |
| Obvesti stranko o zavrnitvi | `S_zavrni` | Applications `rejection` | `ZAVRNJENA` | `ApplicationRejected` | `ApplicationRejected`, sporočilo `rejection` |
| Vloga zaprta (7 dni) | `E_zaprta` | Applications `closure` | `ZAPRTA` | `ApplicationClosed` | `ApplicationClosed`, sporočilo `closed` |
| Ponudba potekla (30 dni) | `E_potekla` | Applications `offer-expiry` | `POTEKLA` | `OfferExpired` | `OfferExpired`, sporočilo `expired` |
| Opozorilo vodji (24 h) | `E_vodja` | Applications `review-overdue` | | `ReviewOverdue` | – (samo sled) |

`E_zaprta` in `E_potekla` postaneta končna dogodka s sporočilom (z izvajalcem), zato se spremeni diagram: ponovno izvozi `docs/bpmn/sklepanje-TO-BE.png` (Camunda Modeler).

Prehodi stanj so v Applications preverjeni; isti mejnik z enakimi podatki je brez učinka (ponovitev konektorja), nedovoljen prehod je 409. Polica je dovoljena tudi iz `PONUDBA`, če se sprejem v Applications ni zapisal.

## Storitve in endpointi

### Applications (dopolnitev obstoječe)

| Metoda in pot | Kdo | Opis |
| --- | --- | --- |
| `GET /api/v1/me/applications`, `GET .../{id}` | stranka | objekt `Application` iz pogodbe: stanje, `progress`, `reviewed`, dokumenti, `history` (dnevnik v jeziku stranke), `supplement`, `offer`, `policy`, `rejection` |
| `POST /api/v1/me/applications` | stranka | oddaja kot doslej, z obveznim `insuranceType` in `deductible` (pri kasku); lastnik je `sub` |
| `POST /api/v1/me/applications/{id}/supplements` | stranka | dopolnitev; 409, če vloga ne čaka na dopolnitev |
| `GET /api/v1/me/applications/{id}/documents/{documentId}/content` | stranka | vsebina dokumenta |
| `POST /api/v1/applications/{id}/supplement-request`, `offer`, `offer-acceptance`, `policy`, `rejection`, `closure`, `offer-expiry`, `review-overdue` | proces, Offers | mejniki (tabela zgoraj) |

- Migracija `0002_customer.sql`: lastnik, berljiva številka `VL-llll-nnnn`, vrsta zavarovanja, franšiza, nova stanja, posnetki (zahteva za dopolnitev, ponudba, polica, zavrnitev), oznaka objave procesu. Načrt MCP (faza 4) predvideva svojo migracijo; kdor pride drugi, vzame naslednjo številko.
- `missing` agenta za sprejem so kode; Applications jih preslika v reže pogodbe: `potrdilo` → `potrdilo_o_skodnem_dogajanju`, `prometno_dovoljenje`, `fotografija_<pogled>` → `foto_<pogled>`; neznana koda → `priloga` z besedilom kode. Rok je 7 dni (`B_7dni`).
- `progress` pozna korake `spis`, `podatki` in `vozilo`. Koraka `registri` in `pregled` proces nikomur ne sporoči (Registries kliče Camunda, pregled je uporabniška naloga); `reviewed` je znan šele iz ponudbe, zavrnitve ali zahteve tehnika za dopolnitev.
- Ime vozila je iz zadnjih izluščenih podatkov, sicer iz posnetka ponudbe.

### Offers (nova, PostgreSQL `offers`)

| Metoda in pot | Kdo | Opis |
| --- | --- | --- |
| `POST /api/v1/offers` | proces (`T_ponudba`) | sestavi ponudbo: številka `PON-llll-nnnn`, veljavnost 30 dni (`I_potek`), `considered` iz razčlenitve premije; ena ponudba na vlogo (ponovitev vrne obstoječo) |
| `GET /api/v1/offers/{number}` | Policies | ponudba z lastnikom in stanjem |
| `POST /api/v1/me/applications/{id}/offer/acceptance` | stranka | `{ offerNumber, termsAccepted }` → 204; objavi `offer-accepted` in sporoči sprejem v Applications |
| `GET /api/v1/me/applications/{id}/offer/document` | stranka | PDF ponudbe |

**Preverba ponudbe** (korak »Sestavi in preveri ponudbo«, razdelek 4.3): vsota delov mora biti skupna premija; vsak znesek v utemeljitvi agenta mora biti iz zapisa premije. Sicer gre v ponudbo nevtralno besedilo iz predloge, ponudba pa to zabeleži (`justificationSource`).

### Policies (nova, PostgreSQL `policies`)

| Metoda in pot | Kdo | Opis |
| --- | --- | --- |
| `POST /api/v1/policies` | proces (`T_polica`) | `{ applicationId, offerNumber }`: prebere ponudbo iz Offers, izda polico samo za sprejeto ponudbo; številka `POL-llll-nnnn`, velja od naslednjega dne eno leto |
| `GET /api/v1/policies/{number}` | testi, diagnostika | polica |
| `GET /api/v1/me/applications/{id}/policy/document` | stranka | PDF police |

### Notifications (nova, PostgreSQL `notifications`)

| Del | Opis |
| --- | --- |
| porabnik Kafke | tema `application-events`, skupina `notifications`; vsak dogodek obdela enkrat (id dogodka), samo za vloge z lastnikom |
| sporočila | `GET /api/v1/me/messages`, `POST` in `DELETE /api/v1/me/messages/{id}/read`; vrste `supplement`, `offer`, `policy`, `rejection`, `closed`, `expired` |
| hub `/hubs/customer` | dogodki iz pogodbe v skupino `customer:{sub}`; žeton iz poizvedbe `access_token` |

## Faze

Vsaka faza: koda, testi xUnit (proti PostgreSQL in Kafki v vsebnikih), pregled kode, en commit; rezultati v `test-cases/evidence/`.

### Faza 1: Applications za stranko

- [x] Knjižnica `Insurance.Common`; Applications jo uporablja (migracije, zdravje).
- [x] Žeton stranke (JwtBearer) in občinstva v realmu (`customer-portal` dobi `applications`, `offers`, `policies`, `notifications`).
- [x] Migracija `0002`, poti `/me/...`, odgovor `Application` (stanje, zgodovina, `progress`, vozilo).

### Faza 2: mejniki procesa v Applications

- [x] Interni endpointi mejnikov, preverjeni prehodi stanj, dogodki, posnetki v odgovoru stranki.
- [x] Slovar manjkajočih dokumentov, rok dopolnitve; dopolnitev stranke samo v `CAKA_DOPOLNITEV` (interna pot testnega skripta dobi isto pravilo v fazi 5, ko `S_dop` sporoči zahtevo).

### Faza 3: Offers

- [x] Sestava in preverba ponudbe, sprejem (Camunda, Applications), PDF; baza `offers`. Odjemalec `offers` v Keycloaku in vloga v Camundi prideta v fazi 5; do takrat sprejem v Compose vrne 503.

### Faza 4: Policies

- [x] Izdaja police iz sprejete ponudbe, PDF; baza `policies`.

### Faza 5: proces

- [x] Dispečer outboxa: `application-received`, `supplement-received` (odjemalca `applications` in `offers` v Keycloaku, v Camundi vloga `connectors`).
- [x] Konektorji na `S_dop`, `T_ponudba`, `I_ponudba`, `T_polica`, `E_sklenjeno`, `S_zavrni`, `E_zaprta`, `E_potekla`, `E_vodja`; nadomestki samo za agente (testni primer iz `externalReference`).
- [x] Offers in Policies v Compose; procesni testi in `camunda/tests/applications.py` brez lastnega objavljanja sporočil (ponudbo sprejmejo prek notranje poti Offers, ker testne vloge nimajo lastnika).
- [x] Interna dopolnitev (testni skript) samo v `CAKA_DOPOLNITEV`, kot pri stranki.

### Faza 6: Kafka in Notifications

- [x] Kafka v Compose (KRaft, en vozel), dispečer outboxa v Kafko (knjižnica `Insurance.Events`).
- [x] Notifications: porabnik, sporočila, REST, hub SignalR; baza `notifications`.

### Faza 7: prehod in dokumentacija

- [x] Prehod na `:8090`, CI, README-ji, `CLAUDE.md`, preizkus celotne poti ene vloge (`camunda/tests/test_customer_journey.py`: V04 od prijave do police, vse prek prehoda in huba).

## Za druge ekipe

- **Frontend:** oddaja, dopolnitev in prenos dokumenta so pod `/api/v1/me/applications/...` (`Location` kaže tja); `ApplicationUpdated` pride samo za korake obdelave (`spis`, `podatki`, `vozilo`; `registri` in `pregled` proces ne sporoča), ne pa za oddajo, dopolnitev in sprejem ponudbe, ki jih portal že pozna iz odgovora REST; `id` sporočila je UUID; vse poti gredo prek prehoda `http://localhost:8090`, ki mu dev strežnik portala posreduje `/api/v1/me` in `/hubs` (`proxy.conf.json`), zato portal kliče relativne poti in CORS ni potreben.
- **Agenti:** vrsto zavarovanja in franšizo stranka zdaj izbere v obrazcu (polji vloge v Applications). Proces ju prebere sam (`caseFile.cover` iz `T_spis`) in imata prednost pred tem, kar agent za sprejem izlušči iz besedila; agent ju zato ne potrebuje, pri testnih oddajah brez kritja pa ostane njegov izvleček. Kode v `missing` naj bodo iz slovarja zgoraj.
- **Vsi:** spremembe realma in nove baze zahtevajo `docker compose down -v`.
