# Semantic design tokens — `--ch-*`

**Card V0 · attempt 01 · M4-plan-r5.** One token set for both surfaces: web CSS custom properties on the desktop web
view (C1) and a React Native theme object on Android (N1). Every token is **semantic** (named for its job, never for
its color) so light/dark is a value swap, not a re-design. Sampled values come from the supplied proofs; the brief
states they are **starting points** — packaged-UI contrast checks (M4-05) may tune values without renaming tokens.

Usage rule of the milestone: **quiet neutral canvas, one clay accent for decision / focus / selection, legible code
and diff colors, text labels for status.**

---

## 1. Color tokens

| Token | Light | Dark | Job |
|---|---|---|---|
| `--ch-canvas` | `#FAF8F4` | `#252623` | App and transcript canvas. Sampled Claude Web pair (brief). |
| `--ch-surface` | `#FFFFFF` | `#30302E` | Raised surfaces: composer, artifact pill, cards, model sheet. Sampled composer pair. |
| `--ch-surface-muted` | `#F1EEE6` | `#2B2C28` | Rail background, search field fill, hover card background, connection banner. |
| `--ch-surface-selected` | `#ECE7DB` | `#3B3C36` | Selected thread row fill (the "filled row + text label" pair from the proof). |
| `--ch-surface-hover` | `#F3F0E8` | `#32332E` | Hover on rows, chips, list items. |
| `--ch-bubble-user` | `#EFEAE1` | `#3B3C38` | Compact right-aligned user bubble. ChatGPT 043 reference is `#F5F5F5` on `#FFFFFF`; warmed here to sit on the paper canvas. Verify against packaged capture. |
| `--ch-text` | `#22211F` | `#F0EFED` | Primary text: body, titles, buttons. |
| `--ch-text-secondary` | `#6E6B65` | `#A9A7A1` | Reason lines, captions, placeholder, route lines, status text labels. |
| `--ch-text-muted` | `#76716A` | `#9A9892` | Quietest text: empty-state graphic, disabled labels, timestamps. Tuned to ≥ 4.5:1 on canvas and surface. |
| `--ch-text-on-accent` | `#FFFFFF` | `#FFFFFF` | Text/icons on clay fills. |
| `--ch-accent-ink` | `#994524` | `#E69377` | Clay text/icons on `--ch-accent-soft`; tuned to ≥ 4.5:1. |
| `--ch-accent-fill` | `#A94F30` | `#A94F30` | Filled primary button background with `--ch-text-on-accent` (5.46:1). |
| `--ch-accent-fill-pressed` | `#8F4127` | `#8F4127` | Pressed filled button (7.11:1 with white). |
| `--ch-accent` | `#C15F3C` | `#D97757` | **Clay. Decision, focus, selection — nothing else.** Focus ring, selected checkmark, needs-attention dot, accent wash base. |
| `--ch-accent-pressed` | `#A94F30` | `#C4683F` | Pressed state of accent fills. |
| `--ch-accent-soft` | `#F2DDD3` | `#46332B` | Accent wash (~15% accent over canvas): approval card, Undo chip, selected model row tint. |
| `--ch-hairline` | `#E5E1D8` | `#3B3C37` | 1 px borders: row separators, chip outlines, divider hairlines. |
| `--ch-hairline-strong` | `#D6D2C8` | `#4A4B45` | Input and outlined-button borders that must read on canvas. |
| `--ch-focus` | `#C15F3C` | `#D97757` | Focus indicator. Alias of `--ch-accent`; deliberately never a gray. |
| `--ch-danger` | `#9C3A28` | `#E58B76` | Failure / denied disposition text and destructive confirmation only. Never for review actions or "offline" (that is a status label, not an alarm). |

Status colors are **text labels** with an optional small dot; they use existing tokens, no extra hues:

| Status label | Dot | Text |
|---|---|---|
| Ready for review | `--ch-accent` | `--ch-text-secondary` (bold on selected row) |
| Approval needed / Question | `--ch-accent` | `--ch-text-secondary` |
| Working | `--ch-text-muted` (calm pulse) | `--ch-text-secondary`, naming the activity |
| Settled | `--ch-text-muted` (check) | `--ch-text-muted` |
| Offline / last seen | `--ch-text-muted` | `--ch-text-secondary` ("Offline · last seen 14:32") |

### Code and diff colors (both themes)

| Token | Light | Dark | Job |
|---|---|---|---|
| `--ch-code-bg` | `#F3F1EA` | `#1D1E1B` | Code block background (sits *on* canvas, never pure white/black). |
| `--ch-code-text` | `#33322F` | `#E4E2DE` | Code text. |
| `--ch-code-muted` | `#8A877F` | `#8A8880` | Line numbers, punctuation, prompt marks. |
| `--ch-diff-add-bg` | `#E7F0E3` | `#223528` | Added-line background. |
| `--ch-diff-add-fg` | `#2F6B33` | `#7FC48C` | Added-line sign (`+`) and count. |
| `--ch-diff-del-bg` | `#F6E4E0` | `#3C2622` | Deleted-line background. |
| `--ch-diff-del-fg` | `#A03D2C` | `#E79B8A` | Deleted-line sign (`−`) and count. |

Added/deleted lines are always distinguished **by sign and color together** (Changes drawer, ChatGPT 139 reference).

### Contrast rules (checked at packaging, M4-05)

- `--ch-text` on `--ch-canvas` and on `--ch-surface` ≥ 7:1 in both themes.
- `--ch-text-secondary` on both canvases ≥ 4.5:1.
- `--ch-text-on-accent` on `--ch-accent-fill` ≥ 4.5:1 in both themes (5.46:1 measured with `#A94F30`).
- `--ch-accent-ink` on `--ch-accent-soft` ≥ 4.5:1 in both themes.
- `--ch-text-muted` on `--ch-canvas` and `--ch-surface` ≥ 4.5:1 in both themes.
- Focus ring `--ch-focus` must differ from adjacent surfaces by ≥ 3:1 non-text contrast in both themes.
- If a packaged combination fails, tune the *value*, keep the *name*, and record it in the M4-05 receipt.

---

## 2. Type

| Token | Web | Android (RN) | Job |
|---|---|---|---|
| `--ch-font-sans` | `"Segoe UI", -apple-system, "Inter", Roboto, "Helvetica Neue", Arial, sans-serif` | system default (Roboto) | Controls, transcript body, replies. Humanist sans per brief. |
| `--ch-font-serif` | `"Georgia", "Iowan Old Style", "Times New Roman", serif` | `serif` (Noto Serif) | **Restrained serif for short completion / empty-state headings only** (a few words, never paragraphs). |
| `--ch-font-mono` | `"Cascadia Mono", Consolas, "Roboto Mono", monospace` | `monospace` | Code, diffs, native IDs in details. |

| Scale token | Size/line (web) | Android | Weight | Job |
|---|---|---|---|---|
| `--ch-fs-caption` / `--ch-lh-caption` | 13/18 px | 12/16 sp | 400 | Reason lines, Since-you-last-looked, timestamps, route lines |
| `--ch-fs-secondary` / `--ch-lh-secondary` | 14/20 px | 14/20 sp | 400 | Secondary copy, banner text |
| `--ch-fs-body` / `--ch-lh-body` | 16/24 px | 16/24 sp | 400 | **Transcript body, replies, questions. The default.** |
| `--ch-fs-row-title` / `--ch-lh-row-title` | 15/20 px | 16/22 sp | 600 | Thread row titles, button labels |
| `--ch-fs-title` / `--ch-lh-title` | 20/28 px | 20/28 sp | 600 | Thread title (header) |
| `--ch-fs-display` / `--ch-lh-display` | 24/32 px serif | 24/30 sp serif | 400 | Completion heading ("The export is ready."), empty-state heading |

Rules: body text is never below 16 px/16 sp in the reading column. Serif is for **short** headings only; long replies,
code and diffs keep their reading styles. Weight range is 400/600 — no lighter weights on colored surfaces.

---

## 3. Layout

| Token | Value | Job |
|---|---|---|
| `--ch-rail-width` | 264 px (clamp 240–280) | Desktop sidebar rail at full width (brief). |
| `--ch-header-height` | 56 px | Desktop conversation header; phone header derives 56–64 dp from type. |
| `--ch-measure` | 680 px max (65–78 characters) | Reading column; bubbles right-align to this edge. |
| `--ch-drawer-width` | 400 px (clamp 360–440) | Contextual drawer (Changes / Activity / Plan / Readiness). |
| `--ch-narrow-breakpoint` | 960 px | Below this, rail and drawer become independently dismissible overlays; the conversation gets the freed space. |
| `--ch-touch-web` | 44 CSS px | Minimum interactive target, touch web. |
| `--ch-touch-android` | 48 dp | Minimum interactive target, native Android (M4-16). Visible icons may stay 16–20 px inside the target. |
| `--ch-gesture-clearance` | 16 dp + system inset | Bottom clearance above the Android gesture area. |
| `--ch-space-1…7` | 4, 8, 12, 16, 24, 32, 48 | Spacing scale; all gaps are one of these. |

| Radius token | Value | Job |
|---|---|---|
| `--ch-radius-row` | 8 px | Thread rows, menu items |
| `--ch-radius-control` | 10 px | Buttons, artifact pill, chips |
| `--ch-radius-bubble` | 18 px | User bubble |
| `--ch-radius-composer` | 28 px (pill) | Composer field; generous rounded shoulders per Claude iOS reference |
| `--ch-radius-sheet` | 28 px | Top corners of bottom sheet / model sheet |

---

## 4. Motion

| Token | Value | Job |
|---|---|---|
| `--ch-motion-fast` | 120 ms | Hover, chip presses, focus ring fade-in |
| `--ch-motion-base` | 200 ms | Row state changes, Undo chip, banner appear |
| `--ch-motion-sheet` | 280 ms | Model sheet / drawer slide, standard curve |
| `--ch-ease` | `cubic-bezier(0.2, 0, 0, 1)` | Standard curve (RN: `Easing.out(Easing.cubic)` equivalent feel) |

**Reduced motion (`prefers-reduced-motion` / Android "Remove animations") — non-negotiable behavior:**

- All durations resolve to **0 ms** except opacity, which may keep `--ch-motion-fast`.
- Lists update **without moving or pulsing rows**: a row changing group appears in its new section with no slide,
  no reflow animation, no pulsing dot (the Working dot becomes static).
- Streaming caret does not blink; new stream chunks append without scroll animation (instant stick or instant jump).
- Jump to latest scrolls **instantly**.
- Sheets and drawers appear/disappear with a plain cut; the scrim does not fade.
- Nothing ever auto-scrolls with animation when a result arrives while reading (U1 §3).

---

## 5. Focus treatment

| Token | Value | Job |
|---|---|---|
| `--ch-focus-width` | 2 px | Ring stroke |
| `--ch-focus-offset` | 2 px | Gap between control and ring |

- Visible keyboard focus on **every** interactive element, both themes: 2 px `--ch-focus` ring with 2 px offset,
  outside the control (never only an inner glow — inner fills disappear on dark hairline-bordered controls).
- On clay-filled controls the ring is `--ch-focus` (accent) at full opacity — contrast against canvas comes from the
  offset gap, which shows the canvas color between button and ring.
- Focus is **never removed** (`outline: none` without replacement is a defect). Custom controls (rows, chips, model
  rows) implement the same ring.
- Hover, keyboard focus and touch-details all reveal the same thread hover card (C1 §3) — one behavior, three
  triggers.
- Touch devices may suppress the ring for *touch*-initiated focus only (`:focus-visible` on web;
  `focusable` semantics on RN) — never for keyboard/switch access focus.

---

## 6. Web ↔ React Native mapping

| Web (C1) | Android (N1) |
|---|---|
| CSS custom properties on `:root[data-theme="light|dark"]` | `Theme` object: `theme.color.canvas` etc., one object per theme, provided by a context provider |
| `--ch-canvas` → `background` | `canvas` |
| `--ch-accent` → `backgroundColor`/`borderColor` | `accent` |
| `--ch-measure` → `maxWidth` on the transcript column | `measure` (window width clamps it on phones) |
| `--ch-touch-web` → `minWidth/Height: 44` | `touchAndroid` → hitSlop/`minHeight: 48` |
| `prefers-reduced-motion` media query | `AccessibilityInfo.isReduceMotionEnabled` listener |
| `:focus-visible` ring styles | `FocusVisualStyle` shared helper from U1 |

Tokens are the contract: **C1 and N1 must not introduce raw hex values in component code.** A new visual need that
no token covers is a proposal back to this file (via the integrator), not a local constant.

---

## 7. Icon delivery

Use the pinned T3 family's existing file, copy, chevron, plus, arrow-up, stop, check, sun and moon vectors where
available; redraw as vectors where missing (record provenance per the strategy). Sizes 16–20 px, consistent stroke
weight (1.5 px at 16 px), padded to the full touch target. Every icon-only control (send, copy, ellipsis, overflow,
appearance) carries an accessible name (U1 §6). Provider identity stays in the harness selector — no vendor
wordmarks in the chrome.
