# Build plan revision history

This log covers the strategy and runbook for [Milestone 3](MILESTONE-3.md) and [Milestone 4](MILESTONE-4.md). Append an entry whenever either plan changes. Commit both plan versions as a set with this log and the published revision pointer in [build state](BUILD-STATE.md). Each publication uses a unique commit subject equal to its revision label. On rollback publish another entry and reconcile affected claims with the launcher.

## M3-plan-r1 · 30 November 2026, 15:29 UTC · strategist

| Field | Publication |
|---|---|
| Previous version | `ba9e0bd66c1b486786f483de71dc56eec769a7cd:docs/MILESTONE-3.md` is the prior published single plan (11 open rows). The user's subsequent uncommitted T3 v0.1.13 source note is retained in r1. The previous revision contained no separate tactical runbook. |
| New version | `M3-plan-r1` versions both documents together. Resolve the commit with `git log -1 --format=%H --grep='^M3-plan-r1$' -- docs/BUILD-PLAN-CHANGES.md`; use `git show <sha>:docs/MILESTONE-3.md` and `git show <sha>:docs/BUILD-RUNBOOK.md` to read that pair. |
| Changes and rationale | The installed Software Build skill defines a separate owner, strategist and launcher, two job readbacks, per-worker goals and crash-safe shutdown. Replaced the hourly combined profile, supplied slice ownership and checks, and published a durable decision register. [D01](BUILD-DECISIONS.md) |
| Product evidence and scope | Preserved M3-01 through M3-11, previous acceptance evidence and the T3 release pin. Added M3-12 through M3-14 for local sessions, same-run model switches, Git change review and the desktop UX. The strategy links exact upstream adapter, reconnect and worktree code and the DeepSeek desktop reference. [D02](BUILD-DECISIONS.md) |
| Affected work and review | S01–S04 use the revised supervisor rules. S12, S13, S14a and S14b cover the desktop changes. At the next review inspect the local implementation receipts, two-run replay, next-turn model switch, Git fixture and packaged WPF observations. Use the two-job mock-host drill to verify setup/closure independently. A later plan reversal must preserve the three workspace acceptance IDs and recorded results unless a user decision changes scope. |

## M3-plan-r2 · 30 November 2026, 15:32 UTC · strategist

| Field | Publication |
|---|---|
| Recoverable versions | r1 is `07785ad97f62ca4972c6a4347da19d26fd46e2c0`. Find r2 with `git log -1 --format=%H --grep='^M3-plan-r2$' -- docs/BUILD-PLAN-CHANGES.md`. In either revision, retrieve the pair using `git show <sha>:docs/MILESTONE-3.md` and `git show <sha>:docs/BUILD-RUNBOOK.md`. |
| Change and decision | The user requested a handoff that supports both Codex with Astra/Luna and other coding assistants. The strategy links the two execution modes. The runbook adds direct assignment and capability reporting, portable claims, evidence and checkout discovery. AGENTS.md supplies the copyable handoff linked from the README. [D03](BUILD-DECISIONS.md) |
| Impact and verification | S12/S13/S14a can hand back work under their existing checks. S14b collects their results and any packaged observations. Existing claims retain their criteria. Verify in a fresh Git checkout that the handoff resolves, each acceptance ID maps to a slice, and both plan versions are retrievable. A host without native goals can use a recorded, independently verifiable assignment. |

## M3-plan-r3 · 30 November 2026, 15:34 UTC · strategist

| Field | Publication |
|---|---|
| Recoverable versions | r2 is `3bad231ed5f2d3a01914a8a5b92a11f665aa26f1`. Find r3 with `git log -1 --format=%H --grep='^M3-plan-r3$' -- docs/BUILD-PLAN-CHANGES.md` and use the two `git show` commands above. |
| Change and decision | The user clarified that the current task is plan only. The strategy, tactical runbook, handoff and current state now identify a future explicit build request as the starting point for execution. [D04](BUILD-DECISIONS.md) |
| Impact and verification | All fourteen rows remain open for a future build. The handoff records zero active implementation claims and zero build-owned schedules. Verify the Markdown links, slice coverage and recoverability of the plan versions from the delivered Git revision. |

## M4-plan-r1 · 3 December 2026

First publication of the [M4 strategy and acceptance register](MILESTONE-4.md) and [M4 runbook](MILESTONE-4-RUNBOOK.md) against local baseline `a4ed7a1`. The main T3 source pin, named reference frames, five native harness targets, return-to-review semantics, signed-in remote device journey and hover metadata are recorded with 14 open acceptance rows. [Decisions D05–D08](BUILD-DECISIONS.md#milestone-4--3-december-2026)

Find this revision with `git log -1 --format=%H --grep='^M4-plan-r1$' -- docs/BUILD-PLAN-CHANGES.md`. To recover the pair use `git show <sha>:docs/MILESTONE-4.md` and `git show <sha>:docs/MILESTONE-4-RUNBOOK.md`. Publishing the plan authorizes no product execution.

## M4-plan-r2 · 3 December 2026

The user asked how the supplied graphics change the experience. Added a [visual brief](design/milestone-4/README.md), original light/dark desktop review and phone picker concepts, measured source colors, and explicit icon, typography and screenshot checks to M4-05 and slice C. The same 14 acceptance rows remain planned. The source archives are identified in the runbook and the concept PNGs travel with this revision. The previous planning commit is `5f613cb`. Find this publication with `git log -1 --format=%H --grep='^M4-plan-r2$' -- docs/BUILD-PLAN-CHANGES.md`.

## M4-plan-r3 · 4 December 2026

The user confirmed planning only and made native Android, desktop-to-phone continuity and visual usability explicit. [D09](BUILD-DECISIONS.md#milestone-4--3-december-2026) records the scope. Added a [pinned T3 mobile source map](MILESTONE-4.md#android-source-reuse-and-everyday-control), an [Android review proof](design/milestone-4/README.md#one-handed-android-review), six acceptance rows M4-15–M4-20 and corresponding N/R/U/P/V tasks. Closeout now requires a Windows package, signed Android APK, evidence of cellular handoff, private and selective alerts, and an observed two-device design walkthrough. Added the [parallel execution plan](MILESTONE-4-PARALLEL.md) and [single-writer assignment ledger](checkpoints/M4-ASSIGNMENTS.md) so the user can assign non-overlapping work to any models, beginning with six independent cards. D10 records this coordination decision. All 20 rows are planned. Planning revision r2 is `d29acf0`. Resolve r3 with `git log -1 --format=%H --grep='^M4-plan-r3$' -- docs/BUILD-PLAN-CHANGES.md`.

## M4-plan-r4 · 4 December 2026

Reconciled the parallel handoff with the [M3 closeout](MILESTONE-3.md#acceptance-register) recorded on local main during this planning pass. Docker, WSL and physical lock evidence brought the baseline to 14/14 at `62e7c04`. The 21 M4 work cards and 20 planned acceptance rows carry forward. The prior publication is `bf6b36f`. Resolve the current revision with `git log -1 --format=%H --grep='^M4-plan-r4$' -- docs/BUILD-PLAN-CHANGES.md`.

## M4-plan-r5 · 4 December 2026

Made design, aesthetics and ease of use the explicit milestone priority. V0 starts in the first wave, the first working screens are reviewed, and the final visual and usability checks remain M4-05 and M4-20. Documented how a worker [moves to another ready card](MILESTONE-4-PARALLEL.md#move-to-the-next-ready-card) and how another worker [resumes an interrupted attempt](MILESTONE-4-PARALLEL.md#resume-after-interruption) using the [portable takeover record](checkpoints/M4-ASSIGNMENTS.md#worker-takeover-record). Revision r4 is `4efbbcc`. The 21 cards, six initial assignments and 20 planned acceptance rows carry forward.

## M4-plan-r6 · 4 December 2026

The planning editor applied [D11](BUILD-DECISIONS.md) to the strategy, runbook, parallel assignments, ledger instructions and handoff. The user replaced the one-card dispatch rule recorded in `20193d7` with a default of two concurrent executor threads per assigned AI and user-requested fixed or weekly-paced targets. Reconcile existing attempts on the next authorized resume. The 21 card definitions, 20 acceptance rows and issued attempts carry forward from r5 (`6d5e513`) and the subsequent build ledger. Recover this publication with `git log -1 --format=%H --grep='^M4-plan-r6$' -- docs/BUILD-PLAN-CHANGES.md`.

## M4-plan-r7 · 4 December 2026

Applied [D12](BUILD-DECISIONS.md) to the strategy, runbook, work cards and build handoff. The acceptance register now records partial results and missing proof at merge. UI handbacks include inspection of actual captures and early walkthroughs. The ledger owns current review outcomes and retry triggers. A verified recovery bundle covers D2/01. Existing claims, card dependencies, acceptance criteria, cadence and worker settings carry forward. Previous plan `1aef391`, intervening build baseline `c615322`. Resolve this publication with `git log -1 --format=%H --grep='^M4-plan-r7$' -- docs/BUILD-PLAN-CHANGES.md`.
