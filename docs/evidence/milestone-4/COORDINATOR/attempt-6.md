# Coordinator attempt 6 — a real Windows package built and content-verified from Linux

- **Date:** 6 December 2026 · **Host:** tower2 (Linux) · **Role:** integration owner
- **Source revision:** `515e7ec` · **Register rows touched:** M4-05, M4-12
- **Write areas:** `eng/` and this receipt. Product source unchanged.

## Finding

The register's blocking item for M4-12 is "the clean candidate build and packaged qualification are
pending". Nobody had established whether the package can even be *built* off Windows, so the
packaging step looked Windows-only. It is not: `dotnet publish -r win-x64 --self-contained false`
produces `Desktop.exe` and `Coordinator.exe` on Linux, because the projects are framework-dependent
and the Windows apphost ships in the RID pack.

## What was added

- `eng/package-linux.sh` — reproduces the staging half of `eng/package.ps1`: same version source
  (`Directory.Build.props`), same four UI asset groups, same `start-package.ps1 → Start-Harness.ps1`
  and `PORTABLE.md → README.md` mapping, same `package.json` manifest shape (path + SHA-256 per
  file). It refuses to build from a dirty tree, exactly like `package.ps1`, and restores any
  `packages.lock.json` the RID-specific restore rewrote so the committed dependency graph is
  untouched.
- `eng/verify-package-contents.sh` — verifies an archive without running it: both executables
  present and plausibly sized, `package.json` listing exactly the archived files with matching
  hashes, the packaged UI's real shipping closure (`index.html` references plus transitive ES
  imports, resolved relative to each importing module) present inside the archive, `js/announce.js`
  shipped, and the launcher still selecting `--m4-desktop`.

## Artifact

```
CustomHarness-0.1.0-preview.1-windows.zip   (2.1 MiB, 67 files)
SHA-256 15FB4557C1394087EA3ACDEEDA97EB293551DE2AC943CFDC43E9383AD0418311
source  515e7ecd7ca95349ec65c0e932c859eb69a79786
```
Kept at `artifacts/release/CustomHarness-0.1.0-preview.1-windows-515e7ec.zip` on this host.
`artifacts/` and `*.zip` are gitignored in this repository, so the archive is deliberately not
committed; the digest above is the portable reference.

## Verification

`bash eng/verify-package-contents.sh artifacts/.../CustomHarness-0.1.0-preview.1-windows.zip`:

```
PASS coordinator/Coordinator.exe present (144 KiB)
PASS desktop/Desktop.exe present (144 KiB)
PASS manifest lists all 67 files
PASS every listed hash matches the archived bytes
PASS packaged UI closure complete (6 files)
PASS js/announce.js shipped
PASS launcher selects --m4-desktop
SUMMARY package contents PASS
```

**Negative control:** removing `js/announce.js` from a copy of the archive produces three
independent failures — `manifest/file mismatch`, `packaged UI loads js/announce.js but the archive
does not contain it`, and `packaged UI is missing js/announce.js (main.js imports it)`.

## What this closes and what it does not

**Advances M4-12:** there is now a package from one clean revision, containing both executables,
the complete UI closure and the corrected launcher route, with a verifiable manifest digest. The
asset-omission defect that C1/03 hit is now caught at build time.

**Still requires Windows:** `eng/test-package.ps1` launches `Desktop.exe`, drives the pipe
handshake, checks sign-in startup recovery and the unattended CSV run. None of that can run here,
and none of it is claimed. M4-05/M4-12 stay **Partial** until that smoke runs on a Windows host and
the packaged visual/accessibility checks are recorded.

**Recommended next step for the owner:** on a Windows box, run
`eng/test-package.ps1 -Archive <the zip above> -Evidence <dir>` and compare its `PASS` lines with
this receipt. If the archive is rebuilt, re-run `eng/verify-package-contents.sh` first — it is cheap
and catches the class of defect that made C1/03 fail.
