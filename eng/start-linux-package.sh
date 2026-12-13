#!/usr/bin/env bash
# Linux parity equivalent of eng/start-package.ps1.
set -euo pipefail

SCRIPT_DIR=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
REPO_ROOT=$(cd -- "$SCRIPT_DIR/.." && pwd -P)

if [[ -d "$SCRIPT_DIR/desktop" && -d "$SCRIPT_DIR/../src/Desktop.Linux" ]]; then
  DESKTOP_LINUX_DIR="$SCRIPT_DIR/../src/Desktop.Linux"
elif [[ -d "$REPO_ROOT/src/Desktop.Linux" ]]; then
  DESKTOP_LINUX_DIR="$REPO_ROOT/src/Desktop.Linux"
else
  echo "FAIL cannot locate src/Desktop.Linux" >&2
  exit 1
fi

DEFAULT_STATE_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/frankenstein-harness/fixture"
STATE_DIR="$DEFAULT_STATE_DIR"
COORDINATOR_ONLY=0
WINDOW_SMOKE=0
SIGN_IN=""
START_COORDINATOR_DIR=""

while (($#)); do
  case "$1" in
    --state-dir)
      (($# >= 2)) || { echo "FAIL --state-dir requires a path" >&2; exit 2; }
      STATE_DIR=$2
      shift 2
      ;;
    --state-dir=*)
      STATE_DIR=${1#--state-dir=}
      shift
      ;;
    --coordinator-only)
      COORDINATOR_ONLY=1
      shift
      ;;
    --window-smoke)
      WINDOW_SMOKE=1
      shift
      ;;
    --sign-in)
      (($# >= 2)) || { echo "FAIL --sign-in requires enable|disable|status" >&2; exit 2; }
      SIGN_IN=$2
      shift 2
      ;;
    --sign-in=*)
      SIGN_IN=${1#--sign-in=}
      shift
      ;;
    --start-coordinator)
      (($# >= 2)) || { echo "FAIL --start-coordinator requires a state directory" >&2; exit 2; }
      START_COORDINATOR_DIR=$2
      shift 2
      ;;
    -h|--help)
      cat <<'EOF'
Usage: start-linux-package.sh [options]
  --state-dir <dir>            Coordinator state directory (default: $XDG_DATA_HOME/frankenstein-harness/fixture)
  --coordinator-only           Start Coordinator without launching the desktop shell
  --window-smoke               Run frankenstein-harness --m4-desktop --smoke-handshake
  --sign-in enable|disable|status  Manage XDG autostart .desktop entry
  --start-coordinator <dir>    Start Coordinator for sign-in autostart and wait for readiness
EOF
      exit 0
      ;;
    *)
      echo "FAIL unknown option: $1" >&2
      exit 2
      ;;
  esac
done

if [[ -n "$START_COORDINATOR_DIR" ]]; then
  exec node --input-type=module -e '
    import { pathToFileURL } from "node:url";
    const { startCoordinatorForSignIn } = await import(pathToFileURL(process.argv[1]).href);
    const code = await startCoordinatorForSignIn(process.argv[2], {
      baseDir: process.argv[3],
      repoRoot: process.argv[4],
    });
    process.exit(code);
  ' "$DESKTOP_LINUX_DIR/coordinator-launcher.mjs" "$START_COORDINATOR_DIR" "$DESKTOP_LINUX_DIR" "$REPO_ROOT"
fi

if [[ -n "$SIGN_IN" ]]; then
  case "$SIGN_IN" in
    enable|disable|status) ;;
    *)
      echo "FAIL --sign-in expects enable, disable, or status (got: $SIGN_IN)" >&2
      exit 2
      ;;
  esac

  if [[ -x "$SCRIPT_DIR/desktop/frankenstein-harness" ]]; then
    TARGET_EXEC="$SCRIPT_DIR/start-linux-package.sh"
  else
    TARGET_EXEC="$SCRIPT_DIR/start-linux-package.sh"
  fi

  exec node --input-type=module -e '
    import { pathToFileURL } from "node:url";
    const { manageAutostart } = await import(pathToFileURL(process.argv[1]).href);
    const result = manageAutostart({
      action: process.argv[2],
      execPath: process.argv[3],
      stateDir: process.argv[4],
    });
    console.log(result.enabled ? "enabled" : "disabled");
  ' "$DESKTOP_LINUX_DIR/autostart.mjs" "$SIGN_IN" "$TARGET_EXEC" "$STATE_DIR"
fi

mkdir -p -- "$STATE_DIR"
STATE_ABS=$(cd -- "$STATE_DIR" && pwd -P)

PIPE_NAME=$(node --input-type=module -e '
  import { pathToFileURL } from "node:url";
  const { computeLinuxSafePipeName } = await import(pathToFileURL(process.argv[1]).href);
  console.log(computeLinuxSafePipeName(process.argv[2]));
' "$DESKTOP_LINUX_DIR/pipe-naming.mjs" "$STATE_ABS")

LOCK_PATH="$STATE_ABS/coordinator.lock"
RUNNING=0
if [[ -f "$LOCK_PATH" ]] && command -v flock >/dev/null 2>&1; then
  if ! flock -n "$LOCK_PATH" true 2>/dev/null; then
    RUNNING=1
  fi
fi

if (( ! RUNNING )); then
  if [[ -x "$SCRIPT_DIR/coordinator/Coordinator" ]]; then
    nohup "$SCRIPT_DIR/coordinator/Coordinator" serve "$STATE_ABS" "$PIPE_NAME" >/dev/null 2>&1 &
  else
    source "$SCRIPT_DIR/resolve-dotnet.sh"
    resolve_pinned_dotnet "$REPO_ROOT" >/dev/null
    nohup "$DOTNET_BIN" run --project "$REPO_ROOT/src/Coordinator/Coordinator.csproj" --no-build -- \
      serve "$STATE_ABS" "$PIPE_NAME" >/dev/null 2>&1 &
  fi
fi

if (( COORDINATOR_ONLY )); then
  exit 0
fi

DESKTOP_ARGS=(--m4-desktop)
if (( WINDOW_SMOKE )); then
  DESKTOP_ARGS+=(--smoke-handshake)
fi
DESKTOP_ARGS+=("$PIPE_NAME")

if [[ -x "$SCRIPT_DIR/desktop/frankenstein-harness" ]]; then
  DESKTOP_CMD=("$SCRIPT_DIR/desktop/frankenstein-harness" "$SCRIPT_DIR/desktop/main.mjs")
elif [[ -x "$DESKTOP_LINUX_DIR/node_modules/.bin/electron" ]]; then
  ELECTRON_BIN="$DESKTOP_LINUX_DIR/node_modules/.bin/electron"
  SANDBOX_HELPER="$DESKTOP_LINUX_DIR/node_modules/electron/dist/chrome-sandbox"
  DESKTOP_CMD=("$ELECTRON_BIN")
  # Chromium aborts at startup when its setuid helper is not root-owned 4755.
  if [[ -f "$SANDBOX_HELPER" ]] && [[ ! -u "$SANDBOX_HELPER" ]]; then
    if [[ "${FH_ALLOW_NO_SANDBOX:-}" == "1" ]]; then
      echo "WARN Chromium sandbox helper is not setuid-root; running unsandboxed (FH_ALLOW_NO_SANDBOX=1)." >&2
      # Env var, not a CLI switch: a switch placed before the app path shifts argv
      # and the shell's own parser then rejects its arguments.
      export ELECTRON_DISABLE_SANDBOX=1
    else
      echo "FAIL the Chromium sandbox helper is not setuid-root, so Electron aborts at startup." >&2
      echo "     Fix one of:" >&2
      echo "       sudo chown root:root \"$SANDBOX_HELPER\" && sudo chmod 4755 \"$SANDBOX_HELPER\"" >&2
      echo "       install the packaged build, which sets that mode for you" >&2
      echo "       set FH_ALLOW_NO_SANDBOX=1 to run unsandboxed (development only)" >&2
      exit 1
    fi
  fi
  DESKTOP_CMD+=("$DESKTOP_LINUX_DIR/main.mjs")
else
  echo "FAIL Electron binary not found. Run: cd $DESKTOP_LINUX_DIR && npm ci" >&2
  exit 1
fi

LOG_DIR="${XDG_STATE_HOME:-$HOME/.local/state}/frankenstein-harness"
mkdir -p "$LOG_DIR"
LOG_FILE="$LOG_DIR/desktop.log"

if (( WINDOW_SMOKE )); then
  if ! timeout 30 "${DESKTOP_CMD[@]}" "${DESKTOP_ARGS[@]}"; then
    echo "FAIL M4 desktop window and bridge handshake (see $LOG_FILE)" >&2
    exit 1
  fi
  echo "PASS M4 desktop window and bridge handshake"
else
  nohup "${DESKTOP_CMD[@]}" "${DESKTOP_ARGS[@]}" >>"$LOG_FILE" 2>&1 &
fi
