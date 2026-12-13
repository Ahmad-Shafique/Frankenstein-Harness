#!/usr/bin/env bash
# Produce deterministic Linux packages (.tar.gz, optional .deb / .AppImage) for Frankenstein Harness.
set -euo pipefail

ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)
cd "$ROOT"

EVIDENCE=""
ALLOW_DIRTY=0
SELF_CONTAINED=1
BUILD_DEB=0
BUILD_APPIMAGE=0

while (($#)); do
  case "$1" in
    --evidence-dir)
      (($# >= 2)) || { echo 'FAIL --evidence-dir requires a directory.' >&2; exit 2; }
      EVIDENCE=$2
      shift 2
      ;;
    --allow-dirty)
      ALLOW_DIRTY=1
      shift
      ;;
    --self-contained)
      SELF_CONTAINED=1
      shift
      ;;
    --framework-dependent)
      SELF_CONTAINED=0
      shift
      ;;
    --deb)
      BUILD_DEB=1
      shift
      ;;
    --appimage)
      BUILD_APPIMAGE=1
      shift
      ;;
    -h|--help)
      cat <<'EOF'
Usage: package-linux-app.sh [options]
  --evidence-dir <dir>   Output directory (default: artifacts/evidence/LINUX-APP/<short-sha>)
  --allow-dirty          Allow packaging from a dirty Git working tree
  --self-contained       Publish .NET components as self-contained for linux-x64 (default)
  --framework-dependent  Publish against the installed .NET 9 Runtime
  --deb                  Also build a Debian .deb package (requires dpkg-deb)
  --appimage             Also build an AppImage (requires appimagetool)
EOF
      exit 0
      ;;
    *)
      echo "FAIL unknown option: $1" >&2
      exit 2
      ;;
  esac
done

source "$ROOT/eng/resolve-dotnet.sh"
resolve_pinned_dotnet "$ROOT" >/dev/null

if [[ -n "${PYTHON:-}" ]]; then
  if [[ -f "$PYTHON" && -x "$PYTHON" ]]; then PYTHON_BIN=$PYTHON; PYTHON_PREFIX=()
  elif command -v "$PYTHON" >/dev/null 2>&1; then PYTHON_BIN=$(command -v "$PYTHON"); PYTHON_PREFIX=()
  else echo "FAIL PYTHON override is not executable or on PATH: $PYTHON" >&2; exit 127
  fi
elif command -v python3 >/dev/null 2>&1; then PYTHON_BIN=$(command -v python3); PYTHON_PREFIX=()
elif command -v python >/dev/null 2>&1; then PYTHON_BIN=$(command -v python); PYTHON_PREFIX=()
else echo 'FAIL Python 3 not found; install Python or set PYTHON.' >&2; exit 127
fi

command -v node >/dev/null 2>&1 || { echo 'FAIL node not found on PATH.' >&2; exit 127; }
command -v npm >/dev/null 2>&1 || { echo 'FAIL npm not found on PATH.' >&2; exit 127; }

if (( BUILD_DEB )); then
  command -v dpkg-deb >/dev/null 2>&1 || { echo 'FAIL --deb requested but dpkg-deb was not found on PATH.' >&2; exit 1; }
fi

if (( BUILD_APPIMAGE )); then
  if ! command -v appimagetool >/dev/null 2>&1; then
    echo 'FAIL --appimage requested but appimagetool was not found on PATH; cannot build AppImage.' >&2
    exit 1
  fi
fi

if [[ -n "${EVIDENCE:-}" ]]; then
  mkdir -p -- "$EVIDENCE"
else
  EVIDENCE="$ROOT/artifacts/evidence/LINUX-APP/$(git rev-parse --short HEAD)"
  mkdir -p -- "$EVIDENCE"
fi
EVIDENCE=$(cd -- "$EVIDENCE" && pwd -P)
case "$EVIDENCE" in
  "$ROOT"|"$ROOT"/*)
    relative=${EVIDENCE#"$ROOT"/}
    if [[ "$relative" != artifacts/* ]] || ! git check-ignore -q -- "$relative"; then
      echo "FAIL evidence output overlaps tracked source: $EVIDENCE" >&2
      exit 2
    fi
    ;;
esac

SOURCE=$(git rev-parse --verify HEAD 2>/dev/null) || { echo 'FAIL cannot determine package source revision.' >&2; exit 2; }
STATUS=$(git status --porcelain --untracked-files=all)
DIRTY=0
if [[ -n "$STATUS" ]]; then
  if (( ! ALLOW_DIRTY )); then
    echo 'FAIL build the release package from a clean checkout; use --allow-dirty for a local development candidate.' >&2
    printf '%s\n' "$STATUS" | head -10 >&2
    exit 2
  fi
  DIRTY=1
fi

lock_hashes() {
  find src tests -type f \( -name 'packages*.lock.json' -o -name 'package-lock.json' \) -print0 \
    | sort -z | xargs -0 -r sha256sum
}
LOCK_HASHES_BEFORE=$(lock_hashes)

VERSION=$("$PYTHON_BIN" "${PYTHON_PREFIX[@]}" -c \
  'import xml.etree.ElementTree as ET; print(ET.parse("Directory.Build.props").findtext("./PropertyGroup/Version") or "")')
[[ -n "$VERSION" ]] || { echo 'FAIL cannot read Directory.Build.props Version.' >&2; exit 1; }
[[ -f "$ROOT/docs/PORTABLE-LINUX.md" ]] || { echo 'FAIL missing docs/PORTABLE-LINUX.md.' >&2; exit 1; }

STAGE=$(mktemp -d "$EVIDENCE/stage.XXXXXX")
trap 'rm -rf -- "$STAGE"' EXIT

SC_VALUE=false
RUNTIME_LABEL=".NET 9 Runtime (linux-x64) + Electron"
if (( SELF_CONTAINED )); then
  SC_VALUE=true
  RUNTIME_LABEL=".NET 9 Self-Contained (linux-x64) + Electron"
fi

mkdir -p -- "$EVIDENCE/build"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1

for component in Coordinator:coordinator LinuxHost:linux-host; do
  name=${component%%:*}
  folder=${component##*:}
  echo "restore framework dependencies for $name"
  if ! "$DOTNET_BIN" restore "src/$name" \
      -p:RestoreLockedMode=true \
      "-p:FH_BUILD_ROOT=$EVIDENCE/build" >"$EVIDENCE/restore-framework-$folder.log" 2>&1; then
    echo "FAIL framework restore failed for $name (see $EVIDENCE/restore-framework-$folder.log)" >&2
    tail -30 "$EVIDENCE/restore-framework-$folder.log" >&2
    exit 1
  fi
  echo "restore $name for linux-x64"
  if ! "$DOTNET_BIN" restore "src/$name" -r linux-x64 \
      -p:RestoreLockedMode=true \
      -p:RuntimeIdentifier=linux-x64 \
      -p:RestoreRecursive=false \
      "-p:FH_BUILD_ROOT=$EVIDENCE/build" >"$EVIDENCE/restore-$folder.log" 2>&1; then
    echo "FAIL restore failed for $name (see $EVIDENCE/restore-$folder.log)" >&2
    tail -30 "$EVIDENCE/restore-$folder.log" >&2
    exit 1
  fi
  echo "publish $name -> $folder"
  if ! "$DOTNET_BIN" publish "src/$name" -c Release -r linux-x64 \
      --self-contained "$SC_VALUE" --no-restore -m:1 \
      -p:UseSharedCompilation=false -p:ContinuousIntegrationBuild=true -p:Deterministic=true \
      "-p:PathMap=$EVIDENCE/build=/_/build" \
      "-p:FH_BUILD_ROOT=$EVIDENCE/build" -o "$STAGE/$folder" >"$EVIDENCE/publish-$folder.log" 2>&1; then
    echo "FAIL publish failed for $name (see $EVIDENCE/publish-$folder.log)" >&2
    tail -30 "$EVIDENCE/publish-$folder.log" >&2
    exit 1
  fi
  [[ -x "$STAGE/$folder/$name" ]] || { echo "FAIL Linux executable missing or not executable: $folder/$name" >&2; exit 1; }
done

# Ship the T3-derived Codex driver as JavaScript so an installed target needs no Node.js.
CODEX_SOURCE="$ROOT/integrations/t3/drivers/codex"
CODEX_STAGE="$STAGE/drivers/codex"
mkdir -p -- "$CODEX_STAGE"
cp "$CODEX_SOURCE/"*.mjs "$CODEX_SOURCE/package.json" "$CODEX_STAGE/"
node --input-type=module - "$CODEX_SOURCE" "$CODEX_STAGE" <<'NODE'
import { readdir, readFile, writeFile } from "node:fs/promises";
import { join } from "node:path";
import { stripTypeScriptTypes } from "node:module";

const [source, destination] = process.argv.slice(2);
const sourceNames = (await readdir(source)).filter((name) => name.endsWith(".ts")).sort();
const rewriteTypeScriptImports = (text) => text.replace(
  /(["'])(\.{1,2}\/[^"']+)\.ts\1/g,
  "$1$2.mjs$1",
);
for (const name of sourceNames) {
  const contents = stripTypeScriptTypes(await readFile(join(source, name), "utf8"), { mode: "strip" });
  await writeFile(join(destination, name.slice(0, -3) + ".mjs"), rewriteTypeScriptImports(contents), "utf8");
}
for (const name of (await readdir(destination)).filter((entry) => entry.endsWith(".mjs"))) {
  const path = join(destination, name);
  const contents = await readFile(path, "utf8");
  await writeFile(path, rewriteTypeScriptImports(contents), "utf8");
}
NODE
if rg -n '\\.ts["\047]' "$CODEX_STAGE"/*.mjs >/dev/null 2>&1; then
  echo 'FAIL staged Codex driver still imports a TypeScript file.' >&2
  exit 1
fi
echo "PASS staged plain JavaScript Codex drivers ($(find "$CODEX_STAGE" -maxdepth 1 -type f -name '*.mjs' | wc -l | tr -d ' ') modules)"

# Stage Desktop.Linux + Electron runtime
DESKTOP_STAGE="$STAGE/desktop"
mkdir -p -- "$DESKTOP_STAGE"

if [[ -d "$ROOT/src/Desktop.Linux/node_modules/electron/dist" ]]; then
  ELECTRON_DIST="$ROOT/src/Desktop.Linux/node_modules/electron/dist"
else
  NPM_STAGE="$EVIDENCE/desktop-npm"
  mkdir -p -- "$NPM_STAGE"
  cp "$ROOT/src/Desktop.Linux/package.json" "$ROOT/src/Desktop.Linux/package-lock.json" "$NPM_STAGE/"
  echo "install Desktop.Linux Electron runtime in isolated build dir"
  if ! npm --prefix "$NPM_STAGE" ci --prefer-offline --no-audit --no-fund >"$EVIDENCE/npm-ci.log" 2>&1; then
    echo "FAIL npm ci failed for Desktop.Linux (see $EVIDENCE/npm-ci.log)" >&2
    tail -30 "$EVIDENCE/npm-ci.log" >&2
    exit 1
  fi
  ELECTRON_DIST="$NPM_STAGE/node_modules/electron/dist"
  if [[ ! -x "$ELECTRON_DIST/electron" ]]; then
    ELECTRON_VER=$("$PYTHON_BIN" "${PYTHON_PREFIX[@]}" -c \
      'import json; print(json.load(open("'"$NPM_STAGE/node_modules/electron/package.json"'"))["version"])')
    ELECTRON_CACHE="${electron_config_cache:-$HOME/.cache/electron}"
    ELECTRON_ZIP=$(find "$ELECTRON_CACHE" -type f -name "electron-v${ELECTRON_VER}-linux-x64.zip" 2>/dev/null | head -n 1 || true)
    if [[ -n "$ELECTRON_ZIP" && -f "$ELECTRON_ZIP" ]]; then
      mkdir -p -- "$ELECTRON_DIST"
      unzip -q -o "$ELECTRON_ZIP" -d "$ELECTRON_DIST"
    fi
  fi
fi

[[ -x "$ELECTRON_DIST/electron" ]] || { echo "FAIL Electron binary missing in $ELECTRON_DIST" >&2; exit 1; }
cp -a "$ELECTRON_DIST/." "$DESKTOP_STAGE/"
mv "$DESKTOP_STAGE/electron" "$DESKTOP_STAGE/frankenstein-harness"
chmod 0755 "$DESKTOP_STAGE/frankenstein-harness"

cp "$ROOT/src/Desktop.Linux/"*.mjs "$ROOT/src/Desktop.Linux/preload.cjs" "$ROOT/src/Desktop.Linux/package.json" "$DESKTOP_STAGE/"
mkdir -p -- "$DESKTOP_STAGE/assets"
cp -a "$ROOT/src/Desktop.Linux/assets/." "$DESKTOP_STAGE/assets/"

# Stage bundled desktop-ui and verify exact match with source
UI_STAGE="$DESKTOP_STAGE/integrations/t3/desktop-ui"
mkdir -p -- "$UI_STAGE"
cp "$ROOT/integrations/t3/desktop-ui/index.html" "$UI_STAGE/"
for subdir in styles js fixtures; do
  cp -a "$ROOT/integrations/t3/desktop-ui/$subdir" "$UI_STAGE/$subdir"
done

"$PYTHON_BIN" "${PYTHON_PREFIX[@]}" eng/package/package.py verify-ui \
  --directory "$UI_STAGE" --source-ui "$ROOT/integrations/t3/desktop-ui"

# Generate portable start-harness.sh for the packaged layout
cat > "$STAGE/start-harness.sh" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
DESKTOP_DIR="$SCRIPT_DIR/desktop"

if [[ -z "${DOTNET_ROOT:-}" ]]; then
  for candidate in "$HOME/.dotnet" "/usr/share/dotnet" "/usr/lib/dotnet"; do
    if compgen -G "$candidate/shared/Microsoft.NETCore.App/9.*" >/dev/null 2>&1; then
      export DOTNET_ROOT="$candidate"
      break
    fi
  done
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
      cat <<'USAGE'
Usage: start-harness.sh [options]
  --state-dir <dir>            Coordinator state directory (default: $XDG_DATA_HOME/frankenstein-harness/fixture)
  --coordinator-only           Start Coordinator without launching the desktop shell
  --window-smoke               Run frankenstein-harness --m4-desktop --smoke-handshake
  --sign-in enable|disable|status  Manage XDG autostart .desktop entry
  --start-coordinator <dir>    Start Coordinator for sign-in autostart and wait for readiness
USAGE
      exit 0
      ;;
    *)
      echo "FAIL unknown option: $1" >&2
      exit 2
      ;;
  esac
done

if ! command -v git >/dev/null 2>&1; then
  echo 'FAIL required command is missing: git (install the git package).' >&2
  exit 1
fi
if ! command -v ldd >/dev/null 2>&1; then
  echo 'FAIL cannot check Electron shared libraries: ldd is missing (install libc-bin).' >&2
  exit 1
fi
if [[ ! -x "$DESKTOP_DIR/frankenstein-harness" ]]; then
  echo "FAIL packaged Electron executable is missing: $DESKTOP_DIR/frankenstein-harness" >&2
  exit 1
fi
ELECTRON_LIBRARIES=$(ldd "$DESKTOP_DIR/frankenstein-harness" 2>&1 || true)
MISSING_ELECTRON_LIBRARIES=$(awk '/not found/ { printf "%s%s", separator, $1; separator=", " }' <<<"$ELECTRON_LIBRARIES")
if [[ -n "$MISSING_ELECTRON_LIBRARIES" ]]; then
  echo "FAIL required Electron shared libraries are missing: $MISSING_ELECTRON_LIBRARIES (install the package's declared runtime dependencies)." >&2
  exit 1
fi

if [[ -n "$START_COORDINATOR_DIR" ]]; then
  ELECTRON_RUN_AS_NODE=1 "$DESKTOP_DIR/frankenstein-harness" --input-type=module -e '
    import { pathToFileURL } from "node:url";
    const { startCoordinatorForSignIn } = await import(pathToFileURL(process.argv[1]).href);
    const code = await startCoordinatorForSignIn(process.argv[2], {
      baseDir: process.argv[3],
      repoRoot: process.argv[4],
    });
    process.exit(code);
  ' "$DESKTOP_DIR/coordinator-launcher.mjs" "$START_COORDINATOR_DIR" "$DESKTOP_DIR" "$SCRIPT_DIR"
  exit $?
fi

if [[ -n "$SIGN_IN" ]]; then
  case "$SIGN_IN" in
    enable|disable|status) ;;
    *)
      echo "FAIL --sign-in expects enable, disable, or status (got: $SIGN_IN)" >&2
      exit 2
      ;;
  esac

  ELECTRON_RUN_AS_NODE=1 "$DESKTOP_DIR/frankenstein-harness" --input-type=module -e '
    import { pathToFileURL } from "node:url";
    const { manageAutostart } = await import(pathToFileURL(process.argv[1]).href);
    const result = manageAutostart({
      action: process.argv[2],
      execPath: process.argv[3],
      stateDir: process.argv[4],
    });
    console.log(result.enabled ? "enabled" : "disabled");
  ' "$DESKTOP_DIR/autostart.mjs" "$SIGN_IN" "$SCRIPT_DIR/start-harness.sh" "$STATE_DIR"
  exit $?
fi

mkdir -p -- "$STATE_DIR"
STATE_ABS=$(cd -- "$STATE_DIR" && pwd -P)

PIPE_NAME=$(ELECTRON_RUN_AS_NODE=1 "$DESKTOP_DIR/frankenstein-harness" --input-type=module -e '
  import { pathToFileURL } from "node:url";
  const { computeLinuxSafePipeName } = await import(pathToFileURL(process.argv[1]).href);
  console.log(computeLinuxSafePipeName(process.argv[2]));
' "$DESKTOP_DIR/pipe-naming.mjs" "$STATE_ABS")

LOCK_PATH="$STATE_ABS/coordinator.lock"
RUNNING=0
if [[ -f "$LOCK_PATH" ]] && command -v flock >/dev/null 2>&1; then
  if ! flock -n "$LOCK_PATH" true 2>/dev/null; then
    RUNNING=1
  fi
fi

if (( ! RUNNING )); then
  nohup "$SCRIPT_DIR/coordinator/Coordinator" serve "$STATE_ABS" "$PIPE_NAME" >/dev/null 2>&1 &
fi

if (( COORDINATOR_ONLY )); then
  exit 0
fi

DESKTOP_ARGS=(--m4-desktop)
if (( WINDOW_SMOKE )); then
  DESKTOP_ARGS+=(--smoke-handshake)
fi
DESKTOP_ARGS+=("$PIPE_NAME")

SANDBOX_HELPER="$DESKTOP_DIR/chrome-sandbox"
if [[ -f "$SANDBOX_HELPER" ]] && [[ ! -u "$SANDBOX_HELPER" ]]; then
  if [[ "${ELECTRON_DISABLE_SANDBOX:-}" == "1" ]] || [[ "${FH_ALLOW_NO_SANDBOX:-}" == "1" ]]; then
    export ELECTRON_DISABLE_SANDBOX=1
  else
    echo "FAIL Chromium sandbox helper is not setuid-root, so Electron aborts at startup." >&2
    echo "     Fix one of:" >&2
    echo "       sudo chown root:root \"$SANDBOX_HELPER\" && sudo chmod 4755 \"$SANDBOX_HELPER\"" >&2
    echo "       install the .deb package, which sets that mode for you" >&2
    echo "       set ELECTRON_DISABLE_SANDBOX=1 to run unsandboxed" >&2
    exit 1
  fi
fi

LOG_DIR="${XDG_STATE_HOME:-$HOME/.local/state}/frankenstein-harness"
mkdir -p "$LOG_DIR"
LOG_FILE="$LOG_DIR/desktop.log"

if (( WINDOW_SMOKE )); then
  if ! timeout 30 "$DESKTOP_DIR/frankenstein-harness" "$DESKTOP_DIR/main.mjs" "${DESKTOP_ARGS[@]}"; then
    echo "FAIL M4 desktop window and bridge handshake (see $LOG_FILE)" >&2
    exit 1
  fi
  echo "PASS M4 desktop window and bridge handshake"
else
  nohup "$DESKTOP_DIR/frankenstein-harness" "$DESKTOP_DIR/main.mjs" "${DESKTOP_ARGS[@]}" >>"$LOG_FILE" 2>&1 &
fi
EOF
chmod 0755 "$STAGE/start-harness.sh"
cp "$ROOT/docs/PORTABLE-LINUX.md" "$STAGE/README.md"
chmod 0644 "$STAGE/README.md"

ARCHIVE="$EVIDENCE/FrankensteinHarness-$VERSION-linux-x64.tar.gz"
CREATE_ARGS=(create-linux --stage "$STAGE" --archive "$ARCHIVE" --version "$VERSION" --source "$SOURCE" --runtime "$RUNTIME_LABEL")
(( DIRTY )) && CREATE_ARGS+=(--dirty)

"$PYTHON_BIN" "${PYTHON_PREFIX[@]}" eng/package/package.py "${CREATE_ARGS[@]}"
"$PYTHON_BIN" "${PYTHON_PREFIX[@]}" eng/package/package.py verify-linux \
  --archive "$ARCHIVE" --source-ui "$ROOT/integrations/t3/desktop-ui" --runtime "$RUNTIME_LABEL"

DIGEST=$(sha256sum "$ARCHIVE" | awk '{print toupper($1)}')
BYTES=$(wc -c < "$ARCHIVE" | tr -d ' ')
printf '%s  %s\n' "$DIGEST" "$(basename -- "$ARCHIVE")" > "$ARCHIVE.sha256"

if (( BUILD_DEB )); then
  DEB_ROOT="$EVIDENCE/deb-root"
  rm -rf -- "$DEB_ROOT"
  mkdir -p -- \
    "$DEB_ROOT/DEBIAN" \
    "$DEB_ROOT/opt/frankenstein-harness" \
    "$DEB_ROOT/usr/bin" \
    "$DEB_ROOT/usr/share/applications" \
    "$DEB_ROOT/usr/share/icons/hicolor/64x64/apps"

  cp -a "$STAGE/." "$DEB_ROOT/opt/frankenstein-harness/"
  if [[ -f "$DEB_ROOT/opt/frankenstein-harness/desktop/chrome-sandbox" ]]; then
    chmod 4755 "$DEB_ROOT/opt/frankenstein-harness/desktop/chrome-sandbox"
  fi
  cat > "$DEB_ROOT/usr/bin/frankenstein-harness" <<'DEBWRAP'
#!/usr/bin/env bash
exec /opt/frankenstein-harness/start-harness.sh "$@"
DEBWRAP
  chmod 0755 "$DEB_ROOT/usr/bin/frankenstein-harness"

  sed \
    -e 's|@EXEC@|/usr/bin/frankenstein-harness|g' \
    -e 's|@ICON@|frankenstein-harness|g' \
    "$ROOT/eng/package/linux-desktop-entry.template" \
    > "$DEB_ROOT/usr/share/applications/frankenstein-harness.desktop"
  chmod 0644 "$DEB_ROOT/usr/share/applications/frankenstein-harness.desktop"
  cp "$ROOT/src/Desktop.Linux/assets/tray-icon.png" \
    "$DEB_ROOT/usr/share/icons/hicolor/64x64/apps/frankenstein-harness.png"
  chmod 0644 "$DEB_ROOT/usr/share/icons/hicolor/64x64/apps/frankenstein-harness.png"

  if command -v desktop-file-validate >/dev/null 2>&1; then
    desktop-file-validate "$DEB_ROOT/usr/share/applications/frankenstein-harness.desktop"
    echo "PASS desktop-file-validate frankenstein-harness.desktop"
  fi

  DEB_VERSION=${VERSION//-/\~}
  cat > "$DEB_ROOT/DEBIAN/control" <<DEBCTL
Package: frankenstein-harness
Version: $DEB_VERSION
Section: devel
Priority: optional
Architecture: amd64
Maintainer: Frankenstein Harness Maintainers <maintainers@example.invalid>
Description: Frankenstein Harness M4 Desktop and Coordinator for Linux
 Deterministic Linux package containing Coordinator, LinuxHost, and the Electron desktop shell.
Depends: libgtk-3-0t64 | libgtk-3-0, libnss3, libatk1.0-0t64 | libatk1.0-0, libatk-bridge2.0-0t64 | libatk-bridge2.0-0, libcups2t64 | libcups2, libdrm2, libgbm1, libxkbcommon0, libxcomposite1, libxdamage1, libxfixes3, libxrandr2, libasound2t64 | libasound2, libpango-1.0-0, libcairo2, libicu76 | libicu72, git, ca-certificates, util-linux
DEBCTL

  DEB_PATH="$EVIDENCE/frankenstein-harness_${VERSION}_amd64.deb"
  dpkg-deb --root-owner-group --build "$DEB_ROOT" "$DEB_PATH"
  dpkg-deb --info "$DEB_PATH" >/dev/null
  echo "DEB     $DEB_PATH"
  echo "DEB_SHA $(sha256sum "$DEB_PATH" | awk '{print toupper($1)}')"
fi

if (( BUILD_APPIMAGE )); then
  APPDIR="$EVIDENCE/FrankensteinHarness.AppDir"
  rm -rf -- "$APPDIR"
  mkdir -p -- "$APPDIR/usr/bin"
  cp -a "$STAGE/." "$APPDIR/usr/bin/"
  cat > "$APPDIR/AppRun" <<'APPRUN'
#!/usr/bin/env bash
HERE=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
exec "$HERE/usr/bin/start-harness.sh" "$@"
APPRUN
  chmod 0755 "$APPDIR/AppRun"
  sed \
    -e 's|@EXEC@|AppRun|g' \
    -e 's|@ICON@|frankenstein-harness|g' \
    "$ROOT/eng/package/linux-desktop-entry.template" \
    > "$APPDIR/frankenstein-harness.desktop"
  cp "$ROOT/src/Desktop.Linux/assets/tray-icon.png" "$APPDIR/frankenstein-harness.png"
  APPIMAGE_PATH="$EVIDENCE/FrankensteinHarness-$VERSION-x86_64.AppImage"
  ARCH=x86_64 appimagetool "$APPDIR" "$APPIMAGE_PATH"
  echo "APPIMAGE $APPIMAGE_PATH"
fi

LOCK_HASHES_AFTER=$(lock_hashes)
if [[ "$LOCK_HASHES_BEFORE" != "$LOCK_HASHES_AFTER" ]]; then
  echo 'FAIL restore or build mutated a tracked lockfile.' >&2
  diff -u <(printf '%s\n' "$LOCK_HASHES_BEFORE") <(printf '%s\n' "$LOCK_HASHES_AFTER") || true
  exit 1
fi

echo "PACKAGE $ARCHIVE"
echo "SHA-256 $DIGEST"
echo "BYTES   $BYTES"
echo "SOURCE  $SOURCE"
echo "DIRTY   $DIRTY"
