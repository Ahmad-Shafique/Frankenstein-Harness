# Build state

Milestone M4 passed on 899c6b449552b2d834fa1d7c312f7a7a52ef2680. The Windows checked-edit crash test exercised both sides of the final ref update through the public CLI and a restarted coordinator. The M4 receipt links its run manifest. No verification process is in flight.

## Resume release work

Extend the critical-policy mutation suite in eng/test-policy-mutations.ps1 to cover the runbook replay and overlapping token-category rules. Feed the M4 accounting fixture its included cache and reasoning counts and verify one durable observation and 210 known tokens after restart. Run & ./eng/verify.ps1 -Scope Policy on a clean candidate. Track broader gaps in docs/RELEASE-STATUS.md.
