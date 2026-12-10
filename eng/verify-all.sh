#!/usr/bin/env bash
# Full cross-platform gate: solution, contracts, browser UI and static guards.
set -Eeuo pipefail

ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
cd "$ROOT"
export FH_REPOSITORY_ROOT="$ROOT"

SKIP_BROWSER=0
while (($#)); do
  case "$1" in
    --skip-browser)
      SKIP_BROWSER=1
      shift
      ;;
    *)
      echo "Usage: $0 [--skip-browser]" >&2
      exit 2
      ;;
  esac
done

CURRENT_SUITE='startup'
PASSED_SUITES=()
CONTRACT_COUNTS=()
PENDING_SUITES=()
VERIFY_TEMP_DIR=''
TEST_TMP_DIR=''
finish() {
  local rc=$?
  trap - EXIT
  if [[ -n "$TEST_TMP_DIR" && -d "$TEST_TMP_DIR" ]]; then
    local leaked
    leaked=$(find "$TEST_TMP_DIR" -mindepth 1 -maxdepth 1 -type d \
      \( -name 'harness-*' -o -name 'm4-*' -o -name 'fixture-journal-*' -o -name 'hpr-*' \) \
      -print -quit 2>/dev/null || true)
    if [[ -n "$leaked" ]]; then
      echo "FAIL test-temp-cleanup left directory: $leaked" >&2
      rc=1
    fi
  fi
  if [[ -n "$TEST_TMP_DIR" ]]; then rm -rf "$TEST_TMP_DIR" || true; fi
  if [[ -n "$VERIFY_TEMP_DIR" ]]; then rm -rf "$VERIFY_TEMP_DIR" || true; fi
  if (( rc == 0 )); then
    printf 'SUMMARY verify-all=PASS suites=%s contracts=%s pending=%s\n' \
      "${PASSED_SUITES[*]}" "${CONTRACT_COUNTS[*]}" "${PENDING_SUITES[*]:-none}"
  else
    printf 'SUMMARY verify-all=FAIL suite=%s exit=%s passed=%s contracts=%s pending=%s\n' \
      "$CURRENT_SUITE" "$rc" "${PASSED_SUITES[*]:-none}" "${CONTRACT_COUNTS[*]:-none}" \
      "${PENDING_SUITES[*]:-none}"
  fi
  exit "$rc"
}
trap finish EXIT

CURRENT_SUITE='dotnet-discovery'
source "$ROOT/eng/resolve-dotnet.sh"
resolve_pinned_dotnet "$ROOT"
if [[ -n "${PYTHON:-}" ]]; then
  if [[ -f "$PYTHON" && -x "$PYTHON" ]]; then PYTHON_BIN=$PYTHON
  elif command -v "$PYTHON" >/dev/null 2>&1; then PYTHON_BIN=$(command -v "$PYTHON")
  else echo "FAIL PYTHON override is not executable or on PATH: $PYTHON" >&2; exit 127
  fi
elif command -v python3 >/dev/null 2>&1; then PYTHON_BIN=$(command -v python3)
elif command -v python >/dev/null 2>&1; then PYTHON_BIN=$(command -v python)
else echo 'FAIL Python 3 not found; install Python or set PYTHON.' >&2; exit 127
fi

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1
export TMPDIR=${TMPDIR:-/tmp}
CURRENT_SUITE='temporary-fixture'
TEMP_BASE=$TMPDIR
mkdir -p "$TEMP_BASE"
VERIFY_TEMP_DIR=$(mktemp -d "$TEMP_BASE/frankenstein-harness-verify.XXXXXX")
if [[ ${#TEMP_BASE} -le 24 ]]; then
  TEST_TMP_DIR=$(mktemp -d "$TEMP_BASE/fh-t.XXXXXX")
else
  TEST_TMP_DIR=$(mktemp -d /tmp/fh-t.XXXXXX)
fi
CAPTURE_DIR="$VERIFY_TEMP_DIR/browser-captures"
BUILD_ROOT="$VERIFY_TEMP_DIR/dotnet"
TRX_ROOT="$VERIFY_TEMP_DIR/trx"
export DOTNET_CLI_HOME=${DOTNET_CLI_HOME:-"$VERIFY_TEMP_DIR/dotnet-home"}
mkdir -p "$CAPTURE_DIR" "$TRX_ROOT"
export C1_CAPTURE_DIR=$CAPTURE_DIR
if command -v cygpath >/dev/null 2>&1; then
  export C1_CAPTURE_DIR=$(cygpath -w "$CAPTURE_DIR")
fi

CURRENT_SUITE='browser-discovery'
HAS_BROWSER=1
if [[ "$(uname -s)" != MINGW* && "$(uname -s)" != MSYS* && "$(uname -s)" != CYGWIN* ]]; then
  export C1_BROWSER_NO_SANDBOX=${C1_BROWSER_NO_SANDBOX:-1}
fi
if (( SKIP_BROWSER )); then
  if browser_path=$(node integrations/t3/desktop-ui/tests/browser-test-support.mjs --resolve-browser 2>&1); then
    printf 'PENDING-BROWSER browser suites skipped by request; discovered %s\n' "$browser_path"
  else
    browser_message=${browser_path#FAIL }
    printf 'PENDING-BROWSER browser suites skipped by request; %s\n' "$browser_message"
  fi
  HAS_BROWSER=0
  PENDING_SUITES+=(PENDING-BROWSER)
elif browser_path=$(node integrations/t3/desktop-ui/tests/browser-test-support.mjs --resolve-browser 2>&1); then
  export C1_BROWSER_PATH=$browser_path
else
  printf '%s\n' "$browser_path" >&2
  echo 'FAIL browser-discovery requires Chromium, Chrome, or Edge. Set C1_BROWSER_PATH or rerun with --skip-browser for non-browser suites.' >&2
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

check_accessibility_drift() {
  local tracked_dir="$ROOT/integrations/t3/desktop-ui/js/accessibility"
  local compiled_dir="$VERIFY_TEMP_DIR/accessibility"
  local tracked_inventory="$VERIFY_TEMP_DIR/accessibility-tracked-files"
  local compiled_inventory="$VERIFY_TEMP_DIR/accessibility-compiled-files"
  local relative mismatch=0

  bash integrations/t3/desktop-ui/build-accessibility.sh "$compiled_dir" || return $?
  (
    cd "$tracked_dir"
    find . -type f -print | sed 's#^\./##' | LC_ALL=C sort
  ) >"$tracked_inventory" || return $?
  (
    cd "$compiled_dir"
    find . -type f -print | sed 's#^\./##' | LC_ALL=C sort
  ) >"$compiled_inventory" || return $?

  while IFS= read -r relative; do
    printf 'FAIL accessibility-drift integrations/t3/desktop-ui/js/accessibility/%s\n' "$relative"
    mismatch=1
  done < <(comm -23 "$tracked_inventory" "$compiled_inventory")
  while IFS= read -r relative; do
    printf 'FAIL accessibility-drift integrations/t3/desktop-ui/js/accessibility/%s\n' "$relative"
    mismatch=1
  done < <(comm -13 "$tracked_inventory" "$compiled_inventory")
  while IFS= read -r relative; do
    if ! cmp -s -- "$tracked_dir/$relative" "$compiled_dir/$relative"; then
      printf 'FAIL accessibility-drift integrations/t3/desktop-ui/js/accessibility/%s\n' "$relative"
      mismatch=1
    fi
  done < <(comm -12 "$tracked_inventory" "$compiled_inventory")

  if (( mismatch )); then
    return 1
  fi
  printf 'PASS accessibility-drift tracked files match compiled output\n'
}

run_xunit() {  # name, project, filter, minimum executed cases
  local name=$1 project=$2 filter=$3 minimum=$4
  CURRENT_SUITE=$name
  local result_dir="$TRX_ROOT/$name" out rc trx_file trx_count trx_out executed
  mkdir -p "$result_dir"
  if out=$(env TMPDIR="$TEST_TMP_DIR" FH_REPOSITORY_ROOT="$ROOT" \
      "$DOTNET_BIN" test "$project" --no-build --no-restore \
      "-p:FH_BUILD_ROOT=$BUILD_ROOT" --filter "$filter" --logger trx \
      --results-directory "$result_dir" --verbosity quiet 2>&1); then rc=0; else rc=$?; fi
  printf '%s\n' "$out" >"$result_dir/console.log"
  trx_count=$(find "$result_dir" -maxdepth 1 -type f -name '*.trx' | wc -l)
  if (( trx_count != 1 )); then
    printf 'FAIL %s expected one TRX, found %s\n' "$name" "$trx_count" >&2
    tail -n 16 "$result_dir/console.log" >&2
    return 1
  fi
  trx_file=$(find "$result_dir" -maxdepth 1 -type f -name '*.trx' -print -quit)
  if ! trx_out=$("$PYTHON_BIN" -B tests/ContractTests/check-trx.py \
      --trx "$trx_file" --minimum "$minimum" --test-exit "$rc"); then
    tail -n 16 "$result_dir/console.log" >&2
    return 1
  fi
  printf 'PASS %s %s\n' "$name" "$trx_out"
  executed=$(sed -n 's/.*executed=\([0-9][0-9]*\).*/\1/p' <<<"$trx_out" | head -1)
  if [[ -z "$executed" ]]; then
    printf 'FAIL %s could not parse executed count from check-trx output: %s\n' "$name" "$trx_out" >&2
    return 1
  fi
  CONTRACT_COUNTS+=("$name:$executed")
  PASSED_SUITES+=("$name")
  CURRENT_SUITE=''
}

run_capture cross-device env TMPDIR="$VERIFY_TEMP_DIR" bash tests/m4/cross-device/run.sh
run_capture android-notifications node integrations/t3/android/notifications/tests/run-tests.mjs
run_capture android-ui bash -c 'cd integrations/t3/android/ui && exec node --test tests/'
run_capture codex-vectors node integrations/t3/drivers/codex/run-vector-tests.mjs
run_capture deepseek-vectors node integrations/t3/drivers/deepseek/run-vector-tests.mjs
run_capture kimi-desktop-vectors node integrations/t3/drivers/kimi-desktop/run-route-vectors.mjs
run_capture claude-vectors node integrations/t3/drivers/claude/run-vector-tests.mjs
run_capture accessibility-drift check_accessibility_drift

CURRENT_SUITE='solution-build'
if build_out=$("$DOTNET_BIN" build Harness.sln -v q -m:1 \
    -p:RestoreLockedMode=true -p:RestoreUseSkipNonexistentTargets=false -p:UseSharedCompilation=false \
    "-p:FH_BUILD_ROOT=$BUILD_ROOT" 2>&1); then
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

run_xunit default tests/ContractTests FullyQualifiedName~DefaultContractAssertionTests 251
run_xunit m4-contracts tests/M4ContractTests FullyQualifiedName~M4ContractsScenarioTests 502
run_xunit m4-threads tests/M4ContractTests FullyQualifiedName~M4ThreadStateScenarioTests 57
run_xunit m4-reading tests/M4ContractTests FullyQualifiedName~M4ReadingScenarioTests 36
run_xunit m4-environments tests/M4ContractTests FullyQualifiedName~M4EnvironmentScenarioTests 77

# The one-argument ContractTests path runs the CSV-project branch in addition to
# the default checks. Seed the fixture with the same tracked CSV shape as the
# PowerShell helper, using Git directly so this stays cross-platform.
# PENDING-WINDOWS: the branch still uses the Windows credential store and
# process-crash fixtures; verify.ps1 -Scope All owns it until AF-16 moves it.
case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*)
    run_xunit csv-project tests/ContractTests Category=WindowsOnly 1
    ;;
  *)
    echo "SKIP csv-project contracts (PENDING-WINDOWS: credential store and process-crash fixtures; covered by verify.ps1 -Scope All)"
    ;;
esac

if (( HAS_BROWSER )); then
  run_capture desktop-ui-browser-tests node --test --experimental-test-isolation=none \
    integrations/t3/desktop-ui/tests/*.test.mjs
  run_capture linux-host-journey node --test --experimental-test-isolation=none \
    tests/m4/linux-host/
else
  run_capture desktop-ui-browser-tests node --test --experimental-test-isolation=none \
    integrations/t3/desktop-ui/tests/browser-test-support.test.mjs \
    integrations/t3/desktop-ui/tests/focus-colors.test.mjs
fi
run_capture accessibility-tests node integrations/t3/accessibility/tests/run-tests.mjs

run_capture audit-package-drift bash eng/audit-package-drift.sh
run_capture audit-desktop-package bash eng/audit-desktop-package.sh
run_capture route-matrix bash eng/route-matrix-check.sh
run_capture evidence-size bash eng/check-evidence.sh
run_capture markdown-links bash eng/check-links.sh
run_capture demo-guard bash eng/check-demo.sh
