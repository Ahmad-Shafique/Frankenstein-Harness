# Milestone 4 assignment ledger

**M4-plan-r5 · authorized build started 4 December 2026.** Integration owner and coordinator: ZCode direct mode on this host (`F:\Harnesses`). Integration target: local `main`. Base for all first-wave claims: `6d5e513` (`M4-plan-r5`). Workers write their own attempt receipts under `docs/evidence/milestone-4/<card>/<attempt>/` and return them to the owner, who records handbacks here and in the [acceptance register](../MILESTONE-4.md#acceptance-register).

| Card / attempt | Actual assignee and host | Base SHA / contract SHA | Branch or bundle / reserved paths and device | State / tested SHA / integrated SHA | Receipt / blocker / next check |
|---|---|---|---|---|---|
| K0 / 01 | ZCode worker 1, this host | 6d5e513 / — | `m4/K0-01` / `docs/contracts/m4/`, `src/Core/M4/Contracts/`, `tests/fixtures/m4/contracts/` | claimed | Receipt: docs/evidence/milestone-4/K0/01/ · Next: publish contracts v1 + contract check |
| A0 / 01 | ZCode worker 2, this host | 6d5e513 / — | `m4/A0-01` / `integrations/t3/host/`, `src/Desktop/M4/Host/`; vendor T3 checkout outside product tree at `F:\Harnesses\vendor\t3code`. Integration-owner grant recorded retroactively for `src/Desktop/Program.cs` (T3 host entry), `Desktop.csproj` + `packages.lock.json` (WebView2 dependency) | integrated / c63d444 / 39d084f | Receipt: docs/evidence/milestone-4/A0/01/attempt-1.md · Build 0/0 on integrated tip; live bridge round trip (hello/settle/restart/dark/send) with 5 smoke captures; driver observations for D1-D3 in MODULE-MANIFEST.md; C1 note: ThreadSettlementService auto-settle needs B1's pending-review hold on top |
| N0 / 01 | ZCode worker 3, this host | 6d5e513 / — | `m4/N0-01` / `integrations/t3/android/build/` | integrated / 8342516 / 45b83ae | Receipt: docs/evidence/milestone-4/N0/01/attempt-1.md · Identity `com.customharness.mobile`, signing → F:\Tools\android\keystore, notifications mapping, JDK 17 + SDK platform-36/build-tools installed under F:\Tools. Blocked: emulator image (~1.6 GB) or physical device for cold launch; NDK/CMake + first prebuild at N1 |
| V0 / 01 | ZCode worker 4, this host | 6d5e513 / — | `m4/V0-01` / `docs/design/milestone-4/workflow/` | integrated / e3d721f / 2e7bda8 | Receipt: docs/evidence/milestone-4/V0/01/attempt-1.md · Walkthrough + tokens + 5 SVGs + C1/N1/U1 refs accepted; open questions recorded for consumers |
| QK / 01 | ZCode worker 5, this host | 6d5e513 / — | receipt only / QK attempt receipt; Kimi 3.2.29 **Work** desktop installed per-user (`C:\Users\Daemon\AppData\Local\Programs\Kimi`), closed after probe | integrated / a72a79e / 0ea325f | Receipt: docs/evidence/milestone-4/QK/01/attempt-1.md · Remote Control enabled by default but live round-trip blocked on signed-in account + membership tier; D4 probe steps ready; Kimi ACP adapter targets the separate Code CLI runtime |
| QZ / 01 | ZCode worker 6, this host | 6d5e513 / — | receipt only / QZ attempt receipt | integrated / 2b18b7c / ef639b3 | Receipt: docs/evidence/milestone-4/QZ/01/attempt-1.md · Product is **ZCode 4.1.2 (4.1.2.11125)** (plan said 4.0.0). Remote Control = D5 first route; needs authenticated Z.ai account + user pairing approval + third-party-programmatic-access decision. Bot Channel fallback is yolo-only (no approval routing). D5 probe steps ready |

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
