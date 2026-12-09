#!/usr/bin/env bash
# Enforce full-tree evidence size caps, banned binary extensions, allowlist hygiene,
# and zero byte-identical duplicate media across docs/ and src/.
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
from collections import defaultdict
import hashlib
from pathlib import Path
import subprocess
import sys

limit = 250_000
banned_exts = (".bundle", ".zip", ".7z", ".tar", ".gz", ".mp4", ".mov", ".webm", ".dmp", ".pdb", ".trace.log")
media_exts = {".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".ico", ".pdf"}

allowlist = Path("eng/evidence-size-allowlist.txt")
allowed = set()
errors = []
for raw in allowlist.read_text(encoding="utf-8").splitlines():
    line = raw.strip()
    if not line or line.startswith("#"):
        continue
    name, separator, reason = line.partition("#")
    name = name.strip()
    if not separator or not reason.strip():
        errors.append(f"{name or line}: add an allowlist reason after '#'")
    elif name:
        allowed.add(name)
        if not Path(name).is_file():
            errors.append(f"{name}: stale allowlist entry (file does not exist)")

def git_paths(*roots):
    out = set()
    out.update(subprocess.check_output(["git", "ls-files", "--cached", "--", *roots], text=True).splitlines())
    out.update(subprocess.check_output(["git", "ls-files", "--others", "--exclude-standard", "--", *roots], text=True).splitlines())
    return sorted(p for p in out if Path(p).is_file())

checked_paths = git_paths("docs/evidence", "docs/design")
for name in checked_paths:
    path = Path(name)
    if name.startswith("docs/evidence/") and name not in allowed:
        lower = name.lower()
        for ext in banned_exts:
            if lower.endswith(ext):
                errors.append(f"{name}: disallowed raw binary artifact extension '{ext}' under docs/evidence/; move to CI/release artifacts")
                break
    size = path.stat().st_size
    if size > limit and name not in allowed:
        errors.append(f"{name}: {size} bytes exceeds {limit}; move it to CI/release artifacts or document an allowlist exception")

media_hashes = defaultdict(list)
for name in git_paths("docs", "src"):
    path = Path(name)
    if path.suffix.lower() in media_exts:
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        media_hashes[digest].append(name)

dup_groups = 0
for digest, paths in sorted(media_hashes.items()):
    if len(paths) > 1:
        dup_groups += 1
        errors.append(f"duplicate media SHA-256 {digest[:12]}: {', '.join(paths)}")

if errors:
    print("FAIL evidence size guard")
    print("\n".join(errors))
    sys.exit(1)

print(f"SUMMARY evidence-size=PASS checked={len(checked_paths)} cap={limit} bytes allowlisted={len(allowed)} duplicate-media={dup_groups}")
PY
