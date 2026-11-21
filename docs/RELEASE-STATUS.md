# Release acceptance status

The Windows package has a verified offline smoke test. The full release checklist remains open. See the original criteria in section 9 of HARNESS-HANDOVER.md and the milestone receipts for supporting evidence.

| Runbook item | Evidence on hand | Remaining verification |
|---|---|---|
| Mid-run steering | M2 through M4 pipe tests record delivery and carry a correction to a replacement worker. | Tray interaction and recovery between replanning and message acknowledgement. |
| Usage arithmetic and attribution | M2 ledger verifies operation and attempt counts, replay, throttling, 210 known tokens, and unknown usage after reopen. | M5 verifies grouped usage and report and status payload parity. Streaming replay, interactive usage display, and currency reconciliation remain open. |
| Commands as an entry point | M1 through M4 tests cover goal, status, usage, steering, model switches, and command replay. | The command Gherkin scenario passed through the Windows pipe. Direct tray reconnect remains open. |
| Background lifetime | M5 interactive test verified progress with the window hidden and after terminating the dashboard, then showed the same completed run in a fresh dashboard. | Reopen directly from the tray. |
| Catalog parity across roles | M0 tests pagination and duplicate display names. M3 verifies shared pickers, live withdrawal, manual imports, automatic discovery at setup and startup, and simulated completion for all roles on a manual connection. | Credentialed discovery and live provider role combinations. |
| Configurable models | M3 tests queued and next-turn changes. Project settings override application defaults per role, and Windows pipe tests verify launch snapshots and restart persistence. | Capability handling and profile revision history. |
| Live handoff | M3 transfers a draft and tool action identity across a switch. | General tool calls, planner change after task creation, and live provider switches. |
| Parallel correctness | M2 verifies overlapping worktrees, prerequisite ordering, and rejection of the combined regression. | Conflict repair integrated with model-backed execution. |
| Concurrency range | M2 exercises admission at every limit, including a one-slot reviewer transfer. | M5 verifies live changes, persistence, and protocol errors. Dedicated UI controls and validation remain open. |
| Crash recovery | M4 tests both sides of file and final ref effects. A coordinator process crash after simulated provider dispatch preserves the unanswered attempt and its reservation. | M4 also verifies format prerequisite publication on both sides of the ref update. Export-first publication recovery passed on both sides of each ref update. Import-first recovery also retained a committed but unpublished exporter. The unpublished exporter survived Git pruning. Live-provider reconciliation remains open. |
| Operational control | M4 tests pause, resume, process cancellation, scoped denial, and synthetic token budgets. | The abrupt coordinator exit fixture verified descendant termination and recovery. Live charge reconciliation remains open. |
| Windows lifecycle | M5 tests unpacked binaries and executes the target and arguments stored in an isolated Startup shortcut. The new coordinator recovers the same persisted run. | Run the shortcut through Windows sign-in and exercise account and power transitions and a separate Windows profile. |
| Provider evidence | M2 verifies the DeepSeek HTTP contract with a local fixture. | Credentialed discovery, completion, and role capabilities. |
| Checkout and secrets | M2 checks the fixture checkout and M4 verifies cancellation cleanup. | M5 preserves pre-existing edits through selection and launch. Cross-user pipe isolation in a separate Windows profile remains open. |

Release also requires critical-policy mutation evidence, executable acceptance coverage, and a verified handover bundle.
