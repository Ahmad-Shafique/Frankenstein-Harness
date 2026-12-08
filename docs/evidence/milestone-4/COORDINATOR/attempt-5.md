# Coordinator attempt 5 — packaged-desktop asset drift, and a real shipping hole

- **Date:** 6 December 2026 · **Host:** tower2 (Linux) · **Role:** integration owner
- **Base:** `5916400` · **Register rows touched:** M4-05, M4-12 (package qualification)
- **Write areas:** `eng/` and this receipt. No product source changed.

## Why

[C1/03](../C1/03/attempt-1.md) found that a package built at `d308465` shipped without the T3 UI
assets and launched the legacy surface, while its automated package checks passed. That is a class
of defect, not a one-off: the packager (`eng/package.ps1`) copies four groups, the package test
(`eng/test-package.ps1`) independently hand-lists seven files, and the launcher
(`eng/start-package.ps1`) picks the surface. Nothing compared them, and the whole comparison could
only run on Windows.

## What was added

`eng/audit-package-drift.sh` — a static audit that runs on Linux and reads the lists from the
PowerShell scripts themselves rather than duplicating them:

1. Every file `test-package.ps1` requires exists in the source tree.
2. Every required file falls under a group `package.ps1` actually copies.
3. The launcher still selects `--m4-desktop`.
4. The UI's **real shipping closure** — the references in `index.html` plus transitive
   `import ... from "./x.js"` — exists and is reachable from a copied group.
5. Every shipped module is named in `test-package.ps1`, so a dropped import fails the package test
   instead of the user's first launch.

It is now part of `eng/verify-linux.sh`, alongside `audit-desktop-package.sh`.

## Defect found and fixed

Check 5 reported, on the first run against the real tree:

```
FAIL SOURCE js/announce.js ships but test-package.ps1 does not verify it
```

`js/main.js` imports `./announce.js` (announcement/accessibility helpers). The package test's hand
list named only `main.js`, `state.js` and `fixtures.js`. A package missing `announce.js` would have
passed all 32 package checks and then thrown on module load in the shipped UI — the same failure
shape as C1/03, one layer down.

**Fix:** `eng/test-package.ps1` now requires `js/announce.js`. That is a one-line change to the
existing package test; the audit is what makes it non-optional.

## Verification

- `bash eng/audit-package-drift.sh` → `SUMMARY source audit PASS; self-test PASS` (12 PASS lines,
  shipping closure resolves to 6 files).
- `bash eng/audit-package-drift.sh --self-test` → six fixtures: consistent tree accepted; group
  drift, missing required file, launch-route drift and **shipped-but-unverified module** each
  rejected.
- `./eng/verify-linux.sh` → build 0 warnings/errors; m4-contracts 502/502, m4-threads 51/51,
  m4-reading 34/34, m4-environments 74/74; both package guards PASS.

## Limits

This is a static audit. It cannot prove the Windows package launches a targetable M4 window — that
still needs the packaged build on Windows (M4-05/M4-12). What it does guarantee is that the three
scripts cannot disagree silently again, and that the set of files the UI imports is the set the
package test checks.
