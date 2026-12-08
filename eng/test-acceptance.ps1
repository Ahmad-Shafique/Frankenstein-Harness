param([Parameter(Mandatory)][string] $Evidence)
$ErrorActionPreference = 'Stop'
$feature = Join-Path $PSScriptRoot '../tests/Acceptance/commands.feature'
$repo = Join-Path $Evidence 'acceptance-project'
& "$PSScriptRoot/new-csv-fixture.ps1" $repo | Out-Host
$coordinator = (Resolve-Path "$PSScriptRoot/../src/Coordinator/bin/Debug/net9.0/Coordinator.dll").ProviderPath
$dotnet = (Get-Command dotnet).Source

# Each scenario runs against its own coordinator and state so journeys can stop and replace workspaces.
$script:session = $null
function Start-CoordinatorSession {
    $state = Join-Path $Evidence ('acceptance-state-' + [guid]::NewGuid().ToString('N'))
    $pipe = 'HarnessAcceptance.' + [guid]::NewGuid().ToString('N')
    $priorFixtureCompare = $env:HARNESS_FIXTURE_COMPARE
    $env:HARNESS_FIXTURE_COMPARE = '1'
    try { $server = Start-Process $dotnet -ArgumentList @('"' + $coordinator + '"','serve','"' + $state + '"',$pipe,'--steering-test') -PassThru -WindowStyle Hidden }
    finally { $env:HARNESS_FIXTURE_COMPARE = $priorFixtureCompare }
    $script:session = @{ Server = $server; Pipe = $pipe; State = $state }
}
function Stop-CoordinatorSession {
    if ($script:session) {
        if (!$script:session.Server.HasExited) {
            Stop-Process -Id $script:session.Server.Id
            $script:session.Server.WaitForExit()
        }
        $script:session = $null
    }
}
function Invoke-Client([string[]] $ClientArguments) {
    $response = & $dotnet $coordinator @ClientArguments
    if ($LASTEXITCODE) { throw "Command client failed with $LASTEXITCODE." }
    $response | ConvertFrom-Json
}
function Send([string] $Command, [guid] $Id = [guid]::NewGuid()) {
    Invoke-Client @('send', $script:session.Pipe, $Id.ToString(), $Command)
}
function Start-M4CoordinatorSession([string] $State) {
    $pipe = 'HarnessAcceptanceM4.' + [guid]::NewGuid().ToString('N')
    $server = Start-Process $dotnet -ArgumentList @('"' + $coordinator + '"','serve','"' + $State + '"',$pipe) -PassThru -WindowStyle Hidden
    $script:session = @{ Server = $server; Pipe = $pipe; State = $State }
}
function Send-M4([guid] $Id, [hashtable] $Request) {
    $message = @{ Id = $Id; Text = ''; M4 = $Request } | ConvertTo-Json -Depth 20 -Compress
    $encoding = [System.Text.UTF8Encoding]::new($false)
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        $pipe = [System.IO.Pipes.NamedPipeClientStream]::new('.', $script:session.Pipe,
            [System.IO.Pipes.PipeDirection]::InOut,
            [System.IO.Pipes.PipeOptions]::Asynchronous -bor [System.IO.Pipes.PipeOptions]::CurrentUserOnly)
        try {
            $pipe.Connect(500)
            $writer = [System.IO.StreamWriter]::new($pipe, $encoding, 1024, $true)
            $writer.AutoFlush = $true
            $reader = [System.IO.StreamReader]::new($pipe, $encoding, $false, 1024, $true)
            $writer.WriteLine($message)
            $line = $reader.ReadLine()
            if (!$line) { throw 'Coordinator closed the typed M4 pipe without a reply.' }
            return $line | ConvertFrom-Json
        } catch {
            if ($attempt -eq 29) { throw }
            Start-Sleep -Milliseconds 100
        } finally {
            if ($reader) { $reader.Dispose() }
            if ($writer) { $writer.Dispose() }
            $pipe.Dispose()
            $reader = $null
            $writer = $null
        }
    }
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
function Snapshot-Bundle([string] $Root) {
    Get-ChildItem -LiteralPath $Root -Recurse -File | Sort-Object FullName | ForEach-Object {
        '{0}:{1}:{2}' -f $_.FullName.Substring($Root.Length), $_.Length, $_.LastWriteTimeUtc.Ticks
    }
}

$expectedSteps = @{
    'Revise and reconnect to a CSV run' = 7
    'Export a stopped run and inspect a portable handoff' = 5
    'Export a completed run and inspect it offline' = 5
    'The doctor reports an unavailable engine while local pipes work' = 4
    'Explain historical staffing and planning decisions after settings change' = 4
    'Compare two configured model routes on the pinned project worktree' = 3
    'Stream and settle a local M4 thread across coordinator restart' = 6
}
try {
    $scenario = $null
    $steps = 0
    $seen = @{}
    $completedRunId = $null
    foreach ($line in Get-Content -LiteralPath $feature) {
        $line = $line.Trim()
        if (!$line -or $line.StartsWith('#') -or $line.StartsWith('Feature:')) { continue }
        if ($line.StartsWith('Scenario:')) {
            if ($scenario) {
                if ($steps -ne $expectedSteps[$scenario]) { throw "Scenario '$scenario' has $steps steps; expected $($expectedSteps[$scenario])." }
            }
            if (!$expectedSteps.ContainsKey($line.Substring(9).Trim())) { throw "Unknown scenario: $($line.Substring(9).Trim())" }
            $scenario = $line.Substring(9).Trim()
            $seen[$scenario] = $true
            $steps = 0
            continue
        }
        if (!$scenario -or $line -notmatch '^(Given|When|Then|And|But) (.+)$') { throw "Unsupported feature line: $line" }
        $step = $Matches[2]
        switch -CaseSensitive ($step) {
            'a selected CSV project is waiting for planner repair' {
                Stop-CoordinatorSession
                Start-CoordinatorSession
                $selection = Invoke-Client @('select-project', $script:session.Pipe, [guid]::NewGuid().ToString(), $repo, 'HEAD')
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
            'I ask the doctor to probe the workspace before planning' {
                $doctor = Send '/doctor'
                if (!$doctor.Readiness) { throw 'The doctor returned no readiness report.' }
                if ($doctor.Readiness.Identity -notlike "*$env:USERNAME@*") { throw 'The doctor omitted the executor identity.' }
                $script:doctorDockerRow = $doctor.Readiness.Probes | Where-Object { $_.Probe -eq 'docker engine query' }
                if (!$script:doctorDockerRow) { throw 'The doctor skipped the engine probe.' }
                if (!$script:doctorDockerRow.Ready -and !$script:doctorDockerRow.Remediation) {
                    throw 'A failed engine probe must name its retry condition.'
                }
            }
            'I see the pipe-backed probe ready while the engine is unavailable' {
                $doctor = Send '/doctor'
                if (!$doctor.Readiness) { throw 'The second doctor call returned no readiness report.' }
                $pipeRow = $doctor.Readiness.Probes | Where-Object { $_.Probe -eq 'disposable pipe round trip' }
                if (!$pipeRow -or !$pipeRow.Ready) { throw 'The local pipe probe must be ready.' }
                if (!$script:doctorDockerRow.Ready -and $doctor.Readiness.BlockedQualification -notlike '*blocked*') {
                    throw 'An unavailable engine must record the blocked qualification.'
                }
            }
            'I cancel the probed run' {
                $cancelled = Send "/cancel $runId"
                if ($cancelled.Message -ne 'Cancelled') { throw 'The probed run did not cancel.' }
                Stop-CoordinatorSession
            }
            'I pause the stopped run' {
                $paused = Send '/pause'
                if ($paused.Message -ne 'Paused') { throw 'The stopped run did not pause.' }
            }
            'I export a handoff of the stopped run and stop the coordinator' {
                $stoppedHandoff = Join-Path $Evidence 'stopped-handoff'
                $exported = Send "/handoff export $stoppedHandoff"
                if ($exported.Message -notlike 'Handoff exported*') { throw 'Handoff export failed.' }
                if ($exported.Run.Id -ne $runId) { throw 'The handoff exported a different run.' }
                $script:stoppedRunId = $runId
                Stop-CoordinatorSession
                $script:movedStopped = Join-Path $Evidence 'moved-stopped-handoff'
                Copy-Item -LiteralPath $stoppedHandoff -Destination $script:movedStopped -Recurse
            }
            'I inspect the moved handoff from a fresh workspace' {
                Start-CoordinatorSession
                $before = Snapshot-Bundle $script:movedStopped
                $inspected = Send "/handoff inspect $script:movedStopped"
                if (!$inspected.Handoff -or !$inspected.Handoff.HashesVerified -or $inspected.Handoff.Damage.Count -ne 0) {
                    throw 'The moved handoff did not verify.'
                }
                if ("$($inspected.Handoff.RunId)" -ne "$runId" -or $inspected.Handoff.Lifecycle -ne 'Paused' -or
                    !$inspected.Handoff.ResumeStep) { throw 'The moved handoff lost the stopped run identity.' }
                $after = Snapshot-Bundle $script:movedStopped
                $beforeText = ($before | Sort-Object) -join "`n"
                $afterText = ($after | Sort-Object) -join "`n"
                if ($beforeText -ne $afterText) {
                    throw 'Inspection wrote inside the bundle.'
                }
                $status = Send '/status'
                if ($status.Run -and "$($status.Run.Id)" -eq "$runId") {
                    throw 'The reader session adopted the exported run.'
                }
            }
            'a tampered copy reports damaged evidence' {
                $tampered = Join-Path $Evidence 'tampered-handoff'
                Copy-Item -LiteralPath $script:movedStopped -Destination $tampered -Recurse
                Add-Content -LiteralPath (Join-Path $tampered 'journal/fixture.json') -Value 'tampered' -NoNewline
                $damaged = Send "/handoff inspect $tampered"
                if (!$damaged.Handoff -or $damaged.Handoff.HashesVerified -or $damaged.Handoff.Damage.Count -lt 1 -or
                    $damaged.Message -notlike '*damaged*') { throw 'A tampered bundle was not reported as damaged.' }
                Stop-CoordinatorSession
            }
            'I export the completed run and inspect it from a fresh workspace without authority over it' {
                $null = Wait-Status { param($reply) $reply.Message -eq 'Completed' }
                $completedHandoff = Join-Path $Evidence 'completed-handoff'
                $exported = Send "/handoff export $completedHandoff"
                if ($exported.Message -notlike 'Handoff exported*') { throw 'Completed handoff export failed.' }
                $completedRunId = $exported.Run.Id
                Stop-CoordinatorSession
                $movedCompleted = Join-Path $Evidence 'moved-completed-handoff'
                Copy-Item -LiteralPath $completedHandoff -Destination $movedCompleted -Recurse
                Start-CoordinatorSession
                $inspected = Send "/handoff inspect $movedCompleted"
                if (!$inspected.Handoff -or !$inspected.Handoff.HashesVerified -or
                    $inspected.Handoff.Lifecycle -ne 'Completed' -or
                    $inspected.Handoff.ResumeStep -notlike '*no resume step*') {
                    throw 'The completed handoff did not read as complete.'
                }
                $fresh = Send '/goal New scope after the handoff.'
                if ($null -ne $fresh.Run -and $fresh.Run.Id -eq $completedRunId) { throw 'The handoff leaked authority into the reader session.' }
                Stop-CoordinatorSession
            }
            'I set a delivery target, manual worker limit, and planning instructions' {
                $null = Send '/deadline 2027-07-15'
                $null = Send '/workers 5'
                $null = Send '/planning instructions Keep CSV quoting strict.'
                $initialExplain = Send '/explain'
                if (!$initialExplain.Explanations -or $initialExplain.Explanations.Count -lt 3) {
                    throw 'Expected at least 3 recorded decisions.'
                }
                $origStaff = $initialExplain.Explanations | Where-Object Kind -eq 'staffing' | Select-Object -Last 1
                $script:originalStaffingSeq = $origStaff.Sequence
                $script:originalStaffingDeadline = $origStaff.DeadlineDisplay
                $script:originalSkillSeq = ($initialExplain.Explanations | Where-Object Kind -eq 'skill-plan' | Select-Object -Last 1).Sequence
            }
            'I change those settings and restart the coordinator' {
                $null = Send '/deadline none'
                $null = Send '/workers auto'
                $null = Send '/planning instructions Completely different later instructions.'
                $savedState = $script:session.State
                Stop-CoordinatorSession
                $pipe = 'HarnessAcceptance.' + [guid]::NewGuid().ToString('N')
                $priorFixtureCompare = $env:HARNESS_FIXTURE_COMPARE
                $env:HARNESS_FIXTURE_COMPARE = '1'
                try { $server = Start-Process $dotnet -ArgumentList @('"' + $coordinator + '"','serve','"' + $savedState + '"',$pipe,'--steering-test') -PassThru -WindowStyle Hidden }
                finally { $env:HARNESS_FIXTURE_COMPARE = $priorFixtureCompare }
                $script:session = @{ Server = $server; Pipe = $pipe; State = $savedState }
                $null = Wait-Status { param($reply) $reply.Run.Id -eq $runId }
            }
            '/explain still cites the original decision inputs for the earlier turns' {
                $staffingExplain = Send "/explain $script:originalStaffingSeq"
                $skillExplain = Send "/explain $script:originalSkillSeq"
                if (!$staffingExplain.Explanations -or $staffingExplain.Explanations[0].DeadlineDisplay -ne $script:originalStaffingDeadline -or
                    $staffingExplain.Explanations[0].DeadlineDisplay -eq 'unknown' -or
                    $staffingExplain.Explanations[0].OverrideDisplay -notlike '*limit 5*') {
                    throw 'Original staffing explanation did not preserve deadline and manual override across restart.'
                }
                if (!$skillExplain.Explanations -or $skillExplain.Explanations[0].PolicyOrSkillDisplay -notlike '*Keep CSV quoting strict.*') {
                    throw 'Original planning explanation did not preserve original instructions across restart.'
                }
                $null = Send "/cancel $runId"
                Stop-CoordinatorSession
            }
            'I run /compare across two configured routes within a shared token cap' {
                $script:compareReply = Send '/compare-fixture fixture-planner/shared fixture-repair/shared 2 2500'
                if (!$script:compareReply.Comparison -or $script:compareReply.Comparison.Trials.Count -ne 4 -or
                    !$script:compareReply.Message.StartsWith('SIMULATED')) {
                    throw "Expected 4 comparison trials across 2 routes; got: $($script:compareReply.Message)"
                }
            }
            'the comparison report records separate trials, failure denominators, and unknown pricing' {
                $comparisonInspection = Send '/compare'
                $report = $comparisonInspection.Comparison
                if (!$report -or !$report.BudgetCapRespected -or $report.Summaries.Count -ne 2 -or
                    $report.Summaries[0].SampleSize -ne 2 -or $report.Summaries[1].FailedCount -ne 1 -or
                    !$report.Summaries[0].HasUnknownPrices -or !$comparisonInspection.Message.StartsWith('SIMULATED')) {
                    throw 'Comparison report did not record expected sample size, failure denominator, or unknown pricing.'
                }
                $null = Send "/cancel $runId"
                Stop-CoordinatorSession
            }
            'a clean local M4 coordinator is running' {
                Stop-CoordinatorSession
                $script:m4State = Join-Path $Evidence ('acceptance-m4-state-' + [guid]::NewGuid().ToString('N'))
                Start-M4CoordinatorSession $script:m4State
            }
            'I create and send a local M4 turn' {
                $created = Send-M4 ([guid]::NewGuid()) @{ Operation = 'thread.create' }
                if (!$created.M4.Success -or !$created.M4.Snapshot.ThreadKey) { throw 'Local M4 thread creation failed.' }
                $script:m4Key = $created.M4.Snapshot.ThreadKey
                $script:m4Prompt = 'Verify the local streamed review loop.'
                $script:m4Submission = Send-M4 ([guid]::NewGuid()) @{
                    Operation = 'turn.send'; ThreadKey = $script:m4Key; Prompt = $script:m4Prompt
                }
                if (!$script:m4Submission.M4.Success -or !$script:m4Submission.M4.Submission.NativeTurnId) {
                    throw 'Local M4 send did not return its durable turn identity.'
                }
                $script:m4TurnId = $script:m4Submission.M4.Submission.NativeTurnId
                $script:m4Cursor = [long]$script:m4Submission.M4.Submission.StartCursor
            }
            'I poll its ordered streamed transcript' {
                $script:m4Events = [System.Collections.Generic.List[object]]::new()
                $cursor = $script:m4Cursor
                $deadline = [DateTime]::UtcNow.AddSeconds(20)
                $done = $false
                while ([DateTime]::UtcNow -lt $deadline -and !$done) {
                    $reply = Send-M4 ([guid]::NewGuid()) @{
                        Operation = 'turn.poll'; ThreadKey = $script:m4Key; NativeTurnId = $script:m4TurnId
                        AfterSequence = $cursor; PageSize = 2
                    }
                    if (!$reply.M4.Success -or !$reply.M4.Poll) { throw "Local M4 poll failed: $($reply.M4.ReasonCode)" }
                    $page = $reply.M4.Poll
                    if ($page.NextCursor -lt $cursor) { throw 'Local M4 replay cursor moved backwards.' }
                    foreach ($event in @($page.Events)) { $script:m4Events.Add($event) }
                    $cursor = [long]$page.NextCursor
                    $done = $page.Done
                    if (!$done -and !$page.Events.Count) { Start-Sleep -Milliseconds 50 }
                }
                if (!$done) { throw 'Local M4 turn did not reach a terminal event.' }
                $script:m4Completion = @($script:m4Events | Where-Object EventKind -eq 'root_completed' | Select-Object -Last 1)
                $chunks = @($script:m4Events | Where-Object EventKind -eq 'turn_delta')
                $sequences = @($script:m4Events | ForEach-Object { [long]$_.Sequence })
                if ($chunks.Count -ne 3 -or $script:m4Completion.Count -ne 1 -or
                    $sequences.Count -lt 5 -or ($sequences | Sort-Object -Unique).Count -ne $sequences.Count) {
                    throw 'Local M4 transcript did not contain three unique ordered deltas and one root completion.'
                }
            }
            'I settle the displayed local completion' {
                $script:m4CompletionId = $script:m4Completion[0].CompletionId
                $script:m4Settlement = Send-M4 ([guid]::NewGuid()) @{
                    Operation = 'review.settle'; ThreadKey = $script:m4Key; CompletionId = $script:m4CompletionId
                }
                if (!$script:m4Settlement.M4.Success -or
                    $script:m4Settlement.M4.Projection.ReviewedCompletionId -ne $script:m4CompletionId) {
                    throw 'Local M4 settlement did not acknowledge the displayed completion.'
                }
            }
            'I restart and reload the local M4 coordinator' {
                Stop-CoordinatorSession
                Start-M4CoordinatorSession $script:m4State
                $script:m4ReloadList = Send-M4 ([guid]::NewGuid()) @{ Operation = 'thread.list' }
                $script:m4ReloadThread = Send-M4 ([guid]::NewGuid()) @{
                    Operation = 'thread.get'; ThreadKey = $script:m4Key
                }
            }
            'the same local M4 thread reloads as settled' {
                $row = @($script:m4ReloadList.M4.Sidebar.Settled | Where-Object {
                    $_.ThreadKey.EnvironmentId -eq $script:m4Key.EnvironmentId -and
                    $_.ThreadKey.LocalThreadId -eq $script:m4Key.LocalThreadId
                })
                $saved = $script:m4ReloadThread.M4.Snapshot
                if ($row.Count -ne 1 -or !$saved -or
                    $saved.Projection.ReviewedCompletionId -ne $script:m4CompletionId -or
                    @($saved.Events | Where-Object EventKind -eq 'turn_delta').Count -ne 3 -or
                    $saved.LatestCompletion.CompletionId -ne $script:m4CompletionId) {
                    throw 'Coordinator restart lost the settled M4 thread or its streamed transcript.'
                }
                Stop-CoordinatorSession
            }
            default { throw "Undefined acceptance step: $step" }
        }
        $steps++
        Write-Output "PASS $line"
    }
    if ($scenario) {
        if ($steps -ne $expectedSteps[$scenario]) { throw "Scenario '$scenario' has $steps steps; expected $($expectedSteps[$scenario])." }
    }
    if ($seen.Count -ne $expectedSteps.Count) { throw "Expected $($expectedSteps.Count) scenarios; found $($seen.Count)." }
    Write-Output "PASS $($seen.Count) scenarios; stopped run $script:stoppedRunId; completed run $completedRunId"
} finally {
    Stop-CoordinatorSession
}
