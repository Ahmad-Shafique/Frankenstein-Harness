# U1 probe specs — observable behavior scripts

Probe protocol for the accessibility helpers (card U1). Every probe states **setup → steps → expected results →
record**. Probes marked **[host]** run on this Windows machine against the running web view (C1 tree or the A0
spike wired per integration-patches.md C1.7). Probes marked **[device-day]** need the physical Android phone and
TalkBack — they belong to the N1/E1 device day (M4-17/18) and are included so N1 can execute them verbatim.

Feeds acceptance rows: **M4-05** (focus visibility, themes), **M4-16** (targets, undo reach), **M4-17** (calm
streaming, jump, one announcement), **M4-18** (200%, keyboard, High Contrast). Record pass/fail + capture into the
consuming card's receipt; a failed probe is a defect to the card that owns the surface.

Common fixture: the K0 fixture thread ("CSV export" on "Studio PC", harness "Codex · Astra") driving a fixture
stream — use `tests/fixtures/m4/contracts/review/completion.json` lifecycle (complete → settle → undo →
request changes) replayed by the local fixture runner.

---

## Probe 1 [host] — Focus visibility in Light, Dark, and High Contrast

**Setup:** packaged/dev web view at 1440×860; theme Light.

1. Press `Tab` from the address bar into the app. Step through: workspace switcher → New thread → search →
   thread rows → header chips → transcript → review actions → composer.
2. Screenshot the focused **Mark reviewed & settle** (clay filled) button.
3. Toggle theme to Dark (appearance control; theme persists). Re-focus the same button.
4. Windows Settings → Accessibility → Contrast themes → apply a High Contrast theme. Re-focus the same button.
5. Leave High Contrast, confirm the app restores the Dark theme.

**Expected:**
- Every stop in step 1 shows a **2 px ring with 2 px offset** in the clay accent (Light `#C15F3C`, Dark
  `#D97757`) — never an invisible/absent indicator; `outline: none` without replacement anywhere is a FAIL.
- On the clay button, the offset gap shows canvas between button and ring (both themes).
- Step 4: ring renders in the **system Highlight color** (`forced-colors: active`); all accent theming follows
  system colors; layout and focus position unchanged.
- Step 5: packaged Dark theme restored automatically.
- Touch-initiated focus (mouse click) shows **no** ring; keyboard-initiated always does (`:focus-visible`).

**Record:** before/after captures per theme into the C1 receipt → M4-05/M4-18.

## Probe 2 [host] — Desktop keyboard journey (references-u1.md §7)

**Setup:** web view, no mouse use allowed after step 1.

1. `Tab` through the full logical order: workspace switcher → New thread → search → **Needs attention** header →
   rows → header pickers → transcript → review actions → composer.
2. `↑`/`↓` in the rail: selection moves within a section and crosses sections (announce section crossing on
   Narrator: expected "…Needs attention…" name change), wraps at list ends.
3. `Enter` on a row opens the thread — focus lands at the **top of the last-read region**, not the composer.
4. `Ctrl+Enter` in the composer sends the turn (fixture). Draft field keeps any unsent text of a *new* draft when
   you `Tab` away and back.
5. Open the model popover, press `Esc` — popover closes, focus returns to the model chip. Type in the composer,
   press `Esc` — draft unchanged.
6. `Ctrl+F` focuses sidebar search; `Ctrl+Alt+N` opens New thread with focus in its composer; `Ctrl+Shift+C` copies
   the result (verify clipboard); `?` (composer not focused) opens the shortcut cheat sheet; `Esc` closes it.
7. Expand/collapse **Working** (`Enter` on its header): tab position does not reset beyond the affected region.

**Expected:** all steps behave as stated; Narrator reads each control's accessible name
(`accessibleNames`: "Send", "More actions", "Search models", "Switch to dark theme", …). Any skipped/unreachable
stop is a FAIL → C1.

**Record:** checklist into C1 receipt → M4-18 (keyboard part).

## Probe 3 [host] — 200% text stacking and wrap

**Setup:** Windows Settings → Accessibility → Text size = **200%**; browser zoom 100% (then repeat at 200% zoom,
text 100% — M4-18 requires comparable web zoom too).

1. Open the review thread (fixture completion present).
2. Read the title, host line ("Studio PC"), and the question text.
3. Inspect the review action row; open the model popover; open Changes (diff); focus the composer with the
   on-screen keyboard equivalent not needed on desktop — use the zoom journey.
4. Restore text size to 100%.

**Expected:**
- Title, host and question **wrap**; nothing clips or truncates ("…" on the question is a FAIL).
- Review actions **stack vertically full-width** (`stacked` decision from `observeLargeType`, reason
  `scale_200`); each control ≥44 CSS px tall.
- Below 200% with a narrow window (< row width), the row also stacks (reason `overflow`).
- Code/diff blocks scroll **horizontally in place**; the page does not scroll sideways.
- Keyboard journey (probe 2) still completes at 200%.

**Record:** captures at 100%/200% → M4-18 / M4-05 narrow-layout observation.

## Probe 4 [host] — Calm streaming + Jump to latest

**Setup:** fixture thread streaming a long answer (≥ 2 viewports); reduced motion OFF.

1. While streaming, read a mid-answer paragraph. Wait for 3+ new chunks.
2. Scroll up ≥ 240 px from the tail. Continue streaming.
3. Press the **Jump to latest** affordance (keyboard: `Tab` to it, `Enter`).
4. Repeat steps 1–2 with Windows "Animation effects" OFF (= `prefers-reduced-motion: reduce`); also verify a row
   moving sections (fixture: request changes → row Working → complete again) updates without animation.

**Expected:**
- Step 1: the paragraph the reader is on **does not move** (viewport anchor preserved — `keepReaderAnchored`);
  no auto-scroll, no reflow jump.
- Step 2: **Jump to latest** appears once (single affordance, no flicker on further chunks — burst dedupe);
  Narrator may report "Jump to latest, button".
- Step 3: scroll lands at the tail **smoothly** (motion ON) / **instantly** (motion OFF), focus moves to the last
  message so Narrator continues reading from it; affordance disappears.
- Reduced motion: streaming appends are instant; Working dot static; no row slide-in/pulse; the model sheet and
  drawer open with a plain cut (opacity fade ≤120 ms allowed).
- Reconnect (kill/restart the fixture transport): no re-offer inside the quiet window; new content covered by the
  **Since you last looked** divider.

**Record:** screen clips (motion on/off) → M4-17 / M4-18 (reduced motion).

## Probe 5 [host] — Announcer dedupe + sequential queue (Narrator)

**Setup:** Narrator ON (`Win+Ctrl+Enter`), verbosity set so it speaks toast/announcement text; fixture runner
ready to fire the five K0 case classes (active/completion/stale/duplicate/denied).

1. Fire a completion for the **non-selected** thread "CSV export" → expected speech:
   **"CSV export is ready for review."**
2. Fire the same completion event again within 5 s (duplicate case) → expected: **no repeat**.
3. Fire completions for two different threads within the 300 ms gap → expected: both announced, **one after the
   other**, distinct sentences, never merged into one utterance.
4. Fire a child completion (parent still working) → expected: **no announcement**.
5. Fire an approval decision while two review completions are queued → expected: the approval announces first
   (priority), e.g. "Import rules needs your approval."; a dropped low-priority entry is acceptable and recorded.
6. Minimize the window (unfocused) and fire a completion → expected: **"CSV export on Studio PC is ready for
   review."** (host context form). Restore focus; fire another → short form.
7. Focus the composer, start typing, fire a completion for a non-selected thread → expected: announcement fires
   once and does not interrupt dictation mid-word (desktop: acceptable if it lands between composition updates).

**Expected (general):** announcements carry thread title + verb, never raw IDs ("Completion comp-root-010…" is a
FAIL); they do not move focus; exactly one live region exists in the DOM (`#ch-announcer-live`).

**Record:** Narrator history (`Caps Lock+F1` → notification history) or clip → M4-17.

## Probe 6 [host] — Focus return around overlays

**Setup:** Narrator ON (optional; focus rectangle visible via Probe 1 ring).

1. Focus the **Astra** model chip → open the popover → `Esc` → expected: popover closes, focus is back on the
   chip (Narrator announces "Astra, button").
2. Open the popover → click the scrim → same expectation.
3. Open the Changes drawer → open the model popover inside it (nested) → `Esc` twice → expected: popover closes
   (focus → its chip), drawer closes (focus → the Changes tab/invoker). LIFO order.
4. Rename/move the invoking row while the drawer is open (fixture: row moves Working → Needs attention), then
   close the drawer → expected: focus lands on the row's **new** location (retarget), never document body.
5. Select **Mark reviewed & settle** → expected: focus moves to the **Undo** chip (announced "Undo settle,
   button"); within its window press `Enter` → expected: focus returns to the review actions; after the Undo
   window expires, the persistent **Reopen review** action remains reachable via `Tab`/overflow.
6. Toggle theme (no overlay involved) → expected: focus stays on the appearance control; scroll unchanged.

**Expected:** focus never lands on `document.body`/root after any close; the fallback `[role="log"]` transcript
region is used only when every stored invoker is disconnected.

**Record:** checklist + captures → M4-05 (focus preserved across theme toggle) / M4-17.

## Probe 7 [host] — Windows High Contrast lifecycle

**Setup:** packaged theme choice = Dark (persisted).

1. Apply a High Contrast theme (Settings → Accessibility → Contrast themes).
2. Walk probe 1's focus sweep; open the model popover; open the drawer.
3. Exit High Contrast.

**Expected:** during High Contrast the UI uses system colors (`forced-colors: active`), ring = Highlight, text
readable; app does not lose focus position; on exit the **Dark** theme is restored with layout, scroll and focus
intact. Temporary precedence is recorded for M4-05.

**Record:** captures during/after → M4-18 (High Contrast observation), M4-05.

## Probe 8 [device-day] — TalkBack scripts (Android, M4-17/18)

For the N1 device day; recorded on hardware per Runbook U:

1. **One announcement per transition:** repeat probe 5's matrix with TalkBack (`AccessibilityInfo` wrapper):
   identical strings, no repeats, child completion silent, IME hold (start typing, fire completion → speech after
   `notifyCompositionEnded()`, composition not interrupted).
2. **Traversal granularity:** on the review result, swipe through — expected stops: heading ("The export is
   ready."), body paragraph (single stop), artifact ("verified.csv, button"), each review action separately
   (references-u1.md §9.4 decision: separate stops).
3. **Row semantics:** swipe to a thread row → expected single utterance "CSV export, Ready for review, Studio PC,
   Needs attention". Section headers: "Working, 3 collapsed".
4. **48 dp audit:** enable Developer options → Pointer location; tap the composer send, Stop, both review buttons,
   model rows — every hit lands within a ≥48 dp box; icons may be visually smaller.
5. **200% + keyboard:** font scale 2.0 → title/host/question wrap, actions stack, Back dismisses keyboard with
   draft intact, model sheet opens with send/model access still reachable.
6. **Back journey:** with draft + open keyboard: Back once (keyboard closes, draft intact, still in thread),
   Back again (navigates; draft persists on return).
