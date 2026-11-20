# Build state

Package verification passed on d3c56c2. The packaged launcher supports coordinator-only startup and reconnects to the same coordinator. See docs/checkpoints/M5.md. No verification process is in flight.

## M5 · sign-in shortcut execution

On `build/sign-in-launcher`, extend `eng/test-package.ps1` to execute the saved Startup shortcut and verify it reopens the same persisted run after the coordinator stops. Use `eng/verify.ps1 -Scope Package` on Windows with named-pipe access. A Release baseline for `ed23b46` is in flight under `artifacts/evidence/M5/7481922394ad46fa80fb110f939ee042`.

Tray reopening and a real sign-in transition require an interactive Windows surface with taskbar access. The remaining release requirements are in `docs/RELEASE-STATUS.md`.
