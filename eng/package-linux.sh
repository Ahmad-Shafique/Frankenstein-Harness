#!/usr/bin/env bash
# Build the Windows package from a Linux host, mirroring eng/package.ps1.
#
# package.ps1 needs PowerShell and a Windows box because it runs test-package.ps1
# (which launches Desktop.exe). The *staging* half does not: `dotnet publish -r win-x64`
# produces the Windows apphost here. This script reproduces that half exactly, with the
# same version source, the same asset groups, the same launcher/README mapping and the
# same package.json manifest, so the artifact it emits is the one the Windows smoke
# test expects.
#
# It does NOT claim the package is qualified: test-package.ps1 still has to run on
# Windows. Usage: eng/package-linux.sh [--evidence-dir DIR]
set -euo pipefail

ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
cd "$ROOT"

DOTNET=${DOTNET:-$HOME/.dotnet/dotnet}
VERSION=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props | head -1)
[ -n "$VERSION" ] || { echo "FAIL cannot read <Version> from Directory.Build.props"; exit 1; }

if [ -n "$(git status --porcelain)" ]; then
    echo "FAIL build the package from a clean committed checkout"
    git status --porcelain | head -10
    exit 1
fi
SOURCE=$(git rev-parse HEAD)

EVIDENCE=""
if [ "${1-}" = "--evidence-dir" ] && [ -n "${2-}" ]; then EVIDENCE=$2; fi
if [ -z "$EVIDENCE" ]; then
    EVIDENCE="artifacts/evidence/LINUX/$(git rev-parse --short HEAD)"
fi
STAGE="$EVIDENCE/portable"
rm -rf "$STAGE"
mkdir -p "$STAGE"

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
# A RID-specific restore legitimately adds win-x64 entries to the tracked packages
# lock files. Packaging must leave the committed dependency graph untouched, so any
# lock file this run modifies is restored on exit — and only lock files.
restore_locks() {
    local changed
    changed=$(git diff --name-only | grep 'packages\.lock\.json$' || true)
    if [ -n "$changed" ]; then git checkout -- $changed 2>/dev/null || true; fi
}
trap restore_locks EXIT
PUBLISH_ARGS=(-c Release -r win-x64 --self-contained false -m:1 -p:UseSharedCompilation=false
              -p:EnableWindowsTargeting=true)

for component in Coordinator:coordinator Desktop:desktop; do
    name=${component%%:*}
    folder=${component##*:}
    echo "publish $name -> $folder"
    "$DOTNET" publish "src/$name" "${PUBLISH_ARGS[@]}" -o "$STAGE/$folder" > "$EVIDENCE/publish-$folder.log" 2>&1 || {
        echo "FAIL publish failed for $name (see $EVIDENCE/publish-$folder.log)"
        tail -20 "$EVIDENCE/publish-$folder.log"
        exit 1
    }
    if [ ! -f "$STAGE/$folder/$name.exe" ]; then
        echo "FAIL Windows executable missing: $folder/$name.exe"
        exit 1
    fi
done

# Same four runtime groups package.ps1 copies, from the same source directory.
UI_SOURCE="integrations/t3/desktop-ui"
UI_OUT="$STAGE/desktop/integrations/t3/desktop-ui"
mkdir -p "$UI_OUT"
for runtime in index.html styles js fixtures; do
    if [ ! -e "$UI_SOURCE/$runtime" ]; then
        echo "FAIL packaged UI path missing: $runtime"
        exit 1
    fi
    cp -a "$UI_SOURCE/$runtime" "$UI_OUT/"
done

cp eng/start-package.ps1 "$STAGE/Start-Harness.ps1"
cp docs/PORTABLE.md "$STAGE/README.md"

# package.json manifest: path + sha256 per file, same shape package.ps1 writes.
VERSION="$VERSION" SOURCE="$SOURCE" STAGE="$STAGE" python3 - <<'PY'
import hashlib, json, os

stage = os.environ["STAGE"]
files = []
for base, _dirs, names in os.walk(stage):
    for name in sorted(names):
        full = os.path.join(base, name)
        rel = os.path.relpath(full, stage).replace(os.sep, "/")
        digest = hashlib.sha256(open(full, "rb").read()).hexdigest().upper()
        files.append({"path": rel, "sha256": digest})
files.sort(key=lambda item: item["path"])
manifest = {
    "version": os.environ["VERSION"],
    "source": os.environ["SOURCE"],
    "runtime": ".NET 9 Windows Desktop Runtime",
    "files": files,
}
if "package.json" in {f["path"] for f in files}:
    raise SystemExit("FAIL stage already contains package.json")
with open(os.path.join(stage, "package.json"), "w") as handle:
    json.dump(manifest, handle, indent=2)
print(f"manifest: {len(files)} files")
PY

ARCHIVE="$EVIDENCE/FrankensteinHarness-$VERSION-windows.zip"
[ -f "$ARCHIVE" ] && rm -f "$ARCHIVE"
VERSION="$VERSION" ARCHIVE="$ARCHIVE" STAGE="$STAGE" python3 - <<'PY'
import os, zipfile

stage, archive = os.environ["STAGE"], os.environ["ARCHIVE"]
with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED) as bundle:
    for base, dirs, names in os.walk(stage):
        dirs.sort()
        for name in sorted(names):
            full = os.path.join(base, name)
            rel = os.path.relpath(full, stage).replace(os.sep, "/")
            info = zipfile.ZipInfo(rel, date_time=(2026, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            bundle.writestr(info, open(full, "rb").read())
print("archive written")
PY

DIGEST=$(sha256sum "$ARCHIVE" | awk '{print toupper($1)}')
printf '%s  %s\n' "$DIGEST" "$(basename "$ARCHIVE")" > "$ARCHIVE.sha256"

echo "PACKAGE $ARCHIVE"
echo "SHA-256 $DIGEST"
echo "SOURCE  $SOURCE"
