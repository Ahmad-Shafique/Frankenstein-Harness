# C1/06 — theme contract with captured evidence

- **Date:** 6 December 2026 · **Host:** tower2 (Linux) · **Card:** C1 (desktop UI)
- **Base:** integration tip `f65bfbb` · **Tested/integrated:** `2600a25`
- **Reserved paths:** `integrations/t3/desktop-ui/tests/theme-contract.test.mjs`, this receipt and
  its captures. No product source was modified.
- **Register rows touched:** M4-05 (themes), M4-12 (candidate evidence).

## Finding

The register's theme requirement ("toggle and restart in each theme, compare the same completed
thread against the design brief") had no automated proof and no captured comparison on the
shipped UI source. Theme failures were only visible by eye.

## Change

`integrations/t3/desktop-ui/tests/theme-contract.test.mjs` drives the real fixture-backed UI (the
`index.html` the package ships) in a headless browser and asserts:

1. `data-theme` applies and the thread surface repaints in both themes.
2. Light and dark body backgrounds differ materially, and light is the lighter of the two.
3. Body text meets WCAG AA (≥ 4.5:1) in both themes; the transcript surface is measured
   separately when it carries its own background.
4. Element contrast for the parts M4-05 names — rail thread title, composer recipient chip and
   composer route hint — in both themes.
5. The chosen theme persists and is restored after a full reload.

## Verification

- **Passed** on the integrated tip: `node --test integrations/t3/desktop-ui/tests/theme-contract.test.mjs`
  (Chromium 158 headless via `C1_BROWSER_PATH`, `C1_BROWSER_NO_SANDBOX=1` on this host).
- **Negative control 1:** `--ch-text` in the dark palette forced to `#2E2E2A` —
  the contract fails with `dark: body text contrast 1.20:1 is below WCAG AA 4.5:1`.
- **Negative control 2:** a `position: fixed; bottom: -400px` composer rule injected — the C1/02
  viewport suite (16 assertions) fails.
- **Linux gate:** `eng/verify-linux.sh` green — build 0 warnings/errors, m4-contracts 502/502,
  m4-threads 51/51, m4-reading 34/34, m4-environments 74/74.
- Measured contrast on this tip: light body 13.6:1, dark body 12.2:1, dark rail title 12.2:1,
  dark route hint 5.5:1.

## Captures

Real Chromium renders at 1240×860 against fixture data, emitted by the passing run:

| Capture | SHA-256 |
|---|---|
| [theme-light-1240x860-after.png](captures/theme-light-1240x860-after.png) | `AF968CA81725C2A1B48648147D5637C0016D853C1AFF9A64C8D8288423B78EC9` |
| [theme-dark-1240x860-after.png](captures/theme-dark-1240x860-after.png) | `9D14C2AEA64B60EF217F0B85A05A79BFC5A56E1782065767A42568270EF4976B` |
| [theme-dark-after-reload-1240x860-after.png](captures/theme-dark-after-reload-1240x860-after.png) | `C5FC3EAF946FCBE14C5197776C5E0EB7CE9B46FAEC09435582CE5ED60693B944` |

The post-reload capture shows a *different* thread (a working export with its route
`Codex · Codex Standard · Studio PC (7f3a)` and Stop control) so it is genuine evidence of the
restored theme rather than a byte copy of the pre-reload image — the first run produced
identical hashes, which is why the test now selects a second thread before capturing.

## Limits

Captures were produced on Linux Chromium, not the packaged Windows host; they are evidence about
the shared UI source, not a packaged-Host observation. M4-05 still needs the packaged Windows build
observed on Windows (targetable M4 window, keyboard with a real OS, OS high-contrast mode) and the
phone picker. `eng/audit-desktop-package.sh` (L1-01) now fails a package that drops the assets this
contract exercises.

The triage strip overlapping the header at 1240×860 is the demo harness's own `#demo-strip`
(`?demo=1` only), not shipped UI, and is excluded from the assertions.
