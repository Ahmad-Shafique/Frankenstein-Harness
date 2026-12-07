# Attempt 8 · slices C and D, coordinator verification

Coordinator: `hermes-coordinator`. Build `m4-linux`, revision `r11`. Base for both
lanes `5e4f09985a5caf547b453c33bc3b0291b86c4ee1`. Role binding: `gpt-6-luna`
at native effort `xhigh`, bound and `check`ed live before dispatch.

## Slice D — M4-17 / M4-19 notification landing · ACCEPTED

Lane commit `11c2984`, merged `--no-ff` as `2de3c35`.

| Check | Result |
| --- | --- |
| `npm --prefix integrations/t3/android/ui test` | 52 passed, 0 failed (base was 47, so +5) |
| `node integrations/t3/android/notifications/tests/run-tests.mjs` | 32 passed, 0 failed |
| gate on the merged tree | exit 0, counts 207 / 502 / 51 / 34 / 74 |

Control, run by the coordinator rather than taken from the handback: restoring
the base `notificationTap.ts` and running only the new case gives
`pass 0, fail 1`; restoring the change gives `pass 1, fail 0`. The test therefore
discriminates between base and fix.

## Slice C — M4-17 streaming reading position · NOT ACCEPTED

Lane `lane-m4-C` in `/home/dev/work/m4-C`, left uncommitted and unmerged.

Two independent reasons, both found by running the handback rather than reading it:

1. **The test did not execute.** It failed with
   `Control is not available: .row[data-key="env-studio-7f3a/thread-0001"]`. The
   row is present in the DOM but the Working group ships collapsed
   (`#rows-working` height 0, `aria-expanded="false"` on `#head-working`), so the
   row has no client rects and the click helper refuses it. The worker's sandbox
   cannot launch Chromium, so this was never observed in the lane.
   After expanding `#head-working` through the real control, the test runs and
   passes in 1249 ms.

2. **The test does not discriminate.** With the base `js/main.js` restored — the
   test file unchanged — the same case still passes (1398 ms). The 29-line product
   hunk (restore the saved `scrollTop` after `renderTranscript`, centralise
   `refreshJumpLatest`, save the offset on jump) is therefore unproven. The base
   transcript replacement does not clamp the scroll position in the exercised
   condition, and a programmatic `scrollTop` assignment already fires the existing
   scroll handler that records the offset.

The plan's own rule applies: a behaviour change must show the intended failure
before the fix. It does not, so the change is not integrated. The test as it
stands is a characterisation of behaviour that already held, which is useful only
if labelled as such and kept out of the acceptance claim.

Remaining work for a corrected handback: identify the re-render that actually
clamps the scroll (or the second-thread offset case that loses its saved
position), assert that failing case first, then keep only the product change that
turns it green.

## Ledger

Both claims were settled `released` with reconciliation text naming the lane
commit and the merge SHA, because no per-criterion acceptance receipt was
produced. D's work is on `main`; C's work is retained on its lane.
