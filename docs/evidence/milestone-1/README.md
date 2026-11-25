# Milestone 1 completion evidence

The qualified Windows release passed all **14 original requirements**, both supporting checks and all 37 automated commands. The release verifier finalized the decision on **25 November 2026** with an empty `openRequirements` list. This decision covers the original release. F01–F12 have their own expansion checkpoints.

| Question | Evidence |
|---|---|
| What is the final decision? | [Final acceptance receipt](acceptance-31e22045771e404d9aac76201bfffb11.json) |
| What proved each requirement? | [Acceptance index with observations and SHA-256 hashes](acceptance-index.json) |
| Did Windows recover after sign-out, reboot and manual launch? | [Windows lifecycle closeout](lifecycle-receipts/12-windows-lifecycle-closeout.json) and [disabled-startup and tray observations](lifecycle-receipts/11-disabled-reboot-manual-launch.json) |
| Was another Windows account denied access? Were uncommitted edits preserved? | [Cross-user and dirty checkout receipt](lifecycle-receipts/07-cross-user-and-dirty-checkout.json) and [checkout failure result](lifecycle-receipts/dirty-failure.json) |
| Which source and package passed? | [Original automation manifest](manifest.json) |

Tested commit `edf63418d3fb8a601fd336c875f5ed96604e28c3`. Package SHA-256 `1A9BB820477999E2B073172400704A0E17088F6995BAD30F50DC54515EF8271F`. Final acceptance receipt SHA-256 `eae8d9012aaf4eb69a6bcbbc8083f189c8b8f053b721d3e8cae39c15c609d46d`.

The automation manifest recorded `blocked` while physical Windows checks were outstanding. The later final acceptance receipt records their completion. The `M5` directory in the original paths identifies the release verification stage for this package. Older 12/14 and 13/14 counts are intermediate observations.

## Finding the evidence from another checkout

Open this directory on `main`. From an older worktree of the same repository, read the decision without switching branches:

```sh
git show main:docs/evidence/milestone-1/acceptance-31e22045771e404d9aac76201bfffb11.json
```

The JSON receipts preserve their original bytes, including machine-specific paths. The acceptance index uses relative paths for the original rows. The separate verified release handover ZIP is the only row that points to a file outside this directory.

## Verifying the portable copy

For a reviewer without this workspace, the handover file is `Milestone-1-completion-evidence.zip`. It contains this evidence, the qualified application ZIP, the original verified handover ZIP and the release command logs. At the root of the extracted ZIP, `portable-index.json` resolves the handover ZIP by its filename. Every row observation and digest matches the original index.

To recheck the recorded evidence, open PowerShell at the root of the extracted ZIP and run the repository's existing verifier from a checkout containing the tested commit. Set `$repo` to that checkout first.

```powershell
& (Join-Path $repo 'eng/release-acceptance.ps1') -Manifest ./manifest.json -EvidenceIndex ./portable-index.json |
    Select-Object status, originalPassed, supportingPassed, automatedCommandsPassed, openRequirements
```
