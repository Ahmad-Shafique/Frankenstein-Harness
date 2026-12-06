# Attempt 7 · M4-14 sidebar execution details

Planning baseline: clean main at `342093e`. Execute only on an explicit build brief. Use one direct-mode coding slot under the coordinator's ownership, with the ledger's default target of two slots and no quota pacing. The coordinator verifies and commits the handback.

## Acceptance and choice

> For each sidebar group, hover or focus a thread to see the correct execution device, workspace, route and connection status. Check touch access, host rename, duplicate names and a remote thread viewed on the local machine.

Advance the browser-observable portion of M4-14. C1/01 captured the hover card and duplicate labels. The shipped CSS hides the details button until hover or focus, leaving a touch-only user without a visible first-tap target. Fix that entry point and exercise the real card in Needs attention, Working and Settled, using the shipped HTML, modules and fixture loader.

- M4-11 would carry higher integration risk with weaker acceptance evidence here. Live Codex plus a fixture route can exercise UI isolation, but cannot demonstrate concurrent native harnesses, account isolation, or native reconnect and once-only delivery. The earlier DeepSeek proof does not establish a second usable route on this checkout and its ACP resume remains unresolved.
- M4-02 already has thread contracts and a one-thread browser reload check. A fixture reload cannot prove two native bindings survive a restart. M4-03 has the fixture lifecycle from C1/01 and needs the integrated live client. M4-16 already has fixture Undo and recovery contracts. M4-17 already has read-position and Android UI checks. More fixture tests there would leave the main device or integration gaps intact.
- M4-19 already has notification contracts and a local delivery simulation. The desktop bundle loads notification vectors but has no notification delivery or tap-routing UI. A new desktop matrix would miss the phone behavior still owed.
- M4-04/M4-06 could reuse authenticated Codex after a live client binding is available. The current headless desktop boots fixture state. Rebuilding the Windows ZIP for M4-05/M4-12 would repeat the content proof while the packaged visual runtime remains unavailable.

## Execution boundary

- `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` — add a named `M4-14 sidebar execution details` browser test using the existing loopback server and CDP harness. Give its server an optional in-memory fixture response transform for the rename phase.
- `integrations/t3/desktop-ui/styles/app.css` — expose the existing details control under `@media (hover: none) and (pointer: coarse)`. Reserve inline-end row space and use a 44×44 CSS pixel target that fits the row. Preserve fine-pointer hover and focus behavior.
- `docs/evidence/milestone-4/COORDINATOR/attempt-7.md` — new execution receipt. Put generated logs and screenshots only in ignored `artifacts/m4-m4-14/`, with browser profiles in temporary storage. Leave the register and ledger for the coordinator.

## Browser journey

1. Serve the shipped UI at its normal entry point with a fresh Chromium profile. At 1240×860, drive pointer movement by CDP and DOM focus via `.focus()` independently. Use actual row selectors scoped to their section. Assert a single visible card with the expected device label, current-device badge, workspace basename, harness/model, status and composite thread identity. Check the hover card dismisses when the pointer leaves and the focus card dismisses on blur.
2. In Needs attention use `Docs refresh` (Balcony Laptop, this device, docs-site, Claude Code · Claude Sonnet, Online). In Working use both Billing CSV export rows (billing-service, Codex Standard and unknown model respectively). Assert `Studio PC (7f3a)` online and `Studio PC (b1e4)` offline with last-seen text. The latter is remote and shares `thread-0001` with the former. In Settled use `Schema migration dry run` (billing-service, DeepSeek Harness · DeepSeek Chat, Online). Expect the current-device badge on Balcony Laptop and `Studio PC (7f3a)` only. Assert `env-laptop-2c9d · thread-0001`, both Studio environment IDs with `thread-0001`, and `env-studio-7f3a · thread-0099` respectively.
3. At 420×640 enable CDP touch emulation with mobile metrics and verify the coarse/no-hover media queries. Open the rail using `#rail-open` and touch-test an initially unfocused row in each group. Before first contact use layout and hit-testing to prove the details button is visible, at least 44×44 CSS pixels, and clear of row text. Tap via `Input.dispatchTouchEvent`. Assert the corresponding card appears in the viewport, the selected chat stays the same and the rail remains open.
4. In a separate page load, serve `identifiers/duplicate.json` with only the `env-studio-b1e4` host's friendly name changed to `Office Studio`. Assert that row remains offline with the same composite key, route and workspace. Its label becomes `Office Studio`, the peer becomes `Studio PC` without the suffix, and neither card retains the old collision labels. Use fixed expected values and leave the on-disk fixture intact.
5. Run the new test before the CSS edit and retain the first-tap failure. Apply the smallest CSS change, inspect the render and diff, then run all three independent mutations below and the final checks. Use semantic readiness and visibility checks with bounded timeouts.

## Commands from the Git root

```bash
set -euo pipefail
export C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome
export C1_BROWSER_NO_SANDBOX=1
export DOTNET="$HOME/.dotnet/dotnet"
export M4_14_EVIDENCE_DIR="$PWD/artifacts/m4-m4-14"
mkdir -p "$M4_14_EVIDENCE_DIR"
"$C1_BROWSER_PATH" --version
"$DOTNET" --version
node --test --test-name-pattern='M4-14 sidebar execution details' \
  integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs
node --test integrations/t3/desktop-ui/tests/focus-colors.test.mjs
bash eng/verify-linux.sh
git diff --check
git status --short --branch
```

Use the named selector for the red run, each mutation and the final run. The existing viewport and theme tests write historical captures, so run those two full files in an isolated temporary copy of `integrations/t3/desktop-ui/` at the same relative path under a scratch root, with the same browser environment. Run the following and retain the transcript.

```bash
scratch=$(mktemp -d /tmp/m4-14-regression.XXXXXX)
mkdir -p "$scratch/integrations/t3"
cp -a integrations/t3/desktop-ui "$scratch/integrations/t3/desktop-ui"
node --test "$scratch"/integrations/t3/desktop-ui/tests/{viewport-smoke,theme-contract}.test.mjs
```

The Linux gate already runs both package guards. The existing ZIP content receipt applies to its recorded revision. A fresh archive is outside this slice.

## Negative controls and receipt

Run each mutation once in an isolated scratch copy of the final UI and test. Require a nonzero test result with the named behavior assertion. Preserve the final candidate for an unmutated green rerun.

1. Delete the new coarse-pointer visibility rule in `styles/app.css`. The pre-contact touch hit-target assertion must fail on an unfocused row.
2. Render `host.friendlyName` unconditionally in `computeDisplayLabels` in `js/fixtures.js`. The two Working card label checks must reject the missing suffixes.
3. Resolve the hover card's thread in `showHoverCard` in `js/main.js` by local thread ID alone, taking the first match. In the remote Working case this must fail the composite identity or offline status assertion even though both rows share `thread-0001`.

Record base and tested SHA, dirty state and patch digest, runner versions, exact commands and exits, a group/input/identity result table and mutation failure excerpts. Capture a coarse-pointer remote card and the renamed card. Keep logs and captures at the artifact path above and include compact observed values in the receipt. Hand back the diff and receipt for independent verification.

Evidence covers Linux Chromium, browser focus, emulated touch and a fixture rename across reload. M4-14 stays Partial pending packaged Windows runtime, real keyboard and OS high-contrast checks where applicable, physical touch, and live host rename and remote identity on enrolled devices. This run uses zero native harness credentials, physical phones, relay or FCM, and does not qualify any Windows package.
