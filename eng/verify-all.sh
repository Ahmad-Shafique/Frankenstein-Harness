#!/usr/bin/env bash
# Full cross-platform gate: solution, contracts, browser UI, Python and static guards.
set -Eeuo pipefail

ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
cd "$ROOT"

CURRENT_SUITE='startup'
PASSED_SUITES=()
CONTRACT_COUNTS=()
VERIFY_TEMP_DIR=''
finish() {
  local rc=$?
  trap - EXIT
  if [[ -n "$VERIFY_TEMP_DIR" ]]; then rm -rf "$VERIFY_TEMP_DIR" || true; fi
  if (( rc == 0 )); then
    printf 'SUMMARY verify-all=PASS suites=%s contracts=%s\n' "${PASSED_SUITES[*]}" "${CONTRACT_COUNTS[*]}"
  else
    printf 'SUMMARY verify-all=FAIL suite=%s exit=%s passed=%s contracts=%s\n' \
      "$CURRENT_SUITE" "$rc" "${PASSED_SUITES[*]:-none}" "${CONTRACT_COUNTS[*]:-none}"
  fi
  exit "$rc"
}
trap finish EXIT

CURRENT_SUITE='dotnet-discovery'
if [[ -n "${DOTNET:-}" ]]; then
  DOTNET_BIN=$DOTNET
elif [[ -x "$ROOT/.dotnet/dotnet" ]]; then
  DOTNET_BIN="$ROOT/.dotnet/dotnet"
elif [[ -n "${HOME:-}" && -x "$HOME/.dotnet/dotnet" ]]; then
  DOTNET_BIN="$HOME/.dotnet/dotnet"
elif command -v dotnet >/dev/null 2>&1; then
  DOTNET_BIN=$(command -v dotnet)
else
  echo 'FAIL .NET SDK not found; set DOTNET to the pinned SDK executable.' >&2
  exit 127
fi

CURRENT_SUITE='python-discovery'
if command -v python3 >/dev/null 2>&1; then
  PYTHON_BIN=$(command -v python3)
  PYTHON_PREFIX=()
elif command -v python >/dev/null 2>&1; then
  PYTHON_BIN=$(command -v python)
  PYTHON_PREFIX=()
elif command -v py >/dev/null 2>&1; then
  PYTHON_BIN=$(command -v py)
  PYTHON_PREFIX=(-3)
else
  echo 'FAIL Python 3 not found.' >&2
  exit 127
fi

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1
export DOTNET_CLI_HOME=${DOTNET_CLI_HOME:-"$ROOT/artifacts/dotnet"}
export TMPDIR=${TMPDIR:-/tmp}
CURRENT_SUITE='temporary-fixture'
TEMP_BASE=$TMPDIR
mkdir -p "$TEMP_BASE"
VERIFY_TEMP_DIR=$(mktemp -d "$TEMP_BASE/frankenstein-harness-verify.XXXXXX")
CAPTURE_DIR="$VERIFY_TEMP_DIR/browser-captures"
mkdir -p "$CAPTURE_DIR"
export C1_CAPTURE_DIR=$CAPTURE_DIR
if command -v cygpath >/dev/null 2>&1; then
  export C1_CAPTURE_DIR=$(cygpath -w "$CAPTURE_DIR")
fi

CURRENT_SUITE='browser-discovery'
if [[ -z "${C1_BROWSER_PATH:-}" ]]; then
  if [[ "$(uname -s)" == MINGW* || "$(uname -s)" == MSYS* || "$(uname -s)" == CYGWIN* ]]; then
    : # The browser tests' Windows default is the installed Microsoft Edge path.
  else
    for candidate in chromium chromium-browser google-chrome google-chrome-stable microsoft-edge; do
      if command -v "$candidate" >/dev/null 2>&1; then
        export C1_BROWSER_PATH=$(command -v "$candidate")
        break
      fi
    done
    export C1_BROWSER_NO_SANDBOX=${C1_BROWSER_NO_SANDBOX:-1}
  fi
fi
if [[ -z "${C1_BROWSER_PATH:-}" ]] && [[ "$(uname -s)" != MINGW* && "$(uname -s)" != MSYS* && "$(uname -s)" != CYGWIN* ]]; then
  echo 'FAIL browser not found; set C1_BROWSER_PATH to Chromium, Chrome or Edge.' >&2
  exit 127
fi
CURRENT_SUITE='ready'

run_capture() {
  local name=$1
  shift
  CURRENT_SUITE=$name
  local out rc
  if out=$("$@" 2>&1); then
    [[ -z "$out" ]] || printf '%s\n' "$out"
    PASSED_SUITES+=("$name")
    CURRENT_SUITE=''
  else
    rc=$?
    printf '%s\n' "$out" >&2
    return "$rc"
  fi
}

run_contract() {
  local name=$1 minimum=$2
  shift 2
  CURRENT_SUITE=$name
  local out rc count failures
  if out=$("$@" 2>&1); then rc=0; else rc=$?; fi
  count=$(grep -c '^PASS' <<<"$out" || true)
  failures=$(grep -Ec '^(FAIL|Unhandled exception|System\.Exception)' <<<"$out" || true)
  if (( rc != 0 || failures != 0 || count < minimum )); then
    printf '%s\n' "$out" >&2
    echo "FAIL $name exit=$rc pass=$count failure-lines=$failures minimum=$minimum" >&2
    return 1
  fi
  printf 'PASS %s checks=%s minimum=%s\n' "$name" "$count" "$minimum"
  CONTRACT_COUNTS+=("$name:$count")
  PASSED_SUITES+=("$name")
  CURRENT_SUITE=''
}

CURRENT_SUITE='solution-build'
if build_out=$("$DOTNET_BIN" build Harness.sln -v q -m:1 \
    -p:EnableWindowsTargeting=true -p:RestoreLockedMode=true -p:UseSharedCompilation=false 2>&1); then
  warnings=$(grep -E '^[[:space:]]*[0-9]+ Warning\(s\)' <<<"$build_out" | grep -oE '[0-9]+' | head -1 || true)
  errors=$(grep -E '^[[:space:]]*[0-9]+ Error\(s\)' <<<"$build_out" | grep -oE '[0-9]+' | head -1 || true)
  if [[ "$warnings" != 0 || "$errors" != 0 ]]; then
    printf '%s\n' "$build_out" >&2
    echo "FAIL solution-build warnings=${warnings:-unknown} errors=${errors:-unknown}" >&2
    exit 1
  fi
  printf 'PASS solution-build warnings=0 errors=0\n'
  PASSED_SUITES+=(solution-build)
  CURRENT_SUITE=''
else
  build_rc=$?
  printf '%s\n' "$build_out" >&2
  exit "$build_rc"
fi

CONTRACT_DLL="$ROOT/tests/ContractTests/bin/Debug/net9.0/ContractTests.dll"
run_contract default 220 "$DOTNET_BIN" "$CONTRACT_DLL"
run_contract m4-contracts 502 "$DOTNET_BIN" "$CONTRACT_DLL" --m4-contracts
run_contract m4-threads 57 "$DOTNET_BIN" "$CONTRACT_DLL" --m4-threads
run_contract m4-reading 34 "$DOTNET_BIN" "$CONTRACT_DLL" --m4-reading
run_contract m4-environments 76 "$DOTNET_BIN" "$CONTRACT_DLL" --m4-environments

CURRENT_SUITE='m4-xunit-tests'
XUNIT_RESULTS="$VERIFY_TEMP_DIR/m4-xunit-results"
mkdir -p "$XUNIT_RESULTS"
run_capture m4-xunit-tests "$DOTNET_BIN" test tests/M4ContractTests --no-build --no-restore \
  --logger trx --results-directory "$XUNIT_RESULTS"

# The one-argument ContractTests path runs the CSV-project branch in addition to
# the default checks. Seed the fixture with the same tracked CSV shape as the
# PowerShell helper, using Git directly so this stays cross-platform.
# PENDING-WINDOWS: the branch still uses the Windows credential store and
# process-crash fixtures; verify.ps1 -Scope All owns it until AF-16 moves it.
case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*)
    CURRENT_SUITE='csv-project-contracts'
    CSV_ROOT="$VERIFY_TEMP_DIR/csv-project"
    mkdir -p "$CSV_ROOT"
    cp tests/fixtures/csv/people.csv "$CSV_ROOT/people.csv"
    git -C "$CSV_ROOT" init -b main >/dev/null
    git -C "$CSV_ROOT" add people.csv
    git -C "$CSV_ROOT" -c user.name='Harness fixture' -c user.email='fixture@example.invalid' \
      commit -m 'Seed CSV project' >/dev/null
    run_contract csv-project 220 "$DOTNET_BIN" "$CONTRACT_DLL" "$CSV_ROOT"
    ;;
  *)
    echo "SKIP csv-project contracts (PENDING-WINDOWS: credential store and process-crash fixtures; covered by verify.ps1 -Scope All)"
    ;;
esac

run_capture desktop-ui-browser-tests node --test integrations/t3/desktop-ui/tests/*.test.mjs
run_capture accessibility-tests node integrations/t3/accessibility/tests/run-tests.mjs
run_capture software-build-python-tests "$PYTHON_BIN" "${PYTHON_PREFIX[@]}" -B -m unittest discover -s eng/software-build/tests

run_capture audit-package-drift bash eng/audit-package-drift.sh
run_capture audit-desktop-package bash eng/audit-desktop-package.sh
run_capture route-matrix bash eng/route-matrix-check.sh
run_capture evidence-size bash eng/check-evidence.sh
run_capture markdown-links bash eng/check-links.sh
