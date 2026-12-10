# Plan LX-04 · Port the 8 retained M3 desktop utility views into shared web drawers

- **ID:** `LX-04`
- **One observable outcome:** Every toolbar capability present in Windows `M4DesktopWindow.cs:87-96` (`Planning`, `Usage`, `Sessions` + timeline, `Changes`, `Readiness`, `Project models`, `Application models`, `Switch model`, `Browser assistance`) works inside `integrations/t3/desktop-ui/` through typed `M4Bridge` operations against the real `.NET 9` Coordinator, verified by headless Chromium tests on Linux (and immediately usable on Windows too).
- **Why now:** Full Linux parity requires more than the M4 review inbox — Windows `src/Desktop/` still ships 1,705 LOC of WPF sub-windows/panels (`PlanningWindow`, `UsageWindow`, `M4SessionHistoryWindow` + `WorkspaceTimeline`, `ChangesPanel`, `ReadinessPanel`, `ProjectModelsWindow`, `SwitchModelWindow`, `AssistanceWindow`). Rebuilding them as accessible HTML/CSS drawers inside `integrations/t3/desktop-ui/` achieves 100% Linux parity AND resolves `AF-15`'s split-brain WPF chrome on Windows in one pass.
- **Dependencies:** Requires `LX-01` (`src/M4Bridge`) and `LX-03` (for the Markdown skill file-picker IPC in `Planning`; headless tests mock the picker).
- **Size:** 10–14 files, ~1,100–1,450 LOC (C# bridge handlers + JS/CSS drawers + tests).

## Write boundary

May create or modify only:

- `src/M4Bridge/UtilityCommands.cs` (new typed bridge handlers for the 8 utility surfaces)
- `src/M4Bridge/M4BridgeCore.cs` (dispatch `utility.*` messages)
- `integrations/t3/desktop-ui/index.html` (host utility toolbar / drawer mount point)
- `integrations/t3/desktop-ui/styles/utility-drawers.css` (new, themed with `tokens.css` variables + `forced-colors` support)
- `integrations/t3/desktop-ui/js/utilities/**` (new modules: `drawer-host.js`, `planning.js`, `usage.js`, `sessions.js`, `changes.js`, `readiness.js`, `models.js`, `switch-model.js`, `assistance.js`, `README.md`)
- `integrations/t3/desktop-ui/js/main.js` (wire utility toolbar triggers + U1 focus-return stack)
- `integrations/t3/desktop-ui/tests/utility-drawers.test.mjs` (new headless Chromium test suite)
- `src/Desktop/Desktop.csproj` (automatic via existing `js\**\*` and `styles\**\*` wildcards — verify via `audit-desktop-package.sh`!)

Must not break any existing assertion in `viewport-smoke.test.mjs`, `theme-contract.test.mjs`, `local-gateway.test.mjs`, or `eng/audit-desktop-package.sh`.

## Ordered steps

1. **Expose a closed typed utility command set in `src/M4Bridge/UtilityCommands.cs`:**
   - Do **not** expose an arbitrary raw-command pass-through from JS to Coordinator; expose a closed allowlist of typed operations matching the exact commands the 8 WPF windows send today:
     - `utility.planning.get` (`/status`) & `utility.planning.update` (deadline, worker limit, skill preview/unload, direct instructions — matching `PlanningWindow.cs`)
     - `utility.usage.get` (`/usage`, filters — matching `UsageWindow.cs`)
     - `utility.sessions.list` (`/sessions [filter]`) & `utility.sessions.get` (`/session <runId> <cursor>` — matching `M4SessionHistoryWindow.cs`)
     - `utility.changes.get` (`/changes` — matching `ChangesPanel.cs`)
     - `utility.readiness.doctor` (`/doctor`) & `utility.readiness.handoffPreview` (`/handoff preview` — matching `ReadinessPanel.cs`)
     - `utility.models.get` (`/models` or `/app-profile`) & `utility.models.save` (profile save — matching `ProjectModelsWindow.cs`)
     - `utility.switchModel.apply` (active run model switch — matching `SwitchModelWindow.cs`)
     - `utility.assistance.status` & `utility.assistance.action` (`start`/`takeover`/`release`/`reconnect`/`observe`/`capture`/`stop` — matching `AssistanceWindow.cs`).
   - Validate all arguments in `src/M4Bridge` before forwarding over `FixtureClient.SendAsync`.
2. **Build shared drawer host & accessibility wiring (`integrations/t3/desktop-ui/js/utilities/drawer-host.js`):**
   - Use U1's existing `focus-return-stack.js` and `announcer.js` so opening/closing any utility drawer with `Esc` or Close restores focus to the invoking toolbar button, keeps the selected thread/scroll/draft intact (`MILESTONE-4.md:14`), and respects Light/Dark/`forced-colors`/200% zoom (`tokens.css`).
3. **Implement the 8 utility views in two crisp groups:**
   - **Read-only inspection drawers:** `sessions.js` (filterable active/archived list + Conversation/Activity/Plan replay timeline matching `WorkspaceTimeline.cs`), `changes.js` (staged/unstaged/untracked list + bounded diff), `readiness.js` (Run Doctor + Handoff Preview), `usage.js` (run/project usage table and totals).
   - **Action/configuration drawers:** `planning.js` (delivery target, worker limit, direct instructions, Markdown skill preview invoking `window.fhDesktop?.pickMarkdownSkill` with `<input type="file" accept=".md,.markdown">` fallback in browser mode), `models.js` (Project & Application model profile editors), `switch-model.js` (active run route switcher), `assistance.js` (loopback URL/transfer-root/send-origin form + 7 ownership controls + 1s polling while open).
4. **Verify static asset packaging & browser contracts:**
   - Ensure every new `.js`/`.css` file lives under `integrations/t3/desktop-ui/{js,styles}` so `eng/package/package.py verify-ui` and `eng/audit-desktop-package.sh` automatically include and hash-verify them with zero manual copy lists.
   - Add `integrations/t3/desktop-ui/tests/utility-drawers.test.mjs`: starts real `Coordinator` + `LinuxHost` (from `LX-01`), opens all 8 drawers in headless Chromium (both Light and Dark themes, plus 420×640 narrow width), executes one Coordinator round-trip per drawer (`/status`, `/usage`, `/sessions`, `/changes`, `/doctor`, `/handoff preview`, `/models`, `/assist`), verifies Esc focus-return, and confirms zero WCAG AA contrast regressions or console errors.

## Verification command (must fail on negative controls)

```bash
# 1. All 8 utility drawers end-to-end against real Coordinator in headless Chromium
PATH="$HOME/.dotnet:$PATH" \
C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome \
C1_BROWSER_NO_SANDBOX=1 \
node --test integrations/t3/desktop-ui/tests/utility-drawers.test.mjs

# 2. Full cross-platform gate (must include updated desktop UI asset closure + all 20 existing browser tests)
PATH="$HOME/.dotnet:$PATH" \
C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome \
C1_BROWSER_NO_SANDBOX=1 \
bash eng/verify-all.sh

# 3. Negative control: request an unlisted raw command through M4Bridge utility endpoint -> must return status="invalid_request"
```

## What this plan does not prove

- Does not prove retiring the legacy Windows WPF dialog `.cs` files (`src/Desktop/*.cs`) on Windows — Windows keeps them until a separate post-parity cleanup verifies the shared drawers inside WebView2 on Windows (`PENDING-WINDOWS`).
- Does not prove live external browser CDP attachment to a real Chrome instance for `AssistanceWindow` beyond loopback fixture tests (`PENDING-DESKTOP-SESSION`).
