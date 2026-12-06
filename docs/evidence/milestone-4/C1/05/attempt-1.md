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

Run a clean package and M4 verification on the integrated source, then use that packaged WebView to repeat explicit light/dark theme, keyboard and bridge-restart checks. Actual Windows high-contrast, scaling, physical-phone picker and cross-device checks remain separate M4-05/M4-11/M4-12/M4-15 requirements.
