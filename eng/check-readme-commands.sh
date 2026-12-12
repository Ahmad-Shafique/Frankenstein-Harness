#!/usr/bin/env bash
# Prove the README's legacy fixture CLI examples still start and inspect a run.
set -Eeuo pipefail

ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
cd "$ROOT"

if ! command -v python3 >/dev/null 2>&1; then
  echo 'FAIL readme command guard — Python 3 not found.' >&2
  exit 127
fi

INSTALL_SECTION=$(python3 - <<'PY'
from pathlib import Path
text = Path("README.md").read_text(encoding="utf-8")
start = text.find("## Install and try it")
if start < 0:
    raise SystemExit(1)
end = text.find("\n## ", start + 1)
print(text[start:end if end >= 0 else None])
PY
) || { echo 'FAIL readme command guard — README.md has no Install and try it section.' >&2; exit 1; }

DESKTOP_SECTION=${INSTALL_SECTION%%'### Legacy offline fixture'*}
if [[ "$DESKTOP_SECTION" == "$INSTALL_SECTION" ]] || grep -Fq '/goal' <<<"$DESKTOP_SECTION"; then
  echo 'FAIL readme command guard — README.md still advertises /goal in the desktop install path.' >&2
  exit 1
fi

required_commands=(
  'dotnet run --project src/Coordinator --no-build -- serve "$STATE_DIR" "$PIPE"'
  'dotnet run --project src/Coordinator --no-build -- send "$PIPE" "$GOAL_ID" "/goal README smoke"'
  'dotnet run --project src/Coordinator --no-build -- send "$PIPE" "$STATUS_ID" "/status"'
)
for command_text in "${required_commands[@]}"; do
  if ! grep -Fq "$command_text" README.md; then
    echo "FAIL readme command guard — README.md is missing runnable CLI example: $command_text" >&2
    exit 1
  fi
done

source "$ROOT/eng/resolve-dotnet.sh"
resolve_pinned_dotnet "$ROOT"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1

TEMP_BASE=${TMPDIR:-/tmp}
mkdir -p -- "$TEMP_BASE"
TEMP_DIR=$(mktemp -d "$TEMP_BASE/frankenstein-readme-command.XXXXXX")
STATE_DIR="$TEMP_DIR/state"
mkdir -p -- "$STATE_DIR"
BUILD_ROOT="$TEMP_DIR/build"
export FH_BUILD_ROOT="$BUILD_ROOT"
PIPE="fh-readme-$$-$RANDOM"
GOAL_ID=$(python3 -c 'import uuid; print(uuid.uuid4())')
STATUS_ID=$(python3 -c 'import uuid; print(uuid.uuid4())')
SERVER_PID=''
SERVER_KILL_MODE=''
TASKKILL_BIN=''
SERVER_LOG="$TEMP_DIR/coordinator.log"

cleanup() {
  local rc=$?
  trap - EXIT INT TERM
  if [[ -n "$SERVER_PID" ]]; then
    if [[ "$SERVER_KILL_MODE" == windows-tree ]]; then
      "$TASKKILL_BIN" //PID "$SERVER_PID" //T //F >/dev/null 2>&1 || true
    else
      kill -TERM -- "-$SERVER_PID" 2>/dev/null || true
      for _ in {1..30}; do
        if ! kill -0 -- "-$SERVER_PID" 2>/dev/null; then break; fi
        sleep 0.1
      done
      kill -KILL -- "-$SERVER_PID" 2>/dev/null || true
    fi
    wait "$SERVER_PID" 2>/dev/null || true
  fi
  rm -rf -- "$TEMP_DIR"
  exit "$rc"
}
trap cleanup EXIT INT TERM

# Build once into temporary output so the server and CLI clients cannot race on
# the same generated assemblies or write build products into the source tree.
if ! "$DOTNET_BIN" build src/Coordinator/Coordinator.csproj -m:1 -v q \
  -p:RestoreLockedMode=true -p:UseSharedCompilation=false \
  "-p:FH_BUILD_ROOT=$BUILD_ROOT"; then
  echo 'FAIL readme command guard — Coordinator build failed.' >&2
  exit 1
fi

# This is the documented serve command, with the temporary values substituted.
if command -v setsid >/dev/null 2>&1; then
  setsid "$DOTNET_BIN" run --project src/Coordinator --no-build -- serve "$STATE_DIR" "$PIPE" >"$SERVER_LOG" 2>&1 &
  SERVER_KILL_MODE=process-group
else
  if command -v taskkill.exe >/dev/null 2>&1; then
    TASKKILL_BIN=$(command -v taskkill.exe)
  elif command -v taskkill >/dev/null 2>&1; then
    TASKKILL_BIN=$(command -v taskkill)
  else
    echo 'FAIL readme command guard — need setsid or Windows taskkill for temporary Coordinator cleanup.' >&2
    exit 127
  fi
  "$DOTNET_BIN" run --project src/Coordinator --no-build -- serve "$STATE_DIR" "$PIPE" >"$SERVER_LOG" 2>&1 &
  SERVER_KILL_MODE=windows-tree
fi
SERVER_PID=$!

for _ in {1..100}; do
  [[ -f "$STATE_DIR/coordinator.lock" ]] && break
  if ! kill -0 "$SERVER_PID" 2>/dev/null; then break; fi
  sleep 0.1
done
if [[ ! -f "$STATE_DIR/coordinator.lock" ]] || ! kill -0 "$SERVER_PID" 2>/dev/null; then
  echo 'FAIL readme command guard — temporary Coordinator serve did not start.' >&2
  cat "$SERVER_LOG" >&2
  exit 1
fi
sleep 0.25

# These are the documented CLI commands, with fresh UUID and temporary values.
if ! "$DOTNET_BIN" run --project src/Coordinator --no-build -- send "$PIPE" "$GOAL_ID" "/goal README smoke" \
  >/dev/null 2>>"$SERVER_LOG"; then
  echo 'FAIL readme command guard — documented /goal CLI command failed.' >&2
  cat "$SERVER_LOG" >&2
  exit 1
fi

if ! status_reply=$("$DOTNET_BIN" run --project src/Coordinator --no-build -- send "$PIPE" "$STATUS_ID" "/status" 2>>"$SERVER_LOG"); then
  echo 'FAIL readme command guard — documented /status CLI command failed.' >&2
  cat "$SERVER_LOG" >&2
  exit 1
fi

if ! python3 - "$status_reply" <<'PY'
import json
import sys

raw = sys.argv[1]
reply = None
for line in reversed(raw.splitlines()):
    try:
        candidate = json.loads(line)
    except json.JSONDecodeError:
        continue
    if isinstance(candidate, dict) and ("Message" in candidate or "message" in candidate):
        reply = candidate
        break
if reply is None:
    print("FAIL readme command guard — /status did not return a Coordinator reply.", file=sys.stderr)
    raise SystemExit(1)
message = reply.get("Message", reply.get("message", ""))
run = reply.get("Run", reply.get("run"))
if message == "No fixture run." or run is None:
    print(f"FAIL readme command guard — /status reported {message or 'no fixture run'}.", file=sys.stderr)
    raise SystemExit(1)
PY
then
  exit 1
fi

echo 'SUMMARY readme-commands=PASS serve=temporary goal=fixture-run status=fixture-run cleanup=PASS'
