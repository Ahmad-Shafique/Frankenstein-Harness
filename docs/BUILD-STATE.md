# Build state

The implementation repository is C:/Users/User/Desktop/Harnesses/custom-harness. Quick passed on clean candidate 115be885f638ccd8c78b5decff60077c41c791d6. M0 through M4 receipts track open acceptance checks.

## Resume M4-INTEGRATION-RECOVERY

Persist an integration intent before updating the ref. On restart compare the observed ref to the recorded prior revision and candidate. Verify process termination before and after the update, resuming the existing run without publishing a duplicate integration. Add evidence for uncertain or divergent refs.

Live DeepSeek verification requires an explicitly configured Windows credential and provider entitlement. No verification process is in flight. Run & ./eng/verify.ps1 -Scope Quick -Milestone M4 from regular same-user Windows PowerShell to exercise the current-user pipe.

Active branch build/m4-ref-recovery. Verify both ref update crash boundaries and divergent refs.
