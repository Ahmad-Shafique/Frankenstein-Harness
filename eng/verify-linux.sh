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

if [[ -n "${DOTNET:-}" ]]; then
  if [[ -f "$DOTNET" && -x "$DOTNET" ]]; then
    DOTNET_BIN=$DOTNET
  elif command -v "$DOTNET" >/dev/null 2>&1; then
    DOTNET_BIN=$(command -v "$DOTNET")
  else
    echo "FAIL DOTNET override is not executable or on PATH: $DOTNET" >&2
    exit 127
  fi
elif command -v dotnet >/dev/null 2>&1; then
  DOTNET_BIN=$(command -v dotnet)
else
  echo 'FAIL .NET SDK not found; set DOTNET to the pinned SDK executable or add dotnet to PATH.' >&2
  exit 127
fi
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
trap 'rm -rf -- "$BUILD_ROOT"' EXIT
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

# A ContractTests check that fails throws, is caught by Program.cs, printed to
# stderr as "System.Exception: <name>" and reported only through ExitCode=1.
# It does not print a FAIL line. Grepping the text alone therefore reports green
# on a partial failure, so the exit status is authoritative and the counts guard
# against silently removed checks.
declare -A REQUIRED=(
  [default]=243 [m4-contracts]=502 [m4-threads]=57 [m4-reading]=34 [m4-environments]=76
)

run_check() {  # name, contract flag (empty = the default suite)
  local name=$1 flag=$2 out rc pass fail
  if [ -n "$flag" ]; then
    out=$("$DOTNET_BIN" run --project tests/ContractTests --no-build \
      "-p:FH_BUILD_ROOT=$BUILD_ROOT" -- "$flag" 2>&1)
    rc=$?
  else
    out=$("$DOTNET_BIN" run --project tests/ContractTests --no-build \
      "-p:FH_BUILD_ROOT=$BUILD_ROOT" 2>&1)
    rc=$?
  fi
  pass=$(grep -cE '^PASS' <<<"$out")
  fail=$(grep -cE '^(FAIL|Unhandled exception|System\.Exception)' <<<"$out")
  REQUIRED_COUNTS+=("$name=$pass")
  if [ "$rc" -ne 0 ] || [ "$fail" -ne 0 ] || [ "$pass" -eq 0 ]; then
    echo "FAIL $name exit=$rc pass=$pass fail=$fail"
    grep -E '^(FAIL|Unhandled exception|System\.Exception)' <<<"$out" | head -10
    return 1
  fi
  local floor=${REQUIRED[$name]:-0}
  if [ "$pass" -lt "$floor" ]; then
    echo "FAIL $name exit=$rc pass=$pass below reference count $floor"
    return 1
  fi
  echo "PASS $name $pass checks (reference $floor)"
}

rc=0
REQUIRED_COUNTS=()
run_check default "" || rc=1
run_check m4-contracts --m4-contracts || rc=1
run_check m4-threads   --m4-threads   || rc=1
run_check m4-reading   --m4-reading   || rc=1
run_check m4-environments --m4-environments || rc=1

# Static package guards: the shipped asset set must match what the package test
# demands, the launcher must pick the M4 surface, and every module the UI imports
# must be verified by the Windows package test.
for check in audit-package-drift.sh audit-desktop-package.sh; do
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
