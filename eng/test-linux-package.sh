#!/usr/bin/env bash
# Relocated clean-temp smoke test for the portable Linux Frankenstein Harness package.
set -euo pipefail

ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)
ARCHIVE=""

while (($#)); do
  case "$1" in
    --archive)
      (($# >= 2)) || { echo 'FAIL --archive requires a file path.' >&2; exit 2; }
      ARCHIVE=$2
      shift 2
      ;;
    -h|--help)
      cat <<'EOF'
Usage: test-linux-package.sh --archive <FrankensteinHarness-*-linux-x64.tar.gz>
EOF
      exit 0
      ;;
    *)
      echo "FAIL unknown option: $1" >&2
      exit 2
      ;;
  esac
done

if [[ -z "$ARCHIVE" ]]; then
  ARCHIVE=$(find "$ROOT/artifacts/evidence/LINUX-APP" -maxdepth 2 -type f -name 'FrankensteinHarness-*-linux-x64.tar.gz' 2>/dev/null | sort | tail -n 1 || true)
fi
[[ -n "$ARCHIVE" && -f "$ARCHIVE" ]] || { echo 'FAIL --archive not provided or file does not exist.' >&2; exit 2; }
ARCHIVE=$(cd -- "$(dirname -- "$ARCHIVE")" && pwd -P)/$(basename -- "$ARCHIVE")

if command -v python3 >/dev/null 2>&1; then PYTHON_BIN=python3
elif command -v python >/dev/null 2>&1; then PYTHON_BIN=python
else echo 'FAIL Python 3 not found.' >&2; exit 127
fi
command -v node >/dev/null 2>&1 || { echo 'FAIL node not found.' >&2; exit 127; }

WORK_DIR=$(mktemp -d /tmp/fh-linux-smoke.XXXXXX)
EXTRACT_DIR="$WORK_DIR/pkg"
TEMP_STATE="$WORK_DIR/state"
TEMP_XDG_CONFIG="$WORK_DIR/xdg-config"
TEMP_XDG_DATA="$WORK_DIR/xdg-data"
TEMP_XDG_STATE="$WORK_DIR/xdg-state"
mkdir -p -- "$EXTRACT_DIR" "$TEMP_STATE" "$TEMP_XDG_CONFIG" "$TEMP_XDG_DATA" "$TEMP_XDG_STATE"

export XDG_CONFIG_HOME="$TEMP_XDG_CONFIG"
export XDG_DATA_HOME="$TEMP_XDG_DATA"
export XDG_STATE_HOME="$TEMP_XDG_STATE"

if [[ -z "${DOTNET_ROOT:-}" ]]; then
  for candidate in "$HOME/.dotnet" "/usr/share/dotnet" "/usr/lib/dotnet"; do
    if compgen -G "$candidate/shared/Microsoft.NETCore.App/9.*" >/dev/null 2>&1; then
      export DOTNET_ROOT="$candidate"
      break
    fi
  done
fi

SOCKET_PATH=""
cleanup() {
  local rc=$?
  if command -v pgrep >/dev/null 2>&1; then
    local pids
    pids=$(pgrep -f "$EXTRACT_DIR/coordinator/Coordinator serve $TEMP_STATE" || true)
    if [[ -n "$pids" ]]; then
      kill $pids 2>/dev/null || true
      sleep 0.5
      kill -9 $pids 2>/dev/null || true
    fi
  fi
  if [[ -n "$SOCKET_PATH" && -S "$SOCKET_PATH" ]]; then
    rm -f -- "$SOCKET_PATH"
  fi
  rm -rf -- "$WORK_DIR"
  exit "$rc"
}
trap cleanup EXIT

echo "1. Verify archive contract and manifest hashes"
"$PYTHON_BIN" -B "$ROOT/eng/package/package.py" verify-linux \
  --archive "$ARCHIVE" --source-ui "$ROOT/integrations/t3/desktop-ui"

echo "2. Extract archive into clean temp directory: $EXTRACT_DIR"
tar -xzf "$ARCHIVE" -C "$EXTRACT_DIR"

"$PYTHON_BIN" -B "$ROOT/eng/package/package.py" verify-ui \
  --directory "$EXTRACT_DIR/desktop/integrations/t3/desktop-ui" \
  --source-ui "$ROOT/integrations/t3/desktop-ui"

PIPE_INFO=$(node --input-type=module -e '
  import { pathToFileURL } from "node:url";
  const { computeLinuxSafePipeName, getLinuxSocketPath } = await import(pathToFileURL(process.argv[1]).href);
  const pipe = computeLinuxSafePipeName(process.argv[2]);
  const sock = getLinuxSocketPath(pipe);
  console.log(pipe + "|" + sock);
' "$EXTRACT_DIR/desktop/pipe-naming.mjs" "$TEMP_STATE")
PIPE_NAME=${PIPE_INFO%%|*}
SOCKET_PATH=${PIPE_INFO#*|}

echo "3. Start Coordinator via relocated start-harness.sh --coordinator-only"
"$EXTRACT_DIR/start-harness.sh" --state-dir "$TEMP_STATE" --coordinator-only

STATUS_JSON=""
for _ in $(seq 1 100); do
  if STATUS_JSON=$("$EXTRACT_DIR/coordinator/Coordinator" send "$PIPE_NAME" 00000000-0000-0000-0000-000000000001 /status 2>/dev/null); then
    if [[ -n "$STATUS_JSON" ]]; then
      break
    fi
  fi
  sleep 0.15
done
if [[ -z "$STATUS_JSON" ]]; then
  echo "FAIL Coordinator /status did not respond on $SOCKET_PATH" >&2
  exit 1
fi
echo "PASS Coordinator /status responded over Unix socket ($SOCKET_PATH): ${STATUS_JSON:0:120}"

echo "4. Verify second --coordinator-only invocation does not spawn duplicate Coordinator"
"$EXTRACT_DIR/start-harness.sh" --state-dir "$TEMP_STATE" --coordinator-only
sleep 0.5
COORD_COUNT=$(pgrep -fc "$EXTRACT_DIR/coordinator/Coordinator serve $TEMP_STATE" || true)
if [[ "$COORD_COUNT" -ne 1 ]]; then
  echo "FAIL expected exactly 1 Coordinator process, found $COORD_COUNT" >&2
  exit 1
fi
echo "PASS single Coordinator instance enforced via coordinator.lock (count=$COORD_COUNT)"

echo "5. Test --sign-in enable / status / foreign conflict / disable in temp XDG_CONFIG_HOME"
OUT_ENABLE=$("$EXTRACT_DIR/start-harness.sh" --state-dir "$TEMP_STATE" --sign-in enable)
[[ "$OUT_ENABLE" == "enabled" ]] || { echo "FAIL --sign-in enable output: $OUT_ENABLE" >&2; exit 1; }
DESKTOP_FILE="$TEMP_XDG_CONFIG/autostart/frankenstein-harness-coordinator.desktop"
[[ -f "$DESKTOP_FILE" ]] || { echo "FAIL autostart .desktop file not created: $DESKTOP_FILE" >&2; exit 1; }

OUT_STATUS=$("$EXTRACT_DIR/start-harness.sh" --state-dir "$TEMP_STATE" --sign-in status)
[[ "$OUT_STATUS" == "enabled" ]] || { echo "FAIL --sign-in status output: $OUT_STATUS" >&2; exit 1; }

cp "$DESKTOP_FILE" "$WORK_DIR/saved.desktop"
sed 's|^Exec=.*|Exec=/tmp/foreign-app --start-coordinator /tmp/other|' "$WORK_DIR/saved.desktop" > "$DESKTOP_FILE"
if "$EXTRACT_DIR/start-harness.sh" --state-dir "$TEMP_STATE" --sign-in enable >/dev/null 2>&1; then
  echo "FAIL --sign-in enable overwrote a foreign autostart entry" >&2
  exit 1
fi
grep -q '^Exec=/tmp/foreign-app ' "$DESKTOP_FILE" || { echo "FAIL foreign autostart entry was modified" >&2; exit 1; }

mv "$WORK_DIR/saved.desktop" "$DESKTOP_FILE"
OUT_DISABLE=$("$EXTRACT_DIR/start-harness.sh" --state-dir "$TEMP_STATE" --sign-in disable)
[[ "$OUT_DISABLE" == "disabled" ]] || { echo "FAIL --sign-in disable output: $OUT_DISABLE" >&2; exit 1; }
[[ ! -e "$DESKTOP_FILE" ]] || { echo "FAIL autostart .desktop file still exists after disable" >&2; exit 1; }
echo "PASS --sign-in enable/status/foreign-conflict/disable"

echo "6. Desktop / LinuxHost smoke"
if [[ -n "${DISPLAY:-}" ]]; then
  ELECTRON_DISABLE_SANDBOX=1 "$EXTRACT_DIR/start-harness.sh" --state-dir "$TEMP_STATE" --window-smoke
  echo "PASS Electron window smoke under DISPLAY=$DISPLAY"
else
  node --input-type=module -e '
    import { spawn } from "node:child_process";
    const bin = process.argv[1];
    const pipe = process.argv[2];
    const uiDir = process.argv[3];
    const child = spawn(bin, ["--pipe", pipe, "--ui-dir", uiDir, "--demo", "--smoke-handshake"], {
      stdio: ["ignore", "pipe", "pipe"],
    });
    let out = "";
    let err = "";
    const timer = setTimeout(() => {
      child.kill("SIGKILL");
      console.error("FAIL LinuxHost READY timeout. stderr=" + err);
      process.exit(1);
    }, 15000);
    child.stdout.setEncoding("utf8");
    child.stdout.on("data", (chunk) => {
      out += chunk;
      for (const line of out.split(/\r?\n/)) {
        if (/^READY url=\S+ token=\S+$/.test(line.trim())) {
          clearTimeout(timer);
          console.log("PASS relocated LinuxHost smoke: " + line.trim());
          child.kill("SIGTERM");
          process.exit(0);
        }
      }
    });
    child.stderr.setEncoding("utf8");
    child.stderr.on("data", (c) => { err += c; });
    child.once("exit", (code) => {
      clearTimeout(timer);
      console.error("FAIL LinuxHost exited before READY (code=" + code + "): " + err);
      process.exit(1);
    });
  ' "$EXTRACT_DIR/linux-host/LinuxHost" "$PIPE_NAME" "$EXTRACT_DIR/desktop/integrations/t3/desktop-ui"
  echo "PENDING-XVFB: Electron BrowserWindow smoke skipped (no DISPLAY)"
fi

echo "7. Cleanly stop relocated Coordinator and verify zero leftovers"
COORD_PIDS=$(pgrep -f "$EXTRACT_DIR/coordinator/Coordinator serve $TEMP_STATE" || true)
if [[ -n "$COORD_PIDS" ]]; then
  kill $COORD_PIDS
  for _ in $(seq 1 30); do
    if ! pgrep -f "$EXTRACT_DIR/coordinator/Coordinator serve $TEMP_STATE" >/dev/null 2>&1; then
      break
    fi
    sleep 0.2
  done
fi
if pgrep -f "$EXTRACT_DIR/coordinator/Coordinator serve $TEMP_STATE" >/dev/null 2>&1; then
  echo "FAIL Coordinator process did not exit cleanly" >&2
  exit 1
fi
rm -f -- "$SOCKET_PATH"
echo "PASS relocated Coordinator stopped with zero leftover processes or socket"
echo "SUMMARY linux-package-smoke=PASS"
