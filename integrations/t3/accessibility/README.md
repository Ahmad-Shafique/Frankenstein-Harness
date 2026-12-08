# M4 accessibility helpers (card U1)

**Owner:** card U1, attempt 01 · branch `m4/U1-01` · base `3e851f9` · contract **M4/1** =
`ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581` (integrated at `1fe6448`).

Shared accessibility behavior for Frankenstein Harness M4 clients, implementing
[references-u1.md](../../../docs/design/milestone-4/workflow/references-u1.md) (the integrated V0 walkthrough, binding
input) plus tokens.md §4–§5. Consumers: **C1** (desktop web view, `integrations/t3/desktop-ui/`) and **N1**
(Android/RN, `integrations/t3/android/ui/`). U1 owns these helpers and the string table; **C1/N1 own the call
sites** and must not compose announcement strings or focus/motion logic locally.

## Layout

```
core/    Pure policy modules. Zero imports, no DOM/RN, injectable clock. Node-testable.
web/     Thin DOM adapters over core (framework-agnostic; React-safe; spike-safe).
native/  Thin RN wrappers over core. RN modules are INJECTED (type-level only) so the
         modules load in plain node and stay at N1's dependency edge.
tests/   Plain node:assert suite (no framework, no install).
```

| Module | Implements (references-u1.md) | Consumed by |
|---|---|---|
| `core/strings.ts` | §2 exact strings, §6 accessible names/row/section/diff/model-row labels | C1, N1 (never compose strings) |
| `core/announcer-policy.ts` | §2 dedupe + sequential queue | via web/native announcers |
| `web/announcer.ts` | §2 single polite live region (`role="status"`) | C1 |
| `native/announcer.ts` | §2 AccessibilityInfo wrapper + IME hold | N1 |
| `core/focus-return-stack.ts` + `web/focus-return.ts` | §4 focus return | C1 (N1 via RN focus APIs + core) |
| `web/focus-visibility.ts` | §5 2 px accent ring, both themes, forced-colors | C1 |
| `core/touch-target.ts` + `native/touch-target.ts` | §6 48 dp targets (M4-16) | N1 (web: CSS min sizes) |
| `core/large-type.ts` + `web/large-type.ts` | §6 / M4-18 200% stacking | C1 (N1: fontScale from RN) |
| `core/jump-anchoring.ts` + `web/jump-to-latest.ts` | §3 calm streaming / Jump to latest | C1 (N1: same core math) |
| `core/motion-preference.ts` + `web/reduced-motion.ts` + `native/reduced-motion.ts` | §8 reduced motion | C1, N1 |
| `native/back-handler.ts` | §4 keyboard/draft rows (M4-18) | N1 |

## How C1 (web) consumes each helper

Import from the sibling tree (`integrations/t3/desktop-ui/*` → `../accessibility/web/…`), or copy the single files —
they are dependency-free. Exact diffs: [integration-patches.md](integration-patches.md) (C1 section).

1. **Bootstrap once** (App root): `createAnnouncer()` — mounts the single `role="status"` live region;
   `applyFocusRing(document)` — injects the 2 px accent ring CSS (theme-aware, forced-colors aware);
   `createReducedMotionSwitch({ initialUserSetting })` bound to the persisted appearance settings.
2. **Transitions** (states.md T1–T7): wherever a K0 group/attention-reason change lands (sidebar rows, result block),
   call `announcer.announce({ kind, threadTitle, hostName })`. The policy dedupes, queues sequentially and drops
   overflow; `preferHostContext: !document.hasFocus()` is applied automatically by the adapter.
3. **Overlays** (model picker popover, drawer, menus): `const id = focusReturn.openOverlay()` on open;
   `focusReturn.closeOverlay(id)` on close/Esc/scrim; `focusReturn.retargetWhere(...)` when the invoking row moves
   sections. Settle→Undo is a deliberate move: focus the Undo chip and call `focusReturn.forget(id)`.
4. **Transcript**: `createJumpController({ scroller, motion, onOfferChange, onJump })` — call `onStreamTick()` after
   stream chunks, `onContentInserted({ pxAboveAnchor })` when a result lands, `onScroll()` on scroll, and render the
   Jump affordance from `onOfferChange` (accessible name comes from `accessibleNames.jumpToLatest`).
5. **Large type**: `observeLargeType({ container, rowElement, onChange })` → toggle `ch-actions-stack` on the review
   action row (stacks at 200% or on measured overflow).

## How N1 (Android) consumes each helper

Exact diffs: [integration-patches.md](integration-patches.md) (N1 section).

1. **Announcements**: replace the upstream string composition in `useThreadStatusAnnouncements` with
   `createNativeAnnouncer({ accessibilityInfo: AccessibilityInfo, isImeComposing })` — same dedupe policy, IME-held
   completions released by `notifyCompositionEnded()`.
2. **48 dp targets**: `touchTargetProps(measuredSize, { label })` spread onto Pressables (composer send, Stop,
   review buttons, model rows) from `onLayout` measurements.
3. **Back/draft**: `createBackDraftGuard({ backHandler: BackHandler, isKeyboardVisible, dismissKeyboard,
   hasUnsavedDraft, closeOverlay })` — Back consumes the first press to dismiss the keyboard / close the sheet and
   never clears a draft (M4-18, states.md §4/§5).
4. **Reduced motion**: `createNativeReducedMotion({ accessibilityInfo: AccessibilityInfo })` → `load()` on mount,
   gate `threadListAnimations` and sheet transitions with `isReduced()` (lists never move or pulse rows).

## Probe protocol

Observable behavior is verified by [probes.md](probes.md) — seven scripted probes for this host (Windows Narrator +
Windows settings) and the physical Android day (TalkBack steps included for the M4-17/18 device day). Run order:
probes 1–2 (visual + keyboard) need only the running web view; probes 3–7 need Narrator/High Contrast toggles and
the fixture stream. Each probe names the acceptance row it feeds (M4-05/16/17/18) and records pass/fail + capture.

## Tests (this host, dependency-light)

```powershell
node integrations/t3/accessibility/tests/run-tests.mjs
# Or set $env:NODE to a Node executable and invoke & $env:NODE with the script path.
```

- Requires Node ≥ 22.18 (native TS type-stripping; cores use erasable-only syntax).
- The original N0 host provisioned Node 26.13.1 (win-x64); its archive SHA-256 was
  verified against nodejs.org `SHASUMS256.txt`
  (`e2edda75bfb089654705cf65a13b58933bfd5f57148e8ebda916f58a2474f1f7`). That recorded
  host install is historical; current commands use Node from PATH or an explicit executable.
- Expected output ends with **`37 passed, 0 failed`**, exit code 0, runtime < 1 s.
- A tsconfig-strict typecheck (C1/N1 bundlers) is compatible: all cores are erasable-only TS with explicit
  `.ts` import specifiers.

## Decisions made on V0's open U1 questions (references-u1.md §9)

1. **High Contrast (§9.1)** — decided: under `forced-colors: active` the ring color is the **system `Highlight`**
   color and all accent theming defers to system colors; on exit the packaged Light/Dark choice is restored (Windows
   persistence, no code needed). Ring width/offset unchanged. Probed in probes.md #7; final record belongs to
   M4-05.
2. **Near-simultaneous announcements (§9.2)** — decided: **sequential, never merged**. Policy delivers
   one string per transition with ≥300 ms spacing (`queueGapMs`), max queue 3; on overflow the **lowest priority**
   entry is dropped and a decision (question/approval/recovery, priority 3) replaces queued lower-priority entries.
   Same-kind+thread repeats are suppressed inside a 5 s dedupe window even if they arrive while queued.
3. **Host name when unfocused (§9.3)** — decided: **yes, adopted**. When the window lacks focus, the completion
   string is `"«title» on «host» is ready for review."`; focused, the short form. Implemented as
   `preferHostContext` (the web adapter feeds it from `document.hasFocus()`); N1 passes it for background-thread
   completions.
4. **TalkBack traversal granularity (§9.4)** — kept as proposed (heading / body / artifact / actions as separate
   stops); it is a hardware-day probe (probes.md #8 notes the TalkBack script) and cannot be verified on this host.

## Change protocol

String or policy changes are proposals back to this folder (U1 owns it) via the integration owner; C1/N1 record
adopted-vs-deviated call sites in their receipts. Contract alignment: kinds map to K0's
`resultingGroup`/`resultingAttentionReason` vocabulary (`needs_attention|working|settled`,
`ready_for_review|approval|question|recovery`) from `tests/fixtures/m4/contracts/` (M4/1, SHA above).
