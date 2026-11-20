param(
    [ValidateSet('Quick','Milestone','Release','Package')][string] $Scope = 'Quick',
    [ValidateSet('M0','M1','M2','M3','M4','M5')][string] $Milestone = 'M0'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $env:DOTNET_CLI_HOME = Join-Path $root 'artifacts/sdk'
    $env:MSBUILDDISABLENODEREUSE = 1
    $env:DOTNET_NOLOGO = '1'
    $id = [guid]::NewGuid().ToString('N')
    $evidence = (New-Item -ItemType Directory -Force "artifacts/evidence/$Milestone/$id").FullName
    $manifest = [ordered]@{
        status = 'running'
        scope = $Scope
        milestone = $Milestone
        runId = $id
        mode = 'fixture'
        sha = (git rev-parse HEAD)
        dirty = [bool](git status --porcelain)
        windows = [Environment]::OSVersion.VersionString
        started = [DateTimeOffset]::UtcNow.ToString('o')
        commands = @()
    }
    $manifestPath = Join-Path $evidence 'manifest.json'
    $manifest | ConvertTo-Json -Depth 6 | Set-Content $manifestPath
    function Invoke-EvidenceCommand([string] $Name, [string] $Executable, [string[]] $Arguments) {
        $log = Join-Path $evidence "$Name.log"
        & $Executable @Arguments | Tee-Object -FilePath $log | Out-Host
        $code = $LASTEXITCODE
        $manifest.commands += @{ executable = $Executable; arguments = $Arguments; exitCode = $code; log = "$Name.log" }
        if ($code -ne 0) { throw "$Name exited with code $code." }
    }
    try {
        if ($Scope -in 'Milestone','Release') { throw 'Milestone and release verification are pending.' }
        Invoke-EvidenceCommand 'tree' './eng/verify-tree.ps1' @()
        Invoke-EvidenceCommand 'negative-tree' './eng/test-tree.ps1' @()
        Invoke-EvidenceCommand 'csv-fixture' './eng/new-csv-fixture.ps1' @((Join-Path $evidence 'csv-project'))
        Invoke-EvidenceCommand 'sdk' 'dotnet' @('--version')
        Invoke-EvidenceCommand 'restore' 'dotnet' @('restore','Harness.sln','--locked-mode','-m:1')
        if ($Scope -eq 'Package') {
            Invoke-EvidenceCommand 'package' './eng/package.ps1' @($evidence)
        } else {
            Invoke-EvidenceCommand 'build' 'dotnet' @('build','Harness.sln','--no-restore','-m:1','-p:UseSharedCompilation=false')
            Invoke-EvidenceCommand 'contracts' 'dotnet' @('run','--project','tests/ContractTests','--no-build','--',(Join-Path $evidence 'csv-project'))
            Invoke-EvidenceCommand 'fixture' 'dotnet' @('run','--project','src/Coordinator','--no-build','--','fixture')
            Invoke-EvidenceCommand 'csv-dispatch' './eng/test-csv-dispatch.ps1' @($evidence)
            Invoke-EvidenceCommand 'project-launch' './eng/test-project-launch.ps1' @($evidence)
            Invoke-EvidenceCommand 'pipe' './eng/test-pipe.ps1' @((Join-Path $evidence 'pipe-data'))
            Invoke-EvidenceCommand 'steering' './eng/test-steering.ps1' @($evidence)
            Invoke-EvidenceCommand 'recovery-before' './eng/test-steering.ps1' @($evidence,'before')
            Invoke-EvidenceCommand 'recovery-after' './eng/test-steering.ps1' @($evidence,'after')
            Invoke-EvidenceCommand 'ref-before' './eng/test-steering.ps1' @($evidence,'ref-before')
            Invoke-EvidenceCommand 'ref-after' './eng/test-steering.ps1' @($evidence,'ref-after')
            Invoke-EvidenceCommand 'ref-diverged' './eng/test-steering.ps1' @($evidence,'ref-diverged')
            Invoke-EvidenceCommand 'pause-resume' './eng/test-steering.ps1' @($evidence,'pause')
            Invoke-EvidenceCommand 'cancellation' './eng/test-steering.ps1' @($evidence,'cancel')
            Invoke-EvidenceCommand 'approval-restart' './eng/test-steering.ps1' @($evidence,'approve')
            Invoke-EvidenceCommand 'approval-denial' './eng/test-steering.ps1' @($evidence,'deny')
            Invoke-EvidenceCommand 'process-cancellation' './eng/test-steering.ps1' @($evidence,'cancel-child')
            Invoke-EvidenceCommand 'budget' './eng/test-steering.ps1' @($evidence,'budget')
            Invoke-EvidenceCommand 'workers' './eng/test-steering.ps1' @($evidence,'workers')
        }
        $manifest.status = 'passed'
    } catch {
        $manifest.status = 'failed'
        $manifest.error = $_.ToString()
        throw
    } finally {
        $manifest.finished = [DateTimeOffset]::UtcNow.ToString('o')
        $manifest | ConvertTo-Json -Depth 6 | Set-Content "$manifestPath.tmp"
        [IO.File]::Replace("$manifestPath.tmp", $manifestPath, "$manifestPath.previous")
        Write-Host "Evidence $manifestPath"
    }
} finally { Pop-Location }
