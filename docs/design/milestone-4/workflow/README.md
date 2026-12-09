# Milestone 4 design workflow — annotated walkthrough

**Card V0 · attempt 01 · branch `m4/V0-01` · base `25b8100` · M4-plan-r5 · planning only.**
This folder turns the three planning proofs in [the visual brief](../README.md) into a walkthrough that
implementation cards **C1** (desktop UI), **N1** (Android UI) and **U1** (accessibility) can each consume directly.

Source of truth, in order: the [visual brief](../README.md) →
[MILESTONE-4.md "What changes on screen"](../../../MILESTONE-4.md#what-changes-on-screen),
["When a thread moves"](../../../MILESTONE-4.md#when-a-thread-moves) and
["Visual direction from the supplied graphics"](../../../MILESTONE-4.md#visual-direction-from-the-supplied-graphics)
→ the consolidated [contact sheet](../design-concepts-contact-sheet.jpg) (covering `review-light-dark.png`,
`model-picker-mobile.png`, and `android-review.png`; see [full-resolution source concepts](../README.md#full-resolution-source-concepts)).
Where this folder must choose a concrete value the proofs leave open, it says so and records the choice as a
proposal (see each file's "Open questions" and the receipt).

## Scope

The five required states — **empty**, **running**, **question/approval**, **review**, **disconnected** — specified for
**desktop and phone**, in **light and dark**, plus the model-picker sheet and the review sub-states (after settle,
since-you-last-looked, 200% text). Included: layout, exact components, eye order, thread-move behavior, persistence,
tokens, motion (incl. reduced motion), focus, reach and the accessibility strings. Not included: state-machine
internals (R1 owns read/undo state), notification copy (P1), driver/contract details (K0), implementation code.

## File map

| File | Answers | Consumed by |
|---|---|---|
| [states.md](states.md) | The five states on both devices, both themes: regions, eye order, components, thread-move table T1–T7, persistence | C1, N1, U1 |
| [tokens.md](tokens.md) | `--ch-*` semantic tokens: sampled palette, type, layout targets, motion, focus, web↔RN mapping, icons | C1, N1 (values), U1 (focus/motion) |
| [references-c1.md](references-c1.md) | Desktop geometry, sidebar sections + counts, hover card fields, header chips, composer recipient line, Changes/Activity/Plan/Readiness drawer, M4-05 checklist | C1 |
| [references-n1.md](references-n1.md) | Phone geometry, thumb zone, Since-you-last-looked, model sheet (handle/checkmark/search), touch host details, stacked actions at 200%, M4-16/18 checklists | N1 |
| [references-u1.md](references-u1.md) | Exact TalkBack/screen-reader strings, calm streaming + Jump to latest, focus return table, focus visibility, 48 dp/44 px targets, desktop keyboard map, reduced motion | U1 (and C1/N1 call sites) |
| [svg/](svg/) | Five annotated mockups (token names in comments): [desktop-review-light](svg/desktop-review-light.svg), [desktop-review-dark](svg/desktop-review-dark.svg), [desktop-empty-dark](svg/desktop-empty-dark.svg), [phone-review](svg/phone-review.svg), [phone-model-sheet](svg/phone-model-sheet.svg) | C1, N1, V1 (comparison base) |

## How each consumer reads it

- **C1**: [tokens.md](tokens.md) for values → [references-c1.md](references-c1.md) for geometry and inventory →
  [states.md](states.md) §2–§6 for the five states' desktop columns → `desktop-review-light/dark.svg` and
  `desktop-empty-dark.svg` as the composition target → apply U1's helpers per [references-u1.md](references-u1.md)
  (§2 strings, §4 focus return, §7 keyboard map).
- **N1**: [tokens.md](tokens.md) (Android column) → [references-n1.md](references-n1.md) for geometry, thumb zone and
  the model sheet → [states.md](states.md) phone columns → `phone-review.svg` and `phone-model-sheet.svg` as
  composition references → U1's §2/§3/§6 for announcements, Jump to latest, targets and names.
- **U1**: [states.md](states.md) §1 transition table (T1–T7) says *when* each behavior fires;
  [references-u1.md](references-u1.md) says *exactly how* (strings, mechanisms, probes). Focus/motion token behavior
  in [tokens.md](tokens.md) §4–§5.

## Acceptance hooks

**M4-05 (visual comparison, both themes)** — this folder is the "compared against" side:

- Capture the same completed thread at 1440×860 in light and dark; compare against
  `desktop-review-light.svg` / `desktop-review-dark.svg`: what the eye lands on first (clay primary → artifact +
  serif heading → selected rail row), transcript measure 65–78 ch, spacing around the result, icon consistency,
  single accent.
- Phone width: compare against `phone-review.svg` / `phone-model-sheet.svg`; select and dismiss a model and show the
  preserved draft.
- Empty/running/review/picker states vs the frame map in [states.md](states.md) §7 and the strategy's frame table.
- Theme toggle must preserve layout and focus (U1 §4). Mismatches: record specific defect + before/after captures in
  the consuming card's receipt; token value tuning goes through [tokens.md](tokens.md).

**M4-20 (uncoached walkthrough)** — evaluator goal (from the brief): "Continue yesterday's export from your phone,
ask for one change, then find the finished file on your PC." This folder predicts the paths that must survive an
uncoached pass: rail reason lines (**Ready for review / Approval needed / Question**) as the inbox's wayfinding, the
device name under the phone title and first in the hover card (host recognition after device switch), the artifact
pill + two review verbs as the "what finished / what next" pair, **Since you last looked** as the return marker.
Record hesitations, wrong host/action picks, lost reading positions and "cannot tell what finished" against the
relevant section here; V1 routes each defect to the card that owns it.

## Conventions

- Sample content (**Acme Studio, CSV export, Studio PC, Codex, Astra, verified.csv**) is placeholder illustration
  from the proofs; production content comes from the selected thread and its connected harness. The actual harness's
  own name is displayed when identifying the sender.
- Every numeric value traces to a named token ([tokens.md](tokens.md)); component code must not use raw hex/px
  values that a token covers.
- Changes to this folder are proposals through the integration owner (V0 owns `docs/design/milestone-4/workflow/`);
  C1/N1/U1 record adopted-vs-deviated in their receipts so V1 can diff intent against the packaged UI.
