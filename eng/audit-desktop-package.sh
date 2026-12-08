#!/usr/bin/env bash
# Check that the project owns the complete M4 asset set and preserves its
# linked publish layout. This source audit does not require WPF or dotnet.
set -euo pipefail
ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)

if [[ -n "${PYTHON:-}" ]]; then
  if [[ -f "$PYTHON" && -x "$PYTHON" ]]; then PYTHON_BIN=$PYTHON; PYTHON_PREFIX=()
  elif command -v "$PYTHON" >/dev/null 2>&1; then PYTHON_BIN=$(command -v "$PYTHON"); PYTHON_PREFIX=()
  else echo "FAIL PYTHON override is not executable or on PATH: $PYTHON" >&2; exit 127
  fi
elif command -v python3 >/dev/null 2>&1; then PYTHON_BIN=$(command -v python3); PYTHON_PREFIX=()
elif command -v python >/dev/null 2>&1; then PYTHON_BIN=$(command -v python); PYTHON_PREFIX=()
elif command -v py >/dev/null 2>&1; then PYTHON_BIN=$(command -v py); PYTHON_PREFIX=(-3)
else echo 'FAIL Python 3 not found; install Python or set PYTHON.' >&2; exit 127
fi

"$PYTHON_BIN" "${PYTHON_PREFIX[@]}" "$ROOT/eng/package/package.py" audit-source --root "$ROOT"
"$PYTHON_BIN" "${PYTHON_PREFIX[@]}" -B "$ROOT/eng/package/test_package.py"
