# Wave demos

A receipt proves a slice to a gate. It does not prove it to a person. This folder
is the rendering layer: what the wave changed, why anyone should care, and what it
looks like, in under two minutes of reading.

## Cadence

- **Slice / merge** — one line in the wave log: what landed, commit, checks. No
  demo, no narration.
- **Wave** (2–5 slices, roughly a day of lanes) — one `W<N>.md` in this folder plus
  at least one rendered artifact under `docs/demo/w<N>/`. Written at wave close by
  the coordinator, from artifacts the lanes already produced.
- **Milestone** — refresh [`docs/PRODUCT.md`](../PRODUCT.md): who it is for, what is
  demoable today, what is not. Plus a recorded 5-minute walkthrough of two journeys
  run end to end. Recording, not screenshots; it proves the thing runs.

## Owner brief (R3)

Every `W<N>.md` opens with an `## Owner brief` section (maximum 12 non-empty lines,
≤140 words) containing:

- What changed for the user or what risk was retired, in plain language.
- One visual artifact pointer (`w<N>/...`).
- One wave-cost line: lanes, wall clock (if measured, or `not measured`), M4
  acceptance rows moved, and audit findings closed.

## Card anatomy (R1, R4)

One card per slice, maximum 200 prose words (320 total words including tables),
always in this exact order:

1. **Why.** The person and the job it unblocks, in one sentence (quoting a bullet
   from [`docs/PRODUCT.md`](../PRODUCT.md)). Not the module, not the defect class —
   who can now do what.
2. **See it.** One artifact: screenshot, short capture, or for work with no
   user-visible surface a measured before/after table or chart. Every card owes
   one. **R4 (journey visual):** user-facing waves owe a before/after journey
   visual or timeline; implementation charts (such as
   `w2/af07-receipt-growth.png`) belong in an `## Engineering appendix` unless
   paired with a user-latency measurement.
3. **Delta.** **R1 (user-unit headline):** `Delta` must open with a user-unit
   figure (seconds, taps, concurrent clients, failures avoided, or clone MiB for
   contributor hygiene). If none exists, the first token of `Delta` must be
   `User impact: not measured` paired with a mandatory `**Protects.**` sentence
   for remediation-only waves. Every card must include an explicit Markdown link to
   its lane receipt under `docs/evidence/...` and its 7-to-40-char commit SHA.
4. **Protects.** Mandatory for remediation-only cards whose `Delta` starts with
   `User impact: not measured` (naming the user or CI guarantee preserved and
   quoting one bullet from [`docs/PRODUCT.md`](../PRODUCT.md)).
5. **Still not true.** The honest boundary. `PENDING-WINDOWS`, unproven device,
   row still partial, work deliberately deferred.

Every UI or runtime wave must also include one runnable command in `## Reproduce`
that launches or replays the changed journey.

`bash eng/check-demo.sh` enforces the shape across all `docs/demo/W<N>.md` files:
the `## Owner brief` budget, field order and ≥6-word field bodies, word budgets,
resolving artifacts and media, lane receipt links + commit SHAs, and matching rows
in [`docs/PRODUCT.md`](../PRODUCT.md)'s `## Capability ledger` (**R2**). It runs
inside both `eng/verify-all.sh` and `eng/verify-linux.sh`.

## Rules that keep it honest

- **Numbers come from receipts.** Every figure cites the lane receipt it was read
  from. If a number is not in a receipt, it is not in the card.
- **Business case at milestone altitude.** The Why line is decided once per
  milestone in PRODUCT.md; cards quote a bullet from it. Re-inventing strategy per
  commit is how demos turn into marketing.
- **Internal-only waves still owe a visual.** A refactor that cannot be photographed
  gets a chart or a table. "It's just internals" is not an exemption.
- **Never present the gate as the product.** "928 checks pass" is evidence, not a
  deliverable. Say what a user can do now, then cite the gate.
- **A blank Why line is a scope problem.** If the card cannot say who benefits, the
  slice should be re-examined before the next wave starts.

## Anti-patterns seen in practice

- A commit message as a demo (`O(1) receipts, off-lock snapshots, bounded pool`) —
  true, unreadable, and indistinguishable from no work at all.
- A screenshot with no caption — the reader cannot tell what changed or whether it
  is good.
- A delta that reports a total instead of a difference: `928 checks pass` says
  nothing about what this wave did.
- A demo that skips the limits. The limit is the first thing a careful reader looks
  for, and its absence costs more trust than the limit would.
