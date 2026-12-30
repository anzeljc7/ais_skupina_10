# ais_skupina_10

Digitalna transformacija sklepanja avtomobilskega zavarovanja (AO in kasko) z agentno podporo. Projekt skupine 10 pri predmetu AIS.

| Mapa | Vsebina |
| --- | --- |
| `docs/` | prijava teme, konkretizacija problema, ciljev in tehničnih zahtev, modela BPMN AS-IS in TO-BE |
| `test-cases/` | kalkulator pričakovanih rezultatov (Python, paket `underwriting`), testna zbirka 36 vlog, podatki simuliranih registrov, dokazi |
| `test-documents/` | dokumenti strank za 36 vlog (`development/` in `held-out/`) |
| [evaluation/as-is/](evaluation/as-is/README.md) | Ročna obravnava v paru, časovni žigi in poročilo za primerjavo AS-IS s TO-BE. Zagon s `python evaluation/as-is/app.py --open`. |
| `services/` | mikrostoritve .NET: `Registries.Api` (simulirani registri in preverba podatkov), `Premium.Api` (izračun premije), `Applications.Api` (spis vloge z dokumenti in dnevnikom dogodkov), `Offers.Api` (ponudba), `Policies.Api` (polica) in `Notifications.Api` (sporočila stranki in dogodki v živo); glej [services/README.md](services/README.md) |
| `mcp-servers/` | strežniki MCP v Pythonu, ki agentom odpirajo orodja: `mcp-registries` (vrednost vozila) in `mcp-applications` (dokumenti, izluščeni podatki, ocena vozila); glej [mcp-servers/README.md](mcp-servers/README.md) |
| `agents/` | agenta v Pythonu (LangGraph), ki v procesu nadomestita nadomestka: za sprejem (`intake/`) in za oceno vozila (`assessment/`), s skupno kodo v `common/`; glej [agents/README.md](agents/README.md) |
| `camunda/` | izvedljiv model procesa TO-BE (BPMN), tabeli DMN, obrazec tehnika, nadomestki za agente in storitve; glej [camunda/README.md](camunda/README.md) |
| `frontend/` | portal za stranko v Angularju (`portal/`, prijava prek Keycloaka, podatki in dogodki v živo iz storitev prek prehoda `:8090`) in klikabilen mock (`mock/`); glej [frontend/portal/README.md](frontend/portal/README.md) |
| `infra/` | infrastruktura: PostgreSQL, Camunda, Keycloak (realm `ais10`, vloge `stranka`, `tehnik`, `agent`), Kafka in prehod za portal (nginx); glej [infra/README.md](infra/README.md) |

## Hitri zagon

```bash
# kalkulator in referenca za storitve
cd test-cases/calculator && python -m pytest -q && cd ../..

# mikrostoritve: testi (potrebujejo Docker) in vsebniki
dotnet test services/Insurance.slnx
docker compose up --build -d --wait   # Registries :8081, Premium :8082, Applications :8083, mcp-registries :8084, mcp-applications :8085, Offers :8086, Policies :8087, Notifications :8088, prehod :8090, Kafka :9094, Keycloak :8180, PostgreSQL :5433, Camunda :8080
bash infra/keycloak/smoke-test.sh     # realm ais10: žetoni, vloge, odjemalci
python infra/camunda/smoke_test.py    # Camunda: model nameščen, vloga zažene instanco
python -m pytest -q -m stack mcp-servers/tests   # strežniki MCP s pravimi žetoni (odvisnosti: mcp-servers/requirements-dev.txt)
python -m pytest -q camunda/tests     # tabeli DMN proti kalkulatorju, razvojne vloge skozi celoten proces in pot stranke prek prehoda
python camunda/tests/applications.py V04   # odda dokumente razvojne vloge V04 in zažene proces

# portal za stranko (http://localhost:4200, prijava stranka1 / geslo-dev)
cd frontend/portal && npm ci && npm start
```

CI (`.github/workflows/ci.yml`) ob vsakem pushu požene pytest, gradnjo in teste portala, preveri, da je referenca za storitve aktualna, požene `dotnet test` ter teste strežnikov MCP in agentov (s placeholderjem), zgradi slike Docker, postavi celotno okolje ter požene smoke teste, teste tabel DMN in procesne teste.

Imena v kodi, datotekah in ključih JSON so v angleščini. Vrednosti (npr. `PONUDBA`, `SAMODEJNO`, `potrdi`) in besedila dokumentov ostanejo slovenski.
