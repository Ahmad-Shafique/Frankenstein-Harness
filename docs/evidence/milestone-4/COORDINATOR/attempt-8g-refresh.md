# Attempt 8 · refreshed Windows archive from the integrated candidate

Supersedes the archive recorded in `attempt-8g.md` for hand-testing purposes.

| Item | Value |
| --- | --- |
| Source | `868122974e78cd535bfa101fb60de52a5dc4e83c` |
| Archive | `CustomHarness-0.1.0-preview.1-windows.zip` (2,165,677 bytes) |
| SHA-256 | `EFF4347DF7680E7352ADA06E375B8A0073CD1C7FEAC878E796D3824F8BCB7A51` |
| Contents verifier | `SUMMARY package contents PASS` (both executables, manifest hashes, UI closure, `--m4-desktop` launcher) |

Built after integrating the M4-17 characterisation and M4-18/M4-05 picker work
(`8293ca9`) and the gate NETSDK cleanup (`bbf4db8`), so this archive carries the
current `main` rather than the earlier `1997ef0` candidate.

## What this archive can and cannot establish on a Windows host

Can: that the packaged shell starts, selects the M4 surface, hosts the shipped T3
UI in WebView2, and drives a real T3 driver path through the local bridge —
M4-01/M4-04/M4-06.

Cannot, from this archive alone: the five connected harnesses, cross-device
account convergence, or the signed Android companion. Those rows keep their own
prerequisites.

## Build hygiene found while producing it

Two things make `eng/package-linux.sh` refuse a rebuild that a test run had just
invalidated:

1. `eng/software-build/scripts/__pycache__` appears whenever the ledger scripts
   run, and the packager requires a clean tracked tree.
2. Running the full `viewport-smoke` suite rewrites three tracked historical
   captures under `docs/evidence/milestone-4/C1/02/captures/`. They must be
   restored (`git checkout --`) before packaging, or the archive is refused with
   "modified" noise pointing at evidence, not at product code.
