# Portal za stranko (Angular)

Spletni vmesnik za stranko (konkretizacija, razdelka 3.5 in 4.2): oddaja vloge za AO ali AO in kasko, dopolnitev, ponudba, polica in simuliran nabiralnik. Narejen je po klikabilnem mocku [`../mock`](../mock); zasloni, besedila, videz in oznake `data-action` so enaki, katalog akcij je v [`../mock/actions.md`](../mock/actions.md).

Angular 22 (samostojne komponente, signali, brez zone.js), testi z Vitest.

## Zagon

```bash
docker compose up --build -d --wait   # Keycloak, storitve, Camunda in prehod :8090
cd frontend/portal
npm ci
npm start                             # http://localhost:4200
```

Port mora biti 4200, ker odjemalec `customer-portal` v Keycloaku dovoli preusmeritve samo na `http://localhost:4200/*`. V Claude Code je ista nastavitev v `.claude/launch.json` (`portal`).

- **Prijava:** `stranka1` / `geslo-dev` (v simulatorju ima 5 vzorčnih vlog v različnih stanjih, v pravem zaledju začne brez vlog).
- **Registracija:** »Ustvarite ga« ali »Ustvari račun in oddaj vlogo« odpre registracijo v Keycloaku (`prompt=create`); nova stranka dobi vlogo `stranka` in začne brez vlog.

```bash
npm test -- --watch=false   # enotski testi (Vitest, jsdom)
npm run build               # produkcijska gradnja v dist/portal
```

## Povezava z zaledjem

Prijava gre prek Keycloaka (authorization code + PKCE, knjižnica `oidc-client-ts`, žetoni v `sessionStorage`). Podatki pridejo iz storitev Applications, Offers, Policies in Notifications prek prehoda `http://localhost:8090`. Portal kliče relativne poti; dev strežnik `/api/v1/me` in `/hubs` posreduje prehodu (`proxy.conf.json`), zato brskalnik ne potrebuje CORS.

Komponente in `ApplicationStore` poznajo samo abstraktne razrede v `src/app/core/api/apis.ts`. Izvedba je v `src/app/core/http/`:

- **REST** (`http-apis.ts`): `HttpApplicationsApi`, `HttpOffersApi`, `HttpPoliciesApi`, `HttpMessagesApi`; žeton doda `auth.interceptor.ts`, potečenega prej obnovi `AuthService.freshToken()`;
- **dogodki v živo** (`signalr-hub.ts`): hub `/hubs/customer` s knjižnico `@microsoft/signalr`; prvo in prekinjeno povezavo poskuša vzpostaviti, dokler je stranka prijavljena;
- po vsaki vzpostavljeni povezavi portal podatke prebere znova, ker SignalR dogodkov ne hrani. Dogodek, ki ga je odgovor REST že vseboval, se ne uporabi še enkrat.

Če zaledje ni dosegljivo, se pod glavo pokaže pasica z gumbom »Poskusi znova«.

Poti, polja in dogodki so opisani v [services/README.md](../../services/README.md).

**Agenti so še nadomestki** (`camunda/stubs/`): odgovore poznajo samo za testne vloge. Vloga, oddana v portalu, zato pride do stanja »V obdelavi« in tam obstane (incident »no test case« v Camunda Operate), dokler ji ne določimo testnega primera s spremenljivko procesa `testCase` in razrešimo incidenta; tako dela `camunda/tests/test_customer_journey.py`.

### Simulator

Za delo na vmesniku brez storitev (potreben je samo Keycloak) v `src/environments/environment.ts` vklopi `simulator: true`. Vse podatke tedaj daje `src/app/core/sim/`:

- podatki vsake stranke so v `localStorage` (ključ `ais10.sim.<sub>`), naložene datoteke v IndexedDB, zato preživijo osvežitev strani;
- po oddaji teče skriptan proces: koraki obdelave v živo, nato ponudba; brez potrdila o škodnem dogajanju ali brez fotografij (kasko) najprej zahteva za dopolnitev; po sprejemu ponudbe polica;
- gumb **Demo** spodaj desno sproži dogodke strežnika (pregled pri tehniku, dopolnitev, zavrnitev, potek ponudbe …), prekine povezavo za 3 s in ponastavi podatke.

Zneski in besedila v simulatorju so izmišljeni; premije ne računa storitev Premium.

## Zgradba

| Pot | Vsebina |
| --- | --- |
| `src/app/core/models.ts`, `labels.ts`, `application.ts`, `format.ts` | tipi, oznake za stranko, potek v 4 korakih in kontrolni seznam, zapis zneskov in datumov |
| `src/app/core/auth/` | `AuthService` (Keycloak), `authGuard` |
| `src/app/core/api/apis.ts` | vmesniki do zaledja |
| `src/app/core/http/` | izvedba vmesnikov: REST, hub SignalR, žeton |
| `src/app/core/sim/` | simulator: `SimBackend`, `SimHub`, vzorčni podatki, ponudniki |
| `src/app/core/store/` | `ApplicationStore` (signali) in učinki dogodkov v živo |
| `src/app/core/session.service.ts` | po prijavi naloži podatke in odpre povezavo v živo, ob ponovni povezavi podatke prebere znova |
| `src/app/core/draft.service.ts` | osnutek čarovnika (`sessionStorage`, datoteke v IndexedDB), `Idempotency-Key` na osnutek, pravila čarovnika |
| `src/app/layout/`, `shared/` | glava, obvestila, ikone, reže za nalaganje, okno |
| `src/app/pages/` | začetna stran, pregled, čarovnik `/nova`, vloga `/vloga/:id`, sporočila `/sporocila`, povratek iz prijave `/auth/callback` |
| `src/app/dev/demo-panel.ts` | demo orodja simulatorja |
| `src/styles.scss` | tema (spremenljivke `:root`) in slogi iz mocka |
