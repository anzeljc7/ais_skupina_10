# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

University project (AIS, group 10): agent-supported underwriting of motor insurance (AO = MTPL, kasko = casco), from application to offer.

- Requirements (process steps and exceptions, DMN flags, components, technologies, evaluation plan): `docs/documents/konkretizacija.md`. It is the specification; check it before designing a component.
- Process model (executable, process id `underwriting`): `camunda/sklepanje-TO-BE.bpmn`; job types, messages and routing variables in `camunda/README.md`
- Target architecture: `docs/diagrams/architecture.png`
- Built so far: `Registries.Api`, `Premium.Api`, `Applications.Api` (application file, documents, records, event log, customer routes `/api/v1/me`, process milestones), `Offers.Api` (offer composed and checked, customer acceptance, PDF), `Policies.Api` (policy for the accepted offer, PDF), `Notifications.Api` (customer messages and SignalR hub from application events on Kafka), MCP servers `mcp-registries` (`oceni_vrednost`) and `mcp-applications` (5 tools: documents, photos, extraction, vehicle assessment), agents for intake and vehicle assessment (`agents/`, only with `docker-compose.agents.yml`), PostgreSQL, Keycloak, Kafka (topic `application-events`), gateway for the portal (nginx `:8090`: customer routes of all services and the SignalR hub), Camunda (process runs end to end: Applications starts and continues it through its outbox dispatcher; DMN, REST connectors to Applications (case file, milestones and documents for the review), Registries, Premium, Offers and Policies, technician form with photos and documents; by default the agents are stubs in `camunda/stubs/`, the offer justification always), customer portal in Angular (`frontend/portal`: Keycloak login, data and live events from the services through the gateway)

## Rules

**Language**
- Implementation is in English: code, identifiers, file names, API paths, JSON keys, comments, commit messages.
- Domain values stay Slovenian: `PONUDBA`, `SAMODEJNO`, `PREGLED`, `potrdi`, `dobro`, `tarifa-v1`, roles `stranka` / `tehnik` / `agent`.
- Human-facing docs (`README.md` files, `docs/`) and customer documents are in Slovenian.

**Test evidence**
- Results of test runs go to `test-cases/evidence/`, one file per suite (`pytest.txt`, `dotnet-test.txt`, `keycloak-smoke-test.txt`, …).
- First line is `# <command> (<yyyy-mm-dd>)`, followed by the output.
- Overwrite the file on each run; git keeps the history.

**Protected: test documents and test cases**
- `test-documents/` and everything in `test-cases/` except `test-cases/evidence/` (calculator, data, instructions) must stay as they are. Change them only when the user explicitly asks for that specific change, and let the user approve it manually; never work around a prompt.
- This covers every way of writing: file tools, Bash, PowerShell, and scripts that regenerate data (`build_data.py`, `document_spec.py`, `export_reference.py`, `report.py`).
- Allowed without asking: reading, `python -m pytest`, `export_reference.py --check`, writing results to `test-cases/evidence/`.
- Enforced by `.claude/settings.json`: `ask` rules for file tools and a PreToolUse hook (`.claude/hooks/protect_test_data.py`) for shell commands.
- `test-documents/held-out/` is the evaluation set. Do not use it when developing or tuning agents; use `development/`.

## Repository layout

| Path | Contents |
| --- | --- |
| `test-cases/calculator/` | Python reference implementation (package `underwriting`): rules, tariff, registries |
| `test-cases/data/` | 36 test applications, simulated registry data, `service_reference.json` |
| `services/` | .NET 11 solution `Insurance.slnx` (`src/`, `tests/`, central package management); the test projects start PostgreSQL (`Notifications.Tests` also Kafka) with Testcontainers, so `dotnet test` needs Docker |
| `mcp-servers/` | Python MCP servers for agents, one container each (`registries/`, `applications/`), shared token checks in `common/`; plan in `docs/documents/nacrt-mcp.md` |
| `agents/` | Python agents (LangGraph), one container each (`intake/`, `assessment/`), shared code in `common/agent_common/`; see `agents/README.md` |
| `camunda/` | executable models (BPMN, DMN, `forms/`), deployed on every `docker compose up`; `stubs/` stand-in workers for the agents; `tests/` DMN, end-to-end process tests and the customer's path through the gateway |
| `frontend/portal/` | customer portal, Angular 22 (standalone, signals, zoneless, Vitest); data services are abstract classes in `src/app/core/api/apis.ts`, implemented over HTTP and SignalR in `src/app/core/http/`, or by the simulator in `src/app/core/sim/` when `environment.simulator` is on; served on :4200 (Keycloak redirect URI) |
| `frontend/mock/` | clickable prototype the portal was built from (plain HTML/CSS/JS); `actions.md` lists every customer action with its planned REST call and SignalR event; served on :5175 (`.claude/launch.json`) |
| `infra/` | PostgreSQL, Keycloak and Camunda configuration; `gateway/` nginx in front of the customer routes |
| `docs/` | topic proposal, requirements (`documents/konkretizacija.md`), BPMN models, architecture diagram |

## Commands

**Python calculator** (run from `test-cases/calculator/`)

```bash
python -m pytest -q                              # all tests
python -m pytest -q tests/test_rules.py -k name  # single test
python export_reference.py --check               # is service_reference.json up to date?
```

After changing a test case: `build_data.py` → `document_spec.py` → `export_reference.py` → `report.py`.

**.NET services** (run from repo root)

```bash
dotnet test services/Insurance.slnx
dotnet test services/Insurance.slnx --filter "FullyQualifiedName~VerificationServiceTests"
```

**MCP servers** (run from repo root; `pip install -r mcp-servers/requirements-dev.txt`, best in a virtual environment)

```bash
python -m pytest -q mcp-servers/tests            # without containers
python -m pytest -q -m stack mcp-servers/tests   # real Keycloak, Registries and Applications, needs the stack
```

**Agents** (run from repo root; `pip install -r agents/common/requirements-dev.txt`)

```bash
python -m pytest -q agents/intake/tests          # fake model; one run per agent, each has its own conftest.py
python -m pytest -q agents/assessment/tests
docker compose -f docker-compose.yml -f docker-compose.agents.yml up --build -d --wait   # real agents instead of stubs, needs LLM_API_KEY in .env
python agents/intake/run_development.py          # real model, development applications
python agents/assessment/run_development.py V04  # real model, development applications with casco
```

**Customer portal** (run from `frontend/portal/`)

```bash
npm start                                # http://localhost:4200, needs the stack (docker compose)
npm test -- --watch=false                # Vitest unit tests
npm run build
```

**Containers**

```bash
docker compose up --build -d --wait   # Registries :8081, Premium :8082, Applications :8083, mcp-registries :8084, mcp-applications :8085, Offers :8086, Policies :8087, Notifications :8088, Gateway :8090, Kafka :9094, Keycloak :8180, PostgreSQL :5433, Camunda :8080
bash infra/keycloak/smoke-test.sh     # realm ais10 checks
python infra/camunda/smoke_test.py    # Camunda: model deployed, application starts one instance
python -m pytest -q camunda/tests     # DMN vs calculator + development applications end to end + customer's path through the gateway (needs the stubs)
docker compose down -v                # wipes Postgres; re-runs DB init and realm import
```

Always use `--build`: without it compose reuses the existing image and runs stale code. After changing `infra/keycloak/realm/` or `infra/postgres/initdb/`, run `docker compose down -v` first; both run only on an empty database.

CI (`.github/workflows/ci.yml`) runs pytest, the portal build and tests, `export_reference.py --check`, `dotnet test`, the MCP server tests, the agent tests (fake model), `docker compose build`, the Keycloak and Camunda smoke tests and the DMN tests.

## Invariants to respect when changing code

- **Calculator first**: rules and tariff change in `test-cases/calculator` first (only with the user's explicit permission, see above), then `export_reference.py`, then the .NET service. Both .NET test projects replay `test-cases/data/service_reference.json` and compare to the cent.
- **Registry data copy**: `Registries.Api/Data/*.json` must equal the files in `test-cases/data/` (`DataConsistencyTests`).
- **Verification returns facts only**: no flags or routes in `Registries.Api`; those belong to DMN (`camunda/underwriting-rules.dmn`). DMN and `rules.py` must agree on all test cases (`camunda/tests`).
- **Premium**: `decimal`, each part rounded once to the cent (half up), amounts as strings; young driver and vehicle age derived from dates in the service.
- **Errors** are ProblemDetails (RFC 9457).
- **Test case V30** depends on `Simulation:UnavailableRegistrations` in `docker-compose.yml` (simulated 503).
- **Keycloak realm is code**: edit `infra/keycloak/realm/ais10-realm.json`, not the admin console. Issuer is `http://localhost:8180/realms/ais10`; containers use `http://keycloak:8080` for token and JWKS.
- **MCP servers**: one server per context and one Keycloak client per agent; permissions are client roles of the server (`resource_access.<server>.roles`), not OAuth scopes. In `mcp-applications` every tool is registered with its role (`@tool("…")`); writes carry the agent of the token as `X-Actor`. `applicationId` comes from the agent's code, never from the model. Never expose verification, claims history, premium calculation or the vehicle owner as a tool. Expected tool errors contain a code (`REGISTRY_UNAVAILABLE`, …).
- **Agents**: code decides the path, the model only fills a schema; at most 6 model calls per job (`agent_common/rounds.py`). What the customer stated is never shown to the model that reads the photos. The vehicle value comes only from `oceni_vrednost`, with the mileage and condition from the photos. A failure of the model completes the job with `error` (flag S1); set `error` only when there is one, null would erase an earlier one. `missingViews` in the job output is missing plus unusable views, the stored record keeps them apart.
- **PostgreSQL**: one database and login role per component, added in `infra/postgres/initdb/` (runs only on an empty volume).
- **Applications**: documents live in PostgreSQL (`bytea`); schema changes only as a new SQL script `services/src/Applications.Api/Data/Migrations/NNNN_*.sql`, never edit an applied one. Every state change and its event are written in one transaction; the `events` table is the outbox of two dispatchers, process messages to Camunda (`process_published_at`) and application events to Kafka (`published_at`), each marking an event only after it was accepted. Agent records (extraction, vehicle assessment) are append-only and versioned; same content is a no-op. Submissions require `Idempotency-Key`. Internal routes are bound to 127.0.0.1 and without tokens until the MCP servers come; customer routes `/api/v1/me/...` need the customer's token (audience `applications`, realm role `stranka`) and answer 404 for another customer's application.
- **Test applications enter through Applications**: submit with `camunda/tests/applications.py` (development cases only); Applications starts the process (dispatcher, message `application-received`) and continues it after each supplement (`supplement-received`), Offers after the acceptance (`offer-accepted`). Tests never publish these messages themselves. The case id is the external reference; the agent stubs read it from `caseFile.externalReference`.
- **Customer number and application date come from Applications, never from an agent**: they are not in the documents, but verification and premium need them. The number is the token claim `customer_number` (Keycloak attribute `customerNumber`, which only an admin may set) or a field of a test application; the date is the day of the submission in Slovenia. Test applications send the date of the test case (`applications.py`), because ages and periods are counted from it and some expected results change from January 2027 on. The output mapping of `A_sprejem` writes both into `application`; later steps read them only there. A customer without a number is reviewed (N2).
- **Incomplete data goes to the underwriter, not to an incident**: a 400 of the verification is the BPMN error `APPLICATION_INCOMPLETE` (`B_nepopolno`); the form offers no confirmation while `missingForPremium` is not empty.
- **Stubs are placeholders, not features**: `camunda/stubs/worker.py` answers job types from the test case data; replace a stub by implementing the same job type, never add logic to it.
- **Technician's form shows copies of the documents**: Tasklist blocks images from other origins, so the subprocess `P_dokumenti` copies all documents of the application from Applications to Camunda's document store (volume `camunda-documents`) into `reviewDocuments`; `metadata.fileName` is required for the preview. It must never block the review: after three failed attempts `B_dokumenti` continues with an empty list.
- **Portal data goes through `core/api/apis.ts`**: components (except the demo panel) and `ApplicationStore` never call HTTP or the simulator directly. `app.config.ts` picks the implementation: `core/http` (default) or `core/sim` (`environment.simulator`); a new method needs both. Live events can arrive after a REST answer that already contains them, so `applyEvent` drops repeated ones by time and text; the dev server proxies `/api/v1/me` and `/hubs` to the gateway (`proxy.conf.json`), so the browser sees one origin and no service needs CORS; keep `data-action` attributes in sync with `frontend/mock/actions.md`. The demo panel exists only while `environment.simulator` is on.
- **Gateway** (`infra/gateway/default.conf`) passes only customer routes (`/api/v1/me/...`, `/hubs/customer`) and drops `X-Actor`; internal routes stay in the Docker network. A new customer route of a service needs its `location` there; its access log leaves out the query (the hub's `access_token`).
- **Camunda login is through Keycloak** (realm `ais10`, client `camunda`); the REST API needs a token with audience `camunda` (client `camunda-automation` for scripts and tests). Realm role `tehnik` maps to the Camunda role `admin`. Machine clients need the `client_id` claim mapper, otherwise Camunda treats them as users and denies access.
