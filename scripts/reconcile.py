"""Read-only reconciliation of source records against OpsBridge's persisted work items."""
from __future__ import annotations

import argparse
import json
from pathlib import Path
from urllib import request

VALID_STATUSES = {"new", "in_progress", "blocked", "completed", "cancelled"}


def identity(row: dict) -> tuple[str, str]:
    return (str(row.get("sourceSystem", "")).strip().casefold(),
            str(row.get("externalId", "")).strip().casefold())


def check_items(items: list[dict]) -> list[str]:
    errors: list[str] = []
    ids: set[tuple[str, str]] = set()
    for row in items:
        key = identity(row)
        if not all(key):
            errors.append(f"missing source identity: {row.get('id', 'unknown')}")
        if key in ids:
            errors.append(f"duplicate source identity: {key!r}")
        ids.add(key)
        if row.get("status") not in VALID_STATUSES:
            errors.append(f"invalid status: {row.get('id', 'unknown')}")
        if not str(row.get("title", "")).strip():
            errors.append(f"missing title: {row.get('id', 'unknown')}")
    return errors


def compare_source(source: list[dict], current: list[dict]) -> list[str]:
    errors = check_items(current)
    existing = {identity(item) for item in current}
    for src in source:
        if identity(src) not in existing:
            errors.append(f"missing imported record: {identity(src)!r}")
    return errors


def fetch_items(api: str) -> list[dict]:
    with request.urlopen(api.rstrip("/") + "/api/items", timeout=15) as response:
        rows = json.load(response)
    if not isinstance(rows, list):
        raise ValueError("Expected a list from /api/items")
    return rows


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Compare source records to imported work items.")
    parser.add_argument("--api", default="http://localhost:5000")
    parser.add_argument("--fixture", type=Path,
                        default=Path(__file__).resolve().parents[1] / "fixtures" / "source_cases.json")
    args = parser.parse_args()
    source = json.loads(args.fixture.read_text(encoding="utf8"))
    current = fetch_items(args.api)
    errors = compare_source(source, current)
    print(json.dumps({"source_records": len(source), "api_records": len(current),
                      "passed": not errors, "issues": errors}, indent=2))
    raise SystemExit(1 if errors else 0)
