#!/usr/bin/env bash
# Produce the portable Windows ZIP from Linux. This generates an artifact but
# does not qualify WPF startup; run eng/test-package.ps1 on Windows.
set -euo pipefail

ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)
cd "$ROOT"

EVIDENCE=""
ALLOW_DIRTY=0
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
    *) echo "FAIL unknown option: $1" >&2; exit 2 ;;
  esac
done

if [[ -n "${DOTNET:-}" ]]; then
  if [[ -f "$DOTNET" && -x "$DOTNET" ]]; then DOTNET_BIN=$DOTNET
  elif command -v "$DOTNET" >/dev/null 2>&1; then DOTNET_BIN=$(command -v "$DOTNET")
  else echo "FAIL DOTNET override is not executable or on PATH: $DOTNET" >&2; exit 127
  fi
elif command -v dotnet >/dev/null 2>&1; then DOTNET_BIN=$(command -v dotnet)
else echo 'FAIL .NET SDK not found; set DOTNET to the pinned SDK executable or add dotnet to PATH.' >&2; exit 127
fi

if [[ -n "${PYTHON:-}" ]]; then
  if [[ -f "$PYTHON" && -x "$PYTHON" ]]; then PYTHON_BIN=$PYTHON; PYTHON_PREFIX=()
  elif command -v "$PYTHON" >/dev/null 2>&1; then PYTHON_BIN=$(command -v "$PYTHON"); PYTHON_PREFIX=()
  else echo "FAIL PYTHON override is not executable or on PATH: $PYTHON" >&2; exit 127
  fi
elif command -v python3 >/dev/null 2>&1; then PYTHON_BIN=$(command -v python3); PYTHON_PREFIX=()
elif command -v python >/dev/null 2>&1; then PYTHON_BIN=$(command -v python); PYTHON_PREFIX=()
elif command -v py >/dev/null 2>&1; then PYTHON_BIN=$(command -v py); PYTHON_PREFIX=(-3)
else echo 'FAIL Python 3 not found; install Python or set PYTHON.' >&2; exit 127
fi

if [[ -n "${EVIDENCE:-}" ]]; then
  mkdir -p -- "$EVIDENCE"
else
  EVIDENCE="$ROOT/artifacts/evidence/LINUX/$(git rev-parse --short HEAD)"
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

package_lock_hashes() {
  find src tests -type f -name 'packages*.lock.json' -print0 | sort -z | xargs -0 -r sha256sum
}
LOCK_HASHES_BEFORE=$(package_lock_hashes)
VERSION=$("$PYTHON_BIN" "${PYTHON_PREFIX[@]}" -c \
  'import xml.etree.ElementTree as ET; print(ET.parse("Directory.Build.props").findtext("./PropertyGroup/Version") or "")')
[[ -n "$VERSION" ]] || { echo 'FAIL cannot read Directory.Build.props Version.' >&2; exit 1; }

STAGE=$(mktemp -d "$EVIDENCE/stage.XXXXXX")
RESTORE_ARGS=(-r win-x64 --locked-mode -p:RuntimeIdentifier=win-x64 -p:RestoreLockedMode=true -p:SelfContained=false -p:RestoreUseSkipNonexistentTargets=false \
  "-p:FH_BUILD_ROOT=$EVIDENCE/build")
PUBLISH_ARGS=(-c Release -r win-x64 --self-contained false --no-restore -m:1 \
  -p:RuntimeIdentifier=win-x64 -p:RestoreLockedMode=true -p:UseSharedCompilation=false \
  "-p:FH_BUILD_ROOT=$EVIDENCE/build")
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1

for component in Coordinator:coordinator Desktop:desktop; do
  name=${component%%:*}
  folder=${component##*:}
  echo "restore $name locked for win-x64"
  if ! "$DOTNET_BIN" restore "src/$name" "${RESTORE_ARGS[@]}" >"$EVIDENCE/restore-$folder.log" 2>&1; then
    echo "FAIL locked restore failed for $name (see $EVIDENCE/restore-$folder.log)" >&2
    tail -30 "$EVIDENCE/restore-$folder.log" >&2
    exit 1
  fi
  echo "publish $name -> $folder"
  if ! "$DOTNET_BIN" publish "src/$name" "${PUBLISH_ARGS[@]}" -o "$STAGE/$folder" >"$EVIDENCE/publish-$folder.log" 2>&1; then
    echo "FAIL publish failed for $name (see $EVIDENCE/publish-$folder.log)" >&2
    tail -30 "$EVIDENCE/publish-$folder.log" >&2
    exit 1
  fi
  [[ -f "$STAGE/$folder/$name.exe" ]] || { echo "FAIL Windows executable missing: $folder/$name.exe" >&2; exit 1; }
done

UI_OUT="$STAGE/desktop/integrations/t3/desktop-ui"
[[ -f "$UI_OUT/index.html" ]] || { echo 'FAIL Desktop publish output is missing bundled integrations/t3/desktop-ui/index.html.' >&2; exit 1; }
[[ -f "$UI_OUT/js/announce.js" ]] || { echo 'FAIL Desktop publish output is missing js/announce.js.' >&2; exit 1; }

cp eng/start-package.ps1 "$STAGE/Start-Harness.ps1"
cp docs/PORTABLE.md "$STAGE/README.md"
ARCHIVE="$EVIDENCE/FrankensteinHarness-$VERSION-windows.zip"
CREATE_ARGS=(create --stage "$STAGE" --archive "$ARCHIVE" --version "$VERSION" --source "$SOURCE")
(( DIRTY )) && CREATE_ARGS+=(--dirty)
"$PYTHON_BIN" "${PYTHON_PREFIX[@]}" eng/package/package.py "${CREATE_ARGS[@]}"
"$PYTHON_BIN" "${PYTHON_PREFIX[@]}" eng/package/package.py verify --archive "$ARCHIVE" \
  --source-ui "$ROOT/integrations/t3/desktop-ui"
DIGEST=$(sha256sum "$ARCHIVE" | awk '{print toupper($1)}')
printf '%s  %s\n' "$DIGEST" "$(basename -- "$ARCHIVE")" > "$ARCHIVE.sha256"

LOCK_HASHES_AFTER=$(package_lock_hashes)
if [[ "$LOCK_HASHES_BEFORE" != "$LOCK_HASHES_AFTER" ]]; then
  echo 'FAIL locked restore or publish changed a tracked packages.lock.json.' >&2
  diff -u <(printf '%s\n' "$LOCK_HASHES_BEFORE") <(printf '%s\n' "$LOCK_HASHES_AFTER") || true
  exit 1
fi

echo "PACKAGE $ARCHIVE"
echo "SHA-256 $DIGEST"
echo "SOURCE  $SOURCE"
echo "DIRTY   $DIRTY"
