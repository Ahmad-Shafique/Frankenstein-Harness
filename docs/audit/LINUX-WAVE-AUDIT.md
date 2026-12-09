# Independent Audit — Linux Gates Wave

- **Role:** Independent auditor
- **Subject worktree:** `/home/dev/work/audit-linux` (branch `audit/linux-wave`)
- **Tested revision:** `514fbd3fdead3a08463321088b1258a4ce20306c` (`main` / `audit/linux-wave`, merged wave `826dd48`, baseline `d16e736`)
- **Lane commits audited:** `73676ce` (docs), `d97149e` (gates), `85795ee` (providers), merge `826dd48`, bookkeeping `514fbd3`
- **Dirty state:** Clean tracked tree (`?? AUDIT-BRIEF.md` before audit; `?? docs/audit/LINUX-WAVE-AUDIT.md` added by this audit; zero tracked files modified)
- **Host / toolchain:** Linux x64, .NET SDK `9.0.300` (`/home/dev/.dotnet/dotnet`), TypeScript `6.0.3` (`tsc --version`), Chromium `/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome` (`C1_BROWSER_NO_SANDBOX=1`)
- **Findings under audit:** `AF-08`, `AF-17`, `AF-18`, `AF-12`, `AF-22` (`docs/AUDIT-FINDINGS.md`)

---

## Scope Check (`d16e736..HEAD`)

**Commands re-run:**
```bash
git rev-parse --show-toplevel && git rev-parse HEAD && git branch --show-current && git status --short && git worktree list
git log --oneline --graph d16e736..HEAD
git diff --stat d16e736..HEAD
git diff --name-only d16e736..HEAD
git diff d16e736..HEAD -- src/Coordinator/ProviderProbe.cs docs/evidence/
```
- **Exit code:** `0`
- **Changed files (13 total, `524 insertions(+), 561 deletions(-)`):**
  - Gates / CI / drift (`AF-08`, `AF-17`): `.github/workflows/ci.yml`, `eng/verify-all.sh`, `integrations/t3/desktop-ui/build-accessibility.sh`, `tests/m4/cross-device/run.sh`
  - Providers (`AF-18`): `src/Providers/OpenAiCompatibleConnection.cs` (new), `src/Providers/DeepSeekConnection.cs`, `src/Providers/ZaiConnection.cs`, `src/Providers/OpenAiCompatible/OpenAiHttpRequests.cs` (deleted), `src/Providers/OpenAiCompatible/README.md`
  - Docs (`AF-12`, `AF-22`): `README.md`, `docs/BUILD-STATE.md`, `docs/CROSS-HARNESS-FEATURES.md`, `docs/checkpoints/M4-ASSIGNMENTS.md`
- **Scope findings:**
  - Every changed path maps directly to `AF-08`, `AF-17`, `AF-18`, `AF-12`, or `AF-22`; zero unrelated edits.
  - Zero files under `tests/ContractTests/` or `tests/M4ContractTests/` were modified or deleted; zero provider contract assertions were removed.
  - Zero `PASS` reference floors were lowered: `eng/verify-all.sh:188-192` keeps `243 / 502 / 57 / 34 / 76` and `eng/verify-linux.sh:78-80` is untouched (`243 / 502 / 57 / 34 / 76`).
  - `src/Coordinator/ProviderProbe.cs` is unchanged (`git diff d16e736..HEAD -- src/Coordinator/ProviderProbe.cs` empty).
  - Zero historical evidence receipts under `docs/evidence/` were touched (`git diff --name-only d16e736..HEAD -- docs/evidence/` empty).

---

## Verdicts Per Finding

### AF-08 — Zero CI and fragmented verification gates: **PARTIAL**

- **Evidence (`file:line`):**
  - `eng/verify-all.sh:158-165` wires all eight required suites via `run_capture`: `cross-device`, `android-notifications`, `android-ui`, `codex-vectors`, `deepseek-vectors`, `kimi-desktop-vectors`, `claude-vectors`, and `accessibility-drift`.
  - `tests/m4/cross-device/run.sh:1-23` executes `tests/m4/cross-device/desktop-two-route.test.mjs` and restores/builds/runs `tests/m4/cross-device/E1Fixture.csproj` in an isolated temp `FH_BUILD_ROOT` cleaned up by `trap`.
  - `Harness.sln:22` includes `tests\m4\cross-device\E1Fixture.csproj`.
  - `.github/workflows/ci.yml:11-35` pins Node `22.18.0`, installs `typescript@6.0.3`, and runs `bash eng/verify-all.sh` on `ubuntu-latest`.
  - `.github/workflows/ci.yml:37-114` expands `windows-package-smoke` on `windows-latest` with Node `22.18.0`, `tests/M4ContractTests`, `csv-project` (floor `220`), `eng/test-acceptance.ps1`, `tests/m4/cross-device/run.ps1`, all JS/TS suites (`accessibility`, `android/notifications`, `android/ui`, four driver vector suites, `desktop-ui/tests/*.test.mjs`), all five `ContractTests` suites, and `eng/package.ps1`.
  - Minor observation (pre-existing behavior at `eng/verify-all.sh:212-227`): on Linux, `csv-project` prints `SKIP csv-project contracts (PENDING-WINDOWS: ...)` but is not added to `PENDING_SUITES`, so the final `SUMMARY` line reports `pending=none`.
- **Command re-run:**
  ```bash
  PATH="$HOME/.dotnet:$PATH" C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome C1_BROWSER_NO_SANDBOX=1 bash eng/verify-all.sh
  ```
- **Result:** Exit `0` (46 s). Exact `SUMMARY`:
  ```text
  SUMMARY verify-all=PASS suites=cross-device android-notifications android-ui codex-vectors deepseek-vectors kimi-desktop-vectors claude-vectors accessibility-drift solution-build default m4-contracts m4-threads m4-reading m4-environments m4-xunit-tests desktop-ui-browser-tests accessibility-tests audit-package-drift audit-desktop-package route-matrix evidence-size markdown-links contracts=default:251 m4-contracts:502 m4-threads:57 m4-reading:36 m4-environments:77 pending=none
  ```
  Observed inner suite counts: `cross-device` 10/10 driver + 10/10 host (0 warnings/errors), `android-notifications` 32/32, `android-ui` 52/52, `codex-vectors` 9/9, `deepseek-vectors` 12/12, `kimi-desktop-vectors` 5/5, `claude-vectors` 6/6, `accessibility-drift` PASS, `solution-build` 0 warnings / 0 errors, `m4-xunit-tests` 50/50, `desktop-ui-browser-tests` 20/20, `accessibility-tests` 37/37, `audit-package-drift` PASS (48 UI files, 12 import closure, 2 Python tests), `audit-desktop-package` PASS, `route-matrix` 5/5, `evidence-size` PASS (0 new files), `markdown-links` PASS (`checked=543 files=164 ignored-artifact-links=0`).
- **Why `PARTIAL`:** Every Linux local check and the fail-fast negative control (`android-notifications` exit `42`) passed, but live GitHub Actions execution (`.github/workflows/ci.yml` on `ubuntu-latest` and `windows-latest`) and Windows-only suites (`eng/verify.ps1 -Scope All`, `csv-project`, `eng/test-acceptance.ps1`, `tests/m4/cross-device/run.ps1`, `eng/package.ps1`) cannot run on this Linux host.

### AF-17 — Web accessibility library unadopted by `desktop-ui`: **PASS**

- **Evidence (`file:line`):**
  - `integrations/t3/desktop-ui/js/announce.js:1-2` and `integrations/t3/desktop-ui/js/main.js:8-10` import all four compiled `accessibility/web/*.js` modules (`announcer.js`, `focus-return.js`, `jump-to-latest.js`, `reduced-motion.js`) plus `accessibility/core/strings.js`.
  - `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs:192-198` asserts in headless Chromium that `desktop-ui` loads `/js/accessibility/web/{announcer,focus-return,jump-to-latest,reduced-motion}.js` (executed and passed inside `desktop-ui-browser-tests` 20/20).
  - `integrations/t3/desktop-ui/build-accessibility.sh:8-39` accepts an optional output directory (`OUTPUT_DIR=${1:-integrations/t3/desktop-ui/js/accessibility}`), exits `127` with a clear message naming `typescript@6.0.3` if `tsc` is absent, and compiles all 5 `core/*.ts` and 4 `web/*.ts` modules.
  - `eng/verify-all.sh:101-137, 165` (`check_accessibility_drift`) compiles into `$VERIFY_TEMP_DIR/accessibility`, compares sorted file inventories (`comm -23` / `comm -13` to catch extra/missing files), and byte-compares every tracked file under `integrations/t3/desktop-ui/js/accessibility/**` with `cmp -s`, printing `FAIL accessibility-drift integrations/t3/desktop-ui/js/accessibility/<relative>` on any drift.
- **Commands re-run:**
  ```bash
  tsc --version
  PATH="$HOME/.dotnet:$PATH" C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome C1_BROWSER_NO_SANDBOX=1 bash eng/verify-all.sh
  ```
- **Result:** Exit `0`; `tsc --version` = `Version 6.0.3`; `PASS accessibility-drift tracked files match compiled output`; `desktop-ui-browser-tests` 20/20 PASS; drift negative control killed (see below).

### AF-18 — Heavy code duplication across providers, desktop hosts, and CDP tests: **PASS**

- **Evidence (`file:line`):**
  - `src/Providers/OpenAiCompatibleConnection.cs:1-332` centralizes `Id`/`Http`, bearer credential validation and `Authorization: Bearer` header (`L73-82`), JSON/SSE HTTP transport and status-code failure mapping (`L84-139, 324-331`), completion payload assembly (`L295-322`), buffered choice/message/tool-call parsing (`L152-178`), SSE framing / tool-call stream accumulation / usage-event sequencing / `[DONE]` validation (`L180-293`), and narrow virtual hooks (`AcceptHeader`, `AddProviderPayload`, `StreamClock`, `ReasoningContentStartsFirstToken`, `StreamRequestId`, `CreateStreamTimeout`).
  - `src/Providers/DeepSeekConnection.cs:1-64` preserves `public sealed class DeepSeekConnection(string id, HttpClient http, Func<string> readCredential)`, endpoints `https://api.deepseek.com/models` (`L9`) and `https://api.deepseek.com/chat/completions` (`L10`), `AcceptHeader => null` (inherited), `stream_options = { include_usage = true }` when streaming (`L34-38`), `"DeepSeek reported"` usage parsing with `prompt_cache_hit_tokens` / `prompt_cache_miss_tokens` / `reasoning_tokens` (`L40-49`), and `ListAsync` catalog/capability validation (`L12-32, 51-63`).
  - `src/Providers/ZaiConnection.cs:1-53` preserves `public sealed class ZaiConnection(string id, HttpClient http, Func<string> readCredential, TimeProvider? clock = null)` and `IManualModelMetadata` / `FlashModel` (`L6-14`), endpoint `https://api.z.ai/api/paas/v4/chat/completions` (`L10`), `ListAsync` cursor check and `InvalidRequest` rejection (`L16-20`), `Accept` headers `text/event-stream` / `application/json` (`L22`), `StreamClock => clock ?? TimeProvider.System` (`L23`), `ReasoningContentStartsFirstToken => true` (`L24`), `StreamRequestId` fallback to `request_id` (`L25-26`), `Http.Timeout`-linked stream CTS (`L28-33`), `tool_stream = true` when streaming with tools (`L35-39`), and `"Z.ai reported"` usage parsing with derived `cacheMisses` (`L41-52`).
  - `src/Providers/OpenAiCompatible/OpenAiHttpRequests.cs` (87 LOC) was deleted; `src/Providers/OpenAiCompatible/README.md:1-3` documents the new split; `src/Coordinator/ProviderProbe.cs` is unchanged.
  - Prior AF-18 items verified present on `HEAD`: single WebView2 window `src/Desktop/M4/Host/M4DesktopWindow.cs` (`M4HostWindow.cs` removed previously) and shared CDP harness `integrations/t3/desktop-ui/tests/browser-test-support.mjs` + `harness/`.
  - **Verified LOC reduction (exact `wc -l` against `d16e736` vs `HEAD`):**
    - Adapter pair (`DeepSeekConnection.cs` + `ZaiConnection.cs`): `272 + 264 = 536` → `64 + 53 = 117` LOC (`-419` LOC, `-78.2%`).
    - All `src/Providers/**/*.cs`: `721` (`272 + 264 + 87 + 29 + 40 + 29`) → `547` (`64 + 53 + 332 + 29 + 40 + 29`) LOC (`-174` LOC, `-24.1%`).
- **Commands re-run:**
  ```bash
  # Built ContractTests.csproj into an out-of-tree temp FH_BUILD_ROOT, then executed:
  dotnet "$DLL"
  dotnet "$DLL" --zai-provider "$ZAI_DIR"
  dotnet "$DLL" --model-tool-calls "$TOOL_DIR"
  ```
- **Result:** Exit `0` for all runs:
  - `DeepSeekContracts.RunAsync` (`tests/ContractTests/Program.cs:421`): **7/7** PASS
  - `ZaiContracts.RunAsync` (`--zai-provider`): **7/7** PASS
  - `ModelToolCallContracts.RunAsync` (`--model-tool-calls`): **15/15** PASS
  - `ProviderFactoryContracts.RunAsync` (`tests/ContractTests/Program.cs:435`): **8/8** PASS on this host (`0` socket-bound skips; this non-sandboxed host executed both coordinator IPC checks in addition to the 6 non-socket checks, matching the coordinator run noted in `85795ee`).
  - Bearer mutation negative control killed both `DeepSeekContracts` and `ZaiContracts` (see below).

### AF-12 — `README.md` overstates M4 code completeness and extension boundary: **PARTIAL**

- **Evidence (`file:line`):**
  - `README.md:31` reports `20 acceptance rows: 1 accepted, 16 partial, 3 open/owned` — matches `docs/MILESTONE-4.md:104-123` (`M4-08` accepted; `M4-07`, `M4-10`, `M4-20` open; 16 partial).
  - `README.md:33-34` reports `251 default / 502 M4 contract / 57 thread / 36 reading / 77 environment` — matches `eng/verify-linux.sh` and `eng/verify-all.sh` counts exactly.
  - `README.md:35-38` distinguishes contract-tested modules from a finished end-to-end product slice and states that some partial rows still need code and integration while others need Windows, Android hardware, accounts, remote services, or push delivery.
  - `README.md:112-115` states that zero-edit extension addition is not yet a current guarantee (`ProviderKind` enum and direct dispatch in `FixtureJournal` remain).
  - **Inaccuracy introduced in `73676ce`:** `README.md:33-35` states: *"The fast Linux gate (`bash eng/verify-linux.sh`) reports **251 default / 502 M4 contract / 57 thread / 36 reading / 77 environment** checks, plus the M4 xUnit suite and package guards."* However, `eng/verify-linux.sh:110-128` does **not** run the M4 xUnit suite (`tests/M4ContractTests`); only `eng/verify-all.sh:194-205` (and `.github/workflows/ci.yml:57`) executes `dotnet test tests/M4ContractTests`. (Before `73676ce`, `README.md` said "The published suites report...", which was accurate.)
- **Commands re-run:**
  ```bash
  grep -nE 'M4ContractTests|dotnet test|xunit' eng/verify-linux.sh eng/verify-all.sh
  bash eng/check-links.sh
  ```
- **Result:** `grep` matched only `eng/verify-all.sh:194,195,204` (zero matches in `eng/verify-linux.sh`); `bash eng/check-links.sh` exited `0`. Because AF-12's done criterion requires every claim in `README.md` to match verified `main`, this minor attribution error keeps AF-12 at `PARTIAL` until `README.md:33-35` attributes the M4 xUnit suite to `bash eng/verify-all.sh` (or `eng/verify-linux.sh` runs it).

### AF-22 — Stale and self-contradictory entrypoints and process docs: **PARTIAL**

- **Evidence (`file:line`):**
  - `docs/BUILD-STATE.md` is **29 lines** (`≤ 100` lines), points to the merged Linux gates wave `826dd48` and its three lane commits (`d97149e`, `85795ee`, `73676ce`), and matches `docs/MILESTONE-4.md:104-123` (`1 accepted (M4-08), 16 partial, 3 open (M4-07, M4-10, M4-20)`), `docs/contracts/m4/route-capability.json:1-42` (`Codex` proven; `Claude`/`ZCode` blocked; `DeepSeek`/`Kimi` partial), and the five `ContractTests` suite counts (`251/502/57/36/77`, 923 checks).
  - `docs/checkpoints/M4-ASSIGNMENTS.md:191, 203-204` reconciles `C1/10` as **not** an active claim (`C1/09` integrated at `0bb5f8e`, slot 1 released, no `C1/10` receipt/claim).
  - `docs/CROSS-HARNESS-FEATURES.md:69` restores the broken `[Google Antigravity artifacts](https://antigravity.google/docs/artifacts/)` Markdown link.
  - `AGENTS.md:1-8` is concise and all local links resolve cleanly.
  - Zero historical evidence receipts under `docs/evidence/` were rewritten (`git diff --name-only d16e736..HEAD -- docs/evidence/` empty).
  - **Same inaccuracy introduced in `73676ce`:** `docs/BUILD-STATE.md:8` states: *"`bash eng/verify-linux.sh` exits 0 with **default 251 / m4-contracts 502 / m4-threads 57 / m4-reading 36 / m4-environments 77** (923 checks across five suites), plus the M4 xUnit suite and package guards (`audit-package-drift.sh`, `audit-desktop-package.sh`)."* `eng/verify-linux.sh` does not execute `tests/M4ContractTests`; `eng/verify-all.sh:194-205` does.
- **Commands re-run:**
  ```bash
  bash eng/check-links.sh
  bash eng/check-evidence.sh
  wc -l docs/BUILD-STATE.md
  grep -nE 'C1/10|C1 / 10' docs/checkpoints/M4-ASSIGNMENTS.md
  git diff --name-only d16e736..HEAD -- docs/evidence/ | wc -l
  ```
- **Result:** `bash eng/check-links.sh` exit `0` (`SUMMARY markdown-links=PASS checked=543 files=164 ignored-artifact-links=0`), `bash eng/check-evidence.sh` exit `0` (`new-files=0`), `docs/BUILD-STATE.md` = `29` lines, `docs/evidence/` modified count = `0`. Verdict is `PARTIAL` solely due to the `docs/BUILD-STATE.md:8` attribution of the M4 xUnit suite to `eng/verify-linux.sh`.

---

## Negative Controls

All negative controls ran in fresh disposable Git clones of `/home/dev/work/audit-linux` at `514fbd3fdead3a08463321088b1258a4ce20306c` created under `/tmp/` and deleted via `trap 'rm -rf ...' EXIT`. Zero mutations were applied to `/home/dev/work/audit-linux`.

| Control | Finding | Mutation in disposable copy | Observed exit & failure line | Restoration |
|---|---|---|---|---|
| 1 | AF-08 | Appended `process.exit(42);` to `integrations/t3/android/notifications/tests/run-tests.mjs` and ran `eng/verify-all.sh` | Exit `42`: `SUMMARY verify-all=FAIL suite=android-notifications exit=42 passed=cross-device contracts=none pending=none` | `git checkout -- integrations/t3/android/notifications/tests/run-tests.mjs` (`git status --porcelain` = 0 lines), then disposable clone deleted |
| 2 | AF-17 | Appended `// audit-drift-mutation` to `integrations/t3/desktop-ui/js/accessibility/web/announcer.js` and ran `eng/verify-all.sh` | Exit `1`: `FAIL accessibility-drift integrations/t3/desktop-ui/js/accessibility/web/announcer.js` and `SUMMARY verify-all=FAIL suite=accessibility-drift exit=1 passed=cross-device android-notifications android-ui codex-vectors deepseek-vectors kimi-desktop-vectors claude-vectors contracts=none pending=none` | `git checkout -- integrations/t3/desktop-ui/js/accessibility/web/announcer.js`, verified byte-identical via `cmp -s` against worktree (`git status --porcelain` = 0 lines), then disposable clone deleted |
| 3 | AF-18 | Changed `"Bearer"` to `"Token"` in `src/Providers/OpenAiCompatibleConnection.cs:79`, rebuilt `tests/ContractTests`, and ran both default (`DeepSeekContracts`) and `--zai-provider` (`ZaiContracts`) | DeepSeek exit `1`: `System.InvalidOperationException: Wrong HTTPS endpoint or authentication scheme.` at `DeepSeekContracts.cs:608` (via `OpenAiCompatibleConnection.cs:89` → `DeepSeekConnection.cs:16`). Z.ai exit `1`: `FAIL Z.ai bounded completion uses the official route, exact model, bearer credential, and provider usage` (`Collected 1 independent contract failure(s)`) | `git checkout -- src/Providers/OpenAiCompatibleConnection.cs`, verified byte-identical via `cmp -s` against worktree (`git status --porcelain` = 0 lines), then disposable clone and temp build dir deleted |

---

## Claims Not Proven

The following cannot be executed on this Linux audit host and remain unproven:

1. **GitHub Actions CI execution (`.github/workflows/ci.yml`):** Neither the `linux` job (`ubuntu-latest`) nor the `windows-package-smoke` job (`windows-latest`) was executed on GitHub Actions runners (including `npm install --global typescript@6.0.3` and PowerShell syntax/runtime behavior of `windows-package-smoke`). Note also that `windows-package-smoke` does not install `tsc` or run `accessibility-drift` or the bash static guards (`audit-package-drift.sh`, `audit-desktop-package.sh`, `route-matrix-check.sh`, `check-evidence.sh`, `check-links.sh`), relying on the `linux` job for those checks.
2. **Windows-only verification paths (`PENDING-WINDOWS`):** `eng/verify.ps1 -Scope All`, `eng/test-acceptance.ps1`, `tests/m4/cross-device/run.ps1`, `eng/package.ps1` Windows smoke, and the `csv-project` branch of `ContractTests` (`eng/verify-all.sh:212-227` skips `csv-project` on Linux, which includes `DeepSeekContracts.VerifyRunAsync` / `VerifyConfigurationAsync` / `VerifyDispatchCrashAsync` at `tests/ContractTests/Program.cs:459-466`).
3. **Windows packaged desktop runtime (`PENDING-WINDOWS`):** Packaged WPF/WebView2 launch, native keyboard navigation, OS high contrast, DPI scaling, and visual inspection (`src/Desktop` compiles on Linux via `EnableWindowsTargeting`, which proves compilation only).
4. **Live external provider / device / service checks:** Live HTTP requests against `https://api.deepseek.com` and `https://api.z.ai` (contract suites use mock `HttpMessageHandler` transports), live harness accounts/pairing (Claude, Kimi, ZCode, live cross-route E1), physical Android phone / cellular / FCM / identity relay, and same-revision APK rebuild.
5. **Browser sandbox mode:** Headless Chromium ran with `C1_BROWSER_NO_SANDBOX=1` using the host-local binary `/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome` rather than a sandboxed OS browser.

---

## Regressions Found

- **Fast Linux gate (`eng/verify-linux.sh`) regression check:**
  - **Command re-run:**
    ```bash
    PATH="$HOME/.dotnet:$PATH" C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome C1_BROWSER_NO_SANDBOX=1 bash eng/verify-linux.sh
    ```
  - **Result:** Exit `0` (29 s).
    ```text
    SUMMARY build=0 warnings/errors; counts=default=251 m4-contracts=502 m4-threads=57 m4-reading=36 m4-environments=77; default + all M4 contract suites and package guards passed
    ```
  - **Code / test regressions:** `none`. All C#, JS/TS, browser, accessibility, and static-guard suites pass with counts at or above `251/502/57/36/77`.
- **Documentation accuracy regression introduced by `73676ce`:**
  - **Files:** `README.md:33-35` and `docs/BUILD-STATE.md:8`
  - **Issue:** Both lines claim `bash eng/verify-linux.sh` runs "the M4 xUnit suite", whereas `eng/verify-linux.sh` never invokes `dotnet test tests/M4ContractTests`; only `eng/verify-all.sh:194-205` (and `.github/workflows/ci.yml:57`) runs `m4-xunit-tests` (50 tests).
  - **Repro:**
    ```bash
    grep -nE 'M4ContractTests|dotnet test|xunit' eng/verify-linux.sh eng/verify-all.sh
    sed -n '33,36p' README.md
    sed -n '8p' docs/BUILD-STATE.md
    ```
  - **Fix needed (by coordinator/docs lane):** Clarify in `README.md:33-35` and `docs/BUILD-STATE.md:8` that `bash eng/verify-linux.sh` runs the five `ContractTests` suites (`251/502/57/36/77`) plus the desktop UI asset check and package guards, while `bash eng/verify-all.sh` additionally runs the M4 xUnit suite (`50` tests), cross-device, Android, driver-vector, browser, accessibility, and link/evidence checks.

---

## Proposed Register Status

For the coordinator to apply to `docs/AUDIT-FINDINGS.md` (not edited by this audit):

| ID | Audit Verdict | Proposed Register Status | Closing / Evidence SHA | Notes for Coordinator |
|---|---|---|---|---|
| AF-08 | PARTIAL | Partially Fixed (Linux unified gate verified; GitHub Actions & Windows CI `PENDING-WINDOWS`) | `d97149e` (merged `826dd48`, verified at `514fbd3`) | Promote to `Verified Fixed` once `.github/workflows/ci.yml` (`linux` + `windows-package-smoke`) passes on GitHub Actions or `eng/verify.ps1 -Scope All` passes on Windows. Optionally record `PENDING-WINDOWS` in `PENDING_SUITES` when Linux skips `csv-project`. |
| AF-17 | PASS | Verified Fixed | `d97149e` (merged `826dd48`, verified at `514fbd3`) | `desktop-ui` imports all 4 compiled `accessibility/web` modules, `viewport-smoke.test.mjs` verifies browser execution, `verify-all.sh` enforces temp-dir `tsc` byte-equality, and drift mutation is caught naming the exact path. |
| AF-18 | PASS | Verified Fixed | `85795ee` (merged `826dd48`, verified at `514fbd3`) | `OpenAiCompatibleConnection` eliminates provider duplication (adapter pair 536 → 117 LOC; provider C# 721 → 547 LOC), `ProviderProbe.cs` untouched, all 4 provider suites pass (7/7, 7/7, 15/15, 8/8 on this host), and bearer mutation fails both provider suites. |
| AF-12 | PARTIAL | Partially Fixed (1-line gate attribution fix needed at `README.md:33-35`) | `73676ce` (merged `826dd48`, verified at `514fbd3`) | Counts (`251/502/57/36/77`), ownership wording, module-vs-E2E honesty, and extension-boundary wording all pass; fix `README.md:33-35` so it does not claim `eng/verify-linux.sh` runs the M4 xUnit suite, then mark `Verified Fixed`. |
| AF-22 | PARTIAL | Partially Fixed (1-line gate attribution fix needed at `docs/BUILD-STATE.md:8`) | `73676ce` + `514fbd3` (verified at `514fbd3`) | 29-line `BUILD-STATE.md`, `C1/10` reconciliation, restored link, `check-links.sh` exit `0` (`543` links, `0` ignored-artifact links), and zero rewritten receipts all pass; fix `docs/BUILD-STATE.md:8` attribution of the M4 xUnit suite, then mark `Verified Fixed`. |

---

## Addendum (4ebc043)

- **Tested revision:** `4ebc043623c268d98bbfde462f6090b23eaaa211` (`main` / `audit/linux-wave`, parent `514fbd3`)
- **Dirty state:** Clean tracked tree (`?? AUDIT-BRIEF.md`, `?? docs/audit/`; zero tracked files modified)
- **Delta audited (`514fbd3..4ebc043`):** 2 files changed (`README.md`, `docs/BUILD-STATE.md`; `6 insertions(+), 4 deletions(-)`); zero changes to source, tests, scripts, or `docs/evidence/`.
- **Findings re-checked:** `AF-12`, `AF-22` only (`AF-08`, `AF-17`, and `AF-18` were not re-run and retain their `514fbd3` verdicts above).

### AF-12 — `README.md` overstates M4 code completeness and extension boundary: **PASS**

- **Evidence (`file:line`):**
  - `README.md:33-37` now attributes `bash eng/verify-linux.sh` accurately to the five Linux contract suites (`251 default / 502 M4 contract / 57 thread / 36 reading / 77 environment`), the desktop UI asset check (`eng/verify-linux.sh:69-71`), and the package guards (`eng/verify-linux.sh:120-128`), and explicitly attributes the M4 xUnit suite (`eng/verify-all.sh:194-205`), cross-device (`:158`), Android (`:159-160`), driver-vector (`:161-164`), browser (`:229-236`), accessibility (`:165, 237`), and link/evidence checks (`:242-243`) to `bash eng/verify-all.sh`.
  - No other `README.md` line misattributes the M4 xUnit suite (`README.md:110-112` accurately distinguishes `eng/verify-all.sh`, `eng/verify.ps1 -Scope All`, and `eng/verify-linux.sh`).
  - All prior `AF-12` checks from `514fbd3` remain intact: acceptance row counts (`README.md:31`), module-vs-E2E honesty (`README.md:37-40`), and extension-boundary disclaimer (`README.md:114-117`).
- **Commands re-run:**
  ```bash
  git show 4ebc043
  git diff --name-only 514fbd3..4ebc043
  grep -nE 'verify-linux|verify-all|xUnit|xunit|M4ContractTests' README.md docs/BUILD-STATE.md
  bash eng/check-links.sh
  ```
- **Result:** Exit `0` for all commands; `SUMMARY markdown-links=PASS checked=543 files=165 ignored-artifact-links=0` (`files=165` includes this untracked audit report under `docs/audit/`).

### AF-22 — Stale and self-contradictory entrypoints and process docs: **PASS**

- **Evidence (`file:line`):**
  - `docs/BUILD-STATE.md:8` now attributes `bash eng/verify-linux.sh` to the five contract suites (`default 251 / m4-contracts 502 / m4-threads 57 / m4-reading 36 / m4-environments 77`, 923 checks), the desktop UI asset check (`eng/verify-linux.sh:69-71`), and package guards (`audit-package-drift.sh`, `audit-desktop-package.sh` at `eng/verify-linux.sh:120-128`), while attributing the M4 xUnit suite (`eng/verify-all.sh:194-205`), cross-device, Android, driver-vector, browser, accessibility, and link/evidence checks to `bash eng/verify-all.sh`.
  - `docs/BUILD-STATE.md` remains **29 lines** (`≤ 100`), matches `docs/MILESTONE-4.md:104-123` and `docs/contracts/m4/route-capability.json`, and `docs/BUILD-STATE.md:26` accurately distinguishes `eng/verify-linux.sh` and `eng/verify-all.sh`.
  - Zero historical evidence receipts under `docs/evidence/` were touched across the full wave (`git diff --name-only d16e736..HEAD -- docs/evidence/ | wc -l` = `0`); `bash eng/check-evidence.sh` exits `0`.
- **Commands re-run:**
  ```bash
  wc -l docs/BUILD-STATE.md
  grep -nE 'verify-linux|verify-all|xUnit|xunit|M4ContractTests' README.md docs/BUILD-STATE.md
  git diff --name-only d16e736..HEAD -- docs/evidence/ | wc -l
  bash eng/check-evidence.sh
  bash eng/check-links.sh
  ```
- **Result:** Exit `0` for all commands; `29 docs/BUILD-STATE.md`; `0` modified files under `docs/evidence/`; `SUMMARY evidence-size=PASS new-files=0 cap=250000 bytes allowlisted=0`; `SUMMARY markdown-links=PASS checked=543 files=165 ignored-artifact-links=0`.

### Updated Proposed Register Status (`AF-12`, `AF-22`)

| ID | Audit Verdict | Proposed Register Status | Closing / Evidence SHA | Notes for Coordinator |
|---|---|---|---|---|
| AF-12 | PASS | Verified Fixed | `73676ce` + `4ebc043` (merged `826dd48`, verified at `4ebc043`) | `README.md:33-37` now accurately splits `eng/verify-linux.sh` and `eng/verify-all.sh` (M4 xUnit suite attributed to `eng/verify-all.sh`), all counts and disclaimers match `main`, and `bash eng/check-links.sh` exits `0`. |
| AF-22 | PASS | Verified Fixed | `73676ce` + `514fbd3` + `4ebc043` (verified at `4ebc043`) | `docs/BUILD-STATE.md:8` now accurately splits `eng/verify-linux.sh` and `eng/verify-all.sh`, remains 29 lines (`≤ 100`), zero `docs/evidence/` receipts touched, and both `check-links.sh` and `check-evidence.sh` exit `0`. |
