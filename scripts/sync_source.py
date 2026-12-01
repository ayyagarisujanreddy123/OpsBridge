"""Import external CRM/billing work items into OpsBridge, with bounded retries.

Usage:
    OPSBRIDGE_INGEST_KEY=... python scripts/sync_source.py --fixture fixtures/source_cases.json
This example intentionally uses standard-library HTTP and fixture data only.
"""
from __future__ import annotations

import argparse
import json
import os
import time
from pathlib import Path
from urllib import error, request

FIELDS = {"title", "sourceSystem", "externalId", "description", "priority", "assignedTo", "category"}


def load_source(path: Path) -> list[dict]:
    raw = json.loads(path.read_text(encoding="utf8"))
    if not isinstance(raw, list) or not raw:
        raise ValueError("The source file must contain a nonempty array.")
    for index, row in enumerate(raw):
        if not isinstance(row, dict):
            raise ValueError(f"Row {index} must be an object.")
        missing = [key for key in ("title", "sourceSystem", "externalId")
                   if not isinstance(row.get(key), str) or not row[key].strip()]
        if missing:
            raise ValueError(f"Row {index} is missing required values: {', '.join(missing)}")
    return [{key: val for key, val in row.items() if key in FIELDS} for row in raw]


def send_batch(api: str, key: str, items: list[dict], retries: int = 2,
               delay_seconds: float = 0.3) -> dict:
    if not key:
        raise ValueError("OPSBRIDGE_INGEST_KEY is required for imports.")
    if not 1 <= len(items) <= 100:
        raise ValueError("Each import batch must contain 1 to 100 items.")
    data = json.dumps({"items": items}).encode("utf8")
    url = api.rstrip("/") + "/api/import"
    http_request = request.Request(url, data=data, method="POST", headers={
        "Content-Type": "application/json", "X-API-Key": key,
    })
    for attempt in range(retries + 1):
        try:
            with request.urlopen(http_request, timeout=15) as response:
                return json.load(response)
        except error.HTTPError as exc:
            if exc.code not in {429, 500, 502, 503, 504} or attempt >= retries:
                raise
        except error.URLError:
            if attempt >= retries:
                raise
        time.sleep(delay_seconds * (2 ** attempt))
    raise RuntimeError("Unreachable: attempts exhausted.")


def run_import(api: str, key: str, rows: list[dict], batch_size: int = 50) -> dict:
    if not 1 <= batch_size <= 100:
        raise ValueError("Batch size must be 1 to 100.")
    totals = {"received": 0, "created": 0, "existing": 0}
    for index in range(0, len(rows), batch_size):
        response = send_batch(api, key, rows[index:index + batch_size])
        for label in totals:
            totals[label] += int(response[label])
    return totals


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Import sample CRM/billing records into OpsBridge.")
    parser.add_argument("--api", default="http://localhost:5000")
    parser.add_argument("--fixture", type=Path,
                        default=Path(__file__).resolve().parents[1] / "fixtures" / "source_cases.json")
    parser.add_argument("--batch-size", type=int, default=50)
    args = parser.parse_args()
    result = run_import(args.api, os.environ.get("OPSBRIDGE_INGEST_KEY", ""),
                        load_source(args.fixture), args.batch_size)
    print(json.dumps(result, indent=2))
