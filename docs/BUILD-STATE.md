# Build state

Milestone M4 passed on 7551789349fe9af05b13a7cf0ca7c0c235cb9d56. Coordinator restart preserves the unresolved provider attempt and avoids redispatch. See docs/checkpoints/M4.md for the process test, request count, and retained budget. No verification process is in flight.

## Resume release work

Recover publication of an intermediate CSV candidate. Review CodingRun and CsvCodingFixture together with the final-ref crash scenarios in eng/test-steering.ps1. Keep the completed prerequisite and resume only outstanding tasks after restart. Verify the ref on both sides of publication and that the same task is accepted once. Track broader gaps in docs/RELEASE-STATUS.md.
