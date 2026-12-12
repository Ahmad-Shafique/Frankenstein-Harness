# Forensic Review: Why `retro-neon` Is in a Bad State, How to Finish Alpha, and Missing Engineering Disciplines

- **Repository audited:** `/home/dev/work/retro-neon` (`Frankenstein Harness`)
- **Tested revision:** `a2eb30d2e3a9fadd64ab14b601b1489eea9e0de2` (detached `HEAD` matching `main` / `origin/main`; clean tracked tree; untracked `BRIEF.md` only; zero tracked files modified)
- **Discipline corpus cross-referenced:** `/home/dev/projects/AI-Engineering-Discipline` (all 23 disciplines `01`–`23`, `ROLES.md`, `checklist.md`, `origins.md`, `MAINTENANCE.md`, `AGENTS.md`, `suggested-skill/SKILL.md`)
- **Method:** Direct source, test, script, and CI inspection across `src/`, `integrations/`, `tests/`, `eng/`, `.github/`, and `docs/`; full 601-commit git archaeology; read-only verification (`eng/check-demo.sh`, `eng/check-links.sh`, `eng/check-evidence.sh`, `eng/route-matrix-check.sh`, Node WebSocket header probe, Git ancestry checks). No other repository file was modified; no git state was mutated.

---

## Executive Summary

1. **The central paradox:** On paper, `retro-neon` looks heavily engineered — 601 commits in 21 days, 110,911 LOC across 807 files, zero build warnings, 973 Linux contract checks, and three wave demo pages. **In reality, a user who installs and launches Frankenstein Harness today (Windows, Linux, or Android) cannot run a single real AI coding agent on a real Git repository from the UI.**
2. **The core product is still a 28-line echo stub:** The shipped M4 desktop shell routes every chat prompt to `M4LocalTurnProvider`, which sleeps 120 ms and returns three hardcoded strings while impersonating `Codex`. It opens no workspace, runs no tools, and disables both the harness and model pickers.
3. **Three disconnected engines live inside one repo:** Legacy Engine A (`FixtureJournal` + real DeepSeek/Z.ai HTTP providers + Git worktrees), M4 Engine B (`M4LocalGateway` + canned stub), and orphaned `integrations/t3/` islands (standalone driver scripts with zero callers in `src/`, an Android APK that mounts zero custom UI, and zero-code `connect/` docs) do not form a connected product.
4. **Four scope pivots in 21 days prevented closing Alpha:** Before adopting M1, the repo expanded into 12 rival features (`F01`–`F12`), pivoted to an M3 supervisor + WPF UI, discarded that UI for M4 (20 rows, 5 harnesses, Android APK, cloud relay, FCM — stranded at **1/20 accepted**), and then pivoted again on Dec 10 to a 5-slice Electron Linux port (`LX-01`–`LX-05`), while `docs/PRODUCT.md` still lists *"Is v1 for you alone, a small team, or an external buyer?"* as an open owner decision at commit #601.
5. **The Dec 10 Linux parity sprint (`LX-01`–`LX-05`) was merged in 2h32m with zero independent audit** — and left **Windows CI triply broken** (`packages.win-x64.lock.json` missing `m4bridge`, deleted `Category=WindowsOnly` filter, Linux-only test in cross-platform glob), introduced **four concrete runtime bugs** in `Desktop.Linux`/`LinuxHost` (guaranteed skill-picker crash, tray stop-assistance sending `/status`, broken `--smoke` arg count, `--window-smoke` race + dead-coordinator bypass), and opened a **confused-deputy security hole** (`/__m4_shim.js` leaking the WebSocket bearer token unauthenticated on loopback).
6. **Verification and presentation theater hid the rot:** 68.1% of non-merge commits (368/540) touch zero runtime product code; `docs/` is 55.0% of repository bytes (larger than all code, tests, scripts, and CI combined); new Linux tests are unwired from CI; 24 Linux assertions fabricate `true` on Windows; 10 assertions are reflection/constant tautologies (`nameof(CreateGitFixture) == "CreateGitFixture"`); and `W4.md` + `LX-04.md` cite an unreachable commit SHA (`0c34f24`) that `eng/check-demo.sh` passed.
7. **The fix to reach Alpha v0.1 is subtraction + one real vertical spine:** Lock Alpha scope to local desktop + 2 real harnesses (Codex + DeepSeek), defer Android/relay/FCM/blocked vendor apps, repair CI + the 5 Dec 10 bugs/security flaw in Phase 1, replace `M4LocalTurnProvider` with a real `IM4HarnessRuntime` wired to real workspaces/diffs/approvals in Phase 2, delete duplicated WPF/fake-data UI surfaces, and run an unmocked interactive desktop walkthrough + blind cross-family audit in Phase 3.
8. **Six genuinely new disciplines (plus two admitted `MAINTENANCE.md` deferred candidates and five targeted extensions)** emerge that `/home/dev/projects/AI-Engineering-Discipline` (`01`–`23`) does not yet have: **Scope-Gate Before Horizontal Fan-Out**, **Stub Quarantine & Expiry**, **Cross-Platform Parity & Zero Fake Passes**, **Typed Cross-Process Seam Contracts**, **Single Control Plane & Derived State**, and **Auto-Discovered Tests & Anti-Tautology Ratchets**, alongside admitting *"Review and verify are two gates"* and *"The codebase is the prompt"*.

---

## 1. Why Is the Repo in Such a Bad State?

The repository is not failing because individual files are poorly written — `src/Core`, `src/Providers/OpenAiCompatibleConnection.cs`, `M4ThreadCoordinator`, `M4EnvironmentRegistry`, and `integrations/t3/drivers/codex/codex-driver.ts` contain real, disciplined engineering. It is in a bad state because **seven structural pathologies compounded across 21 days of high-velocity multi-agent iteration**.

### 1.1 The Core Product Is Still Hollow: A Polished Shell Around a 28-Line Stub

When a user launches Frankenstein Harness normally (`liveMode = Boolean(vscode) && !demoMode` in `integrations/t3/desktop-ui/js/main.js:220`) on either Windows WebView2 or Linux Electron, here is what actually happens in source code:

- **Every prompt hits a hardcoded 3-string stub:** `src/Coordinator/Program.cs:23,29` starts `FixtureServer` with `enableM4LocalGateway: true`, constructing `M4LocalGateway` with the default `M4LocalTurnProvider` (`src/Coordinator/M4/LocalGateway/M4LocalGateway.cs:49`). `src/Coordinator/M4/LocalGateway/M4LocalTurnProvider.cs:3-28` explicitly documents *"It executes no tools and opens no workspace"* and returns:
  - `"I received your request: {prompt}"`
  - `" I checked it with the local deterministic route."`
  - `" This response is complete and ready for review."`
- **It impersonates Codex while hardcoding one fake route:** `M4LocalGateway.cs:21-22,250` sets `HarnessInstanceId = "m4-local-deterministic"`, `ModelId = "m4-local-deterministic-v1"`, and `HarnessKind = M4HarnessKind.Codex`, with `ChangedFilesCount: 0, ArtifactsCount: 0` (`M4LocalGateway.cs:184-185`) and `_workspacePath = Path.Combine(coordinatorDirectory, "m4-local")` (`M4LocalGateway.cs:46-48`).
- **Workspace, harness, and model selection are disabled or fake:**
  - The workspace switcher in `integrations/t3/desktop-ui/index.html:27-28` hardcodes `"Acme Studio"`; clicking it (`main.js:2064`) toasts `"Single workspace in the fixture client"`.
  - Both `#harness-picker` and `#model-picker` are explicitly disabled in live mode (`main.js:1099-1100`: `els.harnessPicker.disabled = store.localMode; els.modelPicker.disabled = store.localMode;`). In demo mode, confirming a switch (`main.js:1578-1588`) mutates in-memory JS fields and never calls the bridge.
  - `M4LocalGateway.ExecuteAsync` (`M4LocalGateway.cs:95-108`) supports only 9 operations; there is no `workspace.select`, `model.list`, `switch_model`, `switch_harness`, `read.update`, or `review.recover`. Even `M4ThreadCoordinator.ExecuteCommand` (`M4ThreadCoordinator.cs:1151`) throws `NotSupportedException` for `M4CommandKind.SwitchModel`.
- **Approvals cannot be triggered and approval does not resume work:**
  - `M4ThreadCoordinator.RecordDecisionRequested` (`M4ThreadCoordinator.cs:437`) has **zero production callers in `src/`**. The only reachable pending decision in `M4LocalGateway` is `recovery_decision_requested` created by clicking Stop (`turn.interrupt`).
  - Even then, `M4ThreadCoordinator.ResolveDecision` (`M4ThreadCoordinator.cs:584,610`) copies `var activeRunning = thread.ActiveWorkRunning;` (which is `false`) and never sets it to `true` when `approved == true` — contradicting both `M4Contracts.cs:1160` (`ApproveDecision => M4ThreadGroup.Working`) and `main.js:352` (which announces `t1-working`).
- **The `Details` drawer shows hardcoded fake data even in live mode:** `main.js:1697-1810` falls back to a fake `src/session/protocol.cs` TypeScript diff (`summarize(rows: Row[]): RegionTotals`), hardcoded timestamps (`13:09`, `13:10`, `"Tool: read ledger rows"`, `"seq 33"`), and hardcoded plan steps (`"Write verified.csv"`).
- **Boot still fails if offline K0 test fixtures fail to load:** `main.js:2176` unconditionally calls `await loadFixtures()` (30 test JSON files) before starting live mode.

### 1.2 Three Disconnected Engines and Triple-UI Split-Brain

Instead of one cohesive system, `retro-neon` contains **three isolated codebases living in the same repository**:

| Layer / Engine | Where It Lives | What Actually Works | Why It Doesn't Connect to the Product |
|---|---|---|---|
| **Engine A (M1–M3 Legacy)** | `src/Infrastructure/FixtureJournal/` (30 modules, ~6.4k LOC), `src/Providers/` (547 LOC), `ProjectPlanningWorkflow`, `ProjectExecutionWorkflow`, `ExtensionRuntime`, `AssistanceRuntime` | Real HTTP/SSE DeepSeek & Z.ai providers, real Git worktrees, real usage ledger, real Docker sandbox, slash commands. | Driven **only** by Engine A slash commands and the 8 utility modals/drawers. `M4LocalGateway` takes zero references to `FixtureJournal`, `ProviderCommands`, `ExtensionRuntime`, or `DockerSandboxBackend` (`M4LocalGateway.cs:43`, `FixtureServer.cs:57,191-203`). The M4 UI has no button to select a project or start a `FixtureJournal` run, so **all 8 LX-04 utility drawers open empty/disabled in a real desktop session**. |
| **Engine B (M4 Review Inbox)** | `src/Coordinator/M4/{LocalGateway,Threads,Reading,Environments}/` (~3.8k LOC), `src/M4Bridge/` (989 LOC), `src/LinuxHost/` (572 LOC), `src/Desktop.Linux/` (1,026 LOC), `integrations/t3/desktop-ui/` (13.5k LOC) | Polished inbox UI, durable `m4-threads.json`/`m4-reading.json`/`environments.json`, local pipe/WebSocket bridge, settle/undo state machine. | Hardwired to `M4LocalTurnProvider` (3 canned strings). Most of `M4EnvironmentRegistry` (`RegisterViewer`, `ApproveViewer`, `RevokeViewer`, `RenameHost`, `DispatchCommand`), `M4ReadingCoordinator` (`RecordRead`, `JumpToLatest`, `RecoverReview`), and `M4ThreadCoordinator` (`RecordDecisionRequested`, `RequestChanges`, `ExecuteCommand`) have **zero production callers in `src/`**. |
| **Engine C (Orphaned `integrations/t3/` Islands)** | `integrations/t3/drivers/` (4,669 LOC), `integrations/t3/android/` (8,576 LOC), `integrations/t3/connect/` (132 LOC), `integrations/t3/host/` (588 LOC) | Standalone Codex JSON-RPC client (`codex-driver.ts`), pure-TS state/notification models, offline vector tests. | **Zero runtime callers from `src/` for any driver.** Claude live transport unconditionally throws (`drivers/claude/src/transport.ts:258-276`); DeepSeek driver (`deepseek-acp-driver.ts`) is a config builder + 1 error matcher referencing an upstream T3 class not in this repo; Kimi (`route-assessment.mjs`) is a 4-boolean checklist; `drivers/zcode/` does not exist. Android `tsconfig.json:16` excludes `"src/components/**"` (all 11 `.tsx` files, 1,771 LOC), `package.json` has zero RN/Expo deps, and `apply-frankenstein-harness-overlay.ps1` copies **zero** files from `android/ui` or `android/notifications` into the APK (retaining `relyingParty: "clerk.t3.codes"` and `iosBundleIdentifier: "com.t3tools.t3code"` in `frankenstein-harness-identity.patch:13,16,27,30`). `connect/` and `host/` contain **only Markdown**. Zero remote network listener exists anywhere in `src/`. |

On top of the backend split-brain, **Windows Desktop now suffers from triple-UI split-brain**: `src/Desktop/M4/Host/M4DesktopWindow.cs:87-97` still renders a 10-button native WPF toolbar opening 8 imperative WPF dialogs (`PlanningWindow`, `UsageWindow`, `M4SessionHistoryWindow`, `ChangesPanel`, `ReadinessPanel`, `ProjectModelsWindow`, `SwitchModelWindow`, `AssistanceWindow` — ~1,800 LOC) directly above WebView2 rendering `index.html:108-118`'s duplicate 9-button HTML `#utility-toolbar`, alongside a third `#drawer` ("Details") showing fake ledger fixtures. Meanwhile, `ExtensionRuntime.cs:233,254,307,331,376` has zero callers for tool dispatch (`L630` literally prints `"invocation is unavailable"`), `ExtensionImport.FromMcpConfiguration` (`L75-113`) produces tool contributions missing `ToolName`/`ToolSchema` that `/extension enable` (`L503`) permanently blocks, and `RemoteExecutionAdapters.cs` (221 LOC) has zero callers in `src/Coordinator/`.

### 1.3 Unchecked Scope Explosion Across 21 Days and 601 Commits

Full commit archaeology (`3c4266a` on 2026-11-19 to `a2eb30d` on 2026-12-10) shows a textbook **breadth-before-closure spiral**:

| Phase | Dates (2026) | Commits (Non-Merge / Merge) | Touches `src/` or `integrations/` | What Happened |
|---|---|---:|---:|---|
| **1. Original Release ("M1": M0–M5)** | Nov 19–24 | 174 / 1 | 63 | Built Windows WPF + Coordinator + DeepSeek/Z.ai + CSV Git worktrees; signed 14/14 on `edf6341`. Actually ran end-to-end on DeepSeek. |
| **2. Expansions F01–F12 ("M2")** | Nov 24–26 | 112 / 2 | 37 | Before consolidating v1, bolted on **12 capabilities borrowed from 8 rival tools** in 2.7 days, growing `FixtureJournal.cs` into a 5,044-LOC God Class with stubs/fakes (`AF-07`, `AF-13`). |
| **3. Milestone 3** | Nov 27–Dec 3 | 38 / 0 | 14 | Built unattended multi-agent supervisor + WPF UI redesign modeled on T3 v0.1.13 + DeepSeek; signed 14/14 on `62e7c04` — then **immediately abandoned that UI on the same day**. |
| **4. M4 Plan & Execution (r1–r7)** | Dec 3–8 | 176 / 34 | 54 | Exploded across 7 plan revisions to **20 rows, 21 parallel cards, 5 external harnesses, 650 design screenshots, WebView2 shell, browser client, native Android Expo APK, cloud relay, and FCM**. Ended at **1/20 accepted**, four-way disconnection (`AF-01`), and repeated Windows launch failures (`C1/03`, `C1/06`–`C1/09`). |
| **5. Audits 1 & 2 + Remediation Waves** | Dec 8–9 | 31 / 18 | 13 | Audit 1 logged `AF-01`–`AF-24`; Audit 2 found 13/21 fixes premature + 6 new bugs (`AF-25`–`AF-30`). Linux Gates Wave + Wave 2 fixed internals, tests, and hygiene. **0 M4 acceptance rows moved.** |
| **6. Presentation Audit + Linux Parity (`PL-01`, `LX-01`–`LX-05`)** | Dec 10 (3h10m) | 9 / 6 | 4 | Pivoted to full Linux desktop parity (`M4Bridge`, `LinuxHost`, Electron shell, 8 web drawers, `.tar.gz`/`.deb`) on top of the same 28-line stub. **0 M4 acceptance rows moved.** |
| **TOTAL** | **21 days** | **540 / 61 (601)** | **185** | **1/20 M4 rows accepted; 0 real harnesses wired to UI; v1 user/scope still undecided (`PRODUCT.md:79-86`).** |

### 1.4 The Dec 10 Speed-Run (`LX-01`–`LX-05`): Unaudited Merges That Broke Windows CI, Shipped 4 Runtime Bugs, and Opened a Security Hole

All six Dec 10 slices (`PL-01`, `LX-01`–`LX-05`) were committed and merged in **2 hours 32 minutes** (`12:55`–`15:27`), with `Hermes code manager` merging each branch **1 to 5 seconds** after the worker commit (`fba3c63`, `5a3ca5e`, `236b936`, `13136d1`, `fd37aac`, `51279dc`) and **zero independent audit**. That rush left concrete breakage on `HEAD`:

1. **Windows CI (`windows-package-smoke`) and `eng/verify.ps1 -Scope All` are triply broken right now:**
   - **NU1004 lockfile breakage:** `LX-01` added `M4Bridge` to `src/Desktop/Desktop.csproj:10` and updated `src/Desktop/packages.lock.json:20`, but left `src/Desktop/packages.win-x64.lock.json` without `m4bridge`. Both `eng/package.ps1:85` (called by `.github/workflows/ci.yml:105`) and `eng/package-linux.sh:84` run locked `win-x64` restore and fail with `NU1004`.
   - **Zero-test filter breakage:** `LX-02` changed `tests/ContractTests/CsvProjectAssertionTests.cs:7` from `Category=WindowsOnly` to `Category=CrossPlatform`, leaving **zero** `Category=WindowsOnly` tests in the repo — yet `.github/workflows/ci.yml:73` and `eng/verify-all.sh:242` still run `--filter Category=WindowsOnly --minimum 1`, guaranteeing `check-trx.py` failure.
   - **Linux-only tests in cross-platform glob:** `integrations/t3/desktop-ui/tests/utility-drawers.test.mjs` is matched by `*.test.mjs` in `.github/workflows/ci.yml:97-98` and `eng/verify-all.sh:250-251`, but requires `process.env.C1_BROWSER_PATH` directly (`:41`, bypassing `browser-test-support.mjs`), hardcodes `"/tmp"` (`:47,56`), opens Linux Unix socket `CoreFxPipe_*` (`:53`), and calls POSIX `process.kill(-pid)` (`:487`). `eng/verify-all.sh:252-253` also unconditionally runs `tests/m4/linux-host/` on Windows.
2. **Four concrete runtime bugs in `src/Desktop.Linux` / `src/LinuxHost` (invisible because Electron never ran once):**
   - **Guaranteed skill-picker crash:** `src/Desktop.Linux/main.mjs:274-285` returns a `string` file path from `fh:pick-markdown-skill`, while `integrations/t3/desktop-ui/js/utilities/planning.js:97-105` requires `{ name, markdown }` and throws `Error("The desktop skill picker did not return Markdown content.")`. `src/Desktop.Linux/tests/preload.test.mjs:29,96` mocked `"/tmp/skill.md"`, masking the mismatch.
   - **Tray "Stop browser assistance" sends `/status`, never `/assist stop`:** `src/Desktop.Linux/main.mjs:230-232` posts `{ type: "send", text: "/assist stop" }` over the bridge. `src/M4Bridge/M4BridgeCore.cs:380-435` (`HandleSendAsync` → `EchoAsync`) ignores `text` completely and sends `/status` to Coordinator instead.
   - **`--smoke` CLI mode always fails:** `src/Desktop.Linux/main.mjs:121` calls `Coordinator send <pipe> /status` (3 args), omitting the required `<id>` GUID (`src/Coordinator/Program.cs:84` requires 4 args: `send <pipe> <id> <command>`), so Coordinator exits 2 and `--smoke` always exits 3.
   - **`--window-smoke` race + dead-coordinator bypass:** `M4BridgeCore.cs:173-184` queues `hello-ack` asynchronously into `LoopbackWebSocketTransport`'s `Channel<string>`, then synchronously fires `HandshakeCompleted`, which calls `_stop.Cancel()` (`LoopbackWebHost.cs:199`) — racing to tear down `WriteLoopAsync` before `hello-ack` flushes. Meanwhile `main.mjs:256` checks only `data.type === "hello-ack"` and ignores `data.echoMode`, so it would pass even on `local-binding` (dead Coordinator).
3. **Confused-deputy loopback security vulnerability (`LX-01`):**
   - `Coordinator` enforces per-user Unix socket isolation (`PipeOptions.CurrentUserOnly` / `SO_PEERCRED`). `src/LinuxHost/LoopbackWebHost.cs:158-172` protects `/__m4_ws` with a 32-byte CSPRNG `_token` and `Origin` check — **but `LoopbackWebHost.cs:117-122,205-245` serves `/__m4_shim.js` with the raw `_token` embedded in plaintext JS**, with zero authentication, zero `Cross-Origin-Resource-Policy: same-origin`, zero `Sec-Fetch-Site` check, and before the HTTP method check (`POST /__m4_shim.js` also returns 200 + token). Any local user or cross-origin `<script src="http://127.0.0.1:<port>/__m4_shim.js">` can read `window.__m4Shim.socket.url` and hijack the victim's `CurrentUserOnly` Coordinator socket. Additionally, `ReadRequestAsync` (`L275-303`) reads 1 byte at a time with no timeout or connection cap (trivial Slowloris), and `ParseTarget` (`L317`) leaves `Uri.UnescapeDataString` unguarded.
   - `M4BridgeCore.cs:336-337` also fails to catch `IOException`/`TimeoutException` in `HandleM4Async` (unlike `HandleUtilityAsync:274-281`), hanging `M4LocalGatewayClient` until timeout on pipe outage.
4. **Broken Linux packaging (`LX-05`):**
   - `eng/package-linux-app.sh:428-437` generates a `.deb` with **no `Depends:` field at all** (omitting `nodejs` required by `start-harness.sh:285,305,320`, `.NET 9 Runtime`, `libgtk-3-0`, `libnss3`, `libasound2t64`) and placeholder `Maintainer: <maintainers@example.invalid>`. Even `docs/PORTABLE-LINUX.md:3` forgets to mention that `node` is required!
   - `eng/package-linux-app.sh:140` disables locked restore (`-p:RestoreLockedMode=false`) because no `packages.linux-x64.lock.json` exists.
   - `eng/start-linux-package.sh:96,152` checks for `desktop/Desktop.Linux`, while `package-linux-app.sh:191` ships `desktop/frankenstein-harness`.
   - `PipeNaming` (`src/M4Bridge/PipeNaming.cs`) has **zero callers** in `src/` or `eng/` — Windows `src/Desktop/Program.cs:110` and `eng/start-package.ps1:43` still compute the 92-char legacy name inline.

### 1.5 Verification, Packaging, and Demo Theater

Many green signals in `retro-neon` are **unwired, padded, self-exempting, or factually drifted**:

- **Unwired test suites:** `grep` across `eng/` and `.github/` confirms **zero execution** of `src/Desktop.Linux/tests/*.test.mjs` (20 tests), `eng/package/test_package_linux.py` (2 tests), all 7 `[LinuxOnlyFact]` methods in `tests/ContractTests/LinuxParityContracts.cs` (including `CoordinatorExitRegistryStopsChildrenOnSigterm`), and `CsvProjectAssertionTests` (≥220 checks — skipped on Linux, zero-matched on Windows).
- **24 fabricated green passes on Windows + 10 reflection/constant tautologies:** `LinuxParityContracts.cs:88-100,203-215,263-273,379,485-488` unconditionally returns `true` (`AddMany(...)`) when `!OperatingSystem.IsLinux()`, fabricating 24 passing assertions on Windows for code that never ran. `CsvMetadataChecks()` (`LinuxParityContracts.cs:344-374`) pads the `default` suite count (+45 checks → `928 → 973`) with 10 metadata/tautology checks including `nameof(CsvProjectAssertionTests.CreateGitFixture) == "CreateGitFixture"` (`L367`) without executing a single CSV assertion.
- **Stale count floors & silent fallbacks:** `eng/verify-linux.sh:95`, `eng/verify-all.sh:229`, and `.github/workflows/ci.yml:68` still pin `default >= 251` (not `297`), so all 46 `LX-02` additions could vanish undetected. `M4LocalGatewayContracts.cs:23-27` silently falls back from Unix socket to `RunInProcessAsync` on `SocketError.AccessDenied` while reporting pass. `eng/test-linux-package.sh:154-194` prints `PENDING-XVFB` and exits `0` (`SUMMARY linux-package-smoke=PASS`) when `DISPLAY` is unset.
- **In-tree build pollution & unexported `DOTNET`:** `eng/verify-all.sh` isolates builds to `$VERIFY_TEMP_DIR/dotnet`, yet `tests/m4/linux-host/linux-bridge-journey.test.mjs:23` and `utility-drawers.test.mjs:26` call `dotnet run` directly (writing `src/*/bin` and `src/*/obj` into the repo) and look up `process.env.DOTNET || "dotnet"`, which `verify-all.sh` never exports.
- **ES import closure blind spot:** `eng/package/package.py:250,292,548` matches only `./` imports and skips all `../` parent-relative imports, missing `js/utilities/drawer-host.js:1` (`../accessibility/web/announcer.js`) and all four `js/accessibility/web/*.js → ../core/*.js` edges.
- **Wave demo gate passes broken/drifted claims (`SUMMARY demo=PASS`):**
  - `docs/demo/W4.md:8` and `docs/evidence/milestone-5/LX-04.md:3` cite commit `0c34f24`, which is **NOT an ancestor of `HEAD` and unreachable from every ref** (superseded 3 seconds later by `f6a77ab`, merged at `fd37aac`). `eng/check-demo.sh:238` only regex-checks 7 hex chars, never running `git merge-base --is-ancestor`.
  - `docs/demo/W3.md:27` claims `w3/linux-parity.png` shows the before/after table of the six coordinator seams, and `W3.md:9` says *"the app arrives in W4"*. Inspecting `docs/demo/w3/linux-parity.svg` proves it is a combined W3+W4 KPI slide displaying W4's `0 → 9` panels, `0 → 2 tarball · .deb`, and LX-05's 107 MiB tarball hash — with **no 6-seams table at all**.
  - `docs/demo/W3.md:36` and `tests/m4/linux-host/README.md:9,20` reintroduce hardcoded `/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome` (regressing `AF-20`).
  - Zero of five cards in `W3.md` and `W4.md` quote `docs/PRODUCT.md` (violating `docs/demo/README.md:33-34`), and `eng/check-evidence.sh:50` excludes `docs/demo/` from its size/extension caps.

### 1.6 Paperwork Entropy and Control-Plane Contradictions

Forensic metrics at `a2eb30d` show the process apparatus has overtaken the product:

- **68.1% of all non-merge commits (368 / 540)** touch **zero runtime product code**: 281 commits (52.0%) are pure docs/receipts/ledger/audit commits, plus 87 commits (16.1%) touching only `eng/`, tests, fixtures, or the 1,636-LOC Rust-first meta-build skills that were later deleted (`AF-24`). Only **160 of 601 commits (26.6%)** are product feature/bugfix/parity runtime code.
- **`docs/` is still 55.0% of repository bytes** (`5.26 MiB` across 280 files — larger than `src/` + `integrations/` + `tests/` + `eng/` + `.github/` + root combined at `4.41 MiB`) and already regressed +500 KB after `AF-21`. There are **170 tracked Markdown files** (1.50 MB) written across **17 distinct git author identities**.
- **Active documents contradict each other on basic facts:**
  - **Inverted harness truth:** `docs/contracts/m4/route-capability.json` marks `codex` as `proven` and `deepseek` as `partial` (ACP wire `session/resume` timed out 180 s), whereas `docs/MILESTONE-4.md:109,111` marks `M4-06` (Codex) as `Partial` and `M4-08` (DeepSeek) as the **only `Accepted` row in all of M4**.
  - **Two colliding milestone numbering schemes + phantom M5:** `docs/checkpoints/M0.md`–`M5.md` (System A: Nov 19–25 stages) collides with `docs/evidence/milestone-1..5/` (System B: Product milestones, where M2 has no `MILESTONE-2.md` and `milestone-5/` holds `LX-01..05` receipts created on `m4/lx*` branches with no `MILESTONE-5.md`). `README.md:16-22` scrambles both and erases `F01–F12`.
  - **Governance drift:** `AGENTS.md:5` still mandates *".NET 9 for the coordinator and desktop host"*, contradicting `D13` (`docs/BUILD-DECISIONS.md:27`, which explicitly noted `AGENTS.md` had to be updated when `LX-03` landed). `AGENTS.md:8` mandates leaving lane work uncommitted, contradicting `docs/MILESTONE-4-PARALLEL.md:82` and every Wave 2 / Linux lane.
  - **Pervasive staleness:** `README.md` is blind to Linux parity (`W3`/`W4`/`Desktop.Linux`), reports stale counts (`928` vs `973`), still misattributes the M4 xUnit suite to `verify-all.sh` (as does `docs/BUILD-STATE.md:20`, even though `verify-linux.sh:130-133` runs `tests/M4ContractTests`), and tells contributors to use `$software-build` (deleted in `AF-24`). `docs/checkpoints/M4-ASSIGNMENTS.md` is a 61.7 KB frozen Windows ledger (`F:\Harnesses`) that `AGENTS.md:4` still forces every agent to read. `.hermes-runbook.md` (tracked in root!) still contains personal `/home/dev/projects/...` paths, the old display name `"Custom Harness"`, and pre-AF-16 runner caveats. `docs/HARNESS-HANDOVER.md` (still linked from `AGENTS.md:5`) still specifies SQLite (`L43,52,121`) and `C:\Users\User\Desktop\Harnesses\frankenstein-harness` (`L223`).

### 1.7 Building Against Unreachable Target Hosts & Unprovisioned Infrastructure

Most M4 and M5 work was executed from a headless Linux KVM guest lacking `$DISPLAY`, `Xvfb`, nested virtualization (`/dev/kvm`), Windows WebView2, a physical Android phone, deployed Clerk/Cloudflare relay/FCM services, and authenticated Claude/ZCode/Kimi accounts. Because almost every real acceptance criterion was unreachable on the dev host, teams naturally gravitated toward what *was* reachable: offline contract suites, fixture UIs, process docs, and a second OS port whose own window cannot even render on that host (`PENDING-DESKTOP-SESSION`).

---

## 2. What Could Have Been Done Differently?

Every failure above maps to a concrete fork in the 21-day timeline where a different engineering decision would have produced a working Alpha weeks ago:

1. **Lock the v1/Alpha Product Definition Before Commit #176 (Nov 24), Not Still Open at Commit #601:**
   After M1 passed on `edf6341` (Nov 24), the repo already had a working Windows coordinator + DeepSeek + Git worktree demo. Instead of answering *"Who is v1 for? Which single OS? Which 1–2 harnesses? Is Android in v1?"*, scope exploded into 12 rival features (`F01–F12`), an M3 supervisor + throwaway WPF redesign, a 5-harness + Android + Cloud Relay + FCM mega-milestone (M4), and then a Linux Electron port. Answering the three questions in `docs/PRODUCT.md:79-86` on Nov 24 would have eliminated >60% of the churn.
2. **Build One Vertical Walking Skeleton Before Fanning Out 21 Parallel Cards (Dec 4):**
   Dispatching `K0`, `A0`, `N0`, `V0`, `B1`, `H1`, `R1`, `U1`, `P1`, `C1`, `N1`, `D1–D5` in parallel against static JSON fixtures maximized apparent throughput (99 commits on Dec 4 alone) while guaranteeing four-way disconnection (`AF-01`). One thin vertical slice — `desktop-ui` → `M4Bridge` → `Coordinator` → `codex-driver` (or existing `DeepSeekConnection`) → real Git worktree → settle → restart — should have been mandatory before dispatching a second harness, Android, or remote sync.
3. **Forbid Shipping a Stub as Production Default (Dec 8):**
   When Audit 1 flagged `AF-01`, the remediation wired `M4LocalGateway` to `M4LocalTurnProvider` (3 canned strings) as the default runtime of `Coordinator serve`. Making `M4LocalTurnProvider` opt-in (`--fixture-turn-provider`) and treating real harness wiring as the sole `AF-01` exit criterion would have prevented Wave 2 and W3/W4 from building an entire Electron desktop + 8 drawers + `.deb` package on top of a fake echo engine.
4. **Use Strangler-Fig Cutover Instead of Split-Brain Coexistence (Dec 3 & Dec 10):**
   Rather than running Engine A (`FixtureJournal`) and Engine B (`M4LocalGateway`) in total isolation inside `Coordinator`, M4 threads should have been built as the orchestration facade over Engine A's existing providers, usage ledger, and Git worktrees — and when `LX-04` added web utility drawers, the 8 superseded WPF dialogs in `M4DesktopWindow.cs` and the fake `Details` drawer in `main.js:1697-1810` should have been replaced/deleted in the same wave.
5. **Enable Real Multi-OS CI on Day 1 and Require It Green Before Merging:**
   The repo had zero CI for its first 539 commits (19 days), and even after `.github/workflows/ci.yml` landed on Dec 8, its `windows-package-smoke` and `linux-package-smoke` jobs were never verified live on GitHub Actions. Running real GitHub Actions (`ubuntu-latest` + `xvfb-run` + `windows-latest`) on every PR would have immediately caught the stale `packages.win-x64.lock.json`, the broken `Category=WindowsOnly` filter, the Linux-only `utility-drawers.test.mjs`, and the `--window-smoke` race.
6. **Never Skip Independent Audit on Architectural Pivots (Dec 10):**
   After Audit 1 and Audit 2 demonstrated that self-verified fixes were wrong >60% of the time (13/21 premature `Fixed` claims + 6 new bugs), Wave 2 and `LX-01`–`LX-05` bypassed independent cross-family auditing and merged 5 architectural slices in 2.5 hours. Holding `LX-01`–`LX-05` to Discipline 20 + a real diff review would have caught `/__m4_shim.js`, the skill-picker mismatch, tray stop-assistance, `--smoke`, `CsvMetadataChecks` tautologies, 24 fake Windows passes, and unreachable `0c34f24`.
7. **Automate Status Derivation Instead of Hand-Maintaining 14 Overlapping Docs:**
   Keep one machine-readable status manifest + one short `README.md` + CI-generated receipts/artifacts outside Git. Eliminating manual copy-pasting of counts, SHAs, and statuses across 10+ Markdown files would have reclaimed hundreds of bookkeeping commits for actual product code.

---

## 3. How Do We Fix It Moving Forward to Complete Alpha?

Trying to finish all 20 M4 rows (5 harnesses + Windows + Linux + Android physical cellular + Cloud Relay + FCM + usability study) is why the project is stuck at `1/20`. Finishing Alpha requires **ruthless scope lock + four sequenced phases**, where Phase 1 stops the bleeding and Phase 2 replaces the hollow center with a real working product.

### 3.1 Step 0 — Owner Scope Lock (Decision `D14`, Before Writing Any Code)

Record one binding decision in `docs/BUILD-DECISIONS.md` and `docs/PRODUCT.md` defining **Alpha v0.1 (`v0.1.0-alpha.1`)**:

| Dimension | IN Alpha v0.1 | Explicitly DEFERRED to Beta / v1.0 |
|---|---|---|
| **User & deployment** | Single developer running locally on one workstation (zero cloud accounts, zero relay). | Multi-user accounts, T3 Connect cloud relay, Clerk auth, FCM push (`M4-13`, `M4-19`). |
| **Desktop platform** | **One primary interactive OS** (the OS the owner actually sits at daily — Linux desktop OR Windows 10/11) verified visually & interactively; **both** Linux & Windows kept green in GitHub Actions CI. | Physical-device Android companion (`AF-10`, `M4-15`, `M4-20` phone leg); AppImage until `appimagetool` is in CI. |
| **Real AI harnesses (2)** | **1. Codex** (`integrations/t3/drivers/codex/codex-driver.ts` — already live-proven) + **2. DeepSeek** (`src/Providers/DeepSeekConnection.cs` or `dsh` ACP — already real). Proves multi-harness + mid-thread model switching! | **Claude Code** (`M4-07`, blocked on account), **Kimi Desktop** (`M4-09`, no controller API), **ZCode** (`M4-10`, blocked on account & API). Plug in cleanly later behind `IM4HarnessRuntime`. |
| **Core Alpha Journey** | Pick a real Git repo → start 2 concurrent threads (Codex + DeepSeek) → stream real output → approve/deny a real tool/exec request → inspect real `git diff` in `Changes` → settle / undo → switch model → close to tray & reopen → restart Coordinator with full state & usage preserved. | Remote SSH/WSL execution (`RemoteExecutionAdapters`), MCP tool invocation (`ExtensionRuntime`), F10 browser automation, scheduled workflows. |

### 3.2 Phase 1 — Stop the Bleeding: Green Multi-OS CI, Security Fix & Dec 10 Runtime Repairs (~2 days)

Zero new features. Make `main` honest, secure, and genuinely green on **live GitHub Actions** (`ubuntu-latest` + `windows-latest`):

1. **Repair Windows & Linux CI / Lockfiles:**
   - Regenerate `src/Desktop/packages.win-x64.lock.json` (adding `m4bridge`). Add tracked `packages.linux-x64.lock.json` for `Coordinator` & `LinuxHost` and re-enable `-p:RestoreLockedMode=true` in `eng/package-linux-app.sh:140`.
   - Fix `.github/workflows/ci.yml:73` & `eng/verify-all.sh:242`: run `CsvProjectAssertionTests` under `Category=CrossPlatform` on **both** Linux and Windows (deleting the zero-match `Category=WindowsOnly` filter).
   - Fix `integrations/t3/desktop-ui/tests/utility-drawers.test.mjs` to use `browser-test-support.mjs`, `os.tmpdir()`, and cross-platform process cleanup — or isolate Linux-only specs out of the Windows glob in `ci.yml:97-98` and `verify-all.sh:250-253`.
   - Export `DOTNET="$DOTNET_BIN"` in `eng/verify-all.sh` and pass `--no-build` / `FH_BUILD_ROOT` in `linux-bridge-journey.test.mjs` and `utility-drawers.test.mjs` so running tests never dirties `src/*/bin` or `src/*/obj`.
   - Wire `src/Desktop.Linux/tests/`, `eng/package/test_package_linux.py`, and `[LinuxOnlyFact]` into `eng/verify-all.sh` and CI; make `windows-package-smoke` invoke `eng/verify.ps1 -Scope All` (one gate per OS).
   - Delete `CsvMetadataChecks` reflection tautologies and the 24 fake-`true` Windows passes in `LinuxParityContracts.cs` (use `[LinuxOnlyFact]` so Windows properly skips instead of passing); raise `default` count floor from `251` to match actual executed assertions.
   - Remove the silent `SocketError.AccessDenied → RunInProcessAsync` fallback in `M4LocalGatewayContracts.cs:23-27`.
2. **Close the Security Vulnerability & Four `Desktop.Linux` Runtime Bugs:**
   - **`LoopbackWebHost.cs:117-122,205-245`:** Add `--no-shim` (used by `Desktop.Linux/main.mjs` so `/__m4_shim.js` returns 404 in desktop mode and `_token` is never exposed over HTTP); in headless test mode, enforce `GET` only, `Cross-Origin-Resource-Policy: same-origin`, `Sec-Fetch-Site: same-origin`, header read timeout, bounded connections, and guarded `Uri.UnescapeDataString` in `ParseTarget`.
   - **`Desktop.Linux/main.mjs:274-285`:** Read the selected `.md` file (with size limit, e.g., 256 KB) and return `{ name: path.basename(p), markdown }` matching `planning.js:97-105`; add a real contract test exercising `planning.js` against the handler.
   - **`Desktop.Linux/main.mjs:230-232` & `M4BridgeCore.cs:380-435`:** Route tray `"Stop browser assistance"` to `utility.assistance.stop` (with real `bridgeSession` + `requestId`) and delete the obsolete `HandleSendAsync`/`HandleSettleAsync` `/status`-echo stubs.
   - **`Desktop.Linux/main.mjs:121`:** Pass `randomUUID()` to `Coordinator send <pipe> <id> /status` for `--smoke`.
   - **`LoopbackWebHost.cs:194-200` + `main.mjs:256`:** Flush `hello-ack` on the WebSocket before cancelling on `--smoke-handshake`, and require `data.echoMode === "coordinator"` in `main.mjs:256`. Validate `event.senderFrame.url` in `ipcMain` handlers and handle `bridgeSocket` disconnect/error.
   - **`M4BridgeCore.cs:336-337`:** Catch `IOException`/`TimeoutException`/`UnauthorizedAccessException` in `HandleM4Async` and return a correlated `m4-ack` (`unavailable`).
3. **Fix Linux Package Dependencies & Gate Honesty:**
   - Replace `node --input-type=module` calls in packaged `start-harness.sh` with pure bash + `sha256sum` (eliminating external `node` as a runtime dependency), align executable name (`frankenstein-harness`) with `eng/start-linux-package.sh`, and populate real `Depends:` in `DEBIAN/control` (or default to `--self-contained` for `.deb` + declare GTK/NSS/GBM/libasound). Verify `.deb` installation in a minimal Ubuntu container in CI!
   - Harden `eng/check-demo.sh` (`git merge-base --is-ancestor` on every SHA, ban `/home/dev/` & `F:\Tools\` in `## Reproduce`, require `PRODUCT.md` quote), fix `eng/package/package.py` ES import regex to follow `../` imports, and extend `eng/check-evidence.sh` to cover `docs/demo/`.
   - **Phase 1 Exit Gate:** Push and observe **live green runs** of all three `.github/workflows/ci.yml` jobs (`linux`, `windows-package-smoke`, `linux-package-smoke` under `xvfb-run` with real Electron `--window-smoke` verifying `echoMode === "coordinator"`).

### 3.3 Phase 2 — Collapse the Split-Brain & Replace the 28-Line Stub With Real Harnesses (~1–2 weeks)

This is the work that turns scaffolding into an actual Alpha product:

1. **Introduce `IM4HarnessRuntime` and Quarantine `M4LocalTurnProvider`:**
   - Move `M4LocalTurnProvider` behind an explicit `--fixture-turn-provider` CLI flag (used only by deterministic contract tests). `Coordinator serve` defaults to real configured runtimes and fails explicitly with an actionable setup message if no harness/credential is configured — never impersonating `Codex` with canned text.
   - Define `IM4HarnessRuntime` in `src/Core/M4/` (`ListRoutesAsync`, `StartSessionAsync`, `ResumeSessionAsync`, `StartTurnAsync` streaming `M4TurnOutputEvent` deltas/tool-calls/approval-requests/completions with real `ChangedFiles`, `ResolveDecisionAsync`, `InterruptTurnAsync`).
2. **Wire Real Harness #1 — Codex (`CodexAppServerRuntime`):**
   - Connect `Coordinator` to `codex app-server` (either hosting the existing `integrations/t3/drivers/codex/codex-driver.ts` over a managed Node stdio worker or implementing the compact JSON-RPC client directly in C# using the exact wire framing proven in `D1/01`), bound to a real Git worktree inside the user-selected repository.
   - Route real `exec_approval` requests from Codex → `M4ThreadCoordinator.RecordDecisionRequested` → `desktop-ui` approval card → `decision.resolve` → Codex, and fix `M4ThreadCoordinator.ResolveDecision` (`L584`) so `approved == true` transitions back to `ActiveWorkRunning = true` (`Working`).
3. **Wire Real Harness #2 — DeepSeek (`ProviderTurnRuntime`, Unifying Engine A → Engine B):**
   - Implement an `IM4HarnessRuntime` adapter backed by `src/Providers/OpenAiCompatibleConnection.cs` (`DeepSeekConnection` / `ZaiConnection`) + `HostCredentialStore` + Engine A's `GitIntegration` worktrees and `UsageLedger` (so M4 turns record real token/cost usage into the exact ledger the `Usage` drawer reads, and produce real Git diffs in the `Changes` drawer!).
   - This immediately validates the core differentiator in `docs/PRODUCT.md:25`: *"One planner over several harnesses... a run can change model mid-flight."*
4. **Wire Real Workspace, Route/Model Switching & Details Drawer in `desktop-ui`:**
   - Add `workspace.select`, `route.list`, and `thread.switch_route` to `M4LocalGateway` and `M4BridgeCore`.
   - Replace `"Acme Studio"` (`index.html:27`, `main.js:2064`) with a real workspace picker (Electron XDG portal / WPF folder dialog / path input) persisted per thread.
   - Re-enable `#harness-picker` and `#model-picker` in `liveMode` (`main.js:1099-1100`) and wire `openSwitchPreview` (`main.js:1578-1588`) to call `thread.switch_route` over `M4LocalGatewayClient`.
   - Wire `Details` (`Changes`, `Activity`, `Plan`, `Readiness` in `main.js:1678-1843`) to real per-thread Coordinator data (`git diff` from the thread's worktree + real `M4ThreadEvent[]`) and **delete** the fake `summarize(rows: Row[])` diff, fake `13:09` activity, and fake `Write verified.csv` plan. Remove the unconditional `loadFixtures()` boot dependency in `liveMode` (`main.js:2176`).
   - Wire `PipeNaming` into `src/Desktop/Program.cs:110` and `eng/start-package.ps1:43` so Windows and Linux share one implementation.
5. **Retire Windows Triple-UI Split-Brain (`AF-15`):**
   - Expose `window.fhDesktop.pickMarkdownSkill` from `M4DesktopWindow.cs` (returning `{ name, markdown }`), verify all 9 web utility drawers on Windows WebView2, and **delete** the 9 duplicate WPF toolbar buttons and ~1,800 LOC of legacy WPF modal windows (`PlanningWindow`, `UsageWindow`, `M4SessionHistoryWindow`, `WorkspaceTimeline`, `ChangesPanel`, `ReadinessPanel`, `ProjectModelsWindow`, `SwitchModelWindow`, `AssistanceWindow`).
   - Quarantine or remove dead production surfaces that have zero callers in Alpha (`RemoteExecutionAdapters`, broken MCP import path in `ExtensionRuntime`).

### 3.4 Phase 3 — End-to-End Alpha Verification, Control-Plane Cleanup & Blind Audit (~3–5 days)

1. **Unmocked Alpha E2E Suite (CI-Gated):**
   - Automated E2E journey driving real `desktop-ui` → `M4Bridge` → `Coordinator` → real local fake-Codex JSON-RPC server + local mock OpenAI-SSE HTTP server on a real disposable Git repo: create workspace → start 2 concurrent threads → stream output → trigger & approve/deny a decision → view real `git diff` → settle → undo → switch model → restart Coordinator → verify persisted state and non-zero usage ledger.
2. **Real Interactive Desktop Walkthrough (Eliminate `PENDING-DESKTOP-SESSION` / `PENDING-WINDOWS`):**
   - Install the built Alpha package on an actual interactive desktop session (not headless), run a real coding task against real Codex + real DeepSeek on a real repository, close the window to tray while work runs, reopen from tray, approve a decision, inspect the real diff, settle it, and record a 5-minute unedited screencast + receipt (Discipline 23 rule 1).
3. **Control-Plane Consolidation:**
   - Archive completed M1–M3 and `F01–F12` historical docs under `docs/archive/`. Establish **one** milestone numbering scheme.
   - Update `AGENTS.md` (reflecting `D13` Electron shell + unified branch/lane rules), delete tracked personal runbook `.hermes-runbook.md` (move host-local notes outside Git), replace the 61.7 KB frozen `M4-ASSIGNMENTS.md` with a concise active ledger, fix the `route-capability.json` vs `MILESTONE-4.md` inversion, and make `README.md`, `PRODUCT.md`, `BUILD-STATE.md`, and `AUDIT-FINDINGS.md` agree 100% with `HEAD`.
4. **Independent Cross-Family Blind Audit (Discipline 20):**
   - Run a blind audit by a separate model family over the Phase 1–3 diff + holdout Alpha journey against the built package before tagging `v0.1.0-alpha.1`.

### 3.5 Phase 4 — Post-Alpha (Only After Alpha v0.1 Works Daily for Real Coding)

- **Alpha.2:** Wire Claude Code (`D2`, once authenticated) and DeepSeek `dsh` ACP wire resume (`D3`) behind `IM4HarnessRuntime`.
- **Beta (Cross-Device & Mobile):** Deploy real identity + relay infrastructure (replacing `clerk.t3.codes`), expose authenticated remote transport on `Coordinator` (activating `M4EnvironmentRegistry`'s viewer/revocation APIs), compile & mount `integrations/t3/android/ui` + `notifications` into the real APK (`AF-10`), and qualify physical-phone cellular + FCM push (`M4-15`, `M4-19`, `M4-20`).

---

## 4. What Engineering Disciplines Can Be Learned That We Don't Already Have?

Cross-referencing every finding above against `/home/dev/projects/AI-Engineering-Discipline` (`disciplines/01`–`23`, `ROLES.md`, `checklist.md`, `origins.md`, `MAINTENANCE.md`) cleanly separates four buckets — respecting Discipline 13's admission bar (*durable rule + named observed failure + not already covered; extend before adding*).

### 4.1 Existing Disciplines (`01`–`23`) That Were Violated (Already in the Corpus — Not New)

The corpus already contained rules that would have caught many of these failures had they been enforced rather than bypassed:

- **Discipline 03 (Receipts) & 05 (Gates that can fail):** `LX-02` raised `default` checks `252 → 297` without raising the `251` floor; `LX-04` receipt recorded unreachable SHA `0c34f24`; `eng/check-demo.sh` passed without testing SHA ancestry.
- **Discipline 04 (Tests that bite) & 14 (Test levels):** `src/Desktop.Linux/tests/` only unit-tested helpers with mocked `preload.cjs`, missing all 4 runtime bugs in `main.mjs`.
- **Discipline 07 (Packaging from a clean tree):** `eng/package-linux-app.sh` bypassed locked restore (`-p:RestoreLockedMode=false`); `src/Desktop/packages.win-x64.lock.json` drifted; `W3.md:36` and `.hermes-runbook.md` reintroduced `/home/dev/...` personal paths.
- **Discipline 11 (Agent-legible layout):** `.github/workflows/ci.yml` Windows job duplicated 50 lines of inline PowerShell instead of running `eng/verify.ps1 -Scope All`.
- **Discipline 17 (Boundaries are proven):** `M4DesktopWindow.cs` kept all 9 WPF dialogs alongside the new web drawers; `PipeNaming.cs` and `RemoteExecutionAdapters.cs` shipped with zero production callers.
- **Discipline 18 (Close the audit):** `AF-01`, `AF-08`, `AF-10`, `AF-11`, `AF-15` stayed open/partial while `AUDIT-FINDINGS.md` stopped updating after Wave 2 and `AGENTS.md` was never updated for `D13`.
- **Discipline 20 (No family judges itself):** Wave 2, `PL-01`, and `LX-01`–`LX-05` all bypassed independent cross-family auditing and self-merged in seconds.
- **Discipline 22 (Only the owner's words authorize):** Fundamental v1 product-scope decisions (`PRODUCT.md:79-86`) remained unresolved across 601 commits.
- **Discipline 23 (Show the delta):** `W3.md:27` linked a W4 KPI slide as a W3 6-seams table, omitted `PRODUCT.md` quotes, and `PRODUCT.md:53-54` listed `PENDING-DESKTOP-SESSION` Linux desktop & unmounted Android APK under `"Demoable today"`.

### 4.2 Two Deferred Candidates in `MAINTENANCE.md` That Now Meet the Admission Bar

`AI-Engineering-Discipline/MAINTENANCE.md:50-58` parked two candidate disciplines specifically awaiting a recorded incident. This review supplies multiple verified incidents for both:

1. **Admit Deferred Candidate: "Review and verify are two gates" (`MAINTENANCE.md:50-54`)**
   - *Admission bar stated in `MAINTENANCE.md:53-54`:* *"An incident where a working-but-unread change shipped a defect would admit it."*
   - *Observed failures in `retro-neon`:* All five `LX-01`–`LX-05` lanes passed their local gates and were merged **1–5 seconds** after commit (`5a3ca5e`, `236b936`, `13136d1`, `fd37aac`, `51279dc`) without a human or independent diff read — shipping `/__m4_shim.js` leaking the WebSocket bearer token (`LoopbackWebHost.cs:117-122`), `nameof(CreateGitFixture) == "CreateGitFixture"` tautologies and 24 fake Windows passes (`LinuxParityContracts.cs:88-100,367`), a broken `Coordinator send` 3-arg call (`main.mjs:121`), and a `string`-vs-`{name, markdown}` crash (`main.mjs:274-285` vs `planning.js:97-105`).
   - *Rule:* Passing tests prove only what the tests checked; reading the diff is a separate mandatory gate before merge. A green gate never waives diff inspection for security boundaries, test integrity, or cross-slice contracts.

2. **Admit Deferred Candidate: "The codebase is the prompt" (`MAINTENANCE.md:55-58`)**
   - *Admission bar stated in `MAINTENANCE.md:57-58`:* *"No build yet shows a deprecated pattern spreading through a slice."*
   - *Observed failures in `retro-neon`:* (a) After `AF-20` removed hardcoded paths and `AF-18` extracted `cdp-harness.mjs` / `browser-test-support.mjs`, `local-gateway.test.mjs:14,267` copied raw CDP + Windows Edge paths, `utility-drawers.test.mjs:41,47` bypassed `browser-test-support.mjs` + hardcoded `/tmp`, and `W3.md:36` copied `/home/dev/.hermes/tools/...`. (b) Keeping legacy `HandleSendAsync` (`M4BridgeCore.cs:380`) caused `Desktop.Linux/main.mjs:231` to replicate `{ type: "send", text: "/assist stop" }` even though it only sends `/status`. (c) Keeping Engine A's WPF dialogs beside Engine B caused `LX-04` to replicate all 9 Engine-A slash-command dialogs into web drawers while leaving both engines disconnected.
   - *Rule:* Agents copy the nearest living code pattern over any rule in Markdown. Delete deprecated helpers, legacy message types, and superseded shells immediately upon replacement — leaving a bad example in the tree guarantees future lanes will clone it.

### 4.3 Six Genuinely New Engineering Disciplines Missing From `AI-Engineering-Discipline`

Each candidate below passes all three tests of Discipline 13 (durable rule, observed failure in `retro-neon`, not covered by `01`–`23`):

#### New Discipline 24 — Close the Core Loop Before Expanding Horizontally (Anti-Pivot / Scope Gate)
- **Failure it prevents:** Executing hundreds of individually green slices across rival features, second platforms, and mobile companions while the product's core user job remains unshipped and stubbed.
- **Observed failure:** `retro-neon` spent 601 commits expanding from M1 → 12 `F01–F12` features → M3 supervisor/WPF → M4 (5 harnesses, WebView2, Android, Relay, FCM — stuck at `1/20` accepted) → Linux Electron (`LX-01`–`LX-05`), while **zero real AI coding agents can be driven from the desktop UI** and `PRODUCT.md:79-86` still has unanswered v1 scope questions.
- **Rule:** Define **one minimal end-to-end Alpha journey** (one target OS, one real backend/provider, zero cloud/secondary clients) before opening parallel lanes. No milestone `N+1`, second OS port, mobile companion, or horizontal feature family may open until Milestone `N`'s core value loop runs unmocked end-to-end.
- **Verify:** Milestone entry check confirms the previous milestone's core journey is live-proven (not stubbed and not `1/20`), and the owner's v1 scope decisions are closed in `BUILD-DECISIONS.md` before wave dispatch.

#### New Discipline 25 — Quarantine Stubs Out of Production Defaults (Stub Expiry)
- **Failure it prevents:** A temporary deterministic stub quietly becoming the permanent production backend while downstream waves build real shells, drawers, and installers on top of a fake engine.
- **Observed failure:** `M4LocalTurnProvider.cs:3-28` (3 canned strings) shipped as the **production default** of `Coordinator serve` (`Program.cs:23`, `M4LocalGateway.cs:49`) impersonating `HarnessKind.Codex` (`M4LocalGateway.cs:250`), while `desktop-ui/js/main.js:1697-1810` rendered hardcoded ledger diffs/activity/plans in `liveMode`. Five subsequent slices (`LX-01`–`LX-05`) tested against that stub and reported *"the review loop runs end to end on Linux."*
- **Rule:** Test doubles, canned providers, and demo fixtures must live behind an explicit opt-in flag (`--fixture` / `?demo=1`), must never impersonate a real provider/harness identifier, and must carry a tracked expiry gate. Production entrypoints fail explicitly with an actionable configuration error when unconfigured rather than returning synthetic success.
- **Verify:** A static gate rejects production entrypoints constructing `*Stub*`/`*Fixture*`/`*LocalTurnProvider*` without an opt-in flag; the live smoke asserts real backend/provider provenance rather than a canned string.

#### New Discipline 26 — Cross-Platform Parity & Zero Fake Passes
- **Failure it prevents:** Multi-OS repositories silently breaking non-host platforms through fabricated `return true` stubs, unupdated platform lockfiles, OS-specific tests inside cross-platform globs, and CI workflows that were written in YAML but never executed on their target runners.
- **Observed failure:** `LinuxParityContracts.cs:88-100,203-215,263-273,379,485-488` records `true` for 24 Linux checks on Windows; `M4LocalGatewayContracts.cs:23-27` silently falls back from Unix socket to in-process on `AccessDenied`; `eng/test-linux-package.sh:193` exits `0` (`PASS`) when `DISPLAY` is absent; `LX-01`–`LX-04` broke Windows CI in three ways (`packages.win-x64.lock.json` NU1004, zero-match `Category=WindowsOnly`, Linux-only `utility-drawers.test.mjs` in `*.test.mjs`); and `.github/workflows/ci.yml` was never observed green on GitHub Actions.
- **Rule:** Never return `true` for a check that did not run on the current OS — use runner-native `Skip` (or fail if required). Never silently downgrade a transport test to in-process. Keep every target RID's lockfile under locked restore in CI. A CI workflow edit is `UNVERIFIED` until every target runner (`ubuntu-latest`, `windows-latest`, etc.) has executed and exited `0`.
- **Verify:** Grep/lint rejects `if (!OperatingSystem.Is...()) return true` in tests; CI runs every platform job on every PR and blocks merge on red or skipped required jobs.

#### New Discipline 27 — Typed Cross-Process Seam Contracts (Never Validate a Boundary With Mocks)
- **Failure it prevents:** Parallel lanes on opposite sides of an IPC, preload, WebSocket, or CLI boundary each passing isolated unit tests with hand-typed mocks while the real seam crashes at runtime.
- **Observed failure:** Four live seam breaks in `HEAD` from `LX-01`–`LX-05` alone: (1) `Desktop.Linux/main.mjs:274-285` returns a `string` path while `planning.js:97-105` expects `{ name, markdown }` (`preload.test.mjs:29` mocked a string); (2) `main.mjs:231` sends `{ type: "send", text: "/assist stop" }` which `M4BridgeCore.cs:425` turns into `/status`; (3) `main.mjs:121` calls `Coordinator send <pipe> /status` without `<id>` (`Program.cs:84` requires 4 args); (4) `eng/start-linux-package.sh:96` looks for `desktop/Desktop.Linux` while `package-linux-app.sh:191` ships `desktop/frankenstein-harness`.
- **Rule:** Every process/language boundary has **one** versioned contract (schema or shared test vector) and at least one contract test that invokes the **real producer and consumer together** — never a mocked return shape written by the producer's author.
- **Verify:** Any lane touching one side of an IPC/CLI/packaging interface executes the real cross-boundary test before merge; mocking the opposite side of a seam counts as unit coverage only, never integration proof.

#### New Discipline 28 — Single Control Plane & Derived State (Anti-Paperwork Entropy)
- **Failure it prevents:** Process documentation multiplying faster than product code until half the commits are bookkeeping and overlapping status files permanently contradict each other.
- **Observed failure:** 52.0% of non-merge commits (281/540) were docs-only (68.1% zero runtime code); `docs/` is 55.0% of repo bytes (`5.26 MiB`, 170 Markdown files); two milestone numbering systems + phantom `milestone-5/` collided; `route-capability.json` and `MILESTONE-4.md` inverted Codex (`proven`/`Partial`) and DeepSeek (`partial`/`Accepted`); and `README.md`, `BUILD-STATE.md`, `PRODUCT.md`, `AGENTS.md`, `AUDIT-FINDINGS.md`, `M4-ASSIGNMENTS.md`, and `.hermes-runbook.md` all drifted out of sync.
- **Rule:** Every mutable fact (test counts, commit SHAs, route statuses, acceptance counts, active decisions) lives in **one canonical source** — ideally machine-readable or computed by a command — and is never hand-copied into prose across multiple files. Archive closed milestones out of the active root, enforce one numbering scheme, and trip a **process-overhead breaker** when consecutive waves produce >40% bookkeeping commits with zero product-milestone movement.
- **Verify:** A single command generates or validates status summaries against Git, TRX, and the canonical JSON/register; `check-demo.sh` / CI fails on any unverified SHA (`git merge-base --is-ancestor`) or stale duplicated count.

#### New Discipline 29 — Auto-Discovered Tests & Anti-Tautology Ratchets
- **Failure it prevents:** New test files sitting in the repo completely unexecuted by CI, static floors staying flat after test additions, and assertion counts padded with reflection/constant tautologies.
- **Observed failure:** `src/Desktop.Linux/tests/*.test.mjs` (20 tests), `eng/package/test_package_linux.py`, 7 `[LinuxOnlyFact]` tests, and `CsvProjectAssertionTests` (≥220 checks) are **never run** by `verify-linux.sh`, `verify-all.sh`, or `.github/workflows/ci.yml`; `default` floor remained `251` after `LX-02` raised executed checks to `297`; and `LinuxParityContracts.cs:367` padded counts with `nameof(CreateGitFixture) == "CreateGitFixture"`.
- **Rule:** Gates must auto-discover test files (or run a test-inventory guard that fails if any `*test*` / `*Tests.cs` file in the repo is not executed by the gate). Adding tests must ratchet the suite floor in the same commit. Constant/reflection tautologies (`nameof(X) == "X"`) and repetitive loop-inflated assertion counters are defects, not coverage.
- **Verify:** Adding a dummy `*.test.mjs` or `[Fact]` file without registering it anywhere causes the gate either to execute it automatically or to fail on an unregistered test file; every suite floor matches its current executed count within 0–1%.

### 4.4 Targeted Extensions to Existing Disciplines (Extend Before Adding — Discipline 13)

Five additional lessons fit cleanly as concise paragraphs inside existing pages rather than new pages:

| Existing Discipline | Targeted Extension Earned From `retro-neon` | Observed Failure |
|---|---|---|
| **07 · Packaging from a clean tree** | **Clean-room install & declared runtime dependency verification.** Install and launch the built package (`.deb`, `.tar.gz`, `.zip`) in a minimal container/image lacking dev toolchains (`node`, SDKs), and enforce dependency closure (including `../` ES imports). | `eng/package-linux-app.sh:428-437` emitted a `.deb` with zero `Depends:` while `start-harness.sh:320` silently required external `node` and `.NET 9 Runtime`; `package.py:250` skipped `../` ES module imports. |
| **16 · Security at the trust boundary** | **No trust-boundary downgrade (confused deputy) & no unauthenticated secret bootstrap.** Never bridge an OS-isolated IPC (`SO_PEERCRED`/`CurrentUserOnly`) onto an unauthenticated loopback port, and never serve a bearer token inside an unauthenticated script or response. | `src/LinuxHost/LoopbackWebHost.cs:117-122,205-245` served the 32-byte WS `_token` in plaintext inside unauthenticated `/__m4_shim.js` (even on `POST`, with no `CORP` header), defeating Coordinator's `CurrentUserOnly` Unix socket isolation. |
| **17 · Boundaries are proven** | **No split-brain engines; cut over and delete in the same wave.** Never run two isolated state engines behind different buttons of one window, and never port dialogs to a shared UI without retiring the native duplicates. | `Coordinator` splits Engine A (`FixtureJournal`) and Engine B (`M4LocalGateway`) with zero bridge; Windows `M4DesktopWindow.cs:87-97` kept all 9 WPF dialogs right above `LX-04`'s 9 web utility drawers and `main.js:1697`'s fake Details drawer. |
| **20 · No family judges itself** | **Architectural pivots & new runtime hosts are unconditionally high-risk.** New OS shells, bridges, credential stores, or packagers require pre-merge cross-family audit regardless of wave label ("parity"). | `LX-01`–`LX-05` introduced a new Electron shell, loopback HTTP/WS bridge, Linux credential store, and `.deb` packager with zero independent audit. |
| **23 · Show the delta, not the receipt** | **Verify SHA ancestry, artifact-to-claim match, and portable `## Reproduce`.** Check every cited SHA with `git merge-base --is-ancestor`, reject reused/unrelated wave graphics, forbid personal paths in `## Reproduce`, and never list `PENDING-*` or unmounted artifacts under `"Demoable today"`. | `W4.md:8`/`LX-04.md:3` cited unreachable `0c34f24`; `W3.md:27` linked a W4 KPI slide (`w3/linux-parity.svg`) claiming it was a 6-seams table; `W3.md:36` hardcoded `/home/dev/.hermes/tools/...`; `PRODUCT.md:53` claimed `PENDING-DESKTOP-SESSION` Linux desktop as `"Demoable today"`. |

---

## Appendix — Verified Forensic Evidence Index

- **Git baseline & history:** `git rev-parse HEAD` = `a2eb30d2e3a9fadd64ab14b601b1489eea9e0de2`; `601` commits (`540` non-merge, `61` merge) from `2026-11-19` to `2026-12-10`; `281` pure docs/bookkeeping non-merge commits (`52.0%`), `368` zero-runtime-code non-merge commits (`68.1%`); `807` tracked files, `9,795,373 B` total, `docs/` = `280` files / `5,386,287 B` (`55.0%`).
- **Dangling SHA proof:** `git merge-base --is-ancestor 0c34f24 HEAD` → exit `1` (`NOT ANCESTOR`); `git diff 0c34f24 f6a77ab --stat` → empty; cited at `docs/demo/W4.md:8` and `docs/evidence/milestone-5/LX-04.md:3`.
- **Read-only guards re-run at `a2eb30d`:**
  - `bash eng/check-demo.sh` → exit `0` (`SUMMARY demo=PASS waves=W2,W3,W4 cards=9 artifacts=3 budget=200/320 words`) — passed despite unreachable `0c34f24`, missing `PRODUCT.md` quotes in W3/W4, mismatched `w3/linux-parity.png`, and hardcoded `/home/dev/...` in `W3.md:36`.
  - `bash eng/check-links.sh` → exit `0` (`SUMMARY markdown-links=PASS checked=630 files=171 ignored-artifact-links=0`).
  - `bash eng/check-evidence.sh` → exit `0` (`SUMMARY evidence-size=PASS checked=207 cap=250000 bytes allowlisted=1 duplicate-media=0`).
  - `bash eng/route-matrix-check.sh` → exit `0` (`SUMMARY 5/5 routes PASS`) — despite inverting Codex/DeepSeek statuses against `docs/MILESTONE-4.md:109,111`.
- **Key source citations:**
  - Echo stub & hardcoded Codex impersonation: `src/Coordinator/M4/LocalGateway/M4LocalTurnProvider.cs:3-28`, `src/Coordinator/M4/LocalGateway/M4LocalGateway.cs:21-22,43-49,184-185,250`.
  - Decision approve bug: `src/Coordinator/M4/Threads/M4ThreadCoordinator.cs:584,610`.
  - Disabled pickers, fake Details drawer, hardcoded workspace: `integrations/t3/desktop-ui/js/main.js:1099-1100,1578-1588,1697-1810,2064,2176`, `integrations/t3/desktop-ui/index.html:27-28`.
  - Triple-UI Windows duplication & stale lockfile: `src/Desktop/M4/Host/M4DesktopWindow.cs:87-97`, `src/Desktop/packages.win-x64.lock.json` vs `src/Desktop/packages.lock.json:20`.
  - Windows CI breakages: `.github/workflows/ci.yml:73,97-98,105`, `tests/ContractTests/CsvProjectAssertionTests.cs:7`, `integrations/t3/desktop-ui/tests/utility-drawers.test.mjs:26,41,47,53,487`, `eng/verify-all.sh:229,242,250-253`.
  - Electron/Linux runtime & security bugs: `src/Desktop.Linux/main.mjs:121,196,230-232,256,274-285`, `integrations/t3/desktop-ui/js/utilities/planning.js:97-105`, `src/M4Bridge/M4BridgeCore.cs:336-337,380-435`, `src/LinuxHost/LoopbackWebHost.cs:117-122,194-200,205-245,275-317`, `eng/package-linux-app.sh:140,191,285-320,428-437`, `eng/start-linux-package.sh:96,152`.
  - Tautologies & fake Windows passes: `tests/ContractTests/LinuxParityContracts.cs:88-100,203-215,263-273,344-379,485-488`.
  - Android uncompiled / unmounted overlay: `integrations/t3/android/ui/tsconfig.json:16`, `integrations/t3/android/ui/package.json`, `integrations/t3/android/build/apply-frankenstein-harness-overlay.ps1`, `integrations/t3/android/build/frankenstein-harness-identity.patch:13,16,27,30`.
