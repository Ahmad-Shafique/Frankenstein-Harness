#!/usr/bin/env bash
# Reject oversized newly added tracked or untracked evidence files.
set -euo pipefail
ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
cd "$ROOT"
if command -v python3 >/dev/null 2>&1; then
  PYTHON_CMD=(python3)
elif command -v python >/dev/null 2>&1; then
  PYTHON_CMD=(python)
elif command -v py >/dev/null 2>&1; then
  PYTHON_CMD=(py -3)
else
  echo 'FAIL Python 3 not found.' >&2
  exit 127
fi
"${PYTHON_CMD[@]}" -B - <<'PY'
from pathlib import Path
import os
import subprocess
import sys

limit = 250_000
allowlist = Path("eng/evidence-size-allowlist.txt")
allowed = set()
allowlist_errors = []
for raw in allowlist.read_text(encoding="utf-8").splitlines():
    line = raw.strip()
    if not line or line.startswith("#"):
        continue
    name, separator, reason = line.partition("#")
    name = name.strip()
    if not separator or not reason.strip():
        allowlist_errors.append(f"{name or line}: add an allowlist reason after '#'")
    elif name:
        allowed.add(name)

def git(*args):
    return subprocess.check_output(["git", *args], text=True).splitlines()

base = None
base_ref = os.environ.get("GITHUB_BASE_REF")
if base_ref:
    candidate = f"origin/{base_ref}"
    if subprocess.run(["git", "rev-parse", "--verify", candidate], stdout=subprocess.DEVNULL,
                      stderr=subprocess.DEVNULL).returncode == 0:
        base = candidate
base_sha = os.environ.get("AUDIT_BASE_SHA", "")
if base is None and base_sha and set(base_sha) != {"0"}:
    if subprocess.run(["git", "rev-parse", "--verify", f"{base_sha}^{{commit}}"], stdout=subprocess.DEVNULL,
                      stderr=subprocess.DEVNULL).returncode == 0:
        base = base_sha
if base is None and subprocess.run(["git", "show-ref", "--verify", "--quiet", "refs/remotes/origin/main"]).returncode == 0:
    base = subprocess.check_output(["git", "merge-base", "HEAD", "origin/main"], text=True).strip()
if base is None and subprocess.run(["git", "rev-parse", "--verify", "HEAD^"], stdout=subprocess.DEVNULL,
                                   stderr=subprocess.DEVNULL).returncode == 0:
    base = "HEAD^"

new_paths = set()
if base:
    new_paths.update(git("diff", "--name-only", "--diff-filter=A", f"{base}...HEAD", "--", "docs/evidence"))
new_paths.update(git("diff", "--name-only", "--diff-filter=A", "HEAD", "--", "docs/evidence"))
new_paths.update(git("ls-files", "--others", "--exclude-standard", "--", "docs/evidence"))

errors = list(allowlist_errors)
for name in sorted(p for p in new_paths if p.startswith("docs/evidence/")):
    path = Path(name)
    if not path.is_file():
        continue
    size = path.stat().st_size
    if size > limit and name not in allowed:
        errors.append(f"{name}: {size} bytes exceeds {limit}; move it to CI/release artifacts or document an allowlist exception")

if errors:
    print("FAIL evidence size guard")
    print("\n".join(errors))
    sys.exit(1)
print(f"SUMMARY evidence-size=PASS new-files={len(new_paths)} cap={limit} bytes allowlisted={len(allowed)}")
PY
