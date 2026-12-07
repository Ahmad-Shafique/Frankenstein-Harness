# Attempt 8G · archive bytes from the integrated candidate, exercised in Chromium

Slice G, M4-12 / M4-01. Coordinator-executed from a clean committed checkout, no
worker, no source or gate edits.

## Source

| Item | Value |
| --- | --- |
| Source commit | `1997ef07464dd7893ef87955129b3fab35ea5647` |
| Package script | `eng/package-linux.sh --evidence-dir artifacts/m4-attempt-8/package` |
| Package exit | 0 |
| Manifest | 67 files |
| Archive | `CustomHarness-0.1.0-preview.1-windows.zip` (2,165,693 bytes) |
| SHA-256 | `D632AFACAF60E3CFBFC6F6EB844642012879ED159B48FC001E092A4FCA31025C` |

The package step refuses to run on a dirty tree; an untracked
`eng/software-build/scripts/__pycache__` had to be moved out first.

## Contents verification

```text
PASS coordinator/Coordinator.exe present (144 KiB)
PASS desktop/Desktop.exe present (144 KiB)
PASS manifest lists all 67 files
PASS every listed hash matches the archived bytes
PASS packaged UI closure complete (6 files)
PASS js/announce.js shipped
PASS launcher selects --m4-desktop
SUMMARY package contents PASS
```

## Extracted archive exercised in the browser

Tests copied to the archive's own relative path, then run serially against the
extracted UI with `C1_BROWSER_PATH` set to the local Chromium and
`C1_BROWSER_NO_SANDBOX=1`:

```text
node --test --test-concurrency=1 "$scratch/desktop/integrations/t3/desktop-ui"/tests/{viewport-smoke,theme-contract,focus-colors}.test.mjs
ℹ tests 7
ℹ pass 7
ℹ fail 0
ARCHIVE_TEST_EXIT=0
```

## Archive-level controls

| Control | Result |
| --- | --- |
| remove `js/announce.js` from the ZIP and drop its manifest entry | exit 1 — `FAIL packaged UI loads js/announce.js but the archive does not contain it`; `FAIL packaged UI is missing js/announce.js (main.js imports it)` |
| mutate packaged `styles/app.css` without touching the manifest | exit 1 — `FAIL hash mismatch for ['desktop/integrations/t3/desktop-ui/styles/app.css']` |

Both controls fail on their named invariant, so the closure and hash verifiers
are load-bearing rather than decorative.

## Limit

These are Windows artifact bytes and the extracted desktop UI only. The Windows
shell, the WebView2 native bridge, runtime recovery and the signed APK from the
same revision remain open, and no Windows-launch conclusion follows from an
extracted UI.

Slice C was not integrated (see `attempt-8c-8d.md`), so this archive is the
integrated candidate **without** the streaming-reading change; it is a real
candidate for D and F, not the final M4 candidate.
