param([Parameter(Mandatory)][string] $Evidence)
$ErrorActionPreference = 'Stop'
$repo = (New-Item -ItemType Directory -Path (Join-Path $Evidence 'text project')).FullName
$file = Join-Path $repo 'greeting.cs'
Set-Content -LiteralPath $file 'public static class Greeting { public const string Text = "hello"; }'
git -C $repo init -b main | Out-Host
git -C $repo add greeting.cs
git -C $repo -c user.name=Fixture -c user.email=fixture@example.invalid commit -m 'Seed source file' | Out-Host
if ($LASTEXITCODE) { throw 'Source fixture commit failed.' }
$head = git -C $repo rev-parse HEAD
Add-Content -LiteralPath $file '// Original checkout edit'
$hash = (Get-FileHash -LiteralPath $file).Hash
$coordinator = (Resolve-Path "$PSScriptRoot/../src/Coordinator/bin/Debug/net9.0/Coordinator.dll").ProviderPath
$dotnet = (Get-Command dotnet).Source
$state = Join-Path $Evidence 'text-project-state'
$pipe = 'HarnessTextProject.' + [guid]::NewGuid().ToString('N')
function Start-Coordinator([string] $Boundary) {
    $command = if ($Boundary) { 'serve-project-fixture' } else { 'serve' }
    $arguments = @('"' + $coordinator + '"', $command, '"' + $state + '"', $pipe)
    if ($Boundary) { $arguments += $Boundary }
    Start-Process $dotnet -ArgumentList $arguments -PassThru -WindowStyle Hidden
}
$server = Start-Coordinator
function Call([string[]] $ClientArgs) {
    $json = & $dotnet $coordinator @ClientArgs
    if ($LASTEXITCODE) { throw 'Command client failed.' }
    $json | ConvertFrom-Json
}
function Send([string] $Command) { Call @('send',$pipe,[guid]::NewGuid().ToString(),$Command) }
function Wait-Terminal {
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    do {
        $reply = Send '/status'
        if ($reply.Message -in 'Completed','Rejected') { return $reply }
        Start-Sleep -Milliseconds 120
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Timed out waiting for project edit.'
}
try {
    $null = Call @('select-project',$pipe,[guid]::NewGuid().ToString(),$repo,$head)
    $id = [guid]::NewGuid().ToString()
    $git = (Get-Command git.exe).Source
    $argsForEdit = @('edit-project',$pipe,$id,'greeting.cs','hello','welcome','--check',$git,'grep','--quiet','welcome','HEAD','--','greeting.cs')
    $launch = Call $argsForEdit
    $replay = Call $argsForEdit
    $done = Wait-Terminal
    $report = (Send '/report').Report
    $branch = 'refs/heads/harness/run-' + ([guid] $launch.Run.Id).ToString('N')
    if ($done.Message -ne 'Completed' -or $replay.Run.Id -ne $launch.Run.Id -or $done.Run.Id -ne $launch.Run.Id -or
        (git -C $repo rev-parse $branch) -ne $report.AcceptedCommit -or
        ((git -C $repo show "$($report.AcceptedCommit):greeting.cs") -join "`n") -notmatch '"welcome"' -or
        (git -C $repo rev-parse HEAD) -ne $head -or (Get-FileHash -LiteralPath $file).Hash -ne $hash) {
        throw 'Verified edit, immutable base, or checkout preservation failed.'
    }
    if ($done.Run.Events.Text -notcontains "project check $($report.AcceptedCommit) exit 0") {
        throw 'Passing check was not recorded against the exact accepted commit.'
    }
    Write-Output "PASS non-CSV project edit published $($report.AcceptedCommit) after its check"
    $failing = Call @('edit-project',$pipe,[guid]::NewGuid().ToString(),'greeting.cs','hello','welcome',
        '--check',$git,'grep','--quiet','missing-criterion','HEAD','--','greeting.cs')
    $rejected = Wait-Terminal
    $failedRef = 'refs/heads/harness/run-' + ([guid] $failing.Run.Id).ToString('N')
    if ($rejected.Run.Id -ne $failing.Run.Id -or $rejected.Message -ne 'Rejected' -or
        @($rejected.Run.Events.Text -match '^project check [a-f0-9]{40} exit 1$').Count -ne 1 -or
        (git -C $repo rev-parse $failedRef) -ne $head -or (Send '/report').Report.AcceptedCommit) {
        throw 'A failing project check advanced the integration ref.'
    }
    Write-Output 'PASS failing project check left its integration ref at the base'
    $invalid = Call @('edit-project',$pipe,[guid]::NewGuid().ToString(),'../greeting.cs','hello','invalid')
    $stopped = Wait-Terminal
    if ($stopped.Run.Id -ne $invalid.Run.Id -or $stopped.Message -ne 'Rejected' -or (Send '/report').Report.AcceptedCommit) {
        throw 'Path traversal was not rejected.'
    }
    Write-Output 'PASS project-relative scope rejected traversal'

    foreach ($boundary in '--hold-before-ref', '--hold-after-ref') {
        Stop-Process -Id $server.Id
        $server.WaitForExit()
        $server = Start-Coordinator $boundary
        $argsForEdit[2] = [guid]::NewGuid().ToString()
        $launch = Call $argsForEdit
        $branch = 'refs/heads/harness/run-' + ([guid] $launch.Run.Id).ToString('N')
        $afterRef = $boundary -eq '--hold-after-ref'
        $deadline = [DateTime]::UtcNow.AddSeconds(20)
        $atBoundary = $false
        do {
            $snapshot = Send '/status'
            $intent = @($snapshot.Run.Events | Where-Object Kind -eq 'Integration intent')
            $atBoundary = $intent.Count -eq 1 -and
                (!$afterRef -or $snapshot.Run.Events.Text -contains 'integration ref updated')
            if (!$atBoundary) { Start-Sleep -Milliseconds 120 }
        } while (!$atBoundary -and [DateTime]::UtcNow -lt $deadline)
        $candidate = if ($atBoundary) { $intent[0].Text }
        $expectedRef = if ($afterRef) { $candidate } else { $head }
        if (!$atBoundary -or $snapshot.Run.Id -ne $launch.Run.Id -or
            (git -C $repo rev-parse $branch) -ne $expectedRef -or
            @($snapshot.Run.Events | Where-Object Kind -eq 'Integration published').Count -ne 0) {
            throw "Coordinator did not reach $boundary with an unsettled publication."
        }

        Stop-Process -Id $server.Id
        $server.WaitForExit()
        $server = Start-Coordinator
        $done = Wait-Terminal
        $mode = if ($afterRef) { 'observed' } else { 'published' }
        if ($done.Message -ne 'Completed' -or $done.Run.Id -ne $launch.Run.Id -or
            (Send '/report').Report.AcceptedCommit -ne $candidate -or
            (git -C $repo rev-parse $branch) -ne $candidate -or
            @($done.Run.Events.Text -match '^project check ').Count -ne 1 -or
            @($done.Run.Events.Text -eq "project check $candidate exit 0").Count -ne 1 -or
            @($done.Run.Events.Text -eq "recovered integration $candidate $mode").Count -ne 1 -or
            @($done.Run.Events | Where-Object Kind -eq 'Integration published').Count -ne 1 -or
            @(git -C $repo worktree list).Count -ne 1 -or
            (git -C $repo rev-parse HEAD) -ne $head -or (Get-FileHash -LiteralPath $file).Hash -ne $hash) {
            throw "Checked project edit did not recover exactly once at $boundary."
        }
        Write-Output "PASS checked edit crash $boundary recovered $candidate as $mode"
    }
} finally {
    if (!$server.HasExited) { Stop-Process -Id $server.Id }
}
