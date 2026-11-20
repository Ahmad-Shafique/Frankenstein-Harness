# Build state

Package verification passed on clean candidate `a82f9628bc410ef574a223033626ffb941ab329f`. The packaged launcher supports coordinator-only startup, reuses a running coordinator, and recovers persisted state when the sign-in shortcut target starts a new coordinator. See docs/checkpoints/M5.md.

The package receipt is under `artifacts/evidence/M5/792b9ba9464045b4abca9600fbb57c8f`. On Windows with current-user named-pipe access, run `powershell -NoProfile -File eng/verify.ps1 -Scope Package` to repeat it.

The Release attempt under `artifacts/evidence/M5/7481922394ad46fa80fb110f939ee042` began on `ed23b46` and overlapped later commits. Use its logs for diagnostics and run `powershell -NoProfile -File eng/verify.ps1 -Scope Release` from a stable checkout for a release receipt.

Tray reopening and a real sign-in transition require an interactive Windows surface with taskbar access. The remaining release requirements are in `docs/RELEASE-STATUS.md`.
