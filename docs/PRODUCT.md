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

## Demoable today

- The review inbox flow with a live Codex route (route matrix: Codex proven;
  DeepSeek and Kimi partial; Claude and ZCode blocked on accounts).
- Android companion on an API 36 emulator: install plus two cold launches
  (signed receipt `N1/02`).
- 928 Linux contract checks and the five-suite gate, including the wave-demo guard.
- The wave 2 numbers: journal growth flat, tests that name failures, a 8.45 MiB
  clone, a clean worktree set — see [`W2.md`](demo/W2.md).

## Not demoable today

Packaged Windows desktop startup and native accessibility (`M4-05`, `M4-12`); a
physical phone on cellular (`M4-12`, `M4-15`, `M4-20`); identity, relay and FCM push
(`M4-13`, `M4-15`, `M4-19`); Claude sign-in (`M4-07`); ZCode pairing (`M4-10`); Kimi
acting as controller (`M4-09`). These need accounts, hardware or deployed services,
not more code.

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
