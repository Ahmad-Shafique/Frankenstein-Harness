# Integration patches — exact call sites for C1 and N1

**Contract:** U1 owns `integrations/t3/accessibility/`; C1/N1 own their call sites. Patches are minimal and additive:
import a helper, call it at the named site, no refactors. Helpers are **dependency-free single files** — if a
bundler cannot reach across `integrations/t3/`, copy the imported file(s) into the consumer tree unchanged and note
the copy in the consumer receipt (the file header names U1 as owner).

C1 and N1 started in parallel, so paths below are the **planned** trees per the assignment ledger
(`integrations/t3/desktop-ui/`, `integrations/t3/android/ui/`) with component names derived from the pinned upstream
modules in docs/MILESTONE-4.md ("T3 code to use"). **If your actual tree diverges, the call-site contract is the
function signature, not the filename** — apply the same call at your equivalent site and record it.

---

## C1 — desktop web view (`integrations/t3/desktop-ui/`)

### C1.0 Bootstrap (once, App root)

Planned file: `integrations/t3/desktop-ui/src/bootstrap.ts` (or `main.tsx`; spike fallback:
`integrations/t3/host/spike/spike.js` as a classic script — see C1.7).

```diff
+ import { createAnnouncer } from "../../accessibility/web/announcer.ts";
+ import { applyFocusRing } from "../../accessibility/web/focus-visibility.ts";
+ import { createReducedMotionSwitch } from "../../accessibility/web/reduced-motion.ts";
+ import { DEFAULT_FOCUS_RING } from "../../accessibility/web/focus-visibility.ts";
+
+ export const announcer = createAnnouncer();
+ export const motion = createReducedMotionSwitch({
+   initialUserSetting: persistedPreferences.reduceMotion, // "reduce" | "no_preference" | null
+ });
+ applyFocusRing(document, DEFAULT_FOCUS_RING); // 2px accent ring, both themes + forced-colors
```

Announce from ONE place — the thread-state change handler (K0 events → UI):

Planned file: `integrations/t3/desktop-ui/src/state/threadProjection.ts` (wherever K0
`resultingGroup`/`resultingAttentionReason` land in view state).

```diff
+ import { announcer } from "../bootstrap";
+ import type { AnnouncementEvent } from "../../../accessibility/core/strings.ts";
+
  function onThreadStateChanged(thread: ThreadView, reason: AttentionReason | null) {
    // ...existing render/update code...
+   const kind = toAnnouncementKind(reason, thread.group);
+   if (kind) {
+     announcer.announce({
+       kind,
+       threadTitle: thread.title,          // human title, never a native ID
+       hostName: thread.hostFriendlyName,  // "Studio PC"
+     });
+   }
  }
+
+ function toAnnouncementKind(reason, group): AnnouncementEvent["kind"] | null {
+   switch (reason) {
+     case "ready_for_review": return "ready_for_review";
+     case "question":         return "question";
+     case "approval":         return "approval_needed";
+     case "recovery":         return "recovery_decision";
+   }
+   if (group === "settled")  return "settled";
+   if (group === "working")  return "working";
+   return null; // child completion / no actionable transition
+ }
```

Note: `connection_lost`/`connected` announcements come from the bridge reconnect handler
(`notifyConnectionLost()` / `notifyReconnected(hostName)`), also via `announcer.announce`.

### C1.1 Focus return — model picker popover

Planned file: `integrations/t3/desktop-ui/src/components/chat/ProviderModelPicker.tsx`
(upstream component name; A0 spike equivalent: the model chip in `spike.js`).

```diff
+ import { createFocusReturnManager } from "../../../accessibility/web/focus-return.ts";
+
+ const focusReturn = createFocusReturnManager();
+ let overlayId: number | null = null;
+
  function openModelPopover() {
+   overlayId = focusReturn.openOverlay();
    setOpen(true);
  }
  function closeModelPopover() {
    setOpen(false);
+   if (overlayId !== null) focusReturn.closeOverlay(overlayId);
+   overlayId = null;
  }
```

The invoker (model chip) is captured automatically from `document.activeElement` at open; closing restores it. If
the popover is a nested layer (drawer → popover), openOverlay/closeOverlay nest correctly (LIFO).

### C1.2 Focus return — contextual drawer + theme toggle

Planned files: `integrations/t3/desktop-ui/src/components/ThreadDrawer.tsx`,
`integrations/t3/desktop-ui/src/components/AppearanceControl.tsx` (planned names; same pattern as C1.1).

Drawer: `openOverlay()` when the drawer mounts, `closeOverlay(id)` on Esc/scrim/close — Esc must not clear the
draft (remove any draft-clearing key handler on Esc). Theme toggle keeps its own focus (no overlay): do nothing —
U1 rule "theme toggle: focus stays on the appearance control, scroll preserved".

Settle → Undo chip (deliberate move, references-u1.md §4):

```diff
  function onMarkReviewedAndSettle() {
    settle();
+   requestAnimationFrame(() => {
+     undoChipRef.current?.focus();          // the one deliberate focus move
+     announcer.announce({ kind: "settled", threadTitle: thread.title });
+   });
  }
```

### C1.3 Jump-to-latest — transcript scroller

Planned file: `integrations/t3/desktop-ui/src/components/ChatView.tsx` (upstream component; the transcript scroller
element and stream append live here).

```diff
+ import { createJumpController } from "../../../accessibility/web/jump-to-latest.ts";
+ import { motion } from "../bootstrap";
+ import { accessibleNames } from "../../../accessibility/core/strings.ts";
+
+ const jump = createJumpController({
+   scroller: transcriptRef.current!,
+   motion,
+   onOfferChange: (visible) => setShowJump(visible),
+   onJump: () => persistReadPosition(),        // R1 read position hook
+ });
+
  // after appending stream chunks:
+ jump.onStreamTick();
  // after a completion/result lands (pxAboveAnchor = measured height of new
  // content above the reader's anchor element; 0 when it appended at the tail):
+ jump.onContentInserted({ pxAboveAnchor });
  // on the scroller's scroll event:
+ jump.onScroll();
  // after a bridge reconnect:
+ jump.notifyReconnect();
  // render the affordance when visible:
- {null}
+ {showJump && (
+   <button onClick={() => jump.jump()} aria-label={accessibleNames.jumpToLatest}>
+     Jump to latest
+   </button>
+ )}
```

Transcript requirements in the same file: message wrapper `data-ch-message`, streaming tail marked
`data-ch-live-tail` while streaming, code blocks single-focusable (`tabindex="0"` + aria-label).

### C1.4 Focus-visibility CSS

Planned file: `integrations/t3/desktop-ui/src/styles/theme.css` — keep tokens `--ch-focus`,
`--ch-focus-width`, `--ch-focus-offset` in theme.css; the ring rules come from U1:

```diff
+ /* injected by bootstrap.ts applyFocusRing(document, DEFAULT_FOCUS_RING) —
+    do not duplicate rules here; override ONLY the two custom properties per theme */
```

Never ship `outline: none` without the ring (lint rule suggestion for C1's stylelint: ban `outline:\s*none` outside
`:focus:not(:focus-visible)`).

### C1.5 Large-type stacking (200%)

Planned file: `integrations/t3/desktop-ui/src/components/ReviewActions.tsx` (planned; the
**Mark reviewed & settle / Request changes** row).

```diff
+ import { observeLargeType, stackClassFor } from "../../../accessibility/web/large-type.ts";
+
+ useEffect(() => {
+   const observer = observeLargeType({
+     container: contentColumnRef.current!,
+     rowElement: rowRef.current!,
+     onChange: (decision) => setStacked(decision.stacked),
+   });
+   return () => observer.dispose();
+ }, []);
- <div className="review-actions" ref={rowRef}>
+ <div className={stacked ? "ch-actions-stack" : "ch-actions-row"} ref={rowRef}>
```

CSS (theme.css): `.ch-actions-stack { display:flex; flex-direction:column; } .ch-actions-stack > * { width:100%; }`
— buttons ≥44 CSS px tall at every scale.

### C1.6 Reduced motion — list animations

Planned file: `integrations/t3/desktop-ui/src/lib/threadListAnimations.ts` (adapted from upstream).

```diff
+ import { motion } from "../bootstrap";
  export function rowTransitionConfig() {
-   return { type: "spring", stiffness: 300, damping: 30 };
+   if (motion.isReduced()) return { duration: 0 };
+   return { type: "spring", stiffness: 300, damping: 30 };
  }
```

Also gate: Working-dot pulse (static under reduced motion), sheet/drawer slide (instant), caret blink (off), and
`scrollTo({ behavior })` choices (the jump controller already does this).

### C1.7 A0 spike fallback (optional, until the React tree lands)

`integrations/t3/host/spike/spike.js` is a classic script (no bundler). To exercise helpers early, either
(a) load them as ES modules: `<script type="module" src="../../accessibility/web/bootstrap-spike.js">` with a
hand-stripped copy (helpers are erasable-only TS — removing annotations yields valid JS), or (b) skip: the probes
below can run against the React tree once C1.0–C1.6 land. C1 decides; record which in the C1 receipt.

---

## N1 — Android / React Native (`integrations/t3/android/ui/`)

### N1.1 Announcements — replace upstream string composition

Planned file: `integrations/t3/android/ui/src/features/threads/useThreadStatusAnnouncements.ts`
(upstream module named in docs/MILESTONE-4.md "Android source reuse").

```diff
- import { AccessibilityInfo } from "react-native";
+ import { AccessibilityInfo } from "react-native";
+ import { createNativeAnnouncer } from "../../../../accessibility/native/announcer.ts";
+ import { toAnnouncementEvent } from "../threads/announcementMapping";
+
- const announce = (message: string) => AccessibilityInfo.announceForAccessibility(message);
+ const announcer = createNativeAnnouncer({
+   accessibilityInfo: AccessibilityInfo,
+   isImeComposing: () => composerStore.getState().isComposing,
+ });
+
+ // ONE call site for lifecycle events (K0 groups/reasons -> kind mapping
+ // identical to C1's toAnnouncementKind):
+ export function announceTransition(thread: ThreadView, reason: string | null, group: string) {
+   const event = toAnnouncementEvent(thread, reason, group);
+   if (event) announcer.announce(event, { preferHostContext: !isThreadSelected(thread) });
+ }
+ export function notifyCompositionEnded() { announcer.notifyCompositionEnded(); }
```

`toAnnouncementEvent` mirrors C1's `toAnnouncementKind` (share the mapping table from
`core/strings.ts` kinds; do not compose sentences locally — upstream message templates are deleted).
Composer calls `notifyCompositionEnded()` on `onEndEditing`/blur.

### N1.2 48 dp targets — composer send, Stop, review buttons, model rows

Planned files: `integrations/t3/android/ui/src/features/threads/ThreadComposer.tsx`,
`integrations/t3/android/ui/src/features/threads/ReviewActionBar.tsx`,
`integrations/t3/android/ui/src/features/model/ModelPickerSheet.tsx` (planned names).

```diff
+ import { touchTargetProps, stopButtonProps } from "../../../../accessibility/native/touch-target.ts";
+
  <Pressable
    onLayout={(e) => (sendSize.current = e.nativeEvent.layout)}
    {...touchTargetProps(sendSize.current, { label: "send" })}
  />
  {/* Stop: distinct name; moved out of the review action stack */}
  <Pressable {...stopButtonProps(stopSize.current)} />
```

Re-apply props in `onLayout` (measurement may arrive after first render — `touchTargetProps` yields zero slop
until measured).

### N1.3 Back / draft preservation

Planned file: `integrations/t3/android/ui/src/features/threads/ThreadComposer.tsx` + screen shell
(`ThreadScreen.tsx`, planned).

```diff
+ import { createBackDraftGuard } from "../../../../accessibility/native/back-handler.ts";
+
+ useEffect(() => {
+   const guard = createBackDraftGuard({
+     backHandler: BackHandler,
+     isKeyboardVisible: () => keyboardVisibleRef.current,
+     dismissKeyboard: () => Keyboard.dismiss(),   // draft untouched
+     hasUnsavedDraft: () => composerStore.getState().draft.length > 0,
+     closeOverlay: () => modelSheetVisibleRef.current ? (closeModelSheet(), true) : false,
+   });
+   const unsubscribe = guard.subscribe();
+   return unsubscribe;
+ }, []);
```

Order enforced by the guard: keyboard first, then overlay, then navigate. Draft clearing on Back is removed from
any existing handler (M4-18: "preserve the draft after Back dismisses the keyboard or sheet").

### N1.4 Reduced motion — list animations

Planned file: `integrations/t3/android/ui/src/features/threads/threadListAnimations.ts` (upstream module).

```diff
+ import { AccessibilityInfo } from "react-native";
+ import { createNativeReducedMotion } from "../../../../accessibility/native/reduced-motion.ts";
+
+ export const reducedMotion = createNativeReducedMotion({ accessibilityInfo: AccessibilityInfo });
+ // on app mount: reducedMotion.load();
+
  export function enterAnimation() {
-   return { duration: 220, animateYFrom: 16 };
+   if (reducedMotion.isReduced()) return { duration: 0 };
+   return { duration: 220, animateYFrom: 16 };
  }
```

Also gate: row pulse (Working dot static), sheet slide (instant), and any auto-scroll-on-complete (remove it —
result arrival must not scroll; use the Jump controller's core math `jump-anchoring.ts` if the Android transcript
needs an equivalent affordance in a later attempt).

---

## Verification expectations at integration

| Patch | Observable check (see probes.md) |
|---|---|
| C1.0 / N1.1 | Probe 5 (Narrator/TalkBack: one announcement per transition, dedupe, sequential) |
| C1.1–C1.3 / N1.3 | Probe 6 / Probe 4 (focus return; jump; draft after Back) |
| C1.4 | Probe 1 / Probe 7 (ring in both themes; High Contrast) |
| C1.5 | Probe 3 (200% stacking) |
| C1.6 / N1.4 | Probe 4 (reduced motion: instant updates, no row movement) |
| N1.2 | M4-16 device-day check (48 dp audit) |
