# Independent Release Read — Alpha, M4 Completion, Proposed M6, and Rebuild

- **Auditor:** Neon (independent auditor, Antigravity CLI)
- **Revision:** `a2eb30d2e3a9fadd64ab14b601b1489eea9e0de2` (detached `HEAD`, `/home/dev/work/audit-alpha-read`, worktree of `/home/dev/projects/Frankenstein-Harness`)
- **Dirty state:** Clean tracked tree (`?? AUDIT-BRIEF-M5-READ.md`; `?? docs/audit/NEON-ALPHA-READ.md` written by this audit; 0 tracked edits)
- **Verified gates (Linux x64, `DISPLAY` unset, no `xvfb-run`/`appimagetool`, .NET `9.0.300`, Node `v26.14.0`, Chromium 1254 `C1_BROWSER_NO_SANDBOX=1`):**
  - `bash eng/verify-linux.sh` → exit `0` (47 s; **297 / 503 / 58 / 37 / 78 = 973** checks, 0 warnings/errors, 61 UI assets, package/demo guards pass)
  - `bash eng/verify-all.sh` → exit `0` (1m34s; 24 suites: `desktop-ui-browser-tests` 21/21, `linux-host-journey` 1/1, `accessibility-tests` 37/37, `android-ui` 52/52, `android-notifications` 32/32, `cross-device` 10+10)
  - `node --test src/Desktop.Linux/tests/` → exit `0` (20/20)

---

## Executive Answer

**Not releasable as a usable alpha today.** The Linux gates are genuinely green and the Linux package builds reproducibly, but the M4 review inbox UI is wired exclusively to a three-sentence echo stub (`M4LocalTurnProvider`) that runs zero AI models, zero tools, and opens no workspace. Shipping now ships a fixture demo, not a usable coding harness.

| Question | Verdict | Read |
|---|---|---|
| **Q1. Usable alpha now?** | **FAIL** | Not releasable. Needs ~1–2 weeks (guess) to wire one real agent route into `M4LocalGateway`, fix 2 defects, and pass one real Linux display session. |
| **Q2. Full M4 completion?** | **FAIL** | **1 accepted** (`M4-08`, disputed by route matrix), **16 partial**, **3 open**. ~4–8 wk code + ~1–3 wk env sign-off + unbounded vendor blockers (`M4-09`, `M4-10`). |
| **Q3. Proposed M6 (profiles + DeepSWE)?** | **PARTIAL** | Useful M3/Core primitives exist, but blocked on `AF-01`. Bounded M6: **5–8 weeks**; full DeepSWE analysis is an unbounded research tail. |
| **Q4. Build from scratch?** | **PARTIAL** | **Do not rewrite.** Keep ~55k+ LOC of proven core/UI/packaging; rebuild only the missing runtime glue (`AF-01`) and cut scope. |

---

## Q1. Can a usable alpha be released now? — **FAIL**

### Definition of "usable alpha"
A stranger (or the owner on a clean machine) can install one artifact, open the app, connect a real Git repo and at least one real AI coding model/harness, submit a task, watch real work stream, review the result, and settle or iterate — with known limits documented honestly. A package that builds and echoes canned text does not qualify.

### What a real Linux user can vs. cannot do today
- **Can do (with caveats):** Extract the reproducible `.tar.gz` (107 MiB, `docs/evidence/milestone-5/LX-05.md:11-12`) or install the `.deb` (86 MB, `LX-05.md:28`), given `.NET 9` runtime (unless `--self-contained`, `docs/PORTABLE-LINUX.md:3`) and either `.deb` setuid `chrome-sandbox` or `ELECTRON_DISABLE_SANDBOX=1` (`PORTABLE-LINUX.md:22-26`). In `desktop-ui`, they can create threads, stream three canned chunks, settle/undo, and open all nine utility drawers (`LX-04.md:9-16`). Via **CLI pipe only** (`Coordinator send ...`), legacy M3 runs `/plan-project` and `/execute-plan` on DeepSeek/Z.ai using single-shot JSON file-replacement arrays (`src/Coordinator/ProjectExecutionWorkflow.cs:46-49, 239`).
- **Cannot do at all:**
  1. **Run a real AI model or coding task from the M4 UI.** `M4LocalGateway` (`src/Coordinator/M4/LocalGateway/M4LocalGateway.cs:21-22, 49, 521-528`) hardcodes `m4-local-deterministic` / `m4-local-deterministic-v1` and delegates turns to `M4LocalTurnProvider` (`src/Coordinator/M4/LocalGateway/M4LocalTurnProvider.cs:3-22`): *"Deterministic local-only response source. It executes no tools and opens no workspace."* Every prompt echoes a canned three-chunk reply. None of `integrations/t3/drivers/{codex,claude,deepseek,kimi-desktop}` are wired into `Coordinator` (`docs/AUDIT-FINDINGS.md:16, 55-68`).
  2. **Rely on Linux desktop visuals.** No `$DISPLAY`/`xvfb-run` here; window render, tray, `nativeTheme`, XDG portal, Wayland HiDPI, and Orca are `PENDING-DESKTOP-SESSION` (`docs/demo/W4.md:21`, `docs/evidence/milestone-5/LX-03.md:32`).
  3. **Stop browser assistance from the Linux tray.** `src/Desktop.Linux/main.mjs:230-232` sends `{ type: "send", text: "/assist stop" }`, which `M4BridgeCore.HandleSendAsync` (`src/M4Bridge/M4BridgeCore.cs:380-429`) routes to `EchoAsync` (`/status`) instead of `/assist stop`.
  4. **Use Windows packaged UI, Android, or multi-device sync.** Windows packaged launch/keyboard remains blocked (`C1/06`–`C1/09`, `docs/checkpoints/M4-ASSIGNMENTS.md:203-204`); the signed APK (`N1/02`) is an empty upstream T3 shell showing `"No environments connected."` because `integrations/t3/android/ui/src/components/**` is excluded in `tsconfig.json:16` and unmounted by `apply-frankenstein-harness-overlay.ps1` (`AF-10`, `docs/AUDIT-FINDINGS.md:25, 152-159`).

### Minimum viable path to a Linux-only alpha
1. **Wire one real route into `M4LocalGateway` (`AF-01`):** connect live-proven Codex (`integrations/t3/drivers/codex/codex-driver.ts`) or DeepSeek (`dsh --profile acp` / `DeepSeekConnection`) with real workspace binding, streaming, `turn.interrupt`, and `decision.resolve`.
2. **Fix 2 defects & verify display:** route tray `stopAssistance` via `utility.assistance.action`, fix `<=480px` picker overflow (`AF-11`), run one real Linux display check, and pass `.github/workflows/ci.yml` (`linux` + `linux-package-smoke`).
3. **Honest alpha release note:** ship `--self-contained` `.tar.gz` + `.deb`, dropping Windows packaged runtime, Android, cloud relay/FCM, and Claude/Kimi/ZCode.
- **Effort (guess):** **1–2 weeks** (optimistic 4–6 d; likely 1.5–2 wk; pessimistic 3–4 wk on wire/approval drift).

---

## Q2. How far are we from full M4 completion? — **FAIL**

**Verified count (`docs/MILESTONE-4.md:104-123`):** **1 Accepted (`M4-08`), 16 Partial, 3 Open (`M4-07`, `M4-10`, `M4-20`)**.

**Register contradiction:** `docs/MILESTONE-4.md:111` marks `M4-08` **Accepted (5 Dec)**, while `docs/contracts/m4/route-capability.json:19-24` marks `"deepseek"` **`"partial"`** because ACP wire `session/resume` hung 180 s across three shutdown methods — and DeepSeek is unwired in the UI (`AF-01`).

| Row | Status | Missing proof | Blocker class | Code est. (guess) |
|---|---|---|---|---|
| **M4-01** | Partial | Packaged Windows T3 UI + real driver E2E + restart | Code (`AF-01`) + Windows | 3–5 d (shared `AF-01`) |
| **M4-02** | Partial | Two live threads reopened across restart | Code (`AF-01`) + runtime | 1–2 d post-`AF-01` |
| **M4-03** | Partial | Lifecycle + child completion on live client | Code (`AF-01`) | 1–2 d post-`AF-01` |
| **M4-04** | Partial | Model pick, unavailable error, switch on live turn | Code (`AF-01` multi-route) | 2–4 d |
| **M4-05** | Partial | Packaged Win light/dark + dark restart, keyboard, High Contrast, DPI, phone picker | Code (`C1/06`–`C1/09`, `AF-11`) + Win + phone | 2–4 d + Win/phone |
| **M4-06** | Partial | Displayed route/thread IDs in UI on live Codex turn | Code (`AF-01` Codex) + Codex auth | 2–3 d |
| **M4-07** | **Open** | Live Claude session/permission/resume (`claude/src/transport.ts:275` `"not wired"`) | Code + paid Claude / `ANTHROPIC_API_KEY` | 3–5 d post-account |
| **M4-08** | Accepted* | *Disputed:* `route-capability.json:21` is `partial` (wire `session/resume` hung 180 s); no UI wiring | Vendor (`dsh` ACP) + Code (`AF-01`) | 1–2 d UI; vendor unbounded |
| **M4-09** | Partial | Harness-as-controller on Kimi Work desktop (`QK/02` proved phone→desktop only) | **Unbounded external:** no Moonshot controller API (`M4-ASSIGNMENTS.md:212`) | Unbounded unless vendor ships API or descope to `kimi acp` |
| **M4-10** | **Open** | ZCode task round-trip, reconnect, contention (`drivers/zcode/` absent) | **Unbounded external:** no account/pairing or confirmed API (`route-capability.json:39`) + Code | 3–5 d *only after* API & account |
| **M4-11** | Partial | Live two-route concurrent review/decision/reconnect (`E1/01` scripted) | Code (`AF-01`) + 2 live routes | 2–3 d |
| **M4-12** | Partial | One clean SHA: Win pkg + rebuilt APK + 5 routes + cellular + visual | Code (`AF-01`, `AF-10`, Win `PipeNaming`) + Win + phone + keystore + relay/FCM | 3–5 d release integration |
| **M4-13** | Partial | Second device over another network, enrollment, convergence, revocation | Deployed Connect identity/relay + Code | 3–5 d + infra |
| **M4-14** | Partial | Packaged Win hover/focus, real keyboard, High Contrast, touch, remote rename | Win + phone + relay | 0.5–1 d + env sign-off |
| **M4-15** | Partial | Custom Android UI mounted (`AF-10`), physical cellular + 5 routes | Code (`AF-10`, `tsconfig.json`) + phone + relay/FCM + 5 routes | 1–2 wk + hardware |
| **M4-16** | Partial | Physical Android 48 dp review + cross-device Undo | Code (`AF-10`; reload Undo limit `LX-01.md:30`) + phone + relay | 1–2 d + device |
| **M4-17** | Partial | Cross-device "Since you last looked", Jump to latest, TalkBack | Code (`AF-10`) + phone + relay | 1–2 d + device |
| **M4-18** | Partial | Phone 200% font, IME, system Back, reduced motion, TalkBack | Code (`AF-10`) + phone | 1–2 d + device |
| **M4-19** | Partial | Live FCM push, generic lock-screen preview, tap routing (stub sim only) | Code (`AF-10` FCM) + relay + `FCM_SERVICE_ACCOUNT` + `google-services.json` + phone | 2–4 d + infra/device |
| **M4-20** | **Open** | Uncoached desktop+phone walkthrough, defect fixes, recheck | Human participant + all above + rework | Unbounded |

### Aggregate M4 gap
- **Code work doable here (guess):** **~4–8 weeks** (`AF-01` multi-route live gateway ~2–3 wk; `AF-10` compiled Android UI/notif mounting + removing `clerk.t3.codes`/`com.t3tools.t3code` ~1.5–2.5 wk; Connect/FCM client wiring ~1 wk; Windows WebView2 startup/packaging polish ~1 wk).
- **Environment sign-off (guess, once provisioned):** **~1–3 weeks** (Windows host, physical phone, keystore, Claude auth, Connect/FCM deployment).
- **Genuinely unbounded (refuse to date):** `M4-09` (no Moonshot desktop controller API), `M4-10` (no ZCode account or programmatic API), `M4-08` vendor ACP `session/resume`, and `M4-20` (human participant + rework). Full 20/20 sign-off is **impossible without vendor changes or owner scope cuts**.

---

## Q3. Proposed M6 (per-model discipline profiles + DeepSWE benchmark) — **PARTIAL**

### Reusable foundation today
- **Catalog & routing:** `src/Core/Models.cs:5-138`, `src/Core/ModelRouter.cs:22-173` (capability/context preflight, per-provider concurrency caps).
- **M3 role switching & global policy:** `src/Core/FixtureProtocol.cs:14-16, 30-36, 57` (`ProjectModelProfile`, `ModelFallbackProfile`, `PlanningPolicy`). Skills are run-global, not per-model; planner/worker/reviewer prompts are hardcoded (`src/Coordinator/ProjectPlanningWorkflow.cs:29-47`, `ProjectExecutionWorkflow.cs:46-51`).
- **A/B worktree runner:** `src/Core/ModelComparisonProtocol.cs:8-148`, `src/Infrastructure/ModelComparisonRunner.cs:10-144` (disposable Git worktrees + token/spend caps). **Catch:** live `/compare` is disabled (`src/Infrastructure/FixtureJournal/Comparisons.cs:28-46` returns `"A live comparison is unavailable"`).
- **Providers & telemetry:** `src/Providers/OpenAiCompatibleConnection.cs`, `DeepSeekConnection.cs`, `ZaiConnection.cs`, `src/Core/ModelToolProtocol.cs`, `GoalReview.cs`, `RequestUsage.cs`.

### Must be created
1. **Prerequisite — multi-turn agent executor:** `ProjectExecutionWorkflow.cs:46-49, 239` handles only single-shot JSON file replacements; T3 CLI drivers are unwired (`AF-01`).
2. **Per-(model, role) discipline format:** declarative planner/executor/reviewer profiles (decomposition, read-before-edit, test-before-submit, tool allowlists, repair limits, compaction/escalation) bound to `ModelRoute`.
3. **Runtime enforcement:** Coordinator guards rejecting violations (not prompt-only hints) + contract/mutation tests.
4. **Live Docker benchmark runner & reporting:** wire live models into `ModelComparisonRunner`, containerized SWE-bench grading, pass@1/pass@k, cost/latency telemetry, and failure taxonomy.
5. **Empirical tuning:** model × task × replicate × profile sweeps, trajectory diagnosis, and holdout validation.

### Schedule ranges (guesses, with named variance drivers)

| Workstream | Optimistic | Likely | Pessimistic | Variance drivers |
|---|---|---|---|---|
| **A. Engineering** (agent bridge/loop + discipline schema + runtime guards + live Docker runner + reporting) | **3–4 wk** | **6–10 wk** | **12–16+ wk** | Wrapping CLI agents (`codex`, `claude`, `dsh`) vs. native C# tool loop; provider count; Docker stability |
| **B. DeepSWE analysis & tuning** *(research)* | **2–3 wk** *(bounded)* | **4–8 wk** | **3+ mo / unbounded** | Task count (30 vs. 500), replicates, API spend ($200–$2,000+/sweep), rate limits, model churn |
| **Combined M6** | **5–7 wk** | **10–18 wk** | **Unbounded** | Open-ended empirical optimization |

**Research-tail warning:** Full DeepSWE-style tuning is a **research program with an unbounded tail**, not a deterministic engineering deliverable. **Bounded M6 (5–8 weeks total, guess):** fix (1) **3 accessible models** (Codex, DeepSeek, Z.ai/Claude API), (2) **30–50 pinned Docker tasks** (20 tune / 20–30 holdout), (3) **2–3 Coordinator-enforced profiles per role**, (4) **one** tune + **one** holdout sweep capped by `ComparisonSpec.TotalTokenBudgetCap`/`TotalSpendCap`, and (5) a dated report freeze.

---

## Q4. Would it be easier to build from scratch instead? — **PARTIAL**

**Answer: Continue on this codebase with targeted consolidation of the glue — do not rewrite.**

- **Insane to rebuild (~42k+ LOC product + ~17k LOC tests, 973-check Linux gate, 24 `verify-all` suites):** `src/Core` (4,576 LOC), `src/Infrastructure` (10,817), `src/Coordinator` (8,074), `src/Providers` (547) — M2 1–20 slots, DAG prerequisites, candidate repair, fsync journal/crash recovery, M3 `ModelCatalog`/`ModelRouter`/switching/usage ledger, security-audited M4 state machines (`AF-02`/`AF-04`/`AF-14`/`AF-25`), `ModelComparisonRunner`, and 6 Linux seams (`LX-02`); `integrations/t3/desktop-ui` (13,423) + `accessibility` (2,401) — WCAG AA inbox, 9 drawers (`LX-04`), compiled a11y + drift guard, 21 Chromium + 37 a11y tests; `src/M4Bridge` (990), `src/LinuxHost` (572), `src/Desktop.Linux` (1,529), deterministic packaging (`LX-05`), and live wire/Android findings (`D1/01`, `D3/02`, `N1/02`).
- **A rewrite fixes zero external blockers:** Claude auth, Moonshot Kimi Work API gap, ZCode account/API, physical phone, Connect/FCM, Windows host, and headless `$DISPLAY` all follow a rewrite identically.
- **Worth rebuilding or cutting:** (1) Replace `M4LocalTurnProvider` and unify the three disconnected islands (`AF-01`: M3 `FixtureJournal`, M4 echo gateway, standalone drivers) behind one real-agent adapter layer; (2) defer or cleanly replace the uncompiled Android overlay (`AF-10`, `tsconfig.json:16`); (3) retire legacy WPF views (`src/Desktop`, 2,787 LOC) once WebView2 hosts `LX-04` drawers (`AF-15`), plus the 411-LOC `FixtureJournal.cs` sibling.
- **Cheapest credible path:** Freeze Android, Windows-packaged polish, Kimi/ZCode, and cloud relay → ship a **real Linux Desktop Alpha in 1–2 weeks** (Codex + DeepSeek in `M4LocalGateway` + 1 real display check) → then pick **bounded M6 (5–8 wk)** *or* **cross-device completion**.

---

## Documentation Overstatements & Stale Receipts

1. **`docs/MILESTONE-4.md:111` vs. `docs/contracts/m4/route-capability.json:19-24`:** `M4-08` marked `Accepted`; route matrix marks DeepSeek `partial` (wire `session/resume` hung 180 s) and UI wiring (`AF-01`) is missing.
2. **`README.md:33-34, 42, 50`:** Stale pre-W3/W4 counts (`928` vs. `973`), links `W2.md`, claims `"Requires Windows 10/11 x64"` with no Linux mention.
3. **`docs/BUILD-STATE.md:1, 12`:** Title still `after wave 2 (3c8c765)`; line 12 says `"A Linux user can now run the review loop"` without noting it echoes `M4LocalTurnProvider`.
4. **`docs/PRODUCT.md:52, 68-69`:** Lists echo-stub Linux loop under `Demoable today`; line 68 still cites `"missing ... live Stop wiring"` despite `turn.interrupt` at `3da43c7` (`desktop-ui/js/main.js:1279`).
5. **`docs/OPERATIONS.md:3, 43, 74`:** Still Windows-only (`Windows Credential Manager`, `<abs .exe>`), behind `LX-02`.
6. **`docs/RELEASE-STATUS.md` & `docs/checkpoints/M5.md`:** Old M1 (`edf6341`) and pre-M4 preview receipts referencing ignored `artifacts/evidence/M5/...`.
7. **`eng/verify-all.sh:245`:** Prints `SKIP csv-project contracts (PENDING-WINDOWS ...)` yet emits `pending=none`, and omits `src/Desktop.Linux/tests/` (20 tests).

---

## Claims Not Proven

1. **Linux desktop visuals (`PENDING-DESKTOP-SESSION`):** No `$DISPLAY`/`xvfb-run`. Unproven: Electron window, tray, `nativeTheme`, XDG portal, Wayland HiDPI, High Contrast, Orca, live GNOME Keyring. *Close:* interactive GNOME/KDE `./start-harness.sh` + `xvfb-run -a bash eng/test-linux-package.sh --archive <tarball>`.
2. **Linux AppImage & `.deb` install:** No `appimagetool` (`--appimage` exits 1); `dpkg -i`/setuid `chrome-sandbox` not run. *Close:* `bash eng/package-linux-app.sh --deb --appimage` + container `dpkg -i`.
3. **GitHub Actions CI (`.github/workflows/ci.yml`):** Never executed on GitHub Actions (`linux`, `windows-package-smoke`, `linux-package-smoke`). *Close:* live CI run.
4. **Windows runtime (`PENDING-WINDOWS`):** `eng/verify.ps1 -Scope All`, `csv-project`, packaged WPF/WebView2 (`C1/06`–`C1/09`), keyboard, High Contrast, DPI, `LX-04` drawers in WebView2. *Close:* `./eng/verify.ps1 -Scope All` + Windows walkthrough.
5. **Live providers/harnesses:** No live calls to DeepSeek/Z.ai APIs, `codex app-server`, `claude`, `dsh`, Kimi Work, or ZCode ran here. *Close:* credentialed runs per `docs/MILESTONE-4-RUNBOOK.md`.
6. **Physical Android, APK rebuild, Connect relay & FCM:** No phone, `CH_KEYSTORE_PASSWORD`, relay, or `FCM_SERVICE_ACCOUNT`. *Close:* post-`AF-10` APK rebuild + deployed stack + cellular walkthrough.
7. **Sandboxed browser tests:** Chromium ran with `C1_BROWSER_NO_SANDBOX=1`. *Close:* `bash eng/verify-all.sh` on a sandboxed browser.

---

## What Would Change My Mind

- **Q1 → PASS (Linux-only alpha):** An unmocked Linux desktop-session receipt showing `desktop-ui` → `M4Bridge` → `Coordinator` running one real Codex or DeepSeek coding turn in a real repo, tray `stopAssistance` fixed, and `linux-package-smoke` green in CI.
- **Q2 (bounded M4):** Written owner descoping of `M4-09` (`kimi acp` or drop) and `M4-10` (drop ZCode), plus provisioned Windows/Android hardware, Claude auth, and deployed Connect/FCM — turning an unbounded tail into ~6–10 weeks.
- **Q3 (M6):** An existing external benchmark runner to plug into `ModelComparisonRunner` (cutting engineering to ~2–4 weeks), or demanding all 5 harnesses / 500-task SWE-bench Verified sweeps (pushing past 3 months).
- **Q4 (Rebuild):** Owner dropping multi-harness orchestration, desktop review inbox, and Git worktree integration entirely in favor of a standalone CLI benchmark script.
