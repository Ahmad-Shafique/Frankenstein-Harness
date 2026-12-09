# Reference for N1 — Android UI

**Consumer:** card **N1** (`integrations/t3/android/ui/`) — Android inbox, reply/composer, model sheet, host details,
thumb-zone review. Reads this file plus [states.md](states.md) and [tokens.md](tokens.md).
Mockups: `svg/phone-review.svg`, `svg/phone-model-sheet.svg` (composition references; check reach, contrast, focus
and behavior on the device — the images are planning references, per the brief).

---

## 1. Phone layout geometry

Reference device class ~412 dp wide. Type uses the Android column of the token scale (sp values).

```
┌──────────────────────────────┐
│ Status bar                    │
│ ‹  CSV export        (⋯)     │  Header: back · title · overflow
│    Studio PC                  │  Execution device UNDER the title (13sp)
├──────────────────────────────┤
│              [user bubble]    │  Right-aligned compact bubble
│ ── Since you last looked ───  │  Quiet divider before first unseen result
│ The export is ready. (serif)  │  Result block
│ All 24 verified rows…         │
│ [▣ verified.csv]              │  Artifact pill ≥48dp
│                               │
│ Codex · Astra                 │  Route line for the NEXT action
│ ┌───────────────────────────┐ │
│ │  Mark reviewed & settle   │ │  Clay filled, ≥48dp, full width
│ └───────────────────────────┘ │
│ ┌───────────────────────────┐ │
│ │  Request changes          │ │  Outlined, ≥48dp, full width
│ └───────────────────────────┘ │
│ [ Reply to this thread…  ➤ ]  │  Composer in thumb zone
│ ────── gesture area ────────  │  16dp + system inset clearance
└──────────────────────────────┘
```

| Geometry | Value |
|---|---|
| Horizontal margins | 16 dp |
| Header | back (48 dp target) · title 20/28 sp · overflow (48 dp) |
| Device line | 13/16 sp, `--ch-text-secondary`, directly beneath title |
| Bubble | right-aligned, 16 dp from edge, max 80% width |
| Since you last looked | hairlines + centered 13 sp `--ch-text-secondary`; sits above the first unseen completion |
| Review buttons | full width − 32 dp, 52–56 dp tall (≥48 dp), 12 dp gaps |
| Reply field | pill, ≥48 dp, send inside right end; model chip reachable while keyboard is open |
| Gesture clearance | content bottom ≥ 16 dp above the system gesture inset |

**One-handed rule:** everything a review decision needs — primary, secondary, reply — sits in the bottom stack
(thumb zone). **Stop is not here**: it lives with active-run controls (header overflow / run strip) so review and
interrupt are physically separated (M4-16).

## 2. Since-you-last-looked divider

- Rendered before the **first unseen completion** when returning to a thread (notification deep link, device switch,
  reopen). Quiet: hairlines + 13 sp text. It is a *reading* marker, not a review marker — it never moves the review
  state.
- The divider position keys off R1's read position. Reading past it preserves pending review; it does not clear
  anything.
- Reconnect: if content arrived while away, the divider covers it; scroll position is not reset.
- Under reduced motion it renders statically (no slide/fade).

## 3. Model sheet (`svg/phone-model-sheet.svg`)

Composition from Claude iOS frames 021/042, restyled with Frankenstein Harness tokens:

1. **Behind**: current thread stays recognizable under a dimmed scrim (black ~40% over `--ch-canvas`). Draft and
   focus are preserved behind the sheet.
2. **Sheet**: `--ch-surface`, top radius `--ch-radius-sheet` (28), **grab handle** centered (48×4 dp rounded bar,
   `--ch-hairline-strong`), draggable/swipe-down to dismiss.
3. **Header row**: circular **dismiss (X)** control left (48 dp); centered title "Select model" (22 sp 600);
   subtitle **"Codex · Studio PC"** — identifies the **harness and execution device** above the list (13–15 sp
   secondary).
4. **Search field**: pill, `--ch-surface-muted` fill, magnifier + "Search models" placeholder; filters the list
   live.
5. **Model rows**: generous height (≥56 dp), `--ch-radius-row` press feedback, hairline separators; **one clay
   checkmark** (`--ch-accent`) marks the active model — nothing else marks it. A model the account cannot use shows
   a **plain-language reason on its row** ("Not available on Studio PC's plan") and is not selectable.
6. **Footnote**: "Applies to your next turn." (13 sp secondary) — matches the M4-04 rule that a model change applies
   on the next eligible turn; an in-flight turn keeps its model.
7. **Dismissal**: X, scrim tap, back gesture, or selecting a row — **every** path keeps the draft and **returns
   focus to the invoking model chip** (U1 §4).

Keyboard open: keep model access and the send control within reach; sheet content scrolls; the footnote stays the
last element.

## 4. Thread list (inbox) on phone

The rail becomes a **dismissible drawer** (hamburger in header) over the transcript. Same three sections with counts
(Needs attention expanded, Working and Settled collapsed above/below), same row content (title + reason line), same
lifecycle rules — clicking a row never clears review.

**Host details via touch:** no hover on Android — the row's long-press or trailing details affordance opens the same
hover-card fields as desktop (device name first, workspace, harness/model, status) in a bottom sheet. Same field
order, same rename/suffix behavior.

## 5. Actions at 200% text (M4-18)

At 200% font scale:

- Title, host line and question text **wrap** to multiple lines; nothing truncates the question or the host.
- Action buttons **stack vertically full-width** (they already are; they grow taller, ≥48 dp still enforced) — never
  side-by-side shrink.
- If the fixed thumb-zone stack would cover the conversation, the action stack **scrolls with the result** instead
  of staying pinned (MILESTONE-4 brief table: "If fixed controls would cover the conversation, allow the actions to
  scroll with the result").
- The focused field stays visible while the keyboard is open; code/diff blocks get their own horizontal scroll.
- Back dismissing the keyboard or the model sheet **preserves the draft**.

## 6. M4-05 / M4-16 checklists for N1

- [ ] Phone review screen matches Panel 3 of `../design-concepts-contact-sheet.jpg` (archived `android-review.png` at `0cfaf88`) hierarchy in light; dark carries charcoal canvas + raised
      composer from the paired desktop proof.
- [ ] One hand: reply, request changes, settle, undo all reachable; every target ≥48 dp; Stop distinct from review
      actions.
- [ ] Model sheet: select/dismiss shows preserved draft + focus return; checkmark/search/device identity present.
- [ ] Since you last looked: appears on first unseen update; reading preserves pending review.
- [ ] 200%: title/host/question wrap, actions stack, no clipping, keyboard journey completes.
- [ ] Dark theme: same layout as light, tokens swapped, focus ring visible on charcoal.

## 7. Open questions for N1 (from V0)

1. Sheet implementation: reuse the pinned T3 mobile sheet/menu component vs a new bottom-sheet — visual spec is
   fixed here; implementation choice is N1's, record provenance.
2. Whether the route line ("Codex · Astra") sits above the primary button (proposed) or inside the reply field —
   proof shows it above; confirm at 200% it doesn't wrap confusingly.
3. Undo placement after settle (proposed: replaces the primary button slot transiently) — confirm with R1's state
   machine and the M4-16 undo journey.
4. Exact scrim opacity for the model sheet — sampled ~40%; verify legibility of the thread behind on a real device.
