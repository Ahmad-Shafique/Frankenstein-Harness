param([string] $StateDirectory = (Join-Path $env:LOCALAPPDATA 'CustomHarness/fixture'),
    [switch] $CoordinatorOnly, [switch] $PassThru)
$ErrorActionPreference = 'Stop'
$statePath = [IO.Path]::GetFullPath($StateDirectory)
New-Item -ItemType Directory -Force -Path $statePath | Out-Null
$bytes = [Text.Encoding]::UTF8.GetBytes($statePath.TrimEnd('\','/').ToUpperInvariant())
$hash = [Security.Cryptography.SHA256]::Create()
try { $suffix = [BitConverter]::ToString($hash.ComputeHash($bytes)).Replace('-', '') }
finally { $hash.Dispose() }
$pipe = "CustomHarness.Fixture.$suffix"
$lockPath = Join-Path $statePath 'coordinator.lock'
$running = $false
if (Test-Path -LiteralPath $lockPath) {
    try {
        $probe = [IO.File]::Open($lockPath, 'Open', 'ReadWrite', 'None')
        $probe.Dispose()
    } catch [IO.IOException] {
        $running = $true
    }
}
$server = $null
if (!$running) {
    $server = Start-Process -PassThru -FilePath "$PSScriptRoot/coordinator/Coordinator.exe" -ArgumentList @(
        'serve', ('"' + $statePath.TrimEnd('\','/') + '"'), $pipe
    ) -WindowStyle Hidden
}
if (!$CoordinatorOnly) {
    Start-Process -FilePath "$PSScriptRoot/desktop/Desktop.exe" -ArgumentList $pipe
}
if ($PassThru) { [pscustomobject]@{ Pipe = $pipe; Coordinator = $server } }
