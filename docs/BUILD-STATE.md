# M4 current snapshot at `4c09bc2`

This is the compact state recorded at the lane's base revision, 8 December 2026. Older resumptions remain in Git history; this file does not create a new worker claim.

## Acceptance and gates

- The register has 20 rows: 1 accepted, 16 partial and 3 open/owned. M4-08 is the accepted row.
- The published Linux contract battery is 207 default, 502 M4 contracts, 51 threads, 34 reading and 74 environments: 868 checks across five suites. The last published broad M4 run recorded 34/34 commands on `bf0974d`; see the assignment ledger for the candidate receipts.
- The Windows-targeted desktop compiles on Linux. That does not establish packaged WPF startup, native keyboard behavior, OS high contrast or scaling.
- The signed Android receipt records an API 36 emulator install and two cold launches. A physical phone cross-device journey is still unproven.

## Route state and blockers

The route matrix records Codex as proven, Claude and ZCode as blocked, and DeepSeek and Kimi as partial. These are route observations, separate from acceptance-row status.

- M4-05 still needs a targetable packaged Windows UI for visual and keyboard review, OS high contrast/scaling, and the phone picker.
- M4-07 needs an eligible Claude Code sign-in. M4-09 needs a supported harness-controlled Kimi route and reconnect/repeat evidence.
- M4-11 needs the live cross-route interleaved decision/review/reconnect journey. M4-12 needs one same-revision desktop package and signed APK with the remaining route and device evidence.
- M4-13/M4-15/M4-19 need configured identity/relay/FCM services, enrolled accounts and device checks. M4-20 needs an uncoached desktop/phone walkthrough.
- C1/10 is recorded as a bounded packaged keyboard recheck in the ledger; this checkout contains no result receipt for it.

## Resume actions

1. Reconcile the shared assignment ledger before treating any recorded claim as active.
2. Run the smallest relevant Linux checks, then the combined gate for an integrated candidate. Use `bash eng/verify-linux.sh` as the fast Linux gate.
3. Use a Windows runner for packaged desktop smoke and native accessibility checks. Keep unavailable account, relay, FCM and device observations pending; continue independent source and contract work.

See the [acceptance register](MILESTONE-4.md), [tactical runbook](MILESTONE-4-RUNBOOK.md), [route matrix](contracts/m4/route-capability.json) and [assignment ledger](checkpoints/M4-ASSIGNMENTS.md).
