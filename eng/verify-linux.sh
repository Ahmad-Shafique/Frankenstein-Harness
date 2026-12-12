#!/usr/bin/env bash
# Integration check for the Frankenstein-Harness build on this Linux host.
# The product is Windows-first; on Linux the Desktop project is compiled only
# (EnableWindowsTargeting) and the cross-platform M4 contract battery is run.
# Exits 0 only when the solution builds with 0 warnings/errors and every
# check prints PASS. Prints a single summary line for receipts.
set -uo pipefail

SCRIPT_DIR=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
DEFAULT_REPO=$(cd -- "$SCRIPT_DIR/.." && pwd -P)
REPO=${REPO:-$DEFAULT_REPO}
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

if ! cd -- "$REPO"; then echo "FAIL REPO does not exist: $REPO" >&2; exit 2; fi
REPO=$(pwd -P)
if [[ ! -f "$REPO/Harness.sln" ]] || ! git -C "$REPO" rev-parse --show-toplevel >/dev/null 2>&1; then
  echo "FAIL REPO must name a Git checkout containing Harness.sln: $REPO" >&2
  exit 2
fi

source "$SCRIPT_DIR/resolve-dotnet.sh"
resolve_pinned_dotnet "$REPO" || exit $?
if [[ -n "${PYTHON:-}" ]]; then
  if [[ -f "$PYTHON" && -x "$PYTHON" ]]; then PYTHON_BIN=$PYTHON
  elif command -v "$PYTHON" >/dev/null 2>&1; then PYTHON_BIN=$(command -v "$PYTHON")
  else echo "FAIL PYTHON override is not executable or on PATH: $PYTHON" >&2; exit 127
  fi
elif command -v python3 >/dev/null 2>&1; then PYTHON_BIN=$(command -v python3)
elif command -v python >/dev/null 2>&1; then PYTHON_BIN=$(command -v python)
else echo 'FAIL Python 3 not found; install Python or set PYTHON.' >&2; exit 127
fi

TEMP_BASE=${TMPDIR:-/tmp}
mkdir -p -- "$TEMP_BASE"
BUILD_ROOT=$(mktemp -d "$TEMP_BASE/frankenstein-harness-linux-build.XXXXXX")
SDK_HOME=$(mktemp -d "$TEMP_BASE/frankenstein-harness-linux-sdk.XXXXXX")
TRX_ROOT=$(mktemp -d "$TEMP_BASE/frankenstein-harness-linux-trx.XXXXXX")
if [[ ${#TEMP_BASE} -le 24 ]]; then
  TEST_TMP=$(mktemp -d "$TEMP_BASE/fh-t.XXXXXX")
else
  TEST_TMP=$(mktemp -d /tmp/fh-t.XXXXXX)
fi
export DOTNET_CLI_HOME=$SDK_HOME FH_REPOSITORY_ROOT=$REPO
cleanup() {
  local rc=$?
  local leaked
  leaked=$(find "$TEST_TMP" -mindepth 1 -maxdepth 1 -type d \
    \( -name 'harness-*' -o -name 'm4-*' -o -name 'fixture-journal-*' -o -name 'hpr-*' \) \
    -print -quit 2>/dev/null || true)
  if [ -n "$leaked" ]; then
    echo "FAIL test-temp-cleanup left directory: $leaked" >&2
    rc=1
  fi
  rm -rf -- "$BUILD_ROOT" "$SDK_HOME" "$TRX_ROOT" "$TEST_TMP"
  exit "$rc"
}
trap cleanup EXIT
BUILD_ARGS=(-v q -m:1 -p:RestoreLockedMode=true -p:RestoreUseSkipNonexistentTargets=false \
  -p:UseSharedCompilation=false "-p:FH_BUILD_ROOT=$BUILD_ROOT")

# src/Desktop targets net9.0-windows. Directory.Build.props sets
# EnableWindowsTargeting for Desktop only, so it compiles on this host and must build clean with
# every other project; NETSDK1100 is no longer expected. Compiling the WPF
# project proves nothing about its UI, so all desktop runtime and visual
# verification stays PENDING-WINDOWS.
build_out=$("$DOTNET_BIN" build Harness.sln "${BUILD_ARGS[@]}" 2>&1)
warnings=$(grep -E '^ +[0-9]+ Warning\(s\)' <<<"$build_out" | grep -oE '[0-9]+' | head -1)
errors=$(grep -E '^ +[0-9]+ Error\(s\)' <<<"$build_out" | grep -oE '[0-9]+' | head -1)
if [ -z "${warnings:-}" ] || [ -z "${errors:-}" ]; then
  echo "FAIL build did not complete"
  grep -E 'error' <<<"$build_out" | head -20
  exit 1
fi
if [ "${warnings:-1}" -ne 0 ]; then
  echo "FAIL build has warnings=$warnings"
  exit 1
fi
if [ "${errors:-1}" -ne 0 ]; then
  echo "FAIL build has errors=$errors"
  grep -E 'error ' <<<"$build_out" | head -20
  exit 1
fi
# M4Bridge stays outside ContractTests' locked restore graph. Build it into
# this gate's shared root and pass that exact artifact to the bridge contracts.
if bridge_build_out=$("$DOTNET_BIN" build src/M4Bridge/M4Bridge.csproj "${BUILD_ARGS[@]}" 2>&1); then
  printf 'PASS m4-bridge-build\n'
else
  bridge_build_rc=$?
  printf '%s\n' "$bridge_build_out" >&2
  echo "FAIL m4-bridge-build exit=$bridge_build_rc" >&2
  exit "$bridge_build_rc"
fi
export FH_M4BRIDGE_ASSEMBLY="$BUILD_ROOT/bin/M4Bridge/Debug/net9.0/M4Bridge.dll"
[ -f "$FH_M4BRIDGE_ASSEMBLY" ] || { echo "FAIL missing artifact $FH_M4BRIDGE_ASSEMBLY"; exit 1; }
# Confirm the cross-platform assemblies were actually produced this run.
for dll in "$BUILD_ROOT/bin/Core/Debug/net9.0/Core.dll" \
           "$BUILD_ROOT/bin/Infrastructure/Debug/net9.0/Infrastructure.dll" \
           "$BUILD_ROOT/bin/Coordinator/Debug/net9.0/Coordinator.dll" \
           "$BUILD_ROOT/bin/ContractTests/Debug/net9.0/ContractTests.dll"; do
  [ -f "$dll" ] || { echo "FAIL missing artifact $dll"; exit 1; }
done
"$PYTHON_BIN" -B eng/package/package.py verify-ui \
  --directory "$BUILD_ROOT/bin/Desktop/Debug/net9.0-windows/integrations/t3/desktop-ui" \
  --source-ui integrations/t3/desktop-ui || exit 1

declare -A REQUIRED=(
  [default]=251 [m4-contracts]=502 [m4-threads]=57 [m4-reading]=36 [m4-environments]=77
)
EXECUTED_SUITES=()
PENDING_SUITES=()

record_executed() {
  local suite=$1 existing
  for existing in "${EXECUTED_SUITES[@]}"; do
    [ "$existing" = "$suite" ] && return 0
  done
  EXECUTED_SUITES+=("$suite")
}

record_pending() {
  local marker=$1 reason=$2 existing
  for existing in "${PENDING_SUITES[@]}"; do
    [ "$existing" = "$marker" ] && return 0
  done
  PENDING_SUITES+=("$marker")
  printf '%s reason=%s\n' "$marker" "$reason"
}

run_xunit() {  # name, project, filter, minimum executed cases, discovered suite ID
  local name=$1 project=$2 filter=$3 minimum=$4 suite_id=$5
  record_executed "$suite_id"
  local trx_dir="$TRX_ROOT/$name" out rc trx_out executed
  mkdir -p -- "$trx_dir"
  if out=$(env TMPDIR="$TEST_TMP" FH_REPOSITORY_ROOT="$REPO" \
      "$DOTNET_BIN" test "$project" --no-build --no-restore \
      "-p:FH_BUILD_ROOT=$BUILD_ROOT" --filter "$filter" --logger trx \
      --results-directory "$trx_dir" --verbosity quiet 2>&1); then rc=0; else rc=$?; fi
  printf '%s\n' "$out" >"$trx_dir/console.log"
  local -a trx_files=("$trx_dir"/*.trx)
  if [ "$rc" -ne 0 ] || [ "${#trx_files[@]}" -ne 1 ] || [ ! -f "${trx_files[0]}" ]; then
    echo "FAIL $name dotnet-test-exit=$rc trx-files=${#trx_files[@]}"
    tail -n 16 "$trx_dir/console.log"
    return 1
  fi
  if ! trx_out=$("$PYTHON_BIN" -B tests/ContractTests/check-trx.py \
      --trx "${trx_files[0]}" --minimum "$minimum" --test-exit "$rc"); then
    tail -n 16 "$trx_dir/console.log"
    return 1
  fi
  echo "PASS $name $trx_out"
  executed=$(sed -n 's/.*executed=\([0-9][0-9]*\).*/\1/p' <<<"$trx_out" | head -1)
  if [ -z "$executed" ]; then
    echo "FAIL $name could not parse executed count from check-trx output: $trx_out" >&2
    return 1
  fi
  REQUIRED_COUNTS+=("$name:$executed")
}

run_linux_desktop_tests() {
  local test_root="$BUILD_ROOT/linux-desktop-test-root"
  local coordinator_output="$BUILD_ROOT/bin/Coordinator/Debug/net9.0"
  local staged_coordinator="$test_root/src/Coordinator/bin/Debug/net9.0"
  # runtime-contracts.test.mjs reads src/Coordinator/bin directly. Stage the
  # exact tracked source and externally built output under the temporary root.
  mkdir -p "$test_root" "$staged_coordinator"
  git -C "$REPO" ls-files -z -- src eng/start-linux-package.sh eng/resolve-dotnet.sh Directory.Build.props global.json |
    tar --null -T - -cf - | tar -C "$test_root" -xf -
  cp -a "$coordinator_output/." "$staged_coordinator/"
  diff -qr "$REPO/src/Desktop.Linux" "$test_root/src/Desktop.Linux" >/dev/null
  node --test "$test_root/src/Desktop.Linux/tests/"
}

run_capture_suite() {  # name, discovered suite ID, command...
  local name=$1 suite_id=$2
  shift 2
  local out
  record_executed "$suite_id"
  if out=$("$@" 2>&1); then
    printf '%s\n' "$out"
  else
    local check_rc=$?
    printf '%s\n' "$out" >&2
    echo "FAIL $name exit=$check_rc" >&2
    return "$check_rc"
  fi
}

rc=0
REQUIRED_COUNTS=()
run_xunit default tests/ContractTests FullyQualifiedName~DefaultContractAssertionTests "${REQUIRED[default]}" xunit:DefaultContractAssertionTests || rc=1
run_xunit m4-contracts tests/M4ContractTests FullyQualifiedName~M4ContractsScenarioTests "${REQUIRED[m4-contracts]}" xunit:M4ContractsScenarioTests || rc=1
run_xunit m4-threads tests/M4ContractTests FullyQualifiedName~M4ThreadStateScenarioTests "${REQUIRED[m4-threads]}" xunit:M4ThreadStateScenarioTests || rc=1
run_xunit m4-reading tests/M4ContractTests FullyQualifiedName~M4ReadingScenarioTests "${REQUIRED[m4-reading]}" xunit:M4ReadingScenarioTests || rc=1
run_xunit m4-environments tests/M4ContractTests FullyQualifiedName~M4EnvironmentScenarioTests "${REQUIRED[m4-environments]}" xunit:M4EnvironmentScenarioTests || rc=1
run_capture_suite linux-desktop-unit-tests node-tests:src/Desktop.Linux/tests run_linux_desktop_tests || rc=1
run_capture_suite linux-package-tests python:eng/package/test_package_linux.py "$PYTHON_BIN" -B eng/package/test_package_linux.py || rc=1
run_xunit linux-parity tests/ContractTests FullyQualifiedName~LinuxParityContracts 6 xunit:LinuxParityContracts || rc=1
run_xunit csv-project-crossplatform tests/ContractTests Category=CrossPlatform 1 xunit:CsvProjectAssertionTests || rc=1
run_xunit m4-local-gateway tests/ContractTests FullyQualifiedName~M4LocalGatewayBridgeTests 1 xunit:M4LocalGatewayBridgeTests || rc=1

# Static package guards: the shipped asset set must match what the package test
# demands, the launcher must pick the M4 surface, every module the UI imports must
# be verified by the Windows package test, and the newest wave demo must keep its
# shape, budget and artifacts resolvable.
for check in audit-package-drift.sh audit-desktop-package.sh check-demo.sh; do
  if out=$(bash "eng/$check" 2>&1) && grep -q 'SUMMARY .*PASS' <<<"$out"; then
    echo "PASS $check"
    if [ "$check" = audit-package-drift.sh ]; then
      record_executed 'python:eng/package/test_package.py'
    fi
  else
    echo "FAIL $check"
    printf '%s\n' "$out" | grep -E '^(FAIL|SUMMARY)' | head -10
    rc=1
  fi
done

record_pending "PENDING-WINDOWS:csv-project-windowsonly" \
  "Windows credential-store and process-crash contracts run under verify.ps1 -Scope All."

if [ "$rc" -eq 0 ]; then
  echo "SUMMARY build=0 warnings/errors; counts=${REQUIRED_COUNTS[*]}; executed=${EXECUTED_SUITES[*]}; pending=${PENDING_SUITES[*]}"
else
  echo "SUMMARY build ok but at least one check failed; counts=${REQUIRED_COUNTS[*]:-none}; executed=${EXECUTED_SUITES[*]}; pending=${PENDING_SUITES[*]:-none}"
fi
exit "$rc"
