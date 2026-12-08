#!/usr/bin/env bash
# Verify a package without launching the Windows desktop application.
# Usage: eng/verify-package-contents.sh <archive.zip>
set -euo pipefail

ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)
ARCHIVE=${1:?usage: verify-package-contents.sh <archive.zip>}
[[ -f "$ARCHIVE" ]] || { echo "FAIL archive not found: $ARCHIVE" >&2; exit 1; }

if [[ -n "${PYTHON:-}" ]]; then
  if [[ -f "$PYTHON" && -x "$PYTHON" ]]; then PYTHON_BIN=$PYTHON
  elif command -v "$PYTHON" >/dev/null 2>&1; then PYTHON_BIN=$(command -v "$PYTHON")
  else echo "FAIL PYTHON override is not executable or on PATH: $PYTHON" >&2; exit 127
  fi
elif command -v python3 >/dev/null 2>&1; then PYTHON_BIN=$(command -v python3)
elif command -v python >/dev/null 2>&1; then PYTHON_BIN=$(command -v python)
elif command -v py >/dev/null 2>&1; then PYTHON_BIN=$(command -v py)
else echo 'FAIL Python 3 not found; install Python or set PYTHON.' >&2; exit 127
fi

if [[ "$(basename -- "$PYTHON_BIN")" == "py" ]]; then
  exec "$PYTHON_BIN" -3 "$ROOT/eng/package/package.py" verify --archive "$ARCHIVE" \
    --source-ui "$ROOT/integrations/t3/desktop-ui"
fi
exec "$PYTHON_BIN" "$ROOT/eng/package/package.py" verify --archive "$ARCHIVE" \
  --source-ui "$ROOT/integrations/t3/desktop-ui"
