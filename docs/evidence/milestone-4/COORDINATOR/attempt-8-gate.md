# Attempt 8 · gate soundness repair (Linux)

Base: `e323011607d3eea38e33f6d2e4827f4090b4906a` (`origin/main`), clean tree apart from an untracked `__pycache__`.

## Defect

`eng/verify-linux.sh` decided suite status from stdout text only. A failing
`ContractTests` check throws; `Program.cs` catches it, writes
`System.Exception: <name>` to **stderr** and sets `Environment.ExitCode = 1`. It
never prints a `FAIL` line. The gate ignored `$?` and matched
`^(FAIL|Unhandled exception)`, so a partial failure produced
`PASS default 207/207` and exit 0.

The claim under repair — "green after a failed partial default suite" — is
therefore mechanically possible on any commit, not only `e323011`.

## What was verified at the base

Run with exit codes captured independently of the text:

| Suite | exit | PASS | exceptions |
| --- | --- | --- | --- |
| default | 0 | 207 | 0 |
| m4-contracts | 0 | 502 | 0 |
| m4-threads | 0 | 51 | 0 |
| m4-reading | 0 | 34 | 0 |
| m4-environments | 0 | 74 | 0 |

Counts match the coordinator baseline exactly (207 / 502 / 51 / 34 / 74), so
`e323011` is genuinely green. The defect was latent, not manifest, at this SHA.

## Change

`run_check` now captures the command's exit status, treats
`System.Exception` as a failure, and requires each suite to reach its reference
count so removed checks cannot pass silently. The summary line carries the counts.

## Control

`artifacts/m4-attempt-8/gate-control.sh` drives both the old and new logic
against a stub that prints five `PASS` lines, then a caught exception, then exits 1.

```text
--- old logic
PASS default 5/5
old_exit=0
--- new logic
FAIL default exit=1 pass=5 fail=1
new_exit=1
```

The control fails on the named invariant (a suite that exited 1 must not be
reported as passing) and the repair closes it.

## Gate after the change

```text
PASS default 207 checks (reference 207)
PASS m4-contracts 502 checks (reference 502)
PASS m4-threads 51 checks (reference 51)
PASS m4-reading 34 checks (reference 34)
PASS m4-environments 74 checks (reference 74)
PASS audit-package-drift.sh
PASS audit-desktop-package.sh
SUMMARY build=0 warnings/errors; counts=default=207 m4-contracts=502 m4-threads=51 m4-reading=34 m4-environments=74; default + all M4 contract suites and package guards passed
GATE_EXIT=0
```

## Remaining gap

The reference counts are a floor, not a guarantee of intent: a slice that adds
tests must raise them deliberately in the same change. Suites the gate does not
run (browser, Android, notification) keep their own runners and are not covered
by this repair.
