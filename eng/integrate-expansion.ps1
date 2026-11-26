param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string] $Candidate,
    [Parameter(Mandatory)][string] $Manifest,
    [Parameter(Mandatory)][string] $MainWorktree
)
$ErrorActionPreference = 'Stop'
$main = (Get-Item -LiteralPath $MainWorktree).FullName
$receipt = Get-Content -Raw -LiteralPath $Manifest | ConvertFrom-Json
if ($receipt.scope -ne 'Quick' -or $receipt.milestone -ne 'M1' -or $receipt.status -ne 'passed' -or
    $receipt.dirty -ne $false -or !$receipt.finished -or $receipt.sha -notmatch '^[0-9a-fA-F]{40}$' -or
    $receipt.expectedCommit -ne $receipt.sha -or !@($receipt.commands).Count -or
    @($receipt.commands | Where-Object { $null -eq $_.exitCode -or $_.exitCode -ne 0 }).Count) {
    throw 'Supply the passing pinned clean Quick/M1 manifest for the integrated candidate.'
}
$evidence = (Get-Item -LiteralPath $Manifest).DirectoryName
foreach ($log in 'tree.log','build.log','contracts.log') {
    if ($receipt.commands.log -notcontains $log -or !(Test-Path -LiteralPath (Join-Path $evidence $log) -PathType Leaf)) {
        throw "Missing required Quick evidence: $log"
    }
}
$gitDir = git -C $main rev-parse --absolute-git-dir
if ($LASTEXITCODE) { throw "Could not identify the integration worktree at $main." }
$lockPath = Join-Path $gitDir 'harness-expansion-publish.lock'
$lock = [IO.File]::Open($lockPath, 'OpenOrCreate', 'ReadWrite', 'None')
try {
    $branch = git -C $main branch --show-current
    if ($LASTEXITCODE -or $branch -ne 'main') { throw 'The integration worktree must have main checked out.' }
    $base = git -C $main rev-parse --verify HEAD
    if ($LASTEXITCODE) { throw 'Could not read main.' }
    & "$PSScriptRoot/assert-clean-candidate.ps1" -Repository $main -ExpectedCommit $base
    git -C $main merge-base --is-ancestor $base $Candidate
    if ($LASTEXITCODE) { throw 'Main moved. Incorporate current main in your worker branch and recheck the combined candidate.' }
    git -C $main merge-base --is-ancestor $receipt.sha $Candidate
    if ($LASTEXITCODE) { throw 'The verified commit is not an ancestor of the candidate.' }
    $changes = @(git -C $main diff --name-only $receipt.sha $Candidate --)
    if ($LASTEXITCODE -or @($changes | Where-Object { $_ -notlike 'docs/*' }).Count) {
        throw 'Product or verification tooling differs from the passing receipt. Verify the candidate again.'
    }
    git -C $main merge --ff-only --no-autostash $Candidate
    if ($LASTEXITCODE) { throw 'Fast-forward integration failed.' }
    & "$PSScriptRoot/assert-clean-candidate.ps1" -Repository $main -ExpectedCommit $Candidate
} finally { $lock.Dispose() }
