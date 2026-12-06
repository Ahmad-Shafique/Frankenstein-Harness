#!/usr/bin/env bash
# Verify a built package archive's contents without running it.
#
# This covers everything about a package that does not require Windows: the two
# executables are present, package.json lists exactly the archive's files with
# correct hashes, the packaged UI's real shipping closure (index.html references
# plus transitive ES imports) is inside the archive, and the shipped launcher
# selects the M4 desktop surface.
#
# It does NOT replace eng/test-package.ps1, which launches Desktop.exe on Windows.
# Usage: eng/verify-package-contents.sh <archive.zip>
set -euo pipefail

ARCHIVE=${1:?usage: verify-package-contents.sh <archive.zip>}
[ -f "$ARCHIVE" ] || { echo "FAIL archive not found: $ARCHIVE"; exit 1; }

ARCHIVE="$ARCHIVE" python3 - <<'PY'
import hashlib, json, re, sys, zipfile

archive = __import__("os").environ["ARCHIVE"]
failed = []
notes = []

with zipfile.ZipFile(archive) as bundle:
    names = set(bundle.namelist())
    data = {name: bundle.read(name) for name in names}

def require(path, label=None):
    if path not in names:
        failed.append(f"missing {label or path}")
    return data.get(path)

# 1. The two executables the package exists to ship.
for exe in ("coordinator/Coordinator.exe", "desktop/Desktop.exe"):
    if exe not in names:
        failed.append(f"missing executable {exe}")
    elif len(data[exe]) < 1024:
        failed.append(f"{exe} is implausibly small ({len(data[exe])} bytes)")
    else:
        notes.append(f"PASS {exe} present ({len(data[exe]) // 1024} KiB)")

# 2. package.json must describe exactly the archived files, with matching hashes.
manifest_bytes = data.get("package.json")
if manifest_bytes is None:
    failed.append("missing package.json manifest")
else:
    manifest = json.loads(manifest_bytes)
    listed = {item["path"]: item["sha256"] for item in manifest["files"]}
    on_disk = {name for name in names if name != "package.json"}
    if set(listed) != on_disk:
        failed.append(f"manifest/file mismatch: only-in-manifest={sorted(set(listed) - on_disk)[:3]} "
                      f"only-in-archive={sorted(on_disk - set(listed))[:3]}")
    else:
        notes.append(f"PASS manifest lists all {len(listed)} files")
    bad = [path for path, digest in listed.items()
           if path in data and hashlib.sha256(data[path]).hexdigest().upper() != digest.upper()]
    if bad:
        failed.append(f"hash mismatch for {bad[:3]}")
    else:
        notes.append("PASS every listed hash matches the archived bytes")

# 3. The packaged UI's shipping closure: index.html references plus ES imports.
ui_prefix = "desktop/integrations/t3/desktop-ui/"
index = data.get(ui_prefix + "index.html")
if index is None:
    failed.append("missing packaged desktop UI index.html")
else:
    refs = re.findall(rb'(?:src|href)="([^"]+)"', index)
    queue = [r.decode() for r in refs if not re.match(rb"(https?:|#|data:|//)", r)]
    seen = set()
    while queue:
        ref = queue.pop(0).lstrip("./")
        if ref in seen:
            continue
        seen.add(ref)
        body = data.get(ui_prefix + ref)
        if body is None:
            failed.append(f"packaged UI loads {ref} but the archive does not contain it")
            continue
        if ref.endswith(".js"):
            # Imports are relative to the importing module, not the UI root.
            directory = ref.rsplit("/", 1)[0] + "/" if "/" in ref else ""
            for imported in re.findall(rb'from "\./([^"]+)"', body):
                queue.append(directory + imported.decode())
    notes.append(f"PASS packaged UI closure complete ({len(seen)} files)")
    # The specific module the package test used to miss.
    if ui_prefix + "js/announce.js" not in names:
        failed.append("packaged UI is missing js/announce.js (main.js imports it)")
    else:
        notes.append("PASS js/announce.js shipped")

# 4. The shipped launcher must select the M4 desktop surface.
launcher = data.get("Start-Harness.ps1")
if launcher is None:
    failed.append("missing Start-Harness.ps1")
elif b"--m4-desktop" not in launcher:
    failed.append("Start-Harness.ps1 does not select --m4-desktop")
else:
    notes.append("PASS launcher selects --m4-desktop")

for line in notes:
    print(line)
for problem in failed:
    print("FAIL " + problem)
print("SUMMARY package contents PASS" if not failed else "SUMMARY package contents FAIL")
sys.exit(0 if not failed else 1)
PY
