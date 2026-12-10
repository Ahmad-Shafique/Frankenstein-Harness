param(
    [ValidateSet('Focused','Quick','Milestone','Release','Package','Policy','All')][string] $Scope = 'Quick',
    [ValidateSet('M0','M1','M2','M3','M4','M5')][string] $Milestone = 'M0',
    [ValidateSet('Policy','ProjectPlanning','ContextWindow','ProjectRecovery','ProviderSecrets','Zai','ExtensionTools','Assistance','AssistanceRuntime','Handoff','GitChanges','Doctor','Sessions','Explain','SupervisorS01','SupervisorS02','SupervisorS03','SupervisorS04','RemoteAdapters')][string] $Check = 'Policy',
    [string] $EvidenceIndex,
    [string] $Worktree,
    [ValidatePattern('^[0-9a-fA-F]{40}$')][string] $ExpectedCommit
)
$ErrorActionPreference = 'Stop'
if ($PSBoundParameters.ContainsKey('Check') -and $Scope -ne 'Focused') { throw '-Check requires -Scope Focused.' }
if ($EvidenceIndex -and $Scope -ne 'Release') { throw '-EvidenceIndex requires -Scope Release.' }
$root = Split-Path -Parent $PSScriptRoot
if ($Worktree) {
    if ($Scope -ne 'Focused') { throw '-Worktree requires -Scope Focused.' }
    $root = (Get-Item -LiteralPath $Worktree).FullName
    $worktreeRoot = git -C $root rev-parse --show-toplevel
    if ($LASTEXITCODE -or !$worktreeRoot -or [IO.Path]::GetFullPath($worktreeRoot) -ne $root) {
        throw 'Supply the root of the worktree to test.'
    }
}
Push-Location $root
try {
    if ($ExpectedCommit) { & "$PSScriptRoot/assert-clean-candidate.ps1" -Repository $root -ExpectedCommit $ExpectedCommit }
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
    if ($ExpectedCommit) { $manifest.expectedCommit = $ExpectedCommit }
    $manifest | ConvertTo-Json -Depth 6 | Set-Content $manifestPath
    function Save-Manifest {
        $manifest | ConvertTo-Json -Depth 6 | Set-Content "$manifestPath.tmp"
        [IO.File]::Replace("$manifestPath.tmp", $manifestPath, "$manifestPath.previous")
    }
    function Assert-VerificationSource {
        if ($ExpectedCommit) { & "$PSScriptRoot/assert-clean-candidate.ps1" -Repository $root -ExpectedCommit $ExpectedCommit }
        $currentSha = git rev-parse HEAD
        if ($LASTEXITCODE -ne 0 -or $currentSha -ne $manifest.sha) {
            throw 'The checkout commit changed during verification. Rerun verification for the current commit.'
        }
    }
    function Invoke-EvidenceCommand([string] $Name, [string] $Executable, [string[]] $Arguments) {
        $log = Join-Path $evidence "$Name.log"
        $entry = [ordered]@{ executable = $Executable; arguments = $Arguments; exitCode = $null; log = "$Name.log" }
        $null = New-Item -ItemType File -Path $log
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
        if ($Scope -eq 'All') {
            if (!(Get-Command bash -ErrorAction SilentlyContinue)) {
                throw 'Scope All needs Bash (Git for Windows supplies bash.exe) to run eng/verify-all.sh.'
            }
            Invoke-EvidenceCommand 'verify-all' 'bash' @('./eng/verify-all.sh')
            Assert-VerificationSource
            $manifest.status = 'passed'
            return
        }
        if ($Scope -eq 'Release' -and $manifest.dirty) { throw 'Release qualification needs a clean candidate.' }
        if ($Scope -eq 'Focused') {
            $manifest.check = $Check
            $outputs = Join-Path $evidence 'build'
            $dll = Join-Path $outputs 'bin/ContractTests/debug/ContractTests.dll'
            $journal = Join-Path $evidence 'journal'
            $fixture = Join-Path $evidence 'csv-project'
            $focusedArgs = switch ($Check) {
                'Policy' { @('--critical-policy',$journal) }
                'ProjectPlanning' { @('--project-planning',$journal,$fixture) }
                'ContextWindow' { @('--context-window-rejection',$fixture) }
                'ProjectRecovery' { @('--project-recovery',$fixture,(Join-Path $evidence 'recovery')) }
                'ProviderSecrets' { @('--provider-secrets',$journal) }
                'Zai' { @('--zai-provider',$journal) }
                'ExtensionTools' { @('--extension-tools',$journal) }
                'Assistance' { @('--assistance',$journal) }
                'AssistanceRuntime' { @('--assistance-runtime',$journal) }
                'Handoff' { @('--handoff',$journal) }
                'GitChanges' { @('--git-changes',$journal) }
                'Doctor' { @('--doctor',$journal) }
                'Sessions' { @('--sessions',$journal) }
                'Explain' { @('--explain',$journal) }
                'SupervisorS01' { @('--supervisor-s01',$journal) }
                'SupervisorS02' { @('--supervisor-s02',$journal) }
                'SupervisorS03' { @('--supervisor-s03',$journal) }
                'SupervisorS04' { @('--supervisor-s04',$journal) }
                'RemoteAdapters' { @('--remote-adapters',$journal) }
            }
            # Older contract runners fall through to their default suite for unknown options.
            $option = '"' + $focusedArgs[0] + '"'
            if (!(Select-String -LiteralPath 'tests/ContractTests/Program.cs' -SimpleMatch $option -Quiet)) {
                throw "This checkout does not implement the $Check contract entry point."
            }
            $buildArgs = @('build','tests/ContractTests','--artifacts-path',$outputs,'-m:1',
                '-p:RestoreLockedMode=true','-p:UseSharedCompilation=false')
            Invoke-EvidenceCommand 'build-contracts' 'dotnet' $buildArgs
            if ($Check -in 'ProjectPlanning','ContextWindow','ProjectRecovery') {
                Invoke-EvidenceCommand 'csv-fixture' './eng/new-csv-fixture.ps1' @($fixture)
            }
            Invoke-EvidenceCommand 'contract' 'dotnet' (@($dll) + $focusedArgs)
            if ($Check -eq 'ProjectRecovery') {
                Invoke-EvidenceCommand 'publication-interruption' 'dotnet' @($dll,'--publication-interruption',
                    $fixture,(Join-Path $evidence 'publication-recovery'))
            }
            Assert-VerificationSource
            $manifest.status = 'passed'
            return
        }
        if ($Scope -eq 'Release') {
            Invoke-EvidenceCommand 'release-acceptance-tests' './eng/test-release-acceptance.ps1' @($evidence)
        }
        Invoke-EvidenceCommand 'tree' './eng/verify-tree.ps1' @()
        Invoke-EvidenceCommand 'negative-tree' './eng/test-tree.ps1' @()
        if ((Get-Command bash -ErrorAction SilentlyContinue) -and (
                (Get-Command python3 -ErrorAction SilentlyContinue) -or
                (Get-Command python -ErrorAction SilentlyContinue) -or
                (Get-Command py -ErrorAction SilentlyContinue))) {
            Invoke-EvidenceCommand 'demo-guard' 'bash' @('./eng/check-demo.sh')
        }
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
            $archive = @(Get-ChildItem -LiteralPath $evidence -Filter 'FrankensteinHarness-*-windows.zip' -File)
            if ($archive.Count -ne 1) { throw 'Expected one verified package.' }
            $manifest.package = @{ file = $archive[0].Name; sha256 = (Get-FileHash -LiteralPath $archive[0].FullName).Hash }
        }
        Assert-VerificationSource
        if ($Scope -eq 'Release') {
            $changes = git status --porcelain
            if ($LASTEXITCODE -or $changes) { throw 'Release qualification needs a clean candidate.' }
            $manifest.automationPassed = $true
            $manifest.automationFinished = [DateTimeOffset]::UtcNow.ToString('o')
            $manifest.status = 'blocked'
            Save-Manifest
            $decision = & "$PSScriptRoot/release-acceptance.ps1" -Manifest $manifestPath -EvidenceIndex $EvidenceIndex
            $manifest.openRequirements = $decision.openRequirements
            $manifest.acceptedEvidence = $decision.acceptedEvidence
            if ($manifest.openRequirements.Count) {
                $manifest.status = 'blocked'
                foreach ($open in $manifest.openRequirements) { Write-Host "OPEN $open" }
                throw 'Automation passed. Supply outstanding evidence and finalize this package with eng/release-acceptance.ps1 -Finalize.'
            }
            $manifest.acceptance = 'automated checks and requirement sign-offs'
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
