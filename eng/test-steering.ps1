param([Parameter(Mandatory)][string] $Evidence)
$ErrorActionPreference = 'Stop'
$coordinator = (Resolve-Path "$PSScriptRoot/../src/Coordinator/bin/Debug/net9.0/Coordinator.dll").ProviderPath
$dotnet = (Get-Command dotnet).Source
$repository = Join-Path $Evidence 'steering-project'
& "$PSScriptRoot/new-csv-fixture.ps1" $repository | Out-Host
$state = Join-Path $Evidence 'steering-state'
$scratch = Join-Path $Evidence 'steering-worktrees'
$pipe = 'HarnessSteering.' + [guid]::NewGuid().ToString('N')
$server = Start-Process $dotnet -ArgumentList @(
    ('"' + $coordinator + '"'), 'serve-csv', ('"' + $state + '"'), $pipe,
    ('"' + $repository + '"'), ('"' + $scratch + '"')
) -PassThru -WindowStyle Hidden
function Send([string] $Command, [guid] $Id = [guid]::NewGuid()) {
    $raw = & $dotnet $coordinator send $pipe $Id $Command
    if ($LASTEXITCODE) { throw "Client exited with $LASTEXITCODE." }
    $raw | ConvertFrom-Json
}
function Wait-Snapshot([scriptblock] $Predicate) {
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    do {
        $snapshot = Send '/status'
        if (& $Predicate $snapshot.Run.Events) { return $snapshot }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Timed out waiting for the steering checkpoint.'
}
try {
    $parallel = Wait-Snapshot { param($events) @($events.Text -match '^integrated export ').Count -eq 1 }
    if (@($parallel.Run.Events.Text -match '^started import ').Count -ne 1 -or
        @($parallel.Run.Events.Text -match '^model import ').Count -ne 0) {
        throw 'Exporter did not progress while the importer waited.'
    }
    $id = [guid]::NewGuid()
    $message = '/steer task:import Keep the column order.'
    $ack = Send $message $id
    $replay = Send $message $id
    if ($ack.Run.Events[-1].MessageId -ne $id -or $ack.Run.Events[-1].Target -ne 'task:import' -or
        $replay.Run.Events[-1].Number -ne $ack.Run.Events[-1].Number) {
        throw 'Missing durable acknowledgement or idempotent receipt.'
    }
    $done = Wait-Snapshot { param($events) $events.Text -contains 'completed' }
    $recorded = @($done.Run.Events | Where-Object { $_.Kind -eq 'Direction recorded' -and $_.MessageId -eq $id })
    $delivered = @($done.Run.Events | Where-Object { $_.Kind -eq 'Direction delivered' -and $_.MessageId -eq $id })
    $turn = @($done.Run.Events | Where-Object { $_.Text -match '^model import fixture-import shared ' })
    if ($recorded.Count -ne 1 -or $delivered.Count -ne 1 -or $turn.Count -ne 1 -or
        $delivered[0].Target -ne 'task:import' -or $delivered[0].RequestId -ne ($turn[0].Text -split ' ')[-1] -or
        $delivered[0].Number -le $recorded[0].Number -or $done.Run.Id -ne $parallel.Run.Id) {
        throw 'Direction was not delivered to the selected model turn exactly once.'
    }
    $usage = (Send '/usage').Usage
    $again = (Send '/usage').Usage
    if ($usage.Attempts -ne 5 -or $usage.Operations -ne 5 -or $usage.Retries -ne 0 -or
        $usage.Input -ne 10 -or $usage.Output -ne 4 -or $usage.UnknownUsage -ne 3 -or
        $usage.Unresolved -ne 0 -or $usage.Sources[0] -ne 'synthetic fixture' -or
        ($usage | ConvertTo-Json -Compress) -ne ($again | ConvertTo-Json -Compress)) {
        throw 'Offline usage failed to reconcile model attempts.'
    }
    Write-Output 'PASS offline usage reports fixture tokens and missing usage without new model turns'
    Write-Output "PASS durable steering for $id on $($delivered[0].RequestId) while exporter progressed"
} finally {
    if (!$server.HasExited) { Stop-Process -Id $server.Id }
}
