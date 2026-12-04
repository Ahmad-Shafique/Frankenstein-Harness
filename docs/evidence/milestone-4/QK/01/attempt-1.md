# QK · Kimi Desktop capability probe · attempt 01

**Card:** QK (MILESTONE-4-PARALLEL.md) · **Attempt:** 01 · **Base:** `25b8100` · **Branch:** `m4/QK-01`
**Date:** 2026-12-04 · **Worker:** ZCode worker 5 · **Mode:** read-only probe of an external commercial product; no sign-in attempted, no purchases, no interactive wizard clicks. Install was performed because the supplied installer is this milestone's designated artifact and the host is the authorized build machine.

## 1. Assignment

Probe the supplied **Kimi 3.2.29** desktop product: identify which Kimi product/edition it is, which integration/pairing surfaces it supports, whether session identity is observable, and whether a task created in the desktop can round-trip through our client. Deliver the exact unanswered operation and unblock criteria for **D4** (`integrations/t3/drivers/kimi-desktop/`), plus disposable-task probe steps.

## 2. Product identification

**Conclusion: the supplied installer is the "Kimi" desktop app — the Kimi Work desktop client (Work + Chat modes) — not Kimi Code Desktop and not the Kimi Code CLI.**

Evidence:

- Installer version metadata: `ProductName="Kimi"`, `ProductVersion=3.2.29`, `FileVersion=3.2.29.38`, copyright "Moonshot AI". Build **3.2.29 (2026-11-26)** exists only in the Kimi Work release-notes series (3.1.6 → 3.2.30) at <https://www.kimi.com/en/help/kimi-work/release-notes> (accessed 2026-12-04); that page's download link is kimi.com/products/kimi-work.
- Product comparison page <https://www.kimi.com/en/help/others/product-comparison> (accessed 2026-12-04): **Kimi Work** = "A local Agent for knowledge workers (desktop)", platforms "Mac / Windows client", two modes — "Work" (agent mode for deliverables) and "Chat". **Kimi Code** = CLI and VS Code extension; **Kimi Code Desktop** is documented separately under kimi.com/code/docs with Windows download named `KimiCode-win-x64.exe` (accessed 2026-12-04) — a different binary name from this installer (`kimi_3.2.29--downloadid-…`).
- Installed app confirms Work-mode identity: state dir contains `kimi-agent/` workbench scripts (`kimi-apps-desktop-env.cjs`), `studio-settings.json` with Work-mode settings (`keepAwakeMode`, `selectionToolbarEnabled`, `launcherEnabled`), `skills/`, `webbridge-extension/`, `slides-pptx-decks/`; `main.log` flags `enterpriseWorkspace`, `thirdPartyApps`, `generativeUI`.
- Internal build docs in the package (`resources/resources/builtin-skills/README.md`, in Chinese) call the product **kimi-desktop** with the **daimon** agent kernel ("daimon 内核") delivered as `daimon-bundle`, a plugin market (`kimiPlugin.installPlugin`), and managed built-in skills `kimi-webmcp` and `pptx-surgical`.
- Runtime: Electron 43.7.7 / Node 24.21.0 / Chrome 150.0.7871.250 (`main.log` SessionStart record; `LICENSE.electron.txt` present).
- Publisher: updater config `resources/app-update.yml` names 北京月之暗面科技有限公司 (Beijing Moonshot AI Technology Co., Ltd.), update feed `https://kimi-img.moonshot.cn/app/upgrade/`. NOTE: during the probe the in-app updater was already downloading 3.2.30 — verify the installed version before any future probe.

## 3. Installer digest and metadata

| Property | Value |
|---|---|
| File | `F:\Harnesses\kimi_3.2.29--downloadid-0c1741898009804300be313f0cc0bbdb2c.exe` |
| Size | 449,828,288 bytes |
| SHA-256 | `2AFD2550EEC778C9BC0F01632AD3A2BDC6B344789B4A7CE847F6491640CD9BEF` |
| FileVersion | 3.2.29.38 (ProductVersion 3.2.29) |
| Authenticode | **Valid**, signer CN/CN private organization, serial `91110108MACG2KBH8F`, timestamped DigiCert SHA256 RSA4096 (2026 responder) |
| Family (strings) | `findstr /m` matches for `Inno Setup` and `TSetupForm`; no `Nullsoft`/`NullsoftInst`/`Squirrel` match |
| Family (behavior) | **NSIS-style**: ignores Inno flags, honors `/S` and `/D=<dir>` (see transcript below). Do not trust the embedded Inno strings; use `/S`. |

## 4. Install attempt transcript (per-user, no sign-in)

1. **Attempt 1 — Inno-style silent:** `installer.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR="C:\Users\Daemon\AppData\Local\Programs\Kimi"`. The flags reached the process (verified via `Win32_Process.CommandLine`) but the installer **showed a visible "Choose Install Location" wizard** (screenshot `artifacts/install-wizard-choose-location.png`, captured via PrintWindow) that honored `/DIR` as the pre-filled destination ("Space required: 1.2 GB"). No files had been copied yet (no install dir, no `is-*.tmp` extraction dirs). Killed the installer process (PID 12224) — the only process that probe started — leaving a clean state.
2. **Attempt 2 — NSIS-style silent (success):** `installer.exe /S /D=C:\Users\Daemon\AppData\Local\Programs\Kimi` (`/D` last, unquoted). Process exited within ~25 s with no window; install completed per-user.
3. **Result:** `C:\Users\Daemon\AppData\Local\Programs\Kimi\Kimi.exe` (239 MB, FileVersion 3.2.29.38) + `Uninstall Kimi.exe` (NSIS uninstaller); `resources\app.asar` (239 MB), `resources\restic\`, `resources\gateway.asar`, `kimi-webbridge.exe`, `kimiim-cli.exe`, `KimiShareTarget.msix`, bundled portable agent toolchain archives `daimon-{core,git,python,uv}.tar.gz` (SHA-256 manifest in `artifacts/daimon-package-manifest.json`). Total ≈ 329 MB program files (wizard estimated 1.2 GB with provisioned runtime).
4. No account wall in the installer; no credentials were ever entered. **No sign-in performed at any point.**

## 5. Launch probe (fresh isolated state)

- Launched `Kimi.exe --user-data-dir=F:\Harnesses\kimi-probe-state-01` (new empty dir). The switch **was honored**: 37 items created under that dir (`kimi-agent/`, `bridge-store/`, `remote-control/`, `logs/`, IndexedDB, …) and `%APPDATA%\Kimi` was never created → disposable-state runs are possible for D4.
- Processes: 10 × `Kimi` (root + 9 Chromium children), all `C:\Users\Daemon\AppData\Local\Programs\Kimi\Kimi.exe` (inventory: `artifacts/kimi-process-inventory.txt`). Main window title **"Kimi"** (1215×809 at (160,7)); main-process session GUIDs logged per launch in `diagnostics/session-history.json` (`artifacts` excerpt in log head).
- **Screenshot limitation (honest record):** pixel captures of the main window could not be obtained from this shell session. PrintWindow (with and without `--disable-gpu`) returns blank white frames (`artifacts/kimi-main-window-printwindow-capture.png`); full-screen CopyFromScreen shows only wallpaper with no taskbar (`artifacts/kimi-main-window-fullscreen-capture.png`) — the window enumerates (hwnd 394744, visible, not iconic) but does not composite onto the capture surface of this tool session's desktop (likely a different virtual desktop / non-input desktop context). UIAutomation exposed only the native frame, no Chromium content (`artifacts/uia-window-tree.txt`). The renderer was demonstrably alive and working throughout (IPC `kimi-agent:host-covered-get` / `get-status` / `auth-proxy` every second in `main.log`), so the white frames are a capture artifact, not a dead UI. The wizard dialog (plain Win32) captured fine.
- What is observable without sign-in (from logs/state, `artifacts/main-log-head.txt`, `main-log-keylines.txt`):
  - Renderer pages `app://localhost/kimi-agent.html` and `app://localhost/launcher.html` load; a global launcher panel (hotkey **AltRight**) is registered.
  - **Hard account wall:** `daimon rpc capabilities.get blocked: session=logged_out (manager=idle)`; `TokenStore: No refresh_token available, user needs to re-login`; membership/plugin services return `[unauthenticated]` (ConnectError code=16). No workspace/task UI, task identity, or pairing code is reachable pre-sign-in.
  - Backend endpoints: `kimiUrl=https://www.kimi.com` → region `overseas` → `https://www.kimi.ai`; bridge `wss://www.kimi.com/api-claw/bots/agent-ws`; API host `…/api-claw` (Claw-linked account services).
  - Local agent runtime: share dir seeded to `C:\KimiData\daimon-share` on first run; `C:\KimiData\daimon-bundle` extraction pending (happens on provision when used).
- Closed cleanly: `Stop-Process` on the probe-started Kimi processes; verified **0 remaining**. The mid-flight vendor auto-update download (3.2.30) was interrupted; it resumes on next launch. The installation is left in place for D4.

## 6. Documented / discovered integration surfaces

| Surface | Finding | Source |
|---|---|---|
| **Remote control (phone/second client → desktop)** | Present in this exact build (3.2.5 added it; 3.2.27 improved pairing; 3.2.29 fixed "permission sync between desktop and mobile remote control"). **Enabled by default on first run**: fresh-state `remote-control/store.json` = `{v:2, installationId:0452a5a0-…, enabled:true, devices:[]}`. Vendor docs (Kimi Code Desktop doc set, same mechanism family): enable in Settings → Remote Control → app shows **QR code + access link**; remote page signs in with **the same Kimi account**; remote sessions get "essentially the same capabilities as local ones" (send tasks, continue conversations, watch tool calls, **approve/deny**, stop) while execution stays on the desktop. | Release notes <https://www.kimi.com/en/help/kimi-work/release-notes>; remote-control doc <https://www.kimi.com/code/docs/en/kimi-code-desktop/remote-control.html>; probe state file `artifacts/state-remote-control-store.json` (all accessed/fetched 2026-12-04) |
| **OS deep links** | `HKCU\Software\Classes\kimi` and `kimi-work` are registered `URL Protocol` handlers → `"…\Kimi\Kimi.exe" -- "%1"`; plus `Kimi.Document` file association. Payload grammar undocumented and unverified in this attempt (never invoked, per no-sign-in/no-side-effect discipline). | Registry query 2026-12-04 (transcript in receipt; classes checked under HKCU, none in HKLM) |
| **Internal app protocols** | `app://`, `kimi-preview://`, `kimi-pdf://`, `kimi-media://`, `kimi-model://`, `kimi-attach://`, `kimi-widget://`, `daimon-widget-resource://`, `daimon-resource://` (in-app resource/page routing, not external APIs). | `main.log` head |
| **Local agent runtime (daimon)** | Desktop-hosted agent kernel with local skills root, plugin market, MCP via plugins (release notes 3.2.6/3.2.21 show MCP service handling), bundled portable python/git/uv. All capability RPC **blocked while logged out**. | Package resources + `main.log` |
| **T3 Kimi ACP adapter** | Targets the **Kimi Code CLI** (`~/.kimi-code` sessions, `kimi acp`) — a different runtime from this desktop app. Not a route into the desktop product. | <https://github.com/pingdotgg/t3code/blob/9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb/packages/provider-acp-registry/src/server/kimiAcp.ts> (accessed 2026-12-04) |

**Session identity observed:** app-level launch `sessionId` GUIDs (`diagnostics/session-history.json`); persistent `installationId` GUID for remote control; daimon session state `logged_out`. **No native task/thread IDs observable without a signed-in session.**

## 7. Conclusion for D4

- **First route to exercise (per the M4 strategy table): same-account Remote Control.** It is the only documented round-trip surface of this exact desktop product: an external client that (a) is signed in to the same Kimi account and (b) holds the desktop's pairing QR/access link can create tasks, continue conversations, approve decisions and stop work, with execution staying on the desktop host. This matches M4-09's "start from an existing desktop task, send a follow-up here, observe it there".
- The **Kimi ACP route is not the desktop route**: it manages Kimi Code CLI sessions. Useful as a separate managed mode, but it cannot satisfy "identity with the requested desktop" for M4-09.
- `kimi://` / `kimi-work://` deep links are the secondary candidate (client → desktop) but their payload semantics are undocumented; verify only after sign-in (they may just open the app/login).
- **Proven by this probe:** product identity (Kimi Work desktop "Kimi" 3.2.29), silent per-user install method (`/S /D=`), disposable state isolation (`--user-data-dir`), remote-control feature present and enabled by default with a persistent installationId, deep-link protocols registered, hard account wall pre-sign-in, renderer/IPC liveness evidence.
- **Missing for a live round-trip:** a signed-in desktop session, the pairing QR/access link, native task IDs, and both-direction observation incl. an approval decision — all post-sign-in operations.
- **Precise unanswered operation:** "create a disposable task in the Kimi desktop and follow it up from our client, observing the same task in both directions" — **blocked: requires a signed-in Kimi account on the desktop product (remote control additionally requires a membership tier that includes Kimi Code benefits per vendor docs)**. **Unblock:** the user provides an account and approves interactive sign-in on this machine (probe never signs in on its own), then D4 executes `probe-steps.md`.

## 8. Blockers and unblock criteria

| # | Blocker | Unblock |
|---|---|---|
| 1 | Desktop session is signed out; every task/capability RPC is blocked (`session=logged_out`) | User supplies a Kimi account and approves a one-time interactive sign-in on this host |
| 2 | Remote-control pairing (QR/access link) is only displayed in Settings after sign-in; remote page requires same-account sign-in and a membership tier including Kimi Code benefits | Signed-in account with qualifying membership; retrieve QR/link from Settings → Remote Control during the D4 session |
| 3 | Pixel screenshots of the Electron window unobtainable from the automation shell (composited on another desktop) | Run the D4 probe on the interactive desktop with a normal screenshot tool, or accept log/IPC-based evidence (recorded here) |
| 4 | Deep-link payload grammar (`kimi://`, `kimi-work://`) undocumented | Post-sign-in capture of issued links from the desktop UI |
| 5 | In-app auto-updater had begun downloading 3.2.30 | Re-verify installed version at the start of the D4 session |

## 9. Artifact index (`artifacts/`)

- `install-wizard-choose-location.png` — the wizard that ignored `/VERYSILENT` (per-user destination pre-filled from `/DIR`)
- `kimi-main-window-printwindow-capture.png`, `kimi-main-window-fullscreen-capture.png` — the documented capture-artifact frames (white / wallpaper-only)
- `uia-window-tree.txt` — UIA frame-only dump; `kimi-process-inventory.txt` — full process tree with command lines
- `main-log-head.txt`, `main-log-keylines.txt` — protocol registrations, endpoints, account-wall errors, launcher hotkey
- `state-remote-control-store.json`, `state-daimon-storage.json`, `state-studio-settings.json`, `state-bridge-preferences.json`, `launch-sentinel.json` — fresh-state files proving feature presence and enabled-by-default remote control
- `app-update.yml`, `daimon-package-manifest.json`, `builtin-skills-readme.md` — package-internal product/runtime evidence
