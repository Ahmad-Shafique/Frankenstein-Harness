# Reference for C1 — desktop UI

**Consumer:** card **C1** (`integrations/t3/desktop-ui/`) — desktop T3 conversation, sections, theme, hover details,
model picker. Reads this file plus [states.md](states.md) (all five states) and [tokens.md](tokens.md).
Mockups: `svg/desktop-review-light.svg`, `svg/desktop-review-dark.svg`, `svg/desktop-empty-dark.svg`.

---

## 1. Window geometry (full desktop width)

Reference capture target 1440×860 (matches the M4-05 capture size and the M3 baseline).

```
┌────────────────────────────────────────────────────────────────────────────┐
│ Rail 264px      │  Header 56px: title · [Codex ▾] [Astra ▾] [sun/moon]     │
│                 ├──────────────────────────────────────────────────────────│
│ Workspace       │                                                          │
│ switcher        │   Transcript column: 680px max measure, left margin 64   │
│ Needs attention │   from rail edge. Bubble right-aligns to column edge.    │
│ (expanded,      │                                                          │
│  available      │   Result block: heading · body · artifact pill           │
│  height)        │   Action row: [Mark reviewed & settle] [Request changes] │
│                 │                (copy) (⋯)                                │
│ ────────────────│                                                          │
│ Working    3 ▸  │   Composer pill anchored bottom (full pane − 32px        │
│ Settled    8 ▸  │   margins), recipient line inside composer when targeted │
└────────────────────────────────────────────────────────────────────────────┘
```

| Geometry | Value | Token |
|---|---|---|
| Rail width | 264 px, clamp 240–280 | `--ch-rail-width` |
| Rail padding | 8 px sides, 8 px between rows | `--ch-space-2` |
| Row height (two-line) | 56 px min (touch-comfortable, 44 min) | — |
| Header height | 56 px, hairline bottom border | `--ch-header-height`, `--ch-hairline` |
| Header horizontal padding | 24 px | `--ch-space-5` |
| Transcript column | max 680 px (65–78 ch), left-aligned at rail + 64 px | `--ch-measure` |
| Bubble | right-aligned to column edge, max 75% of column | `--ch-radius-bubble`, `--ch-bubble-user` |
| Result block spacing | heading → body 12 px; body → artifact 16 px; artifact → action row 24 px | scale |
| Action row | primary h 40 px, secondary h 40 px, 16 px gap; quiet icons 44 px hit squares | `--ch-radius-control`, `--ch-touch-web` |
| Composer | anchored, width = pane − 64 px margins, h 58 px pill | `--ch-radius-composer`, `--ch-surface` |
| Narrow mode | below 960 px: rail and drawer become independently dismissible overlays; conversation takes the freed space | `--ch-narrow-breakpoint` |
| Drawer | 400 px right overlay over conversation; scrim does not cover the rail | `--ch-drawer-width` |

The twin windows in Panel 1 of `../design-concepts-contact-sheet.jpg` (archived `review-light-dark.png` at `0cfaf88`) are **compressed for comparison**; build at the geometry above, not the
compressed proportions.

## 2. Sidebar sections (exact inventory)

Top to bottom:

1. **Workspace switcher** (row 1): workspace name ("Acme Studio") + chevron; **New thread** icon button beside it;
   search below (single entry point per destination — no duplicate destinations).
2. **Needs attention** — expanded, takes the available height. Each row: clay dot + title (`--ch-text-row-title`)
   + reason line (`--ch-text-caption`, `--ch-text-secondary`): **Ready for review**, **Approval needed**,
   **Question**. Selected row: filled `--ch-surface-selected` **and** bold title (both, per brief).
3. **Working** — collapsed by default, **anchored immediately above Settled**, header shows count ("Working · 3"),
   chevron reveals active rows; expanding never changes a lifecycle. Reachable header even with long lists above.
4. **Settled** — collapsed at the bottom, count ("Settled · 8"); expands to a searchable list of reviewed threads;
   continuing a settled thread reuses the same row (moves per states.md T6).

Row interaction contract: clicking a row, searching, or expanding a section **does not** change lifecycle or clear a
pending review. Rows moving between sections (states.md T1–T7) animate with `--ch-motion-base` under full motion and
appear instantly under reduced motion.

## 3. Thread hover card (M4-14 contract)

Shown on **hover**, on **keyboard focus** (same content, same position logic), and through a **touch-accessible
thread-details action** in narrow mode. Fields in this exact order:

1. **Execution device friendly name first** — "Studio PC", with "This device" alongside when appropriate.
2. **Workspace** name.
3. **Harness / model** — "Codex · Astra" (actual harness's own name).
4. **Status** — "Online" / "Last seen 14:32" / "Offline" as a text label with the muted dot.

Style: `--ch-surface-muted` card, hairline border, 12 px padding, title field 14/600, fields 13 px. Host rename
updates the label without changing the binding; equal host names get the non-secret distinguishing suffix shown here.
Technical identifiers (native session/run IDs) live **in details**, never in the row or the card headline.

## 4. Header controls

- Thread title (`--ch-text-title`), single line with ellipsis; full title readable on demand (tooltip/title).
- **Harness picker** chip: bordered pill, harness name + chevron. Switching shows a **named continuation preview**
  (what context transfers) before committing; cancel keeps history and draft (M4-04).
- **Model picker** chip: model name + chevron → popover listing every model the selected instance can actually use,
  with search; unavailable models show a plain-language reason on their row; a single-model instance still displays
  the model. One checkmark marks the active model. Selection applies on the next eligible turn; an in-flight turn
  keeps its recipient and model.
- **Appearance control**: sun/moon (or system cycle); explicit Light/Dark/System choice, persisted, applied to
  pickers, tooltips, transcript, diff, composer and native host surfaces; Windows High Contrast temporarily takes
  precedence and restores the choice on exit.

## 5. Composer and recipient line

- Anchored pill: **+** (attach/actions) · placeholder "Reply to this thread…" · clay circular send (arrow-up).
- **Recipient line**: when a planner/task is targeted (not the thread default), a quiet chip renders at the top of
  the composer field: "To: Codex · Astra · Studio PC" with a change affordance. Hidden when replying to the default
  route. The recipient is visible *before* sending — no surprises about where the turn goes.
- Draft persists across drawer open, theme change, unrelated thread completions and reconnect.

## 6. Contextual drawer (one action away)

Tabs: **Changes · Activity · Plan · Readiness** — one entry point each (no duplicated destinations).

| Tab | Content |
|---|---|
| **Changes** | Diff beside the conversation (ChatGPT 139): each file gets its own header + line numbers; added/deleted lines distinguished by signs **and** `--ch-diff-add/del` colors; code/diff blocks get their own horizontal scroll at 200%. Closing Changes returns the space to the transcript. |
| **Activity** | Event log of the run (tool calls, decisions, interrupts) in caption type; technical IDs in details only. |
| **Plan** | The harness's task/plan state where the harness exposes one. |
| **Readiness** | Connection/host state for this thread's environment: online/last-seen, capabilities, recovery actions. |

Opening the drawer keeps thread, scroll position and unsent draft. Independently dismissible (Esc, scrim click,
close button) with focus return to the invoker (U1 §4).

## 7. M4-05 checklist for C1

- [ ] Same completed thread captured in both themes at 1440×860 (plus empty/running/picker states per runbook V).
- [ ] Result, artifact and **both** review actions readable in one glance in each theme.
- [ ] Theme toggle preserves layout, scroll and focus.
- [ ] Narrow layout (420×320 capture) preserves review actions and keyboard access.
- [ ] Transcript line length 65–78 ch; icon consistency vs Panel 1 of `../design-concepts-contact-sheet.jpg` (`review-light-dark.png`); clay primary is the single
      accent.
- [ ] Hover card fields in order (device → workspace → harness/model → status) in all three groups.
- [ ] Keyboard map from [references-u1.md §7](references-u1.md#7-desktop-keyboard-map) fully operational.
- [ ] Any material mismatch: record specific defect + before/after capture in the C1 receipt.

## 8. Open questions for C1 (from V0)

1. Exact serif font on Windows: proof suggests a Tiempos-like serif; ship Georgia stack or a bundled open serif?
2. Selected-row fill (`--ch-surface-selected`) is sampled approx from a compressed proof — verify at full size.
3. Drawer tab order/priority (Changes first?) — confirm with real usage in the uncoached walkthrough.
4. Whether Jump-to-latest shows on desktop (proposed: yes, same rule as phone) — confirm during M4-20.
