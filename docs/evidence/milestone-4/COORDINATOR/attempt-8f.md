# Attempt 8f — Slice F, Codex two-native-thread resume

Build: `m4-linux`, revision `r11`. Assignment: Slice F / M4-02, M4-04 and M4-06 two-session resume.

## Checkout and scope

- Assigned base: current `main` tip `dcce5817e321d00693916f07f61f5af4b2f0f21b`.
- Available lane checkout: branch `lane-m4-F` at `2de3c3535b815d2c4aa94f68b286e6abc0d3f9a3`, one coordinator-receipt commit behind `main`. The intervening commit adds only `docs/evidence/milestone-4/COORDINATOR/attempt-8c-8d.md`; the Codex driver, stub and vector runner are identical at both revisions. Per the hard rule, this lane was not switched, merged or rebased. Checks below ran on the lane tree with the new uncommitted script.
- Only assigned paths changed: this receipt and `integrations/t3/drivers/codex/live-two-thread.mjs`. No commit, push or dependency change.
- Runtime: Linux, Node `v26.14.0`, installed Codex CLI `0.174.0` resolved as `/home/dev/.local/bin/codex`.

## Implementation

The live entry point resolves `CODEX_EXE` when supplied and otherwise searches `PATH`, then starts the existing local `codex app-server` through `CodexDriver`. It creates an empty temporary working directory and starts two local IDs there without selecting a model. Each harmless initial prompt carries a different random marker and prohibits tools. The first driver is stopped; a new driver resumes both recorded native IDs and requests each earlier marker without putting either marker into its follow-up prompt.

The validators require distinct local/native bindings, a completed native turn on the recorded thread, matching native turn IDs, the thread's own marker, and no marker belonging to the other thread. A duplicate-ID control fails before follow-ups. When both `thread/start` and `thread/resume` responses expose `model`, the script compares those native response fields; absent fields are reported as unavailable telemetry. Printed native thread and turn IDs are hashed. Each driver phase keeps its own per-thread cursors; no sequence continuity across driver restart is claimed.

`--offline-self-test` uses the real driver and app-server stub with a small deterministic continuity shim: it remembers the marker from each stub thread's first prompt and makes the stub answer a marker-free follow-up from that thread's saved context. The same result validators run against this path, plus controls for swapped persisted IDs, a duplicate ID before follow-up, and mutated model telemetry.

## Checks

`node integrations/t3/drivers/codex/run-vector-tests.mjs` — exit 0, 9 passed, 0 failed.

`node integrations/t3/drivers/codex/live-two-thread.mjs --offline-self-test` — exit 0. Output verbatim:

```text
OFFLINE SELF TEST (Codex app-server stub; no live requests)
PASS journey: distinct native threads resumed and each result contains only its own continuity marker
PASS control: swapped persisted native IDs rejected by native-thread and marker correlation
PASS control: duplicate native IDs rejected before follow-up turns
PASS control: mutated server model telemetry rejected by route comparison
RESULT: PASS (4 checks; no live requests)
```

Live probe attempted with the requested invocation:

```text
CODEX_EXE="$(command -v codex)" node integrations/t3/drivers/codex/live-two-thread.mjs
```

It exited 1 before app-server initialization. The app-server process exited with code 1 and reported: `Codex's Linux sandbox uses bubblewrap and needs access to create user namespaces.` Its startup also reported read-only filesystem errors while creating PATH aliases. No initialize RPC, native thread, turn or live request occurred. The script's `finally` path ran driver cleanup. No privilege escalation or environment workaround was attempted.

## Limits and next step

- Live two-thread native continuity is blocked by app-server startup in this Linux sandbox. Existing sign-in usability was not tested, and no live model telemetry or native IDs/turns were observed.
- The offline pass proves the validators and controls against the scripted stub path only; the continuity shim is not evidence that the live model retained context.
- The prior D1 single-thread journey was not repeated. The live M4-06 two-thread extension remains unqualified until the coordinator can run this probe where Codex app-server bubblewrap user namespaces are available.
- The implementation remains uncommitted and scoped to the two assigned files.
