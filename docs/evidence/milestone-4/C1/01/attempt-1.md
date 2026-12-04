# C1 attempt 01 receipt — desktop conversation workspace

- **Card:** C1 (desktop T3 conversation, sections, theme, hover details, model picker) · **Attempt:** 01 · **Plan:** M4-plan-r5
- **Base:** `3e851f9` on branch `m4/C1-01`; contract **M4/1** = `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`
- **Worktree:** `F:\Harnesses\m4-C1-01`
- **Assignee:** ZCode worker 2 (A0 agent) for the implementation commits (`f959d76`, `319afe4`); the worker hit the host usage limit mid-attempt and the integration owner completed attempt 01 directly (visible-verification pass, four defect fixes, captures, receipt) per the serialized-dispatch protocol.
- **Mode:** fixture-backed (K0 M4/1 envelopes). Product acceptance via the live bridge is E1's repeat.

## Deliverables

| Area | Content |
|---|---|
| `integrations/t3/desktop-ui/` | `index.html`, `styles/tokens.css` + `app.css`, `js/main.js` + `state.js` + `fixtures.js` + `announce.js`, byte-identical K0 fixture copies under `fixtures/` (loader reads `import.meta.url`-relative paths) |
| `src/Desktop/M4/Host/M4DesktopWindow.cs` | WebView2 host window (virtual host `https://m4desktop.local/`, navigation guard), demo switch |
| `src/Desktop/Program.cs` | `--m4-desktop` / `--m4-desktop-demo` entries + "T3 desktop" tool button (additive; grant recorded in ledger) |
| `docs/evidence/milestone-4/C1/01/captures/` | six PNG captures listed below |

## State coverage demonstrated (K0 fixture-backed, `?demo=1` scenario strip)

| State | Evidence | Observation |
|---|---|---|
| Review (light, 1440) | `captures/review-light-1440.png` | warm paper canvas `#FAF8F4`, white composer, compact right-aligned user bubble, serif completion heading, artifact chip `verified.csv · 12.4 KB · 342 rows`, clay **Mark reviewed & settle** + outlined **Request changes** + copy/overflow, recipient line `Sending to: planner · Codex · Codex Standard · Studio PC (7f3a)` |
| Review (dark, 1440) | `captures/review-dark-1440.png` | charcoal canvas `#252623`, raised composer surface, same hierarchy and focus treatment |
| Approval / question | `captures/approval-light-1440.png` | distinct clay-soft **APPROVAL NEEDED** card (`git push origin main`, device line), Approve/Deny; sidebar reason flips to "Approval needed" |
| Disconnected | `captures/disconnected-light-1440.png` | banner `Reconnecting to Studio PC (7f3a)… · Last confirmed · Retry`; composer stays editable with "offline — you can keep drafting"; Send gated |
| Model sheet | `captures/model-picker-light-1440.png` | `MODELS · CODEX (STUDIO PC)` header, search, single clay checkmark on `codex-standard`, plain rows |
| Narrow (420) | `captures/review-narrow-420.png` | rail collapses to hamburger drawer, banner wraps, card stacks, composer stays reachable |

Behavior checks (via the `window.__ch` smoke surface): lifecycle Working → Ready for review → Settled → Working; settle records `reviewedCompletionId`; **transient Undo chip** appears focused on settle and restores "Ready for review" on click (15 s expiry; persistent recovery remains in Settled); stale settle refused ("Older result — the newer review stays pending"); duplicate completion creates no second review item; duplicate host names render `Studio PC (7f3a)` / `Studio PC (b1e4)` per M4/1 (`<friendlyName> (<last-4>)`, collision-only); sidebar Working/Settled collapse with counts; keyboard: composer focus on first paint, Esc closes drawer/sheet keeping the draft, arrow-key rail navigation.

## Defects found by the verification pass and fixed in this attempt

1. **Fixture fetch was document-relative** (`../fixtures/...`): 404 under any sub-path document, including the WebView2 virtual host. Fixed with `new URL(..., import.meta.url)`.
2. **`createWorld()` ran at module scope** before `loadFixtures()` resolved — the whole app module died silently on every load. The world is now created inside `boot()` after fixtures land, with a visible failure path (title + toast) instead of silence.
3. **No `[hidden]` CSS guard**: `.banner`/`.drawer`/`.progress-line` display values resurrected hidden elements. Added `[hidden] { display: none !important; }`.
4. **`aria-disabled="true"` on the composer form** inherited to all descendants — screen readers announced the whole composer disabled while offline. Removed; the Send button alone carries the gate; the draft stays editable as states.md §6 requires.
5. **Undo chip was never rendered** (M4-16 gap): `doSettle` focused a node that no code created. Implemented the transient 15 s Undo chip (primary slot above the composer, focus moves to it on settle, restores the pending review; persistent recovery remains in Settled overflow).

## Checks

| Check | Result |
|---|---|
| `dotnet build src/Desktop/Desktop.csproj -v q` | Build succeeded, 0 Errors (0 warnings shown at quiet level; Coordinator referenced project built clean) |
| `dotnet run --project tests/ContractTests --no-build -- --m4-contracts` | **502 PASS / 0 FAIL** (M4/1 undisturbed; fixture copies byte-identical) |
| `node --check` on `js/main.js` | OK |
| Interactive smoke | settle/undo/stale/duplicate/offline semantics per table above |

## Accessibility posture (U1 call sites)

Announcer uses one polite live region (`#live-region`) with U1's string table semantics (`js/announce.js` — typed replacement point for U1's shared helper, patches in `integrations/t3/accessibility/integration-patches.md` C1.0–C1.7); focus returns to the drawer/picker invoker; review actions and pickers are keyboard-reachable; focus-visible rings per tokens. Jump-to-latest offer/anchor and reduced-motion gating are implemented per U1 §3/§6 intent and remain typed swap-in points until U1's helpers are adopted.

## K0 open-question answers

- **Duplicate-name display formatting:** `<friendlyName> (<last-4-of-environmentId>)` shown only while a same-name collision exists — implemented and captured (`Studio PC (7f3a)` vs `Balcony Laptop`, and the second studio host in the fixture world).
- **Lock-screen privacy:** is P1's surface; C1 renders no host-identifying content in any generic/placeholder state (verified: offline placeholder names the host only in the authenticated composer area, not in any banner-like generic surface).

## Open questions / next steps

- Theme toggle verified via the app's own `applyTheme` code path plus the header control; **Windows High Contrast precedence** and OS-level 100/125/150% scaling captures remain for the packaged pass (M4-05/F1).
- The `--m4-desktop` window was exercised through WebView2 smoke by the implementation commits (build + window host); the captures here use the identical HTML/JS served locally. E1 repeats this flow through the live bridge and packaged window.
- Cancelled cross-harness switch preview renders (switch preview panel with context summary + Cancel preserving the draft); E1 exercises it against a second real harness.

## Worker takeover record

- Assignment: C1/01, base `3e851f9`, contract M4/1 `ab5716fd…`.
- Recoverable work: branch `m4/C1-01`; implementation commits `f959d76`, `319afe4` (worker); finishing commits (integrator) after `319afe4`.
- Runtime state: static server not required by the product (WebView2 virtual host); `F:\Tools\` holds Node/JDK/Android toolchains; no native sessions opened.
- Transfer: attempt complete; serial dispatch continues with the next card per the ledger protocol change.
