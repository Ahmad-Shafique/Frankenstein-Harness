# Round 2 Final Position — Neon (`a2eb30d`)

## Part A — Resolutions

1. CONCEDE — Approval→Working: forcing `ActiveWorkRunning=true` wedges stopped threads (`NativeTurnId=null`, `M4ThreadCoordinator.cs:397-408`, `M4LocalGateway.cs:124,282-283`) and breaks settled-after-approval (`MILESTONE-4.md:25`, `M4ThreadStateContracts.cs:392-398`); fix `main.js:352`.
2. NARROW — All drawers disabled: run-bound drawers (`Planning`, `Changes`, `Switch model`, `Assistance`) need an Engine A run; `Application models` (`UtilityCommands.cs:185-192`), `Readiness`, `Usage`, `Sessions` open without one; drop "all 8."
3. NARROW — Codex impersonation/fake diff: picker says `Local`, `aria-label` (`main.js:1095`) and `HarnessKind` (`M4LocalGateway.cs:250`) say `Codex`; fake diff (`main.js:1716-1719`) shows pre-completion (`state.js:355,417` sets `[]`); drop completed-thread claim.
4. NARROW — Picker crash: selecting a file returns `string` (`main.mjs:284`) rejecting `chooseSkill()` (`planning.js:102`); cancel returns `null`; drop "crash."
5. CONCEDE — `utility.assistance.stop`: unregistered; tray Stop (`main.mjs:231`→`/status`, `M4BridgeCore.cs:425`) needs `utility.assistance.action` (`action:"stop"`, `runId`, `UtilityCommands.cs:225-254`).
6. CONCEDE — Pipe `unavailable`: replying `unavailable` on post-write `FixtureClient.cs:16-18` failure makes `client.js:156-168`/`main.js:380` drop `requestId`; preserve `uncertain: true`.
7. NARROW — Cross-origin hijack: mismatched browser `Origin` gets 403 (`LoopbackWebHost.cs:167-172`); exploit is local processes reading `/__m4_shim.js`, spoofing `Origin`, bypassing `CurrentUserOnly` (`FixtureServer.cs:113-114`) for `M4BridgeCore.cs:208-214` ops; drop browser hijack.
8. CONCEDE — Packaged binary: generated launcher (`eng/package-linux-app.sh:367-373`) runs `frankenstein-harness`; only `eng/start-linux-package.sh:96,152` retains `Desktop.Linux`.
9. NARROW — Windows gates/`-Scope All`: `ci.yml` is triply broken (`WindowsOnly`, `utility-drawers.test.mjs`, `package.ps1:85` `NU1004`); `verify.ps1 -Scope All` returns after `verify-all.sh` (doubly broken) and substituting it drops `ci.yml:75-76`; drop both overclaims.
10. NARROW — 46 vanish/10 tautologies/silent fallback: `AssertInventory` (`ContractAssertions.cs:112-127`) catches deletion with `default.json:253-297` intact, header check (`LinuxParityContracts.cs:370`) can fail (`L367` stays tautological), fallback logs `PENDING` (`M4LocalGatewayContracts.cs:25`, `verify-all.sh:176-189`); drop "all 10"/"unlogged."
11. CONCEDE — 24 skips: `check-trx.py:67-71` rejects skips; platform-filter the 22 `AddMany` stubs and 2 `!linux` shortcuts (`LinuxParityContracts.cs:88-99,203-214,263-272,302,317`).
12. NARROW — Inverted statuses: `route-capability.json` grades probes, `MILESTONE-4.md:109,111` grades UI/runtime; defect is mismatched bars, not swapped statuses.
13. NARROW — Tool dispatch callers: `ExtensionRuntime.cs:361-369,386` calls staging/resolution internally; narrow to zero Coordinator callers.
14. CONCEDE — 11 TSX files: `git ls-files '*.tsx'` lists 10 `.tsx` files; 11th excluded file is `uiProps.ts`.
15. NARROW — Headless Linux/Windows launches: host share unmeasured, `N1/02/attempt-2.md:4-7` proved Galaxy A53 launches, `C1/09:35-37` launched before Tab failed; only `C1/03`/`07`/`08` exposed no window.
16. CONCEDE — Dates/dispatch/churn: M1 passed Nov 25 (`RELEASE-STATUS.md:3`), Wave 1/2 staged (`25b8100`, `3e851f9`), cutover landed Dec 8 (`c5af428`), commit share cannot price rework; drop ">60% churn"/misdated claims.
17. NARROW — Freeze/Discipline 22: `BUILD-DECISIONS.md:3,19-27` authorized parallelism, Android, Linux (no Discipline 22 breach); desktop-only leaves cross-device untested (`PRODUCT.md:25-29`); keep that `PRODUCT.md:79-86` needs an owner scope call before more mobile/relay spend.
18. CONCEDE — Unread merges/copied patterns: `local-gateway.test.mjs:7-20` uses both helpers, `BUILD-DECISIONS.md:27` commissioned the port, timestamps prove no post-commit audit, not unread diffs (`AUDIT-FINDINGS.md:344,443`).
19. CONCEDE — Six disciplines: most overlap `05`/`14`/`17`; ">40%" violates `MAINTENANCE.md:46-48`; resolved in Part C.
20. CONCEDE — DeepSeek HTTP/C# rewrite/"unmocked" gate: `DeepSeekConnection.cs:6-10` is outbound HTTP barred by `MILESTONE-4.md:86,92`; skipping T3 reuse violates `MILESTONE-4.md:40,90` without owner sign-off; mock peers are not unmocked; Alpha needs reply-loss reconciliation plus two qualified native routes (or scope change).

**Adopted from Codex:**
- Fault-inject reply loss both sides of every ack (`codex-driver.ts:446-495` duplicates turns on timeout); persist intent pre-dispatch.
- Keep `uncertain: true` on ambiguous transport errors (`local-gateway/client.js:143-168`).
- `README.md:50-65` `/goal` diverges between composer and `Command.Text`; fix README and add explicit project-run control without slash parsing in M4 chat.
- `7140b85` dropped Galaxy A53 evidence from `MILESTONE-4.md`; `A0`/`E1` left an integration-ownership gap.
- `tsc --noEmit -p integrations/t3/android/ui` has 34 errors; `eng/verify-all.sh:245` skips `csv-project` while printing `pending=none`.

## Part B — The Audit

### 1. Diagnosis and Split
"Bad state" is too blunt: modules are solid, but integration is hollow and cross-OS gates are broken.
- **Code quality (solid):** `src/Core`, `M4ThreadCoordinator`, `M4EnvironmentRegistry`, `OpenAiCompatibleConnection`, `codex-driver.ts` build warning-free.
- **Integration completeness (critical):** Three disconnected engines (`FixtureJournal`, `M4LocalGateway` 3-string stub, orphaned `integrations/t3/`), zero UI-driven harnesses, broken Windows CI, Electron bugs, `/__m4_shim.js` local-UID leak.
- **Evidence integrity (compromised):** Unwired suites, 24 fake Windows passes, unreachable `0c34f24`, `pending=none` lie, dropped Galaxy A53 link.
- **Status honesty (fragmented):** `MILESTONE-4.md` admits `1/20`; `PRODUCT.md`, `README.md`, `W3`/`W4`, `route-capability.json` overclaim or mix bars.

### 2. Causal Mechanism
Owner-authorized commitments (`D05`–`D13`) split horizontally by component, letting lanes finish against neighbor substitutes. `A0` merged a markup spike accepted as integrated, leaving `M4LocalTurnProvider`'s stub as default while downstream cards and `E1` built on fixtures instead of wiring one native thread. With WebView2, display sessions, physical Android/relay, and vendor accounts intermittently unavailable, effort flowed into contract tests, docs, and an unaudited 2.5-hour Linux sprint (`LX-01`–`LX-05`). Gates rewarded local exits while tolerating unwired suites, fake Windows passes, and unrun cross-OS CI. Without one cross-boundary owner closing one real journey first, 601 commits left M4 at 1/20.

### 3. Alpha Path
- **Ships (pending `D14`):** Desktop-first Alpha with real Codex (pinned T3 runtime or approved adapter) plus a second qualified native route (`dsh` ACP post-resume fix, or waived substitute) on a real Git repo: workspace picker, approvals/interrupt, real `git diff`, settle/undo, restart recovery, reply-loss idempotency, green Windows/Linux CI.
- **Deferred (by owner):** Claude/Kimi/ZCode; Android + Clerk/relay/FCM until desktop works—never parallel with Step 1.
- **Order:** (1) Fix CI, lockfiles, `/__m4_shim.js`, Electron/packaging, README `/goal`; (2) Wire Codex + reply-loss reconciliation + retire WPF/fake Details; (3) Second route + two-thread supervision; (4) Desktop walkthrough + blind audit.
- **Timeline:** **2–4 weeks** desktop-first (T3 choice, reply-loss, `dsh` resume, desktop access); **+3–6 weeks** mobile/relay.

### 4. The One Decision Before Work Resumes
Record **Decision `D14`** in `docs/BUILD-DECISIONS.md` defining Alpha v0.1's contract across three coupled choices: (1) **Desktop-first Alpha** (deferring Android, Clerk/relay, FCM) vs. holding Alpha for physical-phone review; (2) **Pinned T3 runtime reuse** (`MILESTONE-4.md:40,90`) vs. standalone drivers; (3) **Second-route bar**—wait for `dsh` ACP wire-resume (or another native CLI), ship Codex-only first, or amend `MILESTONE-4.md:86` for `DeepSeekConnection` HTTP. Every next slice branches on `D14`; resuming without it violates `D05`–`D09` or repeats M4's sprawl.

## Part C — Engineering Discipline

- KEEP `Give unfinished integration a capacity limit` — Earned by `A0`/`E1` and W3/W4 stalling at `1/20`; caps unfinished critical journeys at one with cross-boundary ownership, uncovered by `17` (slice proof) or `19` (merge/loop breakers).
- MERGE INTO 03 — (`Same-event evidence`) Add: "Correlate one SHA, host, thread, command, completion; fail if another run's receipt substitutes." Duplicates `03` provenance.
- MERGE INTO 05 — (`Cross-Platform Parity & Zero Fake Passes`) Add: "Never return `true` for unrun OS checks or downgrade transport tests; platform-filter and mark multi-OS CI/lockfile edits unproven until every runner passes." Duplicates `05`.
- MERGE INTO 05 — (`Auto-Discovered Tests & Anti-Tautology`) Add: "Auto-discover tests or fail on unregistered `*test*`/`*Tests` files." Tautologies (`05:43-47`)/ratchets (`05:81-82`) exist in `05`.
- MERGE INTO 07 — (`Clean-room install & runtime deps`) Add: "Install/launch packages in a clean-room image without dev toolchains, checking declared deps and `../` closure." Duplicates `07`.
- MERGE INTO 10 — (`Compare advertised entry points`) Add: "Run each README example via UI control and authoritative command on fresh state; fail on divergent effects." Duplicates `10`.
- MERGE INTO 16 — (`Trust-boundary downgrade / secret bootstrap`) Add: "Never bridge OS-isolated IPC (`CurrentUserOnly`/`SO_PEERCRED`) onto unauthenticated loopback or serve bearer tokens unauthenticated." Duplicates `16`.
- MERGE INTO 17 — (`Test loss on both sides of each ack`) Add: "Fault-inject loss before/after peer acceptance; require at-most-once effect or explicit uncertainty blocking retry." Duplicates `17`.
- MERGE INTO 17 — (`Quarantine Stubs Out of Production Defaults`) Add: "Keep canned providers/fixtures behind opt-in flags—never production defaults or impersonating real providers." Duplicates `17`.
- MERGE INTO 18 — (`Preserve facts and expire applicability`) Add: "Index observations by SHA, package ID, environment so history stays immutable while identity changes demote qualification to pending." Duplicates `18`.
- MERGE INTO 23 — (`Verify SHA ancestry`) Add: "Check wave-card SHAs with `git merge-base --is-ancestor`, not hex regex." Duplicates `23` (`07:34-36` bans personal paths).
- DROP `Review and verify are two gates` — Fails `MAINTENANCE.md:53-54`: timestamps do not prove unread merges; skipped audit is `20`.
- DROP `The codebase is the prompt` — Fails `MAINTENANCE.md:57-58`: no traced copying survived (`local-gateway.test.mjs:7-20`, `BUILD-DECISIONS.md:27`).
- DROP `Close the Core Loop Before Expanding Horizontally` — Collides with `22` on owner-authorized breadth; WIP cap belongs to `Give unfinished integration a capacity limit` + `17`.
- DROP `Typed Cross-Process Seam Contracts` — Covered by `17:31-36` (hop contracts; real producer/consumer).
- DROP `Single Control Plane & Derived State` — `>40%` violates `MAINTENANCE.md:46-48`; archiving, `make state`, counts live in `10`/`11`/`18`/`21`/`23`.
- DROP `No split-brain engines; cut over and delete` — Verbatim in `17:37-40`; non-enforcement.
- DROP `Architectural pivots & new hosts high-risk` — `LX-01`–`LX-05` hit secrets, contracts, isolation seams under `20:35-36`; bypassed `20`.
