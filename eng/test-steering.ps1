param([Parameter(Mandatory)][string] $Evidence, [ValidateSet("none","before","after","ref-before","ref-after","ref-diverged","format-before","format-after","export-before","export-after","import-before","import-after","import-first","pause","cancel","approve","deny","cancel-child","crash-child","budget","workers")][string] $Recovery = "none")
$ErrorActionPreference = 'Stop'
$coordinator = (Resolve-Path "$PSScriptRoot/../src/Coordinator/bin/Debug/net9.0/Coordinator.dll").ProviderPath
$dotnet = (Get-Command dotnet).Source
$repository = Join-Path $Evidence "steering-project-$Recovery"
& "$PSScriptRoot/new-csv-fixture.ps1" $repository | Out-Host
$state = Join-Path $Evidence "steering-state-$Recovery"
$scratch = Join-Path $Evidence "steering-worktrees-$Recovery"
$pipe = 'HarnessSteering.' + [guid]::NewGuid().ToString('N')
function Start-Coordinator([string] $Hold) {
    $arguments = @(
        ('"' + $coordinator + '"'), 'serve-csv', ('"' + $state + '"'), $pipe,
        ('"' + $repository + '"'), ('"' + $scratch + '"')
    )
    if ($Hold) { $arguments += $Hold }
    $arguments += '--steering-test'
    $logPrefix = Join-Path $Evidence ("coordinator-$Recovery-" + [guid]::NewGuid().ToString('N'))
    Start-Process $dotnet -ArgumentList $arguments -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput "$logPrefix.stdout.log" -RedirectStandardError "$logPrefix.stderr.log"
}
$hold = switch ($Recovery) {
    'after' { '--hold-after-draft' }
    'approve' { '--approve-draft' }
    'deny' { '--approve-draft' }
    'crash-child' { '--hold-child-process' }
    'cancel-child' { '--hold-child-process' }
    'budget' { '--budget-fixture' }
    'workers' { '--worker-limit-fixture' }
    'export-before' { '--hold-before-export-ref' }
    'export-after' { '--hold-after-export-ref' }
    'import-before' { '--hold-before-import-ref' }
    'import-first' { '--hold-import-first' }
    'import-after' { '--hold-after-import-ref' }
    'format-before' { '--hold-before-format-ref' }
    'format-after' { '--hold-after-format-ref' }
    'ref-before' { '--hold-before-ref' }
    'ref-after' { '--hold-after-ref' }
    'ref-diverged' { '--hold-before-ref' }
}
$server = Start-Coordinator $hold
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
    $planning = Wait-Snapshot { param($events) $events.Text -contains 'plan-invalid 1' }
    $catalog = (Send '/models').Message
    if (($catalog -split '\r?\n').Count -ne 8) { throw 'Incomplete shared catalog.' }
    foreach ($target in 'planner','reviewer','task:format','task:export','task:import') {
        if ((Send "/models $target").Message -ne $catalog) { throw "Catalog differs for $target." }
    }
    $plannerSwitch = Send '/model planner fixture-repair/shared'
    $formatSwitch = Send '/model task:format fixture-format/shared'
    if ($plannerSwitch.Run.Events[-1].Kind -ne 'Model switch queued' -or
        $formatSwitch.Run.Events[-1].Kind -ne 'Model switch queued' -or
        @($formatSwitch.Run.Events.Text -match '^started ').Count -ne 0) {
        throw 'Planner and worker changes were not queued before repair and dispatch.'
    }
    $reviewSwitch = Send '/model reviewer fixture-review-alt/shared'
    if ($reviewSwitch.Run.Events[-1].Kind -ne 'Model switch queued') { throw 'Reviewer binding was not queued.' }
    if ($Recovery -eq 'workers') {
        foreach ($value in '0','21','1.5') {
            if ((Send "/workers $value").Message -notmatch 'integer from 1 through 20') {
                throw "Invalid worker limit accepted: $value"
            }
        }
        if ((Send '/workers 1').Workers.Limit -ne 1) { throw 'Initial worker limit was not stored.' }
    }
    $plannerDirection = Send 'Preserve quoted fields.'
    if ($Recovery -eq 'budget') {
        $blocked = Wait-Snapshot { param($events) $events.Text -contains 'budget exhausted' }
        $budget = (Send '/budget').Budget
        $usage = (Send '/usage').Usage
        $accepted = git -C $repository rev-parse refs/heads/harness/csv-fixture
        $acceptedBeforeBlock = @($blocked.Run.Events.Text -match '^integrated ')[-1] -replace '^integrated \S+ ', ''
        if (@($blocked.Run.Events.Text -match '^started (export|import) ').Count -ne 2 -or
            @($blocked.Run.Events.Text -match '^model (export|import) ').Count -ne 1 -or
            $budget.Limit -ne 37 -or $budget.Remaining -ge 10 -or $usage.Attempts -ne 4 -or
            $accepted -ne $acceptedBeforeBlock -or @(git -C $repository worktree list).Count -ne 1) {
            throw 'Budget stop did not preserve capacity, accepted Git state, or worker isolation.'
        }
        Write-Output "PASS two worker slots competed, four turns ran, budget settled $($budget.Settled) reserved $($budget.Reserved)"
        return
    }
    if ($Recovery -eq 'workers') {
        $limited = Wait-Snapshot {
            param($events)
            $events.Text -contains 'write draft schema' -and @($events.Text -match '^started export ').Count -eq 1
        }
        if ((Send '/workers').Workers.Active -ne 0) {
            throw 'Workers waiting for user input held active slots.'
        }
        $raiseId = [guid]::NewGuid()
        $raised = Send '/workers 20' $raiseId
        $replay = Send '/workers 20' $raiseId
        if ($raised.Workers.Limit -ne 20 -or $replay.Run.Events[-1].Number -ne $raised.Run.Events[-1].Number) {
            throw 'Worker limit update did not return an idempotent receipt.'
        }
        $null = Wait-Snapshot { param($events) @($events.Text -match '^started export ').Count -eq 1 }
        $draining = Send '/workers 1'
        if ($draining.Workers.Active -ne 0 -or $draining.Workers.Draining) {
            throw 'Waiting workers retained slots after the limit changed.'
        }
        $null = Send '/steer task:export Continue.'
    }
    if ($Recovery -in 'format-before','format-after') {
        $afterFormat = $Recovery -eq 'format-after'
        $paused = Wait-Snapshot {
            param($events)
            @($events | Where-Object Kind -eq 'Format integration intent').Count -eq 1 -and
                (!$afterFormat -or $events.Text -contains 'format ref updated')
        }
        $formatCandidate = ($paused.Run.Events | Where-Object Kind -eq 'Format integration intent').Text
        $source = git -C $repository rev-parse HEAD
        $branch = 'refs/heads/harness/csv-fixture'
        $expected = if ($afterFormat) { $formatCandidate } else { $source }
        if ((git -C $repository rev-parse $branch) -ne $expected -or
            @($paused.Run.Events | Where-Object Kind -eq 'Format integration published').Count -ne 0 -or
            @($paused.Run.Events.Text -match '^started (export|import) ').Count -ne 0) {
            throw 'Unexpected ref or worker state at the format interruption.'
        }
        Stop-Process -Id $server.Id
        $server.WaitForExit()
        $server = Start-Coordinator
    }
    if ($Recovery -eq 'import-first') {
        $ready = Wait-Snapshot {
            param($events)
            $events.Text -contains 'write draft schema' -and
                @($events | Where-Object { $_.Kind -eq 'Worker candidate ready' -and $_.Target -eq 'export' }).Count -eq 1
        }
        $export = ($ready.Run.Events | Where-Object { $_.Kind -eq 'Worker candidate ready' -and $_.Target -eq 'export' }).Text
        $null = Send '/steer task:import Keep the column order.'
        $held = Wait-Snapshot { param($events) $events.Text -contains 'import ref updated' }
        $import = ($held.Run.Events | Where-Object { $_.Kind -eq 'Task integration intent' -and $_.Target -eq 'import' }).Text
        $ref = 'refs/heads/harness/csv-fixture'
        $head = git -C $repository rev-parse HEAD
        if ((git -C $repository rev-parse $ref) -ne $import -or
            @($held.Run.Events.Text -match '^integrated export ').Count -ne 0) {
            throw 'Importer did not publish before the completed exporter.'
        }

        Stop-Process -Id $server.Id
        $server.WaitForExit()
        $exportTree = (@($held.Run.Events.Text -match '^started export ')[0] -split ' ', 4)[3]
        $pin = 'refs/harness/candidates/' + ([guid] $held.Run.Id).ToString('N') + '/export'
        if ((git -C $repository rev-parse --verify $pin) -ne $export -or
            (git -C $exportTree rev-parse HEAD) -ne $export) {
            throw 'The journalled exporter was not pinned before worktree removal.'
        }
        git -C $repository worktree remove -- $exportTree
        if ($LASTEXITCODE -ne 0 -or (Test-Path -LiteralPath $exportTree)) { throw 'Exporter worktree removal failed.' }
        git -C $repository prune --expire now
        if ($LASTEXITCODE -ne 0) { throw 'Fixture prune failed.' }
        git -C $repository cat-file -e "$export^{commit}"
        if ($LASTEXITCODE -ne 0) { throw 'The pinned exporter did not survive pruning.' }
        $server = Start-Coordinator
        $done = Wait-Snapshot { param($events) $events.Text -contains 'completed' }
        git -C $repository merge-base --is-ancestor $export $ref
        $exportRetained = $LASTEXITCODE -eq 0
        git -C $repository merge-base --is-ancestor $import $ref
        $importRetained = $LASTEXITCODE -eq 0
        if (!$exportRetained -or !$importRetained -or $done.Run.Id -ne $held.Run.Id -or
            @($done.Run.Events.Text -eq "recovered worker candidate export $export").Count -ne 1 -or
            @($done.Run.Events.Text -eq "recovered import $import observed").Count -ne 1 -or
            @($done.Run.Events.Text -match '^model export ').Count -ne 1 -or
            @($done.Run.Events.Text -match '^model import ').Count -ne 1 -or
            @($done.Run.Events | Where-Object { $_.Kind -eq 'Tool settled' -and $_.Target -eq 'task:export' }).Count -ne 1 -or
            @($done.Run.Events | Where-Object { $_.Kind -eq 'Tool settled' -and $_.Target -eq 'task:import' }).Count -ne 2 -or
            @(git -C $repository for-each-ref refs/harness/candidates/).Count -ne 0 -or
            @(git -C $repository worktree list).Count -ne 1 -or (git -C $repository rev-parse HEAD) -ne $head) {
            throw 'Import-first recovery lost or repeated an original worker effect.'
        }
        Write-Output "PASS import-first recovery retained exporter $export and importer $import after pruning without replay"
        return
    }
    $taskBoundary = if ($Recovery -match '^(export|import)-(before|after)$') { $Matches[1] }
    $afterTask = $Recovery -like '*-after'
    function Restart-TaskPublication {
        $paused = Wait-Snapshot {
            param($events)
            @($events | Where-Object { $_.Kind -eq 'Task integration intent' -and $_.Target -eq $taskBoundary }).Count -eq 1 -and
                (!$afterTask -or $events.Text -contains "$taskBoundary ref updated") -and
                ($taskBoundary -ne 'export' -or $events.Text -contains 'write draft schema')
        }
        $candidate = ($paused.Run.Events | Where-Object {
            $_.Kind -eq 'Task integration intent' -and $_.Target -eq $taskBoundary
        }).Text
        $branch = 'refs/heads/harness/csv-fixture'
        $prior = @($paused.Run.Events.Text -match '^integrated (format|export) ')[-1] -replace '^integrated \S+ ', ''
        $expected = if ($afterTask) { $candidate } else { $prior }
        if ((git -C $repository rev-parse $branch) -ne $expected -or
            @($paused.Run.Events | Where-Object { $_.Kind -eq 'Task integration published' -and $_.Target -eq $taskBoundary }).Count -ne 0) {
            throw "Unexpected ref or journal at $Recovery."
        }
        Stop-Process -Id $server.Id
        $server.WaitForExit()
        $candidate
    }
    if ($taskBoundary -eq 'export') {
        $taskCandidate = Restart-TaskPublication
        $server = Start-Coordinator
    }
    $parallel = Wait-Snapshot { param($events) @($events.Text -match '^integrated export ').Count -eq 1 -and ($events.Text -contains 'write draft schema') }
    if (@($parallel.Run.Events.Text -match '^started import ').Count -ne 1 -or
        @($parallel.Run.Events.Text -match '^model import ').Count -ne 0) {
        throw 'Exporter did not progress while the importer waited.'
    }
    $intent = @($parallel.Run.Events | Where-Object {
        $_.Kind -eq 'Tool intent' -and $_.Target -eq 'task:import' -and $_.Text -eq 'write draft schema'
    })
    if ($intent.Count -ne 1 -or @($parallel.Run.Events | Where-Object {
        $_.Kind -eq 'Tool settled' -and $_.ActionId -eq $intent[0].ActionId
    }).Count -ne 0) { throw 'Expected an in-flight draft write.' }
    $models = Send '/models'
    if ($models.Message -notmatch 'fixture-successor/shared') { throw 'Successor missing from catalog.' }
    $invalid = Send '/model task:import absent/shared'
    if ($invalid.Message -notmatch 'unavailable') { throw 'An unavailable model was accepted.' }
    $switchId = [guid]::NewGuid()
    $switch = Send '/model task:import fixture-successor/shared' $switchId
    $switchReplay = Send '/model task:import fixture-successor/shared' $switchId
    if ($switch.Run.Events[-1].Kind -ne 'Model switch queued' -or
        $switchReplay.Run.Events[-1].Number -ne $switch.Run.Events[-1].Number) {
        throw 'Switch did not return a durable idempotent receipt.'
    }
    if ($Recovery -in 'pause','cancel') {
        $pauseId = [guid]::NewGuid()
        $pause = Send '/pause' $pauseId
        $pauseReplay = Send '/pause' $pauseId
        if ($pause.Message -ne 'Paused' -or $pause.Run.Events[-1].Number -ne $pauseReplay.Run.Events[-1].Number) {
            throw 'Pause acknowledgement was not durable and idempotent.'
        }
    }
    if ($Recovery -eq 'before') {
        Stop-Process -Id $server.Id
        $server.WaitForExit()
        $server = Start-Coordinator
    }
    if ($Recovery -eq 'workers') {
        $deadline = [DateTime]::UtcNow.AddSeconds(5)
        do {
            $drained = (Send '/workers').Workers
            if (!$drained.Draining) { break }
            Start-Sleep -Milliseconds 100
        } while ([DateTime]::UtcNow -lt $deadline)
        if ($drained.Active -ne 0 -or $drained.Draining) { throw 'Waiting worker retained a slot after export integrated.' }
        Stop-Process -Id $server.Id
        $server.WaitForExit()
        $server = Start-Coordinator
        if ((Send '/workers').Workers.Limit -ne 1) { throw 'Worker limit did not survive restart.' }
        Write-Output 'PASS waiting workers released slots, and the changed limit survived restart'
    }
    $id = [guid]::NewGuid()
    $message = '/steer task:import Keep the column order.'
    $ack = Send $message $id
    $replay = Send $message $id
    if ($ack.Run.Events[-1].MessageId -ne $id -or $ack.Run.Events[-1].Target -ne 'task:import' -or
        $replay.Run.Events[-1].Number -ne $ack.Run.Events[-1].Number) {
        throw 'Missing durable acknowledgement or idempotent receipt.'
    }
    if ($Recovery -in 'cancel-child','crash-child') {
        $running = Wait-Snapshot { param($events) @($events.Text -match '^process tree [0-9]+ [0-9]+$').Count -eq 1 }
        $pids = (@($running.Run.Events.Text -match '^process tree ')[0] -split ' ')[2..3]
        $processes = @(Get-Process -Id ([int[]] $pids) -ErrorAction Stop)
        $branch = 'refs/heads/harness/csv-fixture'
        $prior = git -C $repository rev-parse $branch
        if ($Recovery -eq 'crash-child') {
            try {
                Stop-Process -Id $server.Id
                $server.WaitForExit()
                foreach ($process in $processes) {
                    if (!$process.WaitForExit(3000)) { throw "Process $($process.Id) survived coordinator termination." }
                }
            } finally {
                foreach ($process in $processes) {
                    if (!$process.HasExited) { $process.Kill() }
                }
            }
            if ((git -C $repository rev-parse $branch) -ne $prior) { throw 'Crash changed the accepted ref.' }
            $server = Start-Coordinator
            $done = Wait-Snapshot { param($events) $events.Text -contains 'completed' }
            if ($done.Run.Id -ne $running.Run.Id -or
                @($done.Run.Events | Where-Object { $_.Kind -eq 'Tool settled' -and $_.ActionId -eq $intent[0].ActionId }).Count -ne 1 -or
                @(git -C $repository worktree list).Count -ne 1) {
                throw 'Restart failed to settle the original action and clean its worktree.'
            }
            Write-Output "PASS coordinator termination ended active process tree $($pids -join ' ') and restart recovered the run"
            return
        }
        $cancel = Send "/cancel $($running.Run.Id)"
        $settled = Wait-Snapshot { param($events) $events.Text -contains 'cancel settled' }
        foreach ($process in $processes) {
            if (!$process.WaitForExit(3000)) { throw "Process $($process.Id) survived cancellation." }
        }
        if ($cancel.Message -ne 'Cancelled' -or
            @($settled.Run.Events | Where-Object { $_.Kind -eq 'Tool settled' -and $_.ActionId -eq $intent[0].ActionId }).Count -ne 0 -or
            (git -C $repository rev-parse $branch) -ne $prior -or @(git -C $repository worktree list).Count -ne 1) {
            throw 'Process cancellation changed the accepted ref or applied the pending write.'
        }
        Write-Output "PASS confirmed cancellation ended active process tree $($pids -join ' ')"
        return
    }
    if ($Recovery -in 'approve','deny') {
        $pending = (Send '/approvals').Approvals
        if ($pending.Count -ne 1 -or $pending[0].Id -ne $intent[0].ActionId -or
            $pending[0].Target -ne 'task:import' -or $pending[0].Generation -ne 1 -or
            $pending[0].ExpectedSha256 -notmatch '^[A-F0-9]{64}$' -or
            (Split-Path -Leaf $pending[0].WorkspacePath) -ne 'import.schema' -or
            (Test-Path -LiteralPath $pending[0].WorkspacePath)) {
            throw 'Approval did not identify the exact pending write or the write escaped its approval.'
        }
        $idForDecision = $pending[0].Id
        $wrong = Send "/approve $([guid]::NewGuid())"
        if ($wrong.Message -ne 'No matching approval.') { throw 'Wrong action ID was accepted.' }
        if ($Recovery -eq 'approve') {
            Stop-Process -Id $server.Id
            $server.WaitForExit()
            $server = Start-Coordinator
            $reopened = Send '/approvals'
            if ($reopened.Run.Id -ne $parallel.Run.Id -or $reopened.Approvals[0].Id -ne $idForDecision) {
                throw 'Pending approval did not survive restart.'
            }
        }
        $decision = if ($Recovery -eq 'approve') { 'Allowed' } else { 'Denied' }
        $decisionCommand = "/$Recovery $idForDecision"
        $decisionId = [guid]::NewGuid()
        $receipt = Send $decisionCommand $decisionId
        $repeat = Send $decisionCommand $decisionId
        if ($receipt.Run.Events[-1].Kind -ne "Approval $decision" -or
            $receipt.Run.Events[-1].Number -ne $repeat.Run.Events[-1].Number) {
            throw 'Approval decision was not durable or idempotent.'
        }
        if ($Recovery -eq 'deny') {
            $prior = @($parallel.Run.Events.Text -match '^integrated export ')[0] -replace '^integrated export ', ''
            $denied = Wait-Snapshot { param($events) $events.Text -contains 'approval denied' }
            if ((git -C $repository rev-parse refs/heads/harness/csv-fixture) -ne $prior -or
                @($denied.Run.Events | Where-Object { $_.Kind -eq 'Tool settled' -and $_.ActionId -eq $idForDecision }).Count -ne 0 -or
                (Test-Path -LiteralPath $pending[0].WorkspacePath) -or
                @($denied.Run.Events.Text -match '^model import ').Count -ne 0) {
                throw 'Denied action applied a write, started a successor, or changed the accepted ref.'
            }
            Write-Output "PASS denied exact action $idForDecision without applying its effect"
            return
        }
        Write-Output "PASS pending approval for $idForDecision survived restart and replay"
    }
    if ($Recovery -in 'pause','cancel') {
        Start-Sleep -Milliseconds 400
        $paused = Send '/status'
        if ($paused.Message -ne 'Paused' -or $paused.Run.Events[-1].Number -ne $ack.Run.Events[-1].Number) {
            throw 'A new effect or dispatch occurred while paused.'
        }
        if ($Recovery -eq 'cancel') {
            $branch = 'refs/heads/harness/csv-fixture'
            $prior = git -C $repository rev-parse $branch
            $confirmation = Send '/cancel'
            if ($confirmation.Message -ne "Confirm cancellation with /cancel $($paused.Run.Id)") {
                throw 'Cancel did not request run-scoped confirmation.'
            }
            $wrong = Send "/cancel $([guid]::NewGuid())"
            if ($wrong.Message -notmatch 'does not match') { throw 'Wrong run cancellation target was accepted.' }
            $cancelId = [guid]::NewGuid()
            $cancel = Send "/cancel $($paused.Run.Id)" $cancelId
            $settled = Wait-Snapshot { param($events) $events.Text -contains 'cancel settled' }
            if ($cancel.Message -ne 'Cancelled' -or
                @($settled.Run.Events | Where-Object { $_.Kind -eq 'Tool settled' -and $_.ActionId -eq $intent[0].ActionId }).Count -ne 0 -or
                (git -C $repository rev-parse $branch) -ne $prior -or @(git -C $repository worktree list).Count -ne 1) {
                throw 'Cancellation applied a pending effect, changed the ref, or left its worktree.'
            }
            Stop-Process -Id $server.Id
            $server.WaitForExit()
            $server = Start-Coordinator
            $reopened = Send '/status'
            $replayed = Send "/cancel $($paused.Run.Id)" $cancelId
            if ($reopened.Message -ne 'Cancelled' -or $reopened.Run.Id -ne $paused.Run.Id -or
                $replayed.Run.Events[-1].Number -ne $cancel.Run.Events[-1].Number) {
                throw 'Cancellation or its receipt was lost on restart.'
            }
            Write-Output 'PASS cancel confirmation, boundary cleanup, and durable terminal state'
            return
        }
        $resumed = Send '/resume'
        if ($resumed.Message -ne 'Running') { throw 'Resume failed.' }
        Write-Output 'PASS pause prevented new effects and resume released the boundary'
    }
    if ($Recovery -eq 'after') {
        $effect = Wait-Snapshot { param($events) $events.Text -contains 'draft effect written' }
        if (@($effect.Run.Events | Where-Object {
            $_.Kind -eq 'Tool settled' -and $_.ActionId -eq $intent[0].ActionId
        }).Count -ne 0) { throw 'Draft was already settled before the crash.' }
        Stop-Process -Id $server.Id
        $server.WaitForExit()
        $server = Start-Coordinator
    }
    if ($Recovery -like 'ref-*') {
        $paused = Wait-Snapshot {
            param($events)
            if ($Recovery -eq 'ref-after') { $events.Text -contains 'integration ref updated' }
            else { @($events | Where-Object Kind -eq 'Integration intent').Count -eq 1 }
        }
        $candidate = @($paused.Run.Events | Where-Object Kind -eq 'Integration intent')[0].Text
        $branch = 'refs/heads/harness/csv-fixture'
        $old = git -C $repository rev-parse $branch
        if (($old -eq $candidate) -ne ($Recovery -eq 'ref-after')) {
            throw 'Observed ref did not match the requested crash boundary.'
        }
        Stop-Process -Id $server.Id
        $server.WaitForExit()
        if ($Recovery -eq 'ref-diverged') {
            $different = git -C $repository rev-parse HEAD
            git -C $repository update-ref $branch $different $old
            if ($LASTEXITCODE) { throw 'Could not set divergent fixture ref.' }
        }
        $server = Start-Coordinator
        if ($Recovery -eq 'ref-diverged') {
            $blocked = Wait-Snapshot { param($events) @($events.Text -match '^recovery blocked: Integration ref diverged').Count -eq 1 }
            if ((git -C $repository rev-parse $branch) -ne $different -or
                @($blocked.Run.Events | Where-Object Kind -eq 'Integration published').Count -ne 0) {
                throw 'Divergent ref was overwritten.'
            }
            Write-Output 'PASS integration recovery refused a divergent ref'
            return
        }
        $settlement = Wait-Snapshot { param($events) $events.Text -contains 'completed' }
        $mode = if ($Recovery -eq 'ref-after') { 'observed' } else { 'published' }
        if ((git -C $repository rev-parse $branch) -ne $candidate -or
            @($settlement.Run.Events.Text -eq "recovered integration $candidate $mode").Count -ne 1 -or
            @($settlement.Run.Events | Where-Object Kind -eq 'Integration published').Count -ne 1 -or
            @(git -C $repository worktree list).Count -ne 1) {
            throw 'Integration recovery did not settle exactly once.'
        }
        Write-Output "PASS integration crash $Recovery recovered candidate $candidate as $mode"
    }
    if ($taskBoundary -eq 'import') {
        $taskCandidate = Restart-TaskPublication
        $server = Start-Coordinator
    }
    $done = Wait-Snapshot { param($events) $events.Text -contains 'completed' }
    if ($taskBoundary) {
        $mode = if ($afterTask) { 'observed' } else { 'published' }
        $settledTask = @($done.Run.Events | Where-Object {
            $_.Kind -eq 'Task integration published' -and $_.Target -eq $taskBoundary
        })
        git -C $repository merge-base --is-ancestor $taskCandidate refs/heads/harness/csv-fixture
        if ($LASTEXITCODE -ne 0 -or $settledTask.Count -ne 1 -or $settledTask[0].Text -ne $taskCandidate -or
            @($done.Run.Events.Text -eq "recovered $taskBoundary $taskCandidate $mode").Count -ne 1 -or
            @($done.Run.Events.Text -match '^started (format|export|import|roundtrip) ').Count -ne 4 -or
            @(git -C $repository worktree list).Count -ne 1) {
            throw "Task publication recovery failed at $Recovery."
        }
        Write-Output "PASS $Recovery recovered $taskCandidate as $mode and completed the same run"
    }
    if ($Recovery -in 'format-before','format-after') {
        $mode = if ($afterFormat) { 'observed' } else { 'published' }
        $settled = @($done.Run.Events | Where-Object Kind -eq 'Format integration published')
        git -C $repository merge-base --is-ancestor $formatCandidate $branch
        if ($LASTEXITCODE -ne 0 -or $done.Run.Id -ne $paused.Run.Id -or
            $settled.Count -ne 1 -or $settled[0].Text -ne $formatCandidate -or
            @($done.Run.Events.Text -eq "integrated format $formatCandidate").Count -ne 1 -or
            @($done.Run.Events.Text -eq "recovered format $formatCandidate $mode").Count -ne 1 -or
            @($done.Run.Events.Text -match '^model format ').Count -ne 1 -or
            @($done.Run.Events.Text -match '^started (export|import|roundtrip) ').Count -ne 3 -or
            (git -C $repository rev-parse HEAD) -ne $source -or
            @(git -C $repository worktree list).Count -ne 1) {
            throw 'Format recovery duplicated work, lost its commit, or changed the checkout.'
        }
        Write-Output "PASS format crash $Recovery retained $formatCandidate as $mode and completed the outstanding tasks"
    }
    $recorded = @($done.Run.Events | Where-Object { $_.Kind -eq 'Direction recorded' -and $_.MessageId -eq $id })
    $delivered = @($done.Run.Events | Where-Object { $_.Kind -eq 'Direction delivered' -and $_.MessageId -eq $id })
    $turn = @($done.Run.Events | Where-Object { $_.Text -match '^model import fixture-successor shared ' })
    if ($recorded.Count -ne 1 -or $delivered.Count -ne 1 -or $turn.Count -ne 1 -or
        $delivered[0].Target -ne 'task:import' -or $delivered[0].RequestId -ne ($turn[0].Text -split ' ')[-1] -or
        $delivered[0].Number -le $recorded[0].Number -or $done.Run.Id -ne $parallel.Run.Id) {
        throw 'Direction was not delivered to the selected model turn exactly once.'
    }
    $repair = @($done.Run.Events | Where-Object { $_.Text -match '^model planner fixture-repair shared ' })
    $plannerDelivery = @($done.Run.Events | Where-Object {
        $_.Kind -eq 'Direction delivered' -and $_.MessageId -eq $plannerDirection.Run.Events[-1].MessageId
    })
    $format = @($done.Run.Events | Where-Object { $_.Text -match '^model format fixture-format shared ' })
    if ($repair.Count -ne 1 -or $format.Count -ne 1 -or $plannerDelivery.Count -ne 1 -or
        $plannerDelivery[0].RequestId -ne ($repair[0].Text -split ' ')[-1] -or
        $repair[0].Number -le $plannerSwitch.Run.Events[-1].Number -or
        $format[0].Number -le $formatSwitch.Run.Events[-1].Number -or $planning.Run.Id -ne $done.Run.Id) {
        throw 'Planner or queued format binding did not reach its intended turn.'
    }
    Write-Output 'PASS planner repair and queued worker used the selected routes and shared catalog'
    $applied = @($done.Run.Events | Where-Object { $_.Kind -eq 'Model switch applied' -and $_.Target -eq 'task:import' })
    if ($applied.Count -ne 1 -or $applied[0].Target -ne 'task:import' -or
        $applied[0].Number -le $switch.Run.Events[-1].Number -or
        $applied[0].Number -ge $delivered[0].Number) {
        throw 'Switch did not apply at the successor turn boundary.'
    }
    if ($Recovery -in 'before','after','approve') {
        $mode = if ($Recovery -in 'before','approve') { 'written' } else { 'observed' }
        if (@($done.Run.Events.Text -eq "recovered draft $($intent[0].ActionId) $mode").Count -ne 1 -or
            @($done.Run.Events.Text -match '^started import ').Count -ne 1) {
            throw 'Recovery did not preserve the original worktree and action.'
        }
        Write-Output "PASS crash $Recovery effect recovered original action $($intent[0].ActionId) as $mode"
    }
    $settled = @($done.Run.Events | Where-Object { $_.Kind -eq 'Tool settled' -and $_.ActionId -eq $intent[0].ActionId })
    if ($Recovery -eq 'approve' -and ($settled.Count -ne 1 -or $settled[0].Number -le $receipt.Run.Events[-1].Number)) {
        throw 'The write settled before its explicit approval.'
    }
    $draftIntents = @($done.Run.Events | Where-Object { $_.Kind -eq 'Tool intent' -and $_.Text -eq 'write draft schema' })
    if ($draftIntents.Count -ne 1 -or $settled.Count -ne 1 -or
        $settled[0].Number -le $switch.Run.Events[-1].Number -or $settled[0].Number -ge $applied[0].Number) {
        throw 'Switch did not wait for the draft effect or repeated its action.'
    }
    Write-Output "PASS switch waited for verified draft action $($intent[0].ActionId) without repeating it"
    $accepted = @($done.Run.Events.Text -match '^accepted ')[0] -replace '^accepted ', ''
    if (@($done.Run.Events.Text -match "^review $accepted approved fixture-review-alt shared ").Count -ne 1) {
        throw 'The chosen reviewer did not approve the exact published revision.'
    }
    Write-Output 'PASS shared catalog reviewer approved the exact integration commit'
    $usage = (Send '/usage').Usage
    $again = (Send '/usage').Usage
    if ($usage.Attempts -ne 7 -or $usage.Operations -ne 7 -or $usage.Retries -ne 0 -or
        $usage.Input -ne 10 -or $usage.Output -ne 4 -or $usage.UnknownUsage -ne 5 -or
        $usage.Unresolved -ne 0 -or $usage.Sources[0] -ne 'synthetic fixture' -or
        ($usage | ConvertTo-Json -Compress) -ne ($again | ConvertTo-Json -Compress)) {
        throw 'Offline usage failed to reconcile model attempts.'
    }
    if ($Recovery -eq 'none') {
        $dashboard = Send '/status'
        $report = Send '/report'
        $grouped = Send '/usage --by role --role worker'
        if (($dashboard.Usage | ConvertTo-Json -Compress) -ne ($usage | ConvertTo-Json -Compress) -or
            ($report.Report.Usage | ConvertTo-Json -Compress) -ne ($usage | ConvertTo-Json -Compress) -or
            $report.Report.AcceptedCommit -ne $accepted -or $report.Report.RunId -ne $done.Run.Id -or
            $grouped.Breakdown.Groups[0].Key -ne 'worker' -or $grouped.Usage.Attempts -ne 4) {
            throw 'Usage or final commit disagreed across dashboard, command, and report.'
        }
        Stop-Process -Id $server.Id
        $server.WaitForExit()
        $server = Start-Coordinator
        $reopened = Send '/report'
        if (($reopened.Report | ConvertTo-Json -Compress -Depth 8) -ne
            ($report.Report | ConvertTo-Json -Compress -Depth 8)) { throw 'Report did not survive restart.' }
        Write-Output 'PASS dashboard, usage filters, and final report share durable ledger totals'
    }
    Write-Output 'PASS offline usage reports fixture tokens and missing usage without new model turns'
    Write-Output "PASS durable steering for $id on $($delivered[0].RequestId) while exporter progressed"
} finally {
    if (!$server.HasExited) { Stop-Process -Id $server.Id }
}
