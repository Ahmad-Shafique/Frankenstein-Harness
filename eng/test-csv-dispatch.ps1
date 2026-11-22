param([Parameter(Mandatory)][string] $Evidence)
$ErrorActionPreference = 'Stop'
$coordinator = Join-Path $PSScriptRoot '../src/Coordinator/bin/Debug/net9.0/Coordinator.dll'
foreach ($mode in 'normal','regression','review-rejection') {
    $repository = Join-Path $Evidence "dispatch-$mode"
    & "$PSScriptRoot/new-csv-fixture.ps1" $repository | Out-Host
    $base = git -C $repository rev-parse HEAD
    $flags = @()
    if ($mode -eq 'regression') { $flags = @('--regression') }
    if ($mode -eq 'review-rejection') { $flags = @('--reject-review') }
    $events = @(& dotnet $coordinator csv-fixture $repository (Join-Path $Evidence "trees-$mode") @flags)
    $code = $LASTEXITCODE
    $events | Write-Output
    $expectedExit = if ($mode -eq 'normal') { 0 } else { 3 }
    if ($code -ne $expectedExit) { throw "Unexpected $mode exit code $code." }
    $plannerTurns = @($events -match '^model planner fixture-planner shared [a-f0-9]{32}$')
    $format = @($events -match '^integrated format ')
    $started = @($events -match '^started (export|import) ')
    $integrated = @($events -match '^integrated (export|import) ')
    $repairTask = $null
    if ($mode -eq 'regression') {
        if ($integrated.Count -ne 1) { throw 'The regression must retain only its first accepted worker.' }
        $acceptedTask = ($integrated[0] -split ' ')[1]
        $repairTask = if ($acceptedTask -eq 'export') { 'import' } else { 'export' }
    }
    $importTurns = @($events -match '^model import fixture-import shared [a-f0-9]{32}$')
    $exportTurns = @($events -match '^model export fixture-export shared [a-f0-9]{32}$')
    $expectedImportTurns = if ($repairTask -eq 'import') { 2 } else { 1 }
    $expectedExportTurns = if ($repairTask -eq 'export') { 2 } else { 1 }
    if ($plannerTurns.Count -ne 2 -or @($events -match '^plan-invalid 1$').Count -ne 1 -or
        $exportTurns.Count -ne $expectedExportTurns -or
        $importTurns.Count -ne $expectedImportTurns -or
        [array]::IndexOf($events, $plannerTurns[0]) -ge [array]::IndexOf($events, 'plan-invalid 1') -or
        [array]::IndexOf($events, 'plan-invalid 1') -ge [array]::IndexOf($events, $plannerTurns[1])) {
        throw 'Planner repair or exact model attribution failed.'
    }
    $repairEvents = if ($repairTask) { @($events -match "^repairing $repairTask after task acceptance check failed$") } else { @($events -match '^repairing (export|import) after task acceptance check failed$') }
    if (($mode -eq 'regression' -and $repairEvents.Count -ne 1) -or
        ($mode -ne 'regression' -and $repairEvents.Count -ne 0)) {
        throw 'The bounded candidate repair count did not match the fixture mode.'
    }
    $expectedWorkerStarts = if ($mode -eq 'regression') { 3 } else { 2 }
    if ($format.Count -ne 1 -or $started.Count -ne $expectedWorkerStarts -or $integrated.Count -lt 1) { throw 'Missing dispatch events.' }
    $formatSha = ($format[0] -split ' ')[2]
    if (@($started -match " $formatSha ").Count -ne 2 -or
        [array]::IndexOf($events, $format[0]) -ge [array]::IndexOf($events, $started[0]) -or
        [array]::IndexOf($events, $started[1]) -ge [array]::IndexOf($events, $integrated[0]) -or
        ($started[0] -split ' ', 4)[3] -eq ($started[1] -split ' ', 4)[3]) {
        throw 'Worker ordering, base revision, or isolation failed.'
    }
    if ($mode -eq 'regression') {
        $acceptedSha = ($integrated[0] -split ' ')[2]
        if (($started[2] -split ' ', 4)[1] -ne $repairTask -or
            ($started[2] -split ' ', 4)[2] -ne $acceptedSha -or
            [array]::IndexOf($events, $started[2]) -le [array]::IndexOf($events, $integrated[0])) {
            throw 'The replacement candidate did not start from the newly integrated sibling task.'
        }
    }
    $actual = git -C $repository rev-parse refs/heads/harness/csv-fixture
    if ($mode -eq 'normal') {
        if ($events -notcontains "integrated roundtrip $actual") { throw 'Final check did not pass.' }
    } elseif ($mode -eq 'review-rejection') {
        $review = @($events -match '^review [a-f0-9]+ rejected fixture-review shared ')
        $rejected = @($events -match '^rejected roundtrip ')
        if ($review.Count -ne 1 -or $rejected.Count -ne 1 -or
            ($review[0] -split ' ')[1] -ne ($rejected[0] -split ' ')[2] -or
            @($events -match '^integrated roundtrip ').Count -ne 0 -or
            $actual -ne ($integrated[-1] -split ' ')[2]) {
            throw 'Reviewer rejection did not preserve the prior integration ref.'
        }
    } else {
        if (@($events -match '^rejected (import|export) ').Count -ne 1 -or
            @($events -match '^started roundtrip ').Count -ne 0 -or
            $actual -ne ($integrated[0] -split ' ')[2]) { throw 'Rejected candidate changed the accepted ref.' }
    }
    if ((git -C $repository rev-parse HEAD) -ne $base -or (git -C $repository status --porcelain)) {
        throw 'The original checkout changed.'
    }
    if (@(git -C $repository worktree list).Count -ne 1) { throw 'Unexpected worktree remains.' }
    Write-Output "PASS coordinator CSV $mode"
}
