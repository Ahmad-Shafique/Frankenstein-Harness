param([string] $OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/verification-tests' }
$directory = (New-Item -ItemType Directory -Force (Join-Path $OutputDirectory ("synthetic-" + [guid]::NewGuid().ToString('N')))).FullName
$gate = Join-Path $PSScriptRoot 'release-acceptance.ps1'
$manifest = Join-Path $directory 'manifest.json'
$index = Join-Path $directory 'acceptance-index.json'
function Save-Json($Object, $File) { $Object | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $File }
function Expect-Rejection([string] $Pattern, [scriptblock] $Action) {
    try { & $Action | Out-Null }
    catch {
        if ($_.Exception.Message -notlike $Pattern) { throw }
        Write-Output "PASS rejected $Pattern"
        return
    }
    throw "Expected rejection matching $Pattern"
}

$package = Join-Path $directory 'fixture-package.zip'
Set-Content -LiteralPath $package -Value 'Synthetic package for testing acceptance decisions'
$sha = git -C $root rev-parse HEAD
if ($LASTEXITCODE) { throw 'Cannot identify the test checkout.' }
$release = [ordered]@{scope='Release'; status='blocked'; sha=$sha; dirty=$false; runId='synthetic'
    automationPassed=$true; automationFinished=[DateTimeOffset]::UtcNow.ToString('o')
    package=@{file='fixture-package.zip'; sha256=(Get-FileHash -LiteralPath $package).Hash}
    commands=@(foreach ($log in 'contracts.log','policy-mutations.log','package.log') {
        Set-Content -LiteralPath (Join-Path $directory $log) -Value 'Synthetic log'
        @{log=$log; exitCode=0}
    })}
Save-Json $release $manifest
$original = (Get-FileHash -LiteralPath $manifest).Hash
$decision = & $gate -Manifest $manifest -CreateIndex
if ($decision.status -ne 'blocked' -or $decision.openRequirements.Count -ne 16) { throw 'Missing sign-offs should block.' }
Expect-Rejection '*already exists*' { & $gate -Manifest $manifest -CreateIndex }
Expect-Rejection 'Open requirements:*' { & $gate -Manifest $manifest -Finalize }

$rows = Get-Content -Raw -LiteralPath $index | ConvertFrom-Json
$rows.sha = 'incorrect'
Save-Json $rows $index
Expect-Rejection '*different candidate or package*' { & $gate -Manifest $manifest }
$rows.sha = $sha
$rows.packageSha256 = 'incorrect'
Save-Json $rows $index
Expect-Rejection '*different candidate or package*' { & $gate -Manifest $manifest }
$rows.packageSha256 = $release.package.sha256

$artifact = Join-Path $directory 'observation.txt'
Set-Content -LiteralPath $artifact -Value 'Synthetic observation'
$first = $rows.requirements[0]
$first.status = 'passed'
$first.observation = 'Synthetic observation used only by this verifier test.'
$first.artifact = 'observation.txt'
$first.sha256 = (Get-FileHash -LiteralPath $artifact).Hash
Save-Json $rows $index
$partial = & $gate -Manifest $manifest
if ($partial.acceptedEvidence.Count -ne 1 -or $partial.openRequirements.Count -ne 15 -or
    $partial.originalPassed -ne 1 -or $partial.originalTotal -ne 14 -or $partial.originalPercent -ne 7.1 -or
    $partial.supportingPassed -ne 0 -or $partial.supportingTotal -ne 2) { throw 'Partial sign-off did not resume with the correct counts.' }
Add-Content -LiteralPath $artifact -Value 'changed'
Expect-Rejection '*Evidence digest mismatch*' { & $gate -Manifest $manifest }

$bundle = Join-Path $directory 'handover.zip'
Compress-Archive -LiteralPath $artifact -DestinationPath $bundle
foreach ($row in $rows.requirements) {
    $row.status = 'passed'
    $row.observation = $first.observation
    $row.artifact = 'observation.txt'
    $row.sha256 = (Get-FileHash -LiteralPath $artifact).Hash
}
$bundleRow = $rows.requirements | Where-Object name -eq 'Verified release handover bundle'
$bundleRow.artifact = 'handover.zip'
$bundleRow.sha256 = (Get-FileHash -LiteralPath $bundle).Hash
Save-Json $rows $index
Expect-Rejection '*one copy of the tested package*' { & $gate -Manifest $manifest }
Compress-Archive -LiteralPath $package,$artifact -DestinationPath $bundle -Force
$bundleRow.sha256 = (Get-FileHash -LiteralPath $bundle).Hash
Save-Json $rows $index
$complete = & $gate -Manifest $manifest -Finalize
if ($complete.status -ne 'passed' -or $complete.acceptedEvidence.Count -ne 16 -or
    $complete.originalPassed -ne 14 -or $complete.originalPercent -ne 100 -or $complete.supportingPassed -ne 2 -or
    (Get-FileHash -LiteralPath $manifest).Hash -ne $original) { throw 'Finalization lost evidence or changed the automation record.' }
Write-Output 'PASS complete synthetic sign-offs finalize an interrupted review and preserve its automation record'
$release.commands[0].exitCode = 1
Save-Json $release $manifest
Expect-Rejection '*automated command failed*' { & $gate -Manifest $manifest -Finalize }
$release.commands[0].exitCode = 0
Save-Json $release $manifest
Add-Content -LiteralPath $package -Value 'changed'
Expect-Rejection '*Package digest mismatch*' { & $gate -Manifest $manifest -Finalize }
