param([Parameter(Mandatory)][string] $Evidence)
$ErrorActionPreference = 'Stop'
$project = Join-Path $Evidence 'selected project'
$other = Join-Path $Evidence 'other project'
& "$PSScriptRoot/new-csv-fixture.ps1" $project | Out-Host
& "$PSScriptRoot/new-csv-fixture.ps1" $other | Out-Host
$baseRevision = git -C $project rev-parse HEAD
Set-Content -LiteralPath (Join-Path $project 'later.txt') 'This commit is outside the selected base.'
git -C $project add later.txt
git -C $project -c user.name=Fixture -c user.email=fixture@example.invalid commit -m 'Advance source HEAD' | Out-Host
if ($LASTEXITCODE) { throw 'Could not create the later commit.' }
$originalHead = git -C $project rev-parse HEAD
$localFile = Join-Path $project 'people.csv'
Add-Content -LiteralPath $localFile '9,Dirty edit'
$originalHash = (Get-FileHash -LiteralPath $localFile).Hash

$coordinator = (Resolve-Path "$PSScriptRoot/../src/Coordinator/bin/Debug/net9.0/Coordinator.dll").ProviderPath
$state = Join-Path $Evidence 'project-launch-state'
$pipe = 'HarnessProject.' + [guid]::NewGuid().ToString('N')
$dotnet = (Get-Command dotnet).Source
$server = Start-Process $dotnet -ArgumentList @('"' + $coordinator + '"','serve','"' + $state + '"',$pipe) -PassThru -WindowStyle Hidden
function Call-Coordinator([string[]] $Arguments) {
    $raw = & $dotnet $coordinator @Arguments
    if ($LASTEXITCODE) { throw 'Coordinator command failed.' }
    $raw | ConvertFrom-Json
}
function Send([string] $Command, [guid] $Id = [guid]::NewGuid()) {
    Call-Coordinator @('send', $pipe, $Id.ToString(), $Command)
}
function Select-Project([string] $Directory, [string] $Revision) {
    Call-Coordinator @('select-project', $pipe, [guid]::NewGuid().ToString(), $Directory, $Revision)
}
function Wait-For([scriptblock] $Predicate) {
    $deadline = [DateTime]::UtcNow.AddSeconds(25)
    do {
        $status = Send '/status'
        if (& $Predicate $status) { return $status }
        if ($status.Message -eq 'Rejected') { throw ($status.Run.Events[-1].Text) }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Timed out waiting for project launch.'
}
try {
    if ((Send '/run-csv').Message -notmatch 'Select a Git project') { throw 'Launch accepted without a project.' }
    $selected = Select-Project $project $baseRevision
    if ($selected.Project.BaseCommit -ne $baseRevision -or !$selected.Project.HasLocalEdits) { throw 'Project selection failed.' }
    $id = [guid]::NewGuid()
    $launch = Send '/run-csv' $id
    $replay = Send '/run-csv' $id
    if (!$launch.Run.ProjectCsv -or $launch.Run.Id -ne $replay.Run.Id) { throw 'Launch was not idempotent.' }
    $null = Select-Project $other HEAD
    $null = Wait-For { param($status) $status.Run.Events.Text -contains 'plan-invalid 1' }
    $null = Send 'Preserve quoted fields.'
    $null = Wait-For { param($status) $status.Run.Events.Text -contains 'write draft schema' }
    $null = Send '/steer task:import Keep the column order.'
    $done = Wait-For { param($status) $status.Message -eq 'Completed' }
    $branch = 'refs/heads/harness/run-' + ([guid] $launch.Run.Id).ToString('N')
    $accepted = git -C $project rev-parse --verify $branch
    $files = @(git -C $project ls-tree --name-only $accepted)
    $formatStart = @($done.Run.Events.Text -match '^started format ')
    if ($done.Run.Id -ne $launch.Run.Id -or $done.Run.Project.BaseCommit -ne $baseRevision -or
        $done.Project.Root -ne $other -or $formatStart.Count -ne 1 -or $formatStart[0] -notmatch "^started format $baseRevision " -or
        $done.Run.Events.Text -notcontains "accepted $accepted" -or $files -contains 'later.txt' -or
        $files -notcontains 'import.schema' -or (git -C $project rev-parse HEAD) -ne $originalHead -or
        (Get-FileHash -LiteralPath $localFile).Hash -ne $originalHash) {
        throw 'Project launch did not preserve the snapshotted base or checkout.'
    }
    Write-Output "PASS project launch $($done.Run.Id) used pinned base $baseRevision and accepted $accepted"
    Set-Content -LiteralPath (Join-Path $other 'people.csv') 'wrong,header'
    git -C $other add people.csv
    git -C $other -c user.name=Fixture -c user.email=fixture@example.invalid commit -m 'Unsupported fixture shape' | Out-Host
    if ($LASTEXITCODE) { throw 'Could not create unsupported fixture.' }
    $null = Select-Project $other HEAD
    $unsupported = Send '/run-csv'
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    do {
        $stopped = Send '/status'
        if ($stopped.Message -eq 'Rejected') { break }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($stopped.Run.Id -ne $unsupported.Run.Id -or $stopped.Message -ne 'Rejected' -or $server.HasExited) {
        throw 'Unsupported fixture did not stop cleanly.'
    }
    Write-Output 'PASS unsupported committed fixture rejected while coordinator remained available'
} finally {
    if (!$server.HasExited) { Stop-Process -Id $server.Id }
}
