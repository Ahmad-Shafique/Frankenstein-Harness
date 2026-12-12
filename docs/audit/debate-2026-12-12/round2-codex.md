# Round 2 · Codex

## A · Resolutions at `a2eb30d`

- CONCEDE — I adopt Neon's single-user desktop alpha and withdraw both the cross-device entry requirement and parallel Android/service work.
- MAINTAIN — Only the owner can narrow release scope. Mobile and Linux remain commitments (`docs/BUILD-DECISIONS.md:19–27`). The first audience remains undecided (`docs/PRODUCT.md:79–86`).
- NARROW — W3/W4 delivered headless integration and a reproducible tarball. I withdraw desktop parity. On Linux, `bash eng/verify-linux.sh` and `bash eng/verify-all.sh` exited 0 again. Reload used thread A, Undo used B, and CSV was skipped despite `pending=none`.
- CONCEDE — Replaying the locked restore from `eng/package.ps1:85` on Linux produced `NU1004` for Desktop's missing M4Bridge reference and M4Bridge's missing `win-x64` target.
- CONCEDE — `Category=WindowsOnly` selected zero tests and failed TRX validation on Linux, while `FullyQualifiedName~CsvProjectAssertionTests` ran one passing test.
- CONCEDE — Both Windows browser lists include Unix-specific drawer tests, and `eng/verify-all.sh:250–253` also selects LinuxHost.
- MAINTAIN — `-Scope All` returns after Bash (`eng/verify.ps1:80–87`). `-Scope Package` runs the targeted restore. Retain Windows acceptance checks (`.github/workflows/ci.yml:75–76`). Windows execution remains unverified.
- CONCEDE — The unauthenticated shim exposes the bridge token across the pipe's user boundary and must be closed before enabling project writes.
- MAINTAIN — Cross-origin browser control remains unproved. `src/LinuxHost/LoopbackWebHost.cs:117–122,167–172,205–215` serves the token but rejects a mismatched WebSocket Origin.
- NARROW — Electron returns a path, so skill preview fails on selection. A renderer crash remains unproved (`main.mjs:281–284`, `planning.js:97–105`).
- CONCEDE — Tray Stop queries status, so use `utility.assistance.action` with `action=stop` and `runId` (`UtilityCommands.cs:225–254`).
- CONCEDE — Electron's CLI smoke omits the required GUID (`main.mjs:121`, `Coordinator/Program.cs:84–87`).
- CONCEDE — Window smoke accepts local fallback and cancellation can race acknowledgement delivery (`main.mjs:256`, `LoopbackWebHost.cs:194–202,416–425`).
- CONCEDE — Windows gets 22 automatic passes plus two short-circuited checks, and the CSV helper-name comparison proves nothing (`LinuxParityContracts.cs:88–99,203–214,263–272,302,317,367,487`).
- CONCEDE — The Debian package omits dependencies even though startup requires Node (`eng/package-linux-app.sh:320,428–437`).
- CONCEDE — W4 cites `0c34f24` outside HEAD's ancestry, though `git diff --exit-code 0c34f24 f6a77ab` confirmed identical trees.
- CONCEDE — I retract “demo handshake” because headless package smoke terminates the host at READY (`eng/test-linux-package.sh:177–181`).
- NARROW — Fix `README.md:50–65` by documenting the fixture CLI. I withdraw composer dispatch for `/goal`. Keep project execution a separate typed action (`FixtureServer.cs:191–201`).
- NARROW — Measure the smallest working pinned T3 subset. I drop any whole-server requirement. The 400–700 MB figure is an estimate (`MODULE-MANIFEST.md:233–242`).
- MAINTAIN — Pinned UI and driver reuse stands. Standalone Codex misses packaged integration. DeepSeek HTTP cannot count as `dsh` (`docs/MILESTONE-4.md:39–42,86–92,104`, `DeepSeekConnection.cs:6–10`).
- MAINTAIN — `git log -15 --format='%h %ci'` shows rapid merges but cannot exclude precommit review. `LX-03.md:24–28` records fixes during verification.
- NARROW — I withdraw my blanket objection to copying. `git blame -C -C -C -L 8,10 tests/m4/linux-host/README.md` traces a personal browser path to the AF-21 receipt.
- CONCEDE — I adopt explicit platform and bridge checks under 14 and 16, removal of fabricated Activity and Plan entries, clean installation testing and independent release review.
- MAINTAIN — One planning rule earns a page. W3 and W4 each moved zero M4 rows (`docs/demo/W3.md:8`, `docs/demo/W4.md:8`). The lane breakers in `19-one-fleet-one-token.md:73–78` can miss this pattern.

## B · Audit

### 1. Diagnosis

“Bad state” fits release readiness. **Code quality** is mixed. Keep the journal, review store and bridge. Repair dispatch and isolation. **Integration** is the dominant failure. The default composer streams three canned chunks without opening a workspace. M4 has 1 accepted, 16 partial and 3 open rows. **Evidence integrity** is weak. The 973 Linux cases include metadata checks. Commit `7140b85` dropped the Galaxy A53 link from the register. **Status honesty** varies. Receipts disclose limits, yet `PRODUCT.md:46–55` combines a live driver probe with a deterministic inbox and lists an unverified desktop. Intent is unknown.

### 2. Mechanism

The team marked A0's markup spike integrated while the packaged native round trip stayed open. Teams proceeded against K0 fixtures while E1 had only tests reserved, though the integrator could grant production files (`MILESTONE-4-PARALLEL.md:41,57`). Scripted peers let successive waves pass without driving one real project through review. E1 simulated disconnection after driver acknowledgement (`desktop-two-route.test.mjs:280–287`), missing the earlier timeout that clears pending state (`codex-driver.ts:469–484`). My offline rerun counted one completion normally, two after dropping the first reply and deliberately retrying the same command ID.

### 3. Alpha sequence

Estimate **5–9 weeks** for one focused team with accounts and Windows access. Repair both OS gates, packages, bridge isolation and Electron defects (1–2 weeks). Allow 2–4 weeks for packaged T3 Codex on Windows. Persist dispatch intent, block uncertain retries and prove a Git worktree edit through streaming, approval, diff, revision, settlement, Undo and restart. Test denial and Stop separately. Add concurrent DeepSeek Harness via `dsh` and verify busy handling, resume, model switching and thread isolation (1–2 weeks). Require clean install, uncoached tray walkthrough and blind audit (1 week). Vendor resume failures can extend this indefinitely. Defer Linux distribution, other harnesses, remote browser, Clerk, relay, Android, cellular and FCM.

### 4. Owner decision

Record D14 before resuming. **May a packaged Windows build for one developer with two native harnesses qualify as private alpha before cross-device review works?** I recommend yes. Windows remains the reference under D13. Full M4 and Linux parity stay open.

## C · Discipline decisions at `85bb47b`

### Planning and proposed pages

- KEEP Limit unfinished integration — A0's missing round trip survived green waves. Allow one unfinished critical journey, assign authority across components and redirect capacity to its first failing step after a wave without progress. 17 governs proof per change and 19 handles stalled lanes. Neither tracks how long a journey stalls across successful lanes.
- DROP 24 Close the core loop before expanding — The priority survives above. A blanket platform ban would also block useful work like the Linux browser test that exposed the onboarding defect.
- MERGE INTO 17 — “Require opt-in, distinct identities and expiry checks for doubles, and fail visibly without a backend.” Stub quarantine (25) extends failure tests.
- MERGE INTO 14 — “Count only checks executed on the named OS and transport, and fail missing required jobs.” Platform parity (26) applies existing execution rules.
- MERGE INTO 17 — “Exercise both real endpoints against one versioned schema or shared vector.” Typed contracts (27) refine boundary tests.
- MERGE INTO 11 — “Derive summaries from one authoritative record per fact and proof level.” The state command covers discovery (28). Drop the arbitrary 40% threshold.
- MERGE INTO 05 — “Compare discovered and executed tests per target and fail unexplained omissions.” Existing mutation and floor rules cover tautologies and ratchets (29).

### Deferred candidates

- DROP Review and verify are two gates — The unread-merge incident required by `MAINTENANCE.md:50–54` remains unproved. 10 already requires diff inspection.
- MERGE INTO 11 — “Lint active examples for retired patterns and isolate historical commands from templates.” “The codebase is the prompt” extends existing discovery and lint guidance.

### Extensions

- MERGE INTO 03 — “Bind receipts to one build, thread, command, native turn and result, and reject a swapped receipt.” Same-event proof extends attribution.
- MERGE INTO 14 — “Drop requests before acceptance and replies afterward, restart, count receiver effects and block retries while uncertain.” This tests idempotency under failure.
- MERGE INTO 18 — “Preserve indexed observations and expire qualification when build, identity or environment changes.” Historical integrity already belongs here.
- MERGE INTO 10 — “Run each advertised entry point and compare its durable effects with the documented operation.” This verifies setup claims.
- MERGE INTO 07 — “Launch each locked package on a minimal target with only declared dependencies and verify parent-relative imports.” This extends artifact closure.
- MERGE INTO 16 — “Preserve caller isolation across bridges and deny unauthenticated access to bootstrap secrets.” Loopback is another trust boundary.
- MERGE INTO 17 — “Bind controls to one state owner and retire duplicate paths once replacement parity passes.” Cutover implements the existing single-path rule.
- MERGE INTO 20 — “Classify new hosts, bridges, credential stores and installers crossing trust boundaries as high risk before merge.” Existing audit timing applies.
- MERGE INTO 23 — “Check commit ancestry, artifact relevance and portable reproduction, and exclude pending capabilities from demos.” These validate existing card fields.
