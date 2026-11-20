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
$null = New-Item -ItemType Directory -Force -Path $Directory
$project = Join-Path $Directory 'project fixture'
& "$PSScriptRoot/new-csv-fixture.ps1" $project | Out-Host
$baseRevision = git -C $project rev-parse HEAD
$fixtureFile = Join-Path $project 'people.csv'
Add-Content -LiteralPath $fixtureFile '9,Local edit'
$localHash = (Get-FileHash -LiteralPath $fixtureFile).Hash
function Select-Project([string] $Revision, [guid] $Id) {
    $raw = & $dotnet $coordinator select-project $pipeName $Id $project $Revision
    if ($LASTEXITCODE) { throw 'Project client failed.' }
    $raw | ConvertFrom-Json
}
$server = Start-Coordinator
try {
    $id = [guid]::NewGuid()
    $selectionId = [guid]::NewGuid()
    $invalid = Select-Project '--help' ([guid]::NewGuid())
    if ($null -ne $invalid.Project) { throw 'Invalid revision was accepted.' }
    $projectChoice = Select-Project $baseRevision $selectionId
    $projectReplay = Select-Project 'invalid' $selectionId
    if ($projectChoice.Project.BaseCommit -ne $baseRevision -or !$projectChoice.Project.HasLocalEdits -or
        $projectChoice.Project.Root -ne (Resolve-Path -LiteralPath $project).ProviderPath -or
        $projectReplay.Project.BaseCommit -ne $baseRevision) { throw 'Project selection failed.' }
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
    if ($first.Run.Project.BaseCommit -ne $baseRevision -or $recovered.Project.BaseCommit -ne $baseRevision -or
        $recovered.Run.Project.BaseCommit -ne $baseRevision -or $recovered.Workers.Limit -ne 2 -or
        (Get-FileHash -LiteralPath $fixtureFile).Hash -ne $localHash -or (git -C $project rev-parse HEAD) -ne $baseRevision) {
        throw 'Project, run snapshot, or local edit was not preserved.'
    }
    Write-Output 'PASS selected Git base, dirty checkout preservation, and durable project and worker status'
    Write-Output "PASS reconnect, command replay, and coordinator restart for $($first.Run.Id)"
} finally {
    if (!$server.HasExited) { Stop-Process -Id $server.Id }
}
