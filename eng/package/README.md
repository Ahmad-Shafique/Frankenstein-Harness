# Deterministic portable package

`package.py` is the shared Python 3 writer and verifier used by `package.ps1`
and `package-linux.sh`. The stage contains the published coordinator and
desktop plus `Start-Harness.ps1` and `README.md`. Desktop publish output owns
the UI tree; the package scripts do not copy source UI files into the archive.

The writer hashes every staged file except `package.json`, emits canonical
UTF-8/LF JSON with ordinal path ordering, and writes one globally sorted ZIP
with stored entries, a fixed timestamp, and normalized file mode and metadata.
It preserves the clean manifest fields (`version`, `source`, `runtime`,
`files`). `--dirty` marks local candidates. Both packagers require locked
restore, publish with `--no-restore`, compare tracked lockfile hashes before
and after, and require an external evidence directory or ignored `artifacts/`
output. Release packaging stays clean-only.

The generic solution and Windows package use separate lock graphs. Package
restore sets `RuntimeIdentifier=win-x64`, which selects each project's
`packages.win-x64.lock.json` through `Directory.Build.props`; ordinary builds
continue using `packages.lock.json`. To refresh the package graph after a
dependency or SDK update, run `--force-evaluate` restores with locked mode
disabled for `src/Coordinator` and `src/Desktop`, passing `-r win-x64
-p:RuntimeIdentifier=win-x64 -p:SelfContained=false`. Review all five
`packages.win-x64.lock.json` files and commit only the reviewed lock changes.

Run the fast guard with:

```bash
python3 -B eng/package/test_package.py
bash eng/audit-package-drift.sh
bash eng/audit-desktop-package.sh
```

The fixture test creates equivalent staged trees in different orders with
different timestamps, compares manifest bytes and archive SHA-256, verifies
entry metadata, and checks that one changed payload changes both outputs. It
does not launch WPF. A Windows package must also pass `eng/test-package.ps1`.

Build outputs, stages, logs, and archives belong in a caller-selected evidence
directory outside tracked source (or under ignored `artifacts/`). Do not link
tracked documentation to generated `artifacts/` files.
