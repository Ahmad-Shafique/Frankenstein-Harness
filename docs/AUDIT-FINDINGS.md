# Repository Audit Findings

- **Audit 1 baseline:** `4c09bc2` (`main`) · 2026-12-08
- **Audit 2 baseline (independent re-verification):** `1f9f7a9` (`main`) · 2026-12-08
- **Scope:** Full repository (`src/`, `integrations/t3/`, `tests/`, `eng/`, `docs/`, workspace hygiene)
- **How to use this register:** Pick a finding by ID (`AF-01`–`AF-30`), implement its **Actionable fix**, verify against **Done criteria**, and update its **Status** (`Open` → `In Progress` → `Partially Fixed` → `Verified Fixed` / `Accepted risk`) with the closing commit SHA.

---

## Summary Register

Status reflects the **Second Independent Audit at `1f9f7a9`** (re-verifying the 21 `Fixed` claims recorded at `9456c6c`/`1f9f7a9` against each finding's Done Criteria, plus 6 new findings `AF-25`–`AF-30`). Remediation landed at `3da43c7`; the Linux gates wave (`d97149e`, `85795ee`, `73676ce`, doc correction `4ebc043`) closed `AF-17`/`AF-18` and reconciled `AF-12`/`AF-22`; wave 2 (`688cde7`, `d1566d9`, `a11a557`, `b630b5e`) closed `AF-07`, `AF-16`, `AF-21` and `AF-23` under their own code managers. Windows-only runtime and CI proofs remain `PENDING-WINDOWS`.

| ID | Severity | Category | Finding | Area | Prior Claim | Audit 2 Status (`1f9f7a9`) |
|---|---|---|---|---|---|---|
| [AF-01](#af-01-four-way-m4-architectural-disconnection) | Critical | Architecture | M4 UI, WebView2 bridge, C# M4 backend, and harness drivers are not wired end-to-end | `src/Desktop`, `src/Coordinator/M4`, `integrations/t3` | Fixed (`83f773b`) | Partially Fixed (Stop wired via `turn.interrupt` at `3da43c7`; local provider stub and E2E span remain) |
| [AF-02](#af-02-forgeable-m4-device-approval-codes) | Critical | Security | M4 approval codes are deterministically derived from public IDs + ticks with no CSPRNG | `src/Coordinator/M4/Environments/M4EnvironmentRegistry.cs` | Fixed (`7b65fac`) | Verified Fixed (`7b65fac`) |
| [AF-03](#af-03-ssh-mitm-shell-injection-and-pipe-deadlock) | Critical | Security | `RemoteExecutionAdapters` disables SSH host-key checking, concatenates shell strings, and deadlocks on stderr | `src/Infrastructure/RemoteExecutionAdapters.cs` | Fixed (`7b65fac`) | Verified Fixed (`3da43c7`; live Windows SSH `PENDING-WINDOWS`) |
| [AF-04](#af-04-authorization-info-leak-and-unenforced-undo-expiry-in-m4threadcoordinator) | High | Security | Revoked/mismatched actors still receive full review projections; `UndoSettlement` ignores `UndoExpiresAt` | `src/Coordinator/M4/Threads/M4ThreadCoordinator.cs`, `M4EnvironmentRegistry.cs` | Fixed (`7b65fac`) | Verified Fixed (`7b65fac`; see `AF-25`) |
| [AF-05](#af-05-broken-css-typography-tokens-collapse-desktop-type-hierarchy) | High | UI / Aesthetics | ~30 rules assign shorthand `size/line-height` tokens to `font-size:` and `line-height:`, silently dropped by browsers | `integrations/t3/desktop-ui/styles/tokens.css`, `app.css` | Fixed (`18bffa6`) | Verified Fixed (`18bffa6`) |
| [AF-06](#af-06-wcag-aa-contrast-failures-on-primary-buttons-and-muted-text) | High | UI / Aesthetics | Clay primary buttons (`4.23:1` light, `3.12:1` dark), accent cards, and muted text fail WCAG AA 4.5:1 | `integrations/t3/desktop-ui/styles/tokens.css`, `docs/design/milestone-4/workflow/tokens.md` | Fixed (`18bffa6`) | Verified Fixed (`18bffa6`) |
| [AF-07](#af-07-fixturejournal-5044-line-god-class-and-blocking-io-inside-global-lock) | High | Architecture | `FixtureJournal.cs` (5,044 LOC) holds a 49-field `State`, `O(N²)` receipt saves, and sync `.Result`/`.Wait()` inside `lock (gate)` | `src/Infrastructure/FixtureJournal/`, `ReadinessDoctor.cs`, `WorktreeChanges.cs`, `RunHandoff.cs` | Fixed (`2e2afae`) | Verified Fixed (`688cde7`: O(1) receipt map, off-lock snapshots, registry, bounded pipe pool) |
| [AF-08](#af-08-zero-ci-and-fragmented-verification-gates) | High | Testing / CI | No CI workflow exists; neither `verify.ps1` nor `verify-linux.sh` runs the full C#, JS/TS, and Python test suites | `.github/workflows/ci.yml`, `eng/verify*.sh`, `eng/verify.ps1`, `Harness.sln` | Fixed (`fe7c50e`) | Partially Fixed (Linux unified gate verified at `d97149e`; GitHub Actions and Windows CI `PENDING-WINDOWS`) |
| [AF-09](#af-09-broken-powershell-assertion-silently-disables-handoff-authority-check) | High | Correctness | `"$fresh.Run.Id"` string-interpolation bug always evaluates false, disabling the handoff authority-leak test | `eng/test-acceptance.ps1` | Fixed (`7b65fac`) | Verified Fixed (`7b65fac`, runtime `PENDING-WINDOWS`) |
| [AF-10](#af-10-android-companion-is-an-uncompiled-component-sketch-plus-upstream-rebrand-patch) | High | Architecture | `android/ui/src/components/**` is excluded from `tsconfig.json`; Android overlay rebrands upstream T3 without wiring `android/ui` or `android/notifications` | `integrations/t3/android/` | In Progress | In Progress (0 changes on `main`) |
| [AF-11](#af-11-desktop-ui-broken-empty-state-send-dead-controls-layout-drift-and-xss-sinks) | High | UI / Aesthetics | New Thread cannot send messages; `#attach-btn` is dead; `data-theme="system"` lacks light fallback; `.t-column`/`.composer` misaligned; unsanitized `.innerHTML` | `integrations/t3/desktop-ui/` | Fixed (`18bffa6`) | Partially Fixed (empty-state reset fixed at `3da43c7`; narrow-width overflow menu remains) |
| [AF-12](#af-12-readmemd-overstates-m4-code-completeness-and-extension-boundary) | Medium | Process / Hygiene | `README.md` claims partial M4 rows wait only on hardware/accounts and claims zero-edit extension boundaries that built-ins violate | `README.md`, `src/Core/FixtureProtocol.cs`, `src/Infrastructure/ExtensionRuntime.cs` | Fixed (`5d44468`*) | Verified Fixed (`4ebc043`: counts 251/502/57/36/77, gate attribution corrected) |
| [AF-13](#af-13-extensionmodelconnection-hardcodes-maxoutputtokens-1-and-compare-is-faked) | Medium | Correctness | `ExtensionModelConnection.TurnAsync` hardcodes `maxOutputTokens: 1`; `/compare` returns hardcoded fake metrics | `src/Infrastructure/ExtensionRuntime.cs`, `src/Infrastructure/FixtureJournal/Comparisons.cs` | Fixed (`7b65fac`) | Verified Fixed (`7b65fac`) |
| [AF-14](#af-14-plaintext-client-bearer-tokens-and-m4-persistence-fsync-gap) | Medium | Security | Client bearer tokens stored plaintext in `fixture.json` with `==` comparison; M4 JSON stores omit `Flush(flushToDisk: true)` | `src/Infrastructure/FixtureJournal/`, `AtomicJsonFile.cs`, `SupervisionStore.cs`, `RunHandoff.cs` | Fixed (`7b65fac`) | Verified Fixed (`3da43c7`) |
| [AF-15](#af-15-split-brain-desktop-shell-and-parent-directory-ui-lookup) | Medium | Architecture | Legacy imperative WPF shell and M4 WebView2 windows coexist with mismatched light/dark chrome and unstyled modals; `Desktop.csproj` does not bundle UI assets | `src/Desktop/` | Fixed (`9456c6c`) | Partially Fixed (`PENDING-WINDOWS`; dark timeline, legacy profile name and debug button fixed at `3da43c7`) |
| [AF-16](#af-16-hand-rolled-contracttests-runner-limits-diagnostics-and-leaks-temp-dirs) | Medium | Testing / CI | Fail-fast `Check(bool, string)` gives no diffs, lacks TRX/JUnit output, forces brittle stdout `PASS` scraping, and leaks temp directories | `tests/ContractTests/`, `tests/M4ContractTests/` | Fixed (`2e2afae`) | Verified Fixed (`d1566d9`: `dotnet test` + TRX, no PASS scraping, no duplicate M4 run, zero temp leaks) |
| [AF-17](#af-17-web-accessibility-library-unadopted-by-desktop-ui) | Medium | UI / Aesthetics | `integrations/t3/accessibility/web/*.ts` has zero consumers in `desktop-ui`; plain browser ESM cannot import `.ts` directly | `integrations/t3/accessibility/web/`, `integrations/t3/desktop-ui/` | Fixed (`18bffa6`) | Verified Fixed (`d97149e`: compiled modules imported, executed in Chromium, drift-gated) |
| [AF-18](#af-18-heavy-code-duplication-across-providers-desktop-hosts-and-cdp-tests) | Medium | Code Quality | ~85% copy-paste between `DeepSeekConnection` and `ZaiConnection`; duplicated WebView2 host wrappers and ~120L CDP test boilerplate | `src/Providers/`, `src/Desktop/M4/Host/`, `integrations/t3/desktop-ui/tests/` | Fixed (`2e2afae`) | Verified Fixed (`85795ee`: shared base; adapter pair 536→117 LOC) |
| [AF-19](#af-19-packaging-determinism-lockfile-mutation-and-test-dirtying-tracked-files) | Medium | Testing / CI | `package.ps1` ZIPs are non-deterministic; `package-linux.sh` dirties lockfiles and reverts via trap; browser tests overwrite tracked evidence PNGs; `NuGetAudit=false` | `eng/package/`, `eng/package*.sh`, `eng/package.ps1`, `Directory.Build.props` | Fixed (`9456c6c`) | Verified Fixed (`9456c6c`) |
| [AF-20](#af-20-hardcoded-machine-specific-paths-across-scripts-and-tests) | Medium | Testing / CI | Personal paths (`F:\Tools\...`, `/home/dev/...`, `C:\Users\Daemon\...`, Windows Edge path) hardcoded in test/build scripts | `tests/m4/cross-device/run.ps1`, `eng/verify-linux.sh`, `integrations/t3/` | Fixed (`9456c6c`) | Verified Fixed (`3da43c7`: test uses the shared browser resolver) |
| [AF-21](#af-21-documentation-evidence-and-binary-bloat-in-git) | Medium | Process / Hygiene | `docs/` is 73% of tracked bytes (11.27 MB), including 43 PNGs, duplicate images, a 502 KB `corehost.trace.log`, and 25 colliding `attempt-*.md` logs | `docs/evidence/`, `docs/design/` | In Progress | Verified Fixed (`m4/af21`, [receipt](evidence/milestone-4/COORDINATOR/wave2/af21.md): `docs/` 10.51 → 4.76 MiB, 38 → 32 repo PNGs / 36 → 30 `docs/` PNGs, 25 logs → `LOG.md`, full-tree `check-evidence.sh` with 1 allowlisted historical capture) |
| [AF-22](#af-22-stale-and-self-contradictory-entrypoints-and-process-docs) | Medium | Process / Hygiene | `docs/BUILD-STATE.md` (529L) is 34 commits stale and chronologically scrambled; `AGENTS.md` mixes M1–M4 and has broken links | `AGENTS.md`, `docs/BUILD-STATE.md`, `docs/checkpoints/M4-ASSIGNMENTS.md`, `docs/CROSS-HARNESS-FEATURES.md` | Fixed (`fe7c50e`) | Verified Fixed (`4ebc043`: 29-line snapshot, C1/10 reconciled, links pass) |
| [AF-23](#af-23-incomplete-product-rename-and-leftover-worktrees--artifacts) | Low | Process / Hygiene | `CustomHarness` remains in ZIPs, pipes, AppData, `@custom-harness/*`, and Android package ID; 4 stale/dirty worktrees, 29 MB `artifacts/`, missing `__pycache__/` in `.gitignore` | Repo-wide, `.gitignore`, worktrees, `artifacts/` | In Progress | Verified Fixed (`b630b5e`: 14 worktrees archived+removed, artifacts 248 MB→4 KB, slugs renamed) |
| [AF-24](#af-24-misaligned-rust-first-meta-build-skills-vendored-in-eng) | Low | Process / Hygiene | `eng/initiate-software-build` and `eng/software-build` (1,636 LOC) prescribe Rust defaults inside a C#/TS repo, contradict `scripts/roles.py`, and are unwired from verifiers | `eng/` | Fixed (`88492f6`) | Verified Fixed (`88492f6`) |
| [AF-25](#af-25-two-request-auth-bypass-in-m4readingcoordinator-and-adjacent-auth-gaps) | High | Security | `M4ReadingCoordinator.ReplayStoredReceipt` runs before `Gate()` as host actor (2-request projection leak); `AuthorizeActor` skips `clientId`; `TryGateCommand` existence oracle | `src/Coordinator/M4/Reading/M4ReadingCoordinator.cs`, `M4EnvironmentRegistry.cs`, `M4ThreadCoordinator.cs` | New (Audit 2) | Verified Fixed (`3da43c7`) |
| [AF-26](#af-26-coordinator-process-crash-on-null-commandtext) | High | Correctness | Uncaught `NullReferenceException` when a pipe JSON payload sends `"Text": null`, killing the coordinator process | `src/Coordinator/FixtureServer.cs` | New (Audit 2) | Verified Fixed (`3da43c7`) |
| [AF-27](#af-27-malformed-theme-handshake-rejected-on-every-webview2-connect) | Medium | Integration | `desktop-ui/js/main.js` posts `{ type: "theme", theme: ... }` on `onSession`, causing `M4Bridge.ReadAppearance` to throw `InvalidDataException` → `error-ack` every boot | `integrations/t3/desktop-ui/js/main.js`, `src/Desktop/M4/Host/M4Bridge.cs` | New (Audit 2) | Verified Fixed (`3da43c7`; Windows WebView2 boot `PENDING-WINDOWS`) |
| [AF-28](#af-28-m4localgateway-replay-status-command-id-collision-spin-and-read-fsync-bugs) | Medium | Correctness | Replayed `review.settle`/`review.undo` return wrong `Status`; cross-op `commandId` collision; 100% CPU spin edge case; disk fsync on every `thread.get` | `src/Coordinator/M4/LocalGateway/M4LocalGateway.cs` | New (Audit 2) | Verified Fixed (`3da43c7`) |
| [AF-29](#af-29-cross-caller-cancellation-propagation-on-shared-commandid) | Medium | Correctness | First caller cancelling a slow async journal command propagates cancellation to other concurrent callers sharing the same `command.Id` | `src/Infrastructure/FixtureJournal/AsyncCommands.cs` | New (Audit 2) | Verified Fixed (`3da43c7`) |
| [AF-30](#af-30-local-verification-dx-friction-in-verify-linuxsh-and-verify-allsh) | Low | Testing / CI | `verify-linux.sh` fails when `/usr/bin/dotnet` precedes `~/.dotnet/dotnet`; `verify-all.sh` exits 127 on `browser-discovery` before running C#/Node suites | `eng/verify-linux.sh`, `eng/verify-all.sh` | New (Audit 2) | Verified Fixed (`3da43c7`; real Windows package smoke `PENDING-WINDOWS`) |

*\*`AF-12`'s prior claim cited `5d44468`, which is an ancestor of Audit 1 baseline `4c09bc2`; the actual README edits landed in `fe7c50e`, `c5af428`, and `c54d16c`.*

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

## Recommended Execution Sequence (Audit 1 — Historical)

1. **Wave 1 — Quick security, correctness & visual wins (low risk, immediate payoff):**
   `AF-02`, `AF-03`, `AF-04`, `AF-05`, `AF-06`, `AF-09`, `AF-11`, `AF-13`, `AF-14`
2. **Wave 2 — CI, unified testing & repo hygiene:**
   `AF-08`, `AF-16`, `AF-19`, `AF-20`, `AF-21`, `AF-22`, `AF-23`, `AF-24`, `AF-12`
3. **Wave 3 — Single vertical end-to-end M4 slice:**
   `AF-01`, `AF-15`, `AF-17` (one real harness wired through `Coordinator` → `M4Bridge` → `desktop-ui`, bundled in `Desktop.csproj`)
4. **Wave 4 — Structural refactoring & mobile integration:**
   `AF-07` (`FixtureJournal` decomposition), `AF-18` (provider/test deduplication), `AF-10` (real Android app integration)

---

## Second Independent Audit (`1f9f7a9`, 2026-12-08)

- **Audited revision:** `1f9f7a9` (`main`, clean working tree; 17 commits, 253 files changed, +15,843 / -16,411 since `4c09bc2`)
- **Live gate checks executed on Linux:**
  - `PATH="$HOME/.dotnet:$PATH" bash eng/verify-linux.sh` → **exit 0** (`build=0 warnings/errors`, 48 bundled desktop assets, `default=243`, `m4-contracts=502`, `m4-threads=57`, `m4-reading=34`, `m4-environments=76`, `audit-package-drift.sh`, `audit-desktop-package.sh`).
  - Bare `bash eng/verify-linux.sh` → **exit 1** (`FAIL build did not complete`, because `/usr/bin/dotnet` precedes `~/.dotnet/dotnet` on `PATH` and fails `global.json`).
  - `bash eng/verify-all.sh` → **exit 127** (`browser-discovery`: no Chromium/Chrome/Edge on `PATH` and `C1_BROWSER_PATH` unset; aborts before running C# or Node tests).
  - `bash eng/check-links.sh` → **exit 0** (`checked=534 files=163 ignored-artifact-links=0`).
- **Overall outcome:** **8 Verified Fixed** (`AF-02`, `AF-04`*, `AF-05`, `AF-06`, `AF-09`, `AF-13`, `AF-19`, `AF-24`), **13 Partially Fixed** (marked `Fixed` prematurely), **3 In Progress** (`AF-10`, `AF-21`, `AF-23`), plus **6 new/adjacent findings** (`AF-25`–`AF-30`).

### Remaining Gaps on Audit 1 Findings (`1f9f7a9`)

- **AF-01 (Partially Fixed):** `M4LocalGateway` (529L), `M4Bridge`, and `desktop-ui/js/local-gateway/client.js` are wired over the `CurrentUserOnly` named pipe with verified restart durability. **Remaining gaps:** `M4LocalTurnProvider.cs:4-28` is a 28-line stub returning 3 canned strings while impersonating `HarnessKind.Codex` (zero real LLM/harness wired); `decision.resolve` is never emitted or exercised; no single E2E test spans `desktop-ui` → `M4Bridge` → `Coordinator` (`local-gateway.test.mjs:279-296` mocks `window.chrome.webview`); Stop button is a no-op in live mode (`main.js:1221-1222`).
- **AF-03 (Partially Fixed):** `StrictHostKeyChecking=no`, `UserKnownHostsFile=NUL`, and stdout/stderr pipe deadlocks are fixed. **Remaining gaps:** `RemoteExecutionAdapters.cs:105-110` leaves `UserKnownHostsFile={knownHostsPath}` unquoted (OpenSSH splits paths containing spaces); `BuildRemoteCommand` (`L127-L134`) is POSIX-only (breaks Windows OpenSSH targets) and `eval "$1"` lacks `--`.
- **AF-06 (Verified Fixed; minor residual note):** All primary AA pairs pass (`5.46:1` primary button, `4.97:1`/`4.98:1` badges, `4.56:1`/`5.27:1` muted on canvas, `4.84:1`/`4.58:1` muted on surface). Secondary tinted surfaces still dip below 4.5:1 in light mode (`.section-empty` `4.17:1`, `.question-device` `4.06:1`, `.row[aria-current="page"] .row-reason` `4.30:1`, `.model-row.selected .model-id` `3.70:1`/`4.12:1`).
- **AF-07 (Partially Fixed):** Split into 27 files under 600 LOC and moved slow I/O (`/doctor`, `/changes`, `/handoff`, `/compare-fixture`) out of `lock (gate)`. **Remaining gaps:** `State.cs:11` still stores full `Reply` snapshots (with `RunEvent[]`) in `Dictionary<Guid, Reply> Receipts` (`O(N²)`); `AsyncCommands.cs:184-186` (`CloneState`) JSON-clones the entire `State` *inside* `lock (gate)` before slow commands; still a single 50-parameter `partial class FixtureJournal` with no command registry for built-in commands; `FixtureServer.cs:65` still uses `maxNumberOfServerInstances: 1`.
- **AF-08 (Partially Fixed):** `.github/workflows/ci.yml`, `eng/verify-all.sh`, and `E1Fixture` in `Harness.sln` landed. **Remaining gaps:** `tests/m4/cross-device/` is never executed by `verify-all.sh` or CI; 6 `integrations/t3/**` JS/TS suites (`android/notifications`, `android/ui`, all 4 `drivers/*` vector runners) are omitted from `verify-all.sh` and CI; Windows CI omits `M4ContractTests`, `csv-project`, `commands.feature`, and all JS/TS tests.
- **AF-10 (In Progress — 0 functional progress on `main`):** `integrations/t3/android/ui/tsconfig.json:16` still excludes `src/components/**`; `package.json` has zero RN/Expo deps; `apply-frankenstein-harness-overlay.ps1` does not mount `android/ui` or `android/notifications`; `frankenstein-harness-identity.patch` still retains `clerk.t3.codes` and `com.t3tools.t3code`. *(24 uncommitted WIP files sit in worktree `/home/dev/work/codex-af10`.)*
- **AF-11 (Partially Fixed):** 6/8 sub-items fixed cleanly (zero `.innerHTML` XSS sinks, `#attach-btn` removed, light `data-theme="system"` fallback, aligned `.t-column`/`.composer`, duplicate `.undo-chip` removed, `document.title` trap removed). **Remaining gaps:** `renderTranscript()` (`main.js:695-699`) skips `renderComposerState(null)` on empty state, leaving `#send-btn` disabled if the user clicks New Thread after viewing an offline thread; `<=480px` uses a horizontal scroll strip instead of an overflow menu.
- **AF-12 (Partially Fixed):** Register cited pre-audit SHA `5d44468`; qualitative overstatements were honestly fixed in `fe7c50e`/`c5af428`/`c54d16c`, but `README.md:33-34` still reports stale contract counts (`207/502/51/34/74` vs `243/502/57/34/76` + `M4ContractTests`).
- **AF-14 (Partially Fixed):** Client bearer tokens are SHA-256 hashed + `FixedTimeEquals` + migrated on load. **Remaining gaps:** `AtomicJsonFile.Write` is only used by 3 of 5 stores (`FixtureJournal/State.cs:93-104` and `SupervisionStore.cs:27-36` still duplicate hand-rolled `.next` writers); `RunHandoff.cs:439-442` still redacts `[JsonIgnore]` `Token` instead of `TokenHash`.
- **AF-15 (Partially Fixed):** M4 is now default shell, `M4HostWindow` spike deleted, `Desktop.csproj` bundles UI assets cleanly, WebView2 profile moved to `%LOCALAPPDATA%`. **Remaining gaps:** runtime launch still `PENDING-WINDOWS`; `WorkspaceTimeline.cs:27,198` creates dynamic `TextBlock` rows with light-only `#1E241E` (`ThemePalette.Text`) in dark mode; `M4DesktopWindow.cs:31` `LegacyUserDataFolderName` checks `FrankensteinHarness.M4Desktop.WebView2.C1-01` instead of pre-rename `CustomHarness.M4Desktop.WebView2.C1-01`; `"Bridge restart"` debug button remains on the toolbar (`L97-L103`).
- **AF-16 (Partially Fixed):** Idempotency seeding, `M4EnvironmentRegistryCheck` cleanup, multi-failure collection, and a 4-file xUnit wrapper (`tests/M4ContractTests/`) landed. **Remaining gaps:** `tests/ContractTests` (45+ suites) was not migrated to xUnit; stdout `PASS`-count scraping remains (and `verify-all.sh` runs the 4 M4 suites redundantly twice); 11 temp directories still leak on every default `ContractTests` run (`tests/ContractTests/Program.cs:417-446`).
- **AF-17 (Partially Fixed):** `build-accessibility.sh` transpiles 9 files into committed `desktop-ui/js/accessibility/*.js` and `desktop-ui` imports 4 web modules. **Remaining gap:** `build-accessibility.sh` is never run or drift-checked by CI/verifiers, so future `.ts` edits will silently drift from committed `.js`.
- **AF-18 (Partially Fixed):** `M4HostWindow` deleted and `cdp-harness.mjs` extracted. **Remaining gaps:** `DeepSeekConnection.cs` (272L) and `ZaiConnection.cs` (264L) remain ~75% duplicated (45 net LOC saved); new `local-gateway.test.mjs:14-143` duplicated 130 lines of CDP boilerplate without using `cdp-harness.mjs`; quoted-arg parsers were untouched; `RunHandoff.cs:120-331` added ~100 lines of sync/async duplication.
- **AF-20 (Partially Fixed):** All 5 original hardcoded paths fixed, **but** new `integrations/t3/desktop-ui/tests/local-gateway.test.mjs:14,267` reintroduced `"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe"` and fails on Linux without `C1_BROWSER_PATH`.
- **AF-21 (Verified Fixed on `m4/af21`, [wave2/af21.md](evidence/milestone-4/COORDINATOR/wave2/af21.md)):** Removed 2 duplicate `docs/planner-workspace/` PNGs (`src/Desktop/Assets/` copies retained), moved 3 multi-MB `docs/design/milestone-4/*.png` concepts and `cold-boot-emulator-5554.png` to gitignored `artifacts/` with an 85.6 KB `design-concepts-contact-sheet.jpg` replacement, consolidated all 25 `COORDINATOR/attempt-*.md` logs into `docs/evidence/milestone-4/COORDINATOR/LOG.md` (45.6 KB), and tightened `eng/check-evidence.sh` for full-tree 250 KB cap, banned raw artifact extensions, and zero duplicate media across `docs/` and `src/`. Remaining floor: 1 historical allowlisted receipt capture (`docs/evidence/milestone-4/QK/01/artifacts/kimi-main-window-fullscreen-capture.png`, 667,936 B) retained per evidence policy.
- **AF-22 (Partially Fixed):** `AGENTS.md` trimmed (8L) and `check-links.sh` passes. **Remaining gaps:** `docs/BUILD-STATE.md:1,8` still snapshots `4c09bc2` (17 commits stale, old counts); `docs/checkpoints/M4-ASSIGNMENTS.md:204` still claims `C1/10` is active on slot 1; automated `artifacts/` link scrubbing corrupted an external URL in `docs/CROSS-HARNESS-FEATURES.md:69` (`https://antigravity.google/docs/artifacts/`).
- **AF-23 (In Progress):** `.gitignore` ignores `__pycache__/` and `*.pyc`, and core packaging/pipes/AppData/`@frankenstein-harness/*`/`com.frankensteinharness.mobile` are renamed. **Remaining gaps:** active Git worktrees grew from 5 to **15** (14 extra, all merged, 6 dirty), `artifacts/` grew from 29 MB to **248 MB**, and `tests/ContractTests/SupervisorContracts.cs` still has 7 `"custom-harness"` project slugs.

---

### New Findings (Audit 2 — `AF-25` through `AF-30`)

#### AF-25: Two-request auth bypass in `M4ReadingCoordinator` and adjacent auth gaps
- **Severity / Category:** High · Security
- **Evidence:**
  - `src/Coordinator/M4/Reading/M4ReadingCoordinator.cs:708-744` (called before `Gate()` at `L202, 226, 256, 314, 363, 454, 507, 617`): `ReplayStoredReceipt()` accepts no `actor`, runs *before* `Gate()`, and projects the thread using a hardcoded host actor (`new M4ActorContext(store.HostOwnerAccountId, "host", "host")`). Because `Gate()` (`L729-L744`) persists denial receipts via `Persist(Reject(...))`, a revoked or foreign actor sending the same `commandId` twice gets denied on request 1 and receives the full `M4ThreadReviewProjection` and `CurrentCursor` on request 2.
  - `src/Coordinator/M4/Environments/M4EnvironmentRegistry.cs:448-474`: `AuthorizeActor` validates `rawViewerToken` without checking `viewer.ClientId == clientId`.
  - `src/Coordinator/M4/Threads/M4ThreadCoordinator.cs:1090-1126`: `TryGateCommand` checks `existing == null` (`thread_not_found`) before `account_mismatch`, creating a thread-existence oracle for unauthorized accounts.
- **Impact:** Any revoked viewer or mismatched account can read full thread projections and cursors in two requests; stolen viewer tokens work with arbitrary spoofed `clientId` values on read/auth calls.
- **Actionable fix:** Run `Gate()` *before* `ReplayStoredReceipt()` (or do not persist auth-denial receipts into the replay table, and always project with the authenticated `actor`); enforce `string.Equals(viewer.ClientId, clientId, StringComparison.Ordinal)` in `AuthorizeActor`; check `account_mismatch` against `store.HostOwnerAccountId` before returning `thread_not_found` in `TryGateCommand`.
- **Done criteria:** Contract tests prove (a) replaying a denied `commandId` as a revoked/foreign actor never leaks a projection or cursor, (b) `AuthorizeActor` rejects mismatched `clientId`, and (c) unauthorized actors cannot distinguish nonexistent from existing threads.

#### AF-26: Coordinator process crash on `null` `Command.Text`
- **Severity / Category:** High · Correctness
- **Evidence:** `src/Coordinator/FixtureServer.cs:102, 127, 139` — `DispatchCommandAsync` dereferences `command.Text.Length` (`L127`) and `command.Text.TrimStart()` (`L139`) without checking `command.Text is null`; the pipe server's `catch` (`L102`) only catches `OperationCanceledException or JsonException or IOException`.
- **Impact:** Any malformed pipe JSON message with `"Text": null` triggers an uncaught `NullReferenceException` and terminates the Coordinator process.
- **Actionable fix:** Normalize `var text = (command.Text ?? "").TrimStart();` and `(command.Text ?? "").Length != 0` in `FixtureServer.DispatchCommandAsync` (or reject `command.Text == null` cleanly with an invalid-request reply).
- **Done criteria:** Contract test sends `{"Id":"...","Text":null}` over the pipe/dispatcher and asserts a graceful reply without crashing the server loop.

#### AF-27: Malformed theme handshake rejected on every WebView2 connect
- **Severity / Category:** Medium · Integration
- **Evidence:** `integrations/t3/desktop-ui/js/main.js:189-192` posts `{ type: "theme", theme: document.documentElement.dataset.theme ?? "system", bridgeSession, sentAt: Date.now() }` inside `gatewayClient.onSession`, omitting `appearance`, `effectiveTheme`, and `colors`. `src/Desktop/M4/Host/M4Bridge.cs:181-194, 411-437` (`ReadAppearance`) throws `InvalidDataException` and replies with `error-ack` on every boot (before `main.js:229` sends a second valid `notifyHostTheme()` payload).
- **Impact:** Every WebView2 launch triggers a spurious bridge protocol error and `error-ack`.
- **Actionable fix:** Replace line 191 in `integrations/t3/desktop-ui/js/main.js` with a single `notifyHostTheme()` call (avoiding duplicate sends on `hello-ack`) and ensure `M4Bridge` tests assert zero `error-ack` messages during desktop boot.
- **Done criteria:** Desktop handshake sends one valid `theme` message with `appearance`, `effectiveTheme`, and `colors`; zero `error-ack` responses occur on connect.

#### AF-28: `M4LocalGateway` replay status, command-ID collision, spin, and read-fsync bugs
- **Severity / Category:** Medium · Correctness
- **Evidence:** `src/Coordinator/M4/LocalGateway/M4LocalGateway.cs`:
  - `L330-L331` and `L365-L366`: replayed `review.settle` returns `Success: true, Status: "rejected"`, and replayed `review.undo` returns `Success: true, Status: "stale_target"` (both ternaries only map `Applied` to `"ok"`, omitting `Replayed`).
  - `L319-L332`: reusing a `turn.send` `commandId` for `review.settle` misses `_reading.Store.FindReceipt`, hits `M4ThreadCoordinator`'s `SettledReceipts` dedupe, returns `Replayed` without settling, and records a bogus `"settle_review"` receipt in `m4-reading.json`.
  - `L119-L136`: `RunProducerAsync` skips the 50 ms delay whenever `active.Length > 0`, causing a 100% CPU busy-spin if an active thread has `NativeTurnId != null` with no matching `turn_submitted` event.
  - `L373`: `BuildSnapshot` calls `_reading.OpenReadingView`, which unconditionally rewrites and fsyncs `m4-reading.json` on every `thread.get` read (`M4ReadingCoordinator.cs:129, 141, 152`).
- **Impact:** Incorrect client status handling on idempotent retries, corrupted reading receipts on reused IDs, potential CPU runaway, and unnecessary disk fsyncs on read queries.
- **Actionable fix:** Map both `Applied` and `Replayed` to `"ok"`; check thread `SettledReceipts` before dispatching `review.settle` to reject cross-operation `commandId` reuse; throttle `RunProducerAsync` whenever no work item made progress in an iteration; add a side-effect-free read method for `BuildSnapshot` (persisting reading state only when read position actually changes).
- **Done criteria:** `M4LocalGatewayContracts` tests verify (a) replayed `review.settle` and `review.undo` return `Status == "ok"`, (b) cross-op `commandId` reuse returns `command_id_reused`, (c) orphan active turn does not spin without yielding, and (d) `thread.get` does not rewrite `m4-reading.json` when unchanged.

#### AF-29: Cross-caller cancellation propagation on shared `command.Id`
- **Severity / Category:** Medium · Correctness
- **Evidence:** `src/Infrastructure/FixtureJournal/AsyncCommands.cs:96-111, 156-160` — when concurrent callers share the same `command.Id`, the in-flight slow command runs with the first caller's `CancellationToken`; if that first caller cancels, `owner.TrySetException(error)` fails every waiting caller.
- **Impact:** One impatient client timing out or disconnecting aborts the same idempotent operation for another active client.
- **Actionable fix:** Run the shared in-flight work with an independent (or ref-counted) `CancellationTokenSource` so individual callers cancel only their own wait (`WaitAsync(callerToken)`), canceling the underlying operation only if all waiters cancel.
- **Done criteria:** Concurrency test in `FixtureJournalConcurrencyContracts` cancels caller 1 while caller 2 continues and receives the completed reply.

#### AF-30: Local verification DX friction in `verify-linux.sh` and `verify-all.sh`
- **Severity / Category:** Low · Testing / CI
- **Evidence:**
  - `eng/verify-linux.sh:17-36`: picks `command -v dotnet` (`/usr/bin/dotnet`) ahead of `$HOME/.dotnet/dotnet`, failing `global.json` (`9.0.300`, `rollForward: disable`) with opaque `FAIL build did not complete` when a system distro `dotnet` exists alongside a user SDK install.
  - `eng/verify-all.sh`: exits `127` immediately on `browser-discovery` when no browser is on `PATH` and `C1_BROWSER_PATH` is unset, before executing any C# or Node unit suites.
- **Impact:** Local runs fail abruptly on hosts with a distro `dotnet` or without a desktop browser installed.
- **Actionable fix:** Prefer a `dotnet` binary whose `--list-sdks` satisfies `global.json` (checking `$DOTNET`, `PATH`, and `$HOME/.dotnet/dotnet`) and print a clear SDK mismatch message on failure; allow `verify-all.sh` to run non-browser suites first (or support `--skip-browser` / report `PENDING-BROWSER` cleanly while keeping strict CI enforcement).
- **Done criteria:** `bash eng/verify-linux.sh` succeeds without manually mutating `PATH` on hosts with `~/.dotnet/dotnet` installed, and `verify-all.sh` reports clear diagnostics when a browser binary is missing.

---

## Linux Gates Wave (`4ebc043`, 2026-12-09)

Independent audit: [LINUX-WAVE-AUDIT.md](audit/LINUX-WAVE-AUDIT.md) (Antigravity Neon High, branch `audit/linux-wave`; verdicts re-run on the merged tree, negative controls in disposable clones).

- **AF-08 — Partially Fixed.** `eng/verify-all.sh` now runs `cross-device` (Node + E1Fixture), `android-notifications`, `android-ui`, all four driver-vector suites, and `accessibility-drift`, and the merged gate exited 0 with 23 suites and counts `251/502/57/36/77`. GitHub Actions (`linux`, `windows-package-smoke`) and Windows-only suites remain `PENDING-WINDOWS`.
- **AF-17 — Verified Fixed (`d97149e`).** `desktop-ui` imports and executes all four compiled `accessibility/web` modules in Chromium; the gate compiles to a temp directory, byte-compares the tracked tree, and a mutated module fails naming the exact path.
- **AF-18 — Verified Fixed (`85795ee`).** `OpenAiCompatibleConnection` owns the shared transport; adapter pair `536 → 117` LOC, all provider C# `721 → 547`; DeepSeek 7/7, Z.ai 7/7, model-tool 15/15, factory 8/8 on this host; the bearer mutation fails both provider suites.
- **AF-12 / AF-22 — Verified Fixed (`4ebc043`).** The audit caught an xUnit-suite misattribution in `README.md` and `docs/BUILD-STATE.md`; both now attribute it to `verify-all.sh`. `BUILD-STATE.md` is 29 lines at the merged wave, `C1/10` is reconciled, and `check-links.sh` exits 0.

---

## Wave 2 (`3c8c765`, 2026-12-09)

Four lanes ran under their own code managers — Codex Sol for AF-07/AF-16 and Antigravity Neon High for AF-21/AF-23 — each with its worker, own branch, own gate and own merge. Receipts: [`af07`](evidence/milestone-4/COORDINATOR/wave2/af07.md), [`af16`](evidence/milestone-4/COORDINATOR/wave2/af16.md), [`af21`](evidence/milestone-4/COORDINATOR/wave2/af21.md), [`af23`](evidence/milestone-4/COORDINATOR/wave2/af23.md).

- **AF-07 — Verified Fixed (`688cde7`).** `FixtureReceiptMap` makes receipt storage O(1) per command (base-fail 427819/1141455/1855081 byte increments vs 84002/84060/84056 after), snapshots are taken off `lock (gate)`, built-in commands sit behind a registry, and the pipe pool is bounded. The lock-held blocking-I/O mutation fails the concurrency suite.
- **AF-16 — Verified Fixed (`d1566d9`).** ContractTests run under `dotnet test` with TRX counts, stdout `PASS` scraping and the duplicate M4 run are gone, and isolated-`TMPDIR` runs leave no directories.
- **AF-21 — Verified Fixed (`a11a557`).** `docs/` PNGs 36 → 30 and 8.95 MB → 2.93 MB, raw design PNGs replaced by an 85 KB contact sheet, 25 attempt logs consolidated, and the evidence guard tightened.
- **AF-23 — Verified Fixed (`b630b5e`).** 14 stale worktrees archived then removed, `artifacts/` 248 MB → 4 KB, and the last seven `custom-harness` SupervisorContracts slugs renamed.

Limits: wave 2 was manager-verified (receipts above) with no separate independent auditor; Windows CI/packaged runtime and device checks remain `PENDING-WINDOWS` / `PENDING-DEVICE`.

---

## Recommended Next Execution Sequence (Post-Audit 2)

1. **Wave A — Security, crash & handshake fixes (immediate):**
   `AF-25`, `AF-26`, `AF-27`, `AF-28`, `AF-29`, `AF-03` (quote `UserKnownHostsFile` + Windows SSH support), `AF-14` (`AtomicJsonFile` in all 5 stores + `RunHandoff` `TokenHash` redaction)
2. **Wave B — Complete the vertical M4 slice & test harness parity:**
   `AF-01` (wire 1 real provider/harness + `decision.resolve` + Stop), `AF-11` (empty-state composer reset), `AF-15` (dark-mode `WorkspaceTimeline`, `LegacyUserDataFolderName`, Windows verification), `AF-20` & `AF-18` (move `local-gateway.test.mjs` onto `cdp-harness.mjs` + `browser-test-support.mjs`; finish `OpenAiCompatibleConnection` dedupe)
3. **Wave C — Close CI, accessibility & hygiene gaps:**
   `AF-08` (wire `tests/m4/cross-device` + 6 omitted `integrations/t3` suites into `verify-all.sh` & CI), `AF-17` (CI drift check for `build-accessibility.sh`), `AF-30`, `AF-12` & `AF-22` (refresh `README.md`, `BUILD-STATE.md`, `M4-ASSIGNMENTS.md`, fix `CROSS-HARNESS-FEATURES.md:69`), `AF-23` (prune 14 merged worktrees after saving `/home/dev/work/codex-af10`, clean 248 MB `artifacts/`), `AF-21`
4. **Wave D — Deeper structural work:**
   `AF-07` (`O(1)` `State.Receipts`, command registry, multi-instance `FixtureServer`), `AF-16` (migrate remaining `ContractTests` to xUnit + fix 11 leaked temp dirs), `AF-10` (land real Android UI integration)
