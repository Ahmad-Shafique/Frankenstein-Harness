param([string] $Directory = (Join-Path (Get-Location) ("artifacts/pipe-" + [guid]::NewGuid().ToString('N'))))
$ErrorActionPreference = 'Stop'
$coordinator = (Resolve-Path "$PSScriptRoot/../src/Coordinator/bin/Debug/net9.0/Coordinator.dll").ProviderPath
$dotnet = (Get-Command dotnet).Source
$pipeName = 'HarnessTest.' + [guid]::NewGuid().ToString('N')
function Start-Coordinator {
    Start-Process $dotnet -ArgumentList @('"' + $coordinator + '"','serve','"' + $Directory + '"',$pipeName) -PassThru -WindowStyle Hidden
}
function Send([string] $Command, [guid] $Id = [guid]::NewGuid()) {
    $raw = & $dotnet $coordinator send $pipeName $Id $Command
    if ($LASTEXITCODE) { throw "Client exited with $LASTEXITCODE." }
    $raw | ConvertFrom-Json
}
$server = Start-Coordinator
try {
    $id = [guid]::NewGuid()
    $first = Send '/goal Reconnect fixture' $id
    $direction = Send 'Keep the CSV header'
    $replay = Send '/goal Reconnect fixture' $id
    if ($first.Run.Id -ne $replay.Run.Id -or $replay.Run.Events.Count -ne 1) {
        throw 'Replay did not return the original receipt.'
    }
    $deadline = [DateTime]::UtcNow.AddSeconds(8)
    do {
        $after = Send '/status'
        if ($after.Run.Steps -gt $first.Run.Steps) { break }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($after.Run.Id -ne $first.Run.Id -or $after.Run.Steps -le $first.Run.Steps) {
        throw 'A new client did not observe fixture progress.'
    }
    if (@($after.Run.Events | Where-Object Kind -eq 'Direction recorded').Count -ne 1 -or
        @($after.Run.Events | Where-Object Kind -eq 'Goal').Count -ne 1) {
        throw 'Expected a single direction and a single goal.'
    }
    Stop-Process -Id $server.Id
    $server.WaitForExit()
    $server = Start-Coordinator
    $recovered = Send '/status'
    if ($recovered.Run.Id -ne $first.Run.Id -or $recovered.Run.Steps -lt $after.Run.Steps -or
        $recovered.Run.Events[$direction.Run.Events.Count - 1].Text -ne 'Keep the CSV header') {
        throw 'Coordinator failed to recover the fixture journal.'
    }
    Write-Output "PASS reconnect, command replay, and coordinator restart for $($first.Run.Id)"
} finally {
    if (!$server.HasExited) { Stop-Process -Id $server.Id }
}
