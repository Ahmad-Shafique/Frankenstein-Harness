# Milestone 4 Coordinator Log

Consolidated checkpoint log for Milestone 4 (`attempt-1` through `attempt-9`). Replaces the 25 individual `COORDINATOR/attempt-*.md` files while preserving every dated observation, commit SHA, package/APK SHA-256, test count, mutation-kill proof, limit, and blocker. Sibling live wire transcripts in [d3-live/](d3-live/acp-negotiation-transcript.log) and [local-gateway-browser.md](local-gateway-browser.md) remain standalone.

## Index

| Attempt | Date | Host / Owner | Base / Tested SHA | Key Outcome | Section |
|---|---|---|---|---|---|
| `attempt-1` | 4 Dec 2026 | Windows / Codex coordinator | `65bcee5` / `bff836c` | Full solution + M4 contract suites + Windows ZIP (`27C926B1...`); early desktop review | [#attempt-1](#attempt-1) |
| `attempt-2` | 4 Dec 2026 | Windows / ZCode direct | `16fc29b` → `766643c`, `b574fe8` | Integrated D1/01 (9/9) + D2/01 (6/6, mutant killed); AVD `ch-api36` cold boot | [#attempt-2](#attempt-2) |
| `attempt-3` | 5 Dec 2026 | Windows / Codex coordinator | `9bedf04` | Reconciled C1/02 (`376970b`) + N1/02 (`d64bbc3`); confirmed WHPX + `emulator-5554` | [#attempt-3](#attempt-3) |
| `attempt-4` | 5 Dec 2026 | Windows / ZCode direct | `main` (M4/1 `ab5716fd`) | **M4-08 Accepted**: live DeepSeek Harness `0.2.2-rc.5` ACP v1 + busy `-32602`; D2 blocked by plan tier | [#attempt-4](#attempt-4) |
| `attempt-5-windows` | 6 Dec 2026 | Windows / integration owner | `bf0974d` | Reconciled E1/01 + C1/06; E1 fixture 10/10, M4 34/34, Windows ZIP (`ADD571F8...`) | [#attempt-5-windows](#attempt-5-windows) |
| `attempt-5` | 6 Dec 2026 | tower2 (Linux) / integration owner | `5916400` | Added `eng/audit-package-drift.sh`; caught missing `js/announce.js` in `test-package.ps1` | [#attempt-5](#attempt-5) |
| `attempt-6-windows` | 6 Dec 2026 | Windows / integration owner | `c349995` (`1e7774e`, `94a0718`) | Reconciled N1/02 release APK (`1467E2F0...`) + API 36 emulator cold launch | [#attempt-6-windows](#attempt-6-windows) |
| `attempt-6` | 6 Dec 2026 | tower2 (Linux) / integration owner | `515e7ec` | Added `eng/package-linux.sh` + `eng/verify-package-contents.sh`; Linux-built Windows ZIP (`15FB4557...`) | [#attempt-6](#attempt-6) |
| `attempt-7-windows` | 6 Dec 2026 | Windows / integration owner | `1b03290` → `e7ee48d` | Integrated C1/07 (`ad310ff3`, `Desktop.exe` `F1387100...`): no target window, exit code unrecovered | [#attempt-7-windows](#attempt-7-windows) |
| `attempt-7-plan` | 6 Dec 2026 | Linux / coordinator | `342093e` | Slice plan for M4-14 sidebar execution details (touch target, duplicate host, rename) | [#attempt-7-plan](#attempt-7-plan) |
| `attempt-7` | 6 Dec 2026 | Linux / coordinator | `342093e` | M4-14 browser verification PASS (`viewport-smoke` 2/2, `theme-contract` 1/1, Linux gate 0, 3/3 mutations killed) | [#attempt-7](#attempt-7) |
| `attempt-8` | 6 Dec 2026 | Windows / integration owner | `a53dd83` → `c56524a` | Integrated C1/08 (`b8124c3`); `Get-WinEvent` 1000/1001/1026 empty; C1/09 isolated `TEMP`/`TMP` | [#attempt-8](#attempt-8) |
| `attempt-8-plan` | 6 Dec 2026 | Linux / coordinator | `e6114d6` | Master Linux sequence plan (Slices A–G) and blocked-closure matrix | [#attempt-8-plan](#attempt-8-plan) |
| `attempt-8-gate` | 6 Dec 2026 | Linux / coordinator | `e323011` | Fixed `eng/verify-linux.sh` exit-code + reference-count soundness bug (207/502/51/34/74) | [#attempt-8-gate](#attempt-8-gate) |
| `attempt-8a` | 6 Dec 2026 | Linux / worker + coordinator | `b86ffd4` | Slice A (M4-03/M4-11 interleaved review/decision): `viewport-smoke` 3/3, 3/3 mutations killed | [#attempt-8a](#attempt-8a) |
| `attempt-8b` | 6 Dec 2026 | Linux / worker + coordinator | `7140b85` | Slice B (M4-16 Undo + persistent recovery): `viewport-smoke` 4/4, accessibility 37/37, 4/4 mutations killed | [#attempt-8b](#attempt-8b) |
| `attempt-8c-8d` | 6 Dec 2026 | Linux / `hermes-coordinator` | `5e4f099` → `2de3c35` | Slice D **ACCEPTED** (`11c2984` → `2de3c35`, 52+32 pass); initial Slice C **NOT ACCEPTED** | [#attempt-8c-8d](#attempt-8c-8d) |
| `attempt-8c-rework` | 6 Dec 2026 | Linux / worker + coordinator note | `23d9a07` | Slice C characterization (M4-17 streaming reading): base already satisfies; 3/3 scratch controls killed; coordinator note qualifies C & E | [#attempt-8c-rework](#attempt-8c-rework) |
| `attempt-8d` | 6 Dec 2026 | Linux / worker | `5e4f099` | Slice D (M4-17/M4-19 notification landing at first unseen `9` vs cursor `4`); 13/13 P1, 8/8 UI files | [#attempt-8d](#attempt-8d) |
| `attempt-8e` | 6 Dec 2026 | Linux / worker + coordinator note | `87aaefd` | Slice E (M4-18/M4-05 200% zoom proxy + picker): 7/7 viewport+theme, 9/9 with focus-colors; coordinator note qualifies base pass | [#attempt-8e](#attempt-8e) |
| `attempt-8f` | 6 Dec 2026 | Linux / worker | `2de3c35` (`dcce581`) | Slice F (Codex two-native-thread resume): 9/9 vectors, 4/4 offline self-test; live blocked by bwrap user namespaces | [#attempt-8f](#attempt-8f) |
| `attempt-8g` (+ refresh) | 6 Dec 2026 | Linux / coordinator | `1997ef0` → `8681229` | Slice G Windows ZIP from `1997ef0` (`D632AFAC...`) refreshed at `8681229` (`EFF4347D...`, 2,165,677 B); archive controls killed | [#attempt-8g](#attempt-8g) |
| `attempt-9` | 6 Dec 2026 | Windows / integration owner | `91838fa` → `0bb5f8e` | Integrated C1/09 (unique window observed, Tab no PID); post-restart `emulator -accel-check` exit 6 | [#attempt-9](#attempt-9) |

---

<a id="attempt-1"></a>
## Attempt 1 — Windows baseline, package qualification, and early desktop review

- **Date:** 4 December 2026.
- **Mode/owner:** Direct integration mode; Codex coordinator on Windows host.
- **Target / Tested revision:** local `main` at `65bcee51efc7bc128592142e4cfaa38d61a3db87` (`65bcee5`); clean initial worktree, no source edits during verification.

### Results

| Check | Command / Result |
|---|---|
| Full solution | `dotnet build Harness.sln -v q -m:1 -p:RestoreLockedMode=true -p:UseSharedCompilation=false` — PASS, 0 warnings, 0 errors; SDK 9.0.300 from `F:\Tools\dotnet`. |
| Threads | `dotnet run --project tests/ContractTests --no-build -- --m4-threads` — 51/51 PASS. |
| Reading | `dotnet run --project tests/ContractTests --no-build -- --m4-reading` — 34/34 PASS. |
| Contracts | `dotnet run --project tests/ContractTests --no-build -- --m4-contracts` — 502/502 PASS. |
| Environments | `dotnet run --project tests/ContractTests --no-build -- --m4-environments` — 74/74 PASS. |
| Sessions | `eng/verify.ps1 -Scope Focused -Check Sessions` — 16/16 PASS, 0 warnings/errors. Manifest: `artifacts/evidence/M0/0d81ecc88ef141caaab2afe9acc47cc8/manifest.json`. |
| Android UI | From `integrations/t3/android/ui`, `F:\Tools\node\node.exe --test tests` — 47/47 PASS. |
| Worktree isolation | On clean combined candidate `bff836c84bdbcdf825c991104d8882341d8604a9`, `eng/verify.ps1 -Scope Focused -Check GitChanges` — 14/14 PASS, 0 warnings/errors. Manifest: `artifacts/evidence/M0/611ebd5532d84f5d80fa39ec721f52e2/manifest.json`. |
| Windows package | `eng/verify.ps1 -Scope Package -ExpectedCommit bff836c84bdbcdf825c991104d8882341d8604a9` — PASS: package build, unpacked Desktop/Coordinator smoke, isolated sign-in recovery, and default packaged CSV run. ZIP: `artifacts/evidence/M5/cbb07a46e5f541e48aeac92b18490bf1/CustomHarness-0.1.0-preview.1-windows.zip`; SHA-256 `27C926B1E7D923DF9DFD6B5F1D66EC6C35A765F004FE40497A50A596FBF29206`; manifest: `artifacts/evidence/M5/cbb07a46e5f541e48aeac92b18490bf1/manifest.json`. |

### Limits and next checks

- `adb devices -l` could not start the ADB server (`could not read ok from ADB Server`); attached-device presence unknown.
- Emulator package `37.3.10`, API 36 Google APIs x86_64 system image (revision 7), and Pixel 7 AVD `ch-api36` provisioned under `F:\Tools\android-sdk`. `emulator -list-avds` lists `ch-api36`; `emulator -accel-check` exits 1 requesting Hyper-V/WHPX features; no cold boot attempted.
- No APK, cold launch, live FCM, or all-five-harness desktop-to-phone pilot verified; M4 register remains **0/20**.
- D3/01 tested at `174d2b2` (8/8 vectors), merged at `5ad5356` (live DeepSeek blocked: product not installed, needs authenticated ACP profile).
- D4/01 tested at `5328be2` (5/5 route vectors), merged at `a3c8495`, rerun on `fefe3f0` (5/5); keeps Kimi Work desktop Remote Control route distinct from Kimi Code CLI; live blocked on account, qualifying membership, pairing, and transport evidence.
- Reconciled claims in `docs/checkpoints/M4-ASSIGNMENTS.md`; D1/D2 working trees left intact; N1/02 continues release APK; C1/02 assigned narrow composer repair.
- Visual review of C1's 420px capture found recipient label truncated and offline composer status clipped under send affordance. Physical phone/emulator, provider sign-in/pairing, identity, relay, and FCM prerequisites remain absent. See [assignment ledger](../../../checkpoints/M4-ASSIGNMENTS.md#next-review).

<a id="early-desktop-review"></a>
### Early desktop review

Open the Windows desktop executable with `--m4-desktop-demo` to try the same fixture locally, starting with the review scenario.

The reviewer inspected C1 fixture captures at revision `ade4f93`. In the [wide desktop view](../C1/01/captures/review-light-1440.png), select **Billing CSV export** under **Needs attention**, inspect **verified.csv**, then choose **Request changes** or **Mark reviewed & settle**. The [C1 receipt](../C1/01/attempt-1.md) records the settle/Undo interaction; live desktop/phone usability observation remains open.

In the [narrow disconnected view](../C1/01/captures/review-narrow-420.png), the routing line ends at "Cod…" and the offline drafting message is cut off by the composer. Preserve this capture and match viewport and disconnected state for the next comparison.

---

<a id="attempt-2"></a>
## Attempt 2 — D1/D2 integration and Android AVD cold boot

- **Date:** 4 December 2026 (second resumption).
- **Mode/owner:** ZCode direct mode on local `main`. Dispatched no executor threads; C1/02 and N1/02 left untouched; D2/01 resumed from recovery checkpoint.
- **Reconciliation start:** `16fc29b`, clean tree. **Plan / Contract:** M4-plan-r7 / `M4/1` (`ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`).

### Reconciliation results

| Claim | Found | Action this attempt |
|---|---|---|
| D1/01 | Clean at `a96eaff`, stage 3–4 sources committed, no receipt | Verified offline vectors (8/8), added `interrupt` vector, wrote [attempt-1 receipt](../D1/01/attempt-1.md), **integrated** (`766643c`) |
| D2/01 | At `3e462a5` + two preserved untracked driver sources | Wrote offline journey runner (6 vectors), committed preserved sources byte-identical, wrote [attempt-2 receipt](../D2/01/attempt-2.md), **integrated** (`b574fe8`) |
| C1/02 | Untracked `viewport-smoke.test.mjs` only, no commits/receipt | Untouched (active claim) |
| N1/02 | Three untracked overlay/signing files, no commits/receipt | Untouched (active claim) |
| D5/01 | Parked, clean | Untouched |
| D3/01, D4/01 | Integrated previously | Untouched |

### Verification results

- **D1 offline vectors:** `F:\Tools\node\node.exe integrations/t3/drivers/codex/run-vector-tests.mjs` — 8/8 PASS at `a96eaff`, **9/9 PASS** with `interrupt` at `2e0832b` and on merged `main` `766643c`. Diff `16fc29b..766643c`: 6 files under `integrations/t3/drivers/codex/` + receipt; no `src/`, `tests/`, or `eng/` changes.
- **D1 provenance:** Driver/stub method names verified against vendor pin `9b669552` `packages/effect-codex-app-server/src/_generated/meta.gen.ts` (`thread/start`, `thread/resume`, `turn/start`, `turn/interrupt`, `model/list`, `item/*/requestApproval`).
- **D2 offline vectors:** `F:\Tools\node\node.exe integrations/t3/drivers/claude/run-vector-tests.mjs` — **6/6 PASS** at `03d4778` and on merged `main` `b574fe8`. Diff: 7 files under `integrations/t3/drivers/claude/` + receipt.
- **D2 mutation:** Settled-replay receipt flipped to `deduplicated: false, effectApplied: true` → idempotency vector FAILS (`false == true`); restored and re-verified 6/6. (Disabling only `commandId` matching survived because `originalCommandId` still deduped.)
- **D2 preservation:** `git ls-tree 03d4778 -- …/src/driver.ts …/src/transport.ts` → blobs `1e0d52e7…` / `c5ddb937…`, matching recovery receipt.
- **Integration SHAs:** `766643c` (`m4/D1-01`), `b574fe8` (`m4/D2-01`), docs checkpoints `fede3dd` and `86c2be0`. M4-06 and M4-07 updated with offline evidence, remain **Open** (**0/20 accepted**).

### Environment recheck (4 December)

- **ADB:** Daemon starts (`adb devices -l` empty).
- **Emulator acceleration:** `emulator -accel-check` → WHPX (10.0.26300) installed and usable.
- **AVD cold boot PASSED:** `ch-api36` (Pixel 7, API 36 Google APIs x86_64, `ANDROID_AVD_HOME=F:\Tools\android-sdk\.android\avd`) booted under WHPX: `emulator-5554 device product:sdk_gphone64_x86_64`, `sys.boot_completed=1`, Android release 16 / SDK 36, fingerprint `google/sdk_gphone64_x86_64/emu64xa:16/BE2A.250530.026.F3/13894323:userdebug/dev-keys`.
  - *Archived visual evidence:* `cold-boot-emulator-5554.png` (1,372,852 bytes, SHA-256 `32269f716fc8286ed7bea1eca1c774959271a5566f4033cfab7a1a2e6a25b83a`), archived in git history `0cfaf88` (`git show 0cfaf88:docs/evidence/milestone-4/COORDINATOR/captures/cold-boot-emulator-5554.png`) and superseded by `../N1/02/emulator-cold-launch.png` for M4-15.
  - *Process topology lesson:* Killing only `emulator.exe` orphans `qemu-system-x86_64-headless`, leaving stale `multiinstance.lock` / `hardware-qemu.ini.lock`. Fix: kill `qemu-system-x86_64-headless` + `netsimd.exe` + `crashpad_handler.exe`, delete `ch-api36.avd\*.lock`, relaunch with `F:\Tools\android-sdk\emulator\emulator.exe @ch-api36 -no-window -no-audio -no-boot-anim -no-snapshot -no-metrics`.
- **Claude Code CLI:** `@anthropic-ai/claude-code@2.1.336` under `F:\Tools\node`; `claude auth status` → `loggedIn: false, authMethod: "none"`.
- **Codex CLI:** Not found anywhere targeted despite `C:\Users\Daemon\.codex\auth.json` + session state present.
- **Limits:** Live harness routes blocked on credentials; physical phone / FCM / relay absent; E1 unclaimed.

---

<a id="attempt-3"></a>
## Attempt 3 — C1/02 & N1/02 claim reconciliation and Android host confirmation

- **Date:** 5 December 2026.
- **Owner/mode:** Codex thread, direct coordinator on local `main`; default two executor threads, no weekly-quota pacing.
- **Baseline:** `9bedf04abe86951f634c5d63ad384aca5c0cff67`. Plan M4-plan-r7; contract `M4/1`.

### Existing claims

- **C1/02:** Recovery commit `376970b5a946683d86f09da7dcba6b313b7912dd` on `m4/C1-02` in `F:\Harnesses\recovery-C1-02`. Node syntax check passed, LF-normalized hash matched. Headless Edge exited 1: route/offline status complete, draft intact, send 44×44, but composer bottom 414 px at 420×320 and 790 px at 762 px large-text; Retry hid banner when harness expected it visible. Active owner rerunning uncommitted fixes; do not merge or accept M4-05 yet.
- **N1/02:** Recovery commit `d64bbc37a064a3eb0165655c80ec92dc2fba0576` on `m4/N1-02` in `F:\Harnesses\recovery-N1-02`. Node syntax, PowerShell parsing, and LF-normalized hashes matched. Nested T3 checkout pinned at `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb` with project overlay and dependencies. No generated Android project, signed APK, or signature proof yet.

### Outside-sandbox Android host confirmation (5 December)

- Sandboxed WHPX/ADB failure excluded from evidence. Outside-sandbox with `ANDROID_AVD_HOME=F:\Tools\android-sdk\.android\avd`: `emulator.exe -accel-check` exit 0 (`WHPX(10.0.26300) is installed and usable`), `adb devices -l` exit 0 (`emulator-5554 device product:sdk_gphone64_x86_64`).
- M4 remains **0/20 accepted** (M4-05 and M4-15 partial). See [M4 assignments](../../../checkpoints/M4-ASSIGNMENTS.md#third-resumption--5-december-2026-codex-coordinator).

---

<a id="attempt-4"></a>
## Attempt 4 — D3/DeepSeek live qualification (**M4-08 Accepted**) and D2 plan-tier blocker

- **Date:** 5 December 2026.
- **Owner/mode:** ZCode thread, direct coordinator on local `main`. No executor threads dispatched; C1/02 and N1/02 untouched.
- **User inputs:** `DEEPSEEK_API_KEY` passed only as a process env var (never stored in repo/receipts); Claude browser OAuth initiated (`claude auth status` still `loggedIn: false`).

### D3 · DeepSeek Harness live route (`0.2.2-rc.5`) — **M4-08 Accepted**

| Check | Command / Target | Result |
|---|---|---|
| Live one-shot turn | `dsh.cmd headless "Reply with exactly this sentence and nothing else: D3 route ready."` | stdout `D3 route ready.`; stderr loaded 2 models from `https://api.deepseek.com/models` |
| Native session identity | `DSH_HOME=C:\Users\Daemon\.dsh` | `C:\Users\Daemon\.dsh\sessions\--F-Harnesses--\session-6f9b3923-07c7-49df-9ebc-dbf09e333834\session.v4.jsonl.zstd` |
| Native resume + continuity | `dsh.cmd headless --json --session-id session-6f9b3923-…` | `turn: 2` → final text `D3 route ready.` + usage events + `{"kind":"completed"}` |
| Busy-session (headless) | Second submit 12 s later on same session | Completed as `turn: 4` (turn 3 = first task), no corruption (serialization observed) |
| Auth gate (pre-key) | `dsh headless "…"` without key | `MISSING_CREDENTIAL: llm-deepseek: no API key for provider route "deepseek-official"` |

**ACP wire negotiation** (probe `F:\Tools\dsh-acp-probe.mjs` spawning `dsh --profile acp` via `DeepSeek Harness.exe --expose-internals ... --profile acp`, `ELECTRON_RUN_AS_NODE=1`; transcripts: [acp-negotiation-transcript.log](d3-live/acp-negotiation-transcript.log), [acp-busy-transcript.log](d3-live/acp-busy-transcript.log), [headless-turn-transcript.log](d3-live/headless-turn-transcript.log)):
- `initialize`: negotiated down to `protocolVersion: 1`, `agentInfo {"name":"deepseek-harness-acp","version":"0.0.1"}`, `sessionCapabilities: close/list/resume`, `authMethods: []`.
- `session/new`: `sessionId 6ac0ab13-da2f-4127-9f75-d2a94040c3c7`, model catalog in `configOptions` (`["deepseek-official","deepseek-v4-flash"]`).
- `session/prompt`: streamed `agent_thought_chunk`, `agent_message_chunk` (**"D3 ACP route ready."**), `usage_update` (6625/1,000,000 tokens) → `{stopReason:"end_turn"}`.
- **Busy session (ACP):** Concurrent second `session/prompt` rejected immediately with `{"code":-32602,"message":"Invalid params: a prompt is already in flight for this session"}`; first prompt completed normally (`end_turn`).

### D2 · Claude route (M4-07, Open)

- Provisioned SDK at `F:\Tools\t3-claude-sdk` (`@anthropic-ai/claude-agent-sdk@0.3.321`). Probe `route-probe.cjs` → `PROBE_ERR: Claude Code returned an error result: Not logged in · Please run /login`.
- Browser OAuth `claude auth login` failed because user's claude.ai account is a **free plan without Claude Code access**. Unblock: paid plan (Pro/Max) or `ANTHROPIC_API_KEY`. E1 can use **D1/Codex + D3/DeepSeek** as its two live routes.
- **Register state:** **M4-08 → Accepted** (**1/20**); M4-06 Partial (`5b68cc0`); M4-07 Open.

---

<a id="attempt-5-windows"></a>
## Attempt 5 (Windows) — E1/01 & C1/06 reconciliation and current-main qualification

- **Date:** 6 December 2026 (Asia/Dhaka).
- **Target / Tested SHA:** local `main` at `bf0974d680020bcee4c5154f1257afa42f810d7a`, `dirty=false`.
- **Reconciliation:**
  - E1/01 source `7c8d91a021741694b07815b64b2fef57b9812ba5` and receipt `fc85137d8cff0374613fc27df3a9c9d24ee0a298` integrated via `195eaa4` (clean checkout, slot released).
  - C1/06 receipt `d37e9184de3f3edbb9a1826437624745e6e2451e` integrated via `61d444d` (clean checkout, slot released); reported two starts of prior package with no targetable window, no exit code/keyboard/screenshot.
  - Packaged-source diff from `7b20c9723e0146d724e0bba0ce252ecb95ea8f1d` empty for `src/`, `eng/`, `integrations/t3/desktop-ui/`. Android overlay diff from `1e7774e` empty (APK not rebuilt at `bf0974d`).
- **E1 offline fixture (`.\tests\m4\cross-device\run.ps1`):** Node driver fixture 10/10, .NET fixture build 0 warnings/errors, production M4 host fixture 10/10, D1/Codex 9/9, D3/DeepSeek ACP 12/12 (scripted transports only; no `DEEPSEEK_API_KEY`/`DSH_HOME`/`dsh` on executor).
- **Package verification (`eng/verify.ps1 -Scope Package -ExpectedCommit bf0974d...`, SDK `9.0.300`):** PASS, 6/6 commands, `dirty=false`. ZIP `CustomHarness-0.1.0-preview.1-windows.zip` (`artifacts/evidence/M5/ad310ff398844f62a1b7ed9cc1bcc2db/CustomHarness-0.1.0-preview.1-windows.zip`), SHA-256 `ADD571F83613A26F465578D443A2D4672F60A465762FA4E91730448297298738`; manifest `artifacts/evidence/M5/ad310ff398844f62a1b7ed9cc1bcc2db/manifest.json`, SHA-256 `402B842FE9792BF75C9F9ACAD42571F6B8F2D5F0486B7BE7BD74F2F228AC19C3`.
- **M4 verification (`eng/verify.ps1 -Scope Milestone -Milestone M4 -ExpectedCommit bf0974d...`):** PASS, 34/34 commands, 0 warnings/errors, `dirty=false`, barrier concurrency peaks 1–20. Manifest `artifacts/evidence/M4/ca476c7249204527bddd592b374be008/manifest.json`, SHA-256 `A23D8222FE0345D76764ED37EA59DE4A5A3E9EEA25C90C0361403C36AB81D121`.
- **Retained failed preflight manifests:** Wrong `dotnet` / sandboxed named-pipe denials preserved at `artifacts/evidence/M5/2f300eff14ff4e08af9036a89dabb33f/manifest.json`, `artifacts/evidence/M5/ba683e3274e047ad92d50ac0340502ea/manifest.json`, and `artifacts/evidence/M4/f0ff596a6aea4caa8072e75635bfd065/manifest.json`.
- **Remaining:** M4 **1/20 accepted**; C1/07 assigned receipt-only diagnostic on current package.

---

<a id="attempt-5"></a>
## Attempt 5 (Linux) — Packaged-desktop asset drift audit

- **Date:** 6 December 2026 · **Host:** tower2 (Linux) · **Role:** integration owner · **Base:** `5916400` · **Rows:** M4-05, M4-12.
- **Why:** [C1/03](../C1/03/attempt-1.md) showed `package.ps1`, `test-package.ps1`, and `start-package.ps1` could silently disagree on shipped UI files.
- **Added `eng/audit-package-drift.sh`** (wired into `eng/verify-linux.sh`): checks all `test-package.ps1` required files exist and are copied by `package.ps1`, launcher selects `--m4-desktop`, and transitive ES module closure from `index.html` is copied and listed in `test-package.ps1`.
- **Defect caught and fixed:** First run reported `FAIL SOURCE js/announce.js ships but test-package.ps1 does not verify it` (`js/main.js` imports `./announce.js`). Updated `eng/test-package.ps1` to require `js/announce.js`.
- **Verification:** `bash eng/audit-package-drift.sh` → `SUMMARY source audit PASS; self-test PASS` (6-file shipping closure, 6 negative-control fixtures); `./eng/verify-linux.sh` → 0 warnings/errors, m4-contracts 502/502, m4-threads 51/51, m4-reading 34/34, m4-environments 74/74, both package guards PASS. Static audit only; Windows runtime launch still required.

---

<a id="attempt-6-windows"></a>
## Attempt 6 (Windows) — N1/02 handback reconciliation

- **Date:** 6 December 2026 · **Role:** M4 integration owner · **Main before review:** `c3499959b0331d526cfe5959c1bd64108a2e62f3` (clean).
- **Claim:** N1/02 on `m4/N1-02` (base `65bcee5`), clean worker receipt commit `790e5ef970bf78bb7be8a6d687021c1c64cc5d83`, tested source `1e7774e9e476dc24335c6c026e2dfb46d7854d21`.
- **Comparison:** `git diff --exit-code 1e7774e 94a0718 -- integrations/t3/android/build` (exit 0) and `git diff --exit-code 790e5ef e683956 -- docs/evidence/milestone-4/N1/02/` (exit 0). Evidence in [N1/02](../N1/02/attempt-1.md).
- **Disposition:** N1/02 integrated: APK SHA-256 `1467E2F00BDD4F73DA69EFEA57A840B87B974173567D06F161EFD36919F51019`, v2 signature verified, API 36 emulator install, two process-cold foreground launches, zero crash markers. Physical phone, cellular, signed-in/enrolled host, 5 live routes, relay, FCM, and exact-revision APK rebuild remain open. Executor `emulator.exe -accel-check` exited 6 later. M4 remains **1/20 accepted**.

---

<a id="attempt-6"></a>
## Attempt 6 (Linux) — Windows package built and content-verified from Linux

- **Date:** 6 December 2026 · **Host:** tower2 (Linux) · **Source:** `515e7ecd7ca95349ec65c0e932c859eb69a79786` (`515e7ec`) · **Rows:** M4-05, M4-12.
- **Added:** `eng/package-linux.sh` (`dotnet publish -r win-x64 --self-contained false`, stages same assets/manifest, refuses dirty tree, restores rewritten `packages.lock.json`) and `eng/verify-package-contents.sh` (verifies executables, manifest hashes, transitive UI closure, `js/announce.js`, `--m4-desktop` launcher).
- **Artifact:** `CustomHarness-0.1.0-preview.1-windows.zip` (2.1 MiB, 67 files), SHA-256 `15FB4557C1394087EA3ACDEEDA97EB293551DE2AC943CFDC43E9383AD0418311` (kept locally at `artifacts/release/CustomHarness-0.1.0-preview.1-windows-515e7ec.zip`).
- **Verification:** `bash eng/verify-package-contents.sh` → `SUMMARY package contents PASS` (Coordinator.exe 144 KiB, Desktop.exe 144 KiB, 67 files, 6-file UI closure). Negative control: removing `js/announce.js` triggers 3 independent failures. Windows `eng/test-package.ps1` execution still required.

---

<a id="attempt-7-windows"></a>
## Attempt 7 (Windows) — C1/07 receipt integration

- **Date:** 6 December 2026 · **Main before:** `1b0329024743893b87513569161ba909fac1b940` → cherry-picked `m4/C1-07` (`fcef0cbc4b44ed16e7fa201bc4588169d45917a6`, base `c349995`) as `e7ee48d` (`docs/evidence/milestone-4/C1/07/attempt-1.md` only).
- **Result:** Controlled launch of package `ad310ff398844f62a1b7ed9cc1bcc2db` (`Desktop.exe` SHA-256 `F1387100F3FEA8DA6ED0937AE2B28E2D62620E499474F37C58392BB739F32338`) with `--m4-desktop-demo`. PID 36296 alive at 10 s, absent later; no target window, empty stdout/stderr, exit code unrecovered (Application event-log query denied, no dump found). M4-05 remains Partial; follow-up must retain/read process exit state.

---

<a id="attempt-7-plan"></a>
## Attempt 7 Plan — M4-14 sidebar execution details (Linux)

- **Baseline:** Clean `main` at `342093e`. Direct-mode coding slot; coordinator verifies and integrates.
- **Scope:** `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs`, `integrations/t3/desktop-ui/styles/app.css`, and `attempt-7.md` (logs/captures in `artifacts/m4-m4-14/`).
- **Goal:** Expose details control under `@media (hover: none) and (pointer: coarse)` with a 44×44 CSS px target; test hover/focus at 1240×860 across Needs attention (`Docs refresh`, `env-laptop-2c9d · thread-0001`), Working (both `Billing CSV export` rows, `Studio PC (7f3a)` online vs `Studio PC (b1e4)` offline sharing `thread-0001`), and Settled (`Schema migration dry run`, `env-studio-7f3a · thread-0099`); test touch tap at 420×640; test in-memory fixture rename (`env-studio-b1e4` → `Office Studio`, peer → `Studio PC`); kill 3 scratch mutations (`hide-coarse-button`, `no-duplicate-suffix`, `local-id-only`).

---

<a id="attempt-7"></a>
## Attempt 7 — M4-14 sidebar execution details (Linux verification)

- **Tested base:** `342093eba5d9a667a1db9d369f9caec62add208c` (uncommitted candidate; final UI patch SHA-256 `37213cc7c85b4cedd74c1359d6ae9ade7f034aef0933541525b463c621088646`; earlier intermediate patch SHAs `dd8b0b15...`, `b8b9a732...`, `59af3d77...`).
- **Runners:** Node `v26.14.0`, Chrome for Testing `158.0.8127.88`, .NET SDK `9.0.300`.
- **Coordinator outside-sandbox results (PASS):**
  - `node --test integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` → exit 0 (2 passed: C1 narrow composer 717 ms, M4-14 sidebar execution details 2,833 ms).
  - `node --test integrations/t3/desktop-ui/tests/theme-contract.test.mjs` → exit 0 (1 passed).
  - `./eng/verify-linux.sh` → exit 0 (default 207/207, m4-contracts 502/502, threads 51/51, reading 34/34, environments 74/74, both package guards passed).
- **Coding-sandbox notes:** Chromium/loopback probes failed with Crashpad `setsockopt: Operation not permitted` (exit 133), `sandbox_host_linux.cc:41` `shutdown: Operation not permitted` (exit 134), and `listen EPERM 127.0.0.1` (exit 1). `focus-colors.test.mjs` and `verify-linux.sh` passed in-sandbox.
- **Test fixes during verification:** Configured emulation from `about:blank` before navigating to distinct per-phase URLs; asserted `(pointer: coarse)` false on desktop/renamed phases (headless fine-pointer/hover media queries never matched); shared bounded Chromium teardown.
- **Scratch mutations (3/3 killed):**
  - `hide-coarse-button`: exit 1, `AssertionError: first-tap hit target for env-laptop-2c9d/thread-0001` (0×0).
  - `no-duplicate-suffix`: exit 1, `AssertionError: hover working env-studio-7f3a/thread-0001: execution device`.
  - `local-id-only`: exit 1, `AssertionError: hover attention env-laptop-2c9d/thread-0001: composite thread identity`.
- **Remaining:** Packaged Windows runtime, real keyboard, OS high contrast, physical touch, live host rename, and enrolled remote identity.

---

<a id="attempt-8"></a>
## Attempt 8 (Windows) — C1/08 integration and isolated-profile follow-up

- **Date:** 6 December 2026 · **Handback:** `m4/C1-08` (`b8124c3f52b56055e8f3f415123eaa08a0b7e618`, base `a53dd83b...`), integrated at `c56524a99ada4e258a99ca8ab641946cbbaac540` (`docs/evidence/milestone-4/C1/08/attempt-1.md` only).
- **Observation:** Single launch hung >60 s, stopped after exact-path verification (`ExitCode = -1`, no window, empty stdout/stderr). Elevated `Get-WinEvent` query for Application event IDs 1000, 1001, 1026 between 2026-12-06 12:05:00Z and 12:08:00Z returned exit 1 (`No events were found`).
- **Next diagnostic (C1/09):** Isolate WebView2 user-data folder (`Path.Combine(Path.GetTempPath(), UserDataFolderName)` in `src/Desktop/M4/Host/M4DesktopWindow.cs`) via unique child `TEMP`/`TMP` path.

---

<a id="attempt-8-plan"></a>
## Attempt 8 Plan — Linux sequence (Slices A–G)

- **Baseline:** Clean `main` at `e6114d6`, M4-plan-r7. Serialized Slices A → B → C → D → E → F → G; logs/artifacts under `artifacts/m4-attempt-8/`.
- **Baselines & rules:** Gate must exit 0 with 0 warnings/errors and counts ≥ 207 default / 502 m4-contracts / 51 threads / 34 reading / 74 environments + both package guards. Behavior changes require failing baseline before fix; scratch mutations must fail on named invariant.

<a id="blocked-closure-and-stopping-point"></a>
### Blocked closure and stopping point

| Register rows | Blocker after the Linux sequence |
|---|---|
| M4-01, M4-04, M4-06 | Windows packaged WebView2 bridge with integrated native send, displayed route/IDs and recovery. |
| M4-02, M4-03, M4-11 | Integrated native client restart with durable drafts/cursors and real review/decision/reconnect across two supported live harnesses (DeepSeek ACP resume unresolved; no second authenticated route assumed). |
| M4-05, M4-12, M4-18 | Real Windows packaged visuals, scaling, keyboard and high contrast plus Android picker, native IME, TalkBack and same-source signed APK/device walkthrough. |
| M4-07, M4-09, M4-10 | Claude plan entitlement, supported Kimi Work controller with pairing, and paired authorized ZCode with supported control. |
| M4-08 | Already accepted (D3). |
| M4-13, M4-15, M4-19, M4-20 | Enrolled accounts, deployed identity/relay, FCM, physical Android on cellular, and uncoached participant on final candidate. |
| M4-14 | Browser portion proven in Attempt 7; real host rename, remote identity, keyboard, and physical touch remain platform/device observations. |
| M4-16, M4-17 | Physical one-handed review, native hit targets, cross-device Undo/read convergence, and TalkBack. |

---

<a id="attempt-8-gate"></a>
## Attempt 8 Gate — `eng/verify-linux.sh` soundness repair

- **Base:** `e323011607d3eea38e33f6d2e4827f4090b4906a` (`origin/main`).
- **Defect:** `eng/verify-linux.sh` ignored `$?` and matched `^(FAIL|Unhandled exception)` on stdout, while `ContractTests/Program.cs` catches failures, writes `System.Exception: <name>` to stderr, and sets `Environment.ExitCode = 1`. A failing partial default suite could print `PASS default 207/207` and exit 0.
- **Base verification:** Independently captured counts matched baseline (default 207, m4-contracts 502, m4-threads 51, m4-reading 34, m4-environments 74; 0 exceptions, exit 0 each).
- **Repair:** `run_check` now captures exit status, treats `System.Exception` as failure, and enforces reference count floors.
- **Control (`artifacts/m4-attempt-8/gate-control.sh`):** Stub printing 5 `PASS` lines + caught exception + exit 1 → old logic `PASS default 5/5` (`old_exit=0`); new logic `FAIL default exit=1 pass=5 fail=1` (`new_exit=1`).
- **Gate after change:** Exit 0, `SUMMARY build=0 warnings/errors; counts=default=207 m4-contracts=502 m4-threads=51 m4-reading=34 m4-environments=74; default + all M4 contract suites and package guards passed`. Browser/Android/notification suites keep separate runners.

---

<a id="attempt-8a"></a>
## Attempt 8A — Slice A: Interleaved desktop review and decision (M4-03, M4-11)

- **Tested base:** `b86ffd4043174ee8bc75c09bfa5cc0bb99669b3b`; write boundary `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` only (verified test diff SHA-256 `dd565f69908626c711c224108d090b22c0e292dba43c4da23782b2dff99a2060`; follow-up SHA-256 `acf7d8bbd9e28e05cdc712468cc8e83f4158748c6c6a6a7c51e2d6c918401f5c`).
- **Journey:** Studio Codex + Balcony Claude rows sharing `thread-0001`; child/root completions, Chromium virtual-time reading interval, settle, approval resolution, duplicate root, stale settle, disconnect/Retry preserving review/draft without duplicate send.
- **Verification:**
  - Coordinator outside-sandbox: `viewport-smoke.test.mjs` 3/3 pass (`M4 interleaved review and decision` 546 ms; prior candidate 597 ms); `./eng/verify-linux.sh` 207/502/51/34/74 (worker's `96/96` reading was sandbox stdout truncation); `--m4-threads` 51/51; inline fixture-store probe exit 0.
- **Scratch mutations (3/3 confirmed killed):**
  - `child-treated-as-root`: killed by `child completion keeps the parent Working` (616 ms sweep).
  - `duplicate-root-recorded-twice`: killed by neighbour assertion (`child completion keeps the parent Working`).
  - `background-child-steals-claude-focus` / `child-event-selects-claude-thread`: killed at `Codex child completion: selected composite key`.
- **Limits:** Two fixture routes only; native two-provider concurrency, transport replay/once-only delivery, account isolation, and packaged Windows UI remain open.

---

<a id="attempt-8b"></a>
## Attempt 8B — Slice B: Scoped desktop Undo and recovery (M4-16)

- **Lane & base:** `m4/lane-b` at `7140b85`; UI patch SHA-256 `f74173eacf794189cfb910e2db07f59449373dfdb48a05b28ec3c59d30d7d263`.
- **Boundary & defects fixed:** `js/main.js`, `js/state.js`, `tests/viewport-smoke.test.mjs`. Base `renderTranscript` lacked settled overflow menu route and captured Reopen cleared settlement / overwrote review reason during a newer pending decision; `transitionUndoSettle` also accepted during a newer decision. Both persistent recovery entries now route through one guarded transition checking completion ID and pending decision; selector updated to locate last `li` structurally.
- **Coordinator outside-sandbox verification:**
  - `M4 settled review recovery`: 1 pass (495 ms); whole `viewport-smoke.test.mjs` 4/4; `theme-contract.test.mjs` 1/1; `accessibility/tests/run-tests.mjs` 37/37; `./eng/verify-linux.sh` 207/502/51/34/74 + both package guards; `--m4-reading` 34/34.
- **Scratch product mutations (4/4 killed):**
  - Recovery rewrites completion identity → killed (`persistent recovery preserves work identity and transcript`).
  - Pending-decision fence removed from `transitionRecoverReview` → killed (`stale recovery leaves the newer decision as the only action card`).
  - Settled menu callback replaced by toast → killed (`settled menu reopens review after Undo expires`).
  - Pending-decision fence removed from `transitionUndoSettle` → killed (`stale Undo leaves the newer decision as the only action card`).
- **Limits:** Desktop fixture controls only; one-handed Android, 48 dp native hit targets, and cross-device Undo remain device work.

---

<a id="attempt-8c-8d"></a>
## Attempt 8C & 8D Coordinator Verification (`hermes-coordinator`)

- **Coordinator / Base:** `hermes-coordinator` (`m4-linux` r11, `gpt-6-luna` xhigh), base `5e4f09985a5caf547b453c33bc3b0291b86c4ee1`.
- **Slice D (M4-17 / M4-19 notification landing) — ACCEPTED:** Lane commit `11c2984`, merged `--no-ff` as `2de3c35`. `npm --prefix integrations/t3/android/ui test` 52/52 (+5), `notifications/tests/run-tests.mjs` 32/32, Linux gate 207/502/51/34/74. Coordinator base-vs-fix control: base `notificationTap.ts` fails 0/1; change passes 1/0.
- **Initial Slice C (`lane-m4-C`) — NOT ACCEPTED:** (1) Failed on collapsed `#head-working` (`aria-expanded="false"`); after expanding, passed in 1,249 ms. (2) Did not discriminate: passed on base `js/main.js` in 1,398 ms, leaving the 29-line product hunk unproven. Retained uncommitted on `lane-m4-C`.

---

<a id="attempt-8d"></a>
## Attempt 8D — Slice D: Android notification landing at first unseen (M4-17, M4-19)

- **Lane & base:** `lane-m4-D` at `5e4f09985a5caf547b453c33bc3b0291b86c4ee1`; boundary `notificationTap.ts`, `PhoneReviewScreen.tsx`, `p1Adoption.test.ts`.
- **Change & assertion:** `notificationTap.ts` snapshots read position, selected thread key, and local transcript before resolution, calling `deepLinkOpenSequence` only when both keys match target (otherwise explicit anchor or target `currentSequence` tail; revoked → `refused`). Stale tap with sequences `4, 9, 15` and read cursor `4` lands on `9` (base failed `4 !== 9`).
- **Verification:** `p1Adoption.test.ts` 13/13; `npm --prefix integrations/t3/android/ui test` 8/8 test files (52/52 checks on coordinator merge). Three mutant outcomes encoded in tests. FCM delivery, lock-screen privacy, and device routing remain live M4-19 checks.

---

<a id="attempt-8c-rework"></a>
## Attempt 8C Rework — Slice C: Desktop streaming reading position (M4-17)

- **Branch & base:** `work/codex-m4-17` at `23d9a072e07de31d3ff7cc788ce3f654c5b55f23`; test-only diff (`viewport-smoke.test.mjs`, patch SHA-256 `3999da275a575377df45db57fc689272c67c892e8e1737b2196671cecf938c70`); `js/main.js` and `js/announce.js` unchanged.
- **Characterization (1240×860):** Peer `env-studio-b1e4/thread-0001` held `scrollTop=320` (`Office line 5`); reader `env-studio-7f3a/thread-0001` held `scrollTop=640` (`Billing line 13`, 2,054 px from tail) through child append, disconnect banner, and Retry with zero child announcements; Jump reached 0 px from tail and focused appended child note; root + duplicate emitted one `"Billing CSV export is ready for review."` live-region mutation; peer retained `320`.
- **Verification:** Focused `M4 streaming reading position` 1/1 (1,155 ms); full `viewport-smoke.test.mjs` 5/5; accessibility 37/37; `dotnet build Harness.sln` 0 warnings/errors; `eng/verify-linux.sh` 207/502/51/34/74; serial desktop regressions 8/8.
- **Scratch controls (3/3 killed):**
  - Scroll to tail on every render → exit 1 (`child update: held visible anchor`, `'Billing line 66'` vs `'Billing line 13'`).
  - Remove Jump's focus call → exit 1 (`Jump to latest focuses the last rendered item`).
  - Publish duplicate completion in live-region → exit 1 (`live-region mutation count for root plus duplicate`, 2 entries vs 1).

<a id="attempt-8c-8e-coordinator-note"></a>
### Coordinator verification note (`hermes-coordinator`) on Slices C & E

- Coordinator ran both new tests on the branch vs reverted base product code:
  - `M4 streaming reading position`: branch pass (1,308 ms), base pass.
  - `M4 large-text question and picker`: branch pass (1,478 ms), base pass (1,425 ms).
- Neither test separates base from product change; `attempt-8e.md`'s claim that Escape previously left the picker open is **withdrawn** (base already closes picker and returns focus). Both tests remain valuable regression coverage; coordinator accepted `attempt-8e`'s 4-line `js/main.js` ordering hardening and `styles/app.css` narrow-width hardening.

---

<a id="attempt-8e"></a>
## Attempt 8E — Slice E: Browser large-text question and picker (M4-18, M4-05)

- **Branch & base:** `work/codex-m4-17` at `87aaefd031037b51d28c52d4392c903b6d64e7db`; UI patch SHA-256 `e7e4c1eeeedfcca601783a9b01ba1760f4d2d0089a5f44fe6a8e5d09e55eb6be`.
- **Setup:** CDP `620×540`, `deviceScaleFactor=2` (200% zoom proxy for 1240×1080), `prefers-reduced-motion=reduce`, and `620×200` reduced visual height for composer submit (`Recheck the regional totals.`).
- **Verification:** Focused 1/1 (1,362 ms); viewport+theme 7/7; accessibility 37/37; `dotnet build` 0 warnings/errors; `eng/verify-linux.sh` 207/502/51/34/74; serial desktop + `focus-colors` 9/9.
- **Geometry & theme proof:** 148-char code token wrapped (`clientWidth 540 / scrollWidth 540`, `codeInk` right 577.17 ≤ 580); actions stacked (`y=302–342`, `358–398`, `x=40`); `env-studio-7f3a/thread-0101` + Codex picker captured in light/dark on toggle and reload (`rgb(34,33,31)` / `rgb(255,255,255)` vs `rgb(240,239,237)` / `rgb(48,48,46)`), Escape closed picker and returned focus to `model-picker`.
- **Scratch controls:** `row` (`flex-flow: row nowrap`) exit 1 (`question actions stack vertically`); `clip` (`height: 48px; overflow: hidden`) exit 1 (`full readable geometry of question and code`); `focus` (delete `popoverReturnFocus.focus()`) exit 1 (`Escape returns active element to picker invoker`). Note: `base` and `css-only` scratch replays were qualified by the coordinator note above.
- **Captures (local `artifacts/m4-attempt-8/e/`):** 10 PNGs + `before-question.png` (`da440a8e...`) + `contact-sheet.jpg`.
- **Limits:** Packaged Windows visuals, Windows display scaling, physical keyboard, OS high contrast, Android 200% scaling, native IME, TalkBack, and Android Back remain blocked.

---

<a id="attempt-8f"></a>
## Attempt 8F — Slice F: Codex two-native-thread resume (M4-02, M4-04, M4-06)

- **Branch & base:** `lane-m4-F` at `2de3c3535b815d2c4aa94f68b286e6abc0d3f9a3` (assigned `main` `dcce5817...` differed only by `attempt-8c-8d.md`).
- **Scope:** `integrations/t3/drivers/codex/live-two-thread.mjs` + receipt; Node `v26.14.0`, Codex CLI `0.174.0` (`/home/dev/.local/bin/codex`).
- **Checks:**
  - `node integrations/t3/drivers/codex/run-vector-tests.mjs` → exit 0, 9/9.
  - `node integrations/t3/drivers/codex/live-two-thread.mjs --offline-self-test` → exit 0, 4/4 (stub journey + swapped IDs, duplicate IDs, mutated model telemetry controls).
  - Live `CODEX_EXE="$(command -v codex)" node .../live-two-thread.mjs` → **exited 1 before `initialize` RPC**: `Codex's Linux sandbox uses bubblewrap and needs access to create user namespaces.` (plus read-only filesystem errors creating PATH aliases). No live requests occurred; requires host with bubblewrap user namespaces.

---

<a id="attempt-8g"></a>
## Attempt 8G (+ Refresh) — Slice G: Windows archive bytes exercised in Chromium (M4-12, M4-01)

- **Initial archive (`1997ef07464dd7893ef87955129b3fab35ea5647`, without Slice C):**
  - `eng/package-linux.sh --evidence-dir artifacts/m4-attempt-8/package` → exit 0, 67 files, `CustomHarness-0.1.0-preview.1-windows.zip` (2,165,693 bytes), SHA-256 `D632AFACAF60E3CFBFC6F6EB844642012879ED159B48FC001E092A4FCA31025C`.
  - `eng/verify-package-contents.sh` → `SUMMARY package contents PASS`.
  - Extracted UI serial browser run (`viewport-smoke`, `theme-contract`, `focus-colors`) → 7/7 pass (`ARCHIVE_TEST_EXIT=0`).
  - Archive-level controls: removing `js/announce.js` + manifest entry → exit 1 (closure verifier rejects); mutating `styles/app.css` → exit 1 (hash mismatch).

<a id="attempt-8g-refresh"></a>
- **Refreshed archive (`868122974e78cd535bfa101fb60de52a5dc4e83c`, post-C/E/gate-cleanup):**
  - Integrated M4-17 characterization, M4-18/M4-05 picker (`8293ca9`), and gate NETSDK cleanup (`bbf4db8`).
  - `CustomHarness-0.1.0-preview.1-windows.zip` (2,165,677 bytes), SHA-256 `EFF4347DF7680E7352ADA06E375B8A0073CD1C7FEAC878E796D3824F8BCB7A51`; `SUMMARY package contents PASS`.
  - **Build hygiene noted:** `eng/software-build/scripts/__pycache__` and `viewport-smoke` rewrites of `C1/02/captures/` dirty the tree and cause `package-linux.sh` to refuse until cleaned/restored. Windows host shell, WebView2 bridge, recovery, and signed APK remain open.

---

<a id="attempt-9"></a>
## Attempt 9 — C1/09 integration and post-restart Android readiness

- **Date:** 6 December 2026 (Asia/Dhaka) · **Role:** M4 integration owner, direct mode, `M4-plan-r7` / `M4/1` (`ab5716fd`).
- **Handback:** `m4/C1-09` (`0bb5f8e1633b8334d5cf9df076f5507bb6cb40c5`, base `91838fae79232ef7ef76cbe6a7f2b36904c69908`), integrated at `0bb5f8e` (`docs/evidence/milestone-4/C1/09/attempt-1.md` only).
- **C1/09 result:** Tested `ad310ff398844f62a1b7ed9cc1bcc2db` (`Desktop.exe` `F1387100...`) with isolated WebView2 folder; observed **one unique target window**. One Tab request returned `"foreground window did not report a process id"`; input/focus unknown; no screenshot or completed keyboard review; stopped after 60 s (`ExitCode = -1`). M4-05 remains Partial.
- **Post-restart Android recheck:** Administrator PowerShell reported `Microsoft-Hyper-V-All` and `HypervisorPlatform` Enabled, `-list-avds` → `ch-api36` (API 36 `system.img` 4,415,553,536 bytes), yet `emulator.exe -accel-check` still returned exit 6 and `adb.exe devices -l` failed to start daemon (exit 1); `systeminfo`/CIM blocked by restricted shell.
- **Disposition:** C1/09 integrated; tested product tree still covered by `bf0974d` manifests; M4 remains **1/20 accepted**.

<a id="attempt-10-contract-catalog-repair"></a>
## Attempt 10 — Local stub contract and assertion catalog repair

- **Date / tested revision:** 12 December 2026 · branch `alpha/s04`, `HEAD` `7faedb2ce80b66affa3cb2b2a390fd64e1be6220`; dirty before and after, preserving the existing local-gateway slice; no commit.
- **Assertion:** `M4HarnessKind` adds `Unavailable` and `LocalStub`; the five existing harness entries remain unchanged. The canonical `M4Contracts.cs` pin moved `d2d861882999f50fdc908683ee694c73af2f0ecfe3150f1d0785779e3376815e` → `ed1dc2587640a0bb3912ba0f7b5789ace77fc27675bbcfc2adc2729369c15541`. Regenerated the 39-entry manifest; its SHA-256 moved `37970e5ba4b6aff0948dfb769f5e693d53a3baf9c6de99effc933cfcf191ba07` → `76f52e0b389922eb7ba2bacffc2dde9bc6b9f72b117a1b42bfc4997747cf660c`, recorded in `docs/contracts/m4/README.md`. `M4LocalProtocol.cs` canonical hash moved `11f132d3b977379b4d8857968625e1e27ad9bfd3c7f01530b29ecdf7e49b6069` → `c333d95eeaf1d1d1c259531c1527f79a79485da3d47dddb64e5ecc3d3dfd4b70`; no existing M4 manifest or separate assertion pin covers that protocol file, so no additional contract artifact was introduced.
- **Catalog truth:** `default.json` retains the feature assertion “m4-local stopped approval remains settled with no active native turn”; the coordinator contract test exercises that stopped-turn/approval transition and verifies no active native turn remains. The default catalog has 297 rows and executes 298 xUnit cases including its inventory test. `m4-contracts.json` keeps 502 rows; its two hash-bearing names were updated to the recomputed source hash and manifest SHA prefix because the scenario still executes 502 assertions. Its catalog inventory test passes; suite total is 503.
- **Verification (all exit 0, zero skipped):** `PATH=/home/dev/.dotnet:$PATH dotnet test tests/ContractTests` → `Passed! - Failed: 0, Passed: 307, Skipped: 0, Total: 307`; M4 filters `M4ContractsScenarioTests` 503/503, `M4ThreadStateScenarioTests` 58/58, `M4ReadingScenarioTests` 37/37, `M4EnvironmentScenarioTests` 78/78. `HTTP_PROXY=http://127.0.0.1:8899 HTTPS_PROXY=http://127.0.0.1:8899 NO_PROXY=127.0.0.1,localhost,::1 PATH=/home/dev/.dotnet:$PATH bash eng/verify-linux.sh` → `SUMMARY build=0 warnings/errors; counts=default:298 m4-contracts:503 m4-threads:58 m4-reading:37 m4-environments:78; default + all M4 contract suites and package guards passed`. Node with `PATH=/home/dev/.dotnet:$PATH C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome C1_BROWSER_NO_SANDBOX=1`: desktop-ui suite 24/24; Linux bridge journey + local-gateway suite 8/8. `git diff --check` passed.
- **Limits / next blocker:** Linux compilation and browser fixtures do not qualify packaged Windows runtime behavior. Continue with the existing Windows packaged host and device acceptance blockers in the M4 register.
