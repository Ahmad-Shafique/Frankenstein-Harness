param(
    [ValidateSet('Quick','Milestone','Release','Package','Policy')][string] $Scope = 'Quick',
    [ValidateSet('M0','M1','M2','M3','M4','M5')][string] $Milestone = 'M0'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $env:DOTNET_CLI_HOME = Join-Path $root 'artifacts/sdk'
    $env:MSBUILDDISABLENODEREUSE = 1
    $env:DOTNET_NOLOGO = '1'
    if ($Scope -in 'Package','Release') { $Milestone = 'M5' }
    $level = if ($Scope -eq 'Milestone') { [int] $Milestone.Substring(1) } else { 5 }
    $id = [guid]::NewGuid().ToString('N')
    $evidence = (New-Item -ItemType Directory -Force "artifacts/evidence/$Milestone/$id").FullName
    $manifest = [ordered]@{
        status = 'running'
        scope = $Scope
        milestone = $Milestone
        runId = $id
        mode = 'fixture'
        acceptance = 'automated evidence only'
        openRequirements = @()
        sha = (git rev-parse HEAD)
        dirty = [bool](git status --porcelain)
        windows = [Environment]::OSVersion.VersionString
        started = [DateTimeOffset]::UtcNow.ToString('o')
        commands = @()
    }
    $manifestPath = Join-Path $evidence 'manifest.json'
    $manifest | ConvertTo-Json -Depth 6 | Set-Content $manifestPath
    function Save-Manifest {
        $manifest | ConvertTo-Json -Depth 6 | Set-Content "$manifestPath.tmp"
        [IO.File]::Replace("$manifestPath.tmp", $manifestPath, "$manifestPath.previous")
    }
    function Assert-VerificationSource {
        $currentSha = git rev-parse HEAD
        if ($LASTEXITCODE -ne 0 -or $currentSha -ne $manifest.sha) {
            throw 'The checkout commit changed during verification. Rerun verification for the current commit.'
        }
    }
    function Invoke-EvidenceCommand([string] $Name, [string] $Executable, [string[]] $Arguments) {
        $log = Join-Path $evidence "$Name.log"
        $entry = [ordered]@{ executable = $Executable; arguments = $Arguments; exitCode = $null; log = "$Name.log" }
        $manifest.commands += $entry
        Save-Manifest
        try {
            $global:LASTEXITCODE = 0
            & $Executable @Arguments 2>&1 | Tee-Object -FilePath $log | Out-Host
            $entry.exitCode = $LASTEXITCODE
        } catch {
            $_.ToString() | Add-Content -LiteralPath $log
            $entry.exitCode = 1
            throw
        } finally {
            Save-Manifest
        }
        $code = $entry.exitCode
        if ($code -ne 0) { throw "$Name exited with code $code." }
    }
    try {
        Invoke-EvidenceCommand 'tree' './eng/verify-tree.ps1' @()
        Invoke-EvidenceCommand 'negative-tree' './eng/test-tree.ps1' @()
        Invoke-EvidenceCommand 'csv-fixture' './eng/new-csv-fixture.ps1' @((Join-Path $evidence 'csv-project'))
        Invoke-EvidenceCommand 'sdk' 'dotnet' @('--version')
        Invoke-EvidenceCommand 'restore' 'dotnet' @('restore','Harness.sln','--locked-mode','-m:1')
        if ($Scope -notin 'Package','Policy') {
            Invoke-EvidenceCommand 'build' 'dotnet' @('build','Harness.sln','--no-restore','-m:1','-p:UseSharedCompilation=false')
            $contractArgs = @('run','--project','tests/ContractTests','--no-build')
            if ($level -ge 2) { $contractArgs += @('--',(Join-Path $evidence 'csv-project')) }
            Invoke-EvidenceCommand 'contracts' 'dotnet' $contractArgs
            Invoke-EvidenceCommand 'fixture' 'dotnet' @('run','--project','src/Coordinator','--no-build','--','fixture')
            if ($level -ge 1) {
                Invoke-EvidenceCommand 'pipe' './eng/test-pipe.ps1' @((Join-Path $evidence 'pipe-data'))
            }
            if ($level -ge 2) {
                Invoke-EvidenceCommand 'csv-dispatch' './eng/test-csv-dispatch.ps1' @($evidence)
                Invoke-EvidenceCommand 'project-launch' './eng/test-project-launch.ps1' @($evidence)
                Invoke-EvidenceCommand 'project-text' './eng/test-project-text.ps1' @($evidence)
                Invoke-EvidenceCommand 'workers' './eng/test-steering.ps1' @($evidence,'workers')
            }
            if ($level -ge 3) {
                Invoke-EvidenceCommand 'steering' './eng/test-steering.ps1' @($evidence)
                Invoke-EvidenceCommand 'command-acceptance' './eng/test-acceptance.ps1' @($evidence)
            }
            if ($level -ge 4) {
                foreach ($scenario in @(
                    @('recovery-before','before'), @('recovery-after','after'),
                    @('export-before','export-before'), @('export-after','export-after'),
                    @('import-before','import-before'), @('import-after','import-after'), @('import-first','import-first'),
                    @('format-before','format-before'), @('format-after','format-after'),
                    @('ref-before','ref-before'), @('ref-after','ref-after'), @('ref-diverged','ref-diverged'),
                    @('pause-resume','pause'), @('cancellation','cancel'), @('approval-restart','approve'),
                    @('approval-denial','deny'), @('process-cancellation','cancel-child'), @('process-crash','crash-child'), @('budget','budget')
                )) {
                    Invoke-EvidenceCommand $scenario[0] './eng/test-steering.ps1' @($evidence,$scenario[1])
                }
            }
        }
        if ($Scope -in 'Policy','Release') {
            Assert-VerificationSource
            Invoke-EvidenceCommand 'policy-mutations' './eng/test-policy-mutations.ps1' @($evidence)
        }
        if ($Scope -in 'Package','Release' -or ($Scope -eq 'Milestone' -and $level -eq 5)) {
            Assert-VerificationSource
            Invoke-EvidenceCommand 'package' './eng/package.ps1' @($evidence)
            $archive = @(Get-ChildItem -LiteralPath $evidence -Filter 'CustomHarness-*-windows.zip' -File)
            if ($archive.Count -ne 1) { throw 'Expected one verified package.' }
            $manifest.package = @{ file = $archive[0].Name; sha256 = (Get-FileHash -LiteralPath $archive[0].FullName).Hash }
        }
        Assert-VerificationSource
        if ($Scope -eq 'Release') {
            $checklist = (Get-Content 'docs/HARNESS-HANDOVER.md' -Raw) -split '(?m)^## (?:9|10)\. '
            if ($checklist.Count -lt 3) { throw 'Runbook release checklist is missing.' }
            $items = [regex]::Matches($checklist[1], '(?m)^- \[([ xX])\] \*\*([^*]+)\.\*\*')
            if ($items.Count -ne 14) { throw 'Runbook release checklist could not be validated.' }
            $manifest.openRequirements = @($items | Where-Object { $_.Groups[1].Value -eq ' ' } |
                ForEach-Object { $_.Groups[2].Value })
            $manifest.openRequirements += @('Critical-policy mutation evidence', 'Verified release handover bundle')
            $manifest.status = 'blocked'
            foreach ($open in $manifest.openRequirements) { Write-Host "OPEN $open" }
            throw 'Automated checks passed. Required release evidence is still open. See docs/RELEASE-STATUS.md.'
        }
        $manifest.status = 'passed'
    } catch {
        if ($manifest.status -ne 'blocked') { $manifest.status = 'failed' }
        $manifest.error = $_.ToString()
        throw
    } finally {
        $manifest.finished = [DateTimeOffset]::UtcNow.ToString('o')
        Save-Manifest
        Write-Host "Evidence $manifestPath"
    }
} finally { Pop-Location }
