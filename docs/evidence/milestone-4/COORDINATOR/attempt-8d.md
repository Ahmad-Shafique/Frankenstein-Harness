# Attempt 8D · Android notification landing at first unseen

**Slice D, M4-17 / M4-19 · coordinator lane `m4-linux` r11.** This is an uncommitted handback on `lane-m4-D`.

## Assignment and checkpoint

- **Base:** `5e4f09985a5caf547b453c33bc3b0291b86c4ee1` (`main` tip at assignment); clean at entry.
- **Write boundary:** `integrations/t3/android/ui/src/model/notificationTap.ts`, `integrations/t3/android/ui/src/components/PhoneReviewScreen.tsx`, `integrations/t3/android/ui/tests/p1Adoption.test.ts`, and this receipt.
- **Current state:** dirty, uncommitted; no commit, push, branch switch, merge or rebase.
- **Assertion exercised:** an authorized stale tap with transcript sequences `4, 9, 15`, last-read cursor `4`, and no explicit unseen anchor lands on sequence **9**, the first unseen transcript item.

## Change

The tap adapter snapshots the original read position, selected composite thread key and local transcript before resolving current host state. It uses `deepLinkOpenSequence` only when both the selected-screen key and read-position key match the resolved target. With no matching local items, it preserves an explicit unseen anchor or falls back to the resolved target's `currentSequence` (the target's tail). Revoked targets still return `refused` before any open-thread intent.

`PhoneReviewScreen` now supplies its thread key and transcript to the adapter. P1 tests cover the named stale-target case, explicit-anchor preservation, target-tail fallback, a different host sharing the local ID, and a read-position update during resolution.

## Verification

Before the implementation change, importing the test module executed the new named case against the base adapter and exited 1. The observed assertion was `4 !== 9` (`actual: 4`, `expected: 9`); the base also failed the tail-fallback and composite-key cases.

After the change:

| Check | Exit | Result |
|---|---:|---|
| `node --input-type=module -e "import('./integrations/t3/android/ui/tests/p1Adoption.test.ts').catch((error) => { console.error(error); process.exitCode = 1; })"` | 0 | P1 adoption: 13 tests, 13 pass, 0 fail. |
| `npm --prefix integrations/t3/android/ui test` (from repository root) | 0 | 8 test files pass, 0 fail. Actual output follows. |
| `git diff --check` | 0 | No whitespace errors. |

```text
> @custom-harness/android-ui@0.1.0 test
> node --test tests/

✔ tests/announcements.test.ts
✔ tests/draftRecovery.test.ts
✔ tests/fixtures.test.ts
✔ tests/inboxModel.test.ts
✔ tests/modelSelection.test.ts
✔ tests/p1Adoption.test.ts
✔ tests/reviewProjection.test.ts
✔ tests/u1Adoption.test.ts
ℹ tests 8
ℹ suites 0
ℹ pass 8
ℹ fail 0
ℹ cancelled 0
ℹ skipped 0
ℹ todo 0
```

## Controls

- If the adapter falls back directly to last read, the named test gets sequence `4` and fails its expected `9`.
- If it uses cursor + 1, it gets `5` and fails; the next transcript item is `9`.
- If it drops the composite-key guard, the different-host/same-local-ID test uses the selected screen's explicit anchor `6` (or its transcript-derived `9`) instead of the resolved target tail `30`, and fails.

The tests encode these three mutant outcomes; no separate mutated source copy was run.

## Handoff and limits

All assigned source assertions pass. The current screen supplies only its selected thread's transcript. For a tap to another thread, the selected screen's anchor and items are rejected by the composite-key check and the resolved target sequence is used as the allowed tail fallback. The assignment did not define a target-transcript loader at this call site; fetching another thread's transcript remains outside this file boundary. Real FCM delivery, lock-screen privacy and device routing remain the existing M4-19 live checks.

The UI subtree has no local `AGENTS.md`; its README and the M4 runbook supplied the available feature guidance. No dependency, notification route, persistence scheme or FCM stub was added.

**Next step:** coordinator review of this uncommitted four-file handback; keep this work uncommitted.
