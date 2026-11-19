# Build state

The local implementation repository is C:/Users/User/Desktop/Harnesses/custom-harness. Main includes the M0 offline catalog, M1 background prototype, and M2 scheduler and Git integration primitives. Quick passed through candidate `475fd5b5b966650d43d5653a8b269b5ee060c14a`. The M0 through M2 receipts identify the outstanding acceptance checks. The release remains open.

## Resume M2-CSV-DISPATCH

Create a task branch from main and wire the validated queue and Git integration into a coordinator-driven offline CSV run. Acceptance is an observed sequence where format integrates before two workers start in separate worktrees, the workers overlap, the final dependent check sees both accepted changes, and an injected regression leaves the accepted ref unchanged.

No verification process is in flight. Run `& ./eng/verify.ps1 -Scope Quick -Milestone M2` from a regular same-user Windows PowerShell process. The execution sandbox denies the Windows pipe test, which passed outside it. Preserve the same ACL for the application.

Active branch build/m2-dispatch. Implement the CSV coordinator command, then verify overlap and ref retention via Quick.
