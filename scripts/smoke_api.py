"""End-to-end API acceptance check. Requires a running .NET OpsBridge API.

Run: python scripts/smoke_api.py --api http://localhost:5000
This creates one unique local test item. It does not reset or alter other items.
"""
import argparse
import json
import uuid
from urllib import error, request


def call(api, method, path, payload=None):
    data = json.dumps(payload).encode("utf-8") if payload is not None else None
    req = request.Request(api.rstrip("/") + path, method=method, data=data,
                          headers={"Content-Type": "application/json"})
    try:
        with request.urlopen(req, timeout=10) as res:
            return res.status, json.load(res)
    except error.HTTPError as exc:
        return exc.code, json.load(exc)


def main(api):
    status, health = call(api, "GET", "/health")
    assert status == 200 and health["status"] == "ok", "API not healthy"
    ext = "smoke-" + uuid.uuid4().hex[:12]
    payload = {"title": "API smoke test: review invoice", "sourceSystem": "smoke",
               "externalId": ext, "priority": "normal", "description": "Temporary local verification"}
    status, created = call(api, "POST", "/api/items", payload)
    assert status == 201 and created["created"] is True, (status, created)
    item_id = created["item"]["id"]
    status, again = call(api, "POST", "/api/items", payload)
    assert status == 200 and again["created"] is False and again["item"]["id"] == item_id
    status, _ = call(api, "PATCH", f"/api/items/{item_id}/status", {"status": "completed"})
    assert status == 409, f"Invalid direct transition should return 409, got {status}"
    status, assigned = call(api, "PATCH", f"/api/items/{item_id}/assign", {"assignedTo": "QA operator"})
    assert status == 200 and assigned["assignedTo"] == "QA operator"
    status, progressed = call(api, "PATCH", f"/api/items/{item_id}/status", {"status": "in_progress"})
    assert status == 200 and progressed["status"] == "in_progress"
    status, history = call(api, "GET", f"/api/items/{item_id}/history")
    assert status == 200 and len(history) == 3, (status, history)
    status, metrics = call(api, "GET", "/api/metrics")
    assert status == 200 and metrics["total"] >= 1
    print(json.dumps({"passed": True, "item_id": item_id, "audit_events": len(history),
                      "checks": ["health", "create", "idempotent retry", "invalid transition",
                                 "assignment", "valid transition", "audit", "metrics"]}, indent=2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--api", default="http://localhost:5000")
    args = parser.parse_args()
    main(args.api)
