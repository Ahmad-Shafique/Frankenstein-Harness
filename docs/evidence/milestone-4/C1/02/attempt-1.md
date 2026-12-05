# C1/02 — narrow composer and viewport retest

- **Plan/card:** M4-plan-r7, C1/02, supporting the M4-05 narrow-layout retest.
- **Assignee/mode:** Codex executor 1, direct integration mode.
- **Branch/base:** `m4/C1-02`, from `a3c8495877bdd2c35067c7a0d0453876bfce6dd9`; recovery checkpoint `376970b5a946683d86f09da7dcba6b313b7912dd`.
- **Tested source commit:** `bb5a72f93d7bd1aab56e8c8a7d623dd588a4d048` (not yet integrated into local `main`).

## Change

The composer now shows a separate, announced offline message while keeping the draft editable and its placeholder stable. The adjacent `@` recipient chip identifies the target; the full harness, model, host and offline queue route wraps at narrow widths. Sending is rejected while the connection is offline or reconnecting, and the stale progress line is hidden during reconnecting. The responsive grid keeps the composer within the viewport, and textarea sizing follows the font scale and the responsive maximum height.

The browser smoke hides the fixture-only demo toolbar and clears transient toast messages before capturing the actual UI. It loads the fixture URL when Edge starts, then exercises draft, retry and send behavior without reloading the page.

## Verification

- **Passed:** `F:\Tools\node\node.exe --test integrations\t3\desktop-ui\tests\viewport-smoke.test.mjs` — 1 test passed, 0 failed, on committed source `bb5a72f93d7bd1aab56e8c8a7d623dd588a4d048` using headless Edge 158.0.4370.45 and Node 26.13.1. The run requires Edge’s local DevTools loopback connection, so it was executed outside the sandbox.
- **Passed:** `F:\Tools\node\node.exe --check integrations\t3\desktop-ui\js\main.js`, `F:\Tools\node\node.exe --check integrations\t3\desktop-ui\js\state.js`, `F:\Tools\node\node.exe --check integrations\t3\desktop-ui\tests\viewport-smoke.test.mjs`, and `git diff --check`.
- **420×320:** the recipient route wraps fully (`scrollWidth` = `clientWidth` = 364 px); offline status is visible; composer bottom is 320 px; offline send remains disabled with a 44×44 px target; a disconnected submit preserves the draft.
- **Retry/online send:** Retry hides the reconnect banner, enables send and preserves the draft. An online send clears it and resumes the fixture thread.
- **420×200 focus proxy:** the focused textarea and 44×44 px send action both remain inside the reduced-height viewport; send bottom is 200 px.
- **420×640 larger-text simulation:** viewport remains 420 px wide; draft `scrollHeight` and textarea `clientHeight` both measure 160 px; composer bottom is 628 px.

## Captures

The `before` screenshots were captured from the C1/02 base before the fix. `after` screenshots were captured by the passing test on the tested source commit.

| State | Before | After |
|---|---|---|
| 420×320 | [review-narrow-420x320-before.png](captures/review-narrow-420x320-before.png) — SHA-256 `ADAFFEA1739D606651B65661AD2553C18B67111AC3BD8017C030A6F25023E5D7` | [review-narrow-420x320-after.png](captures/review-narrow-420x320-after.png) — SHA-256 `F1AEEF637EB6948E3F32BF6E02E46C3825C0A04D8B6F8D250CAEDDE2688F8F2C` |
| 420×200 focus proxy | [keyboard-focus-reduced-420x200-before.png](captures/keyboard-focus-reduced-420x200-before.png) — SHA-256 `5043E629C08F885920C93F5A23620C66DA9117EF0292C78D770A8C678B0E7D0D` | [keyboard-focus-reduced-420x200-after.png](captures/keyboard-focus-reduced-420x200-after.png) — SHA-256 `3BA518AA01D7A8CEFC52CBEE71F1367215E841B371B32EF1596626FEA208EC9E` |
| 420×640 larger-text simulation | [large-text-420x640-before.png](captures/large-text-420x640-before.png) — SHA-256 `F6BA47C1B3623C9D62239DA011EB6F291F207551293794C282895E1B172EE66A` | [large-text-420x640-after.png](captures/large-text-420x640-after.png) — SHA-256 `F000BFF40F046C3B90A1163509823D853E9F9E82B0508CDBB4136B512FA7162E` |

The original C1/01 narrow capture remains at [review-narrow-420.png](../../C1/01/captures/review-narrow-420.png).

## Limits and next check

The 420×200 case is a focused, reduced-height desktop-browser proxy; it does not synthesize a native mobile OS keyboard. Larger text is simulated by setting the existing UI tokens in-page, not by testing packaged browser zoom, Windows high contrast, or a phone. The run is fixture-backed and does not demonstrate a live host send or the desktop-to-phone journey.

C1/02 is ready for integration. M4-05 remains open until the integrated packaged candidate is reviewed in both themes with the specified picker, keyboard, scaling and high-contrast observations. The broader M4 acceptance register, signed Android APK, five live harness routes, push delivery and desktop-to-phone walkthrough remain coordinator closeout work.
