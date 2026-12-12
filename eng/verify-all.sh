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
EXECUTED_SUITES=()
CONTRACT_COUNTS=()
PENDING_SUITES=()
VERIFY_TEMP_DIR=''
TEST_TMP_DIR=''
GATE_COMPLETED=0

record_executed() {
  local suite=$1 existing
  for existing in "${EXECUTED_SUITES[@]}"; do
    [[ "$existing" == "$suite" ]] && return 0
  done
  EXECUTED_SUITES+=("$suite")
}

record_pending() {
  local marker=$1 reason=$2 existing
  for existing in "${PENDING_SUITES[@]}"; do
    [[ "$existing" == "$marker" ]] && return 0
  done
  PENDING_SUITES+=("$marker")
  printf '%s reason=%s\n' "$marker" "$reason"
}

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
  if (( rc == 0 && ! GATE_COMPLETED )); then rc=1; fi
  if (( rc == 0 && GATE_COMPLETED )); then
    printf 'SUMMARY verify-all=PASS suites=%s contracts=%s executed=%s pending=%s\n' \
      "${PASSED_SUITES[*]}" "${CONTRACT_COUNTS[*]}" \
      "${EXECUTED_SUITES[*]:-none}" "${PENDING_SUITES[*]:-none}"
  else
    printf 'SUMMARY verify-all=FAIL suite=%s exit=%s passed=%s contracts=%s executed=%s pending=%s\n' \
      "$CURRENT_SUITE" "$rc" "${PASSED_SUITES[*]:-none}" "${CONTRACT_COUNTS[*]:-none}" \
      "${EXECUTED_SUITES[*]:-none}" "${PENDING_SUITES[*]:-none}"
  fi
  exit "$rc"
}
trap finish EXIT

CURRENT_SUITE='dotnet-discovery'
source "$ROOT/eng/resolve-dotnet.sh"
resolve_pinned_dotnet "$ROOT"
export DOTNET="$DOTNET_BIN"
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
export FH_BUILD_ROOT="$BUILD_ROOT"
export DOTNET_CLI_HOME=${DOTNET_CLI_HOME:-"$VERIFY_TEMP_DIR/dotnet-home"}
mkdir -p "$CAPTURE_DIR" "$TRX_ROOT"
export C1_CAPTURE_DIR=$CAPTURE_DIR
if command -v cygpath >/dev/null 2>&1; then
  export C1_CAPTURE_DIR=$(cygpath -w "$CAPTURE_DIR")
fi

CURRENT_SUITE='browser-discovery'
HAS_BROWSER=1
GATE_FAILURE=0
HOST_OS=$(uname -s)
IS_LINUX=0
IS_WINDOWS_BASH=0
if [[ "$HOST_OS" == Linux* ]]; then IS_LINUX=1; fi
case "$HOST_OS" in MINGW*|MSYS*|CYGWIN*) IS_WINDOWS_BASH=1 ;; esac
if (( ! IS_WINDOWS_BASH )); then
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
  record_pending "PENDING-BROWSER:node-tests:integrations/t3/desktop-ui/tests" \
    "--skip-browser requested; full desktop UI browser suite was not run"
elif browser_path=$(node integrations/t3/desktop-ui/tests/browser-test-support.mjs --resolve-browser 2>&1); then
  export C1_BROWSER_PATH=$browser_path
else
  printf '%s\n' "$browser_path" >&2
  echo 'FAIL browser-discovery requires Chromium, Chrome, or Edge. Set C1_BROWSER_PATH or rerun with --skip-browser for non-browser suites.' >&2
  exit 127
fi
if (( ! IS_WINDOWS_BASH )); then
  record_pending "PENDING-WINDOWS:csv-project-windowsonly" \
    "Windows credential-store and process-crash contracts run under verify.ps1 -Scope All."
fi
CURRENT_SUITE='ready'

run_capture() {
  local name=$1
  shift
  CURRENT_SUITE=$name
  case "$name" in
    cross-device) record_executed 'node-tests:tests/m4/cross-device' ;;
    android-notifications) record_executed 'runner:integrations/t3/android/notifications/tests/run-tests.mjs' ;;
    android-ui) record_executed 'node-tests:integrations/t3/android/ui/tests' ;;
    codex-vectors) record_executed 'runner:integrations/t3/drivers/codex/run-vector-tests.mjs' ;;
    deepseek-vectors) record_executed 'runner:integrations/t3/drivers/deepseek/run-vector-tests.mjs' ;;
    kimi-desktop-vectors) record_executed 'runner:integrations/t3/drivers/kimi-desktop/run-route-vectors.mjs' ;;
    claude-vectors) record_executed 'runner:integrations/t3/drivers/claude/run-vector-tests.mjs' ;;
    desktop-ui-browser-tests)
      if (( HAS_BROWSER )); then record_executed 'node-tests:integrations/t3/desktop-ui/tests'; fi
      ;;
    linux-host-journey) record_executed 'node-tests:tests/m4/linux-host' ;;
    linux-desktop-unit-tests) record_executed 'node-tests:src/Desktop.Linux/tests' ;;
    linux-package-tests) record_executed 'python:eng/package/test_package_linux.py' ;;
    accessibility-tests) record_executed 'runner:integrations/t3/accessibility/tests/run-tests.mjs' ;;
  esac
  local out rc
  if out=$("$@" 2>&1); then
    [[ -z "$out" ]] || printf '%s\n' "$out"
    PASSED_SUITES+=("$name")
    if [[ "$name" == audit-package-drift ]]; then
      record_executed 'python:eng/package/test_package.py'
    fi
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

run_linux_desktop_tests() {
  local test_root="$BUILD_ROOT/linux-desktop-test-root"
  local coordinator_output="$BUILD_ROOT/bin/Coordinator/Debug/net9.0"
  local staged_coordinator="$test_root/src/Coordinator/bin/Debug/net9.0"
  # Desktop runtime-contracts.test.mjs reads src/Coordinator/bin directly.
  # Stage tracked sources and externally built output under the temporary root.
  mkdir -p "$test_root" "$staged_coordinator"
  git -C "$ROOT" ls-files -z -- src eng/start-linux-package.sh eng/resolve-dotnet.sh Directory.Build.props global.json |
    tar --null -T - -cf - | tar -C "$test_root" -xf -
  cp -a "$coordinator_output/." "$staged_coordinator/"
  diff -qr "$ROOT/src/Desktop.Linux" "$test_root/src/Desktop.Linux" >/dev/null
  node --test "$test_root/src/Desktop.Linux/tests/"
}

run_linux_host_tests() {
  local test_root="$BUILD_ROOT/linux-desktop-test-root"
  local coordinator_output="$BUILD_ROOT/bin/Coordinator/Debug/net9.0"
  local linux_host_output="$BUILD_ROOT/bin/LinuxHost/Debug/net9.0"
  local staged_coordinator="$test_root/src/Coordinator/bin/Debug/net9.0"
  local staged_linux_host="$test_root/src/LinuxHost/bin/Debug/net9.0"
  # A few LinuxHost contracts resolve runtime DLLs from src/*/bin. Keep those
  # fixtures in the staged checkout so a green gate never dirties the source.
  mkdir -p "$test_root" "$staged_coordinator" "$staged_linux_host"
  git -C "$ROOT" ls-files -z -- src tests/m4/linux-host integrations/t3/desktop-ui \
    eng/start-linux-package.sh eng/resolve-dotnet.sh Directory.Build.props global.json |
    tar --null -T - -cf - | tar -C "$test_root" -xf -
  mkdir -p "$test_root/integrations/t3/drivers/codex" "$test_root/tests/m4/linux-host"
  cp -a "$ROOT/integrations/t3/drivers/codex/." "$test_root/integrations/t3/drivers/codex/"
  cp "$ROOT/src/Coordinator/M4/LocalGateway/M4CodexDriverBackend.cs" \
    "$test_root/src/Coordinator/M4/LocalGateway/M4CodexDriverBackend.cs"
  cp "$ROOT/tests/m4/linux-host/codex-vertical-e2e.test.mjs" \
    "$test_root/tests/m4/linux-host/codex-vertical-e2e.test.mjs"
  cp -a "$coordinator_output/." "$staged_coordinator/"
  cp -a "$linux_host_output/." "$staged_linux_host/"
  diff -qr "$ROOT/tests/m4/linux-host" "$test_root/tests/m4/linux-host" >/dev/null
  diff -qr "$ROOT/integrations/t3/desktop-ui" "$test_root/integrations/t3/desktop-ui" >/dev/null
  # Keep the no-harness assertions deterministic on developer machines that
  # happen to have Codex installed; the explicit offline journey opts in with
  # --codex-offline-stub, while its guard still verifies Unavailable/no fallback.
  local stub_out
  if ! stub_out=$(cd "$test_root" && CODEX_EXE="$test_root/.no-codex-for-tests" FH_CODEX_OFFLINE_STUB=1 \
      node --test --experimental-test-isolation=none tests/m4/linux-host/ 2>&1); then
    printf '%s\n' "$stub_out"
    return 1
  fi
  printf '%s\n' "$stub_out"
  grep -q 'Restart resume: thread/resume' <<<"$stub_out" || {
    echo 'FAIL codex-vertical-journey did not execute its restart assertion' >&2
    return 1
  }
  # Run the same file with the stub absent and no codex binary reachable, so the
  # substitution guard really executes instead of being skipped: the codex route
  # must publish codex_binary_not_found and local_stub must never appear.
  local guard_out
  if ! guard_out=$(cd "$test_root" && env -u FH_CODEX_OFFLINE_STUB CODEX_EXE="$test_root/.no-codex-for-tests" \
      node --test --experimental-test-isolation=none tests/m4/linux-host/codex-vertical-e2e.test.mjs 2>&1); then
    printf '%s\n' "$guard_out"
    return 1
  fi
  printf '%s\n' "$guard_out"
  # A skip is not a pass: the guard test itself must have run.
  grep -q 'Substitution guard: codex.available=false; reason=codex_binary_not_found; local_stub=absent' <<<"$guard_out" || {
    echo 'FAIL codex-vertical-guard did not execute its substitution assertion' >&2
    return 1
  }
}

run_xunit() {  # name, project, filter, minimum executed cases, discovered suite ID
  local name=$1 project=$2 filter=$3 minimum=$4 suite_id=${5:-}
  CURRENT_SUITE=$name
  if [[ -n "$suite_id" ]]; then record_executed "$suite_id"; fi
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

CURRENT_SUITE='m4-bridge-build'
if bridge_build_out=$("$DOTNET_BIN" build src/M4Bridge/M4Bridge.csproj -v q -m:1 \
    -p:RestoreLockedMode=true -p:RestoreUseSkipNonexistentTargets=false -p:UseSharedCompilation=false \
    "-p:FH_BUILD_ROOT=$BUILD_ROOT" 2>&1); then
  printf 'PASS m4-bridge-build\n'
else
  bridge_build_rc=$?
  printf '%s\n' "$bridge_build_out" >&2
  exit "$bridge_build_rc"
fi
export FH_M4BRIDGE_ASSEMBLY="$BUILD_ROOT/bin/M4Bridge/Debug/net9.0/M4Bridge.dll"
if [[ ! -f "$FH_M4BRIDGE_ASSEMBLY" ]]; then
  echo "FAIL m4-bridge-build missing artifact $FH_M4BRIDGE_ASSEMBLY" >&2
  exit 1
fi
CURRENT_SUITE=''

run_xunit default tests/ContractTests FullyQualifiedName~DefaultContractAssertionTests 251 xunit:DefaultContractAssertionTests
run_xunit m4-contracts tests/M4ContractTests FullyQualifiedName~M4ContractsScenarioTests 502 xunit:M4ContractsScenarioTests
run_xunit m4-threads tests/M4ContractTests FullyQualifiedName~M4ThreadStateScenarioTests 57 xunit:M4ThreadStateScenarioTests
run_xunit m4-reading tests/M4ContractTests FullyQualifiedName~M4ReadingScenarioTests 36 xunit:M4ReadingScenarioTests
run_xunit m4-environments tests/M4ContractTests FullyQualifiedName~M4EnvironmentScenarioTests 77 xunit:M4EnvironmentScenarioTests
run_xunit csv-project-crossplatform tests/ContractTests Category=CrossPlatform 1 xunit:CsvProjectAssertionTests
run_xunit m4-local-gateway tests/ContractTests FullyQualifiedName~M4LocalGatewayBridgeTests 1 xunit:M4LocalGatewayBridgeTests

if (( IS_LINUX )); then
  run_capture linux-desktop-unit-tests run_linux_desktop_tests
  run_capture linux-package-tests "$PYTHON_BIN" -B eng/package/test_package_linux.py
  run_xunit linux-parity tests/ContractTests FullyQualifiedName~LinuxParityContracts 6 xunit:LinuxParityContracts || GATE_FAILURE=1
else
  record_pending "PENDING-LINUX:node-tests:src/Desktop.Linux/tests" "Electron Linux host tests require Linux."
  record_pending "PENDING-LINUX:python:eng/package/test_package_linux.py" "Linux package tests require Linux."
  record_pending "PENDING-LINUX:xunit:LinuxParityContracts" "LinuxOnlyFact parity cases require Linux."
fi

if (( IS_WINDOWS_BASH )); then
  run_xunit csv-project-windowsonly tests/ContractTests Category=WindowsOnly 1 csv-project-windowsonly
fi

if (( HAS_BROWSER )); then
  run_capture desktop-ui-browser-tests node --test --experimental-test-isolation=none \
    integrations/t3/desktop-ui/tests/*.test.mjs
  if (( IS_LINUX )); then
    run_capture linux-host-journey run_linux_host_tests
  else
    record_pending "PENDING-WINDOWS:node-tests:tests/m4/linux-host" \
      "LinuxHost journey uses Linux Unix-domain sockets and is not supported by Git Bash."
  fi
else
  run_capture desktop-ui-browser-tests node --test --experimental-test-isolation=none \
    integrations/t3/desktop-ui/tests/browser-test-support.test.mjs \
    integrations/t3/desktop-ui/tests/focus-colors.test.mjs
  record_pending "PENDING-BROWSER:node-tests:tests/m4/linux-host" \
    "--skip-browser requested; the browser-backed LinuxHost journey was not run."
fi
run_capture accessibility-tests node integrations/t3/accessibility/tests/run-tests.mjs

run_capture audit-package-drift bash eng/audit-package-drift.sh
run_capture audit-desktop-package bash eng/audit-desktop-package.sh
run_capture route-matrix bash eng/route-matrix-check.sh
run_capture evidence-size bash eng/check-evidence.sh
run_capture markdown-links bash eng/check-links.sh
run_capture readme-commands bash eng/check-readme-commands.sh
run_capture demo-guard bash eng/check-demo.sh

run_capture test-discovery env \
  EXECUTED_SUITES="${EXECUTED_SUITES[*]}" \
  PENDING_SUITES="${PENDING_SUITES[*]}" \
  "$PYTHON_BIN" -B eng/check-test-discovery.py

if (( GATE_FAILURE )); then
  CURRENT_SUITE='linux-parity-minimum'
  exit 1
fi
GATE_COMPLETED=1
