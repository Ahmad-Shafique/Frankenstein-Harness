param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string] $ExpectedCommit,
    [string] $Repository = (Split-Path -Parent $PSScriptRoot)
)
$ErrorActionPreference = 'Stop'
$actual = git -C $Repository rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0 -or $actual -ne $ExpectedCommit) {
    throw "Expected commit $ExpectedCommit at $Repository, found $actual."
}
$changes = @(git -C $Repository status --porcelain=v1 --untracked-files=all)
if ($LASTEXITCODE -ne 0) { throw "Could not inspect Git status at $Repository." }
if ($changes.Count) { throw "Candidate worktree is dirty at $Repository. First change: $($changes[0])" }
