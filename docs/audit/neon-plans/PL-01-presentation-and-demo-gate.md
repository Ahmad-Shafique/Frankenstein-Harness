# Plan PL-01 · Harden presentation mechanism, capability ledger, and demo gate

- **ID:** `PL-01`
- **One observable outcome:** `docs/PRODUCT.md` records an append-only capability ledger reconciled with `docs/AUDIT-FINDINGS.md`, `docs/demo/W2.md` opens with a ≤12-line owner brief and receipt-cited user/protection units (fixing all factual drift), and `eng/check-demo.sh` fails on vacuous or uncited cards and runs inside both `eng/verify-all.sh` (CI) and `eng/verify-linux.sh`.
- **Why now:** At `c6eb32f`, `eng/check-demo.sh` is bypassed by CI (`eng/verify-all.sh` never calls it), passes a completely empty/reversed card with exit 0, and `W2.md` contains unbacked or misattributed figures (`11 leaked temp directories`, `5,044-line god class` attributed to Wave 2). Fixing the reporting layer before Linux parity waves begin ensures every Linux slice lands with an honest owner-readable delta.
- **Dependencies:** None. Independent of `LX-01`–`LX-05`.
- **Size:** 6 modified files, ~260–340 LOC net delta.

## Write boundary

May modify only:

- `docs/demo/README.md`
- `docs/demo/W2.md`
- `docs/PRODUCT.md`
- `eng/check-demo.sh`
- `eng/verify-all.sh`
- `eng/verify.ps1`

Must not touch `src/`, `tests/`, `integrations/`, `docs/evidence/**`, or `docs/AUDIT-FINDINGS.md`.

## Ordered steps

1. **Update `docs/demo/README.md` (implement R1–R4 + audit additions):**
   - Add an `## Owner brief` section requirement at the top of every `W<N>.md` (maximum 12 lines, ≤140 words, plus 1 visual artifact pointer and 1 wave-cost line: lanes, wall clock if measured or `"not measured"`, M4 acceptance rows moved, audit findings closed).
   - Codify **R1 (user-unit headline):** `Delta` must open with a user-unit figure (seconds, taps, concurrent clients, failures avoided, or clone MiB for contributor hygiene). If none exists, the first token of `Delta` must be `User impact: not measured` paired with a mandatory `**Protects.**` sentence for remediation-only waves.
   - Codify **R4 (journey visual):** user-facing waves owe a before/after journey visual or timeline; implementation charts (like `w2/af07-receipt-growth.png`) belong in an `## Engineering appendix` unless paired with a user-latency measurement.
   - Require every card to include an explicit Markdown link to its lane receipt under `docs/evidence/...` and its commit SHA.
   - Require every UI or runtime wave to include one runnable command in `## Reproduce` that launches or replays the changed journey.
2. **Update `docs/PRODUCT.md` (implement R2 + reconcile factual drift):**
   - Add an append-only `## Capability ledger` table (`Wave | Date | Capability added for end user | Type (Capability / Remediation) | Proof`) with Wave 1 / M4 baseline and Wave 2 (`Remediation — no new user surface; protects inbox responsiveness and CI signal`).
   - Reconcile `## Not demoable today` (`docs/PRODUCT.md:43-49`): remove the false claim `"not more code"` and explicitly list remaining code gaps tracked in `docs/AUDIT-FINDINGS.md` (`AF-01` local provider stub/E2E wiring, `AF-10` Android UI/notifications overlay wiring) alongside hardware/account/service blockers.
   - Remove the raw gate count (`928 Linux contract checks`) from `## Demoable today` (`docs/PRODUCT.md:39`) and move it to a separate `Verification baseline` line so the gate is never presented as a product capability.
3. **Correct `docs/demo/W2.md` against source receipts:**
   - Add `## Owner brief` (≤12 lines) at top with wave cost (`4 lanes · 0/20 → 0/20 M4 acceptance rows · 4 audit findings closed · wall clock: not measured`).
   - Add explicit Markdown receipt links in every card (`../evidence/milestone-4/COORDINATOR/wave2/af{07,16,21,23}.md`).
   - Fix Card 1 (`W2.md:23,26`): replace `1.85 MB` with `1.86 MB` (from `1,855,081` B in `af07.md:71`); replace `"The 5,044-line god class is now 30 modules, max 522 LOC"` with `"Wave 2 added 4 modules (26 → 30 files, 5,323 → 6,414 LOC, max 403 → 522 LOC) on top of the prior AF-07 split"` (`af07.md:50`); state `User impact: not measured (pipe concurrency verified 1 → 4 slots; client stall latency not timed)` and demote `w2/af07-receipt-growth.png` to an engineering-proof caption.
   - Fix Card 2 (`W2.md:55`): replace `"11 leaked temp directories are closed"` (absent from `af16.md`) with `"0 leaked test-owned temp directories across 2× isolated runs"` (`af16.md:70-76`).
   - Standardize byte units across Cards 1, 3, and 4 (binary `MiB`/`KiB` or decimal `MB`/`KB`, never mixed without label).
   - Add `**Protects.**` to each remediation card and quote one bullet from `docs/PRODUCT.md`.
4. **Harden `eng/check-demo.sh`:**
   - Fix line 10 shell typo (`elif command -v python >/dev/null 2>&1; then`).
   - Fix card-splitting regex (`eng/check-demo.sh:39`): terminate each card at the next `^### Card `, `^---$`, or `^## ` heading so the last card does not absorb the wave footer.
   - Enforce field **order** (`Why` → `See it` → `Delta` → `Still not true`, plus `Protects` if `not measured`), and require **at least 6 non-whitespace words** inside each field body (closing the empty-field bypass).
   - Require `## Owner brief` at the top of `W<N>.md` with ≤12 non-empty lines and ≤140 words.
   - Count table cells toward a secondary card ceiling (e.g., max 200 prose words and max 320 total words including tables) so prose cannot hide in tables.
   - Require **every card** to contain either an image/artifact link resolving to a non-empty file under `docs/demo/w<N>/` OR a Markdown table with ≥2 data rows, AND require at least one rendered media file (`.png`, `.svg`, `.jpg`, `.webp`, `.gif`, `.mp4`, `.webm`) per wave.
   - Require **every card** to contain at least one resolving link to `docs/evidence/...` and one 7-to-40-char hex commit SHA.
   - Require `docs/PRODUCT.md` to contain `## Capability ledger` with a row matching `W<N>` and a non-empty `## Not demoable today` section.
   - Iterate over **all** `docs/demo/W*.md` files (not only `max(waves)`).
5. **Wire `eng/check-demo.sh` into CI gates:**
   - Add `run_capture demo-guard bash eng/check-demo.sh` to `eng/verify-all.sh` right after `markdown-links` (line 263).
   - Add the equivalent invocation to `eng/verify.ps1` (guarded on Python availability, failing if `check-demo.sh` fails).

## Verification command (must fail on negative controls)

```bash
# 1. Positive gate
bash eng/check-demo.sh && bash eng/check-links.sh && bash eng/verify-linux.sh

# 2. Full CI gate (confirm 'demo-guard' appears in SUMMARY suites=...)
PATH="$HOME/.dotnet:$PATH" \
C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome \
C1_BROWSER_NO_SANDBOX=1 \
bash eng/verify-all.sh | tee /tmp/pl01-verify-all.log
grep -q 'suites=.*demo-guard' /tmp/pl01-verify-all.log

# 3. Negative control in disposable /tmp copy (must exit 1 on vacuous card)
python3 - <<'PY'
import shutil, subprocess, tempfile
from pathlib import Path
with tempfile.TemporaryDirectory(prefix="pl01-neg-") as td:
    root = Path(td)
    (root / "eng").mkdir()
    (root / "docs" / "demo" / "w99").mkdir(parents=True)
    shutil.copy("eng/check-demo.sh", root / "eng/check-demo.sh")
    shutil.copy("docs/PRODUCT.md", root / "docs/PRODUCT.md")
    (root / "docs" / "demo" / "w99" / "fake.txt").write_text("x")
    fake_link = chr(91) + "x" + chr(93) + "(w99/fake.txt)\n"
    (root / "docs" / "demo" / "W99.md").write_text(
        "# W99\n\n### Card 1 — vacuous\n\n**Still not true.** **Delta.** **See it.** **Why.**\n" + fake_link
    )
    rc = subprocess.run(["bash", str(root / "eng/check-demo.sh")]).returncode
    assert rc == 1, f"Expected exit 1 on vacuous card, got {rc}"
    print("PASS negative control rejected vacuous card with exit 1")
PY
```

## What this plan does not prove

- Does not prove that an owner finds `W2.md` subjectively clear without reading it; only enforces structural, provenance, unit-honesty, and CI-execution invariants.
- Does not measure AF-07's actual end-user stall latency in milliseconds (that requires a benchmark control on `0cfaf88` vs `688cde7`, which is optional and not required to close `PL-01`).
- Does not execute `eng/verify.ps1` on Windows (`PENDING-WINDOWS`).
