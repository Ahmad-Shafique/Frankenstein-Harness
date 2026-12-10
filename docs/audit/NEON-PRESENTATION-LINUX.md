# Independent Audit Report · Presentation Mechanism & Full Linux Parity

- **Auditor:** Neon (independent auditor)
- **Baseline:** Worktree `/home/dev/work/audit-presentation-linux`, branch `audit/presentation-linux`, commit `c6eb32f` (cut from `main` at `c6eb32f`, clean tracked tree aside from untracked `AUDIT-BRIEF.md`)
- **Host verified:** Ubuntu 26.04.1 LTS (`x86_64`), `.NET SDK 9.0.300`, Node `v26.14.0`, pnpm `12.15.0`, Chromium 1254 (`/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome`). Absent on host: `Xvfb`, `libwebkit2gtk`, `cargo`/`rustc`, `pkg-config`.
- **Gates re-run at `c6eb32f`:** `bash eng/check-demo.sh` (exit `0`), `bash eng/check-links.sh` (exit `0`, 573 links / 150 files), `bash eng/check-evidence.sh` (exit `0`, 202 files), `bash eng/verify-linux.sh` (exit `0`, 33.6 s, 928 checks), `bash eng/verify-all.sh` (exit `0`, 53.9 s, 23 suites).

---

## Executive Summary (10 lines)

1. **Presentation fails the owner test:** `docs/demo/W2.md` reports **0 end-user-unit metrics** out of 86 numbers (90.7% implementation units) and records defects removed rather than product capability achieved.
2. **W2 drifts from its own receipts:** zero cards link to their lane receipts, `"11 leaked temp directories"` (`W2.md:55`) is absent from `af16.md`, and `"5,044-line god class → 30 modules"` (`W2.md:26`) claims a prior wave's refactor for Wave 2.
3. **The demo gate is toothless and bypassed by CI:** `eng/check-demo.sh` exits `0` on a vacuous card with empty fields in reverse order, has a parser bug that swallows the footer into Card 4, and is **not wired into `eng/verify-all.sh`** (so GitHub Actions CI never runs it).
4. **`PRODUCT.md` overclaims readiness:** `docs/PRODUCT.md:48-49` claims remaining gaps need accounts/hardware `"not more code"`, contradicting `AUDIT-FINDINGS.md:16,25` (`AF-01` partial, `AF-10` Android UI unwired).
5. **The owner's Linux premise holds (`PARTIAL` — strongly positive):** `src/Desktop` is only **4.9% of codebase LOC** (3,136 / 64,392 LOC); 90.4% of non-Desktop files have zero Windows API calls and all 928 contract checks plus 20 browser UI tests already pass on Linux.
6. **Six non-Desktop Windows traps will bite immediately:** live provider credentials throw on Linux (`advapi32.dll`), `/execute-plan` hardcodes `.exe`, job-object child cleanup is a silent no-op, 13 path/security checks use `OrdinalIgnoreCase`, POSIX paths are unredacted, and the packaged 92-char pipe name overflows Linux's 107-byte `AF_UNIX` limit (`OSError: AF_UNIX path too long`).
7. **Windows Desktop is thinner than it looks:** the M4 review inbox is already 8,390 LOC of vanilla HTML/CSS/JS talking to one `window.chrome.webview` hook; WPF only provides chrome, a 3-item tray icon, a 449-LOC bridge, and 8 thin utility dialogs (1,705 LOC) over named-pipe slash commands.
8. **Recommended Linux stack:** **Thin Electron shell** (`src/Desktop.Linux/`) wrapping the unmodified `desktop-ui` + an extracted platform-neutral `.NET 9` `M4Bridge` talking to the existing `.NET 9` `Coordinator` (keeping 100% Blink/a11y parity with WebView2 and 928/928 contract checks intact).
9. **What this costs:** 6 slices totaling ~2,900–3,700 LOC (~45 files) across 1 presentation fix (`PL-01`) and 5 Linux parity slices (`LX-01`–`LX-05`), plus ~110 MB bundled Chromium footprint in the Linux package.
10. **What to do first:** run `PL-01` (harden demo gate & capability ledger, 1 lane) and `LX-01` (extract `.NET 9` `M4Bridge` + drive one real `Coordinator` review journey headlessly in Chromium on this host, ~450 LOC, zero new OS installs) in parallel.

---

## Subject A — The Presentation Mechanism as Built

### Verdicts Summary (A1–A5)

| Question | Verdict | Summary |
|---|---|---|
| **A1 · What was done (1-min owner read)** | **PARTIAL** | Card titles and `What this wave did not prove` are scannable, but `Delta` collapses into C#/xUnit/Git internals at line 23 (~3–4 min read), zero cards link to receipts, and 3 figures drift from source receipts. |
| **A2 · Business case achieved** | **FAIL** | Records defects removed, not product capabilities gained; zero cards quote `docs/PRODUCT.md` despite `docs/demo/README.md:41-42`; `PRODUCT.md` lacks a capability ledger and falsely claims `"not more code"`. |
| **A3 · Effect on end user** | **FAIL** | **0 of 86** numeric figures (0/37 distinct metrics) are in end-user product units; 3 figures (3.5%) are contributor-clone MiB; 5 (5.8%) are product units; **78 (90.7%)** are implementation units. |
| **A4 · Sufficiency of R1–R4** | **PARTIAL** | R1–R4 fix headline units, cumulative history, owner altitude, and visual framing, but still omit wave cost/acceptance delta, a `"Protects"` field for remediation waves, runnable demo pointers, and receipt-citation enforcement. |
| **A5 · Gate soundness (`eng/check-demo.sh`)** | **FAIL** | Dishonest vacuous card (empty fields, reversed order, 500-word table, 1-byte `.txt` fake artifact, zero numbers/receipts) exits `0`; Card 4 parser swallows the footer; **not wired into `eng/verify-all.sh` (CI)**. |

### A1 — Legibility, Reading Time, and Provenance Drift

- **Where it works:** `docs/demo/W2.md` (120 lines, 765 raw words) replaces raw commit subjects with four named cards and an honest `## What this wave did not prove` block (`W2.md:104-112`).
- **Where it stops being legible for an owner:**
  - `W2.md:23-30`: shifts immediately into internal storage/threading vocabulary (`"increments over the 855,638-byte limit"`, `"5,044-line god class is now 30 modules, max 522 LOC"`, `"bounded 4-instance pool with per-command single-flighting"`, `"Zero .Result/.Wait() under lock (gate)"`).
  - `W2.md:52-55`: `"923 named xUnit [Theory] cases, plus one inventory fact per suite... TRX output is validated"`.
  - `W2.md:96`: `"checked with git merge-base --is-ancestor"`.
- **Provenance and factual drift against source receipts (`docs/demo/README.md:39-40` violation):**
  1. **Zero receipt citations:** `docs/demo/README.md:39` mandates *"Every figure cites the lane receipt it was read from."* None of the four cards in `W2.md` link to or name `docs/evidence/milestone-4/COORDINATOR/wave2/af{07,16,21,23}.md`.
  2. **Prior-wave credit attributed to Wave 2 (`W2.md:26`):** Claims `"The 5,044-line god class is now 30 modules, max 522 LOC."` Source receipt `docs/evidence/milestone-4/COORDINATOR/wave2/af07.md:50` (and `git ls-tree 0cfaf88 src/Infrastructure/FixtureJournal/`) proves the 5,044-line file was already split into **26 modules (5,323 LOC, max 403 LOC)** in an earlier wave (`2e2afae`); Wave 2 (`688cde7`) changed it from **26 → 30 modules, 5,323 → 6,414 LOC (+1,091 LOC), max 403 → 522 LOC**.
  3. **Unbacked figure (`W2.md:55`):** Claims `"11 leaked temp directories are closed."` The number `11` does **not** exist in `docs/evidence/milestone-4/COORDINATOR/wave2/af16.md`; it was copied from an earlier audit summary (`docs/AUDIT-FINDINGS.md:456`). `af16.md:70-76` only proves `0` leaked test-owned directories across 2× isolated runs.
  4. **Rounding and mixed units (`W2.md:23,70,83`):** `af07.md:71` records `1,855,081` bytes (`1.86 MB` decimal / `1.77 MiB` binary), rendered as `1.85 MB` in both `W2.md:23` and `docs/demo/w2/af07-receipt-growth.png`. Card 3 uses binary `MiB` while Cards 1, 3 footer (`668 KB`), and 4 (`248 MB`, where `af23.md:61` records `254,782,232` bytes / `248M` disk blocks) mix decimal/block units without label.

### A2 — Business Case Achieved vs. Defects Removed

- `W2.md:8` honestly admits `"This wave shipped no new product surface."` All four cards document internal defect removal (`AF-07`, `AF-16`, `AF-21`, `AF-23`), not new user capability (`M4` acceptance rows stayed at `1 accepted / 16 partial / 3 open`, `docs/BUILD-STATE.md:9`).
- `docs/demo/README.md:41-42` requires cards to quote a business-case bullet from `docs/PRODUCT.md`. **Zero** cards in `W2.md` quote `docs/PRODUCT.md`.
- `docs/PRODUCT.md` fails as a business-case record in three ways:
  1. **No cumulative ledger:** `Demoable today` (`PRODUCT.md:33-41`) is a flat snapshot mixing one live route (`Codex`), an empty emulator launch (`N1/02`, which prints `"No environments connected."` per `MILESTONE-4.md:118`), and raw gate counts (`"928 Linux contract checks"`, violating `docs/demo/README.md:46`: *"Never present the gate as the product"*).
  2. **Factual overclaim (`PRODUCT.md:48-49`):** States that everything under `Not demoable today` *"need[s] accounts, hardware or deployed services, not more code."* Contradicted by `docs/AUDIT-FINDINGS.md:16,25`: `AF-01` (M4 local provider stub and E2E span) is still `Partially Fixed`, and `AF-10` (Android APK is an unmounted upstream T3 rebrand excluding `android/ui` and `android/notifications`) is `In Progress` with `0 changes on main`.

### A3 — Classification of Every Number in `docs/demo/W2.md`

Every quantitative measurement in `docs/demo/W2.md` (excluding commit SHAs, dates, wave/card/finding IDs `W2`, `AF-07/16/21/23`, `M4`, and narrative counts `"four lanes"`/`"four things"`):

| Location in `W2.md` | Figures quoted | Classification | Distinct metrics | Figure count |
|---|---|---|---:|---:|
| Card 1 (`L23–25, 33`) | `32` cmds, `0.43`, `1.14`, `1.85 MB`, `84 KB`, `96` cmds, `3.4 MB`, `255 KB`, `855,638` B, `5,044` LOC, `30` modules, `522` LOC, `0` `.Result`/`.Wait()`, `928` checks, `5` suites, `411` LOC | Implementation | 10 | 16 |
| Card 1 (`L27–28`) | `1` → `4` concurrent pipe server instances | Product (borderline impl; governs concurrent local clients) | 1 | 2 |
| Card 2 (`L37, 45–57`) | `251` PASS lines; table `251/252/251/1`, `502/503/502/1`, `57/58/57/1`, `36/37/36/1`, `77/78/77/1`, `923/928/0`; Delta `923`, `923`, `1` fact, `11` temp dirs; `≥220` Windows CSV checks | Implementation | 11 | 29 |
| Card 3 (`L70`) | Tracked tree `14.19 MiB` → `8.45 MiB` (`−40.4%`) | Contributor-user clone unit (R1 exception) | 1 | 3 |
| Card 3 (`L63, 71–78`) | `74%` docs share; `docs/` `10.51 → 4.77 MiB (−54.6%)`; PNGs `38 (8.63 MiB) → 32 (2.88 MiB) (−66.6%)`; logs `25 → 1 (−69.5%)`; `1` screenshot `668 KB` | Implementation | 5 | 14 |
| Card 4 (`L83, 91–94`) | Why `19`, `16`, `248 MB`; table `19 → 5 (1+4)`, `16 → 0 (0 ahead)`, `248 MB / 7 dirs → 0`, `7 → 0` literals | Implementation | 5 | 14 |
| Footer & Reproduce (`L108`) | `16` of `20` M4 rows partial, `3` open | Product | 1 | 3 |
| Footer & Reproduce (`L106, 110, 117`) | `5` Linux suites, `923 → 928`, `928` checks, `5` suites | Implementation | 3 | 5 |
| **TOTAL** | | **End-user (product user) units** | **0 (0.0%)** | **0 (0.0%)** |
| | | **Contributor-user clone units (R1)** | **1 (2.7%)** | **3 (3.5%)** |
| | | **Product units** | **2 (5.4%)** | **5 (5.8%)** |
| | | **Implementation units** | **34 (91.9%)** | **78 (90.7%)** |
| | | **All measurements** | **37** | **86** |

**Takeaway:** The owner's rejection of `w2/af07-receipt-growth.png` is statistically validated across the whole page: **zero** measurements express what a Frankenstein Harness user experiences (e.g., review-inbox response latency under concurrent worker publication: `timeout (>30 s)` before → `<50 ms` after).

### A4 — Evaluation of Proposed Corrections R1–R4

- **R1 (user-unit delta):** **Right direction, needs refinement.** Requiring user units as headline and `"not measured"` when absent prevents fake metrics, but pure engineering-remediation waves (like W2) will otherwise collapse into four `"not measured"` headers. Refine R1 so `"User impact: not measured"` is permitted **only** when paired with a mandatory `**Protects.**` line naming the user capability or risk it defends.
- **R2 (append-only capability ledger in `PRODUCT.md`):** **Right and essential.** Directly solves A2. Every wave appends one row classified explicitly as `Capability` or `Remediation`, with a proof link, so the owner sees at a glance whether a wave moved the product or paid down debt.
- **R3 (owner rendering: ~12-line message + 1 artifact; repo page as appendix):** **Right.** Keep the 12-line `## Owner brief` checked in at the top of `docs/demo/W<N>.md` (gated to ≤12 lines / ≤140 words) so the owner summary is auditable and never lost in ephemeral chat logs.
- **R4 (journey visual; demote byte chart to appendix):** **Right.** For AF-07 specifically, the concurrency contract (`VerifyConcurrentPipeServer`) already reproduced a timeout when `MaxPipeServerInstances = 1`; timing Client B's `/status` response while Client A stalls yields a real user-unit before/after timeline (`timeout >30 s` → `<50 ms`) rather than a byte-growth bar chart.
- **Four things R1–R4 still miss:**
  1. **Wave cost & acceptance-register delta:** lanes run, active wall clock (or `"not measured"`), M4 acceptance rows moved (`1/20 → 1/20`), and audit findings closed (`+4`). Without cost + acceptance delta, the owner cannot judge return on engineering spend.
  2. **`**Protects.**` field for remediation-only waves:** cleanly separates product progress from hardening waves.
  3. **Runnable demo command per UI/runtime wave:** Discipline 23 (`23-show-the-delta.md:33-35`) warns that prose/screenshots do not prove execution; every UI/runtime wave should publish one copy-pasteable launch/replay command.
  4. **Receipt-link enforcement & `PRODUCT.md` reconciliation:** mechanical links to `docs/evidence/...` per card and reconciliation against `docs/AUDIT-FINDINGS.md`.

### A5 — Audit of `eng/check-demo.sh` (Dishonest Satisfaction Test)

Running a disposable copy of `eng/check-demo.sh` in `/tmp` against a deliberately vacuous `docs/demo/W99.md` containing:
- Reversed, **completely empty** fields (`**Still not true.** **Delta.** **See it.** **Why.**` on one line),
- A 500-word lorem-ipsum Markdown table,
- Zero numbers, zero commit SHAs, zero receipt links,
- A single 1-byte fake text artifact (`w99/fake.txt`, linked as a Markdown anchor):

**Observed result:** exit code **`0`** — `SUMMARY demo=PASS wave=W99 cards=1 artifacts=1 budget=200 words`.

Specific gate defects in `eng/check-demo.sh`:
1. **Not in CI (`eng/verify-all.sh:259-263`, `.github/workflows/ci.yml:35`):** `check-demo.sh` is called only by `eng/verify-linux.sh:139`. `verify-all.sh` (which GitHub Actions CI runs) omits it completely, violating Discipline 23 rule 7 (`23-show-the-delta.md:53-54`).
2. **Substring-only field check (`eng/check-demo.sh:45-47`):** checks `field not in card`; ignores field order and accepts empty fields.
3. **Footer-swallowing card splitter (`eng/check-demo.sh:39`):** `re.split(r"(?m)^### Card ", text)[1:]` never stops at `---` or `## `, so Card 4 of `W2.md` (~73 actual words) is miscounted as **178 words** because it swallows `## What this wave did not prove` and `## Reproduce` (`W2.md:102-120`).
4. **Table prose loophole (`eng/check-demo.sh:48`):** strips all `^\|.*$` lines before counting words, allowing unlimited hidden text inside tables.
5. **File-level vs. per-card artifact check (`eng/check-demo.sh:54-65`):** `docs/demo/README.md:25` says every card owes an artifact; the script only checks that the entire wave file links one non-empty file of any extension.
6. **Zero provenance/delta checks:** ignores receipt links, commit SHAs, numeric deltas/`not measured`, older `W*.md` files (`max(waves)` only), and `docs/PRODUCT.md`.
7. **Stray operand typo (`eng/check-demo.sh:10`):** `elif command -v python - >/dev/null 2>&1; then` passes a bogus `-` operand.

All fixes are specified in [`PL-01`](neon-plans/PL-01-presentation-and-demo-gate.md).

---

## Subject B — Full Linux Parity

### B1 — Testing the Owner's Premise ("The Logic Is Already Abstracted")

**Premise Verdict: `PARTIAL` (strongly validated in core architecture; 6 bounded Windows seams outside `src/Desktop` must be fixed).**

Measured across all 295 source, test, and integration code files (64,392 LOC; excluding `bin/`, `obj/`, `node_modules/`, `.git/`):

| Project | Files | LOC | Touched files | Total refs | Windows-surface breakdown |
|---|---:|---:|---:|---:|---|
| `src/Core` | 24 | 4,565 | 0 | 0 | Clean (note: `DesktopActivityProtocol.cs:52` redacts drive paths only; `RemoteExecutionProtocol.cs:9` names `"wsl"` string) |
| `src/Providers` | 6 | 547 | 0 | 0 | Clean (pure `HttpClient` HTTP/SSE) |
| `src/Infrastructure` | 53 | 10,635 | 5 | 23 | `System.IO.Pipes`=2f/16h (works on Linux), `DllImport("advapi32.dll")`=1f/2h, `WinExe`=2f/5h (+ 4 files w/ path `OrdinalIgnoreCase`) |
| `src/Coordinator` | 26 | 7,895 | 5 | 18 | `System.IO.Pipes`=1f/6h (works on Linux), `Microsoft.Win32`=1f/1h, `DllImport("kernel32.dll")`=1f/4h, `IsWindows`=4f/5h, `WinExe`=2f/2h (+ 5 files w/ path `OrdinalIgnoreCase`) |
| `integrations/t3/desktop-ui` | 25 | 8,390 | 3 | 10 | `WebView2` comment=1f/1h (`main.js:184` `window.chrome?.webview` single hook), `WinExe` in browser test discovery=2f/9h (Linux supported via `C1_BROWSER_PATH`) |
| `integrations/t3/accessibility` | 18 | 2,401 | 0 | 0 | Clean |
| `integrations/t3/android` | 42 | 7,185 | 0 | 0 | Clean |
| `integrations/t3/drivers` | 18 | 4,575 | 2 | 2 | `WinExe` `.cmd`/`.exe` shim parsing guarded by `win32` |
| `tests/ContractTests` | 60 | 14,342 | 12 | 41 | `System.IO.Pipes`=2f/18h, `SpecialFolder`=3f/3h, `WindowsOnly`=2f/5h, `WinExe`=7f/10h, `BackslashLit`=3f/5h |
| `tests/M4ContractTests` | 5 | 151 | 0 | 0 | Clean |
| `tests/m4/cross-device` | 4 | 570 | 0 | 0 | Clean |
| **Subtotal outside `src/Desktop`** | **281** | **61,256** | **27** | **94** | **90.4% of files (254/281) and ~91% of LOC have zero Windows-surface refs** |
| `src/Desktop` (Windows shell) | 14 | 3,136 | 14 | 76 | `System.Windows`=13f/49h, `Dispatcher`=1f/4h, `WebView2`=2f/17h, `Microsoft.Win32`=1f/1h, `DllImport("dwmapi.dll")`=1f/1h, `SpecialFolder`=1f/1h, `WinExe`=1f/3h |
| **GRAND TOTAL** | **295** | **64,392** | **41** | **170** | `src/Desktop` is **4.9% of total LOC** (3,136 / 64,392) |

*(Note: `System.Windows*`, `Dispatcher`, and `Microsoft.Win32.Registry` appear **0 times** outside `src/Desktop`. Raw `Registry` grep matches outside `src/Desktop` are all domain types: `ProviderFactories.Registry()`, `ExtensionRegistry`, and T3's `ACP Registry`.)*

#### Worst Offenders Outside `src/Desktop` (`file:line` Evidence)

1. **Windows Credential Manager hard-wired (`advapi32.dll`) — blocks all live provider calls on Linux:**
   - `src/Infrastructure/WindowsCredential.cs:6,39,43` — `[SupportedOSPlatform("windows")]` + `[DllImport("advapi32.dll")]` (`CredReadW`, `CredFree`).
   - `src/Coordinator/FixtureServer.cs:50-51` — `if (!OperatingSystem.IsWindows()) throw new IOException("Windows Credential Manager is unavailable.");`
   - `src/Coordinator/ProviderProbe.cs:10,15,43,48` — `if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows credentials are required.");`
2. **Unguarded `.exe` check in `/execute-plan` — rejects every native Linux check binary:**
   - `src/Coordinator/ProjectExecutionWorkflow.cs:346` — `!string.Equals(Path.GetExtension(check.Executable), ".exe", StringComparison.OrdinalIgnoreCase)` (missing the `OperatingSystem.IsWindows()` guard that `src/Coordinator/ProjectTextWorkflow.cs:45` already has!).
   - `src/Infrastructure/FixtureJournal/Runs.cs:269` — identical unguarded `.exe` rejection in `TryParseProjectCheck`.
   - `src/Infrastructure/FixtureJournal/BuiltInCommandHandlers.cs:157` & `src/Infrastructure/FixtureJournal.cs:212` — usage error demands `<absolute .exe path>`.
3. **Packaged pipe-name scheme overflows Linux's 108-byte `AF_UNIX` `sun_path` limit (live-reproduced crash):**
   - `src/Desktop/Program.cs:110` & `eng/start-package.ps1:43` construct `FrankensteinHarness.Fixture.<64-char SHA-256>` (92 chars).
   - On Linux, .NET 9 `NamedPipeServerStream` binds `/tmp/CoreFxPipe_<name>` → `16 + 92 = 108` bytes + NUL = **109 bytes**, exceeding `sizeof(sockaddr_un.sun_path)` = 108 (107 usable).
   - Live reproduction with Python `socket(AF_UNIX).bind(...)` failed immediately: **`OSError: AF_UNIX path too long`**. Using a 16-hex-char hash (`fh-<16hex>`) reduces path length to 35 bytes.
4. **Silent no-op child process supervision on Linux:**
   - `src/Coordinator/CoordinatorProcessLifetime.cs:3,15,56-68` — `Microsoft.Win32.SafeHandles` + 4 `[DllImport("kernel32.dll")]` Job Object P/Invokes (`KillOnJobClose`), bypassed on Linux via `if (!OperatingSystem.IsWindows()) return;`. Crashed/killed `Coordinator` processes leave child adapters orphaned.
5. **13 case-insensitive filesystem path checks across 7 non-Desktop files (including 2 security boundaries):**
   - Security confinement: `src/Coordinator/AssistanceScopePolicy.cs:9` (transfer-root check), `src/Coordinator/ProjectExecutionWorkflow.cs:627` (`IsUnder`).
   - Path/checkout identity: `src/Infrastructure/WorktreeChanges.cs:32`, `src/Infrastructure/FixtureJournal/ModelProfiles.cs:40,130,143`, `src/Infrastructure/FixtureJournal/Usage.cs:97`, `src/Coordinator/CsvCodingFixture.cs:45,281,377,607`, `src/Coordinator/ProjectTextWorkflow.cs:117`, `src/Coordinator/ProjectExecutionWorkflow.cs:437,456`.
   - On case-sensitive Linux filesystems (`ext4`/`xfs`), `/tmp/Allowed` and `/tmp/allowed` are distinct directories; `OrdinalIgnoreCase` weakens confinement checks and can conflate distinct workspaces.
6. **POSIX path redaction gap & Windows-locked `csv-project` / live Docker tests:**
   - `src/Core/DesktopActivityProtocol.cs:52` redacts `[A-Za-z]:\\[^\s"']+` but leaves Linux `/home/<user>/...` paths unredacted in playback artifacts.
   - `tests/ContractTests/CsvProjectAssertionTests.cs:6,78` skips ≥220 CSV contract checks on Linux; `ProjectCandidateRepairContracts.cs:116-118` and `StaffingContracts.cs:920-922` invoke `SpecialFolder.System\WindowsPowerShell\v1.0\powershell.exe`; `SandboxExecutionContracts.cs:118,127` checks `LocalApplicationData\...\docker.exe` and asserts Docker context `"desktop-linux"`.

### B2 — Full Parity Inventory (Windows → Linux)

| Capability | Windows implementation site | Linux equivalent | Disposition | Est. size (files / LOC) |
|---|---|---|---|---|
| **Core domain, M4 contracts, providers, thread/reading stores** | `src/Core/**`, `src/Providers/**`, `src/Infrastructure/**` (excl. 5 seams) | Same `.NET 9` assemblies (`net9.0`) | **Reused as-is** | 78 files / ~15,000 LOC (0 changes) |
| **WebView2-hosted M4 Review Inbox UI** | `integrations/t3/desktop-ui/**` (48 assets, 8,390 LOC) hosted by WebView2 | Same 48 files hosted by Electron `BrowserWindow` + 30-LOC `preload.cjs` implementing `window.chrome.webview` | **Reused as-is** | 0 UI files changed (+1 preload / ~40 LOC) |
| **M4Bridge protocol translator** | `src/Desktop/M4/Host/M4Bridge.cs` (449 LOC, only 2 lines touch `CoreWebView2`) | Extract to `net9.0` `src/M4Bridge/` + thin loopback WS/IPC `src/LinuxHost/` | **Needs an adapter** | 4 files / ~450 LOC |
| **Named-pipe coordinator IPC** | `FixtureServer.cs:112`, `FixtureClient.cs:29`, `ReadinessDoctor.cs:55` (`System.IO.Pipes`, `CurrentUserOnly`) | Same `.NET 9` `System.IO.Pipes` (Unix domain sockets w/ `SO_PEERCRED`) + fix 108-byte pipe-name overflow (`fh-<16hex>`) | **Needs an adapter** | 2 files / ~30 LOC |
| **Desktop shell & window management** | `src/Desktop/Program.cs` (198L), `M4DesktopWindow.cs` (533L), `M4NativeTheme.cs` (89L), `ThemePalette.cs` (62L), `dwmapi.dll` dark titlebar | Thin Electron shell (`src/Desktop.Linux/main.mjs`, `BrowserWindow`, `nativeTheme`, CLI switches, XDG profile path) | **Must be rewritten** | 5 files / ~400 LOC |
| **System tray icon & hide-to-tray** | `M4DesktopWindow.cs:124-200` (`WinForms.NotifyIcon`: Open, Stop assistance, Exit; close hides window, Coordinator lives) | Electron `Tray` (StatusNotifierItem / `libayatana-appindicator3` — already installed on Ubuntu 26.04) + `close` hide intercept | **Must be rewritten** | 1 file / ~110 LOC |
| **8 retained M3 utility views/panels** | `PlanningWindow` (220L), `UsageWindow` (358L), `M4SessionHistoryWindow` (147L) + `WorkspaceTimeline` (212L), `ChangesPanel` (201L), `ReadinessPanel` (103L), `ProjectModelsWindow` (218L), `SwitchModelWindow` (163L), `AssistanceWindow` (183L) | Shared HTML/CSS drawers inside `integrations/t3/desktop-ui/js/utilities/` over typed `M4Bridge` commands (benefits Windows too, closing `AF-15`) | **Must be rewritten** | 11 files / ~1,250 LOC |
| **File dialogs** | `PlanningWindow.cs:176` (`Microsoft.Win32.OpenFileDialog` for `.md`/`.markdown` skills — sole file dialog in app) | Electron `dialog.showOpenDialog` (XDG Desktop Portal) via scoped preload IPC + HTML `<input type="file">` fallback | **Needs an adapter** | 1 IPC handler / ~35 LOC |
| **Desktop notifications** | **None in `src/Desktop`** (only DOM toasts in `main.js:235` + Android notification policy in `Core`/`android`) | Same DOM toasts as-is; Electron `Notification` (`libnotify` / `org.freedesktop.Notifications`) ready when M4 desktop push is added | **Reused as-is** (native push N/A on Windows today) | 0 LOC for v1 parity |
| **Single-instance behavior** | Coordinator: `coordinator.lock` (`FileShare.None`, works via `flock` on Linux). Desktop: none (only migration `Mutex` at `M4DesktopWindow.cs:425`) | Coordinator `coordinator.lock` as-is + Electron `app.requestSingleInstanceLock()` (restores hidden window on second launch; improves on Windows) | **Needs an adapter** | ~25 LOC in `main.mjs` |
| **Clipboard** | Standard WPF/WebView2 clipboard (zero custom code) | Standard Chromium/Electron clipboard (X11 + Wayland) | **Reused as-is** | 0 LOC |
| **DPI / scaling & high contrast** | WebView2 + `SystemParameters.HighContrast` + CSS `forced-colors` (`U1`) | Chromium/Electron HiDPI (X11/Wayland fractional scaling) + `nativeTheme.shouldUseHighContrastColors` + CSS `forced-colors` | **Reused as-is** (small theme sync) | ~20 LOC |
| **Accessibility (UIA → AT-SPI2)** | WebView2 UIA + `AutomationProperties` on WPF + `integrations/t3/accessibility/web/` | Chromium AT-SPI2 (`--force-renderer-accessibility`) + existing `accessibility/web/` (unified tree once M3 dialogs move to web drawers) | **Reused as-is** (flag + verification) | ~15 LOC |
| **Provider credentials** | `WindowsCredential.cs` (`advapi32.dll`), `FixtureServer.cs:50`, `ProviderProbe.cs:10,43` | `ICredentialStore` → Linux `secret-tool` (Secret Service D-Bus) + `0600` XDG config fallback | **Must be rewritten** | 4 files / ~180 LOC |
| **Process supervision** | `SupervisedProcess.cs` (cross-platform), `OwnedProcessTracker.cs` (cross-platform), `CoordinatorProcessLifetime.cs` (`kernel32.dll` Job Object) | Keep `SupervisedProcess` & `OwnedProcessTracker`; add Linux `PR_SET_PDEATHSIG` + `SIGTERM`/`SIGINT` process-group teardown | **Needs an adapter** | 1 file / ~90 LOC |
| **Path / case / `.exe` / EOL / redaction** | `ProjectExecutionWorkflow.cs:346,627`, `Runs.cs:269`, `AssistanceScopePolicy.cs:9`, `WorktreeChanges.cs:32`, `DesktopActivityProtocol.cs:52`, etc. | `PathComparison.Host` (`Ordinal` on Linux), Windows-guard `.exe` + Unix `+x` check, POSIX path redaction | **Needs an adapter** | 10 files / ~140 LOC |
| **Auto-start (Sign-in)** | `eng/start-package.ps1:7-37` (`WScript.Shell` COM `.lnk` in Startup folder) + `Program.cs:96-181` (`--start-coordinator`) | `eng/start-linux-package.sh --sign-in enable\|disable\|status` managing `~/.config/autostart/frankenstein-harness-coordinator.desktop` | **Must be rewritten** | 2 files / ~120 LOC |
| **Installer & portable package** | `eng/package.ps1`, `eng/package-linux.sh` (cross-builds Windows ZIP!), `eng/package/package.py` | Extend `package.py` (`create-linux`/`verify-linux`) + `eng/package-linux-app.sh` producing deterministic `.tar.gz` + `.AppImage` + `.deb` | **Needs an adapter** | 4 files / ~380 LOC |
| **CI & package smoke** | `.github/workflows/ci.yml` (`linux` runs `verify-all.sh`; `windows-package-smoke` runs `package.ps1`) | Add `linux-package-smoke` job (`xvfb-run` + `eng/test-linux-package.sh`) + wire `check-demo.sh` into `verify-all.sh` | **Needs an adapter** | 2 files / ~120 LOC |

### B3 — Stack Decision

| Criterion | **1. Thin Electron Shell + `.NET 9` `M4Bridge`/Coordinator (RECOMMENDED)** | **2. Thin WebKitGTK Shell (Photino.NET / Tauri)** | **3. Avalonia (.NET 9)** | **4. Uno Platform (.NET 9)** | **5. .NET MAUI** | **6. Blazor Hybrid** |
|---|---|---|---|---|---|---|
| **Reuse of existing `desktop-ui` (8,390 LOC)** | **100%** (same Blink/V8 engine as WebView2 & headless Chromium tests; zero UI edits) | **High**, but WebKitGTK diverges from Blink on CSS `forced-colors` and CDP tests | **Poor** (no free first-party Linux WebView; AXAML rewrite discards 8,390 LOC + 20 browser tests) | **Poor** (weak Linux WebView story; forces UI rewrite) | **Disqualified** (no official Linux desktop target) | **Poor** (no official Linux BlazorWebView; community Photino.Blazor still uses WebKitGTK + Razor wrapper) |
| **928 contract checks survive unchanged?** | **Yes — 928/928 untouched** (`.NET 9` backend unchanged) | **Yes — 928/928 untouched** | **Yes — 928/928 untouched** | **Yes — 928/928 untouched** | **N/A** | **Yes** |
| **Accessibility parity (UIA → AT-SPI2)** | **Best** — Chromium exposes full ARIA/DOM directly to AT-SPI2 + matches U1 web a11y + `forced-colors` + 200% zoom | **Partial** — WebKitGTK `aria-live` polite queues & `forced-colors` lag Chromium | **Split** — AT-SPI2 works for AXAML, not unified with embedded web UI | **Weak** — Skia Linux AT-SPI2 lags GTK/Chromium | **N/A** | **Partial** (WebKitGTK) |
| **Packaging & installer story** | **Deterministic `.tar.gz` + `.AppImage` + `.deb`**; bundles Chromium (zero distro WebKit ABI drift); trade-off: **~100–130 MB** archive | Small (~20 MB), **fragile** runtime dep on system `libwebkit2gtk-4.1` (absent on this Ubuntu 26.04 host; distro/NVIDIA EGL bugs) | Clean ~45 MB self-contained binary, *if* no embedded Chromium | Complex Skia/GTK deps | **N/A** | Same WebKitGTK fragility |
| **Headless CI on this Linux host** | **Slice 1 runs today with 0 installs** (Node 26 + Chromium present); Electron smoke needs only `xvfb-run` in CI | **Blocked on host** (no `libwebkit2gtk`, no `cargo`/`rustc`, no `pkg-config`, no `Xvfb`) | Headless AXAML unit tests work, not hosted webview | Needs `Xvfb` | **N/A** | Blocked (WebKitGTK + Xvfb) |
| **Review-inbox interaction model** | **Exact match** — `desktop-ui` IS the inbox; built-in `Tray`, `BrowserWindow` hide-on-close, XDG Portal `dialog`, `nativeTheme`, `Notification`, single-instance | Photino lacks built-in `Tray`; Tauri adds Rust toolchain | Has `TrayIcon` & dialogs, lacks built-in WebView | Lacks mature tray + WebView | **N/A** | Lacks tray/autostart |

**Recommendation:** Choose a **thin Electron presentation shell (`src/Desktop.Linux/`) paired with an extracted platform-neutral `.NET 9` `M4Bridge` and the existing `.NET 9` `Coordinator`**.

- **Why it wins:** It preserves 100% of the `.NET 9` backend and all 928 contract checks, reuses 100% of `integrations/t3/desktop-ui` (48 files, 8,390 LOC) on the **exact same Blink rendering and accessibility engine** as Windows WebView2 and the existing 20 browser tests, eliminates WebKitGTK distro breakage, ships Linux tray/portal/autostart/single-instance parity out of the box, aligns with upstream T3 Code (TypeScript/Electron), and lets the 8 retained M3 utility views move into shared web drawers that also eliminate Windows' split-brain WPF chrome (`AF-15`).
- **Honest scope / governance note:** Full parity **is achievable in this scope**, with two explicit acknowledgements:
  1. `AGENTS.md` currently states *"Use .NET 9 for the coordinator and desktop host"*. Adopting Electron as the thin Linux window shell requires a recorded `docs/BUILD-DECISIONS.md` amendment clarifying that `.NET 9` remains the Coordinator and `M4Bridge` host while Electron is the thin Linux Chromium/tray shell.
  2. The Linux package footprint will be ~100–130 MB (bundled Chromium), unlike Windows' ~5 MB portable ZIP that relies on OS-preinstalled Edge WebView2.
- **What evidence would overturn this decision:**
  1. A hard product requirement capping the Linux download under **25 MB** or idle desktop RAM under **80 MB** (which would force Photino.NET + `libwebkit2gtk-4.1` and accepting `forced-colors`/AT-SPI2 divergence plus manual `libayatana-appindicator3` P/Invoke).
  2. A hard policy forbidding Node/Electron in the Linux desktop package even for the thin window wrapper (which would force **Avalonia + CefGlue/Chromium**, trading a higher C# native-binding maintenance burden for a single-language binary).

### B4 — Linux v1 Acceptance Rows ("Done" Means Observable Behavior)

| ID | Observable Linux v1 behavior | Verification command (runnable on Linux CI / this host) | Host status today |
|---|---|---|---|
| **LNX-01** | All 928 cross-platform `.NET 9` contracts + 20 browser UI + 37 a11y checks stay green after Linux changes | `PATH="$HOME/.dotnet:$PATH" C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome C1_BROWSER_NO_SANDBOX=1 bash eng/verify-all.sh` | Runnable today (passes at `c6eb32f`) |
| **LNX-02** | Unmodified `desktop-ui` completes `create → send → stream → Needs attention → settle → reload → undo` against real `.NET 9` `Coordinator` over Linux Unix socket | `PATH="$HOME/.dotnet:$PATH" C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome C1_BROWSER_NO_SANDBOX=1 node --test tests/m4/linux-host/linux-bridge-journey.test.mjs` | Runnable today once `LX-01` lands |
| **LNX-03** | Linux-safe pipe name (`fh-<16hex>`) binds and serves concurrent clients under `/tmp/CoreFxPipe_*` without `AF_UNIX path too long` | `PATH="$HOME/.dotnet:$PATH" dotnet test tests/ContractTests --filter "FullyQualifiedName~LinuxParity"` | Runnable today once `LX-01`/`LX-02` land |
| **LNX-04** | Provider credential store resolves secrets on Linux via `ICredentialStore` (`secret-tool` / `0600` file) and rejects `0644` permissions; `ProviderProbe` no longer throws `PlatformNotSupportedException` | `PATH="$HOME/.dotnet:$PATH" dotnet test tests/ContractTests --filter "FullyQualifiedName~LinuxCredential"` | Runnable today once `LX-02` lands |
| **LNX-05** | `/execute-plan` accepts an executable Linux binary (`+x`), rejects non-executable files, and case-sensitive path confinement rejects mismatched-case sibling directories | `PATH="$HOME/.dotnet:$PATH" dotnet test tests/ContractTests --filter "FullyQualifiedName~LinuxExecutionAndPath"` | Runnable today once `LX-02` lands |
| **LNX-06** | Killing `Coordinator` (`SIGKILL` / `SIGTERM`) terminates its managed child processes cleanly on Linux | `PATH="$HOME/.dotnet:$PATH" dotnet test tests/ContractTests --filter "FullyQualifiedName~LinuxProcessLifetime"` | Runnable today once `LX-02` lands |
| **LNX-07** | Electron shell parses all CLI switches (exiting `2` on `--m4-host`), completes `--window-smoke` handshake, and enforces single-instance lock | `xvfb-run -a bash eng/start-linux-package.sh --state-dir "$(mktemp -d)" --window-smoke` | Needs `xvfb-run` (CI `ubuntu-latest` or host `apt install xvfb`) |
| **LNX-08** | Closing window hides to tray while `Coordinator` keeps responding to `/status`; tray `Exit Harness` exits desktop only; `Stop browser assistance` dispatches `/assist stop` | `xvfb-run -a node --test src/Desktop.Linux/tests/tray-lifecycle.test.mjs` | Needs `xvfb-run` (headless); visual icon `PENDING-DESKTOP-SESSION` |
| **LNX-09** | All 8 retained M3 utility drawers (`Planning`, `Usage`, `Sessions`, `Changes`, `Readiness`, `Project/App models`, `Switch model`, `Assistance`) round-trip against real `Coordinator` in Light & Dark themes and 420 px width | `PATH="$HOME/.dotnet:$PATH" C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome C1_BROWSER_NO_SANDBOX=1 node --test integrations/t3/desktop-ui/tests/utility-drawers.test.mjs` | Runnable today once `LX-04` lands |
| **LNX-10** | `start-harness.sh --sign-in enable/status/disable` manages `~/.config/autostart/frankenstein-harness-coordinator.desktop` and refuses foreign overwrite | `bash eng/test-linux-package.sh --autostart-only` | Runnable today once `LX-03`/`LX-05` land |
| **LNX-11** | Relocated `FrankensteinHarness-<ver>-linux-x64.tar.gz` extracted to `/tmp` passes SHA-256 manifest, UI closure, deterministic rebuild, and smoke handshake | `PATH="$HOME/.dotnet:$PATH" bash eng/package-linux-app.sh --allow-dirty --evidence-dir /tmp/lx05 && bash eng/test-linux-package.sh --archive /tmp/lx05/FrankensteinHarness-*.tar.gz` | Runnable on CI (`xvfb-run`); coordinator+bridge smoke runnable today |
| **LNX-12** | Real desktop session check: GNOME/KDE tray icon visibility, XDG Portal file picker, Wayland fractional HiDPI, GNOME High Contrast toggle, Orca AT-SPI2 screen-reader announcements, GNOME Keyring unlock | Manual desktop session checklist on Ubuntu 24.04/26.04 GNOME & KDE Plasma | **`PENDING-DESKTOP-SESSION` / `PENDING-DEVICE`** |

**Explicitly remaining `PENDING-DEVICE` / `PENDING-DESKTOP-SESSION` after automated Linux CI:**
- Physical/logged-in Linux desktop visual tray rendering (GNOME AppIndicator extension vs KDE Plasma SNI), XDG Portal native file chooser UI, Wayland fractional scaling sharpness (125%/150%/200%), live GNOME Keyring/KWallet unlock dialog, and Orca AT-SPI2 live-region speech cadence (`LNX-12`).
- Physical Android phone cellular cross-device review with a Linux host (`M4-12`, `M4-15`, `M4-20` — requires phone + deployed relay/FCM).
- Live third-party harness sign-in tests (`Claude` OAuth, `ZCode` account, `Kimi` controller surface — account-blocked identically to Windows).

### B5 — Sliced Port Plan Index

Six self-contained worker plans live in [`docs/audit/neon-plans/`](neon-plans/):

| Plan ID | File | Observable outcome | Size (files / LOC) | Depends on |
|---|---|---|---|---|
| `PL-01` | [`PL-01-presentation-and-demo-gate.md`](neon-plans/PL-01-presentation-and-demo-gate.md) | Fix R1–R4, capability ledger, `W2.md` receipt drift, harden `check-demo.sh` & wire into CI | 6 files / ~300 LOC | None |
| `LX-01` | [`LX-01-headless-linux-bridge-journey.md`](neon-plans/LX-01-headless-linux-bridge-journey.md) | Extract `.NET 9` `M4Bridge` + `LinuxHost` loopback bridge; drive 1 full real-Coordinator journey headlessly in Chromium (cheapest premise test) | 6–8 files / ~480 LOC | None |
| `LX-02` | [`LX-02-coordinator-linux-seams.md`](neon-plans/LX-02-coordinator-linux-seams.md) | Fix 5 non-Desktop Linux seams (`ICredentialStore`, `.exe` guard, `PR_SET_PDEATHSIG`, `PathComparison.Host`, POSIX redaction, CSV contracts) | 14–16 files / ~540 LOC | None (best after `LX-01`) |
| `LX-03` | [`LX-03-linux-electron-shell-and-tray.md`](neon-plans/LX-03-linux-electron-shell-and-tray.md) | Thin Electron Linux shell + `preload.cjs` + StatusNotifierItem tray + close-to-tray + XDG file picker + single-instance + autostart | 10–12 files / ~750 LOC | `LX-01` |
| `LX-04` | [`LX-04-shared-utility-drawers-parity.md`](neon-plans/LX-04-shared-utility-drawers-parity.md) | Port all 8 retained M3 WPF utility dialogs into shared accessible web drawers in `desktop-ui` over typed `M4Bridge` ops | 10–14 files / ~1,250 LOC | `LX-01`, `LX-03` |
| `LX-05` | [`LX-05-linux-packaging-and-ci-gate.md`](neon-plans/LX-05-linux-packaging-and-ci-gate.md) | Deterministic `linux-x64` `.tar.gz` / `.AppImage` / `.deb` packager, relocated package smoke, and GitHub Actions CI job | 6–8 files / ~480 LOC | `LX-01`–`LX-04` |

---

## Findings Table

| ID | Severity | Claim | Verdict | Evidence | Exact command re-run | Owner-visible consequence |
|---|---|---|---|---|---|---|
| `PL-01` | High | `W2.md` reports end-user effect in user units | **FAIL** | `docs/demo/W2.md:23-94` (0/86 end-user figures; 78/86 implementation units; chart `docs/demo/w2/af07-receipt-growth.png` plots JSON bytes) | `python3` line-by-line scan of `docs/demo/W2.md` | Owner sees builder telemetry (bytes, LOC, xUnit counts) instead of whether the app feels faster or does more |
| `PL-02` | High | `eng/check-demo.sh` enforces demo honesty and runs in CI | **FAIL** | `eng/check-demo.sh:39-65`; `eng/verify-all.sh:259-263` (omits `check-demo.sh`); `.github/workflows/ci.yml:35` | Vacuous `W99.md` test in `/tmp` → exit `0`; `bash eng/verify-all.sh` (absent from `suites=`) | Empty/reversed/uncited demo cards pass locally and CI never runs the demo guard at all |
| `PL-03` | High | `W2.md` records business case achieved and quotes `PRODUCT.md` | **FAIL** | `docs/demo/W2.md:8` (no new surface), 0 quotes from `PRODUCT.md` (violates `docs/demo/README.md:41-42`); no capability ledger in `docs/PRODUCT.md` | Read `docs/demo/W2.md`, `docs/PRODUCT.md`, `docs/demo/README.md` | Owner cannot track cumulative product capabilities across waves or tell remediation from product progress |
| `PL-04` | High | `W2.md` numbers come from and cite lane receipts accurately | **FAIL** | `docs/demo/W2.md:26` (`5,044→30` contradicts `af07.md:50` `26→30, 5,323→6,414`); `W2.md:55` (`11 leaked temp dirs` absent from `af16.md`); 0 receipt links | Read `docs/evidence/milestone-4/COORDINATOR/wave2/af{07,16,21,23}.md` + `git ls-tree 0cfaf88 src/Infrastructure/FixtureJournal/` | Wave 2 claims credit for a prior wave's refactor and cites figures untraceable to the lane receipt |
| `PL-05` | Medium | `docs/PRODUCT.md` accurately states what blocks non-demoable features | **FAIL** | `docs/PRODUCT.md:48-49` (`"not more code"`) vs `docs/AUDIT-FINDINGS.md:16,25` (`AF-01` partial, `AF-10` Android UI unwired) | Read `docs/PRODUCT.md:33-50` & `docs/AUDIT-FINDINGS.md:16,25` | Leads owner to believe buying hardware/accounts alone finishes M4 when Android & E2E code work remains |
| `PL-06` | Medium | `eng/check-demo.sh` accurately enforces the 200-word per-card budget | **FAIL** | `eng/check-demo.sh:39,48` (Card 4 swallows lines `102-120` → 178 vs ~73 actual words; strips all table rows) | `python3` card word-count parser check on `docs/demo/W2.md` | Last card is penalized for the wave footer while any card can hide unlimited text in Markdown tables |
| `PL-07` | Low | `W2.md` uses consistent units and accurate rounding | **PARTIAL** | `W2.md:23` (`1.85 MB` vs `1,855,081 B` = `1.86 MB` in `af07.md:71`); mixes `MB`/`KB` and `MiB` across Cards 1, 3, 4 | Cross-check `docs/demo/W2.md` against `af07.md:71`, `af21.md:27`, `af23.md:61` | Minor numerical mistrust when checking demo pages against receipts |
| `PL-08` | Low | `eng/check-demo.sh` fallback Python discovery is clean | **PARTIAL** | `eng/check-demo.sh:10` (`elif command -v python - >/dev/null 2>&1`) | `bash eng/check-demo.sh` (used `python3` on this host) | Stray `-` operand in POSIX `command -v` fallback |
| `LX-01` | High | Non-Desktop logic is abstracted from Windows APIs | **PARTIAL** | 254/281 non-Desktop files (90.4%) untouched; `src/Desktop` is 4.9% of LOC; 928 contracts pass on Linux (`verify-linux.sh` exit `0`) | `PATH="$HOME/.dotnet:$PATH" bash eng/verify-linux.sh` + Python AST/regex codebase scan | Owner's premise is mostly right — full Linux parity does not require rewriting the engine, only fixing 6 bounded seams + a thin shell |
| `LX-02` | High | Provider credentials work on Linux | **FAIL** | `src/Infrastructure/WindowsCredential.cs:39,43` (`advapi32.dll`); `src/Coordinator/FixtureServer.cs:50`; `src/Coordinator/ProviderProbe.cs:10,43` | Code inspection + `grep` across `src/` | Live DeepSeek/Zai provider calls throw `IOException`/`PlatformNotSupportedException` on Linux |
| `LX-03` | High | `/execute-plan` runs native checks on Linux | **FAIL** | `src/Coordinator/ProjectExecutionWorkflow.cs:346` & `src/Infrastructure/FixtureJournal/Runs.cs:269` (unguarded `.exe` check; compare guarded `ProjectTextWorkflow.cs:45`) | Code inspection of `ProjectExecutionWorkflow.cs:345-349` & `Runs.cs:268-270` | Every native Linux verification command passed to `/execute-plan` is rejected |
| `LX-04` | High | Packaged coordinator pipe-naming scheme works on Linux | **FAIL** | `src/Desktop/Program.cs:110` & `eng/start-package.ps1:43` (`FrankensteinHarness.Fixture.<64-hex>` → `/tmp/CoreFxPipe_...` = 108 bytes + NUL = 109 > 108 `sun_path`) | `python3` `socket(AF_UNIX).bind("/tmp/CoreFxPipe_FrankensteinHarness.Fixture." + "A"*64)` → `OSError: AF_UNIX path too long` | Porting the Windows launcher's pipe-name hash verbatim crashes Coordinator startup on Linux |
| `LX-05` | Medium | Coordinator cleans up child processes on exit on Linux | **FAIL** | `src/Coordinator/CoordinatorProcessLifetime.cs:15,56-68` (`kernel32.dll` Job Object skipped via `if (!OperatingSystem.IsWindows()) return;`) | Read `src/Coordinator/CoordinatorProcessLifetime.cs` | Crashed/killed Linux Coordinator leaves adapter/helper child processes orphaned |
| `LX-06` | Medium | Security path confinement & workspace matching respect Linux case sensitivity | **FAIL** | `src/Coordinator/AssistanceScopePolicy.cs:9`, `ProjectExecutionWorkflow.cs:627`, `WorktreeChanges.cs:32`, `ModelProfiles.cs:40,130,143`, `Usage.cs:97`, `CsvCodingFixture.cs:45,281,377,607`, `ProjectTextWorkflow.cs:117` | Python `OrdinalIgnoreCase` audit across `src/` | Case-insensitive prefix checks weaken transfer/workspace boundaries and can conflate distinct Linux directories |
| `LX-07` | Medium | Existing `desktop-ui` can run on Linux without rewrite | **PASS** | `integrations/t3/desktop-ui/` (48 files, 8,390 LOC) has zero Windows runtime APIs; sole host coupling is `js/main.js:184` (`window.chrome?.webview`); 20 browser tests pass on Linux | `PATH="$HOME/.dotnet:$PATH" C1_BROWSER_PATH=.../chrome C1_BROWSER_NO_SANDBOX=1 bash eng/verify-all.sh` (`20/20` browser tests PASS) | Review inbox UI is 100% reusable on Linux inside a thin Electron shell |
| `LX-08` | Medium | Playback log redaction strips Linux host paths | **FAIL** | `src/Core/DesktopActivityProtocol.cs:52` redacts `[A-Za-z]:\\[^\s"']+` only | Read `src/Core/DesktopActivityProtocol.cs:46-54` | Redacted playback artifacts on Linux can leak `/home/<user>/...` filesystem paths |
| `LX-09` | Low | `eng/package-linux.sh` produces a Linux desktop package | **NOT APPLICABLE** (Windows cross-packager) | `eng/package-linux.sh:2,84-115` publishes `-r win-x64` (`FrankensteinHarness-<ver>-windows.zip`); no Linux app packager exists yet | Read `eng/package-linux.sh` & `eng/package/package.py` | Linux has no portable `.tar.gz`/AppImage/`.deb` build or CI smoke today (addressed by `LX-05`) |

---

## Claims Not Proven

| Item | Label | Reason not executed on this host | Command that would prove it |
|---|---|---|---|
| Windows WPF packaged desktop startup, WebView2 rendering, dark titlebar (`dwmapi.dll`), tray icon, WinForms/WPF dialogs, keyboard & OS High Contrast (`M4-05`, `M4-12`) | `PENDING-WINDOWS` | Host is Ubuntu 26.04 Linux; `Desktop.csproj` compiles via `EnableWindowsTargeting` only | `./eng/verify.ps1 -Scope All` and `./eng/package.ps1 -Evidence artifacts/pkg` on Windows |
| Windows `csv-project` contract suite (≥220 checks), `WindowsCredential` (`advapi32.dll`), Win32 Job Object (`kernel32.dll`), and `FixtureServer` 4-instance Windows named-pipe kernel semantics | `PENDING-WINDOWS` | `[WindowsOnlyFact]` skips on Linux (`tests/ContractTests/CsvProjectAssertionTests.cs:78`) | `dotnet test tests/ContractTests --filter Category=WindowsOnly` on Windows |
| GitHub Actions `windows-package-smoke` workflow | `PENDING-WINDOWS` | No Windows runner executed in this read-only audit | Trigger `.github/workflows/ci.yml` on GitHub Actions `windows-latest` |
| Linux Electron GUI launch, tray icon visibility, Wayland HiDPI, XDG Portal file chooser, GNOME Keyring interactive unlock, Orca AT-SPI2 screen-reader announcements | `PENDING-DESKTOP-SESSION` | Host has no `DISPLAY`, no `WAYLAND_DISPLAY`, no `Xvfb`, and `src/Desktop.Linux/` is not built yet | `xvfb-run -a bash eng/test-linux-package.sh` (CI) + live Ubuntu GNOME/KDE desktop session (`LNX-12`) |
| Physical Android phone cellular review journey, TalkBack, 200% font, FCM push, and uncoached walkthrough (`M4-12`, `M4-15`–`M4-20`) | `PENDING-DEVICE` | No physical Android phone or deployed identity/relay/FCM service available | Install same-revision signed APK on physical phone and execute `MILESTONE-4.md:64` cellular journey |

---

## Regressions Found

- **Zero regressions** in existing Linux verification gates at `c6eb32f`:
  - `bash eng/verify-linux.sh` → exit `0` (`default:252 m4-contracts:503 m4-threads:58 m4-reading:37 m4-environments:78`, 0 build warnings/errors, 48 desktop UI assets, `audit-package-drift`, `audit-desktop-package`, `check-demo` PASS).
  - `PATH="$HOME/.dotnet:$PATH" C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome C1_BROWSER_NO_SANDBOX=1 bash eng/verify-all.sh` → exit `0` (all 23 suites PASS, `pending=none`, 53.9 s).
- **Three newly reproduced latent defects** documented in Findings above:
  1. **Vacuous card passes `eng/check-demo.sh` (`PL-02`):** Copy `eng/check-demo.sh` to `/tmp/t/eng/`, write `W99.md` with `### Card 1` + `**Still not true.** **Delta.** **See it.** **Why.**` + a Markdown link to a 1-byte `w99/fake.txt` file → `bash /tmp/t/eng/check-demo.sh` exits `0`.
  2. **Card 4 word-count spillover (`PL-06`):** `re.split(r"(?m)^### Card ", text)[1:]` in `eng/check-demo.sh:39` counts `W2.md` Card 4 (~73 words) as `178` words by absorbing lines `102-120`.
  3. **Linux `AF_UNIX` 108-byte pipe-name overflow (`LX-04`):** `python3 -c 'import socket; s=socket.socket(socket.AF_UNIX); s.bind("/tmp/CoreFxPipe_FrankensteinHarness.Fixture."+"A"*64)'` → `OSError: AF_UNIX path too long`.

---

## The Demo Mechanism Applied to Itself

### Card 1 · Neon Audit — presentation gaps exposed and full Linux port sliced

**Why.** You need to know in one minute whether a wave moved the product for users, and whether full Linux parity can reuse the existing architecture or requires a rewrite.

**See it.**

| Question | Verdict | Measured basis at `c6eb32f` |
|---|---|---|
| `W2.md` user-unit metrics | FAIL | `0 / 86` figures in end-user units (`78 / 86` implementation) |
| `eng/check-demo.sh` honesty | FAIL | Vacuous reversed empty card exits `0`; absent from CI (`verify-all.sh`) |
| Non-Desktop logic abstracted? | PARTIAL | `254 / 281` non-Desktop files (90.4%) clean; `src/Desktop` is `4.9%` of LOC; 6 seams found |
| Executable port plan ready? | PASS | 6 worker-ready plans (`PL-01`, `LX-01`–`LX-05`), Slice 1 runnable today with 0 installs |

**Delta.** User impact: **not measured** (audit only — zero code shipped). Replaced unverified assumptions with `file:line` verdicts across 295 files (64,392 LOC), live-reproduced 3 latent defects (vacuous demo pass, Card 4 spillover, 108-byte Linux `AF_UNIX` pipe crash), verified `verify-linux.sh` (928 checks) and `verify-all.sh` (23 suites) at `c6eb32f`, and delivered 6 sliced plans (~3,800 LOC total to parity).

**Still not true.** No Linux shell or presentation fix is implemented yet; Windows WPF runtime (`PENDING-WINDOWS`), physical Android cellular (`PENDING-DEVICE`), and live Linux desktop tray/Orca sessions (`PENDING-DESKTOP-SESSION`) remain unproven.
