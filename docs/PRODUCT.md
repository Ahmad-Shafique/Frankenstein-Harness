# Product brief

One page, refreshed at milestone close. Wave demos quote a line from here so the
business case is decided once, at the right altitude, instead of re-invented per
commit.

## The product

A Windows-first desktop harness that runs several AI coding agents side by side
behind one planner, with a review inbox on the desktop, in the browser and on
Android. You plan. Workers run. You review each result once, on whichever device
you are holding.

## The job it does

Parallel agents move the bottleneck from writing code to reviewing it. Copilot,
Claude Code, Codex and Kimi each hold their own session, their own queue and their
own output; the person supervising them becomes the integration point, tab-switching
between harnesses to decide what lands. The product's job is to make that
supervision cheap: one plan, several workers, one inbox, and a decision surface that
works on a phone in a lift as well as on the desktop.

## What distinguishes it

- **One planner over several harnesses.** Workers are peers, not sub-modes of one
  vendor; a run can change model mid-flight and hand its direction to a successor.
- **One review inbox across three surfaces.** Desktop, browser and Android review
  the same result, not three exports of it.
- **Runs that resume with receipts.** Verified Git integration, replay-safe
  commands and a durable journal, so an interrupted run can be picked up rather
  than restarted.

## Capability ledger

Append-only log of user-facing capabilities and remediation waves (R2).

| Wave | Date | Capability added for end user | Type (Capability / Remediation) | Proof |
|---|---|---|---|---|
| W1 (M4 baseline) | Pre-W2 | Review inbox scaffold; Android companion emulator install and cold launch | Capability | [`MILESTONE-4.md`](MILESTONE-4.md), [`N1/02`](evidence/milestone-4/N1/02/attempt-1.md) |
| W2 | 2026-12-09 | Remediation — no new user surface; protects inbox responsiveness and CI signal | Remediation | [`W2.md`](demo/W2.md), [`af07`](evidence/milestone-4/COORDINATOR/wave2/af07.md), [`af16`](evidence/milestone-4/COORDINATOR/wave2/af16.md), [`af21`](evidence/milestone-4/COORDINATOR/wave2/af21.md), [`af23`](evidence/milestone-4/COORDINATOR/wave2/af23.md) |
| W3 | 2026-12-10 | The review loop runs end to end on Linux without a Windows machine — thread, stream, settle, undo | Enabler | [`W3.md`](demo/W3.md), [`LX-01`](evidence/milestone-5/LX-01.md), [`LX-02`](evidence/milestone-5/LX-02.md) |
| W4 | 2026-12-10 | An installable Linux desktop: the same nine panels as Windows, tray-resident, from a reproducible package | Capability | [`W4.md`](demo/W4.md), [`LX-03`](evidence/milestone-5/LX-03.md), [`LX-04`](evidence/milestone-5/LX-04.md), [`LX-05`](evidence/milestone-5/LX-05.md) |

## Demoable today

- The Linux review loop (thread, stream, settle, undo) through the local
  Coordinator — [`W3.md`](demo/W3.md). A live Codex route through review is not
  claimed before S10.
- Android companion on an API 36 emulator: install plus two cold launches
  (signed receipt `N1/02`).
- The wave 2 remediation baseline: journal growth flat, tests that name failures,
  an 8.45 MiB clone, a clean worktree set — see [`W2.md`](demo/W2.md).
- Linux: the review loop end to end (thread, stream, settle, undo) — [`W3.md`](demo/W3.md).
- Linux desktop: all nine panels, tray-resident, installable from a `.deb` or a
  reproducible 107 MiB tarball — [`W4.md`](demo/W4.md). The window itself is
  unproven here (`PENDING-DESKTOP-SESSION`).

**Verification baseline:** 973 cross-platform Linux contract checks across five
suites plus static package and demo guards (`eng/verify-linux.sh` /
`eng/verify-all.sh`).

## Not demoable today

Packaged Windows desktop startup and native accessibility (`M4-05`, `M4-12`); a
physical phone on cellular (`M4-12`, `M4-15`, `M4-20`); identity, relay and FCM push
(`M4-13`, `M4-15`, `M4-19`); Claude sign-in (`M4-07`); ZCode pairing (`M4-10`); Kimi
acting as controller (`M4-09`); and the live Codex review route pending S10. These remain blocked on a mix of **remaining code
gaps** tracked in [`AUDIT-FINDINGS.md`](AUDIT-FINDINGS.md) — specifically `AF-01`
(local provider stub in `M4LocalTurnProvider`, missing `decision.resolve` / live
Stop wiring, and no unmocked desktop → bridge → coordinator E2E test) and `AF-10`
(Android `ui/src/components/**` excluded from `tsconfig.json` and overlay wiring
not yet landed) — alongside accounts, hardware, and deployed services.

## What M4 promises

M4 is the cross-device review milestone: the inbox exists on all three surfaces and
the same result can be reviewed from any of them. Until that loop is closed and
walked through uncoached on a real phone, everything before it is scaffolding.

## Owner decisions still open

1. **First user.** Is v1 for you alone, a small team, or an external buyer? It
   changes whether accounts and relay infrastructure are in scope at all.
2. **Is Android required for v1?** If desktop plus browser is the demo, the physical
   phone rows can be deferred without blocking a milestone close.
3. **Does "demoable" require the packaged Windows build?** If yes, `M4-05` is the
   gate for the first milestone demo; if a source-run desktop counts, it is not.
