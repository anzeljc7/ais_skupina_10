# Portal za stranko: akcije, API in dogodki v živo

Katalog vsega, kar stranka v portalu lahko naredi, kot je prikazano v klikabilnem mocku (`index.html`). Vsak element, ki nekaj naredi, ima v mocku atribut `data-action` z oznako iz stolpca **Akcija**, zato se mock in ta seznam ujemata.

Izvedba v Angularju je v [`../portal`](../portal); oznake `data-action` so tam na istih elementih. Prijava, podatki in dogodki v živo so pravi (Keycloak in storitve prek prehoda, `portal/src/app/core/http`); simulator v brskalniku (`portal/src/app/core/sim`) je le za delo brez storitev. Stolpec **Stanje API** in razdelek 6 opisujeta stanje ob načrtovanju mocka; veljavne poti (vse pod `/api/v1/me/...`) so v [services/README.md](../../services/README.md).

Portal je namenjen **stranki** (konkretizacija, razdelka 3.5 in 4.2: oddaja vloge in simuliran nabiralnik). Zavarovalni tehnik dela v Camunda Tasklistu z obrazcem `review` in v portalu nima zaslonov.

Oznake stanja API: **obstaja** (že izveden endpoint), **načrtovano** (storitev ali endpoint še ne obstaja).

## 1. Načela oblikovanja

- **Jezik stranke.** Ni internih izrazov (spis, registri, zastavice, tarifa-v1 v ospredju, Keycloak, SignalR). Vozilo je glavni identifikator, številka vloge je drugotna.
- **Kaj je na vrsti.** Pregled se začne s »Čaka na vas« (ponudba, dopolnitev), sledijo moja zavarovanja, vloge v obdelavi in zaprte vloge (skrite).
- **Ena glavna akcija na zaslonu.** Podrobnosti (dokumenti, zgodovina, izračun cene) so zaprte pod »več«.
- **Potek v 4 korakih:** Oddano → Obdelava → Ponudba → Zavarovano. Oranžna pomeni, da je na vrsti stranka. Notranji koraki so vidni le kot kontrolni seznam med obdelavo.
- **Mobilni telefon.** Fotografije vozila se nalagajo s telefonom (`capture="environment"`), zato je vse v enem stolpcu in z velikimi gumbi.
- **Demo orodja so ločena** (gumb »Demo« spodaj desno, temna plošča). V Angularju jih ni.

## 2. Zasloni in poti

| Pot | Zaslon | Dostop | Komponenta v Angularju (predlog) |
| --- | --- | --- | --- |
| `/` | gost: začetna stran (Zavaruj vozilo, Prijava); prijavljen: pregled (čaka na vas, moja zavarovanja, v obdelavi, zaključene) | vsi | `LandingPage`, `OverviewPage`, `TodoCard`, `PolicyCard`, `ApplicationRow` |
| `/nova` | Zavarujte vozilo (čarovnik v 4 korakih) | vsi, tudi gost | `NewApplicationWizard`, `UploadSlot`, `PhotoTile`, `AuthPromptDialog` |
| `/vloga/:id` | Vloga: potek, glavna kartica glede na stanje, dokumenti, zgodovina | prijavljen | `ApplicationPage`, `ProgressSteps`, `ProcessingCard`, `SupplementCard`, `OfferCard`, `PolicyCard` |
| `/sporocila`, `/sporocila/:id` | Sporočila in branje sporočila | prijavljen | `MessagesPage` |

Poti za prijavljene varuje `authGuard` (Keycloak, odjemalec `customer-portal`, authorization code + PKCE); gost na njih dobi začetno stran.

### Gost

Gost (brez računa) lahko vidi začetno stran in izpolni ves čarovnik. Ob »Oddaj vlogo« se odpre okno **»Za oddajo se prijavite ali ustvarite račun«**; po prijavi ali registraciji v Keycloaku se vloga odda sama. Vloga je tako vedno vezana na prijavljenega uporabnika (`sub`), zato zaledje gosta ne pozna.

- **Zakaj ne oddaja brez računa:** po oddaji vse poteka kasneje (dopolnitev v 7 dneh, ponudba 30 dni, polica), prave e-pošte ne pošiljamo, dokumenti vsebujejo osebne podatke, sprejem ponudbe pa je sklenitev pogodbe.
- **Osnutek med preusmeritvijo:** prijava v Keycloaku zapusti aplikacijo, zato Angular osnutek pred preusmeritvijo shrani v `sessionStorage` (datoteke v IndexedDB) in ga po vrnitvi odda.
- **Keycloak:** registracija je v realmu `ais10` vklopljena (`registrationAllowed: true`); portal jo odpre s parametrom `prompt=create`. Nova stranka dobi vlogo `stranka` prek privzetih vlog (`default-roles-ais10`). Potrditev e-pošte je izklopljena, ker e-pošte ne pošiljamo. V mocku registracija prijavi novo stranko brez vlog.

## 3. Akcije po zaslonih

### Prijava in glava

| Akcija | Kaj naredi | Klic | Stanje API |
| --- | --- | --- | --- |
| `login` | »Prijava« na začetni strani in v glavi za goste: preusmeritev na Keycloak (realm `ais10`, `customer-portal`, PKCE), po vrnitvi naloži vloge in sporočila, odpre povezavo SignalR; gost v čarovniku ostane v čarovniku z osnutkom | Keycloak `/protocol/openid-connect/auth`, nato `GET /api/v1/me/applications`, `GET /api/v1/me/messages`, WebSocket `/hubs/customer` | Keycloak obstaja; ostalo načrtovano |
| `register` | »Ustvarite ga«: registracija nove stranke, nato kot `login` | Keycloak `/protocol/openid-connect/auth?prompt=create` | obstaja |
| `logout` | zapre povezavo SignalR, odjava iz Keycloaka | Keycloak `/protocol/openid-connect/logout` | obstaja |
| `toggle-user-menu` | meni uporabnika (ime, e-pošta, odjava) | – | – |
| `nav-home`, `nav-inbox` | glavni meni: Pregled, Sporočila (značka s številom neprebranih) | – | – |
| `nav-new-application` | »Zavaruj vozilo«; v glavi na vseh straneh razen na pregledu (tam je velik gumb) in v čarovniku | – | – |

Ob prekinitvi povezave SignalR se pod glavo pokaže pasica »Povezava je bila prekinjena …«; ob ponovni povezavi se podatki osvežijo. Če branje podatkov ne uspe, portal (ne mock) pokaže pasico z gumbom »Poskusi znova« (`retry-load`), ki vloge in sporočila prebere znova.

### Pregled (`/`)

| Akcija | Kaj naredi | Klic | Stanje API |
| --- | --- | --- | --- |
| `open-application` | kartica »Čaka na vas« (»Poglej ponudbo«, »Dopolni vlogo«), zavarovanje (»Podrobnosti«) ali vrstica vloge | `GET /api/v1/me/applications/{id}` | načrtovano (zdaj `GET /api/v1/applications/{id}` brez lastnika) |
| `download-policy` | prenos police s kartice zavarovanja | `GET /api/v1/me/applications/{id}/policy/document` | načrtovano (Policies) |
| `nav-new-application` | velik gumb »Zavaruj vozilo« | – | – |
| `show-closed-applications` | odpre seznam zaključenih vlog (zavrnjene, zaprte, potekle ponudbe) | – | – |

Kartice »Čaka na vas« pokažejo, kaj manjka in do kdaj, ali ceno in koliko dni ponudba še velja. Kartica zavarovanja pokaže obdobje, številko police in letno premijo.

### Zavarujte vozilo (`/nova`)

| Korak | Akcija | Kaj naredi | Klic | Stanje API |
| --- | --- | --- | --- | --- |
| 1 | `choose-insurance-type` | kartici AO ali AO in kasko, z opisom kritja | – | – |
| 1 | `choose-deductible` | franšiza pri kasku 0, 1 ali 2 % (tarifa `tarifa-v1`), privzeto 1 % | – | – |
| 2 | `enter-application-text` | sporočilo s svojimi besedami; shrani se kot dokument `vloga` | – | – |
| 2 | `add-text-example` | doda pogost stavek (npr. »Zavarovanje naj velja od …«) | – | – |
| 3 | `upload-document` | naloži datoteko ali jo povleci v režo; reže `prometno_dovoljenje` (obvezno), `potrdilo_o_skodnem_dogajanju` (priporočeno), pri kasku ploščice `foto_spredaj`, `foto_zadaj`, `foto_levo`, `foto_desno`, `foto_stevec`, ter `priloga` | – (pošlje se ob oddaji) | – |
| 3 | `remove-document` | odstrani datoteko ali fotografijo | – | – |
| 3 | `fill-sample-documents` | **samo mock**: napolni reže z vzorčnimi datotekami (v portalu se naložijo prave datoteke) | – | – |
| 4 | `wizard-edit-step` | »Uredi« pri povzetku skoči na korak 1, 2 ali 3 | – | – |
| 4 | `confirm-truthful` | potrditev, da so podatki resnični in da je stranka lastnik ali vpisani uporabnik vozila; brez nje oddaja ni mogoča | – | – |
| 4 | `submit-application` | oddaja; opozori, če manjka potrdilo ali fotografije (to vodi v dopolnitev); gostu odpre okno za prijavo | `POST /api/v1/applications` (multipart, glava `Idempotency-Key`, deli po režah, žeton stranke) | obstaja (zdaj brez žetona) |
| 4 (gost) | `register-and-submit` | »Ustvari račun in oddaj vlogo«: registracija v Keycloaku, nato oddaja osnutka | Keycloak `/auth?prompt=create`, nato `POST /api/v1/applications` | obstaja (oddaja zaenkrat v simulatorju) |
| 4 (gost) | `login-and-submit` | »Imam račun, prijava in oddaja«: prijava, nato oddaja osnutka | Keycloak `/auth`, nato `POST /api/v1/applications` | obstaja |
| 4 (gost) | `cancel-auth-submit` | zapre okno, osnutek ostane | – | – |
| vsi | `wizard-next`, `wizard-back`, `cancel-new-application` | premikanje po čarovniku, preklic | – | – |

Ob strani je seznam »Kaj potrebujete«. Po oddaji se odpre stran vloge z zahvalo, stanje se posodablja v živo. `Idempotency-Key` naj Angular ustvari enkrat na osnutek vloge, tako da ponovni klik ali ponovni poskus ne ustvari dvojnika (vloga V32).

### Vloga (`/vloga/:id`)

Na vrhu sta vozilo in potek v 4 korakih, pod njima **ena glavna kartica** glede na stanje, spodaj zaprta razdelka dokumentov in zgodovine.

| Stanje | Glavna kartica | Akcija | Kaj naredi | Klic | Stanje API |
| --- | --- | --- | --- | --- | --- |
| `ODDANA`, `V_OBRAVNAVI` | Pripravljamo vašo ponudbo / Vlogo pregleduje naš strokovnjak | – | kontrolni seznam korakov obdelave, posodablja se v živo | – | – |
| `CAKA_DOPOLNITEV` | Potrebujemo še en dokument | `upload-document`, `remove-document` | naloži manjkajoči dokument v režo iz zahteve | – | – |
| | | `toggle-supplement-message` | »Tega dokumenta nimam« odpre polje za sporočilo | – | – |
| | | `enter-supplement-message` | sporočilo zavarovalnici; shrani se kot dokument `sporocilo` | – | – |
| | | `send-supplement` | pošlje dopolnitev; omogočen, ko so naložene vse zahtevane reže ali je napisano sporočilo | `POST /api/v1/applications/{id}/supplements` (multipart, `Idempotency-Key`) | obstaja; obvestilo procesu (`supplement-received`) načrtovano |
| `PONUDBA` | Ponudba: cena na leto, kritja AO in kasko, rok | `accept-offer` | odpre okno za sprejem | – | – |
| | | `agree-terms`, `open-terms` | strinjanje z zavarovalnimi pogoji (obvezno), ogled pogojev | – | – |
| | | `confirm-accept-offer`, `cancel-accept-offer` | sprejem ali preklic | `POST /api/v1/me/applications/{id}/offer/acceptance` z `{ offerNumber, termsAccepted }` | načrtovano (Offers; sporočilo `offer-accepted` procesu) |
| | | `download-offer` | ponudba v PDF | `GET /api/v1/me/applications/{id}/offer/document` | načrtovano (Offers) |
| | | `show-price-explanation` | »Kako smo izračunali ceno«: utemeljitev, kaj je upoštevano, tarifa in pravila | – | – |
| `SPREJETA` | Hvala, ponudbo ste sprejeli | – | izdaja police v teku | – | – |
| `SKLENJENO` | Vaše vozilo je zavarovano | `download-policy`, `download-offer` | polica in ponudba v PDF | `GET /api/v1/me/applications/{id}/policy/document` | načrtovano (Policies) |
| `ZAVRNJENA`, `ZAPRTA`, `POTEKLA` | razlog | `nav-new-application` | »Oddaj novo vlogo« | – | – |
| vsa | Oddani dokumenti | `show-documents`, `download-document` | seznam in prenos oddanih dokumentov | `GET /api/v1/applications/{id}/documents/{documentId}/content` | obstaja |
| vsa | Zgodovina vloge | `show-history` | časovnica dogodkov vloge | iz `GET /api/v1/me/applications/{id}` | načrtovano |

### Sporočila (`/sporocila`)

| Akcija | Kaj naredi | Klic | Stanje API |
| --- | --- | --- | --- |
| `open-message` | odpre sporočilo in ga označi kot prebrano | `GET /api/v1/me/messages`, `POST /api/v1/me/messages/{id}/read` | načrtovano (Notifications) |
| `mark-message-unread` | sporočilo spet označi kot neprebrano | `DELETE /api/v1/me/messages/{id}/read` | načrtovano |
| `open-application` | gumb glede na vrsto sporočila: »Dopolni vlogo«, »Poglej ponudbo«, »Odpri polico«, »Odpri vlogo« | – | – |

Vrste sporočil: `supplement`, `offer`, `policy`, `rejection` (pozneje tudi `closed`, `expired`). Prava e-pošta se ne pošilja (konkretizacija 3.5).

### Demo orodja (samo mock)

Gumb »Demo« spodaj desno (pika kaže stanje povezave SignalR) odpre ploščo, ki sproži dogodke strežnika. V Angularju tega ni.

| Akcija | Kaj naredi |
| --- | --- |
| `toggle-simulator` | odpre ali zapre ploščo |
| `sim` | za izbrano odprto vlogo sproži `ApplicationUpdated`, `SupplementRequested`, `OfferReady`, `ApplicationRejected`, `ApplicationClosed`, `OfferExpired` ali `PolicyIssued` (gumbi glede na stanje vloge) |
| `sim-drop` | prekine povezavo SignalR za 3 s (pasica, nato ponovno branje podatkov) |
| `sim-reset` | ponastavi vzorčne podatke |

## 4. Stanja vloge, kot jih vidi stranka

| Stanje | Oznaka za stranko | Korak poteka | Iz česa izhaja | Akcija stranke |
| --- | --- | --- | --- | --- |
| `ODDANA` | Prejeto | Obdelava | Applications `ODDANA` | – |
| `V_OBRAVNAVI` | V obdelavi | Obdelava | Applications `V_OBRAVNAVI`; podrobnost (`progress`) iz koraka procesa | – |
| `CAKA_DOPOLNITEV` | Čaka na vas | Dopolnitev (oranžno) | proces čaka v `R_dop` (Počakaj na dopolnitev) | `send-supplement` |
| `PONUDBA` | Ponudba pripravljena | Ponudba (oranžno) | ponudba poslana, proces čaka na `offer-accepted` ali časovnik 30 dni | `accept-offer` |
| `SPREJETA` | Izdajamo polico | Zavarovano (v teku) | `offer-accepted` prejeto, polica se izdaja | – |
| `SKLENJENO` | Zavarovano | vsi končani | konec `E_sklenjeno` | `download-policy` |
| `ZAVRNJENA` | Zavrnjeno | Obdelava (ustavljeno) | tehnik: `zavrni_neveljavno`, konec `E_zavrnjena` | nova vloga |
| `ZAPRTA` | Zaprto | Obdelava (ustavljeno) | časovnik 7 dni, konec `E_zaprta` | nova vloga |
| `POTEKLA` | Ponudba potekla | Ponudba (ustavljeno) | časovnik 30 dni, konec `E_potekla` | nova vloga |

Kontrolni seznam med obdelavo: vloga prejeta → podatki iz dokumentov prebrani → vozilo in zavarovalna zgodovina preverjena → vozilo ocenjeno s fotografij (kasko) → pregled pri zavarovalnem strokovnjaku (če je bil) → priprava ponudbe. Stranka ne vidi zastavic, poti `PREGLED`/`SAMODEJNO` ali notranjih podatkov preverbe; vidi samo, da vlogo pregleduje strokovnjak.

## 5. Posodobitve v živo prek SignalR

### Zasnova

- **Hub:** `/hubs/customer`, predlagano v storitvi **Notifications**. Ta po konkretizaciji že posluša dogodke vloge (Kafka) in pošilja sporočila stranki, zato so dogodki SignalR le še en izhod istih podatkov.
- **Prijava:** žeton iz Keycloaka (`customer-portal`). Odjemalec ga pošlje z `accessTokenFactory`; pri WebSocketu strežnik prebere `access_token` iz poizvedbe (`JwtBearerEvents.OnMessageReceived` za pot `/hubs/customer`).
- **Skupine:** ob povezavi strežnik doda povezavo v skupino `customer:{sub}` (zahtevek `sub` iz žetona); vsak dogodek gre samo v skupino lastnika vloge.
- **Smer:** strežnik → odjemalec. Akcije stranke ostanejo klici REST; hub ne sprejema ukazov.
- **Izgubljeni dogodki:** SignalR ne hrani dogodkov. Ob `onreconnected` Angular ponovno prebere `GET /api/v1/me/applications` in `GET /api/v1/me/messages`, zato je stanje po prekinitvi vedno pravilno (v mocku: »Prekini povezavo za 3 s«).
- **Vir dogodkov:** dnevnik dogodkov v Applications (tabela `events`, »outbox«) → Kafka → Notifications → SignalR. Dogodki procesa (zahteva za dopolnitev, ponudba, polica) pridejo iz korakov procesa, ki jih izvajajo Notifications, Offers in Policies.

### Dogodki (strežnik → odjemalec)

| Dogodek | Vsebina | Učinek v portalu |
| --- | --- | --- |
| `ApplicationUpdated` | `{ applicationId, status, progress, text, vehicle?, occurredAt }`; `progress` je zadnji končani korak (`spis`, `podatki`, `registri`, `vozilo`), `pregled` pomeni pregled v teku; `vehicle` (`make`, `model`, `registration`) pride, ko so podatki izluščeni | posodobi stanje, kontrolni seznam, ime vozila in zgodovino |
| `SupplementRequested` | `{ applicationId, request: { round, maxRounds, deadline, message, missing: [{ slot, label, reason }] }, occurredAt }` | stanje `CAKA_DOPOLNITEV`, kartica z dopolnitvijo, obvestilo |
| `OfferReady` | `{ applicationId, offer: { number, mtpl, casco, total, validUntil, tariff, rulesVersion, considered[], justification }, occurredAt }` | stanje `PONUDBA`, kartica s ponudbo, obvestilo |
| `PolicyIssued` | `{ applicationId, policy: { number, validFrom, validTo, fileName }, occurredAt }` | stanje `SKLENJENO`, prenos police |
| `ApplicationRejected` | `{ applicationId, reason, occurredAt }` | stanje `ZAVRNJENA` z razlogom |
| `ApplicationClosed` | `{ applicationId, occurredAt }` | stanje `ZAPRTA` |
| `OfferExpired` | `{ applicationId, occurredAt }` | stanje `POTEKLA` |
| `MessageReceived` | `{ id, at, applicationId, kind, read, subject, body }` | novo sporočilo, značka neprebranih |

Zneski so nizi z dvema decimalkama, enako kot v Premium API.

### Angular (predlog)

```ts
// realtime.service.ts
const connection = new HubConnectionBuilder()
  .withUrl('/hubs/customer', { accessTokenFactory: () => auth.accessToken() })
  .withAutomaticReconnect()
  .build();
connection.on('OfferReady', e => store.offerReady(e));          // ... enako za ostale dogodke
connection.onreconnecting(() => status.set('Reconnecting'));
connection.onreconnected(() => { status.set('Connected'); store.reload(); });
```

- **`ApplicationStore`** (signals): `applications`, `messages`, `todo = computed(...)` (ponudbe in dopolnitve), `unreadCount = computed(...)`; metode za vsak dogodek iz tabele zgoraj.
- **Storitve REST:** `ApplicationsApi` (oddaja, dopolnitev, dokumenti), `OffersApi` (ponudba, sprejem, PDF), `PoliciesApi` (PDF police), `MessagesApi` (sporočila).
- **`RealtimeService`:** ena povezava za celo aplikacijo, odprta po prijavi in zaprta ob odjavi; signal `connectionState` za pasico ob prekinitvi.

## 6. Kaj mora zagotoviti zaledje (načrtovano)

| Potreba portala | Kje | Opomba |
| --- | --- | --- |
| vloge prijavljene stranke (`/api/v1/me/applications`) | Applications | vloga potrebuje lastnika (`sub` iz žetona) in preverjanje žetona; zdaj ga Applications nima |
| ime vozila po izluščenju | Applications | povzetek vozila iz zapisa izluščenih podatkov v odgovoru in v `ApplicationUpdated` |
| oddaja zažene proces | Applications | po oddaji objavi `application-received` (zdaj to naredi testni skript) |
| vrsta zavarovanja in franšiza | Applications | oddaja ju zdaj ne sprejema (samo dokumente po režah); polji ali zapis v besedilo `vloga` |
| dopolnitev obvesti proces | Applications | po `POST …/supplements` objavi `supplement-received` |
| ponudba, sprejem, PDF ponudbe | Offers | sprejem s `termsAccepted` objavi `offer-accepted` procesu |
| polica v PDF | Policies | |
| sporočila in hub `/hubs/customer` | Notifications | posluša dogodke vloge (Kafka) |
| CORS in pot do storitev | prehod ali BFF | portal (`localhost:4200`) kliče več storitev; en vhod (npr. YARP) poenostavi CORS in žetone |
