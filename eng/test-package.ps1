param([Parameter(Mandatory)][string] $Archive, [Parameter(Mandatory)][string] $Evidence)
$ErrorActionPreference = 'Stop'
$unpacked = Join-Path $Evidence 'unpacked'
Expand-Archive -LiteralPath $Archive -DestinationPath $unpacked
$manifest = Get-Content "$unpacked/package.json" -Raw | ConvertFrom-Json
foreach ($file in $manifest.files) {
    if ((Get-FileHash -LiteralPath (Join-Path $unpacked $file.path)).Hash -ne $file.sha256) {
        throw "Packaged file hash mismatch for $($file.path)"
    }
}
$coordinator = Join-Path $unpacked 'coordinator/Coordinator.exe'
$desktop = Join-Path $unpacked 'desktop/Desktop.exe'
$state = Join-Path $Evidence 'portable-state'
$launcher = Join-Path $unpacked 'Start-Harness.ps1'
$launch = & $launcher -StateDirectory $state -CoordinatorOnly -PassThru
$pipe = $launch.Pipe
$server = $launch.Coordinator
if (!$server) { throw 'The launcher did not start a coordinator for the fresh state directory.' }
function Send([string] $Command) {
    $raw = & $coordinator send $pipe ([guid]::NewGuid()) $Command
    if ($LASTEXITCODE) { throw 'Packaged coordinator client failed.' }
    $raw | ConvertFrom-Json
}
try {
    $first = Send '/goal Packaged reconnect'
    if ($null -eq $first.Run.Id) { throw 'The unpacked coordinator did not start a run.' }
    $reconnect = & $launcher -StateDirectory $state -CoordinatorOnly -PassThru
    if ($reconnect.Coordinator -or $reconnect.Pipe -ne $pipe) {
        throw 'The launcher did not reuse the running coordinator.'
    }
    $client = Start-Process -FilePath $desktop -ArgumentList @('--smoke', $pipe, $first.Run.Id) -PassThru -WindowStyle Hidden
    try {
        if (!$client.WaitForExit(15000)) { throw 'Packaged desktop connectivity check timed out.' }
        if ($client.ExitCode -ne 0) { throw "Packaged desktop connectivity check failed with $($client.ExitCode)." }
    } finally {
        if (!$client.HasExited) { Stop-Process -Id $client.Id }
        $client.Dispose()
    }
    $deadline = [DateTime]::UtcNow.AddSeconds(8)
    do {
        $next = Send '/status'
        if ($next.Run.Steps -gt $first.Run.Steps) { break }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($next.Run.Id -ne $first.Run.Id -or $next.Run.Steps -le $first.Run.Steps -or $server.HasExited) {
        throw 'Unpacked coordinator did not keep progressing after the desktop connectivity check.'
    }
    Write-Output "PASS unpacked Desktop and Coordinator $($manifest.version) shared run $($next.Run.Id)"
} finally {
    if (!$server.HasExited) { Stop-Process -Id $server.Id }
    $server.Dispose()
}
