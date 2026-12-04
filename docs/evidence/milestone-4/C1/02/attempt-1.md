# C1/02 recovery checkpoint after host restart

- **Plan/card:** M4-plan-r7, C1/02 (M4-05 narrow composer retest).
- **Assignee before interruption:** Codex executor 1.
- **Base/source branch:** `m4/C1-02` at `a3c8495877bdd2c35067c7a0d0453876bfce6dd9`.
- **Recovery trigger:** the host restarted while the executor was active. No source stylesheet or application code had been changed. The original C1/01 capture remains the before image.
- **Recoverable files:** `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` (SHA-256 `17C84AB2857AD75F1CF38A6294F1C50794EEB5CBD9E13D87A03E664B06302013`), plus the working fix in `index.html` (`EB3A2F23F709815EAE33DA3E3586C1505E79D91111F23E1F9831A1A5004AC200`), `js/main.js` (`D79EFF6C6BD8FDD493E3E7C4F368B9E811E04EFBD5DF4AC51B6D62764C73606A`), `js/state.js` (`AB253BD4E041BBEEE4C3048B5152A107B6FB0E099795BAE0F5869F12DD456AED`) and `styles/app.css` (`2149A0BC585B72441CECD5A90608A426552F7A1C84BD155795CBC224200BE1EC`). The fix adds a separate announced offline status, keeps the textarea placeholder stable, rejects sends while reconnecting, and wraps the recipient route on narrow screens.
- **Test state:** no browser test or after capture had been recorded before the integration owner resumed. The owner ran `node --check integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` successfully (exit 0); this is syntax-only evidence, not UI verification.

## Intended proof

The harness starts the fixture app in headless Edge and checks the disconnected composer at 420×320, focus with the keyboard-sized viewport, and large text at 420×640. It asserts the full recipient, visible offline explanation, preserved draft, retry/send behavior, and a 44×44 send target. A desktop browser cannot show a native Android keyboard; that limitation is explicit in the test.

## Restore and next check

The integration owner should commit this recoverable file and receipt on the predecessor branch, restore them into an independent checkout, and compare the test file SHA. Then issue a successor attempt on current main, carry the test and before capture forward, fix the composer, and compare the after view at the same states. Preserve the original `review-narrow-420.png` as the predecessor capture. M4-05 remains open until the packaged candidate is checked in both themes and the specified keyboard/scaling states.
