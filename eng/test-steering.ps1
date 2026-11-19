param([Parameter(Mandatory)][string] $Evidence, [ValidateSet("none","before","after","ref-before","ref-after","ref-diverged","pause","cancel")][string] $Recovery = "none")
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
    Start-Process $dotnet -ArgumentList $arguments -PassThru -WindowStyle Hidden
}
$hold = switch ($Recovery) {
    'after' { '--hold-after-draft' }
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
    $plannerDirection = Send 'Preserve quoted fields.'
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
    $id = [guid]::NewGuid()
    $message = '/steer task:import Keep the column order.'
    $ack = Send $message $id
    $replay = Send $message $id
    if ($ack.Run.Events[-1].MessageId -ne $id -or $ack.Run.Events[-1].Target -ne 'task:import' -or
        $replay.Run.Events[-1].Number -ne $ack.Run.Events[-1].Number) {
        throw 'Missing durable acknowledgement or idempotent receipt.'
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
    $done = Wait-Snapshot { param($events) $events.Text -contains 'completed' }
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
    if ($Recovery -in 'before','after') {
        $mode = if ($Recovery -eq 'before') { 'written' } else { 'observed' }
        if (@($done.Run.Events.Text -eq "recovered draft $($intent[0].ActionId) $mode").Count -ne 1 -or
            @($done.Run.Events.Text -match '^started import ').Count -ne 1) {
            throw 'Recovery did not preserve the original worktree and action.'
        }
        Write-Output "PASS crash $Recovery effect recovered original action $($intent[0].ActionId) as $mode"
    }
    $settled = @($done.Run.Events | Where-Object { $_.Kind -eq 'Tool settled' -and $_.ActionId -eq $intent[0].ActionId })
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
    Write-Output 'PASS offline usage reports fixture tokens and missing usage without new model turns'
    Write-Output "PASS durable steering for $id on $($delivered[0].RequestId) while exporter progressed"
} finally {
    if (!$server.HasExited) { Stop-Process -Id $server.Id }
}
