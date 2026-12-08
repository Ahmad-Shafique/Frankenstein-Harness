# Repository Audit Findings

- **Baseline commit:** `4c09bc2` (`main`)
- **Audit date:** 2026-12-08
- **Scope:** Full repository (`src/`, `integrations/t3/`, `tests/`, `eng/`, `docs/`, workspace hygiene)
- **How to use this register:** Pick a finding by ID (`AF-01`–`AF-24`), implement its **Actionable fix**, verify against **Done criteria**, and update its **Status** (`Open` → `In Progress` → `Fixed` / `Accepted risk`) with the closing commit SHA.

---

## Summary Register

Status reflects the merged tree at `9456c6c`; a closing SHA names the lane merge that satisfied the done criteria. `In Progress` means part of the finding is still open.

| ID | Severity | Category | Finding | Area | Status |
|---|---|---|---|---|---|
| [AF-01](#af-01-four-way-m4-architectural-disconnection) | Critical | Architecture | M4 UI, WebView2 bridge, C# M4 backend, and harness drivers are not wired end-to-end | `src/Desktop`, `src/Coordinator/M4`, `integrations/t3` | Fixed (83f773b) |
| [AF-02](#af-02-forgeable-m4-device-approval-codes) | Critical | Security | M4 approval codes are deterministically derived from public IDs + ticks with no CSPRNG | `src/Coordinator/M4/Environments/M4EnvironmentRegistry.cs` | Fixed (7b65fac) |
| [AF-03](#af-03-ssh-mitm-shell-injection-and-pipe-deadlock) | Critical | Security | `RemoteExecutionAdapters` disables SSH host-key checking, concatenates shell strings, and deadlocks on stderr | `src/Infrastructure/RemoteExecutionAdapters.cs` | Fixed (7b65fac) |
| [AF-04](#af-04-authorization-info-leak-and-unenforced-undo-expiry-in-m4threadcoordinator) | High | Security | Revoked/mismatched actors still receive full review projections; `UndoSettlement` ignores `UndoExpiresAt` | `src/Coordinator/M4/Threads/M4ThreadCoordinator.cs`, `M4EnvironmentRegistry.cs` | Fixed (7b65fac) |
| [AF-05](#af-05-broken-css-typography-tokens-collapse-desktop-type-hierarchy) | High | UI / Aesthetics | ~30 rules assign shorthand `size/line-height` tokens to `font-size:` and `line-height:`, silently dropped by browsers | `integrations/t3/desktop-ui/styles/tokens.css`, `app.css` | Fixed (18bffa6) |
| [AF-06](#af-06-wcag-aa-contrast-failures-on-primary-buttons-and-muted-text) | High | UI / Aesthetics | Clay primary buttons (`4.23:1` light, `3.12:1` dark), accent cards, and muted text fail WCAG AA 4.5:1 | `integrations/t3/desktop-ui/styles/tokens.css`, `docs/design/milestone-4/workflow/tokens.md` | Fixed (18bffa6) |
| [AF-07](#af-07-fixturejournal-5044-line-god-class-and-blocking-io-inside-global-lock) | High | Architecture | `FixtureJournal.cs` (5,044 LOC) holds a 49-field `State`, `O(N²)` receipt saves, and sync `.Result`/`.Wait()` inside `lock (gate)` | `src/Infrastructure/FixtureJournal.cs`, `ReadinessDoctor.cs`, `WorktreeChanges.cs`, `RunHandoff.cs` | Fixed (2e2afae) |
| [AF-08](#af-08-zero-ci-and-fragmented-verification-gates) | High | Testing / CI | No CI workflow exists; neither `verify.ps1` nor `verify-linux.sh` runs the full C#, JS/TS, and Python test suites | `eng/verify.ps1`, `eng/verify-linux.sh`, `Harness.sln` | Fixed (fe7c50e) |
| [AF-09](#af-09-broken-powershell-assertion-silently-disables-handoff-authority-check) | High | Correctness | `"$fresh.Run.Id"` string-interpolation bug always evaluates false, disabling the handoff authority-leak test | `eng/test-acceptance.ps1` | Fixed (7b65fac) |
| [AF-10](#af-10-android-companion-is-an-uncompiled-component-sketch-plus-upstream-rebrand-patch) | High | Architecture | `android/ui/src/components/**` is excluded from `tsconfig.json`; Android overlay rebrands upstream T3 without wiring `android/ui` or `android/notifications` | `integrations/t3/android/` | In Progress |
| [AF-11](#af-11-desktop-ui-broken-empty-state-send-dead-controls-layout-drift-and-xss-sinks) | High | UI / Aesthetics | New Thread cannot send messages; `#attach-btn` is dead; `data-theme="system"` lacks light fallback; `.t-column`/`.composer` misaligned; unsanitized `.innerHTML` | `integrations/t3/desktop-ui/` | Fixed (18bffa6) |
| [AF-12](#af-12-readmemd-overstates-m4-code-completeness-and-extension-boundary) | Medium | Process / Hygiene | `README.md` claims partial M4 rows wait only on hardware/accounts and claims zero-edit extension boundaries that built-ins violate | `README.md`, `src/Core/FixtureProtocol.cs`, `src/Infrastructure/ExtensionRuntime.cs` | Fixed (5d44468) |
| [AF-13](#af-13-extensionmodelconnection-hardcodes-maxoutputtokens-1-and-compare-is-faked) | Medium | Correctness | `ExtensionModelConnection.TurnAsync` hardcodes `maxOutputTokens: 1`; `/compare` returns hardcoded fake metrics | `src/Infrastructure/ExtensionRuntime.cs`, `src/Infrastructure/FixtureJournal.cs` | Fixed (7b65fac) |
| [AF-14](#af-14-plaintext-client-bearer-tokens-and-m4-persistence-fsync-gap) | Medium | Security | Client bearer tokens stored plaintext in `fixture.json` with `==` comparison; M4 JSON stores omit `Flush(flushToDisk: true)` | `src/Infrastructure/FixtureJournal.cs`, `M4ThreadStore.cs`, `M4ReadingStore.cs`, `M4EnvironmentRegistry.cs` | Fixed (7b65fac) |
| [AF-15](#af-15-split-brain-desktop-shell-and-parent-directory-ui-lookup) | Medium | Architecture | Legacy imperative WPF shell and M4 WebView2 windows coexist with mismatched light/dark chrome and unstyled modals; `Desktop.csproj` does not bundle UI assets | `src/Desktop/` | Fixed (9456c6c) |
| [AF-16](#af-16-hand-rolled-contracttests-runner-limits-diagnostics-and-leaks-temp-dirs) | Medium | Testing / CI | Fail-fast `Check(bool, string)` gives no diffs, lacks TRX/JUnit output, forces brittle stdout `PASS` scraping, and leaks temp directories | `tests/ContractTests/` | Fixed (2e2afae) |
| [AF-17](#af-17-web-accessibility-library-unadopted-by-desktop-ui) | Medium | UI / Aesthetics | `integrations/t3/accessibility/web/*.ts` has zero consumers in `desktop-ui`; plain browser ESM cannot import `.ts` directly | `integrations/t3/accessibility/web/`, `integrations/t3/desktop-ui/` | Fixed (18bffa6) |
| [AF-18](#af-18-heavy-code-duplication-across-providers-desktop-hosts-and-cdp-tests) | Medium | Code Quality | ~85% copy-paste between `DeepSeekConnection` and `ZaiConnection`; duplicated WebView2 host wrappers and ~120L CDP test boilerplate | `src/Providers/`, `src/Desktop/M4/Host/`, `integrations/t3/desktop-ui/tests/` | Fixed (2e2afae) |
| [AF-19](#af-19-packaging-determinism-lockfile-mutation-and-test-dirtying-tracked-files) | Medium | Testing / CI | `package.ps1` ZIPs are non-deterministic; `package-linux.sh` dirties lockfiles and reverts via trap; browser tests overwrite tracked evidence PNGs; `NuGetAudit=false` | `eng/package*.sh`, `eng/package.ps1`, `Directory.Build.props`, `integrations/t3/desktop-ui/tests/` | Fixed (9456c6c) |
| [AF-20](#af-20-hardcoded-machine-specific-paths-across-scripts-and-tests) | Medium | Testing / CI | Personal paths (`F:\Tools\...`, `/home/dev/...`, `C:\Users\Daemon\...`, Windows Edge path) hardcoded in test/build scripts | `tests/m4/cross-device/run.ps1`, `eng/verify-linux.sh`, `integrations/t3/` | Fixed (9456c6c) |
| [AF-21](#af-21-documentation-evidence-and-binary-bloat-in-git) | Medium | Process / Hygiene | `docs/` is 73% of tracked bytes (11.27 MB), including 43 PNGs, duplicate images, a 502 KB `corehost.trace.log`, and 25 colliding `attempt-*.md` logs | `docs/evidence/`, `docs/design/` | In Progress |
| [AF-22](#af-22-stale-and-self-contradictory-entrypoints-and-process-docs) | Medium | Process / Hygiene | `docs/BUILD-STATE.md` (529L) is 34 commits stale and chronologically scrambled; `AGENTS.md` mixes M1–M4 and has broken links | `AGENTS.md`, `docs/BUILD-STATE.md`, `docs/checkpoints/M4-ASSIGNMENTS.md` | Fixed (fe7c50e) |
| [AF-23](#af-23-incomplete-product-rename-and-leftover-worktrees--artifacts) | Low | Process / Hygiene | `CustomHarness` remains in ZIPs, pipes, AppData, `@custom-harness/*`, and Android package ID; 4 stale/dirty worktrees, 29 MB `artifacts/`, missing `__pycache__/` in `.gitignore` | Repo-wide, `.gitignore` | In Progress |
| [AF-24](#af-24-misaligned-rust-first-meta-build-skills-vendored-in-eng) | Low | Process / Hygiene | `eng/initiate-software-build` and `eng/software-build` (1,636 LOC) prescribe Rust defaults inside a C#/TS repo, contradict `scripts/roles.py`, and are unwired from verifiers | `eng/initiate-software-build/`, `eng/software-build/` | Fixed (88492f6) |

---

## Detailed Findings

### Critical Findings

#### AF-01: Four-way M4 architectural disconnection
- **Severity / Category:** Critical · Architecture
- **Evidence:**
  - `src/Desktop/M4/Host/M4Bridge.cs:240-254` — `EchoAsync` only sends `new Command(commandId, "/status")` to the Coordinator pipe; no M4 thread/review/decision commands exist on the bridge.
  - `integrations/t3/desktop-ui/js/main.js:1676` — posts `{ type: "hello" }` once on load; `sendDraft()`, `doSettle()`, `resolveDecision()`, `openSwitchPreview()`, and `applyTheme()` never call `post(...)`. UI renders hardcoded `"Acme Studio"` threads from `integrations/t3/desktop-ui/js/state.js:58-168`.
  - `src/Coordinator/M4/{Threads,Reading,Environments}/` (~5,000 LOC) — zero references from `src/Coordinator/Program.cs` or `src/Coordinator/FixtureServer.cs`.
  - `integrations/t3/drivers/` — standalone scripts with no Coordinator/host wiring: `claude/src/transport.ts:274` throws `"not wired"`, `deepseek/deepseek-acp-driver.ts` is a settings/error helper, `kimi-desktop/route-assessment.mjs` is a 61-line checklist, and `zcode/` does not exist.
- **Impact:** Passing unit/contract suites create an illusion of near-completion while zero M4 user journeys execute end-to-end.
- **Actionable fix:**
  1. Choose **one** real harness first (Codex via `integrations/t3/drivers/codex/codex-driver.ts` or DeepSeek via `src/Providers/DeepSeekConnection.cs`).
  2. Wire `M4ThreadCoordinator`, `M4ReadingCoordinator`, and `M4EnvironmentRegistry` into `Coordinator` behind a real local transport (named pipe or loopback HTTP/WebSocket).
  3. Extend `M4Bridge.cs` and `desktop-ui/js/main.js` so thread creation, prompt submission, streaming output, decision approval, and review settlement hit the real coordinator and survive a restart.
  4. Gate further harness adapters and Android UI work behind that single working vertical slice.
- **Done criteria:** One end-to-end test (and manual desktop walkthrough) creates a thread from `desktop-ui`, streams a real (or local-server) turn through `M4Bridge` → `Coordinator` → `M4ThreadStore`, settles the review, restarts `Coordinator`, and reloads the persisted settled state.

#### AF-02: Forgeable M4 device approval codes
- **Severity / Category:** Critical · Security
- **Evidence:** `src/Coordinator/M4/Environments/M4EnvironmentRegistry.cs:655-663` — `NewApprovalCode` computes `HashMaterial($"m4-approve|{environmentId}|{clientId}|{requestedAt.UtcTicks}")` without a CSPRNG or secret key (contrast with `MintViewerToken` at `L649`, which uses `RandomNumberGenerator.GetBytes(32)`).
- **Impact:** Anyone who knows or guesses `environmentId`, `clientId`, and the request timestamp window can forge the 8-character device approval code.
- **Actionable fix:** Generate approval codes from `RandomNumberGenerator.GetInt32(ApprovalCodeAlphabet.Length)` (or CSPRNG bytes with rejection sampling to avoid modulo bias) and inject an optional test RNG/delegate only if deterministic tests require it.
- **Done criteria:** `NewApprovalCode` uses `RandomNumberGenerator`; unit test confirms two calls with identical `(environmentId, clientId, requestedAt)` produce different codes; `M4EnvironmentRegistryCheck` passes.

#### AF-03: SSH MITM, shell injection, and pipe deadlock
- **Severity / Category:** Critical · Security
- **Evidence:** `src/Infrastructure/RemoteExecutionAdapters.cs`:
  - `L83-L84`: hardcodes `-o StrictHostKeyChecking=no` and `-o UserKnownHostsFile=NUL` (breaks on Linux and disables MITM protection).
  - `L137`: builds `$"cd /d \"{target.WorkingDirectory}\" && {command}"` (shell injection via unescaped path/command; `cd /d` fails on POSIX hosts).
  - `L46`: passes raw `command` to `sh -lc`.
  - `L63-L66`: calls `StandardOutput.ReadToEnd()` before `StandardError.ReadToEnd()` (deadlocks if stderr fills the OS pipe buffer) and ignores `WaitForExit(15000)`'s boolean return before reading `process.ExitCode`. (Same stdout/stderr deadlock pattern appears in `src/Infrastructure/ModelComparisonRunner.cs:116-118`.)
- **Impact:** Unwired today, but a critical vulnerability and hang hazard the moment remote execution is enabled.
- **Actionable fix:** Either remove `RemoteExecutionAdapters.cs` until remote execution is scheduled, or harden it: require verified known-hosts (`StrictHostKeyChecking=yes` / pinned host key), pass argv safely / quote POSIX and Windows targets separately, read stdout and stderr concurrently (`Task.WhenAll`), and kill the child process on timeout. Also fix concurrent stdout/stderr reads in `ModelComparisonRunner.cs:116-118`.
- **Done criteria:** Zero `StrictHostKeyChecking=no` occurrences in `src/`; regression tests cover large stderr output without deadlock and timeout termination.

---

### High Findings

#### AF-04: Authorization info leak and unenforced undo expiry in `M4ThreadCoordinator`
- **Severity / Category:** High · Security
- **Evidence:**
  - `src/Coordinator/M4/Threads/M4ThreadCoordinator.cs:982-1000, 1021-1039` — `TryGateCommand` returns full `M4ThreadReviewProjection`, `ResultingGroup`, and `ResultingCursor` even when rejecting with `viewer_revoked` or `account_mismatch`.
  - `src/Coordinator/M4/Threads/M4ThreadCoordinator.cs:644, 771-800` — `MarkReviewedAndSettle` sets `UndoExpiresAt = now.AddSeconds(15)`, but `UndoSettlement` never checks `now > UndoExpiresAt`.
  - `src/Coordinator/M4/Environments/M4EnvironmentRegistry.cs:519` — `DispatchCommand` checks `ViewerTokenId` status without asserting `envelope.Actor.ClientId == viewer.ClientId`.
- **Impact:** Revoked or unauthorized callers can read thread state from denial payloads; expired settlements can still be undone directly via `M4ThreadCoordinator`; a stolen viewer token is not bound to its client ID.
- **Actionable fix:** Return `null` projection/group/cursor on auth denial; enforce `now <= existing.UndoExpiresAt` in `UndoSettlement` (returning a typed rejection code); verify `envelope.Actor.ClientId == viewer.ClientId` in `DispatchCommand`.
- **Done criteria:** Contract tests verify (a) denied `viewer_revoked`/`account_mismatch` replies expose no projection/cursor, (b) `UndoSettlement` after 15 s is rejected, and (c) mismatched `ClientId` + `ViewerTokenId` is rejected.

#### AF-05: Broken CSS typography tokens collapse desktop type hierarchy
- **Severity / Category:** High · UI / Aesthetics
- **Evidence:** `integrations/t3/desktop-ui/styles/tokens.css:70-75` defines `size/line-height` shorthand values (`--ch-text-caption: 13px/18px;`, `--ch-text-row-title: 15px/20px;`, `--ch-text-title: 20px/28px;`, `--ch-text-display: 24px/32px;`), and `integrations/t3/desktop-ui/styles/app.css` assigns them directly to `font-size:` and `line-height:` across ~30 rules (`L92, L119, L147, L180, L225, L227, L238, L331, L362-363, L384, L407, L478-479, L501, L506, L527, L548, L566, L578, L587, L593, L610, L632-633, L651, L674, L707, L739, L796, L865, L872, L879, L915, L932, L959, L962, L986, L996, L1040`, plus inline JS in `main.js:449`).
- **Impact:** CSS rejects `font-size: 15px/20px` as invalid and silently drops every declaration; the entire desktop UI renders with collapsed `16px`/browser-default sizing instead of the designed hierarchy.
- **Actionable fix:** Split each typography token in `tokens.css` (and `tokens.md`) into explicit `--ch-fs-*` and `--ch-lh-*` custom properties (e.g., `--ch-fs-row-title: 15px; --ch-lh-row-title: 20px;`), update `app.css` and `main.js`, and add a computed-style typography check to `theme-contract.test.mjs`.
- **Done criteria:** Zero `font-size: var(--ch-text-` or `line-height: var(--ch-text-` rules remain; headless Chromium test asserts exact computed `fontSize` and `lineHeight` on `.thread-title`, `.row-title`, `.section-heading`, and `.composer-input`.

#### AF-06: WCAG AA contrast failures on primary buttons and muted text
- **Severity / Category:** High · UI / Aesthetics
- **Evidence:** `integrations/t3/desktop-ui/styles/tokens.css:14-18, 44-48` and `docs/design/milestone-4/workflow/tokens.md:63`:
  - Light primary button (`#FFFFFF` on `#C15F3C`): **4.23:1** (fails AA 4.5:1).
  - Dark primary button (`#FFFFFF` on `#D97757`): **3.12:1** (fails AA 4.5:1; `tokens.md:63` has the contrast reasoning inverted).
  - Accent text on `--ch-accent-soft` (`app.css:572, 582`): **3.23:1** light, **3.80:1** dark.
  - `--ch-text-muted` on `--ch-canvas`: **2.85:1** light (`#98948C` on `#FAF8F4`), **3.70:1** dark (`#7F7D77` on `#252623`).
- **Impact:** Primary CTAs, approval card headers, and metadata fail WCAG 2.1 AA legibility in both themes.
- **Actionable fix:** Darken light `--ch-accent` for filled buttons (e.g., `#A94F30` = `5.5:1` with white) or separate `--ch-accent-fill` from `--ch-accent-ink`; in dark mode use dark ink (`#1F1E1C` on `#D97757` = `6.6:1`) or a darker clay fill; adjust `--ch-text-muted` and `--ch-accent-soft` ink to ≥ 4.5:1; expand `theme-contract.test.mjs` to measure contrast on primary buttons, approval labels, and muted text in both themes.
- **Done criteria:** `theme-contract.test.mjs` passes ≥ 4.5:1 AA contrast checks for body, primary button, approval card badge, and muted metadata in both light and dark modes, and `tokens.md` matches the corrected values.

#### AF-07: `FixtureJournal` 5,044-line God Class and blocking I/O inside global lock
- **Severity / Category:** High · Architecture
- **Evidence:**
  - `src/Infrastructure/FixtureJournal.cs`: 5,044 LOC (`State` has 49 parameters at `L9-L28`; `Execute` is a 378-line `if`-chain at `L102-L480`).
  - Blocking sync-over-async inside `lock (gate)`: `FixtureJournal.cs:3125` (`ReadinessDoctor.ProbeDockerAsync(...).Result`), `ReadinessDoctor.cs:50,59,62` (`Wait(2_000)`/`.Result`), `WorktreeChanges.cs:85` (`GitIntegration.RunAsync(...).Result`), `RunHandoff.cs:194` (`GitIntegration.RunAsync(...).Result`).
  - `FixtureServer.cs:58-92` uses `maxNumberOfServerInstances: 1`, so any blocked command stalls every desktop/CLI client.
  - `FixtureJournal.cs:9, 474, 5029-5039` stores full `Reply` (including entire `RunEvent[]`) per command in `State.Receipts` and rewrites + fsyncs the entire `fixture.json` on every mutation (`O(N²)` disk growth).
- **Impact:** Severe maintenance bottleneck, UI/pipe stalls up to 20–30 s during `/doctor` or git checks, and quadratic storage/latency degradation on long runs.
- **Actionable fix:**
  1. Move external I/O (Docker, pipe, Git probes) outside `lock (gate)` using async pre-flight/post-flight steps.
  2. Store compact receipt summaries (not full `RunEvent[]` snapshots) in `State.Receipts`.
  3. Extract slash-command domains (staffing, permissions, handoff, doctor, sessions, artifacts, models) out of `FixtureJournal.cs` into cohesive handlers behind a command registry.
- **Done criteria:** Zero `.Result` / `.Wait()` calls reachable under `FixtureJournal`'s `lock (gate)`; `State.Receipts` size scales `O(1)` per command rather than `O(N)`; `FixtureJournal.cs` split into modular files under ~600 LOC each.

#### AF-08: Zero CI and fragmented verification gates
- **Severity / Category:** High · Testing / CI
- **Evidence:**
  - No `.github/workflows` or other CI config exists.
  - `eng/verify.ps1` omits all 4 M4 C# contract suites, `tests/m4/cross-device`, all `integrations/t3/**` JS/TS tests, and `eng/software-build/tests`.
  - `eng/verify-linux.sh` omits the 45-suite `csv-project` branch of `ContractTests`, all JS/TS tests, `tests/m4/cross-device`, `eng/route-matrix-check.sh`, `commands.feature`, and `eng/software-build/tests`.
  - `Harness.sln` omits `tests/m4/cross-device/E1Fixture.csproj`.
- **Impact:** Regressions in JS/TS, M4 cross-device, or `csv-project` suites slip past the default gate unnoticed, and PRs/pushes have no automated enforcement.
- **Actionable fix:** Add `E1Fixture.csproj` to `Harness.sln`; create a single unified cross-platform verification entrypoint (e.g., `eng/verify-all.sh` / `verify.ps1 -Scope All`) that runs all C#, Node/TS, Python, and static package guards; add a `.github/workflows/ci.yml` running the Linux matrix on every push/PR (plus a Windows job for WPF/named-pipe/package smoke when Windows runners are enabled).
- **Done criteria:** A single local command and a GitHub Actions workflow execute all cross-platform C#, JS/TS, Python, and static-guard suites and fail fast on any regression.

#### AF-09: Broken PowerShell assertion silently disables handoff authority check
- **Severity / Category:** High · Correctness
- **Evidence:** `eng/test-acceptance.ps1:213` — `if ("$fresh.Run.Id" -eq "$completedRunId")` evaluates `"$fresh"` concatenated with literal `".Run.Id"` instead of `$($fresh.Run.Id)`.
- **Impact:** The acceptance check for handoff authority leakage can never fail, even if authority actually leaks.
- **Actionable fix:** Change line 213 to `if ($fresh.Run.Id -eq $completedRunId)` (and add a null check on `$fresh.Run`).
- **Done criteria:** Mutating the run ID to match `$completedRunId` causes `eng/test-acceptance.ps1` to throw `'The handoff leaked authority into the reader session.'`.

#### AF-10: Android companion is an uncompiled component sketch plus upstream rebrand patch
- **Severity / Category:** High · Architecture
- **Evidence:**
  - `integrations/t3/android/ui/tsconfig.json:16` has `"exclude": ["src/components/**"]`, and `package.json` has zero React/React Native/Expo dependencies.
  - `integrations/t3/android/build/apply-custom-harness-overlay.ps1` only rebrands upstream `t3code` (`app.config.ts`, signing, `expo-observe` patch) without copying or wiring `android/ui` or `android/notifications` into the APK; `custom-harness-identity.patch` still retains `iosBundleIdentifier: "com.t3tools.t3code"` and `relyingParty: "clerk.t3.codes"`.
- **Impact:** The built APK launches an empty upstream T3 shell with none of the custom review inbox UI or selective notification policy.
- **Actionable fix:** Decide explicitly whether Android lives as an in-repo Expo/RN project or an overlay that actually mounts `android/ui` + `android/notifications`; remove `"exclude": ["src/components/**"]` once type definitions are wired so `.tsx` components are typechecked in CI; replace `clerk.t3.codes` and `com.t3tools.t3code` placeholders.
- **Done criteria:** `tsc --noEmit` typechecks `integrations/t3/android/ui/src/components/**` with zero errors, and the Android build overlay/project actually renders the custom `PhoneReviewScreen` instead of the stock upstream screen.

#### AF-11: `desktop-ui` broken empty-state send, dead controls, layout drift, and XSS sinks
- **Severity / Category:** High · UI / Aesthetics
- **Evidence:**
  - `integrations/t3/desktop-ui/js/main.js:1532-1538, 829`: clicking New Thread sets `store.selectedKey = null`; `sendDraft()` returns early on `if (!text || !thread) return;`, making it impossible to start a conversation from the empty state.
  - `integrations/t3/desktop-ui/index.html:132`: `#attach-btn` has no click handler anywhere in `main.js`.
  - `integrations/t3/desktop-ui/styles/tokens.css:5-63, 108-136`: `index.html:2` boots with `data-theme="system"`, but no light-mode `:root[data-theme="system"]` rule exists (causes unstyled flash on light OS before JS runs).
  - `integrations/t3/desktop-ui/styles/app.css:433` vs `L655, L682`: `.t-column` uses `margin-left: 64px` while `.composer` and `.progress-line` use `margin: 0 auto` (misaligned on wide viewports).
  - `app.css:553-564` vs `L1004-1014`: duplicate `.undo-chip` selector clobbers the pill styling.
  - `app.css:1106`: `@media (max-width: 480px)` hides `.header-chips .chip` with `display: none` and no overflow fallback.
  - `main.js:561, 951, 986, 1092, 1272`: unsanitized `.innerHTML` interpolation (XSS risk once live model/harness output connects); `index.html:12-21` overwrites `document.title = "ERR: ..."` in production HTML.
- **Impact:** Visible layout defects, dead UI affordances, broken New Thread flow, and latent DOM XSS when real agents connect.
- **Actionable fix:** Make `sendDraft()` create a new thread when `selectedKey === null`; remove or wire `#attach-btn`; add `:root[data-theme="system"]` light defaults; unify column centering/alignment across `.t-column`, `.progress-line`, and `.composer`; delete the duplicate `.undo-chip` rule; add a compact overflow button at `<=480px`; replace unsafe `.innerHTML` writes with `textContent` / DOM builders; remove the inline `document.title` debug trap.
- **Done criteria:** Browser smoke tests verify New Thread → send creates and selects a thread, light `data-theme="system"` renders tokens without JS, `.t-column` and `.composer` share left alignment at 1440px, narrow viewports retain access to pickers, and zero raw `.innerHTML` interpolations of untrusted strings remain.

---

### Medium Findings

#### AF-12: `README.md` overstates M4 code completeness and extension boundary
- **Severity / Category:** Medium · Process / Hygiene
- **Evidence:**
  - `README.md:31, 33-34` labels 3 open rows (`M4-07`, `M4-10`, `M4-20`) as `"unowned"` (despite owners `D2`/`D5` in `M4-ASSIGNMENTS.md:20,61`) and claims every partial row waits only on hardware/accounts, `"not on code still to be written"` (contradicted by AF-01 and AF-10).
  - `README.md:101-103` states adding a provider/command requires zero edits to the scheduler/journal/layout, while `src/Core/FixtureProtocol.cs:34-36` hardcodes `ProviderKind { DeepSeek, Zai }`, `src/Core/Extensions.cs:254` hardcodes default factory names, and `FixtureJournal.cs:196-455` hardcodes 45+ commands.
- **Impact:** Misleads new human or AI contributors about what is actually built vs. stubbed.
- **Actionable fix:** Update `README.md` to accurately distinguish (a) contract-tested modules from (b) end-to-end wired product slices, fix the `"unowned"` wording, and frame the zero-edit extension boundary honestly as an architectural invariant under active migration (or complete the refactor in AF-07 first).
- **Done criteria:** Every claim in `README.md` matches the verified state of `main` and `docs/contracts/m4/route-capability.json`.

#### AF-13: `ExtensionModelConnection` hardcodes `maxOutputTokens: 1` and `/compare` is faked
- **Severity / Category:** Medium · Correctness
- **Evidence:**
  - `src/Infrastructure/ExtensionRuntime.cs:27-28`: `TurnAsync` calls `TurnBoundedAsync(modelId, input, 1, cancellationToken)`, capping every unbounded extension-provider turn to 1 token.
  - `src/Infrastructure/FixtureJournal.cs:4442-4460`: `/compare` never invokes any model; it returns hardcoded `TokensUsed: 500`, `ElapsedMs: 120/95`, and artificially fails trial 2 with `"simulated trial rejection"`.
- **Impact:** Out-of-process model provider extensions cannot produce real completions; `/compare` gives fabricated benchmark output if invoked by a user.
- **Actionable fix:** Pass a sensible default/configured max-output limit (or an unbounded protocol field) in `ExtensionModelConnection.TurnAsync`; either wire `/compare` to real `ModelRouter` turns or clearly gate it behind an explicit `--fixture-compare` / test-only command rather than shipping fake numbers in the production command set.
- **Done criteria:** Extension provider contract test verifies multi-token unbounded responses; `/compare` either executes real provider calls or is explicitly labeled/isolated as a fixture simulation.

#### AF-14: Plaintext client bearer tokens and M4 persistence `fsync` gap
- **Severity / Category:** Medium · Security
- **Evidence:**
  - `src/Infrastructure/FixtureJournal.cs:3942-3950, 3975`: stores raw 128-bit client bearer tokens in `fixture.json` and compares them with non-constant-time `==`.
  - `src/Infrastructure/M4/Threads/M4ThreadStore.cs:559-560`, `M4ReadingStore.cs:160-161`, and `src/Coordinator/M4/Environments/M4EnvironmentRegistry.cs:95-96` use `File.WriteAllText` + `File.Move` without `FileStream.Flush(flushToDisk: true)` (unlike `FixtureJournal.cs:5035` and `SupervisionStore.cs:33`). `M4EnvironmentRegistry.cs:33-37` also uses separate PascalCase `PersistenceOptions` instead of `M4ContractJson`.
- **Impact:** Local read of `fixture.json` compromises active bearer tokens; power loss during M4 store writes can leave zero-byte/corrupt files.
- **Actionable fix:** Store SHA-256 hashes of client bearer tokens and compare with `CryptographicOperations.FixedTimeEquals`; extract a shared `AtomicJsonFile.Write(path, content)` helper using `FileStream.Flush(flushToDisk: true)` + atomic replace and use it across all stores.
- **Done criteria:** `fixture.json` never persists raw bearer tokens; all JSON stores share one fsync-backed atomic write helper.

#### AF-15: Split-brain Desktop shell and parent-directory UI lookup
- **Severity / Category:** Medium · Architecture
- **Evidence:**
  - `src/Desktop/Desktop.csproj:5-11` mixes WPF + WinForms + WebView2 with zero XAML (3,535 LOC of imperative C# UI).
  - `src/Desktop/Program.cs:224-225, 540-553, 841-844`: exposes `"T3 host"` / `"T3 desktop"` spike buttons in the main nav rail, renders static placeholder strings in `"Activity"` / `"Plan"` tabs, has a dead `if/else` clearing `command` identically, and leaves all five modal windows (`PlanningWindow`, `UsageWindow`, `ProjectModelsWindow`, `SwitchModelWindow`, `AssistanceWindow`) unstyled (ignoring `ThemePalette`).
  - `src/Desktop/M4/Host/M4DesktopWindow.cs:50-84, 96-114` hardcodes a light-only WPF top bar (clashing with dark-mode web UI) and walks up 8 parent directories hunting for `integrations/t3/desktop-ui/index.html` because `Desktop.csproj` does not copy UI assets to output.
  - `M4DesktopWindow.cs` uses a shared `Path.GetTempPath()` WebView2 profile folder (`L22`), contributing to multi-attempt Windows launch failures (`C1/06`–`C1/09`).
- **Impact:** Fragmented UX, fragile packaging/launch behavior on Windows, and duplicated maintenance across two desktop surfaces.
- **Actionable fix:** Copy `integrations/t3/desktop-ui` into the build/publish output via `Desktop.csproj` (removing the 8-parent-directory walk); isolate WebView2 user-data folders under `%LOCALAPPDATA%\FrankensteinHarness\WebView2\<profile>`; synchronize WPF window chrome/titlebar theme with WebView2's active theme; retire `M4HostWindow` spike and decide a clean cutover plan from the legacy WPF views.
- **Done criteria:** Relocated `Desktop.exe` launches cleanly without `M4_DESKTOP_UI_PATH` or a git checkout; WebView2 profile path is isolated in LocalAppData; legacy spike buttons are removed from the production rail.

#### AF-16: Hand-rolled `ContractTests` runner limits diagnostics and leaks temp dirs
- **Severity / Category:** Medium · Testing / CI
- **Evidence:**
  - `tests/ContractTests/Program.cs:1-464` uses a 5-line `Check(bool, string)` that throws on first failure with no actual-vs-expected diff, no TRX/JUnit output, and no `dotnet test` integration.
  - `Program.cs:391` uses a hardcoded non-unique temp path (`harness-context-contract`), and `M4EnvironmentRegistryCheck.cs:24-25` leaks temp directories without `finally` cleanup.
  - `M4ThreadStateContracts.cs:495-513` seeds idempotency test state by inspecting `expected.ResultingGroup`, weakening falsifiability.
- **Impact:** Hard-to-debug CI failures, brittle stdout `PASS`-count floors in `eng/verify-linux.sh:44-46`, and temp-dir accumulation/collisions.
- **Actionable fix:** Migrate `tests/ContractTests` to xUnit (or NUnit/TUnit) so `dotnet test` provides structured output, per-test isolation, parallel execution, and clear assertion diffs; ensure every test cleans up unique temp directories; derive K0 idempotency test seed state from vector inputs rather than `expected.ResultingGroup`.
- **Done criteria:** `dotnet test Harness.sln` discovers and runs all contract suites cleanly with zero temp-dir leaks and no stdout pass-count scraping.

#### AF-17: Web accessibility library unadopted by `desktop-ui`
- **Severity / Category:** Medium · UI / Aesthetics
- **Evidence:** `integrations/t3/accessibility/web/*.ts` (680 LOC) has zero imports in `integrations/t3/desktop-ui/`; `desktop-ui/js/announce.js:1-5` remains a minimal placeholder because plain browser ESM cannot load `.ts` files without compilation.
- **Impact:** Accessibility behaviors tested in `accessibility/tests/run-tests.mjs` (focus return, jump-to-latest anchoring, live-region policy, reduced motion) are not actually running in the shipped desktop UI.
- **Actionable fix:** Add a minimal zero-overhead build step (e.g., `tsc` emitting ES modules or `esbuild`) to compile `integrations/t3/accessibility/{core,web}` into `desktop-ui` and replace `announce.js` + ad-hoc focus handling with the tested shared modules.
- **Done criteria:** `desktop-ui` imports and executes the compiled `accessibility/web` modules, verified in `viewport-smoke.test.mjs`.

#### AF-18: Heavy code duplication across providers, desktop hosts, and CDP tests
- **Severity / Category:** Medium · Code Quality
- **Evidence:**
  - `src/Providers/DeepSeekConnection.cs` (338L) and `src/Providers/ZaiConnection.cs` (330L) share ~85% identical OpenAI-compatible HTTP/SSE code; `src/Coordinator/ProviderProbe.cs` duplicates probe logic.
  - `src/Desktop/M4/Host/M4DesktopWindow.cs` (154L) and `M4HostWindow.cs` (155L) duplicate the WebView2 host shell.
  - `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs:24-156` and `theme-contract.test.mjs:28-156` duplicate ~120 lines of static server + raw CDP WebSocket client code.
  - Quoted-argument parsers and safe-path checks are duplicated across `AssistanceRuntime.cs`, `FixtureJournal.cs`, `ExtensionRuntime.cs`, `ProjectExecutionWorkflow.cs`, and `ProjectPlanningWorkflow.cs`.
- **Impact:** Bug fixes (such as preserving inner exceptions on `ProviderFailure`, or fixing WebView2 profile paths) must be applied in multiple places and regularly drift.
- **Actionable fix:** Extract `OpenAiCompatibleConnection` base class in `src/Providers/`, a shared `cdp-harness.mjs` test helper in `integrations/t3/desktop-ui/tests/`, a single WebView2 window host in `src/Desktop/`, and shared path/arg helpers in `src/Core/`.
- **Done criteria:** Net deletion of duplicated boilerplate with all provider, desktop-ui, and contract tests green.

#### AF-19: Packaging determinism, lockfile mutation, and test dirtying tracked files
- **Severity / Category:** Medium · Testing / CI
- **Evidence:**
  - `eng/package.ps1:26-34` uses `Compress-Archive` (live timestamps, locale sort, CRLF `package.json`), producing non-deterministic ZIPs incompatible with `eng/package-linux.sh:82-124`.
  - `eng/package-linux.sh:39-49` runs `dotnet publish -r win-x64` without `--locked-mode`, dirtying tracked `packages.lock.json` files and reverting them via an unquoted `git checkout -- $changed` `EXIT` trap.
  - `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs:16` and `theme-contract.test.mjs:23,247,253,323` write PNG screenshots directly into tracked `docs/evidence/milestone-4/C1/{02,06}/captures/`, dirtying `git status`.
  - `Directory.Build.props:1` is minified onto 1 line and sets `<NuGetAudit>false</NuGetAudit>`; `global.json` sets `"rollForward": "disable"` blocking patch SDKs.
- **Impact:** Running tests breaks clean-tree packaging checks; Linux and Windows packages cannot produce matching digests; NuGet CVE checks are suppressed.
- **Actionable fix:** Write browser test captures to `artifacts/` (gitignored) unless an explicit `--update-evidence` flag is passed; make `package.ps1` build deterministic ZIPs using `System.IO.Compression.ZipArchive` with fixed timestamps and LF JSON; fix `package-linux.sh` to restore/publish cleanly without mutating tracked lockfiles; pretty-print `Directory.Build.props`, re-enable `<NuGetAudit>true</NuGetAudit>`, and consider `"rollForward": "latestPatch"` in `global.json`.
- **Done criteria:** Running all tests leaves `git status` clean; Linux and Windows packages produce consistent manifest formatting; `NuGetAudit` passes with zero warnings.

#### AF-20: Hardcoded machine-specific paths across scripts and tests
- **Severity / Category:** Medium · Testing / CI
- **Evidence:**
  - `tests/m4/cross-device/run.ps1:4-5`: `$node = "F:\Tools\node\node.exe"`, `$dotnet = "F:\Tools\dotnet\dotnet.exe"`.
  - `integrations/t3/android/build/apply-custom-harness-overlay.ps1:9`: `F:\Tools\Git\cmd\git.exe`.
  - `integrations/t3/drivers/deepseek/live-driver-journey.mjs:31,62`: `C:\Users\Daemon\...`.
  - `eng/verify-linux.sh:9-10`: defaults `REPO=/home/dev/projects/Frankenstein-Harness` and `DOTNET=/home/dev/.dotnet/dotnet`.
  - `integrations/t3/desktop-ui/tests/{viewport-smoke,theme-contract}.test.mjs:18,24`: defaults to Windows Edge path instead of auto-discovering `chromium`/`google-chrome`/`msedge` on `PATH`.
- **Impact:** Scripts fail on any contributor's machine or CI runner without manual overrides.
- **Actionable fix:** Resolve `REPO` relative to script location (`$PSScriptRoot` / `dirname "${BASH_SOURCE[0]}"`), resolve `node`/`dotnet`/`git` from `PATH` with optional env overrides, and auto-detect Chromium/Edge across OSes.
- **Done criteria:** Zero hardcoded user home directories or `F:\Tools\` / `C:\Users\Daemon\` paths exist outside historical evidence receipts.

#### AF-21: Documentation, evidence, and binary bloat in Git
- **Severity / Category:** Medium · Process / Hygiene
- **Evidence:** `docs/` accounts for **11.27 MB (73.0% of repo bytes)** across 282 files, including:
  - 43 PNGs (4.56 MB in 3 `docs/design/milestone-4/*.png` files; 1.37 MB `cold-boot-emulator-5554.png`; 668 KB `kimi-main-window-fullscreen-capture.png`; byte-identical duplicate PNGs across `docs/evidence/expansions/` and `docs/evidence/milestone-4/C1/{05,06}/`).
  - `docs/evidence/milestone-4/C1/03/corehost.trace.log` (502 KB raw .NET host trace).
  - `docs/evidence/milestone-4/D2/01/recovery.bundle` (16 KB binary git bundle).
  - 25 colliding `COORDINATOR/attempt-*.md` logs (12 files just for `attempt-8*`).
- **Impact:** Heavy clones, noisy diffs, and 57.5% of commit history spent on bookkeeping rather than product progress.
- **Actionable fix:** Stop committing raw trace dumps, binary bundles, and duplicate screenshots to `main`; keep evidence receipts as concise structured summaries (markdown/JSON) and store heavy screenshots/traces in CI artifacts or release attachments; prune duplicate PNGs and `corehost.trace.log`.
- **Done criteria:** Raw logs/bundles and duplicate PNGs are removed from HEAD; a repository rule caps new committed evidence files to lightweight text/JSON receipts.

#### AF-22: Stale and self-contradictory entrypoints and process docs
- **Severity / Category:** Medium · Process / Hygiene
- **Evidence:**
  - `docs/BUILD-STATE.md` (529 lines / 133 KB) still lists `Integration tip at handback: d999f98` (34 commits behind `4c09bc2`) and jumps non-chronologically across 13 "resumptions" plus 36 archived M2/M3 slices.
  - `AGENTS.md` mixes M1, M2, M3, and M4 instructions and contains broken links after the README rewrite (`README.md#shared-provider-catalog` at `L26`; `"Verification scopes"` at `L33`; also `docs/MILESTONE-4-RUNBOOK.md:57`).
  - `docs/checkpoints/M4-ASSIGNMENTS.md` still shows `C1/10` as an active claim (`L191`) and links gitignored `artifacts/evidence/...` paths (`L204`; also `docs/CROSS-HARNESS-FEATURES.md:50`).
- **Impact:** Every new human or AI session wastes context reconciling contradictory state docs and following dead links.
- **Actionable fix:** Compact `docs/BUILD-STATE.md` to a concise ≤ 100-line current snapshot (relying on Git history for older resumptions); trim `AGENTS.md` to active M4 rules and fix all broken anchors/links; add a lightweight link checker to CI.
- **Done criteria:** `docs/BUILD-STATE.md` reflects `HEAD`, `AGENTS.md` has zero broken links, and no tracked doc links to gitignored `artifacts/`.

---

### Low Findings

#### AF-23: Incomplete product rename and leftover worktrees / artifacts
- **Severity / Category:** Low · Process / Hygiene
- **Evidence:**
  - `CustomHarness` / `@custom-harness/*` / `com.customharness.mobile` remain across 76+ files: release ZIP names (`eng/package*.sh`, `package.ps1`, `README.md:68`), Windows named pipes (`FixtureProtocol.cs:117`, `Desktop/Program.cs:67-80`), `%LOCALAPPDATA%\CustomHarness` (`eng/start-package.ps1:1`), WebView2 profiles (`M4DesktopWindow.cs:22`), JS package scopes, and Android overlay/signing config.
  - Four stale/dirty Git worktrees remain active (`frankenstein-codex`, `m4-C`, `r10-T1`, `r10-T2`) plus orphaned branches (`lane-m4-D`, `lane-m4-F`) and 29 MB of stale files in `artifacts/`.
  - `.gitignore` omits `__pycache__/` and `*.pyc`, causing Python runs to dirty the working tree.
- **Impact:** Confusing product identity across install paths/packages and recurring dirty-tree packaging failures.
- **Actionable fix:** Add `__pycache__/` and `*.pyc` to `.gitignore`; prune merged/abandoned worktrees and stale `artifacts/`; decide one canonical internal slug (e.g., `FrankensteinHarness` / `frankenstein-harness`) and complete the rename across packaging, pipes, AppData, JS scopes, and Android config (keeping a clean migration path if backward pipe/AppData compatibility is needed).
- **Done criteria:** Clean `git worktree list`, `__pycache__/` ignored, and consistent naming across packages, scripts, and runtime paths.

#### AF-24: Misaligned Rust-first meta-build skills vendored in `eng/`
- **Severity / Category:** Low · Process / Hygiene
- **Evidence:** `eng/initiate-software-build/` and `eng/software-build/` (1,636 LOC across 19 files) instruct *"Default to Rust for new projects"* (`initiate-software-build/SKILL.md:3,20`) and `cargo test --locked` examples inside a C#/TS repository; `references/roles.md:5-12` contradicts `scripts/roles.py:9-53`; `eng/software-build/tests` is not run by either `verify` script.
- **Impact:** Confuses contributors/agents reading `eng/` and adds maintenance surface unrelated to the product.
- **Actionable fix:** Move `initiate-software-build` and `software-build` into an external skill repository (or explicitly isolate and adapt them to this repo's stack and wire `python -B -m unittest discover -s eng/software-build/tests` into CI).
- **Done criteria:** No Rust-default instructions remain in a C#/TS product repo's build guidelines, and any retained scripts are exercised by CI.

---

## Preserved Strengths (Do Not Regress)

While addressing the findings above, preserve these high-value properties already built into the repository:
1. **Strict inward assembly DAG:** `src/Core` remains zero-dependency pure .NET (`Core.csproj`).
2. **Compilation & lockfile rigor:** `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` and `<RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>`.
3. **Platform verification honesty:** Explicit `PENDING-WINDOWS` / hardware boundaries instead of claiming Linux cross-compilation proves desktop/mobile UX.
4. **Hardened isolation primitives:** Git `update-ref` CAS + stale-edit SHA-256 checks, Docker container hardening + reparse-point checks, Win32 Job Objects, `CredReadW`, `PipeOptions.CurrentUserOnly`.
5. **Mutation & static-drift guards:** Custom policy mutants (`eng/test-policy-mutations.ps1`) and self-testing ES-module closure checks (`eng/audit-package-drift.sh`, `eng/verify-package-contents.sh`).

---

## Recommended Execution Sequence

1. **Wave 1 — Quick security, correctness & visual wins (low risk, immediate payoff):**
   `AF-02`, `AF-03`, `AF-04`, `AF-05`, `AF-06`, `AF-09`, `AF-11`, `AF-13`, `AF-14`
2. **Wave 2 — CI, unified testing & repo hygiene:**
   `AF-08`, `AF-16`, `AF-19`, `AF-20`, `AF-21`, `AF-22`, `AF-23`, `AF-24`, `AF-12`
3. **Wave 3 — Single vertical end-to-end M4 slice:**
   `AF-01`, `AF-15`, `AF-17` (one real harness wired through `Coordinator` → `M4Bridge` → `desktop-ui`, bundled in `Desktop.csproj`)
4. **Wave 4 — Structural refactoring & mobile integration:**
   `AF-07` (`FixtureJournal` decomposition), `AF-18` (provider/test deduplication), `AF-10` (real Android app integration)
