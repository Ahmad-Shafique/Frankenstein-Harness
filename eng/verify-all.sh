#!/usr/bin/env bash
# Full cross-platform gate: solution, contracts, browser UI and static guards.
set -Eeuo pipefail

ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
cd "$ROOT"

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
finish() {
  local rc=$?
  trap - EXIT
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

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1
export TMPDIR=${TMPDIR:-/tmp}
CURRENT_SUITE='temporary-fixture'
TEMP_BASE=$TMPDIR
mkdir -p "$TEMP_BASE"
VERIFY_TEMP_DIR=$(mktemp -d "$TEMP_BASE/frankenstein-harness-verify.XXXXXX")
CAPTURE_DIR="$VERIFY_TEMP_DIR/browser-captures"
BUILD_ROOT="$VERIFY_TEMP_DIR/dotnet"
export DOTNET_CLI_HOME=${DOTNET_CLI_HOME:-"$VERIFY_TEMP_DIR/dotnet-home"}
mkdir -p "$CAPTURE_DIR"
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

CONTRACT_DLL="$BUILD_ROOT/bin/ContractTests/Debug/net9.0/ContractTests.dll"
run_contract default 243 "$DOTNET_BIN" "$CONTRACT_DLL"
run_contract m4-contracts 502 "$DOTNET_BIN" "$CONTRACT_DLL" --m4-contracts
run_contract m4-threads 57 "$DOTNET_BIN" "$CONTRACT_DLL" --m4-threads
run_contract m4-reading 34 "$DOTNET_BIN" "$CONTRACT_DLL" --m4-reading
run_contract m4-environments 76 "$DOTNET_BIN" "$CONTRACT_DLL" --m4-environments

CURRENT_SUITE='m4-xunit-tests'
XUNIT_RESULTS="$VERIFY_TEMP_DIR/m4-xunit-results"
mkdir -p "$XUNIT_RESULTS"
# VSTest starts its host under the out-of-tree build root. Copy only the M4
# contract inputs it discovers by walking up from that working directory.
mkdir -p "$BUILD_ROOT/docs/contracts" "$BUILD_ROOT/tests/fixtures/m4" \
  "$BUILD_ROOT/src/Core/M4/Contracts"
cp -R "$ROOT/docs/contracts/m4" "$BUILD_ROOT/docs/contracts/m4"
cp -R "$ROOT/tests/fixtures/m4/contracts" "$BUILD_ROOT/tests/fixtures/m4/contracts"
cp "$ROOT/src/Core/M4/Contracts/M4Contracts.cs" "$BUILD_ROOT/src/Core/M4/Contracts/M4Contracts.cs"
run_capture m4-xunit-tests "$DOTNET_BIN" test tests/M4ContractTests --no-build --no-restore \
  "-p:FH_BUILD_ROOT=$BUILD_ROOT" --logger trx --results-directory "$XUNIT_RESULTS"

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

if (( HAS_BROWSER )); then
  run_capture desktop-ui-browser-tests node --test --experimental-test-isolation=none \
    integrations/t3/desktop-ui/tests/*.test.mjs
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
