$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..")).Path
$project = Join-Path $PSScriptRoot "E1Fixture.csproj"

function Resolve-Tool([string] $Name, [string] $Override) {
    if ($Override) {
        if (Test-Path -LiteralPath $Override -PathType Leaf) { return (Resolve-Path -LiteralPath $Override).ProviderPath }
        $command = Get-Command $Override -ErrorAction SilentlyContinue
        if ($command -and $command.CommandType -eq 'Application') { return $command.Source }
        throw "$Name override is not executable or on PATH: $Override"
    }
    $command = Get-Command $Name -ErrorAction SilentlyContinue
    if ($command -and $command.CommandType -eq 'Application') { return $command.Source }
    throw "$Name was not found on PATH. Install it or set $($Name.ToUpperInvariant()) to its executable."
}

$node = Resolve-Tool 'node' $env:NODE
$dotnet = Resolve-Tool 'dotnet' $env:DOTNET
$buildRoot = Join-Path ([IO.Path]::GetTempPath()) ('frankenstein-harness-e1-' + [guid]::NewGuid().ToString('N'))
$fixtureAssembly = Join-Path $buildRoot 'bin\E1Fixture\Debug\net9.0\E1Fixture.dll'
$oldBuildRoot = $env:FH_BUILD_ROOT

Push-Location $repoRoot
try {
    $env:FH_BUILD_ROOT = $buildRoot
    & $node (Join-Path $PSScriptRoot "desktop-two-route.test.mjs")
    if ($LASTEXITCODE -ne 0) { throw "Offline driver fixture failed with exit code $LASTEXITCODE" }

    & $dotnet restore $project --locked-mode --disable-parallel -m:1 "-p:FH_BUILD_ROOT=$buildRoot" --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "E1 fixture restore failed with exit code $LASTEXITCODE" }

    & $dotnet build $project --no-restore -m:1 "-p:FH_BUILD_ROOT=$buildRoot" --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "E1 fixture build failed with exit code $LASTEXITCODE" }

    & $dotnet $fixtureAssembly $repoRoot
    if ($LASTEXITCODE -ne 0) { throw "M4 host fixture failed with exit code $LASTEXITCODE" }
}
finally {
    if ($null -eq $oldBuildRoot) { Remove-Item Env:FH_BUILD_ROOT -ErrorAction SilentlyContinue }
    else { $env:FH_BUILD_ROOT = $oldBuildRoot }
    Pop-Location
    Remove-Item -LiteralPath $buildRoot -Recurse -Force -ErrorAction SilentlyContinue
}
