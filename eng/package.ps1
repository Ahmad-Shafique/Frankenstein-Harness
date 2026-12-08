param([Parameter(Mandatory)][string] $Evidence)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $sha = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Cannot read package source SHA.' }
    if (git status --porcelain) { throw 'Build the package from a clean committed checkout.' }
    [xml] $props = Get-Content Directory.Build.props -Raw
    $version = [string] $props.Project.PropertyGroup.Version
    $stage = (New-Item -ItemType Directory -Path (Join-Path $Evidence 'portable')).FullName
    foreach ($component in @(@{ Name='Coordinator'; Folder='coordinator' }, @{ Name='Desktop'; Folder='desktop' })) {
        $output = Join-Path $stage $component.Folder
        dotnet publish "src/$($component.Name)" -c Release --no-restore -m:1 -p:UseSharedCompilation=false -o $output
        if ($LASTEXITCODE) { throw "Publish failed for $($component.Name)." }
        if (!(Test-Path -LiteralPath "$output/$($component.Name).exe")) { throw 'Windows executable missing.' }
    }
    $uiSource = Join-Path $root 'integrations/t3/desktop-ui'
    $uiOutput = Join-Path $stage 'desktop/integrations/t3/desktop-ui'
    New-Item -ItemType Directory -Force -Path $uiOutput | Out-Null
    foreach ($runtimePath in @('index.html', 'styles', 'js', 'fixtures')) {
        Copy-Item -LiteralPath (Join-Path $uiSource $runtimePath) -Destination $uiOutput -Recurse -Force
    }
    Copy-Item eng/start-package.ps1 (Join-Path $stage 'Start-Harness.ps1')
    Copy-Item docs/PORTABLE.md (Join-Path $stage 'README.md')
    $files = @(Get-ChildItem -LiteralPath $stage -File -Recurse | Sort-Object FullName | ForEach-Object {
        [ordered]@{ path = $_.FullName.Substring($stage.Length + 1).Replace('\','/'); sha256 = (Get-FileHash $_.FullName).Hash }
    })
    $metadata = [ordered]@{ version = $version; source = $sha; runtime = '.NET 9 Windows Desktop Runtime'; files = $files }
    $metadata | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $stage 'package.json')
    $archive = Join-Path $Evidence "FrankensteinHarness-$version-windows.zip"
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $archive
    $digest = (Get-FileHash -LiteralPath $archive).Hash
    "$digest  $(Split-Path -Leaf $archive)" | Set-Content "$archive.sha256"
    & "$PSScriptRoot/test-package.ps1" -Archive $archive -Evidence $Evidence
    Write-Output "Package $archive"
    Write-Output "SHA-256 $digest"
} finally { Pop-Location }
