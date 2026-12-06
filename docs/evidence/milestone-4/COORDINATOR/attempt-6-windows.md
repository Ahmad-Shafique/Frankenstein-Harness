# Coordinator attempt 6 — N1/02 handback reconciliation

- **Date:** 6 December 2026.
- **Role and target:** M4 integration owner; local `main`.
- **Main before review:** `c3499959b0331d526cfe5959c1bd64108a2e62f3`, clean.
- **Claim:** N1/02 on `m4/N1-02`, based at `65bcee51efc7bc128592142e4cfaa38d61a3db87`. The clean worker checkout was at receipt commit `790e5ef970bf78bb7be8a6d687021c1c64cc5d83`; tested source was `1e7774e9e476dc24335c6c026e2dfb46d7854d21`.

## Integration review

The claim’s source and evidence were already present on current main through earlier integration commits. I compared the exact owned paths:

| Comparison | Result |
|---|---|
| `git diff --exit-code 1e7774e 94a0718 -- integrations/t3/android/build` | Exit 0; integrated build-helper tree is identical to tested source. |
| `git diff --exit-code 790e5ef e683956 -- docs/evidence/milestone-4/N1/02/` | Exit 0; attempt receipt and emulator log/screenshot match the worker handback. |
| `git show --check --oneline 94a0718` | Exit 0. |
| `git show --check --oneline e683956` | Exit 0. |

Main contains the source equivalent at `94a0718d9aebb5f374ae8b1214849e97ff5d855f` and the receipt/evidence at `e683956ef9e52acb48970341045f60c2c18be29d`. No cherry-pick or new product-source change was needed. The worker checkout was clean. The detailed build, APK-signature, emulator install and cold-launch evidence remains in [N1/02](../N1/02/attempt-1.md).

## Disposition

N1/02 is integrated. Its receipt records APK SHA-256 `1467E2F00BDD4F73DA69EFEA57A840B87B974173567D06F161EFD36919F51019`, v2 signature verification, successful API 36 emulator install, two process-cold foreground launches and zero targeted startup/crash markers.

This does not complete M4-15: a physical-phone cellular journey, signed-in/enrolled host and five live Android route receipts remain unavailable; identity/relay and FCM are also open. M4-12 still needs an APK rebuilt from the exact combined source revision. The current executor’s later `emulator.exe -accel-check` readback exited 6, so this receipt makes no claim about current hypervisor readiness. M4 remains 1/20 accepted. C1/07 is the active receipt-only Windows package diagnosis.
