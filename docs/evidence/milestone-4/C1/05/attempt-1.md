# C1/05 — preserve workspace context across bridge reload

- **Plan/card:** M4-plan-r7, C1/05; coordinator-owned correction supporting M4-05 and the C1 bridge-restart proof.
- **Base:** clean local `main` at `c1f32a75316b4ac03f0fdb4f0a0782518af5d2f3`.
- **Tested source:** `115343740d3c6fcc77fbaf510ac161fd13bbffe3`.
- **Reserved paths:** `integrations/t3/desktop-ui/js/main.js`, `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs`, and this receipt/capture directory. No worker checkout or other card path was modified.

## Finding and change

The targetable packaged candidate from package run `18bef79f5c3f4fcd831e73dd87a35a4d` showed that after the packaged **Bridge restart** the main pane returned to the empty Custom Harness view and the unsent composer draft was gone. The pre-fix capture is retained as [`packaged-draft-before-restart.jpg`](captures/packaged-draft-before-restart.jpg), SHA-256 `A897E8B8077FE4289BE5B99F12C63F20627A112885AD3439549C5C0547A07E7B`.

The desktop web view now stores only local presentation continuity in `localStorage`: selected fixture thread, each thread's unsent draft, and per-thread transcript scroll position. It restores those fields after fixture load, ignores saved thread keys absent from the current world, and tolerates disabled/full/invalid browser storage. Thread lifecycle, review acknowledgement, native execution and transcript events remain owned by their existing fixture/host state. Successful composer and demo sends clear the saved draft. A `pagehide` handler flushes the active reading position during WebView reload.

## Verification

- **Passed:** `node --check integrations/t3/desktop-ui/js/main.js` and `node --check integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` (Node `v24.22.3`); `git diff --check`.
- **Passed:** `node --test integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` — 1 passed, 0 failed, using headless Edge and the local fixture server. The first sandbox run could not connect to the Edge DevTools loopback endpoint; the same required run was repeated outside the sandbox and passed.
- The smoke retains its existing 420×320 narrow composer, 420×200 focused-input, 420×640 larger-text, offline draft/retry, and online-send assertions.
- **Reload assertion:** the selected key `env-studio-7f3a/thread-0101` and title `Region totals`, unsent text `Keep this unsent note with the selected review.`, and scrolled transcript position all survived `Page.reload`. Scroll was nonzero and measured `276` px both immediately before and after reload.
- Reload uses the same WebView2 `Reload()` operation invoked by `M4Bridge.Restart()`. This browser-level check does not by itself replace a post-fix visual check in the packaged host.

## Captures

The layout captures were emitted by the passing run; hashes are recorded here so they can be checked independently.

| State | Capture | SHA-256 |
|---|---|---|
| Packaged pre-fix draft before bridge restart | [packaged-draft-before-restart.jpg](captures/packaged-draft-before-restart.jpg) | `A897E8B8077FE4289BE5B99F12C63F20627A112885AD3439549C5C0547A07E7B` |
| 420×320 narrow review | [review-narrow-420x320-after.png](captures/review-narrow-420x320-after.png) | `CC499933F16B3623ECAB9AD9223197A86302AC77A241D95CEDD107B6D6E70842` |
| 420×200 focused input | [keyboard-focus-reduced-420x200-after.png](captures/keyboard-focus-reduced-420x200-after.png) | `A5098F18EA4AE10B2A0EE53C50CFA486C99637FDA31E80BB577BE3B2BC534602` |
| 420×640 larger-text simulation | [large-text-420x640-after.png](captures/large-text-420x640-after.png) | `2EF045638600D82D535D360A6089733EE9D9D60487A83F08FCF092798C47A082` |

## Remaining check

The clean package gate passed on exact commit `7b20c9723e0146d724e0bba0ce252ecb95ea8f1d`: `eng/verify.ps1 -Scope Package -ExpectedCommit <sha>` completed 6/6 commands with `dirty=false`. Windows ZIP SHA-256 is `304BDB9A66196238E06373A3F46BAF39A2E2599684FFF10B052F09AFE1A302CA`; package manifest is `artifacts/evidence/M5/7ff02385fc964ad389a7ca13e886735e/manifest.json` (local artifact path: `../../../../../artifacts/evidence/M5/7ff02385fc964ad389a7ca13e886735e/manifest.json`), SHA-256 `3C1514E57867464E88D237E8DF65DFA156CA16566B24C030CD8506CC927022A6`. The package passed its unpacked Desktop/Coordinator check, direct Desktop sign-in startup and persisted-run recovery, and default packaged CSV launch.

The full M4 milestone gate passed on the same exact commit: 34/34 commands, `dirty=false`, including the project, provider, recovery, contract and concurrency scenarios. Manifest `artifacts/evidence/M4/768c81b33ad545c0addf1fba472b70cd/manifest.json` (local artifact path: `../../../../../artifacts/evidence/M4/768c81b33ad545c0addf1fba472b70cd/manifest.json`), SHA-256 `A092CD2385E5293CD0C000205C51A40D725AD421810D97CF6679F6FC11F4A020`.

The package contains the tested source bytes for `index.html`, `js/main.js`, `js/state.js` and `styles/app.css` (each source/package SHA-256 matched).

## Post-fix packaged UI check · 6 December 2026

I launched the unpacked Windows ZIP from package run `7ff02385fc964ad389a7ca13e886735e` with `Desktop.exe --m4-desktop-demo`. The targetable window displayed the `Region totals` review, its `verified.csv` artifact and the model picker. In the picker, Codex Standard remained selected and Codex Mini was listed. Both explicit light and dark themes rendered; I returned the window to light theme.

With `Region totals` selected, I entered `M4 packaged continuity probe — keep unsent` and activated **Restart bridge and reload web view**. After the rebind, the title and transcript still showed `Region totals`, and the composer still contained the exact unsent draft. The draft was never sent and was cleared after the observation. This directly verifies the bridge-restart path in the packaged WebView, in addition to the browser `Page.reload` regression. The light review capture is [`packaged-postfix-light-review.jpg`](captures/packaged-postfix-light-review.jpg), 1402×736, SHA-256 `CCF0DFA838640EC11B1088CF273518322DC84B9EB65085F941635487BC5F73A9`.

Restart continuity was directly checked in light theme; the dark theme was rendered, but restart persistence was not repeated there. Actual Windows high-contrast rendering, OS scaling, keyboard-only packaged navigation, the packaged 420×320 resize and a physical-phone picker comparison also remain unverified. This attempt does not cover live host reconnect or cross-device continuity; those remain M4-11/M4-12/M4-15 requirements.
