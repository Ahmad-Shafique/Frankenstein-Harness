# Reference for U1 — accessibility behavior

**Consumer:** card **U1** (`integrations/t3/accessibility/`) — shared behavior specs, presentation helpers,
screen-reader probes, large type, calm streaming, Jump to latest, announcer deduplication, focus return. Gives C1/N1
exact integration patches or call sites. Reads this file plus [states.md](states.md) (the "when") and
[tokens.md](tokens.md) §5 (focus visuals).

---

## 1. Scope and mechanisms

Sections are numbered so other workflow files can cite them stably: **§2** announcements · **§3** calm streaming /
Jump to latest · **§4** focus return · **§5** focus visibility · **§6** targets, large type, names · **§7** desktop
keyboard map · **§8** reduced motion. Mechanisms: desktop uses a single polite live region plus `:focus-visible`;
Android reuses the pinned T3 announcement hook and list-animation modules adapted to these rules (per the strategy's
Android reuse table). U1 owns the shared helpers; C1/N1 own the call sites.

## 2. One announcement per transition — exact strings

One concise announcement **per actionable transition**, deduplicated: repeated events of the same kind on the same
thread do not repeat, and non-actionable transitions (child completion, parent still running) announce nothing.
Desktop mechanism: one polite live region (`role="status"`, never `assertive` for these). Android:
`AccessibilityInfo.announceForAccessibility` from the adapted T3 `useThreadStatusAnnouncements` hook.

| Transition (states.md) | Exact string |
|---|---|
| T2 completion → Needs attention | `«Thread title» is ready for review.` — e.g. **"CSV export is ready for review."** (the brief's own example) |
| T4 question | `«Thread title» asks a question.` |
| T4 approval | `«Thread title» needs your approval.` |
| T4 recovery decision | `«Thread title» needs a decision.` |
| T1 send accepted → Working | `«Thread title» is working.` |
| T3 settled | `«Thread title» was settled.` — then the Undo affordance gets focus (§4); the Undo control announces itself ("Undo settle, button") |
| T7 connection lost | `Connection lost. Showing the last confirmed state.` |
| T7 reconnect | `Connected to «host name».` |
| Model unavailable row (sheet) | row content announces the reason as part of the row: `«Model» — «plain-language reason»` |

Rules:

- The announcement carries the **thread title and the verb**, never raw IDs ("Completion abc123 finished" is a
  defect). The user must be able to act on it: the newly actionable row is reachable by normal navigation after the
  announcement — announcements **do not move focus**.
- Announcement text is a **presentation-layer string table** owned by U1; C1/N1 call a helper, they do not compose
  strings.
- Notification copy ("A thread needs your attention." on the locked phone) is P1's string set and intentionally
  generic; it is separate from these in-app strings.
- Suppression: when the user is actively typing in the composer, T1/T5-class announcements still fire once (they are
  actionable) but completion (T2) for a **non-selected** thread is announced once and does not interrupt IME
  composition on Android (deferred until composition ends if the API allows).

## 3. Calm streaming and Jump to latest

- **A result arriving while reading keeps the reader's paragraph in place.** No auto-scroll, no reflow: the new
  content appears above/below without moving the visible text (states.md §3). Anchoring is R1's read position; the
  presentation rule is U1's.
- **Jump to latest** appears when the reader is >240 px above the live tail and new output is streaming or a new
  result exists. It is a real button: reachable by keyboard and TalkBack ("Jump to latest, button"), activates with
  Enter/Space/tap, scrolls (instantly under reduced motion) to the tail and **moves focus to the last message** so
  screen-reader reading continues from there.
- With reduced motion: lists update **without moving or pulsing rows** — no slide-in, no reflow animation, no
  pulsing Working dot, no blinking caret. Content changes are pure DOM/element changes.
- Streaming chunks append without per-chunk announcements. The completion (T2) announces **once**, not per chunk.
- During a long streamed answer with TalkBack: scrolling up by touch must not trigger auto-snap-back; reading order
  follows visual order; the answer is one traversal, with code blocks as a single focusable element with its
  accessible name (language if known) rather than per-token focus stops.

## 4. Focus return rules

| Trigger | Where focus goes |
|---|---|
| Model sheet / drawer / any overlay closes (X, scrim, Esc, back) | The control that invoked it (model chip, drawer tab, row). |
| Theme toggle | The appearance control (unchanged position), layout and scroll preserved. |
| Settle | The **Undo** chip (the one deliberate focus move — caused by the user's own click; announced as part of "was settled"). |
| Undo | Returns to the result block's review actions. |
| Thread row move in the rail while another thread is open | No focus change; announcement only. |
| Selecting a thread from the rail | The transcript (top of the last-read region, not the composer). |
| Keyboard open / dismiss on Android | The focused field stays visible; draft preserved; no focus reset. |
| Notification deep link | After auth, the named thread opens; focus at the first unseen item, **not** past skipped content (R1 read position). |
| Host reconnect | Focus and scroll unchanged. |
| Component under focus is removed by a transition (row moved) | Focus moves to the row's new location (same item, new section). |

Focus is never dropped to `document.body`/root by default; `:focus-visible` semantics distinguish mouse from
keyboard focus (§5).

## 5. Focus visibility, both themes

- 2 px `--ch-focus` ring, 2 px offset, on every interactive element (tokens.md §5). `outline: none` without a
  replacement is a defect.
- Both themes checked explicitly: ring on `#FAF8F4` (light) and on `#252623`/`#30302E` (dark); on clay-filled
  controls the offset gap preserves contrast; Windows High Contrast temporarily takes precedence (M4-05 records
  this).
- Verify in: transcript, composer, chips, model sheet rows, review buttons, rail rows, drawer tabs, overflow menus.
- Touch may suppress the ring for touch-initiated focus only (web `:focus-visible`; RN focus semantics) — never for
  keyboard, switch, or TalkBack navigation focus.

## 6. Large type, targets and labels

- **Targets:** 44 CSS px minimum on touch web, **48 dp on Android** (M4-16). Visible icons may stay 16–20 px inside
  the target. Measure Stop, review buttons, model rows, chips, rail rows, composer send.
- **200% text** (Android font scale 2.0 / comparable web zoom): title, host and question wrap; action buttons stack;
  nothing clips or truncates the question; code/diff blocks scroll horizontally in place; keyboard-open journey
  completes (M4-18).
- **Accessible names:** every icon-only control named — send ("Send"), stop ("Stop"), copy ("Copy result"),
  ellipsis ("More actions"), appearance ("Switch to dark theme"), overflow ("Thread options"), grab-handle sheet
  close ("Close"), search ("Search models"), attachment plus ("Add attachment"). Names come from the same string
  table as §2.
- **Row semantics (Android):** a thread row announces as one element: "«Title», «reason», «host», «section»" —
  e.g. "CSV export, Ready for review, Studio PC, Needs attention". Section headers announce their collapsed/expanded
  state and count.
- Diff lines announce sign first ("Added: …" / "Removed: …"), not just color.

## 7. Desktop keyboard map

Standard web keys; no custom chord zoo. All of this is exercised by M4-05's keyboard observation.

| Key | Action |
|---|---|
| `Tab` / `Shift+Tab` | Move through: workspace switcher → New thread → search → section headers → thread rows → header pickers → transcript region → review actions → composer → drawer (if open, drawer cycles before returning). Logical order at all widths. |
| `↑` / `↓` | Move thread selection within/across sections (roving tabindex in the rail; wraps at list ends, announces section crossing). |
| `Enter` / `Space` | Activate: open thread, expand/collapse section, press button, select model row, toggle chip. |
| `Home` / `End` | First/last row within the focused list. |
| `Esc` | Close drawer/sheet/popover with focus return (§4). Esc does not clear a draft. |
| `Ctrl+Enter` | Send from the composer. |
| `Ctrl+Alt+N` | New thread (focus lands in the composer). |
| `Ctrl+F` | Focus sidebar search. |
| `Ctrl+Shift+C` | Copy result (same as the quiet copy action). |
| `?` (when not typing) | Keyboard shortcut cheat sheet. |
| Left/Right in transcript | Collapse/expand the focused code block; in the drawer, move between tabs. |

Focus order rule: expanding/collapsing a section or a row moving groups must not reset the user's tab position
beyond the affected region.

## 8. Reduced motion summary (normative)

All of tokens.md §4 applies. In one line: **under reduced motion, every state change is instant, lists never move or
pulse rows, and opacity fades ≤120 ms are the only permitted animation.** U1's probe list: result arrival while
reading, Jump to latest, model sheet open/close, row group change, theme toggle.

## 9. Open questions for U1 (from V0)

1. Windows High Contrast interplay with the clay focus ring — needs a packaged check (M4-05).
2. Announcement queueing when two threads complete near-simultaneously: proposed = sequential (one string each,
   300 ms apart), never merged. Confirm against the announcer helper's real behavior.
3. Whether the completion announcement should include the host name when the app is unfocused on desktop
   (proposed: yes — "CSV export on Studio PC is ready for review." when the window lacks focus). Needs U1 decision.
4. TalkBack traversal granularity of the result block (heading / body / artifact / actions as separate stops —
   proposed) to be probed on hardware per Runbook U.
