## 1. What Codex Found That I Missed

1. **Lost-reply duplicate-turn bug in `codex-driver.ts`.** Reproduced `DROP=1` on `integrations/t3/drivers/codex/codex-driver.ts:446-495`: dropping the `turn/start` reply times out (30 s), clears `state.pendingTurn`, returns `rejected_unavailable` (`effectApplied:false`), and lets a same-`commandId` retry run a second turn (`['turn-stub-1','turn-stub-2']`). **Accept.**
2. **Live `/goal` entry-point split.** Following `README.md:50-65` in Linux UI sends `/goal audit-probe` to `M4LocalGateway` (settleable fake completion) while `/status` says `"No fixture run"`, whereas `Command.Text` creates a run. **Accept** observation (dispute fix in §2).
3. **`7140b85` erased Galaxy A53 evidence.** `docs/evidence/milestone-4/N1/02/attempt-2.md` proved a physical Galaxy A53 install (`com.customharness.mobile`) with `am kill` recovery; unrelated commit `7140b85` reverted `M4-15` in `docs/MILESTONE-4.md` to emulator-only text. **Accept.**
4. **`A0`/`E1` ownership trap.** `docs/MILESTONE-4-RUNBOOK.md:32` tasked `A0` with real T3 modules plus a native round trip; `A0/01/attempt-1.md` shipped a spike accepted as integrated; `docs/MILESTONE-4-PARALLEL.md:41` boxed `E1` into `tests/m4/cross-device/`. **Accept.**
5. **Android `tsc` errors & `verify-all.sh` `pending=none` lie.** `tsc --noEmit -p integrations/t3/android/ui` exits 2 with 34 errors (`reviewProjection.ts:26-27`, `motion.ts:16`). `eng/verify-all.sh:45,245` skips `csv-project` without updating `PENDING_SUITES`, printing `pending=none`. **Accept.**

## 2. Disagreements

1. **Cross-device Alpha scope & parallel Android/relay work.**
   *Claim (`round0-codex.md:70,86-88`):* Private Alpha needs Windows, browser, physical Android, Clerk/relay, FCM, cellular handoff, and two harnesses, starting Android/services *"in parallel with step 1."*
   *Objection:* Violates their own rule (*"one unfinished critical journey at a time"*, `:102`) and repeats M4's sprawl; no remote Coordinator listener, relay, or mounted `android/ui` exists.
   *Proof:* `docs/PRODUCT.md:79-86`, `integrations/t3/android/build/apply-frankenstein-harness-overlay.ps1` (0 UI files), `grep -rn "M4EnvironmentRegistry" src/Coordinator/`.
   *Reconsider if:* `docs/BUILD-DECISIONS.md` records owner rejection of desktop-only Alpha plus live Clerk/relay/FCM services and an accessible physical phone today.

2. **Treating `a2eb30d` gates and W3/W4 (`LX-01`–`LX-05`) as healthy.**
   *Claim (`round0-codex.md:11,64,88`):* W3/W4 *"delivered the authorized Linux work"*; Step 5 runs `./eng/verify.ps1 -Scope All` and `-Scope Package`.
   *Objection:* `LX-01`–`LX-05` broke `HEAD`; both Step 5 commands fail on Windows:
   - `eng/package.ps1:85` fails `NU1004` (`src/Desktop/Desktop.csproj:10` adds `M4Bridge`; `src/Desktop/packages.win-x64.lock.json` omits `m4bridge`).
   - `eng/verify.ps1:84` (`eng/verify-all.sh:242`) and `.github/workflows/ci.yml:73` demand `Category=WindowsOnly` (`--minimum 1`), matching 0 tests; `:250-253` runs Linux-only `utility-drawers.test.mjs:41,47,53,487` (`/tmp`, `CoreFxPipe_*`, `process.kill(-pid)`) and `tests/m4/linux-host/` on Windows.
   - `src/LinuxHost/LoopbackWebHost.cs:117-122,205-245` leaks the 32-byte WS `_token` unauthenticated at `/__m4_shim.js` (even `POST`, no `CORP`), defeating Coordinator's `CurrentUserOnly` isolation.
   - `src/Desktop.Linux/main.mjs` ships 4 bugs: skill picker returns `string` (`:284`) crashing `planning.js:97-105`; tray Stop posts `{type:"send",text:"/assist stop"}` (`:231`) which `M4BridgeCore.cs:425` turns into `/status`; `--smoke` omits `<id>` (`:121` vs `Coordinator/Program.cs:84`); `--window-smoke` races `_stop.Cancel()` (`LoopbackWebHost.cs:199`) and ignores `echoMode` (`:256`).
   - `tests/ContractTests/LinuxParityContracts.cs:88-100,367,379` fakes 24 `true` Windows passes and adds `nameof(CreateGitFixture)=="CreateGitFixture"`; `eng/package-linux-app.sh:428-437` emits a `.deb` with zero `Depends:`; `docs/demo/W4.md:8` cites unreachable `0c34f24`.
   *Proof:* `grep -in m4bridge src/Desktop/packages.win-x64.lock.json` (exit 1), `grep -rn "WindowsOnly" tests/` (0 test matches), `git merge-base --is-ancestor 0c34f24 HEAD` (exit 1), lines above.
   *Reconsider if:* Green `windows-latest` CI, minimal-Ubuntu `.deb` boot, live Electron run on unmodified `a2eb30d`, and proof cross-origin `<script src="http://127.0.0.1:<port>/__m4_shim.js">` cannot read `window.__m4Shim.socket.url`.

3. **`LX-05.md` "reached a demo handshake."**
   *Claim (`round0-codex.md:88`):* Relocated Linux smoke *"reached a demo handshake."*
   *Objection:* False. Without `DISPLAY`, `eng/test-linux-package.sh:159-184` spawns `LinuxHost --demo --smoke-handshake`, matches stdout `READY url=... token=...`, and sends `SIGTERM`. Zero client connection or `hello-ack`.
   *Proof:* `eng/test-linux-package.sh:159-184`, `docs/evidence/milestone-5/LX-05.md:25`.
   *Reconsider if:* Headless `eng/test-linux-package.sh` connects a WebSocket or logs `SMOKE-HANDSHAKE PASS`.

4. **Wiring `/goal` into M4 composer.**
   *Claim (`round0-codex.md:76-78`):* Make `/goal` in M4 composer start a `FixtureJournal` run, yet *"Keep chat text separate from privileged project commands."*
   *Objection:* Self-contradictory. `README.md:50-65` describes the retired M1/M3 WPF dashboard; `FixtureServer.cs:191-196` intentionally forbids mixing M4 ops with `Command.Text`. Fix `README.md`, not M4 chat.
   *Proof:* `README.md:50-65`, `src/Coordinator/FixtureServer.cs:191-196`.
   *Reconsider if:* `docs/MILESTONE-4.md` mandates `/goal` slash parsing inside M4 chat.

5. **Packaging upstream T3 runtime.**
   *Claim (`round0-codex.md:80`):* *"Package the pinned T3 runtime and drive one instance through a supervised adapter."*
   *Objection:* `integrations/t3/host/MODULE-MANIFEST.md:218-242` shows T3 pulls Node 26.13.1, pnpm 12, 42 server deps (`node-pty`, `sharp`, `esbuild`, `effect`), and 400–700 MB atop .NET 9 + 191 MB Electron (`LX-05.md:20`), while zero-dep `codex-driver.ts` (`D1/01/attempt-1.md:34`) and C# `OpenAiCompatibleConnection` already run live.
   *Proof:* `integrations/t3/host/MODULE-MANIFEST.md:218-242`, `docs/evidence/milestone-4/D1/01/attempt-1.md:34`.
   *Reconsider if:* A <100 MB T3 bundle builds cleanly on both OSes and outperforms `codex-driver.ts` plus C# providers.

6. **Discipline corpus omissions.**
   *Claim (`round0-codex.md:98-106`):* Only one new planning rule is needed.
   *Objection:* Missed both parked candidates in `AI-Engineering-Discipline/MAINTENANCE.md:50-58` (*"Review and verify are two gates"*, *"The codebase is the prompt"*), satisfied by `LX-01`–`LX-05`, plus cross-platform zero-fake-pass parity and loopback trust-boundary downgrades.
   *Proof:* `MAINTENANCE.md:50-58`, `LinuxParityContracts.cs:88-100`, `LoopbackWebHost.cs:117-122`.
   *Reconsider if:* `disciplines/01`–`23` already ban unread green-gate merges, OS-conditional `return true` stubs, and unauthenticated loopback token shims.

## 3. My Claims Retracted or Narrowed

- **Retract `"all 11 .tsx files"` (`round0-neon.md:54`):** `find integrations/t3/android -name '*.tsx'` finds **10** `.tsx` files (1,727 LOC); the 11th excluded file is `uiProps.ts` (44 LOC).
- **Narrow `"lacking ... a physical Android phone"` (`:123`):** True of the headless Linux host and `com.frankensteinharness.mobile`, not historically; `N1/02/attempt-2.md` proved a Galaxy A53 ran Dec 6's `com.customharness.mobile` APK (still with 0 `android/ui` mounted).
- **Narrow `"Inverted harness truth"` (`:116`):** `route-capability.json` and `MILESTONE-4.md` grade different proof units (`dsh headless` in `COORDINATOR/LOG.md#attempt-4` vs. bound ACP wire vs. Codex UI display); the defect is inconsistent acceptance bars, not a status swap.
- **Narrow my 6 new disciplines (`:261-299`) & `codex-driver.ts` praise (`:25`):** Under Discipline 13, *Typed Seam Contracts* fits in `17` and *Auto-Discovered Tests/Anti-Tautology* in `05`/`14`; `codex-driver.ts` cannot ship unpatched.

## 4. Single Most Consequential Thing Codex Got Wrong

**Requiring physical Android, Clerk/relay, FCM, and cellular handoff for Alpha, and starting Android/services *"in parallel with step 1"* (`round0-codex.md:70,86-88`).** This breaks their own #1 discipline (*"one unfinished critical journey at a time"*) and reproduces M4's scope trap (601 commits, 1/20 rows, zero usable local agents). Coupled with missing `LX-01`–`LX-05`'s broken Windows CI, `/__m4_shim.js` token leak, and Electron crashes, their plan burns weeks on unprovisioned mobile/cloud infrastructure atop a broken desktop shell before anyone can run one real agent locally.

## 5. Single Most Important Thing Codex Got Right That I Did Not

**Fault-injecting `codex-driver.ts:446-495` to prove a lost `turn/start` reply duplicates turn execution, and generalizing it to testing loss on both sides of every acknowledgement.** I praised `codex-driver.ts` statically and scheduled it into Phase 2; without Codex's probe, wiring it into `Coordinator` would ship silent double-execution capable of corrupting a real Git repo on the first RPC timeout.
