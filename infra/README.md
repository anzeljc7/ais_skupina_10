# Infrastruktura

Komponente, ki jih ne pišemo sami, ampak jih samo nastavimo. Zaženejo se z `docker-compose.yml` v korenu repozitorija.

| Mapa | Komponenta | Port (gostitelj) |
| --- | --- | --- |
| `postgres/` | PostgreSQL 18, ena instanca, za vsako komponento svoja baza in prijavna vloga | 5433 (samo `127.0.0.1`) |
| `keycloak/` | Keycloak 26 v optimiziranem (produkcijskem) načinu, realm `ais10`, podatki v PostgreSQL | 8180 |
| `camunda/` | Camunda 8.10 (Zeebe, Operate, Tasklist v enem vsebniku), Connectors, samodejna namestitev modelov | 8080 |
| – | Kafka 4.4 (`apache/kafka`, KRaft, en vozel): dogodki vloge iz Applications v Notifications | 9094 (samo `127.0.0.1`) |
| `gateway/` | prehod za portal (nginx 1.30): poti stranke vseh storitev in hub SignalR na enem izvoru | 8090 (samo `127.0.0.1`) |

```bash
docker compose up --build -d --wait
bash infra/keycloak/smoke-test.sh
python infra/camunda/smoke_test.py
```

Gesla in skrivnosti imajo v `docker-compose.yml` razvojne privzete vrednosti. Za drugačne vrednosti kopiraj `.env.example` v `.env` (`.env` je v `.gitignore`).

## PostgreSQL

- Skripte v `postgres/initdb/` se izvedejo **samo ob prvem zagonu**, ko je volumen `postgres-data` prazen. Po spremembi skripte: `docker compose down -v` (pobriše vse podatke).
- Baze in vloge: `keycloak`, `camunda`, `applications` (spis vloge, dokumenti, dnevnik dogodkov; geslo `APPLICATIONS_DB_PASSWORD`), `offers`, `policies` in `notifications` (sporočila strankam; `NOTIFICATIONS_DB_PASSWORD`). Shemo vsaka komponenta ustvari sama.
- Nova storitev z bazo dobi svojo vlogo in bazo v `01-create-databases.sh` in geslo v okoljski spremenljivki. Superuporabnika `postgres` storitve ne uporabljajo.
- Ker se skripte izvedejo samo na praznem volumnu, po dodani bazi (zadnja: `notifications`) enkrat poženi `docker compose down -v`. To pobriše tudi stanje Keycloaka in Camunde; oboje se ob naslednjem `up` postavi znova.
- Port na gostitelju je 5433, ker 5432 pogosto zaseda lokalno nameščen PostgreSQL. Spremeniš ga s `POSTGRES_HOST_PORT`.

## Kafka

- En vozel v načinu KRaft (broker in kontroler hkrati), brez ZooKeeperja. Podatki so v volumnu `kafka-data`.
- Tema `application-events` (3 particije, ključ je id vloge, zato dogodki ene vloge ostanejo po vrsti). Ustvarita jo storitvi sami (Applications ob prvi objavi, Notifications ob zagonu); broker tem ne ustvarja sam (`KAFKA_AUTO_CREATE_TOPICS_ENABLE=false`).
- Vsebniki se povežejo na `kafka:9092`, orodja na gostitelju na `localhost:9094`, npr.:

  ```bash
  docker compose exec kafka /opt/kafka/bin/kafka-console-consumer.sh --bootstrap-server localhost:9092 \
    --topic application-events --from-beginning --property print.key=true
  ```

- Izguba volumna ne izgubi dogodkov: Applications jih hrani v dnevniku (`events`), Notifications pa sporočila v svoji bazi.

## Prehod za portal

Portal kliče storitve na enem izvoru, `http://localhost:8090`. Prehod (`gateway/default.conf`) razdeli poti stranke:

| Pot | Storitev |
| --- | --- |
| `/api/v1/me/applications/{id}/offer/...` (sprejem, PDF ponudbe) | Offers |
| `/api/v1/me/applications/{id}/policy/...` (PDF police) | Policies |
| `/api/v1/me/applications...` (oddaja, dopolnitev, vloge, dokumenti) | Applications |
| `/api/v1/me/messages...` | Notifications |
| `/hubs/customer` (negotiate, WebSocket, long polling) | Notifications |

- Drugih poti ne spusti (404 v obliki ProblemDetails); interne poti procesa, agentov in testov ostanejo v omrežju Docker. Glavo `X-Actor` odstrani, ker akterja poti stranke določi žeton.
- Žeton preverja storitev, ne prehod; brez žetona je odgovor storitve 401.
- V dnevnik dostopa zapiše pot brez poizvedbe, ker ima povezava na hub žeton v `access_token`.
- Dev strežnik portala (`:4200`) posreduje `/api/v1/me` in `/hubs` prehodu (`frontend/portal/proxy.conf.json`), zato brskalnik vidi en izvor in CORS ni potreben.
- Če storitev za potjo ne teče, prehod vrne 503 (ProblemDetails). Naslove storitev razreši ob vsakem klicu (DNS Dockerja), zato ponovno ustvarjen vsebnik najde brez ponovnega zagona.

Celotno pot stranke prek prehoda preveri `python -m pytest -q camunda/tests/test_customer_journey.py`.

## Keycloak

`keycloak/Dockerfile` z ukazom `kc.sh build` vgradi nastavitve za čas gradnje (baza `postgres`, endpointa za zdravje in metrike). Zažene se s `start --optimized --import-realm`. Realm se uvozi iz `keycloak/realm/ais10-realm.json`. Če realm v bazi že obstaja, se uvoz preskoči.

**Vir resnice je datoteka JSON, ne administratorska konzola.** Spremembe naredi v datoteki in realm ponovno uvozi z `docker compose down -v && docker compose up --build -d --wait`. Skrivnosti so v datoteki zapisane kot `${AGENT_INTAKE_CLIENT_SECRET}` in `${TEST_USER_PASSWORD}`, Keycloak pa jih ob uvozu prebere iz okolja.

### Realm `ais10`

| Vloga | Kdo |
| --- | --- |
| `stranka` | stranka v vmesniku za stranko |
| `tehnik` | zavarovalni tehnik (pregled primerov z zastavicami) |
| `agent` | agenti (Python, LangGraph) |

| Odjemalec | Tok | Vloge v žetonu |
| --- | --- | --- |
| `agent-intake` | client credentials, agent za sprejem (skrivnost `AGENT_INTAKE_CLIENT_SECRET`) | `agent` |
| `agent-assessment` | client credentials, agent za oceno vozila (`AGENT_ASSESSMENT_CLIENT_SECRET`) | `agent` |
| `agent-justification` | client credentials, agent za utemeljitev ponudbe (`AGENT_JUSTIFICATION_CLIENT_SECRET`) | `agent` |
| `camunda` | authorization code (zaupni odjemalec), prijava v Operate in Tasklist | `tehnik` |
| `camunda-automation` | client credentials, namestitev modelov in testi | – (vloga v Camundi) |
| `connectors` | client credentials, izvajalec konektorjev | – (vloga v Camundi) |
| `applications` | client credentials, Applications objavi procesu `application-received` in `supplement-received` | – (vloga v Camundi) |
| `offers` | client credentials, Offers objavi procesu `offer-accepted` | – (vloga v Camundi) |
| `customer-portal` | authorization code + PKCE S256 (javni odjemalec), preusmeritve samo na `http://localhost:4200/*` | `stranka` |

Odjemalci imajo izklopljen »Full scope allowed«. V žeton gredo samo vloge, naštete v `scopeMappings`. Password grant (direct access grants) je izklopljen povsod.

Registracija je vklopljena za portal za stranko (`prompt=create`, brez potrditve e-pošte). Privzeta vloga `default-roles-ais10` vsebuje `stranka`, zato vsak nov uporabnik dobi to vlogo.

**Številka stranke** pri zavarovalnici je atribut uporabnika `customerNumber`; v žetonu portala je `customer_number`. Z njo Registries preveri lastništvo vozila in škodno zgodovino, zato jo lahko vpiše samo administrator (profil uporabnika v realmu, `components`), stranka ne. `stranka1` ima `S-1004` (vlagatelj vloge V04). Kdor se registrira sam, številke nima in gre njegova vloga k tehniku; dodeliš mu jo v administratorski konzoli (Users → uporabnik → »Številka stranke pri zavarovalnici«), velja od naslednje prijave.

Testna uporabnika: `tehnik1` (vloga `tehnik`) in `stranka1` (vloga `stranka`), geslo `TEST_USER_PASSWORD` (privzeto `geslo-dev`). Administratorska konzola: <http://localhost:8180/admin>, uporabnik `admin`, geslo `KEYCLOAK_ADMIN_PASSWORD` (privzeto `admin-dev`).

```bash
curl -s -X POST localhost:8180/realms/ais10/protocol/openid-connect/token \
  -d grant_type=client_credentials -d client_id=agent-intake -d client_secret=agent-intake-dev-secret
```

### Pravice agentov na strežnikih MCP

Vsak agent ima svojega odjemalca. Pravice za orodja so **vloge odjemalcev** (client roles) `mcp-applications` in `mcp-registries`, ki predstavljata strežnika MCP:

| Agent | Vloge `mcp-applications` | Vloge `mcp-registries` |
| --- | --- | --- |
| `agent-intake` | `documents:read`, `extraction:write` | – |
| `agent-assessment` | `extraction:read`, `photos:read`, `assessment:write` | `value:read` |
| `agent-justification` | `extraction:read`, `premium:read`, `justification:write` | – |

- V žetonu so v `resource_access.<strežnik>.roles`; strežnik mora biti naveden tudi v `aud`. Oboje doda Keycloak sam.
- Vloga mora biti v realmu na dveh mestih: pri servisnem računu agenta (`clientRoles`) in v `clientScopeMappings`. Če manjka na enem, je ni v žetonu.
- Realm namenoma ne našteva svojih `clientScopes`: če jih, Keycloak ob uvozu ne ustvari vgrajenih (`basic`, `roles` …) in prijava v Camundo ne deluje.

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
| `camunda-stubs` | nadomestki za agente in storitve, ki še ne obstajajo (`../camunda/stubs/`) |
| `camunda-deploy` | enkraten vsebnik: ob vsakem `up` namesti modele iz mape `camunda/` (`camunda/deploy.sh`) in se ustavi; če namestitev ne uspe, se Connectors ne zaženejo in `up` vrne napako |

- **Operate:** <http://localhost:8080/operate>, **Tasklist:** <http://localhost:8080/tasklist>. Nastavitve so v `camunda/application.yaml`.
- **Prijava je prek Keycloaka** (realm `ais10`, odjemalec `camunda`). Brskalnik preusmeri na `localhost:8180`, Camunda pa žetone in ključe bere prek `keycloak:8080`, zato v nastavitvah ni `issuer-uri`, ampak ločeni naslovi.
- **Pravice:** vklopljene. Vloga realma `tehnik` se s pravilom `tehnik` preslika v vlogo Camunde `admin` (poenostavitev za prototip). Uporabnik z drugo vlogo (npr. `stranka1`) se prijavi, nima pa dostopa do nobene komponente. Testni uporabnik: `tehnik1` / `TEST_USER_PASSWORD` (privzeto `geslo-dev`).
- **REST API** (`http://localhost:8080/v2`) zahteva žeton z občinstvom `camunda`. Strojni odjemalci v realmu: `camunda-automation` (vloga `admin`; namestitev modelov, testi), `connectors` (vloga `connectors`) ter storitvi `applications` in `offers` (vloga `connectors`, najmanjša privzeta vloga, ki sme objavljati sporočila). Camunda jih loči od ljudi po zahtevku `client_id`.

```bash
TOKEN=$(curl -s -X POST localhost:8180/realms/ais10/protocol/openid-connect/token \
  -d grant_type=client_credentials -d client_id=camunda-automation -d client_secret=automation-dev-secret \
  | sed -n 's/.*"access_token":"\([^"]*\)".*/\1/p')
curl -H "Authorization: Bearer $TOKEN" localhost:8080/v2/topology
```
- **Podatki:** stanje Zeebe (nameščeni modeli, instance v teku, časovniki, odprte naloge) je v volumnu `camunda-data`, zgodovina za Operate in Tasklist pa v bazi `camunda` v PostgreSQL. Elasticsearch ni potreben.
- **Dokumenti:** kopije fotografij in dokumentov za obrazec tehnika so v lokalni shrambi Camunde (`camunda.document` v `camunda/application.yaml`, volumen `camunda-documents`). Privzeta shramba je v pomnilniku, zato bi odprte naloge ob ponovnem zagonu ostale brez fotografij. Kopij se ne briše samodejno; pobriše jih `docker compose down -v`. Lokalna shramba je primerna samo za razvoj.
- **Modeli** so v mapi [`camunda/`](../camunda/README.md) v korenu repozitorija. Vir resnice je git; po `down -v` se ob naslednjem `up` namestijo znova.
- Baza `camunda` se ustvari v `postgres/initdb/`, torej samo na praznem volumnu. Če imaš PostgreSQL iz časa pred Camundo, poženi enkrat `docker compose down -v`.
