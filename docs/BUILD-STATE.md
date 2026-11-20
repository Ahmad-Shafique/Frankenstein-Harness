# Build state

Windows M4 passed on 8569d5c3fae4b07555f6056d90cf7c719487885c. Four export and import publication crashes preserved the candidate and resumed the original run. The export cases retain the pending importer draft and the import cases retain the accepted exporter. See docs/checkpoints/M4.md. No verification process is in flight.

## Resume release work

Recover a committed but unpublished parallel worker candidate. Journal the candidate before removing its worker worktree and verify its recorded commit during restart. Exercise reverse ordering with import publishing while a completed exporter still awaits integration. Confirm that neither worker repeats its model turn or settled tool action. Track remaining release requirements in docs/RELEASE-STATUS.md.
