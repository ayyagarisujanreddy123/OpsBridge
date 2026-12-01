# OpsBridge — Operational Integration & Case Management Console

**C# / ASP.NET Core 8 · SQLite · React / TypeScript · Python · REST APIs · Docker**

**Project status:** Complete **portfolio source implementation** with a local deployment configuration, working Python tests, .NET unit-test source, and a full React dashboard. This environment could not run .NET or install frontend dependencies; **the .NET and browser builds still require verification** on a machine with the SDK/Docker. This is not a deployed enterprise product or prior professional employment. The sample records are fictional.

OpsBridge is a small integration platform for a common operations problem: requests arrive from different tools (a CRM, a billing system, and an ERP), but teams have no consistent queue, reliable ownership, or clear history of what happened. OpsBridge pulls those records into a central database, prevents duplicate imports, lets operators assign and move requests through a controlled workflow, and keeps an audit trail. A separate Python reconciliation script checks whether imported source records are represented correctly.

## What is included

| Component | What it does | Implementation |
|---|---|---|
| REST API | Validates and exposes work items, assignments, state changes, metrics and history | C# / ASP.NET Core 8 Minimal APIs |
| Persistent store | Retains cases and audit events across restarts; enforces unique `(source, external ID)` keys | SQLite in WAL mode, parameterized SQL, short transactions |
| External integration | Imports batches of CRM, billing and ERP records over an API-key-protected endpoint | Python HTTP connector + `POST /api/import` |
| React console | Queue filters, creation form, status changes, assignee editing, activity feed, case history | React 18 / TypeScript / Vite |
| Reconciliation | Flags missing source records, duplicate identities, blank titles and invalid statuses | Python standard library |
| Tests and delivery | Covers workflow transitions, persistence, audit history, data validation and connector retries | .NET xUnit source, 15 passing Python tests, GitHub Actions, Docker Compose |

## Architecture

```text
  CRM export             Billing export              ERP export
       \                       |                         /
        \                      |                        /
         +----------- sample source JSON ---------------+
                              |
                    Python integration job
                 (validation, retries, batching)
                              |
              POST /api/import + X-API-Key
                              |
                    ASP.NET Core 8 REST API
                /api/items  /status  /assign
                 /history   /metrics  /audit
                              |
             SQLite: items + append-only audit
              unique source/external identity
                              |
                    React / TypeScript UI
                   operations queue + detail
                              |
                   Python reconciliation
            (source IDs vs. API, data-quality checks)
```

### Operational rules

- **Idempotency:** `(sourceSystem, externalId)` is unique even if imported with different casing. Re-importing a record returns the existing record instead of creating duplicates or overwriting operator changes.
- **Explicit state machine:** `new → in_progress → completed`; `in_progress → blocked → in_progress`; cancellation is allowed from non-final states. Illegal transitions receive HTTP 409.
- **Traceable work:** Each new record, status change and assignment writes an audit entry in the same SQLite transaction.
- **Data validation:** Request sizes, titles, identifiers, priority, statuses and assignment lengths are checked. SQL uses parameters to avoid string-concatenated input queries.
- **Scoped import key:** Batch ingestion requires `OPSBRIDGE_INGEST_KEY`. The local demo dashboard is intentionally *not authenticated*; do not expose the service to the internet.
- **Retry safety:** The Python connector retries network/5xx failures with exponential delay. Idempotent imports make replay safe.
- **Reconciliation:** Independent Python code compares the expected external identities against `/api/items` and reports missing or invalid records. It does not mutate production data.

## Start the complete application (Docker)

Requirements: Docker Engine / Docker Desktop with Compose, plus Python 3.12+ on your machine.

```bash
cd OpsBridge
cp .env.example .env
# Change OPSBRIDGE_INGEST_KEY in .env to a nontrivial local secret.
docker compose up --build -d
```

Open **http://localhost:5173** in your browser. The API is at `http://localhost:5000`; check `curl http://localhost:5000/health`.

Load 8 realistic but fictional operational cases from different source systems:

```bash
set -a; source .env; set +a
python scripts/sync_source.py
# Expected first import: received=8, created=8, existing=0
python scripts/sync_source.py
# Expected second import: received=8, created=0, existing=8
python scripts/reconcile.py
# Expected if unchanged: passed=true, issues=[]
python scripts/smoke_api.py
# End-to-end API check; creates one additional smoke-test item
```

Then open a case in the dashboard, assign it, move from **New** to **In progress**, and check the resulting history. Refresh and restart Docker to verify persistence. The actual counts above are **expected for a fresh database**, not measured results from this environment.

Stop: `docker compose down`. To reset local sample records, stop the service and delete `backend/data/opsbridge.sqlite*` (this irreversibly deletes the local demo DB).

## Start without Docker

Install .NET SDK 8, Node.js 22, Python 3.12+.

Terminal 1:

```bash
export OPSBRIDGE_INGEST_KEY='choose-a-local-secret'
dotnet restore backend/OpsBridge.Api.csproj
dotnet run --project backend/OpsBridge.Api.csproj --urls http://localhost:5000
```

Terminal 2:

```bash
cd frontend
npm install
npm run dev
```

Terminal 3:

```bash
export OPSBRIDGE_INGEST_KEY='choose-a-local-secret'
python scripts/sync_source.py
python scripts/reconcile.py
```

## Tests

```bash
# Verified in the artifact-generation environment: 15 tests pass
python -m unittest discover -s scripts -p 'test_*.py' -v

# Require a .NET 8 SDK; tests cover state changes, persistence and audit entries
dotnet test backend-tests/OpsBridge.Tests.csproj

# Require npm install once; validates TypeScript and bundles the UI
cd frontend && npm install && npm run build
```

The GitHub Actions workflow runs builds and tests after you commit this repository. **No CI run is claimed in this package.**

## REST API quick reference

| Method | Endpoint | Function |
|---|---|---|
| GET | `/health` | Health and storage status |
| GET | `/api/items?status=new&search=invoice` | Search/filter current work items |
| GET | `/api/items/{id}` | Fetch one item |
| POST | `/api/items` | Add a manual item; deduplicated by source identity |
| PATCH | `/api/items/{id}/status` | Change an item to a permitted state |
| PATCH | `/api/items/{id}/assign` | Assign or unassign an item |
| GET | `/api/items/{id}/history` | Review a single item's history |
| GET | `/api/audit` | Review recent events |
| GET | `/api/metrics` | Review queue metrics |
| POST | `/api/import` | Import 1–100 items; requires `X-API-Key` |

Example manual creation:

```bash
curl -X POST http://localhost:5000/api/items \
  -H 'Content-Type: application/json' \
  -d '{"title":"Check unexpected charge","sourceSystem":"dashboard", "externalId":"CHK-8", "priority":"high", "category":"billing"}'
```

## Repository map

```text
backend/            ASP.NET Core API, business rules, SQLite repository
backend-tests/      xUnit tests of state machine, persistence and history
frontend/           React/TypeScript operations dashboard
scripts/            Python connector, reconciliation, acceptance check and automated tests
fixtures/           Fictional CRM/billing/ERP work items
.github/workflows/  .NET, frontend and Python verification jobs
docs/               Interview-ready technical narrative, design decisions
compose.yaml        Run API and UI locally with Docker
```

## Production work that remains

This is a **local demonstration**, not a claim of enterprise production readiness. Before deploying to real customers, implement authenticated users and roles for dashboard operations, HTTPS, secret management, stronger deployment configuration, pagination, proper structured logs and alerting, backups and restore testing, full contract/integration testing, and an appropriate managed database. Import batches are validated before writing, but **are not a single all-or-nothing transaction across multiple records**; retry with idempotency is the current recovery strategy. No real external enterprise credentials or connections are bundled.

See `docs/INTERVIEW_STORY.md` for a truthful walkthrough and resume-ready description.
