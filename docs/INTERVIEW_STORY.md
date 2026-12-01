# OpsBridge — Project story and interview walkthrough

## The problem (portfolio scenario)

Imagine an operations team managing customer support tickets and billing exceptions. A customer request enters the CRM, a related invoice exception enters the billing tool, and an integration failure is logged in the ERP. Each system has a different ID and lifecycle. Teams may import the same record twice, have no shared view of ownership, and struggle to explain who changed a request after an incident.

**OpsBridge** is a portfolio application built to address that scenario. This is a deliberately constructed use case, **not an actual client deployment**.

## What the application does

1. A Python connector reads sample CRM, billing, and ERP records and validates their required fields.
2. It sends the records to an ASP.NET Core API as small batches using an import API key, handling transient failures with bounded retries.
3. A SQLite repository persists each record under the unique identity `(sourceSystem, externalId)`. Importing the same record twice does not create a duplicate or erase the latest operator status.
4. A React/TypeScript dashboard displays the queue, supports search and status filters, shows basic metrics, and lets an operator create manual cases.
5. An operator opens an item, assigns it to someone and changes its state. The backend validates transitions so a new item cannot jump directly to completed.
6. Every accepted change is saved to the database together with an append-only audit entry, so the item details include a reviewable history.
7. A separate Python reconciliation job fetches the API data and checks that expected source records exist, IDs are unique, titles are present, and statuses are valid.

## The engineering decisions

**Why ASP.NET Core/C#?** It makes the core REST API and business rules explicit and easy to test. A small validation/state-machine class defines the allowable actions; repository code handles persistence so the UI never touches raw SQL.

**Why SQLite?** The project runs locally without provisioning a database server. Its unique constraint, WAL mode and transactions demonstrate real persistence, integrity, and audit consistency. For multi-instance production, we'd migrate to PostgreSQL or SQL Server.

**Why Python for integration?** It models how operational systems often use scripts for ingestion and data reconciliation. Separating it from the API allows source validation and reporting to evolve independently.

**Why React and TypeScript?** The dashboard makes an operational process understandable to users. Typed data models, explicit loading and error messages, filters, item details and audit history let a developer see the entire loop from a UI action to a backend change.

**Why an audit log?** In billing or customer operations, knowing the current status is insufficient. Engineers and operators also need a reliable explanation of *what changed and when*.

**Why idempotent imports?** Imports are retried when networks fail. Without a stable source identity, one replay could duplicate every ticket. The database enforces uniqueness and the API reports how many records were created versus already existed.

## A 60–90 second interview explanation

> OpsBridge is a full-stack operations workflow project I developed to explore C#/.NET API integration with React and Python. The scenario is that support requests and billing exceptions come from multiple systems, and teams need a reliable place to track them without duplicate imports or missing history.
>
> I organized the application around an ASP.NET Core API, a SQLite database, a React/TypeScript dashboard, and a Python ingestion and reconciliation tool. Records are identified by source and external ID, so importing the same record twice is safe. Users can review requests, assign them, and move them through validated states. Status and ownership changes write audit entries, making it easier to trace issues.
>
> I also wrote tests for workflow rules and data quality and configured CI to build the components. This is a portfolio-scale local project, not a production customer deployment, and I'd add role-based access control, cloud monitoring, and a managed database before taking it into production.

**Use this script only after you have personally reviewed the code and run the application.** The code was prepared with AI assistance. The 15 Python tests ran successfully in the creation environment, while the .NET/React builds remain for local verification.

## Strong but truthful resume bullets (after personal verification)

- Developed an ASP.NET Core REST API and React/TypeScript operations dashboard to consolidate CRM, billing and ERP requests, enabling users to search, assign and track work from one interface.
- Used SQLite unique constraints and transactional audit writes to prevent duplicate imports and record every status or assignment change; enforced workflow transitions in C#.
- Built a Python integration and reconciliation utility with request validation, retry logic and data-quality checks, and added .NET/Python automated tests and CI configuration.

**Do not describe it as production deployment, actual enterprise integration, or professionally shipped C# experience.** Sample fixtures are fictional; no measured performance/user claims have been established.

## Questions a recruiter or engineer may ask

**Q: What happens when the import script retries?**
A: The backend maintains a unique `(sourceSystem, externalId)` key. A duplicate import returns the existing record and does not append a new created event. That avoids duplicate cases from network retries.

**Q: What if someone tries to complete a new case directly?**
A: The C# workflow explicitly allows `new -> in_progress` or `new -> cancelled`. A direct `new -> completed` transition returns conflict. The UI also offers only allowed transitions, but the API performs the authoritative check.

**Q: How do you debug missing data?**
A: The reconciliation script reads known fixture identities and compares them with `/api/items`. It reports missing cases, repeated source identities and invalid fields; the dashboard audit can show whether a case was created and updated.

**Q: Why did you choose SQL rather than just in-memory lists?**
A: A unique index and transactions give integrity guarantees, while records persist after restarting the service. The initial starter used in-memory collections; replacing those with SQLite was a key architectural improvement.

**Q: What is the biggest limitation?**
A: The UI has no user login/roles and is designed for localhost only. The import endpoint has a key, but that is not a substitute for complete authentication. Import batches are not atomic across all items. A real rollout would need authenticated endpoints, stronger operational controls, integration tests, monitoring, and a managed database.

**Q: How is this different from a CRUD demo?**
A: It includes an integration boundary, source-identity idempotency, an explicit state machine, auditable changes, reconciliation, filtering and operational metrics. Together, those show how I think about application behavior across the stack.
