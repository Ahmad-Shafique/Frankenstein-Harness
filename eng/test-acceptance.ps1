param([Parameter(Mandatory)][string] $Evidence)
$ErrorActionPreference = 'Stop'
$feature = Join-Path $PSScriptRoot '../tests/Acceptance/commands.feature'
$repo = Join-Path $Evidence 'acceptance-project'
& "$PSScriptRoot/new-csv-fixture.ps1" $repo | Out-Host
$state = Join-Path $Evidence 'acceptance-state'
$coordinator = (Resolve-Path "$PSScriptRoot/../src/Coordinator/bin/Debug/net9.0/Coordinator.dll").ProviderPath
$dotnet = (Get-Command dotnet).Source
$pipe = 'HarnessAcceptance.' + [guid]::NewGuid().ToString('N')
$server = Start-Process $dotnet -ArgumentList @('"' + $coordinator + '"','serve','"' + $state + '"',$pipe,'--steering-test') -PassThru -WindowStyle Hidden

function Invoke-Client([string[]] $ClientArguments) {
    $response = & $dotnet $coordinator @ClientArguments
    if ($LASTEXITCODE) { throw "Command client failed with $LASTEXITCODE." }
    $response | ConvertFrom-Json
}
function Send([string] $Command, [guid] $Id = [guid]::NewGuid()) {
    Invoke-Client @('send', $pipe, $Id.ToString(), $Command)
}
function Wait-Status([scriptblock] $Test) {
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    do {
        $reply = Send '/status'
        if (& $Test $reply) { return $reply }
        if ($reply.Message -eq 'Rejected') { throw ($reply.Run.Events[-1].Text) }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Timed out waiting for command acceptance checkpoint.'
}

try {
    $scenario = $null
    $steps = 0
    foreach ($line in Get-Content -LiteralPath $feature) {
        $line = $line.Trim()
        if (!$line -or $line.StartsWith('#') -or $line.StartsWith('Feature:')) { continue }
        if ($line.StartsWith('Scenario:')) {
            if ($scenario) { throw 'Expected one scenario in the commands feature.' }
            $scenario = $line.Substring(9).Trim()
            continue
        }
        if (!$scenario -or $line -notmatch '^(Given|When|Then|And|But) (.+)$') { throw "Unsupported feature line: $line" }
        $step = $Matches[2]
        switch -CaseSensitive ($step) {
            'a selected CSV project is waiting for planner repair' {
                $selection = Invoke-Client @('select-project', $pipe, [guid]::NewGuid().ToString(), $repo, 'HEAD')
                if (!$selection.Project) { throw 'Project selection failed.' }
                $launch = Send '/run-csv'
                $runId = $launch.Run.Id
                $null = Wait-Status { param($reply) $reply.Run.Events.Text -contains 'plan-invalid 1' }
            }
            'I revise the goal and replay the same command' {
                $goal = 'Verify the CSV round trip with quoted fields'
                $revisionId = [guid]::NewGuid()
                $revision = Send "/goal $goal" $revisionId
                $replay = Send "/goal $goal" $revisionId
                if ($revision.Message -ne 'Goal revised.' -or $revision.Run.Id -ne $runId -or
                    $revision.Run.Events[-1].Number -ne $replay.Run.Events[-1].Number) {
                    throw 'Goal revision was not idempotent.'
                }
            }
            'I set the worker limit to 20' {
                if ((Send '/workers 20').Workers.Limit -ne 20) { throw 'Worker limit change failed.' }
            }
            'I switch the planner at its next turn' {
                $queued = Send '/model planner fixture-repair/shared'
                if ($queued.Run.Events[-1].Kind -ne 'Model switch queued') { throw 'Planner switch was not queued.' }
                $null = Send 'Preserve quoted fields.'
                $null = Wait-Status { param($reply) $reply.Run.Events.Text -contains 'write draft schema' }
                $null = Send '/steer task:import Keep the column order.'
                $null = Wait-Status { param($reply) $reply.Message -eq 'Completed' }
            }
            'I reconnect using a fresh command client' {
                $reconnected = Send '/status'
                if ($reconnected.Run.Id -ne $runId -or $reconnected.Workers.Limit -ne 20 -or
                    $reconnected.Message -ne 'Completed') { throw 'Fresh client did not reconnect to the same run.' }
            }
            'the same run has two goal revisions and one applied switch' {
                $goals = @($reconnected.Run.Events | Where-Object Kind -eq 'Goal')
                $switches = @($reconnected.Run.Events | Where-Object Kind -eq 'Model switch applied')
                if ($goals.Count -ne 2 -or $goals[1].Text -ne $goal -or $switches.Count -ne 1 -or
                    $switches[0].Target -ne 'planner' -or (Send '/goal').Message -ne $goal) {
                    throw 'Unexpected durable goals or switches.'
                }
            }
            'offline usage, status, and help leave provider activity unchanged' {
                $before = (Send '/usage').Usage.Attempts
                $null = Send '/status'
                $null = Send '/help'
                $after = (Send '/usage').Usage.Attempts
                if ($before -lt 1 -or $after -ne $before) { throw 'Read commands changed provider usage.' }
            }
            default { throw "Undefined acceptance step: $step" }
        }
        $steps++
        Write-Output "PASS $line"
    }
    if (!$scenario -or $steps -ne 7) { throw 'The commands scenario is incomplete.' }
    Write-Output "PASS scenario $scenario for $runId"
} finally {
    if (!$server.HasExited) { Stop-Process -Id $server.Id }
}
