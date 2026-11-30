# Infrastruktura

Komponente, ki jih ne pišemo sami, ampak jih samo nastavimo. Zaženejo se z `docker-compose.yml` v korenu repozitorija.

| Mapa | Komponenta | Port (gostitelj) |
| --- | --- | --- |
| `postgres/` | PostgreSQL 18, ena instanca, za vsako komponento svoja baza in prijavna vloga | 5433 (samo `127.0.0.1`) |
| `keycloak/` | Keycloak 26 v optimiziranem (produkcijskem) načinu, realm `ais10`, podatki v PostgreSQL | 8180 |
| `camunda/` | Camunda 8.10 (Zeebe, Operate, Tasklist v enem vsebniku), Connectors, samodejna namestitev modelov | 8080 |

```bash
docker compose up --build -d --wait
bash infra/keycloak/smoke-test.sh
python infra/camunda/smoke_test.py
```

Gesla in skrivnosti imajo v `docker-compose.yml` razvojne privzete vrednosti. Za drugačne vrednosti kopiraj `.env.example` v `.env` (`.env` je v `.gitignore`).

## PostgreSQL

- Skripte v `postgres/initdb/` se izvedejo **samo ob prvem zagonu**, ko je volumen `postgres-data` prazen. Po spremembi skripte: `docker compose down -v` (pobriše vse podatke).
- Nova storitev z bazo (npr. `Applications.Api`) dobi svojo vlogo in bazo v `01-create-databases.sh` in geslo v okoljski spremenljivki. Superuporabnika `postgres` storitve ne uporabljajo.
- Port na gostitelju je 5433, ker 5432 pogosto zaseda lokalno nameščen PostgreSQL. Spremeniš ga s `POSTGRES_HOST_PORT`.

## Keycloak

`keycloak/Dockerfile` z ukazom `kc.sh build` vgradi nastavitve za čas gradnje (baza `postgres`, endpointa za zdravje in metrike). Zažene se s `start --optimized --import-realm`. Realm se uvozi iz `keycloak/realm/ais10-realm.json`. Če realm v bazi že obstaja, se uvoz preskoči.

**Vir resnice je datoteka JSON, ne administratorska konzola.** Spremembe naredi v datoteki in realm ponovno uvozi z `docker compose down -v && docker compose up --build -d --wait`. Skrivnosti so v datoteki zapisane kot `${AGENTS_CLIENT_SECRET}` in `${TEST_USER_PASSWORD}`, Keycloak pa jih ob uvozu prebere iz okolja.

### Realm `ais10`

| Vloga | Kdo |
| --- | --- |
| `stranka` | stranka v vmesniku za stranko |
| `tehnik` | zavarovalni tehnik (pregled primerov z zastavicami) |
| `agent` | agenti (Python, LangGraph) |

| Odjemalec | Tok | Vloge v žetonu |
| --- | --- | --- |
| `agents` | client credentials (zaupni odjemalec, skrivnost `AGENTS_CLIENT_SECRET`) | `agent` |
| `customer-portal` | authorization code + PKCE S256 (javni odjemalec), preusmeritve samo na `http://localhost:4200/*` | `stranka` |

Odjemalci imajo izklopljen »Full scope allowed«. V žeton gredo samo vloge, naštete v `scopeMappings`. Password grant (direct access grants) je izklopljen povsod.

Testna uporabnika: `tehnik1` (vloga `tehnik`) in `stranka1` (vloga `stranka`), geslo `TEST_USER_PASSWORD` (privzeto `geslo-dev`). Administratorska konzola: <http://localhost:8180/admin>, uporabnik `admin`, geslo `KEYCLOAK_ADMIN_PASSWORD` (privzeto `admin-dev`).

```bash
curl -s -X POST localhost:8180/realms/ais10/protocol/openid-connect/token \
  -d grant_type=client_credentials -d client_id=agents -d client_secret=agents-dev-secret
```

### Naslovi znotraj omrežja Docker

Izdajatelj (`iss`) je vedno `http://localhost:8180/realms/ais10`, ker je tako nastavljen `KC_HOSTNAME`. Zaradi `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true` lahko vsebniki do endpointov za žetone in ključe (token, JWKS) dostopajo prek `http://keycloak:8080`. Storitev .NET zato nastavimo takole:

- `MetadataAddress = http://keycloak:8080/realms/ais10/.well-known/openid-configuration`
- `ValidIssuer = http://localhost:8180/realms/ais10`

Zdravje je na upravljalskem portu 9000 (`/health/ready`), ki ni izpostavljen gostitelju. Metrike so na `/metrics`.

## Camunda

| Vsebnik | Vloga |
| --- | --- |
| `camunda` | Zeebe (izvajanje procesa), Operate (nadzor instanc), Tasklist (naloge tehnika) in REST API `/v2` |
| `connectors` | izvaja konektorje v modelih, npr. klice REST do storitev .NET |
| `camunda-deploy` | enkraten vsebnik: ob vsakem `up` namesti modele iz mape `camunda/` (`camunda/deploy.sh`) in se ustavi |

- **Operate:** <http://localhost:8080/operate>, **Tasklist:** <http://localhost:8080/tasklist>. Uporabnika: `admin` / `CAMUNDA_ADMIN_PASSWORD` (privzeto `admin-dev`) in `tehnik1` / `TEST_USER_PASSWORD` (privzeto `geslo-dev`). Nastavitve so v `camunda/application.yaml`.
- **Prijava** je vgrajena (basic). Povezava z realmom `ais10` prek OIDC je odprta odločitev.
- **REST API** (`http://localhost:8080/v2`) je brez prijave (`unprotectedApi: true`), da lahko skripte in testi nameščajo modele in zaganjajo instance. To velja samo za lokalno okolje.
- **Podatki:** stanje Zeebe (nameščeni modeli, instance v teku, časovniki, odprte naloge) je v volumnu `camunda-data`, zgodovina za Operate in Tasklist pa v bazi `camunda` v PostgreSQL. Elasticsearch ni potreben.
- **Modeli** so v mapi [`camunda/`](../camunda/README.md) v korenu repozitorija. Vir resnice je git; po `down -v` se ob naslednjem `up` namestijo znova.
- Baza `camunda` se ustvari v `postgres/initdb/`, torej samo na praznem volumnu. Če imaš PostgreSQL iz časa pred Camundo, poženi enkrat `docker compose down -v`.
