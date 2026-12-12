## 1. What Neon caught and I missed

- **Accept the broken CSV gate.** `.github/workflows/ci.yml:73` requires WindowsOnly. `CsvProjectAssertionTests.cs:6–8` declares CrossPlatform. `check-trx.py:59–64` rejects zero.
- **Accept both broken Electron probes.** `main.mjs:121,256` omits the GUID required by `src/Coordinator/Program.cs:84–87` and accepts a window handshake even with local fallback.
- **Accept the missing dependency.** Debian metadata omits required Node (`eng/package-linux-app.sh:320,428–437`).
- **Accept fabricated Activity.** `main.js:1764–1796,2172–2184` invents tool use and plan steps and requires fixtures at startup.
- **Accept the stale W4/LX-04 citation.** `git merge-base --is-ancestor 0c34f24 HEAD` exits 1. `git diff --exit-code 0c34f24 f6a77ab` exits 0. Identical trees.

## 2. Disputes

| Neon's claim (`round0-neon.md` lines) | Objection and decisive evidence | What would change my mind |
|---|---|---|
| Approval must force Working (42, 196) | Stop clears the turn ID (`M4ThreadCoordinator.cs:397–408`). Force `ActiveWorkRunning` and the producer skips that thread while the gateway rejects new sends (`M4LocalGateway.cs:124,282–283`). Approval can correctly settle (`M4ThreadStateContracts.cs:392–398`, `MILESTONE-4.md:25`). Fix the unconditional announcement at `main.js:352`. | Confirmed native resume while preserving the settled case. |
| All drawers disabled (52) | Application models need no project or run (`UtilityCommands.cs:185–192`, `ModelProfiles.cs:43–60`). The drawer test seeds a paused run, then verifies writes (`utility-drawers.test.mjs:115–124,293–302`). | Fresh-profile trace showing every drawer disabled. |
| Codex impersonation and fake diff (35, 43) | The picker visibly says Local. Its accessible name says Codex (`main.js:1093–1096`). The fake diff can appear before completion. Completed local threads supply `[]`, suppressing the fallback (`state.js:350–356,412–418`, `main.js:1716–1719`). | Completed local thread displaying both. |
| Guaranteed picker crash (81) | Choosing a file rejects the preview promise (`main.mjs:281–284`, `planning.js:97–107`). Cancellation returns normally. | Renderer exit trace. |
| Send `utility.assistance.stop` (178) | Tray Stop sends `/status` (`main.mjs:231`, `M4BridgeCore.cs:385,425–426`). The registered operation is `utility.assistance.action` with `action=stop` and `runId` (`UtilityCommands.cs:26,225–254`). | An observed stop via `utility.assistance.stop`. |
| Return unavailable on pipe errors (181) | `FixtureClient.cs:16–18` can fail after writing. I simulated both outcomes. Timeout retained the mutation ID. An `unavailable` reply discarded it (`local-gateway/client.js:143–168`, `main.js:379–381`). | Post-acceptance disconnect retaining the ID and reconciling one effect. |
| Cross-origin script hijacks the pipe (86) | A mismatched Origin gets 403 (`LoopbackWebHost.cs:167–172`). The bridge dispatches selected operations (`M4BridgeCore.cs:208–214`). | Browser-only evidence of an accepted unauthorized command. |
| Packaged executable mismatch (91, 285) | The source launcher has a stale branch. The generated launcher calls exactly what ships (`eng/package-linux-app.sh:191,367–373`). | Extracted package invoking Desktop.Linux. |
| Both Windows gates triply broken (76–79, 172) | Lock drift and Unix-only tests stand. `-Scope All` returns after Bash (`verify.ps1:80–87`). Platform-specific restore belongs to `package.ps1:85`. Substituting All also drops `ci.yml:75` acceptance. | A `-Scope All` trace executing those steps. |
| 46 additions can vanish, ten tautologies, silent fallback (99–100) | Removing the 45 checks alone fails inventory (`assertions/default.json:253–297`, `ContractAssertions.cs:112–127`). CSV header validation can fail (`LinuxParityContracts.cs:370`). Fallback prints PENDING (`M4LocalGatewayContracts.cs:25`), buried by `verify-all.sh:172–189`. | Passing deletion with unchanged catalog, malformed header passing, or absent diagnostic. |
| Replace 24 fake passes with skips (173) | Confirmed 22 automatic passes plus two `!linux` shortcuts (`LinuxParityContracts.cs:88–99,203–214,263–272,302,317`). `check-trx.py:67–71` rejects skipped results. Filter by platform. | Accepted TRX containing skips. |
| Inverted statuses (116) | `route-capability.json:3–8,19–24` grades probes. `MILESTONE-4.md:109,111` separately records missing display proof and distinguishes runtime from wire resume. | Identical acceptance criteria. |
| Zero tool dispatch callers (56) | `ExtensionRuntime.cs:361–369,386` calls staging and resolution internally. Coordinator dispatch remains unwired. | Evidence those calls are excluded from compilation. |
| Eleven excluded TSX files (54) | `git ls-files '*.tsx'` lists ten, all excluded (`android/ui/tsconfig.json:16`). | An eleventh tracked path. |
| Mostly headless Linux, repeated Windows launch failures (67, 123) | Host proportions are unmeasured. `COORDINATOR/LOG.md:9–21` documents Windows builds. `C1/09/attempt-1.md:35–37` records launch but unconfirmed Tab delivery. `N1/02/attempt-2.md:4–7` records physical Galaxy launches. | Host workload records and failed launch traces. |
| Nov 24 M1 pass, immediate M3 abandonment, simultaneous dispatch, >60% avoidable churn (66, 132–134) | M1 passed November 25 (`RELEASE-STATUS.md:3`). `git show -s 25b8100 3e851f9` shows staged dispatch. `git show --stat c5af428` dates shell replacement December 8. Commit volume cannot price rework. | Earlier signoff and cutover, simultaneous claims, measured rework. |
| Freeze until D14, unresolved scope violates 22 (152, 244, 268) | `BUILD-DECISIONS.md:3,19–27` directs independent work and authorizes parallelism, mobile and Linux. `22-only-owner-words-authorize.md:33–43` reserves scope changes. A desktop pilot leaves cross-device review untested (`PRODUCT.md:25–29`). | Owner freeze, unauthorized expansion or explicit desktop-only alpha decision. |
| Unread merges and copied patterns established (142, 253–259) | `AUDIT-FINDINGS.md:344,443` establishes 13 premature claims in one audit and no independent Wave 2 audit. `git log -15 --format='%h %ci'` cannot rule out review before commit. `local-gateway.test.mjs:7–20` uses both helpers. `BUILD-DECISIONS.md:27` commissioned the port. | Evidence of skipped review and traced copying meeting `MAINTENANCE.md:50–58`. |
| Six nonoverlapping disciplines (263–299) | `17-boundaries-are-proven.md:31–49` already requires real boundaries, one path and honest failure. `05-gates-that-can-fail.md:43–47,81–84` covers tautologies and same-commit floors. `MAINTENANCE.md:46–48` rejects universal thresholds. | Distinct failures surviving those rules under `13-keep-the-corpus-current.md:30–38`. |

## 3. My retractions and limits

I retract “demo handshake.” Without DISPLAY, `eng/test-linux-package.sh:177–181` kills the host at READY (`LX-05.md:25`). I overstated E1's constraint. Its reservation covered tests, but the integrator controlled entry points and could grant files (`MILESTONE-4-PARALLEL.md:41,57`). I narrow W4 delivery to source and headless checks (`LX-03.md:32`). The 973 cases include inventory checks (`DefaultContractAssertionTests.cs:16–23`).

## 4. Most consequential error

Neon counts DeepSeek HTTP as a second harness (160, 198–199). `DeepSeekConnection.cs:6–10` calls chat completions. `MILESTONE-4.md:86,92` explicitly excludes that shortcut. The optional C# rewrite (195) sidesteps T3 reuse (`MILESTONE-4.md:40,90`). The “unmocked” gate (213) substitutes both peers. Even the separate live walkthrough (215) could pass with just one native harness. Show packaged T3 drivers, `dsh` session continuity and busy handling, or obtain a scope change. Require reply-loss reconciliation too. My offline rerun produced one completion normally, two after reply loss and deliberate retry (`codex-driver.ts:469–484`).

## 5. My biggest miss

The shim exposes the bridge token without authentication (`LoopbackWebHost.cs:117–122,205–215`). Electron cancels its own request only (`main.mjs:188–196`). The coordinator checks the pipe user (`FixtureServer.cs:113–114`), leaving the bridge responsible for distinguishing local callers. Close that exposure before enabling project writes.
