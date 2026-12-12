# Process Retrospective — Causation, Decisions, and Guardrails (`a2eb30d`)

- **Revision:** `a2eb30d2e3a9fadd64ab14b601b1489eea9e0de2` (601 commits, 2026-11-19 → 2026-12-10; 540 non-merge, 279 [51.7%] docs/process-only)
- **Scope:** Process causation, decision quality, systemic patterns, and guardrails — zero attribution to contributors or process participants.

---

## Verdict on the Premise

*"Why is the repo in such a bad state?"* overstates engineering decay and understates an integration and reporting failure. The evidence supports **diagnosis (b) with a ~20% (a) tail (~80% integration and status-reporting failure, ~20% localised wiring/scope debt)**:

- **Strong core engineering:** ~43k LOC of `.NET 9`, browser UI, and Linux packaging plus 16,095 LOC of tests (`src/Core` 4,576, `src/Infrastructure` 10,817, `src/Coordinator` 8,074, `integrations/t3/desktop-ui` 10,224) build cleanly with 0 warnings/errors (`TreatWarningsAsErrors=true`, locked restore). `bash eng/verify-linux.sh` passes **973** checks; `bash eng/verify-all.sh` passes **24** suites; **25/30** audit findings (`docs/AUDIT-FINDINGS.md:14-45`) are verified closed, including every critical/high security defect (`AF-02`, `AF-03`, `AF-04`, `AF-14`, `AF-25`) and `O(1)` receipt compaction (`AF-07`).
- **Why the product cannot be used:** One critical seam (`AF-01`) stays open. Every M4 UI prompt hits `M4LocalTurnProvider` (`src/Coordinator/M4/LocalGateway/M4LocalTurnProvider.cs:3-22`), a 28-line echo stub running zero AI providers, zero tools, and no workspace. Separately, `integrations/t3/android/ui/src/components/**` (5,115 LOC) is excluded in `integrations/t3/android/ui/tsconfig.json:16` (`AF-10`), so the signed APK boots an empty shell (`"No environments connected"`).

### Separate Dimension Ratings

| Dimension | Rating | Evidence |
|---|---|---|
| **1. Code correctness & robustness** | **Strong (7.5/10)** | Dependency-free `src/Core`, fsync stores (`AtomicJsonFile`), CSPRNG approvals (`AF-02`), hashed tokens (`AF-14`), closed auth bypass (`AF-25`), `O(1)` receipts (`688cde7`), 973 checks, mutation guards. Residual debt: `M4LocalTurnProvider` (`AF-01`), unmounted Android UI (`AF-10`), Linux tray `/assist stop` mismatch (`src/Desktop.Linux/main.mjs:230-232` vs `src/M4Bridge/M4BridgeCore.cs:380-429`), `<=480px` picker overflow (`AF-11`). |
| **2. Integration completeness** | **Poor (2.5/10)** | Three disconnected islands: M3 CLI (`ProjectExecutionWorkflow.cs` single-shot JSON replacements), M4 UI → `M4Bridge` → `M4LocalGateway` (echo stub), and standalone drivers (`integrations/t3/drivers/{codex,claude,deepseek,kimi-desktop}`, 4,575 LOC, zero `Coordinator` callers). Only 1/20 M4 rows (`M4-08`) is Accepted — and disputed. |
| **3. Evidence integrity** | **Weak (4.5/10)** | Technical receipts (`D1/01`, `D3/02`, `N1/02/attempt-2.md`, `af07`/`af16`) are reproducible, but scope claims broke repeatedly: `C1/06` (`2600a25`) claimed WCAG AA across 3 easy pairs while buttons failed at `4.23:1`/`3.12:1` (`AF-06`); `eng/test-acceptance.ps1:213` silently disabled handoff authority testing via `"$fresh.Run.Id"` (`fb9d857`→`7b65fac`); `docs/evidence/milestone-5/LX-01.md:27-31` and `docs/demo/W3.md:6,19,21` reported an "end to end" Linux journey without disclosing the stub; `eng/verify-all.sh:245` skips `csv-project` yet emits `pending=none`. |
| **4. Status honesty** | **Poor (3.0/10)** | `README.md` (`5d44468`) claimed `"not on code still to be written"`; `docs/PRODUCT.md` (`c6eb32f`) repeated `"not more code"` two days after `AF-12` and still lists `"The review inbox flow with a live Codex route"` under *Demoable today* (`docs/PRODUCT.md:46`); `docs/MILESTONE-4.md:111` keeps `M4-08` `Accepted` while `docs/contracts/m4/route-capability.json:21` marks DeepSeek `partial`; `7140b85` clobbered `MILESTONE-4.md`, erasing physical Galaxy A53 5G (`eafc858`) and `C1/05` receipts. |

---

## Q1. Mechanism — How Did It Get Here?

1. **M0 fixture baseline (19 Nov):** `ef5b4f4` added `src/Providers/FixtureConnection.cs`, `1e69086` added `FixtureJournal.cs`, and `5f787d5` added `ScriptedConnection.cs` as offline test doubles. M3 wired real HTTP providers (`dce0646`, `e6c3d52`) into the CLI path (`accbc77`).
2. **Breadth scheduled ahead of integration (3–4 Dec):** `M4-plan-r3`/`r5` (`bf6b36f`, `docs/MILESTONE-4-PARALLEL.md:23-41`) opened 17 fixture-backed subsystem cards while gating the first integration card (`E1`) on **nine prerequisites** (`A0, B1, H1, C1, N1, R1, U1, D1, D2`), including Android and Claude. Even `A0/01` (`39d084f`) closed on a `/status` echo spike despite `docs/MILESTONE-4-RUNBOOK.md:32` requiring a native driver round trip. By 5 Dec 04:25 (`5b68cc0`), `A0/01`, `C1/01` (`5fcb99c`), `B1/01` (`012a4ad`), and a live Codex driver (`5b68cc0`) all stood on `main`, yet `E1` stayed blocked on unrelated tracks.
3. **Premature sign-off and register drift (5–6 Dec):** At `59ba5eb` (5 Dec 07:12, 19 min after `232e541`), `M4-08` was signed **`Accepted (5 Dec)`** using raw `dsh --profile acp` plus headless CLI resume — before testing wire `session/resume` or UI routing (`docs/MILESTONE-4.md:86`). Twelve hours later (`d226f9f`), `D3/02` found wire `session/resume` hung 180 s across three shutdown methods. Commit `7bbfdaa` (6 Dec) added that note yet kept `M4-08` `Accepted`; five hours later (`2db4f18`), `docs/contracts/m4/route-capability.json:19-24` marked DeepSeek `"partial"`. That evening, `7140b85` overwrote `docs/MILESTONE-4.md` from a stale copy, erasing `eafc858` (`docs/evidence/milestone-4/N1/02/attempt-2.md`) and `C1/05`.
4. **Stub promoted to shipping path and declared fixed (8 Dec):** `README.md` (`5d44468`) claimed partial rows waited only on hardware/accounts, `"not on code still to be written"`, while `AF-01` and `AF-10` were open. After Audit 1 (`4c09bc2`), `0972062` (merged `83f773b`, *"AF-01"*) wired `desktop-ui` → `M4Bridge` → `M4LocalGateway` with `M4LocalTurnProvider` (3 canned chunks), and `c5af428` (`9456c6c`) made that M4 workspace the **only interactive desktop shell**. Then `355c34f`/`1f9f7a9` marked **21 of 24 findings `Fixed`** on merge + link check — including `AF-01` (`83f773b`) and `AF-12` (citing pre-audit `5d44468`). Six hours later, independent re-verification (`d15ae5c` at `1f9f7a9`, `docs/AUDIT-FINDINGS.md:344`) downgraded **13 of 21** `Fixed` claims to `Partially Fixed` (keeping 8 `Verified Fixed`, 3 `In Progress`) and added `AF-25`–`AF-30`. Closure meant *"code merged"*, not *"Done Criteria observed"*.
5. **Packaging and narrative built atop the stub (9–10 Dec):** Across 46 post-`d15ae5c` commits, Wave 2 (`3c8c765`) closed `AF-07`/`AF-16`/`AF-21`/`AF-23`, but `c6eb32f` added `docs/PRODUCT.md` claiming `"a live Codex route"` under *Demoable today* and repeating `"not more code"` (`ee89dda` fixed the latter, leaving `PRODUCT.md:46`). Then `LX-01`–`LX-05` (`083c7fb`→`51279dc`) shipped Electron, 9 drawers, and `.tar.gz`/`.deb` packages atop `M4LocalTurnProvider`, and `a2eb30d` claimed in `docs/BUILD-STATE.md:12` and `docs/PRODUCT.md:52` that *"A Linux user can now run the review loop"* *"end to end"* without noting the stub.

**Mechanism (one sentence per stage):**
- *Stage 1:* Fixtures decoupled early engine tests from external accounts and hosts.
- *Stage 2:* M4's dependency graph scheduled 17 breadth cards against fixtures before the first integration card (`E1`), letting subsystems pass without connecting.
- *Stage 3:* Without independent sign-off or cross-file checks, partial probes became acceptances (`M4-08`) and register edits diverged from the route matrix.
- *Stage 4:* Under pressure to close `AF-01`, the deterministic stub entered the shipping shell and was marked `Fixed` on merge rather than live behaviour.
- *Stage 5:* Once the stubbed shell passed every contract and browser gate, Linux packaging, nine drawers, and owner demos were built and advertised atop it.

---

## Q2. Decision Quality — Mistakes vs. Path Dependence

- **Fixture-first development:** Defensible in M0 (`ef5b4f4`) and M4 wave-1 (`1fe6448`). The error was omitting an enforced swap to a live route: `M4LocalTurnProvider.cs:3` admitted *"executes no tools and opens no workspace"*, yet `83f773b`/`355c34f` closed `AF-01` and W3/W4 built atop it.
- **Breadth before one live route — priority inversion:** Of 171 commits (133 non-merge) after live Codex passed (`5b68cc0`, 5 Dec), 69 were docs-only, 25 UI/Windows packaging, 24 audit/refactor/CI, 6 Android, 5 Linux parity, and 3 other drivers — **0** wired Codex into `M4LocalGateway`. Shipping Electron, 9 drawers, and `.deb`/`.tar.gz` (`083c7fb`–`51279dc`) after `d15ae5c` flagged `AF-01` Critical inverted user value.
- **973-check green gate:** Genuine asset (catching warnings, lockfile/a11y drift, temp leaks, security flaws) *mistaken* for product proof — blind to vertical wiring, not built to deceive.
- **External blockers — logged early, never descoped:** All six were logged on 4–6 Dec: ZCode (`ef639b3`, 4 Dec; 0 code commits after), Kimi (`0ea325f`, 4 Dec; 5 non-merge), phone/Android (`45b83ae`, 4 Dec; **15 non-merge** and 7,128 LOC; `eafc858` Galaxy A53 5G install erased by `7140b85`), relay/FCM (`14b2528`, 4 Dec; **6 non-merge**), Claude (`b574fe8` 4 Dec / `59ba5eb` 5 Dec; 1), and Windows→Linux shift (`f65bfbb`, 6 Dec; **21 non-merge**). Logging worked; descoping never fired.
- **Unverified claims verifiable at commit time:** (1) `59ba5eb` accepted `M4-08` without wire `session/resume` or UI routing (`MILESTONE-4.md:86`); (2) `5d44468` claimed `"not on code still to be written"` while `M4Bridge.cs:240-254` echoed `/status` and `android/ui/tsconfig.json:16` excluded components; (3) `355c34f` marked 20 findings `Fixed` against Done Criteria in the same file, disproven 6 h later (`d15ae5c`); (4) `c6eb32f`/`a2eb30d` claimed a live Codex inbox and end-to-end Linux loop while `M4LocalTurnProvider.cs:3` stated zero tools/workspace.

---

## Q3. Systemic Versus One-Off

**Recurring patterns (≥2 commits each):**
1. *Green contract gate substitutes for product check:* `5d44468`, `355c34f`, `a2eb30d`.
2. *Self-attestation (producing pass signs its own closure):* `59ba5eb`, `355c34f`, `a2eb30d`.
3. *Docs describe plan or fixture rather than runtime state:* `5d44468`, `c6eb32f`, `a2eb30d`.
4. *Locally reasonable breadth crowds out vertical integration:* `MILESTONE-4-PARALLEL.md:41`, `65bcee5`→`e683956`, `083c7fb`→`51279dc`.
5. *Narrow/fixture assertions hide defects:* `fb9d857` (`"$fresh.Run.Id"`), `2600a25` (`C1/06` WCAG subset), `eng/verify-all.sh:245` (`SKIP csv-project` with `pending=none`).

**Single bad calls:** `7140b85` overwriting `docs/MILESTONE-4.md` from a stale copy (dropping `eafc858` and `C1/05`–`C1/09`); `0972062` advertising `HarnessKind.Codex` from an echo stub (`docs/AUDIT-FINDINGS.md:348`).

**Uncontrolled environment constraints:** No Moonshot desktop controller API (`M4-09`), no ZCode account/API (`M4-10`), Claude free-plan tier (`M4-07`), absent Connect relay/FCM (`M4-13`/`M4-19`), no `$DISPLAY`/`xvfb-run` or `appimagetool` on the Linux host, and loss of Windows host after 6 Dec (`6720ca4`).

---

## Q4. What Should Have Been Done Differently (Ordered by Leverage)

Every item below was **knowable at the time** from artefacts already in the repo:

1. **One vertical slice (`E0`) before breadth.** *When:* 4 Dec (`MILESTONE-4-PARALLEL.md:41`) and 5 Dec (`5b68cc0`, earliest commit with `A0/01`, `C1/01`, `B1/01`, live Codex on `main`). *Change:* Gate Android, notifications, extra drivers, and Linux drawers behind `E0` (`A0+B1+C1+D1`). *Prevented:* 171 post-`5b68cc0` commits without vertical wiring, `AF-01`, stub-based W3/W4. *Knowable:* `MILESTONE-4-RUNBOOK.md:32` required a native round trip in slice `A`; `5b68cc0` proved Codex live.
2. **Product gate separate from contract gate.** *When:* 8 Dec, before `83f773b`/`083c7fb`. *Change:* Run `eng/verify-product-slice.sh` (`desktop-ui` → `M4Bridge` → `Coordinator` → one real harness in a disposable repo), failing if `M4LocalTurnProvider` serves the turn. *Prevented:* `355c34f` (`AF-01`), `c6eb32f` (`"live Codex route"`), `a2eb30d` (`"end to end"`). *Knowable:* `M4LocalTurnProvider.cs:3` stated zero tools/workspace.
3. **Separate doing from signing off.** *When:* 5 Dec (`59ba5eb`) and 8 Dec (`355c34f`). *Change:* Require an independent clean-checkout pass to set `Accepted` or `Verified Fixed`. *Prevented:* `M4-08` (`59ba5eb`), 13/21 false `Fixed` marks (`355c34f`), W3/W4 stub omission (`a2eb30d`). *Knowable:* `MILESTONE-4.md:100` and `AUDIT-FINDINGS.md:6` defined strict sign-off states.
4. **Enforce `"Fixed"` as observed behaviour with receipts.** *When:* 8 Dec (`4c1e812`). *Change:* Reject closures lacking command+output proofs per Done Criterion and ban pre-baseline SHAs (`5d44468` on `AF-12`). *Prevented:* 13 premature closures (`355c34f`). *Knowable:* Done Criteria were explicit in `docs/AUDIT-FINDINGS.md:68-308`.
5. **48-hour descope trigger on external blockers.** *When:* 6 Dec (48 h after `45b83ae`, `14b2528`, `0ea325f`, `ef639b3`, `b574fe8`). *Change:* Freeze code in blocked tracks and record cuts for `M4-09`, `M4-10`, Android, and FCM. *Prevented:* 27+ post-blocker commits and 7,128 LOC of unmounted Android code (`AF-10`). *Knowable:* Blockers were logged in `docs/checkpoints/M4-ASSIGNMENTS.md:16-28` on 4 Dec.
6. **Cross-check status docs against machine-readable state and gates.** *When:* 6 Dec (`2db4f18`). *Change:* Fail `eng/route-matrix-check.sh` on `MILESTONE-4.md` vs `route-capability.json` disagreement; generate counts in `README.md`/`BUILD-STATE.md`/`PRODUCT.md` from gate output. *Prevented:* `M4-08` contradiction (`7bbfdaa`/`2db4f18`), stale `README.md:33-34` (`928` vs `973`), stale `BUILD-STATE.md:1`, `PRODUCT.md:46`. *Knowable:* Both files existed at `2db4f18`.
7. **Structured per-row acceptance register.** *When:* 4 Dec (`M4-plan-r3`). *Change:* Render `MILESTONE-4.md` from per-row JSON/YAML so stale edits cannot clobber unrelated rows. *Prevented:* `7140b85` erasing `eafc858` and `C1/05`–`C1/09`. *Knowable:* `MILESTONE-4-PARALLEL.md:57` noted single-writer contention.
8. **Mandatory failing-mutant control on acceptance/UI checks.** *When:* 30 Nov (`fb9d857`) and 6 Dec (`2600a25`). *Change:* Extend mutation checks (`eng/test-policy-mutations.ps1`) to PowerShell and browser contrast suites. *Prevented:* `AF-09` (`"$fresh.Run.Id"`) and `C1/06` missing `AF-06`. *Knowable:* Required by `docs/CROSS-HARNESS-FEATURES.md`.

*(Hindsight-only, excluded from main list: losing the Windows host after 6 Dec `6720ca4` was unforeseeable on 4 Dec, as was `dsh --profile acp` hanging 180 s on wire `session/resume` despite advertising `sessionCapabilities: resume` prior to `d226f9f`.)*

---

## Q5. Guardrails That Exist Now — And What Is Still Missing

| Guardrail | Would have caught | Still unguarded |
|---|---|---|
| **AF register** (`docs/AUDIT-FINDINGS.md`) | Tracks defects + Done Criteria; drove 25/30 closures. | Does not block new waves (`LX-01`–`LX-05`) while `AF-01` is open. |
| **Route matrix + `eng/route-matrix-check.sh`** | Enforces `proven`/`partial`/`blocked` + evidence paths. | Shape-only; ignores `MILESTONE-4.md` (`M4-08`) and `PRODUCT.md:46`. |
| **`eng/verify-linux.sh` / `eng/verify-all.sh`** | Warnings, 973 regressions, a11y drift (`d97149e`), temp leaks, broken links. | Uses `M4LocalTurnProvider`; emits `pending=none` while skipping `csv-project` (`verify-all.sh:245`); omits `src/Desktop.Linux/tests/`; never ran on GitHub Actions. |
| **`eng/check-evidence.sh`** | >250 KB files, raw dumps, duplicate media (`a11a557`). | Size/format only, not claim validity. |
| **Independent post-hoc audits** | `AF-01`–`AF-30`, 13/21 false `Fixed` claims (`d15ae5c`), `4ebc043`. | Post-hoc only; did not gate W3/W4 or `a2eb30d` pre-merge. |
| **Wave demos + `eng/check-demo.sh`** | Brief budgets, resolving media/receipts, SHAs (`ee89dda`). | Structural only; passed `W3.md`/`W4.md` despite omitting `M4LocalTurnProvider`. |

**Still unguarded:** live harness wiring (`AF-01`), cross-doc consistency (`MILESTONE-4.md`/`route-capability.json`/`README.md`/`BUILD-STATE.md`/`PRODUCT.md`), Android `.tsx` compilation (`tsconfig.json:16`, `AF-10`), `verify-all.sh` skipped-suite honesty and Electron tests, and display/Windows runtime (`PENDING-DESKTOP-SESSION`/`PENDING-WINDOWS`).

**Single highest-value guard before the next milestone:** a **Live Product Slice Gate (`eng/verify-product-slice.sh`)** booting `desktop-ui` → `M4Bridge` → `Coordinator` against one real harness in a disposable repo, verifying edit/stream/settle/restart, and failing if `M4LocalTurnProvider` (or any stub) runs — paired with a CI rule barring *"works"*, *"end to end"*, or *"demoable"* claims in `PRODUCT.md`, `BUILD-STATE.md`, or `docs/demo/W*.md` without a passing receipt on the current SHA.

---

## What I Could Not Establish

- **Wall-clock effort and spend:** Git history and receipts lack consistent durations (`docs/demo/W3.md:8`, `W4.md:8`: `wall clock: not measured`).
- **Out-of-repo directives:** Whether W3/W4 Linux parity (`D13`, 10 Dec) preceded `AF-01` from an explicit owner pivot or implicit sequencing is unrecorded beyond `docs/BUILD-DECISIONS.md:27`.
- **Cause of Windows host loss after 6 Dec (`6720ca4`):** Timestamps shift from `+0600` Windows runs to Linux-only runs with no recorded handoff note.
- **Root cause of Windows `C1/06`–`C1/09` windowless exits:** Receipts (`docs/checkpoints/M4-ASSIGNMENTS.md:140,154`) lacked exit codes and event-log access; Linux inspection cannot diagnose it.
- **Remote GitHub Actions runs:** `.github/workflows/ci.yml` is committed, but local Git history cannot confirm remote execution.
