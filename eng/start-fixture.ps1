param([string] $StateDirectory = (Join-Path $PSScriptRoot '../artifacts/fixture-state'))
$ErrorActionPreference = 'Stop'
$coordinator = (Resolve-Path "$PSScriptRoot/../src/Coordinator/bin/Debug/net9.0/Coordinator.exe").ProviderPath
$desktop = (Resolve-Path "$PSScriptRoot/../src/Desktop/bin/Debug/net9.0-windows/Desktop.exe").ProviderPath
$statePath = [IO.Path]::GetFullPath($StateDirectory)
New-Item -ItemType Directory -Force -Path $statePath | Out-Null
$pipe = 'FrankensteinHarness.Fixture.V1'
$lockPath = Join-Path $statePath 'coordinator.lock'
$running = $false
if (Test-Path $lockPath) {
    try {
        $probe = [IO.File]::Open($lockPath, 'Open', 'ReadWrite', 'None')
        $probe.Dispose()
    } catch [IO.IOException] {
        $running = $true
    }
}
if (!$running) {
    Start-Process -FilePath $coordinator -ArgumentList @('serve', ('"' + $statePath + '"'), $pipe) -WindowStyle Hidden
}
Start-Process -FilePath $desktop -ArgumentList $pipe
