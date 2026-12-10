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

run_xunit() {  # name, project, filter, minimum executed cases
  local name=$1 project=$2 filter=$3 minimum=$4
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

rc=0
REQUIRED_COUNTS=()
run_xunit default tests/ContractTests FullyQualifiedName~DefaultContractAssertionTests "${REQUIRED[default]}" || rc=1
run_xunit m4-contracts tests/M4ContractTests FullyQualifiedName~M4ContractsScenarioTests "${REQUIRED[m4-contracts]}" || rc=1
run_xunit m4-threads tests/M4ContractTests FullyQualifiedName~M4ThreadStateScenarioTests "${REQUIRED[m4-threads]}" || rc=1
run_xunit m4-reading tests/M4ContractTests FullyQualifiedName~M4ReadingScenarioTests "${REQUIRED[m4-reading]}" || rc=1
run_xunit m4-environments tests/M4ContractTests FullyQualifiedName~M4EnvironmentScenarioTests "${REQUIRED[m4-environments]}" || rc=1

# Static package guards: the shipped asset set must match what the package test
# demands, the launcher must pick the M4 surface, every module the UI imports must
# be verified by the Windows package test, and the newest wave demo must keep its
# shape, budget and artifacts resolvable.
for check in audit-package-drift.sh audit-desktop-package.sh check-demo.sh; do
  if out=$(bash "eng/$check" 2>&1) && grep -q 'SUMMARY .*PASS' <<<"$out"; then
    echo "PASS $check"
  else
    echo "FAIL $check"
    printf '%s\n' "$out" | grep -E '^(FAIL|SUMMARY)' | head -10
    rc=1
  fi
done

if [ "$rc" -eq 0 ]; then
  echo "SUMMARY build=0 warnings/errors; counts=${REQUIRED_COUNTS[*]}; default + all M4 contract suites and package guards passed"
else
  echo "SUMMARY build ok but at least one check failed; counts=${REQUIRED_COUNTS[*]:-none}"
fi
exit "$rc"
