# Portal za stranko (Angular)

Spletni vmesnik za stranko (konkretizacija, razdelka 3.5 in 4.2): oddaja vloge za AO ali AO in kasko, dopolnitev, ponudba, polica in simuliran nabiralnik. Narejen je po klikabilnem mocku [`../mock`](../mock); zasloni, besedila, videz in oznake `data-action` so enaki, katalog akcij je v [`../mock/actions.md`](../mock/actions.md).

Angular 22 (samostojne komponente, signali, brez zone.js), testi z Vitest.

## Zagon

```bash
docker compose up --build -d --wait keycloak   # prijava (realm ais10, odjemalec customer-portal)
cd frontend/portal
npm ci
npm start                                      # http://localhost:4200
```

Port mora biti 4200, ker odjemalec `customer-portal` v Keycloaku dovoli preusmeritve samo na `http://localhost:4200/*`. V Claude Code je ista nastavitev v `.claude/launch.json` (`portal`).

- **Prijava:** `stranka1` / `geslo-dev` (vzorčna stranka s 5 vlogami v različnih stanjih).
- **Registracija:** »Ustvarite ga« ali »Ustvari račun in oddaj vlogo« odpre registracijo v Keycloaku (`prompt=create`); nova stranka dobi vlogo `stranka` in začne brez vlog.

```bash
npm test -- --watch=false   # enotski testi (Vitest, jsdom)
npm run build               # produkcijska gradnja v dist/portal
```

## Prijava je prava, podatki so simulirani

Prijava gre prek Keycloaka (authorization code + PKCE, knjižnica `oidc-client-ts`, žetoni v `sessionStorage`). Storitve, ki jih portal potrebuje (Applications, Offers, Policies, Notifications in hub SignalR `/hubs/customer`), obstajajo in so dosegljive prek prehoda `http://localhost:8090` (`docker compose up --build -d --wait`); dev strežnik jim posreduje `/api/v1/me` in `/hubs` (`proxy.conf.json`). Portal jih še ne kliče: vse podatke zaenkrat daje **simulator v brskalniku** (`src/app/core/sim/`):

- podatki vsake stranke so v `localStorage` (ključ `ais10.sim.<sub>`), naložene datoteke v IndexedDB, zato preživijo osvežitev strani;
- po oddaji teče skriptan proces: koraki obdelave v živo, nato ponudba; brez potrdila o škodnem dogajanju ali brez fotografij (kasko) najprej zahteva za dopolnitev; po sprejemu ponudbe polica;
- vsak klic, ki ga bo naredila prava storitev, se izpiše v konzolo brskalnika (`[api] POST /api/v1/applications …`);
- gumb **Demo** spodaj desno sproži dogodke strežnika (pregled pri tehniku, dopolnitev, zavrnitev, potek ponudbe …), prekine povezavo za 3 s in ponastavi podatke. Prikazan je samo, ko je v `src/environments/environment.ts` vklopljen `simulator`.

Zneski in besedila v simulatorju so izmišljeni; premije ne računa storitev Premium.

### Zamenjava simulatorja s pravo storitvijo

Komponente in `ApplicationStore` poznajo samo abstraktne razrede v `src/app/core/api/apis.ts` (`ApplicationsApi`, `OffersApi`, `PoliciesApi`, `MessagesApi`, `CustomerHub`). Ko storitev obstaja:

1. napiši implementacijo s `HttpClient` (npr. `HttpApplicationsApi`) oziroma `@microsoft/signalr` za hub (`accessTokenFactory: () => auth.accessToken()`, `withAutomaticReconnect()`);
2. v `src/app/core/sim/provide.ts` oziroma `app.config.ts` zamenjaj ponudnika za ta razred;
3. kliči relativne poti (`/api/v1/me/...`, `/hubs/customer`): `proxy.conf.json` jih pošlje prehodu na `127.0.0.1:8090`, zato brskalnik ne potrebuje CORS.

Poti, polja in dogodki so opisani v [services/README.md](../../services/README.md); odstopanja od dogovora s frontendom so v [načrtu storitev](../../docs/documents/nacrt-storitev.md) (razdelek »Za druge ekipe«). Oddaja (`POST /api/v1/me/applications`) sprejme vrsto zavarovanja in franšizo v poljih `insuranceType` in `deductible`.

## Zgradba

| Pot | Vsebina |
| --- | --- |
| `src/app/core/models.ts`, `labels.ts`, `application.ts`, `format.ts` | tipi, oznake za stranko, potek v 4 korakih in kontrolni seznam, zapis zneskov in datumov |
| `src/app/core/auth/` | `AuthService` (Keycloak), `authGuard` |
| `src/app/core/api/apis.ts` | vmesniki do zaledja |
| `src/app/core/sim/` | simulator: `SimBackend`, `SimHub`, vzorčni podatki, ponudniki |
| `src/app/core/store/` | `ApplicationStore` (signali) in učinki dogodkov v živo |
| `src/app/core/session.service.ts` | po prijavi naloži podatke in odpre povezavo v živo, ob ponovni povezavi podatke prebere znova |
| `src/app/core/draft.service.ts` | osnutek čarovnika (`sessionStorage`, datoteke v IndexedDB), `Idempotency-Key` na osnutek, pravila čarovnika |
| `src/app/layout/`, `shared/` | glava, obvestila, ikone, reže za nalaganje, okno |
| `src/app/pages/` | začetna stran, pregled, čarovnik `/nova`, vloga `/vloga/:id`, sporočila `/sporocila`, povratek iz prijave `/auth/callback` |
| `src/app/dev/demo-panel.ts` | demo orodja simulatorja |
| `src/styles.scss` | tema (spremenljivke `:root`) in slogi iz mocka |
