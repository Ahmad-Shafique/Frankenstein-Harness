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

PACKAGE_RUNTIME=$("$PYTHON_BIN" - "$ARCHIVE" <<'PY'
import json
import sys
import tarfile

with tarfile.open(sys.argv[1], "r:gz") as archive:
    manifest = json.load(archive.extractfile("package.json"))
print(manifest["runtime"])
PY
)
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
  --archive "$ARCHIVE" --source-ui "$ROOT/integrations/t3/desktop-ui" --runtime "$PACKAGE_RUNTIME"

echo "2. Extract archive into clean temp directory: $EXTRACT_DIR"
tar -xzf "$ARCHIVE" -C "$EXTRACT_DIR"

"$PYTHON_BIN" -B "$ROOT/eng/package/package.py" verify-ui \
  --directory "$EXTRACT_DIR/desktop/integrations/t3/desktop-ui" \
  --source-ui "$ROOT/integrations/t3/desktop-ui"

ELECTRON_BIN="$EXTRACT_DIR/desktop/frankenstein-harness"
[[ -x "$ELECTRON_BIN" ]] || { echo "FAIL bundled Electron is missing: $ELECTRON_BIN" >&2; exit 1; }
PIPE_INFO=$(ELECTRON_RUN_AS_NODE=1 "$ELECTRON_BIN" --input-type=module -e '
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
  JS_RUNNER="$WORK_DIR/linux-headless-handshake.mjs"
  cat > "$JS_RUNNER" <<'NODE'
import { spawn } from "node:child_process";
import net from "node:net";
import { randomBytes, randomUUID } from "node:crypto";
import { setTimeout as delay } from "node:timers/promises";

const [hostBinary, pipeName, uiDirectory] = process.argv.slice(2);
const host = spawn(hostBinary, ["--pipe", pipeName, "--ui-dir", uiDirectory], {
  stdio: ["ignore", "pipe", "pipe"],
});
let hostOutput = "";
let hostError = "";
host.stdout.setEncoding("utf8");
host.stderr.setEncoding("utf8");
host.stdout.on("data", (chunk) => { hostOutput += chunk; });
host.stderr.on("data", (chunk) => { hostError += chunk; });
let socket;

const timeout = (label, milliseconds) => delay(milliseconds).then(() => {
  throw new Error(label + " timed out");
});

async function waitReady() {
  for (let attempt = 0; attempt < 150; attempt += 1) {
    const match = hostOutput.match(/^READY url=(\S+) token=(\S+)$/m);
    if (match) return { url: match[1], token: match[2] };
    if (host.exitCode !== null) throw new Error("LinuxHost exited before READY (" + host.exitCode + "): " + hostError);
    await delay(100);
  }
  throw new Error("LinuxHost READY timed out: " + hostError);
}

function websocketFrame(value) {
  const payload = Buffer.from(JSON.stringify(value));
  const mask = randomBytes(4);
  let header;
  if (payload.length < 126) {
    header = Buffer.from([0x81, 0x80 | payload.length]);
  } else if (payload.length <= 0xffff) {
    header = Buffer.alloc(4);
    header[0] = 0x81;
    header[1] = 0x80 | 126;
    header.writeUInt16BE(payload.length, 2);
  } else {
    header = Buffer.alloc(10);
    header[0] = 0x81;
    header[1] = 0x80 | 127;
    header.writeBigUInt64BE(BigInt(payload.length), 2);
  }
  const masked = Buffer.from(payload);
  for (let index = 0; index < masked.length; index += 1) masked[index] ^= mask[index % 4];
  return Buffer.concat([header, mask, masked]);
}

async function connectWebSocket(url, cookie, origin) {
  const endpoint = new URL("/__m4_ws", url);
  const key = randomBytes(16).toString("base64");
  let buffer = Buffer.alloc(0);
  let upgraded = false;
  const messages = [];
  const waiters = [];
  let upgradeResolve;
  let upgradeReject;
  const upgradedPromise = new Promise((resolve, reject) => {
    upgradeResolve = resolve;
    upgradeReject = reject;
  });
  socket = net.createConnection(Number(endpoint.port), endpoint.hostname);
  socket.on("error", (error) => { if (!upgraded) upgradeReject(error); });
  socket.on("connect", () => {
    socket.write(
      "GET /__m4_ws HTTP/1.1\r\nHost: " + endpoint.host + "\r\n" +
      "Origin: " + origin + "\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
      "Sec-WebSocket-Version: 13\r\nSec-WebSocket-Key: " + key + "\r\n" +
      "Cookie: " + cookie + "\r\n\r\n",
    );
  });
  const deliver = (message) => {
    const waiterIndex = waiters.findIndex((waiter) => waiter.predicate(message));
    if (waiterIndex >= 0) waiters.splice(waiterIndex, 1)[0].resolve(message);
    else messages.push(message);
  };
  socket.on("data", (chunk) => {
    buffer = Buffer.concat([buffer, chunk]);
    if (!upgraded) {
      const end = buffer.indexOf("\r\n\r\n");
      if (end < 0) return;
      const headers = buffer.subarray(0, end).toString("ascii");
      buffer = buffer.subarray(end + 4);
      if (!/^HTTP\/1\.1 101\b/.test(headers)) {
        upgradeReject(new Error("WebSocket upgrade rejected: " + headers.split("\r\n")[0]));
        return;
      }
      upgraded = true;
      upgradeResolve();
    }
    while (buffer.length >= 2) {
      const first = buffer[0];
      const second = buffer[1];
      const opcode = first & 0x0f;
      const masked = (second & 0x80) !== 0;
      let length = second & 0x7f;
      let cursor = 2;
      if (length === 126) {
        if (buffer.length < cursor + 2) return;
        length = buffer.readUInt16BE(cursor);
        cursor += 2;
      } else if (length === 127) {
        if (buffer.length < cursor + 8) return;
        const longLength = buffer.readBigUInt64BE(cursor);
        if (longLength > 1024n * 1024n) {
          upgradeReject(new Error("WebSocket frame exceeds 1 MiB"));
          socket.destroy();
          return;
        }
        length = Number(longLength);
        cursor += 8;
      }
      let mask;
      if (masked) {
        if (buffer.length < cursor + 4) return;
        mask = buffer.subarray(cursor, cursor + 4);
        cursor += 4;
      }
      if (buffer.length < cursor + length) return;
      const payload = Buffer.from(buffer.subarray(cursor, cursor + length));
      buffer = buffer.subarray(cursor + length);
      if (masked && mask) {
        for (let index = 0; index < payload.length; index += 1) payload[index] ^= mask[index % 4];
      }
      if (opcode === 1) deliver(JSON.parse(payload.toString("utf8")));
      else if (opcode === 8) socket.end();
    }
  });
  await Promise.race([upgradedPromise, timeout("WebSocket upgrade", 5000)]);
  return {
    send(value) { socket.write(websocketFrame(value)); },
    waitFor(predicate, label) {
      const index = messages.findIndex(predicate);
      if (index >= 0) return Promise.resolve(messages.splice(index, 1)[0]);
      return Promise.race([
        new Promise((resolve) => waiters.push({ predicate, resolve })),
        timeout(label, 7000),
      ]);
    },
  };
}

async function main() {
  try {
    const ready = await waitReady();
    const origin = new URL(ready.url).origin;
    const auth = await fetch(origin + "/__m4_auth", {
      method: "POST",
      headers: { Authorization: "Bearer " + ready.token, Origin: origin },
    });
    if (auth.status !== 200) throw new Error("/__m4_auth returned " + auth.status);
    const setCookie = auth.headers.get("set-cookie");
    if (!setCookie) throw new Error("/__m4_auth did not issue a session cookie");
    const cookie = setCookie.split(";", 1)[0];
    console.log("PASS POST /__m4_auth status=200 (session cookie issued)");

    const bridge = await connectWebSocket(ready.url, cookie, origin);
    bridge.send({ type: "hello" });
    const hello = await bridge.waitFor((message) => message.type === "hello-ack", "hello-ack");
    if (hello.echoMode !== "coordinator") throw new Error("hello-ack echoMode=" + hello.echoMode);
    console.log("PASS /__m4_ws hello-ack echoMode=" + hello.echoMode);

    const requestId = randomUUID();
    bridge.send({
      type: "m4.list",
      operation: "thread.list",
      requestId,
      bridgeSession: hello.bridgeSession,
      sentAt: Date.now(),
    });
    const reply = await bridge.waitFor(
      (message) => message.type === "m4-ack" || message.type === "error-ack",
      "m4.list acknowledgement",
    );
    if (reply.type !== "m4-ack") throw new Error("m4.list bridge error: " + JSON.stringify(reply));
    if (reply.requestId !== requestId) throw new Error("m4.list request id mismatch: " + JSON.stringify(reply));
    if (reply.result?.success !== true || reply.result?.status !== "ok") {
      throw new Error("m4.list failed: " + JSON.stringify(reply.result));
    }
    console.log("PASS m4.list result=" + JSON.stringify(reply.result));
  } finally {
    if (socket) socket.destroy();
    if (host.exitCode === null) {
      host.kill("SIGTERM");
      await Promise.race([
        new Promise((resolve) => host.once("exit", resolve)),
        delay(1500).then(() => host.kill("SIGKILL")),
      ]);
    }
  }
}

main().catch((error) => {
  console.error("FAIL relocated LinuxHost handshake: " + error.message);
  process.exitCode = 1;
});
NODE
  ELECTRON_RUN_AS_NODE=1 "$ELECTRON_BIN" "$JS_RUNNER" \
    "$EXTRACT_DIR/linux-host/LinuxHost" "$PIPE_NAME" "$EXTRACT_DIR/desktop/integrations/t3/desktop-ui"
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
