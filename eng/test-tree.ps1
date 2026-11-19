$ErrorActionPreference = 'Stop'
$indexPath = Join-Path ([IO.Path]::GetTempPath()) ("harness-index-" + [guid]::NewGuid().ToString('N'))
$previousIndex = $env:GIT_INDEX_FILE
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $env:GIT_INDEX_FILE = $indexPath
    $blob = git rev-parse HEAD:.gitignore
    if ($LASTEXITCODE) { throw 'Could not resolve test blob.' }
    git update-index --add --cacheinfo "100644,$blob,vendor-harnesses/fixture.exe"
    if ($LASTEXITCODE) { throw 'Could not set up disposable index.' }
    try {
        & "$PSScriptRoot/verify-tree.ps1"
    } catch {
        if ($_.Exception.Message -notlike 'Forbidden indexed paths:*vendor-harnesses/fixture.exe*') { throw }
        Write-Output 'PASS rejected forbidden binary in temporary Git index'
        exit 0
    }
    throw 'Tree guard accepted the forbidden binary.'
} finally {
    $env:GIT_INDEX_FILE = $previousIndex
    if (Test-Path -LiteralPath $indexPath) { Remove-Item -LiteralPath $indexPath }
    Pop-Location
}
