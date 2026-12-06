$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..")).Path
$node = "F:\Tools\node\node.exe"
$dotnet = "F:\Tools\dotnet\dotnet.exe"
$project = Join-Path $PSScriptRoot "E1Fixture.csproj"
$fixtureAssembly = Join-Path $PSScriptRoot "bin\Debug\net9.0\E1Fixture.dll"

if (-not (Test-Path -LiteralPath $node)) { throw "Node 26 not found at $node" }
if (-not (Test-Path -LiteralPath $dotnet)) { throw ".NET SDK host not found at $dotnet" }

Push-Location $repoRoot
try {
    & $node (Join-Path $PSScriptRoot "desktop-two-route.test.mjs")
    if ($LASTEXITCODE -ne 0) { throw "Offline driver fixture failed with exit code $LASTEXITCODE" }

    & $dotnet restore $project --ignore-failed-sources --disable-parallel -m:1 --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "E1 fixture restore failed with exit code $LASTEXITCODE" }

    & $dotnet build $project --no-restore -m:1 --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "E1 fixture build failed with exit code $LASTEXITCODE" }

    & $dotnet $fixtureAssembly $repoRoot
    if ($LASTEXITCODE -ne 0) { throw "M4 host fixture failed with exit code $LASTEXITCODE" }
}
finally {
    Pop-Location
}
