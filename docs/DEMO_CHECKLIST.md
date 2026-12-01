# Local acceptance checklist

Do not claim these passed until you execute them on a machine with .NET, Node and Docker.

- [ ] `docker compose up --build -d` completes.
- [ ] `GET http://localhost:5000/health` returns `{"status":"ok","storage":"sqlite"}`.
- [ ] `http://localhost:5173` loads and shows empty state.
- [ ] First `sync_source.py` imports 8 sample cases.
- [ ] Repeating `sync_source.py` creates zero additional cases.
- [ ] Queue shows 8 cases, including billing and CRM source labels.
- [ ] Search and status filtering return expected cases.
- [ ] Selecting a case shows its description and history.
- [ ] Assignment updates and records an audit event.
- [ ] Moving `new -> in_progress` succeeds; invalid direct `new -> completed` API request gets HTTP 409.
- [ ] Restarting the API preserves all cases and history.
- [ ] `reconcile.py` passes with unchanged source cases.
- [ ] Tampering fixture with an extra source case makes reconciliation report missing identity.
- [ ] `dotnet test backend-tests/OpsBridge.Tests.csproj` passes.
- [ ] `cd frontend && npm run build` passes.
- [ ] `python scripts/smoke_api.py` passes against running API.
- [ ] `python -m unittest discover -s scripts -p 'test_*.py'` passes (verified in creation environment).
