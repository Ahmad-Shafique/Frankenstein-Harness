#!/usr/bin/env bash
set -euo pipefail

repo_root="$(git rev-parse --show-toplevel)"
matrix="$repo_root/docs/contracts/m4/route-capability.json"

python3 - "$repo_root" "$matrix" <<'PY'
import datetime
import json
import pathlib
import sys

root = pathlib.Path(sys.argv[1])
matrix_path = pathlib.Path(sys.argv[2])
expected = ("codex", "claude", "deepseek", "kimi", "zcode")
fields = ("route", "proven_surface", "status", "evidence_path", "blocker", "last_checked")
statuses = {"proven", "partial", "blocked"}

try:
    matrix = json.loads(matrix_path.read_text(encoding="utf-8"))
except (OSError, UnicodeError, json.JSONDecodeError) as exc:
    print(f"ERROR invalid JSON: {exc}")
    print("SUMMARY 0/5 routes PASS")
    sys.exit(1)

if not isinstance(matrix, list):
    print("ERROR matrix root must be a JSON array")
    print("SUMMARY 0/5 routes PASS")
    sys.exit(1)

by_route = {}
duplicates = set()
for entry in matrix:
    if isinstance(entry, dict) and isinstance(entry.get("route"), str):
        route = entry["route"]
        if route in by_route:
            duplicates.add(route)
        else:
            by_route[route] = entry

global_errors = []
if len(matrix) != len(expected):
    global_errors.append(f"expected exactly {len(expected)} entries, found {len(matrix)}")
extras = set(by_route) - set(expected)
if extras:
    global_errors.append("unexpected route(s): " + ", ".join(sorted(extras)))
if duplicates:
    global_errors.append("duplicate route(s): " + ", ".join(sorted(duplicates)))

passed = 0
for route in expected:
    errors = list(global_errors)
    entry = by_route.get(route)
    if entry is None:
        errors.append("route is missing")
    else:
        for field in fields:
            value = entry.get(field)
            if not isinstance(value, str) or not value.strip():
                if field == "blocker" and entry.get("status") == "proven" and value == "":
                    continue
                errors.append(f"{field} must be non-empty")

        status = entry.get("status")
        blocker = entry.get("blocker")
        if not isinstance(status, str) or status not in statuses:
            errors.append("status must be proven, partial, or blocked")
        if status != "proven" and (not isinstance(blocker, str) or not blocker.strip()):
            errors.append("blocker is required unless status is proven")

        evidence = entry.get("evidence_path")
        if isinstance(evidence, str) and evidence.strip():
            evidence_file = (root / evidence).resolve()
            try:
                evidence_file.relative_to(root.resolve())
                in_repo = True
            except ValueError:
                in_repo = False
            if not in_repo:
                errors.append(f"evidence_path is outside the repository: {evidence}")
            elif not evidence_file.is_file() and not (status == "blocked" and isinstance(blocker, str) and blocker.strip()):
                errors.append(f"evidence_path does not exist: {evidence}")

        checked = entry.get("last_checked")
        if isinstance(checked, str):
            try:
                parsed = datetime.datetime.strptime(checked, "%Y-%m-%d").date()
                if parsed.isoformat() != checked:
                    raise ValueError("date is not canonical YYYY-MM-DD")
            except ValueError:
                errors.append("last_checked must parse as YYYY-MM-DD")

    if errors:
        print(f"FAIL {route}: " + "; ".join(errors))
    else:
        passed += 1
        print(f"PASS {route}")

print(f"SUMMARY {passed}/{len(expected)} routes PASS")
sys.exit(0 if passed == len(expected) else 1)
PY
