# V0 attempt 01 receipt — design workflow walkthrough

- **Card:** V0 (design workflow) · **Attempt:** 01 · **Plan:** M4-plan-r5
- **Base:** `25b8100` ("Issue M4 wave-1 claims (K0/A0/N0/V0/QK/QZ attempt 01)") on branch `m4/V0-01`
- **Worktree:** `F:\Harnesses\m4-V0-01`
- **Write area used:** `docs/design/milestone-4/workflow/` (+ this receipt). Nothing else modified.
- **Mode / assignee:** planning-only card; no code, no live checks required by Runbook V for this slice.
- **Inputs read:** [visual brief](../../../../design/milestone-4/README.md); MILESTONE-4.md sections "What changes on
  screen", "When a thread moves", "Visual direction from the supplied graphics", acceptance register; the three
  planning proofs (viewed); MILESTONE-4-PARALLEL.md card rows for V0/C1/N1/U1/R1; Runbook slices V/U/C/N.

## Deliverable inventory and brief-requirement mapping

| Deliverable | Brief / strategy requirement it satisfies |
|---|---|
| `workflow/README.md` | Index + consumption map for C1/N1/U1; acceptance hooks for M4-05 visual comparison and M4-20 uncoached walkthrough (brief §"Cross-device design review", §"Visual acceptance") |
| `workflow/states.md` | "Turn the three design proofs into a walkthrough of empty, running, question, review and disconnected states" (V0 row, MILESTONE-4-PARALLEL.md); specifies desktop+phone, light+dark (brief: "paired light/dark designs for an empty thread, a running reply, a completed result awaiting review and a model picker"); lifecycle table T1–T7 from "When a thread moves"; persistence rules ("Keep the thread, scroll position and unsent draft…") |
| `workflow/tokens.md` | Sampled palette `#FAF8F4/#FFFFFF`, `#252623/#30302E`, ChatGPT `#F5F5F5` bubble reference; one clay accent for decision/focus/selection; quiet neutrals; status as text labels; code/diff colors; 16/24 type + restrained serif completion headings; 240–280 px rail, 65–78 ch measure, narrow drawers, 44 px/48 dp targets; motion + reduced motion; focus treatment; icon delivery from pinned T3 family (brief §"Where the graphics came from", strategy layout targets) |
| `workflow/references-c1.md` | Desktop layout geometry + component inventory: sidebar sections with counts, hover card fields in order (device name first → workspace → harness/model → status), composer recipient line, Changes/Activity/Plan/Readiness drawer (strategy sidebar/right-workspace table, signed-in-devices hover-card contract, M4-14) |
| `workflow/references-n1.md` | Phone layout: one-handed thumb zone, Since-you-last-looked divider, model sheet with grab handle/checkmark/search + harness & device identity, stacked actions at 200%, 48 dp targets, keyboard/draft preservation (brief §"Phone model picker", §"One-handed Android review" table, M4-16/18) |
| `workflow/references-u1.md` | TalkBack one announcement per transition with exact strings ("CSV export is ready for review."), Jump to latest, focus return, reduced motion, focus visibility both themes, desktop keyboard map (brief table row 1, M4-17/18, Runbook U) |
| `workflow/svg/desktop-review-light.svg` | Review state, light: compact right-aligned user bubble, open serif reply on canvas, artifact row, clay "Mark reviewed & settle" + outlined "Request changes" + copy/overflow, anchored composer, quiet rail with Needs attention/Working/Settled |
| `workflow/svg/desktop-review-dark.svg` | Same in dark: charcoal canvas + raised composer/surface hierarchy, moon control |
| `workflow/svg/desktop-empty-dark.svg` | Empty state: one small harness-owned graphic, short serif heading, composer as primary control, quiet rail (strategy: "single small harness-owned graphic on the empty state") |
| `workflow/svg/phone-review.svg` | One-handed review: device under title, Since-you-last-looked divider, stacked clay primary/outlined secondary/reply in thumb zone, gesture clearance |
| `workflow/svg/phone-model-sheet.svg` | Model sheet: scrim + recognizable thread behind, grab handle, dismiss X, "Select model", "Codex · Studio PC", search, single clay checkmark, plain-language footnote |

All five SVGs are clean vector, no external images, token names in comments, each well under 40 KB.

## Design decisions made where the proofs were open

1. **Clay accent split:** light `#C15F3C` (sampled from the proof's primary button), dark lifted to `#D97757` for
   4.5:1 with white text on the charcoal canvas.
2. **User bubble on warm canvas:** ChatGPT's `#F5F5F5` is a cool neutral; warmed to `#EFEAE1` (light) / `#3B3C38`
   (dark) so it reads as "same family, one step off the canvas" as in the proofs. Reference value preserved in the
   token comment.
3. **Secondary button outline:** neutral `--ch-hairline-strong` on desktop; phone mockup warms it
   (accent at 45% opacity) to match the android proof — flagged as an approximation to verify at packaging.
4. **Approval vs review:** a distinct `--ch-accent-soft` question card with clay left treatment — visually separate
   from the review result (brief: "Visually distinguish an approval question from ordinary review").
5. **Undo placement:** transient Undo chip takes the primary action's slot in the review action row / thumb-zone
   stack, with a persistent recovery action remaining in Settled (coordination point with R1).
6. **Stop separation:** Stop lives with active-run controls (progress line / header overflow), never in the review
   action row (M4-16).
7. **Breakpoints:** narrow mode below 960 px (rail/drawer become overlays); drawer 360–440 px.
8. **Phone canvas 412×940** for the mockups (reference device class ~412 dp; proofs are taller-ratio renders).

## Open questions for the consuming cards

**For C1**
- Ship the serif heading via the Georgia stack or bundle an open serif (vendor serif not redistributable) — decide
  at packaged-capture time; token name unaffected.
- Selected-row fill `#ECE7DB` is sampled from a compressed twin-window proof; verify at full size.
- Drawer tab order and whether Changes keeps a permanent column anywhere (strategy says the current packaged desktop
  is wrong to give Changes a permanent column; drawer-first is V0's proposal).
- Jump-to-latest on desktop: proposed yes (same rule as phone); confirm in the M4-20 walkthrough.

**For N1**
- Reuse the pinned T3 mobile sheet/menu component vs new bottom sheet — visual spec here is fixed; implementation
  choice and provenance are N1's.
- Route line ("Codex · Astra") placement at 200% — above the primary button (proof) vs inside the reply field.
- Exact scrim opacity (~35% sampled) and Undo-in-thumb-zone behavior — verify on hardware; coordinate with R1.

**For U1**
- Sequential (not merged) announcements when two threads complete near-simultaneously — confirm against the
  announcer helper.
- Include host name in completion announcements when the window is unfocused (proposed).
- Windows High Contrast interplay with the clay focus ring — packaged check only.

## What could not be decided from the proofs alone

- All five states exist in the proofs only as **review** (desktop light/dark, phone), **model picker** (phone light)
  and a hint of **empty**; running, question/approval, disconnected and the dark phone theme are specified from the
  strategy text and the token system by extension. M4-05 must compare those first packaged captures against
  states.md §3/§4/§6, not against a proof.
- Exact packaged contrast ratios (accent/text, focus ring on both canvases) — sampled values are starting points per
  the brief; the check is M4-05's.
- Real harness names/models for the pickers (proof placeholders Codex/Astra retained as sample content).
- Windows scaling (100/125/150%) behavior is referenced but not drawn; geometry tokens should be density-independent.
- Hover card trigger delay and placement logic (cursor vs row) — interaction detail outside the proofs; C1 decides.

## Verification performed

- SVG well-formedness checked by XML parse before commit; each file < 40 KB.
- Cross-references between the five workflow files and the receipt resolve (file-relative links).
- No files outside the write area modified; `git status` clean after commit.

## Next checks (belong to other cards)

- C1/N1 adopt and record deviations; U1 turns §2 strings into the shared string table; V1 compares packaged captures
  against `svg/` and states.md §7; M4-05/M4-20 receipts record before/after and uncoached outcomes.
