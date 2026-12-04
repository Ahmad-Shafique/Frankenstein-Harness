# U1 attempt 01 receipt — shared accessibility helpers + probes

| Fact | Value |
|---|---|
| Assignment | Card **U1**, attempt **01**, `ZCode worker 4` (V0 agent), per ledger row "U1 / 01" |
| Base | `3e851f9` ("Ledger: K0 integrated at 1fe6448; issue wave-2 claims (B1/C1/N1/U1/H1/D1)"), branch `m4/U1-01` |
| Contract | **M4/1** = `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581` (integrated at `1fe6448`) |
| Write areas used | `integrations/t3/accessibility/` (created), `docs/evidence/milestone-4/U1/01/` (this receipt). Nothing else modified. |
| Binding input | `docs/design/milestone-4/workflow/references-u1.md` (my integrated V0 walkthrough — verified byte-identical to the V0 handback; sections §1–§9 implemented) |
| Also read | MILESTONE-4-PARALLEL.md U1 row, MILESTONE-4-RUNBOOK.md slice U, M4-16/17/18 rows, K0 fixtures under `tests/fixtures/m4/contracts/` (review/capabilities completions read in full; vocabulary used: `threadKey{environmentId,localThreadId}`, groups `needs_attention/working/settled`, reasons `ready_for_review/approval/question/recovery`, actions `mark_reviewed_and_settle/undo_settlement/request_changes`) |

## Environment fact recorded: Node toolchain

This host had **no Node runtime** (N0's `integrations/t3/android/build/TOOLCHAIN.md` plans Node 26.13.1 at
`F:\Tools\node` but its downloads were time-boxed). U1 completed that plan because the card's acceptance requires a
locally runnable test:

- Download: `node-v26.13.1-win-x64.zip` from nodejs.org into a new empty dir `F:\Tools\downloads\U1-01\`
  (alongside SHASUMS256.txt).
- SHA-256 verified: `e2edda75bfb089654705cf65a13b58933bfd5f57148e8ebda916f58a2474f1f7` — **MATCH** against
  `SHASUMS256.txt`.
- Extracted to `F:\Tools\node\` (the path N0's toolchain record names). `node --version` → `v26.13.1`.
- No packages installed (no npm/pnpm usage; suite is plain `node:assert`).

## Deliverable inventory and requirement mapping

| Deliverable | Requirement it satisfies |
|---|---|
| `integrations/t3/accessibility/README.md` | Scope, C1/N1 consumption per helper, probe protocol pointer, test command, decision log (deliverable 1) |
| `core/strings.ts` | references-u1.md §2 exact strings + §6 accessible names / row / section / diff / model-row labels (helpers 2) |
| `core/announcer-policy.ts` | §2 dedupe (one per actionable transition), sequential queue with 300 ms spacing, priority overflow, child-progress silence — pure, injectable clock |
| `web/announcer.ts` | §2 single polite live region (`role="status" aria-live="polite"`), speak-now + queue delivery (helper 2: announcer) |
| `native/announcer.ts` | RN `AccessibilityInfo` wrapper, same policy, IME-composition hold/release (deliverable 3) |
| `core/focus-return-stack.ts` + `web/focus-return.ts` | §4 focus return around sheets/drawers, disconnected-skip, retarget on row move, never-document.body fallback (helper 2: focus-return manager) |
| `core/motion-preference.ts` + `web/reduced-motion.ts` + `native/reduced-motion.ts` | §8 reduced motion; media query + explicit user setting precedence (helper 2: reduced-motion switch; deliverable 3) |
| `core/jump-anchoring.ts` + `web/jump-to-latest.ts` | §3 anchor math keeps the reader's paragraph in place, 240 px offer threshold, burst dedupe, reconnect suppression, instant-jump + last-message focus under reduced motion (helper 2: Jump-to-latest controller) |
| `web/focus-visibility.ts` | §5 / tokens.md §5: 2 px accent ring both themes, `:focus-visible`, forced-colors → system Highlight (helper 2: focus-visibility utilities) |
| `core/large-type.ts` + `web/large-type.ts` | §6 / M4-18: 200% stacking decision + root font-scale observer (helper 2: large-type breakpoint helper) |
| `core/touch-target.ts` + `native/touch-target.ts` | §6 / M4-16: hit-slop to 48 dp, accessible labels (deliverable 3: 48dp wrapper) |
| `native/back-handler.ts` | M4-18 / states.md §4–§5: Back dismisses keyboard/overlay first, never clears the draft (deliverable 3: back-handler/draft hook) |
| `tests/run-tests.mjs` | Deliverable 4: plain `node:assert`, no framework, no install; 37 checks |
| `probes.md` | Deliverable 5: 7 host probes (Narrator + settings) + TalkBack device-day scripts, expected results + record targets |
| `integration-patches.md` | Deliverable 6: exact planned call sites in `integrations/t3/desktop-ui/` (C1.0–C1.7) and `integrations/t3/android/ui/` (N1.1–N1.4), diff-style, diverge-safe contract note |

Each helper follows the required split: unit-testable pure core (`core/`) + tiny adapter (`web/`, `native/`).

## Test command and result (this host)

```bat
set PATH=F:\Tools\node;%PATH%
node integrations\t3\accessibility\tests\run-tests.mjs
```

Result: **37 passed, 0 failed**, exit code 0, sub-second runtime. Coverage: exact strings (incl. the brief's
"CSV export is ready for review." and the unfocused host-context form), announcer dedupe/queue/overflow/child-silence,
focus-return LIFO + disconnected-skip + retarget, jump threshold/anchor math/burst/reconnect, motion precedence +
durations, 200% stacking, 48 dp hit-slop. All 17 modules additionally parse-checked via node import
(`LOAD-OK` for every `core/`, `web/`, `native/` file).

## Decisions made on V0's open U1 questions (references-u1.md §9)

1. **§9.1 High Contrast** — decided: `forced-colors: active` overrides the ring to the system **Highlight** color;
   width/offset unchanged; packaged theme restores on exit. Implemented in `web/focus-visibility.ts`; final visual
   record is M4-05's (probe 7).
2. **§9.2 near-simultaneous announcements** — decided: **sequential, never merged**; ≥300 ms spacing, queue cap 3,
   overflow drops the lowest priority (decisions priority 3 > review 2 > other 1); same-kind+thread suppressed for
   5 s even while queued. Implemented in `core/announcer-policy.ts`; rationale: merging destroys the
   one-thread-one-verb contract, and dropping a *decision* (approval) would hide an actionable safety event, so
   priority ordering protects it.
3. **§9.3 host name when unfocused** — decided: **yes** — `"«title» on «host» is ready for review."` when the
   window lacks focus (web: `document.hasFocus()`), short form otherwise. Implemented via `preferHostContext`.
4. **§9.4 TalkBack traversal granularity** — kept as proposed (heading/body/artifact/actions separate stops);
   not verifiable on this host — scripted in probes.md #8 for the device day.

## Open questions for C1 / N1 / R1

- **C1**: (a) confirm planned file names in integration-patches.md C1.0–C1.6 or record the equivalents used — the
  function signatures are the contract; (b) decide whether the A0 spike gets a module-load fallback (C1.7) before
  the React tree lands; (c) persist an explicit "reduce motion" setting in the appearance store? (null = follow
  system is fully supported).
- **N1**: (a) same file-name confirmation for N1.1–N1.4; (b) `composerStore.isComposing` wiring for the IME hold —
  the guard needs one boolean; (c) whether the Android transcript gets a Jump-to-latest affordance in this attempt
  or the divider only (core math is platform-free and ready).
- **R1**: `onJump` must persist read position — confirm the read-position command name to invoke from the web
  controller callback; also confirm Settled's persistent recovery action ("Reopen review") is exposed on the
  overflow menu so probe 6 step 5 can pass.
- **Integrator**: `F:\Tools\node` install recorded above — N1/F1 should reuse it for pnpm/corepack per N0's
  TOOLCHAIN.md rather than re-downloading.

## What could not be verified on this host

- TalkBack behavior (hardware day; scripts provided), Windows Narrator probes against a *running* C1 UI (C1's tree
  does not exist yet at this base — probes are written to execute as soon as C1.0–C1.6 land, per Runbook V "capture
  the first interactive flow as soon as C/N permit").
- `dotnet run --project tests/ContractTests -- --m4-contracts` was run in this worktree (base `3e851f9`) to confirm
  the contract bytes: **exit 0, all checks PASS**, including "README records exact manifest SHA-256 (ab5716fd...)",
  "full 6 areas x 5 case classes matrix complete", "canonical SHA-256 invariant across LF/CRLF", and the
  duplicate/stale/denied/undo guard set — the helper kinds in `core/strings.ts` therefore map onto the verified
  M4/1 vocabulary.

## Next checks (belong to other cards)

- C1/N1 adopt patches (their receipts record adopted-vs-deviated); Runbook U probes run on the first interactive
  review flow; E1/V1 observe TalkBack/Narrator behavior on integrated clients (M4-17/18).
