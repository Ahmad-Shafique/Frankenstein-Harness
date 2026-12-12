# Alpha register — Linux desktop alpha

Owner directive of 12 December 2026 (`D14`) narrows the shipped alpha to a **local Linux desktop**.
This register turns the joint audit (`AUDIT-2026-12-12-JOINT.md`) into rows a lane can close.
Only a merged check on the integrated tip closes a row; a lane receipt closes nothing.

**Not in this alpha:** browser route, Android, relay/Clerk, FCM, Claude, Kimi, ZCode.
They stay open in `MILESTONE-4.md` and are deferred by `D14`, not deleted.

**Status vocabulary:** `Open` — no attempt. `In progress` — a lane exists. `Partial` — some checks pass on the
integrated tip. `Fixed (<sha>)` — the row's own check fails before and passes after, on the merged tree.

## A · Correctness and security (must close before any feature work)

| ID | Defect and evidence | Closing check |
|---|---|---|
| AA-01 | Stub is the default composer path. `src/Coordinator/Program.cs:23,29` → `M4LocalGateway.cs:46-49,184-185,234-250` → `M4LocalTurnProvider.cs:3-28`; pickers disabled in live mode (`integrations/t3/desktop-ui/js/main.js:218-221,1093-1100`); `aria-label`/`HarnessKind` claim `Codex` (`main.js:1095`, `M4LocalGateway.cs:250`). | **Fixed `530643d`.** `IM4TurnBackend` defaults to `M4UnavailableTurnBackend` (`unavailable` / `no_harness_available`); the stub answers only under explicit `--enable-local-stub` as `local_stub` / `Local stub (test only)`. Journey assertion "default Coordinator serve advertises unavailable and refuses turns" passes. |
| AA-02 | Lost reply double-executes. `integrations/t3/drivers/codex/codex-driver.ts:446-495` — drop the first `turn/start` reply, get `rejected_unavailable` (`effectApplied:false`), retry on the same `commandId`, and two turns run (`['turn-stub-1','turn-stub-2']`). `M4BridgeCore.cs:336-337` ignores post-write `FixtureClient.cs:16-18` failures; `local-gateway/client.js:143-168` and `main.js:379-381` drop `requestId` on `unavailable`. | **Fixed `05ffe02`** at the driver and client layers. Intent is recorded before the write; a lost reply yields `uncertain` with `effectApplied:null`; retry reconciles via `thread/read` and sends zero second `turn/start`; the gateway client retains `requestId` on `uncertain`. Vectors `11 passed / 0 failed`, red on mutation of the driver; client suite `4 passed`. **Partial disclosure:** the new `PostWritePipeCloseAnswersUncertain` test sits in `M4LocalGatewayContracts`, which no gate suite filters, so it runs only when invoked directly — `AA-09`/`S06` must wire it before this row is fully gated. |
| AA-03 | Loopback token leak. `src/LinuxHost/LoopbackWebHost.cs:117-122,205-245` serves `/__m4_shim.js` with the 32-byte WS `_token`, unauthenticated, before any method check, without `CORP`, defeating `CurrentUserOnly` (`src/Coordinator/FixtureServer.cs:113-114`). Also unthrottled 1-byte reads (`:275-303`) and unguarded `Uri.UnescapeDataString` (`:317`). | **Fixed `5d9bc6c`.** Shim served only to an authenticated same-origin peer with `CORP: same-origin`; zero token bytes in any body; 401/403/405/400/429 as specified, with separate pre-auth and authenticated connection pools; 4 KiB buffered reads and a 5 s header deadline. `loopback-security.test.mjs` pass 1/fail 0 three consecutive runs, red on mutation, neighbours green, `verify-linux.sh` exit 0. |
| AA-04 | Settled-thread Stop and approval regression. `main.js:352` announces `t1-working` on any approval; `M4ThreadCoordinator.cs:397-408,584-610` then holds `ActiveWorkRunning=true` with `NativeTurnId=null`, so a stopped thread cannot settle and Stop is offered where it cannot act. | **Fixed `530643d`.** Announcement derives from `result.projection.group`; `els.stopBtn.hidden = !running`. Approving a settled or stopped thread leaves it `Settled` with no active native turn. |
| AA-05 | `/goal` writes review for a run that never existed. `README.md:50-65` sends to the stub while `/status` answers `No fixture run`; `FixtureServer.cs:191-201` starts no run. | The documented command creates a real run or is removed from `README.md`. `check-demo`/link gate catches a documented command with no matching run. |
| AA-17 | Electron shell and host contracts break at four seams: skill picker returns a bare string where `planning.js:97-105` expects `{name, markdown}`; tray Stop sends `{type:"send", text:"/assist stop"}` instead of a typed assistance action; `--smoke` passes a non-GUID into `Program.cs:84-87` and dies with `FormatException`; `--window-smoke` cancels `_stop` before flushing `hello-ack` and accepts `echoMode:"local-binding"` as success. | **Fixed `33da8d1`.** `pass 32 / fail 0` three consecutive runs; ten-run handshake 10/10 with `echoMode=coordinator close=1000 hostExit=0`; S01 security suite unchanged and green; `verify-linux.sh` exit 0. Window, tray and dialog behaviour remain `PENDING-DESKTOP-SESSION`. |
| AA-18 | Live mode tells the operator things that are not true: a fixture-backed turn is presented as a real harness run, and the Details surface attributes it to `Codex`. | **Fixed `530643d`.** Live mode skips `loadFixtures()`; workspace, Changes, Activity and Plan come from the thread, with explicit empty states; fixtures only under `?demo=1`. |

## B · Gates that can fail (must close before qualification)

| ID | Defect and evidence | Closing check |
|---|---|---|
| AA-06 | Fabricated non-Linux passes. `tests/ContractTests/LinuxParityContracts.cs:88-99,203-214,263-272` call `AddMany(...)` with passing names off-Linux — 24 assertions green for code that never ran; `:367` asserts `nameof(CreateGitFixture) == "CreateGitFixture"`; `:302,317` take `!linux` shortcuts; `M4LocalGatewayContracts.cs:23-27` silently falls back in-process on a socket error. | **Fixed `bbcba6e`.** All 22 `AddMany` branches and both shortcuts removed; Linux-only checks run through `[LinuxOnlyFact]` and report an explicit skip elsewhere; the tautology is a behavioural `people.csv` commit check; 25 rows left `default.json` (298 → 274 executed); `check-trx.py --allow-platform-skips` counts `notExecuted` as skipped and fails without the flag; socket failure is loud unless `FH_ALLOW_INPROC_FALLBACK=1`, which prints `PENDING-SOCKET-SANDBOX`. |
| AA-07 | Stale gate floor. `eng/verify-linux.sh:95` and `eng/verify-all.sh:229` demand 251 while 297 execute. | Floor equals the observed merged count, set after the final merge; a suite that loses 10 checks fails the gate. |
| AA-08 | Windows CI and packaging lie. `src/Desktop/packages.win-x64.lock.json` has no `m4bridge` entry (`Desktop.csproj:10`) → NU1004 on locked restore; `Category=WindowsOnly` discovers **0** tests while `ci.yml:73` / `verify-all.sh:242` demand `--minimum 1`; `ci.yml:97-98` globs the Unix-only `utility-drawers.test.mjs`. | **Fixed `bbcba6e`.** `src/M4Bridge/packages.win-x64.lock.json` added and both lockfiles repaired — `eng/package-linux.sh --allow-dirty` completes locked restore + publish with no NU1004 and produces the Windows zip; one real `WindowsOnly` test exists (filter → 1); `ci.yml` excludes `utility-drawers.test.mjs` explicitly rather than deleting it from the Linux path. Windows execution itself still unverified on Linux. |
| AA-09 | Unwired suites report success. `src/Desktop.Linux/tests/*.test.mjs`, `eng/package/test_package_linux.py`, seven `[LinuxOnlyFact]` tests and `CsvProjectAssertionTests` are never invoked; `verify-all.sh:45,245` skips `csv-project` while printing `pending=none`; `M4LocalGatewayContracts.cs:23-27` falls back in-process. | Every discovered test file either runs or is named in a printed skip list; `pending=none` is derived from discovery, not hardcoded. |

## C · The alpha journey (the product)

| ID | Requirement | Closing check |
|---|---|---|
| AA-10 | **Codex end to end on Linux.** One owner across UI, bridge, coordinator and package. A real `codex app-server` turn edits a Git worktree; streaming, approval and denial, Stop, real `git diff`, settle and Undo all work from the shell; restart resumes by native thread id. | The D1 live journey, re-run through the packaged Linux app, not the driver harness. Receipt carries thread id, turn id, diff and the settle/Undo transcript. |
| AA-11 | **Second route.** `dsh`/DeepSeek ACP `session/resume` must stop timing out (`D3/02`: 180 s across three shutdowns) or be reported as the one route that did not qualify. `DeepSeekConnection.cs:6-10` outbound HTTP must not be counted as `dsh`. | `session/resume` resumes by native id with a content check, or the route is published `Unavailable` and the alpha ships Codex-only, stated plainly. |
| AA-12 | **Two-route supervision.** While one thread waits on review, the other answers a decision; disconnect and reconnect; no cross-thread write, lost review, or duplicate send. | Attempt 8a's fixture composition repeated on two live harnesses. |
| AA-13 | **Clean-room install.** `.deb` and tarball launch on a host with no Node and no .NET SDK; `Depends:` declares what the app actually needs (`eng/package-linux-app.sh:320,428-437` currently emits none); `../` imports resolved (`eng/package/package.py:250,292`). | Install in a fresh container, launch, complete one turn. Package declares its deps; a host missing them refuses with a readable error rather than a stack trace. |
| AA-14 | **Visual and keyboard qualification.** Window, tray, both themes, 200 %/HiDPI, forced-colors, keyboard-only pass, Orca announces each transition once. | Containerized Xvfb gets what it can; every row it cannot establish stays `PENDING-DESKTOP-SESSION` and is listed for the owner's own walkthrough. Never promoted from a screenshot of a different build. |

## D · Truth in the record

| ID | Defect and evidence | Closing check |
|---|---|---|
| AA-15 | Demo and doc drift. `docs/demo/W4.md:8` and `LX-04.md:3` cite `0c34f24`, which is not an ancestor (`git merge-base --is-ancestor 0c34f24 HEAD` → 1); `W3.md:36` and `tests/m4/linux-host/README.md:8-10` hardcode a Chromium path under `/home/dev/.hermes`; `AGENTS.md:5` contradicts `D13`. | Cited SHAs resolve to ancestors; no receipt path points outside the repository; `AGENTS.md` names the Electron shell. `eng/check-demo.sh` rejects an unreachable SHA. |
| AA-16 | Report says more than the tree does. `W3`/`W4` each moved zero M4 rows (`git diff --exit-code 3da43c7..HEAD -- src/Coordinator/M4 src/Core/M4 integrations/t3/drivers integrations/t3/android` → 0) while the wave report reads as progress. | Each wave report states the M4 rows it moved, or says none moved. Discipline `#24` (agreed in the joint audit) makes this a review question. |

## Order of work

`A` → `B` → `C` with `AA-10` started as soon as `AA-01`/`AA-02` are merged, because the end-to-end journey
is what exposes the rest. `D` closes in the same commits that fix the thing it describes — a stale row is
unfinished work, and a row marked `Fixed` without its check is a false claim.
