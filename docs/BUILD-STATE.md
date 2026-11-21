# Build state

All 36 automated Release commands passed on clean candidate `2c728a20ff08d9fbf5bc70abb56f78e582bf791f`. Release exited with a blocked receipt because the full runbook checklist is still open. No verification process is in flight. See docs/checkpoints/M5.md.

The package and Release receipt are under `artifacts/evidence/M5/1e2b126662de46dc8548d87a02b2646f`. On Windows with current-user named-pipe access, run `powershell -NoProfile -File eng/verify.ps1 -Scope Release` from a stable checkout to repeat the automated checks.

The earlier Release attempts under `artifacts/evidence/M5/7481922394ad46fa80fb110f939ee042` and `artifacts/evidence/M5/4028da92d3274d5b86568f59f0b4ff41` are diagnostic only. The first exposed a null process exit code under Windows PowerShell. The second stopped when the verifier detected the commit change for that fix.

Tray reopening and a real sign-in transition require an interactive Windows surface with taskbar access. The remaining release requirements are in `docs/RELEASE-STATUS.md`.

## M3 · desktop project model pickers

The desktop project model pickers passed interactive fixture verification. The M3 suite passed all 15 commands on clean commit `668a4e913ff73962d5f04c246dffd313967ae416`. Rerun with `powershell -NoProfile -File eng/verify.ps1 -Scope Milestone -Milestone M3`. See `docs/checkpoints/M3.md`. The next model configuration slice is application defaults inherited by project and run profiles.

## M3 · application model defaults

On `build/application-model-defaults`, persist application defaults, apply project overrides per role, and capture the effective profile at launch. Verify settings recovery and route attribution through the Windows project-launch test and the M3 suite.
