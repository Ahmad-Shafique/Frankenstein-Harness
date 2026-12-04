# Milestone 4 assignment ledger

**M4-plan-r5 · planning only.** Zero active claims. On an authorized build, one integration owner issues assignments against the [parallel work cards](../MILESTONE-4-PARALLEL.md). Record the owner and authoritative checkout or exchange location here when dispatch starts. Workers write their own attempt receipts and return them to that owner.

| Card / attempt | Actual assignee and host | Base SHA / contract SHA | Branch or bundle / reserved paths and device | State / tested SHA / integrated SHA | Receipt / blocker / next check |
|---|---|---|---|---|---|

Append one row per issued attempt. Record dependency readbacks and any shared-file grant when claiming. Use claimed, in progress, parked, ready to integrate, integrated, or retired for assignment state. Product acceptance is recorded separately in the [acceptance register](../MILESTONE-4.md#acceptance-register). Reassignment closes or parks the previous attempt and cites its checkpoint.

## Worker takeover record

Each worker keeps this short record in its own `docs/evidence/milestone-4/<card>/<attempt>/` receipt. The integration owner links that receipt in the ledger. Update the shared copy as the work progresses so that a different host can recover it.

| Record | What a replacement needs |
|---|---|
| Assignment | Card, attempt, assignee, base SHA, contract SHA, reserved paths and predecessor receipt if transferred. |
| Recoverable work | Reachable branch and work-in-progress commit, or retrievable bundle/patch with its base and any new files. Give its exchange location. Distinguish the last tested commit from later edits. |
| Current result | What already works, last command and working directory, actual result, remaining failure and exact next action. Link evidence from completed steps. |
| Runtime state | Device or test profile in use, native session/command references, pending side effects, and how to check their disposition. Include only non-secret identifiers. |
| Transfer | Integration owner confirms the artifact can be retrieved, records the new attempt and any resource transfer, then links both attempts. |
