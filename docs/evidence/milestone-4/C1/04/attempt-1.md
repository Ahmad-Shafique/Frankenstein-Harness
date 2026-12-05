# C1/04 — Keyboard focus and forced colors

**Result:** Focused offline CSS contract passes at tested source SHA `87dc3497f0acf7eccec8581d9045c663d7723b2e`. This receipt records source evidence only; it does not complete M4-05.

## Claim and scope

- Claim base: `75eb0dfc69c195e9e9c2b8ea2a8007421662a5c7`; M4/1 contract: `ab5716fd`.
- Branch: `m4/C1-04` in `F:\Harnesses\m4-C1-02`.
- Source/test commit: `87dc3497f0acf7eccec8581d9045c663d7723b2e`.
- Changed files: `integrations/t3/desktop-ui/styles/app.css` and `integrations/t3/desktop-ui/tests/focus-colors.test.mjs`.
- Receipt commit is separate so the tested source SHA remains unambiguous.

## Before and after code evidence

At the claim base, the shared focus rule covered buttons, inputs, textareas, `[tabindex]`, and tabs, but omitted selects, links, ARIA buttons, and menu items. The composer then removed the textarea outline in both focus states:

```css
.composer textarea:focus { outline: none; }
.composer textarea:focus-visible { outline: none; }
```

The base had no `@media (forced-colors: active)` rules. As a result, the composer keyboard ring was suppressed and the stylesheet did not explicitly preserve field, button, disabled, or focus distinctions in Windows forced colors.

The source commit adds `:focus-visible` coverage for native controls, links, and the relevant ARIA roles, and removes both composer outline resets so the existing shared keyboard ring applies to the message textarea. It adds a forced-colors block that uses `Highlight` for focus, `Field`/`FieldText` for inputs and the composer, `ButtonFace`/`ButtonText` for buttons, `GrayText` for disabled controls and the placeholder, and `LinkText` for links.

The new `tests/focus-colors.test.mjs` is a dependency-free Node probe. It reads the shipped `app.css`, checks the grouped focus selectors and declarations, confirms the composer no longer suppresses its ring, extracts the forced-colors block, and verifies its system-color mappings. It does not emulate Windows' forced-colors rendering.

## Verification

Environment: Windows PowerShell, Node.js `v24.22.3`. No browser, package, window, live service, or network was used.

To verify the red baseline, from the repository root the claim-base stylesheet was read with `git show 75eb0dfc69c195e9e9c2b8ea2a8007421662a5c7:integrations/t3/desktop-ui/styles/app.css`, written temporarily with `Set-Content -LiteralPath 'integrations/t3/desktop-ui/styles/app.css' -Value $baselineCss -Encoding utf8`, then restored with `git restore --source=HEAD -- integrations/t3/desktop-ui/styles/app.css`.

| Command | Result |
|---|---|
| Replay `75eb0dfc69c195e9e9c2b8ea2a8007421662a5c7:integrations/t3/desktop-ui/styles/app.css` into the worktree, then run `node --test integrations/t3/desktop-ui/tests/focus-colors.test.mjs` | Exit 1 as expected: both corrected probe tests failed against the claim-base CSS because required focus selectors and the forced-colors block were missing. The original committed stylesheet was restored immediately with `git restore --source=HEAD -- integrations/t3/desktop-ui/styles/app.css`. |
| `node --test tests/focus-colors.test.mjs` at tested source SHA `87dc3497f0acf7eccec8581d9045c663d7723b2e` | Exit 0; 2 tests passed, 0 failed. |
| `git diff --check` at tested source SHA | Exit 0; no whitespace errors. |

The test is run from `F:\Harnesses\m4-C1-02\integrations\t3\desktop-ui`.

## Remaining evidence

Actual Windows high-contrast rendering, packaged keyboard navigation, and phone checks were not performed. C1/03 reported that the current package launch had no targetable window and that Edge DevTools loopback was unavailable; this attempt did not repeat those launches. M4-05 remains **Partial**. When the coordinator supplies a targetable packaged UI and an OS high-contrast environment is available, verify focus traversal, the composer, enabled/disabled controls, and restoration of the selected theme. Phone picker evidence remains separate and requires a phone.
