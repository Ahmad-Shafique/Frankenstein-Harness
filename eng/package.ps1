param(
    [Parameter(Mandatory)][string] $Evidence,
    [switch] $AllowDirty
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    function Resolve-Executable([string] $Name, [string] $Override) {
        if ($Override) {
            if (Test-Path -LiteralPath $Override -PathType Leaf) {
                $candidate = (Resolve-Path -LiteralPath $Override).ProviderPath
                if ($candidate -match '\.(ps1|cmd|bat)$') { return $candidate }
                return $candidate
            }
            $command = Get-Command $Override -ErrorAction SilentlyContinue
            if ($command -and $command.CommandType -in @('Application', 'ExternalScript')) { return $command.Source }
            throw "$Name override is not executable or on PATH: $Override"
        }
        $command = Get-Command $Name -ErrorAction SilentlyContinue
        if ($command -and $command.CommandType -in @('Application', 'ExternalScript')) { return $command.Source }
        throw "$Name was not found on PATH. Install it or set the corresponding environment variable."
    }

    $dotnet = Resolve-Executable 'dotnet' $env:DOTNET
    $python = $null
    $pythonPrefix = @()
    if ($env:PYTHON) {
        $python = Resolve-Executable 'python' $env:PYTHON
        if ([IO.Path]::GetFileNameWithoutExtension($python) -eq 'py') { $pythonPrefix = @('-3') }
    } else {
        foreach ($candidate in @('python3', 'python')) {
            $command = Get-Command $candidate -ErrorAction SilentlyContinue
            if ($command -and $command.CommandType -eq 'Application') { $python = $command.Source; break }
        }
        if (!$python) {
            $command = Get-Command py -ErrorAction SilentlyContinue
            if ($command -and $command.CommandType -eq 'Application') { $python = $command.Source; $pythonPrefix = @('-3') }
        }
        if (!$python) { throw 'Python 3 was not found on PATH. Install Python 3 or set PYTHON to its executable.' }
    }

    $source = (git rev-parse --verify HEAD).Trim()
    if ($LASTEXITCODE) { throw 'Cannot read package source SHA.' }
    $dirtyState = @(git status --porcelain --untracked-files=all)
    if ($LASTEXITCODE) { throw 'Cannot inspect package source state.' }
    $dirty = $dirtyState.Count -gt 0
    if ($dirty -and !$AllowDirty) { throw 'Build a release package from a clean checkout. Use -AllowDirty for a local development candidate.' }

    $evidencePath = [IO.Path]::GetFullPath($Evidence)
    New-Item -ItemType Directory -Force -Path $evidencePath | Out-Null
    $evidencePath = (Resolve-Path -LiteralPath $evidencePath).ProviderPath
    $rootPath = [IO.Path]::GetFullPath($root).TrimEnd('\','/')
    if ($evidencePath.StartsWith($rootPath + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        $relativeEvidence = $evidencePath.Substring($rootPath.Length + 1).Replace('\','/')
        git check-ignore -q -- $relativeEvidence
        $evidenceIgnored = $LASTEXITCODE -eq 0
        if (!$relativeEvidence.StartsWith('artifacts/', [StringComparison]::OrdinalIgnoreCase) -or !$evidenceIgnored) {
            throw "Evidence output overlaps tracked source: $evidencePath"
        }
    } elseif ($evidencePath -eq $rootPath) {
        throw "Evidence output overlaps tracked source: $evidencePath"
    }

    function Get-LockFingerprint {
        $files = @(Get-ChildItem -LiteralPath @('src', 'tests') -Recurse -File -Filter 'packages*.lock.json')
        $rows = foreach ($file in $files) {
            $relative = [IO.Path]::GetRelativePath($rootPath, $file.FullName).Replace('\','/')
            $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
            "$relative $hash"
        }
        return ($rows -join "`n")
    }
    $lockBefore = Get-LockFingerprint

    [xml] $props = Get-Content Directory.Build.props -Raw
    $version = [string] $props.Project.PropertyGroup.Version
    if (!$version) { throw 'Cannot read Directory.Build.props Version.' }
    $stage = Join-Path $evidencePath ('stage-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stage | Out-Null

    foreach ($component in @(@{ Name='Coordinator'; Folder='coordinator' }, @{ Name='Desktop'; Folder='desktop' })) {
        $project = "src/$($component.Name)"
        $restoreLog = Join-Path $evidencePath "restore-$($component.Folder).log"
        $restoreArgs = @('restore', $project, '-r', 'win-x64', '--locked-mode', '-p:RuntimeIdentifier=win-x64', '-p:RestoreLockedMode=true', '-p:SelfContained=false', '-p:RestoreUseSkipNonexistentTargets=false', "-p:FH_BUILD_ROOT=$(Join-Path $evidencePath 'build')")
        & $dotnet @restoreArgs *> $restoreLog
        if ($LASTEXITCODE) { Get-Content $restoreLog -Tail 30; throw "Locked restore failed for $($component.Name); see $restoreLog" }

        $output = Join-Path $stage $component.Folder
        $publishLog = Join-Path $evidencePath "publish-$($component.Folder).log"
        $publishArgs = @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false', '--no-restore', '-m:1', '-p:RuntimeIdentifier=win-x64', '-p:RestoreLockedMode=true', '-p:UseSharedCompilation=false', "-p:FH_BUILD_ROOT=$(Join-Path $evidencePath 'build')", '-o', $output)
        & $dotnet @publishArgs *> $publishLog
        if ($LASTEXITCODE) { Get-Content $publishLog -Tail 30; throw "Publish failed for $($component.Name); see $publishLog" }
        if (!(Test-Path -LiteralPath (Join-Path $output "$($component.Name).exe") -PathType Leaf)) {
            throw "Windows executable missing: $($component.Folder)/$($component.Name).exe"
        }
    }

    $uiOutput = Join-Path $stage 'desktop/integrations/t3/desktop-ui'
    foreach ($runtimePath in @('index.html', 'js/announce.js')) {
        if (!(Test-Path -LiteralPath (Join-Path $uiOutput $runtimePath) -PathType Leaf)) {
            throw "Desktop publish output is missing bundled UI file: $runtimePath"
        }
    }
    Copy-Item eng/start-package.ps1 (Join-Path $stage 'Start-Harness.ps1')
    Copy-Item docs/PORTABLE.md (Join-Path $stage 'README.md')

    $archive = Join-Path $evidencePath "FrankensteinHarness-$version-windows.zip"
    $writer = Join-Path $PSScriptRoot 'package/package.py'
    $createArgs = @($pythonPrefix) + @($writer, 'create', '--stage', $stage, '--archive', $archive, '--version', $version, '--source', $source)
    if ($dirty) { $createArgs += '--dirty' }
    & $python @createArgs
    if ($LASTEXITCODE) { throw 'Deterministic package writer failed.' }
    $verifyArgs = @($pythonPrefix) + @($writer, 'verify', '--archive', $archive, '--source-ui', (Join-Path $root 'integrations/t3/desktop-ui'))
    & $python @verifyArgs
    if ($LASTEXITCODE) { throw 'Shared package archive audit failed.' }

    $digest = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
    [IO.File]::WriteAllText("$archive.sha256", "$digest  $(Split-Path -Leaf $archive)`n", [Text.UTF8Encoding]::new($false))
    $lockAfter = Get-LockFingerprint
    if ($lockAfter -cne $lockBefore) { throw 'Locked restore or publish changed a tracked packages.lock.json.' }

    Write-Output "PACKAGE $archive"
    Write-Output "SHA-256 $digest"
    Write-Output "SOURCE  $source"
    Write-Output "DIRTY   $([int]$dirty)"
    & "$PSScriptRoot/test-package.ps1" -Archive $archive -Evidence $evidencePath
} finally { Pop-Location }
