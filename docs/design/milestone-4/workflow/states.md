# Workflow states — annotated walkthrough for C1, N1 and U1

**Card V0 · attempt 01 · M4-plan-r5 · planning-only spec.** This file turns the three planning proofs
(consolidated in [design-concepts-contact-sheet.jpg](../design-concepts-contact-sheet.jpg); see
[full-resolution source concepts](../README.md#full-resolution-source-concepts)) into one specification of the five required states. Every state is
specified for **desktop (C1)** and **phone (N1)**, in **light and dark** (same geometry, different token values from
[tokens.md](tokens.md)). Accessibility behavior that must accompany each state lives in
[references-u1.md](references-u1.md); this file says *when* it fires, that file says *exactly how*.

Names in this file (`Needs attention`, `Working`, `Settled`, `Ready for review`, `Question`) are the product's own
labels, matching the lifecycle table in [MILESTONE-4.md "When a thread moves"](../../../MILESTONE-4.md#when-a-thread-moves).

---

## 0. Shared conventions

### Region names used throughout

| Region | Desktop | Phone |
|---|---|---|
| **Rail** | Left sidebar, 240–280 px (`--ch-rail-width`) | Not present; replaced by drawer over the transcript |
| **Header** | Thread title, harness picker, model picker, appearance control | Back/title row with execution device beneath the title |
| **Transcript** | Reading column, 65–78 char measure | Full-width minus 16 px margins |
| **Result block** | Reply heading + body + artifact row + review action row | Same, stacked |
| **Composer** | Anchored at the bottom of the conversation pane | Anchored above the system gesture area (review state: reply field is the last stacked control) |
| **Drawer** | Right contextual drawer (Changes / Activity / Plan / Readiness) | Same content as a dismissible sheet |
| **Sheet** | Popovers from header chips | Bottom sheet (model picker) with grab handle |

### How to read "Light & Dark"

Layout never changes between themes. Only token values swap. Both themes are first-class: every state below lists the
theme-sensitive surfaces once, and [tokens.md](tokens.md) carries the two values. If a state needs a theme-specific
check (e.g. contrast of the clay button) it is called out explicitly.

### Eye order

Each state names **what draws the eye first**, second and third. This is the checklist M4-05 compares against the
packaged capture: the first thing the eye lands on must match the planning proof.

### Persistence defaults (apply to every state unless overridden)

| Must persist | Scope | Owner |
|---|---|---|
| Scroll position, anchored to the last-read completion ID, not a pixel offset alone | per thread, per device | R1 state, C1/N1 presentation |
| Unsent draft, including recipient line and model choice made for the next turn | per thread, per device | R1/C1/N1 |
| Review pending state (completed turn not yet acknowledged) | host-authoritative | B1/R1 |
| Read position used by the **Since you last looked** divider | per account/host/thread | R1 |
| Focus: returning to a thread restores focus to the transcript or the control that invoked an overlay | per device | C1/N1 with U1 rules |
| Explicit Light/Dark/System appearance choice | per device, across restarts | C1/N1 |

Reading, elapsed time, opening/closing the app and reconnecting never clear a pending review or advance the read
position past skipped content.

---

## 1. State transitions at a glance

Observed event → what the user sees. "Announce" = the single TalkBack/screen-reader string from
[references-u1.md §2](references-u1.md#2-one-announcement-per-transition--exact-strings). Focus never moves without a
user action except where marked.

| # | Event | Sidebar/group change | Transcript change | Announce |
|---|---|---|---|---|
| T1 | User sends a turn / resumes / requests changes | Row → **Working** (reason line names the activity); selected thread keeps its place | Composer keeps draft? no — draft becomes the sent turn; streaming reply begins under it | "Working" once (label change) |
| T2 | Top-level completion (ordinary successful reply) | Row jumps to **Needs attention**, reason **Ready for review** | Result block renders: heading, body, artifact row, **Mark reviewed & settle** / **Request changes** | "«Thread» is ready for review." |
| T3 | User selects **Mark reviewed & settle** | Row → **Settled**; transient **Undo** chip appears in the transcript action row | Result stays; action row collapses to **Undo** + quiet "Reviewed" label; persistent **Restore to review** remains in Settled per R1 | "«Thread» was settled." (+ Undo offered) |
| T4 | Harness asks approval / answer / recovery decision | Row → **Needs attention**, reason **Approval needed** / **Question**; **takes precedence over an active run on the same thread** | Question card replaces/augments the streaming block: concrete question + the decision controls | "«Thread» needs a decision: «reason»." |
| T5 | Child task finishes, parent continues | No row move; parent stays **Working** | Parent transcript may gain a progress note; no new review item | none (no actionable transition) |
| T6 | Settled thread receives new work | Same row reused → **Working**; question/completion → **Needs attention** | New turn appends below settled history | per T1/T2/T4 |
| T7 | Connection drops / uncertain send | Row keeps last confirmed group + connection status; promotes to **Needs attention** only if the user must intervene | Disconnected state (§6): banner, last-confirmed content, commands disabled, draft kept | "Connection lost. Showing the last confirmed state." |

Rules that apply across all transitions:

- **The selected chat keeps focus.** A row moving between sections never unmounts the open transcript, never resets
  scroll, never steals focus. The row visually travels (T2: from Working up to Needs attention; T3: down to Settled)
  while the transcript stays put.
- **One announcement per actionable transition**, deduplicated (T5 announces nothing).
- **Newest completion wins.** A late click/undo targeting an older completion cannot dismiss a newer review item
  (R1 enforces; the UI shows the newer result and keeps the older as history).
- **Opening, reading and time do not clear review.** The result stays in Needs attention with reason
  **Ready for review** until the user acts.

---

## 2. Empty state

No thread selected (fresh workspace or all sections collapsed with zero active rows).

### Desktop — layout regions

1. **Rail**: workspace switcher on top; **Needs attention** header with a quiet empty note ("Nothing needs you right
   now") in `--ch-text-muted`; **Working** and **Settled** collapsed at the bottom with counts (may be 0).
2. **Header**: workspace-level title; harness and model pickers present but showing their defaults; appearance control.
3. **Conversation pane**: single centered column at the reading measure. **One small harness-owned line-art graphic**
   (quiet, `--ch-text-muted` stroke, ~48 px), then a **short serif heading** in `--ch-text`
   (`--ch-text-display`, e.g. "What should we work on?"), then one secondary line in `--ch-text-secondary` explaining
   the inbox ("Start a task — it will appear here when it needs you.").
4. **Composer**: the anchored pill (`--ch-surface`, hairline outline) directly under the empty-state copy — it is the
   primary control of this state. Recipient line shows the default harness/model ("Codex · Astra · Studio PC").

**Draws the eye:** 1st the serif heading, 2nd the composer, 3rd nothing else (rail stays quiet). Exactly one accent
element on screen: the send control.

### Phone — layout regions

1. **Header**: app title row (menu, workspace name, overflow). No back affordance (this is the root).
2. **Transcript area**: centered composition from frame 158 of the Claude iOS reference: small graphic, serif heading,
   one secondary line. Left-aligned within the content margins, not forced full-width.
3. **Composer** in the thumb zone, same pill as review state.

**Draws the eye:** heading → composer.

### Light & Dark

- Light: canvas `--ch-canvas` #FAF8F4, composer/empty-card `--ch-surface` #FFFFFF, graphic in muted warm gray.
- Dark: canvas #252623, composer #30302E. The empty-state graphic must remain visible in dark (stroke
  `--ch-text-muted`, never pure black).

### Thread-move behavior in this state

A completion arriving for a background thread (T2) populates the rail rows and switches the *sidebar* eye-catcher to
that row, but **does not** open the thread or interrupt the empty state; the row announces once. The empty pane
persists until the user selects the row.

### Persistence

Focus lands on the composer on first paint of an empty workspace. Draft for the not-yet-created thread persists like
any other draft.

---

## 3. Running state

A turn is executing on the selected thread.

### Desktop — layout regions

1. **Rail**: the thread's row sits in **Working**, reason line names the actual activity ("Exporting rows…",
   "Reading files…" — never a bare "Running" if the harness provides a verb). A quiet pulsing hollow dot
   (`--ch-text-muted`) marks the row. Collapsed **Working** shows its count; expanding it does not change any
   lifecycle.
2. **Header**: unchanged (title, harness picker, model picker, appearance).
3. **Transcript**: the user's turn as the compact right-aligned bubble (`--ch-bubble-user`), then the streaming reply
   **open on the canvas** (no bubble), body type `--ch-text-body`, calm caret. During streaming, a slim progress line
   (verb + elapsed or step text, `--ch-text-secondary`) sits above the composer — not a modal spinner.
4. **Action row**: **Stop** lives with the progress line as a distinct outlined control. Stop is *not* in the review
   action row and never adjacent to **Mark reviewed & settle** (M4-16 keeps them separate).
5. **Composer**: anchored and usable — the user can type the *next* message while one runs; sending queues per
   harness capability, and the recipient line still shows the in-flight recipient for the running turn.
6. **Jump to latest**: if the user scrolls up more than ~240 px from the tail while output streams, a quiet pill
   button appears at the bottom of the transcript. It does not move the reader (see U1 §3).

**Draws the eye:** 1st the streaming reply text, 2nd the progress line + Stop, 3rd the rail row. The composer stays
visible but quiet.

### Phone — layout regions

1. **Header**: back chevron, thread title, **execution device beneath the title** ("Studio PC"), overflow. The device
   line is what makes the running host recognizable after a device switch.
2. **Transcript**: bubble → streaming reply open on canvas. Same Jump-to-latest pill when scrolled up.
3. **Active-run controls**: Stop joins the header overflow / a slim run strip above the composer — **moved out of the
   thumb-zone review stack** so review actions can never be hit by accident during a run (per MILESTONE-4 brief table
   row "Reviewing one-handed").
4. **Composer**: reply field within thumb reach; model chip reachable while the keyboard is open (Claude iOS frame
   behavior).

### Light & Dark

Streaming text uses `--ch-text` in both themes; the caret and progress line use `--ch-text-secondary`. No colored
spinners — the only accent in this state is the send control and, if present, the focused field ring.

### Thread-move behavior

- T4 (decision required mid-run): the row's reason switches to **Approval needed / Question** and the question card
  appears in the transcript **while the rest of the run continues**. The decision takes precedence in the rail and in
  announcements.
- Completion (T2) while the user reads *this* thread: the streaming block resolves into the result block in place;
  the reader's paragraph does not shift (U1 §3). The row moves to Needs attention.

### Persistence

Scroll anchor to the streaming tail is *not* persisted as "read"; on reopen mid-run, the view opens at the last
visibly read event with Jump to latest available. Draft typed during a run persists through completion, drawer open,
theme change and reconnect.

---

## 4. Question / approval state (needs a decision)

Visually **distinct from an ordinary review** — a decision is a different act from reviewing a finished result.

### Desktop — layout regions

1. **Rail**: row in **Needs attention**, reason line **Approval needed** or **Question** (clay dot `--ch-accent`).
2. **Header**: unchanged.
3. **Transcript**: the conversation so far, then the **question card**:
   - a full-measure panel (`--ch-surface` with a **clay left edge** or hairline + `--ch-accent-soft` wash — one
     treatment, both themes; *not* a red error panel),
   - label "Approval needed" / "Question" in `--ch-accent` (small caps feel, 13 px, 600),
   - the **concrete question in body type** ("Claude Code wants to run `git push` on Studio PC. Approve?"),
   - execution device named in the card ("on Studio PC" / "· Studio PC"),
   - the decision controls: **primary** = the affirmative verb ("Approve", "Answer" opens the reply field),
     **secondary** = the declining verb ("Deny", "Skip") as an outlined button. For a *question*, the decision
     control is the composer itself with the recipient line pre-targeted to the asking harness.
4. **Composer**: anchored; recipient line visible and pre-targeted when answering.
5. If the run continues behind the decision, the progress line renders *below* the card, quieter than the card.

**Draws the eye:** 1st the question card (the only accent-washed surface), 2nd its decision controls, 3rd the rail
row reason.

### Phone — layout regions

Same card, full-width within margins, placed **above the thumb zone**. The decision controls are full-width stacked
buttons in the thumb zone (primary clay filled, secondary outlined) — the same pattern as the review state so the
muscle memory transfers. The question text never scrolls out from under the sticky controls: the card and controls
scroll together (MILESTONE-4 table row "Large text or open keyboard": if fixed controls would cover the conversation,
let the actions scroll with the result).

### Light & Dark

Card wash `--ch-accent-soft` (#F2DDD3 light / #46332B dark) with hairline border; label and primary button in accent.
Contrast of accent-on-accent-soft must be checked at packaging time (open question in the receipt).

### Thread-move behavior

Answering derives the next group from remaining state (T4 → T1 if work continues, T2 if the run then completes). A
denial, stop or failure needing disposition **stays visible** as Needs attention with an appropriate reason — it may
not silently become Settled.

### Persistence

The question card is part of the transcript; its answered disposition persists with the completion ID. A draft typed
toward an answer persists like any draft.

---

## 5. Review state (Ready for review)

The state drawn by both desktop proofs. A completed result is waiting for acknowledgement.

### Desktop — layout regions (matches `svg/desktop-review-light.svg` / `-dark.svg`)

1. **Rail**: row in **Needs attention** with reason **Ready for review**; selected row has the filled background
   `--ch-surface-selected` **and** the bold title — filled row *and* text label together (brief requirement). Clay
   dot. Sections: **Needs attention** expanded taking available height; **Working** (count) anchored immediately
   above **Settled** (count), both collapsed by default, headers reachable when lists are long.
2. **Header**: thread title left; harness picker chip, model picker chip, appearance control right.
3. **Transcript**: user turn as compact right-aligned bubble; assistant reply **open on the canvas**: file glyph +
   **short serif completion heading** ("The export is ready."), body lines in sans, then the **artifact row** —
   outlined pill with file glyph + filename ("verified.csv"), tap/click downloads or opens the file.
4. **Review action row**, directly under the artifact:
   - **Mark reviewed & settle** — clay filled primary (`--ch-accent`, `--ch-text-on-accent`),
   - **Request changes** — outlined secondary (hairline-strong border, `--ch-text`),
   - then the quiet secondary cluster: **copy** action and an **ellipsis** overflow (two overlapping sheets per the
     ChatGPT 043 reference; overflow holds e.g. "Open file location", "Copy transcript").
   Nothing else shares this row. Stop is elsewhere (running state only).
5. **Composer**: anchored pill under the conversation ("Reply to this thread…"), usable — requesting changes is
   literally possible via the composer too, but the button is the discovered path. Recipient line shows the target
   for the next turn.

**Draws the eye:** 1st the clay primary button, 2nd the artifact pill + completion heading, 3rd the selected rail
row. M4-05 checks: result, artifact and both review actions readable in one glance, in both themes.

### After settle (sub-state, ~5 s + persistent)

The action row collapses to: **Undo** chip (transient, accent-tinted, auto-dismisses) + quiet "Reviewed · Settled"
label. The row travels to **Settled** in the rail. A **persistent recovery action remains on the settled thread**
("Reopen review" in the overflow / thread menu) so settlement is recoverable after the Undo chip disappears (R1).
After settling, focus moves to the Undo chip (U1 §4) — a deliberate, announced exception to the no-focus-steal rule
because the user's own click caused the transition.

### Phone — layout regions (matches `svg/phone-review.svg`)

1. **Header**: back chevron; thread title; **execution device beneath the title**; overflow (⋯).
2. **Transcript**: user bubble; **Since you last looked** divider before the first unseen result (quiet hairlines +
   13 px `--ch-text-secondary` label); result block: serif heading, body, artifact pill (full touch width ≥48 dp).
3. **Thumb zone stack, bottom-anchored above the system gesture area**, in order:
   1. route line "Codex · Astra" (13 px, `--ch-text-secondary`) — the effective recipient of the *next* action,
   2. **Mark reviewed & settle** — full-width clay filled, ≥48 dp tall,
   3. **Request changes** — full-width outlined, ≥48 dp,
   4. **Reply to this thread…** — pill field with send control inside thumb reach.
4. After settling, **Undo** appears in reach (replaces the primary button position for its transient window) and the
   persistent recovery action remains via the thread overflow menu.

**Draws the eye:** 1st the clay primary button (bottom-anchored, one-handed reach), 2nd the result heading + artifact,
3rd the "Since you last looked" divider explaining what is new.

### Light & Dark

- Light: canvas #FAF8F4, artifact pill and composer on `--ch-surface` #FFFFFF, bubble #EFEAE1, accent #C15F3C.
- Dark: canvas #252623, surface #30302E, bubble #3B3C38, accent #D97757. The dark proof is the reference for the
  raised-composer hierarchy: composer and artifact must read as *lifted* from the charcoal canvas via surface +
  hairline, not via shadows alone.

### Thread-move behavior

- T3 settle: as described; row → Settled; **persist the reviewed completion ID**.
- A newer completion arriving before the user acts replaces the result block content and re-announces once; the
  older result remains reachable in history. A delayed settle click on the older item cannot dismiss the newer one.
- Opening the drawer (Changes / Activity / Plan / Readiness) keeps the thread, scroll position and draft; on desktop
  **Changes** places the diff beside the conversation (ChatGPT 139 reference): file header + line numbers, added /
  deleted lines distinguished by sign and `--ch-diff-*` colors; closing returns the space to the transcript.

### Persistence

Scroll position anchored to the completion being reviewed; draft; focus restored to the transcript on return; the
review pending flag survives restart, app close and reconnect.

---

## 6. Disconnected state

Connection to the owning host dropped, or a send's outcome unknown.

### Desktop — layout regions

1. **Rail**: rows keep their **last confirmed group**; the affected host's rows gain a status suffix in the reason
   line ("Offline · last seen 14:32") in `--ch-text-muted`. No mass re-sorting: rows do not jump groups on a mere
   disconnect unless the user must intervene (then T7 promotion applies, announced).
2. **Header**: a slim **connection banner** directly under the header, full width of the conversation pane:
   `--ch-surface-muted` strip with 13–14 px text "Reconnecting to Studio PC… · Last confirmed 14:32" and a **Retry**
   outlined control. No modal dialog.
3. **Transcript**: last confirmed content, rendered normally but with the banner context; nothing half-rendered.
4. **Composer**: visible but **commands that require a live host are disabled** with a plain-language reason on
   focus ("Studio PC is offline — you can keep drafting"). **The draft is kept** and remains editable unless the
   harness requires a live session even to queue.
5. Uncertain send: the affected turn renders a quiet "Sending…" state until reconciled; a retry is only offered after
   the native session is reconciled (never a blind duplicate send).

**Draws the eye:** 1st the banner, 2nd the disabled-but-present composer, 3rd nothing else changes.

### Phone — layout regions

Same banner as a compact strip under the header ("Studio PC offline · keeping your draft"). Review actions **require
a live host**: the thumb-zone primary buttons render disabled at full contrast-permitting muted style with the reason
on the row; the reply field stays editable and the draft persists. On reconnect, the banner clears, commands
re-enable, and the view reconciles to the current state **without resetting scroll** — if new content arrived while
offline, the Since-you-last-looked divider covers it.

### Light & Dark

Banner uses `--ch-surface-muted` + hairline in both themes. **No red** unless data was actually lost; "Offline" is a
status, rendered as a text label (`--ch-text-secondary`) with a muted dot — not an alarm color (status colors are
text labels per the brief).

### Thread-move behavior / persistence

Reconnect restores the same environment and thread binding; content last-confirmed timestamps update; drafts and
local appearance preferences survive ordinary reconnects. A promoted row (user must intervene) follows T7 and
announces once.

---

## 7. State × theme × device coverage matrix

| State | Desktop light | Desktop dark | Phone light | Phone dark | Mockup |
|---|---|---|---|---|---|
| Empty | §2 | §2 | §2 | §2 | `svg/desktop-empty-dark.svg` |
| Running | §3 | §3 | §3 | §3 | (text spec; derive from review mockup minus result) |
| Question / approval | §4 | §4 | §4 | §4 | (text spec; card treatment defined) |
| Review | §5 | §5 | §5 | §5 | `desktop-review-light.svg`, `desktop-review-dark.svg`, `phone-review.svg` |
| Disconnected | §6 | §6 | §6 | §6 | (text spec; banner treatment defined) |
| Model picker (sheet) | popover | popover | §5 of references-n1 | same tokens | `svg/phone-model-sheet.svg` |

No state may reach the packaged build without all four columns having a defined answer — "desktop only, phone TBD" is
a defect against this file.
