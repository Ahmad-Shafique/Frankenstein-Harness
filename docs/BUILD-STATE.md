# Build state

All 36 automated Release commands passed on clean candidate `2c728a20ff08d9fbf5bc70abb56f78e582bf791f`. Release exited with a blocked receipt because the full runbook checklist is still open. No verification process is in flight. See docs/checkpoints/M5.md.

The package and Release receipt are under `artifacts/evidence/M5/1e2b126662de46dc8548d87a02b2646f`. On Windows with current-user named-pipe access, run `powershell -NoProfile -File eng/verify.ps1 -Scope Release` from a stable checkout to repeat the automated checks.

The earlier Release attempts under `artifacts/evidence/M5/7481922394ad46fa80fb110f939ee042` and `artifacts/evidence/M5/4028da92d3274d5b86568f59f0b4ff41` are diagnostic only. The first exposed a null process exit code under Windows PowerShell. The second stopped when the verifier detected the commit change for that fix.

Tray reopening and a real sign-in transition require an interactive Windows surface with taskbar access. The remaining release requirements are in `docs/RELEASE-STATUS.md`.

## M3 · desktop project model pickers

On `build/desktop-model-pickers`, expose the coordinator catalog and saved project profile to all three desktop role pickers. Acceptance is one atomic profile save with an ordered worker pool, exact route IDs, a replay receipt, and persistence across coordinator restart. The affected paths are the pipe protocol, journal, desktop, and pipe verification script. Run `powershell -NoProfile -File eng/verify.ps1 -Scope Quick`.
