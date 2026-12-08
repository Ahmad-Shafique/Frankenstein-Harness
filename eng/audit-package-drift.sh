#!/usr/bin/env bash
# Regression guard for package asset ownership, dynamic imports and launch route.
# Its self-test includes dropped-module, missing-file and wrong-route controls.
set -euo pipefail
ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)
SELF_TEST=()
if [[ ${1-} == --self-test ]]; then
  [[ $# -eq 1 ]] || { echo "Usage: $0 [--self-test]" >&2; exit 2; }
  SELF_TEST=(--self-test)
elif (($#)); then
  echo "Usage: $0 [--self-test]" >&2
  exit 2
fi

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

"$PYTHON_BIN" "${PYTHON_PREFIX[@]}" "$ROOT/eng/package/package.py" audit-source \
  --root "$ROOT" "${SELF_TEST[@]}"
"$PYTHON_BIN" "${PYTHON_PREFIX[@]}" -B "$ROOT/eng/package/test_package.py"
