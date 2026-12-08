param(
    [Parameter(Mandatory)][string] $Evidence,
    [switch] $KeepUi
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$evidenceRoot = (New-Item -ItemType Directory -Force -Path $Evidence).FullName
$out = Join-Path $evidenceRoot 'f10-assistance'
New-Item -ItemType Directory -Path $out | Out-Null
$state = Join-Path $out 'state'
$targetLogs = Join-Path $out 'target'
$browserProfile = Join-Path $out 'browser-profile'
$transferRoot = Join-Path $state 'assistance\transfers'
$uploadFile = Join-Path $transferRoot 'upload.txt'
$downloadFile = Join-Path $transferRoot 'download.txt'
$outsideFile = Join-Path $out 'outside.txt'
$csvRepository = Join-Path $out 'headless-project'
$workerState = Join-Path $out 'worker-state'
$workerScratch = Join-Path $workerState 'runs'
$runPipe = 'F10-' + [guid]::NewGuid().ToString('N').Substring(0, 12)
$workerPipe = 'F10-W-' + [guid]::NewGuid().ToString('N').Substring(0, 10)
$coordinatorDll = Join-Path $root 'src\Coordinator\bin\Debug\net9.0\Coordinator.dll'
$dotnet = $null
$browser = $null
$mainServer = $null
$targetServer = $null
$workerServer = $null
$browserProcess = $null
$leaveUi = $false
$started = [DateTimeOffset]::UtcNow
$result = [ordered]@{
    status = 'running'
    requirement = 'F10'
    source = (git -C $root rev-parse HEAD)
    mode = 'local-browser-and-pipe'
    target = 'loopback-only disposable HTML fixture'
    observedTool = @()
    journalAssertions = @()
    interactionId = $null
    runId = $null
    headlessWorkerRunId = $null
    adapterEvents = $null
    screenshot = $null
    startedAt = $started.ToString('o')
}

function New-FreePort {
    $listener = [System.Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = ([Net.IPEndPoint] $listener.LocalEndpoint).Port
    $listener.Stop()
    return $port
}

function Resolve-Application([string] $Name, [string] $Override) {
    if ($Override) {
        if (Test-Path -LiteralPath $Override -PathType Leaf) { return (Resolve-Path -LiteralPath $Override).ProviderPath }
        $command = Get-Command $Override -ErrorAction SilentlyContinue
        if ($command -and $command.CommandType -eq 'Application') { return $command.Source }
        throw "$Name override is not executable or on PATH: $Override"
    }
    $command = Get-Command $Name -ErrorAction SilentlyContinue
    if ($command -and $command.CommandType -eq 'Application') { return $command.Source }
    throw "$Name was not found on PATH. Install it or set $($Name.ToUpperInvariant()) to its executable."
}

function Resolve-Browser {
    if ($env:C1_BROWSER_PATH) { return Resolve-Application 'C1_BROWSER_PATH' $env:C1_BROWSER_PATH }
    foreach ($name in @('chromium', 'chromium-browser', 'google-chrome', 'chrome', 'msedge')) {
        $command = Get-Command $name -ErrorAction SilentlyContinue
        if ($command -and $command.CommandType -eq 'Application') { return $command.Source }
    }
    $roots = @(
        $env:ProgramW6432,
        $env:ProgramFiles,
        ${env:ProgramFiles(x86)},
        $env:LOCALAPPDATA
    ) | Where-Object { $_ }
    foreach ($rootPath in $roots) {
        foreach ($candidate in @(
            (Join-Path $rootPath 'Microsoft\Edge\Application\msedge.exe'),
            (Join-Path $rootPath 'Google\Chrome\Application\chrome.exe'),
            (Join-Path $rootPath 'Chromium\Application\chrome.exe')
        )) {
            if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
        }
    }
    throw 'Chromium, Chrome or Edge was not found on PATH. Set C1_BROWSER_PATH to its executable.'
}

function Start-HiddenProcess([string[]] $arguments, [string] $name) {
    $stdout = Join-Path $out "$name.stdout.log"
    $stderr = Join-Path $out "$name.stderr.log"
    $process = Start-Process -FilePath $dotnet -ArgumentList $arguments -WorkingDirectory $root `
        -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr -PassThru
    return $process
}

function Send-Command([string] $pipe, [string] $text) {
    $info = [System.Diagnostics.ProcessStartInfo]::new()
    $info.FileName = $dotnet
    $info.WorkingDirectory = $root
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($argument in @($coordinatorDll, 'send', $pipe, [guid]::NewGuid().ToString(), $text)) {
        $info.ArgumentList.Add($argument)
    }
    $client = [System.Diagnostics.Process]::Start($info)
    $stdout = $client.StandardOutput.ReadToEnd()
    $stderr = $client.StandardError.ReadToEnd()
    $client.WaitForExit()
    if ($client.ExitCode -ne 0) { throw "Coordinator command failed: $stderr $stdout" }
    return $stdout | ConvertFrom-Json
}

function Wait-ForPipe([string] $pipe) {
    for ($attempt = 0; $attempt -lt 50; $attempt++) {
        try { return Send-Command $pipe '/help' }
        catch { Start-Sleep -Milliseconds 200 }
    }
    throw "Coordinator pipe '$pipe' did not become available."
}

function Wait-ForHttp([string] $url) {
    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        try { return Invoke-RestMethod -Uri $url -TimeoutSec 2 }
        catch { Start-Sleep -Milliseconds 200 }
    }
    throw "Local endpoint '$url' did not become available."
}

function Get-Session($reply, [string] $runId) {
    $matches = @($reply.Assistance | Where-Object { $_.RunId -eq $runId -and $null -eq $_.ClosedAt })
    if ($matches.Count -eq 0) { throw "No active assistance interaction was returned for run $runId." }
    return $matches[-1]
}

function Find-Reference($session, [string] $name) {
    $references = @($session.KnownReferences)
    $labels = @($session.ReferenceLabels)
    for ($index = 0; $index -lt $references.Count; $index++) {
        if ($labels[$index] -like "*$name*") { return [string] $references[$index] }
    }
    throw "No accessibility target named '$name' was returned. Labels: $($labels -join '; ')"
}

function Assert-True([bool] $condition, [string] $name, [string] $group = 'journalAssertions') {
    if (-not $condition) { throw "Acceptance failed: $name" }
    $result[$group] += $name
    Write-Output "PASS $name"
}

function Adapter-Events {
    $path = Join-Path $state 'assistance\adapter-events.jsonl'
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    return @(Get-Content -LiteralPath $path | ForEach-Object { $_ | ConvertFrom-Json })
}

function Health {
    return Invoke-RestMethod -Uri "http://127.0.0.1:$targetPort/health" -TimeoutSec 5
}

try {
    $dotnet = Resolve-Application 'dotnet' $env:DOTNET
    $browser = Resolve-Browser
    if (-not (Test-Path -LiteralPath $coordinatorDll)) { throw 'Build the coordinator before running the F10 acceptance script.' }
    New-Item -ItemType Directory -Force -Path $state,$targetLogs,$browserProfile,$transferRoot,$workerState,$workerScratch | Out-Null
    Set-Content -LiteralPath $uploadFile -Value 'F10 disposable upload fixture' -NoNewline
    Set-Content -LiteralPath $outsideFile -Value 'This file is outside the assistance transfer scope.' -NoNewline

    $targetPort = New-FreePort
    $cdpPort = New-FreePort
    while ($cdpPort -eq $targetPort) { $cdpPort = New-FreePort }
    $targetUrl = "http://127.0.0.1:$targetPort/"
    $targetOrigin = "http://127.0.0.1:$targetPort"
    $debuggerUrl = "http://127.0.0.1:$cdpPort"
    $result.targetUrl = $targetUrl

    $targetServer = Start-HiddenProcess @($coordinatorDll, 'f10-local-target', $targetLogs, [string] $targetPort) 'target'
    $null = Wait-ForHttp "$targetUrl`health"
    $mainServer = Start-HiddenProcess @($coordinatorDll, 'serve', $state, $runPipe, '--assistance-cdp', $debuggerUrl) 'coordinator'
    $null = Wait-ForPipe $runPipe

    $browserArguments = @("--user-data-dir=$browserProfile", "--remote-debugging-port=$cdpPort", '--no-first-run', '--new-window', $targetUrl)
    if ($env:C1_BROWSER_NO_SANDBOX -eq '1') { $browserArguments += '--no-sandbox' }
    $browserProcess = Start-Process -FilePath $browser -ArgumentList $browserArguments -PassThru -WindowStyle Normal
    $null = Wait-ForHttp "$debuggerUrl/json/version"

    $launch = Send-Command $runPipe '/goal F10 local browser assistance acceptance'
    if ($null -eq $launch.Run) { throw "Could not start F10 run: $($launch.Message)" }
    $runId = [string] $launch.Run.Id
    $result.runId = $runId
    $pausedRun = Send-Command $runPipe '/pause'
    Assert-True ($pausedRun.Run.Lifecycle -eq 1) 'The assistance run is held at a resumable boundary.'

    $startText = "/assist start `"$targetUrl`" --transfer-root `"$transferRoot`""
    $opened = Send-Command $runPipe $startText
    $session = Get-Session $opened $runId
    $result.interactionId = [string] $session.Id
    Assert-True ($session.TargetId -and $session.Url.StartsWith($targetUrl)) 'A browser target is attached through the out-of-process adapter.' 'observedTool'
    Assert-True (@($session.ReferenceLabels | Where-Object { $_ -match '^(link|button): Open details$' }).Count -gt 0) `
        'The adapter selected an accessible navigation target.' 'observedTool'

    $oldSelection = Find-Reference $session 'Open details'
    $openedDetails = Send-Command $runPipe "/assist click `"$oldSelection`""
    $session = Get-Session $openedDetails $runId
    Assert-True ($session.Generation -gt 1 -and $session.Url.EndsWith('/details')) 'Navigation advanced the interaction generation and adopted a fresh observation.' 'observedTool'
    $beforeStale = (Adapter-Events).Count
    $stale = Send-Command $runPipe "/assist click `"$oldSelection`""
    Assert-True ($stale.Message -like '*Stale or unknown reference*') 'The product rejects a pre-navigation selection.'
    Assert-True ((Adapter-Events).Count -eq $beforeStale) 'A stale selection is refused before the adapter receives input.' 'observedTool'

    $continueReference = Find-Reference $session 'Continue local check'
    $advanced = Send-Command $runPipe "/assist click `"$continueReference`""
    $session = Get-Session $advanced $runId
    Assert-True ($session.UiActionCount -eq 1) 'The local UI target observed exactly one automated input.' 'observedTool'

    $taken = Send-Command $runPipe '/assist takeover'
    $session = Get-Session $taken $runId
    Assert-True ($session.Owner -eq 'user' -and $session.Paused) 'Takeover persisted paused ownership for the user.'
    $beforeTakeoverAttempt = (Adapter-Events).Count
    $blocked = Send-Command $runPipe "/assist click `"$continueReference`""
    Assert-True ($blocked.Message -like '*user has control*') 'Input is refused while the user owns the interaction.'
    Assert-True ((Adapter-Events).Count -eq $beforeTakeoverAttempt) 'Takeover stopped the next input before the browser adapter call.' 'observedTool'

    & "$PSScriptRoot\new-csv-fixture.ps1" $csvRepository | Out-Host
    $workerServer = Start-HiddenProcess @($coordinatorDll, 'serve-csv', $workerState, $workerPipe, $csvRepository, $workerScratch) 'headless-worker'
    $workerRun = $null
    for ($attempt = 0; $attempt -lt 240; $attempt++) {
        try {
            $workerSnapshot = Send-Command $workerPipe '/status'
            $workerRun = $workerSnapshot.Run
            if ($workerRun -and $workerRun.Lifecycle -in @(2,3,4)) { break }
        } catch { Start-Sleep -Milliseconds 250 }
        Start-Sleep -Milliseconds 250
    }
    if (-not $workerRun -or $workerRun.Lifecycle -ne 3) { throw "The independent headless worker ended as $($workerRun.Lifecycle)." }
    $result.headlessWorkerRunId = [string] $workerRun.Id
    Assert-True ($workerRun.Id -ne $runId) 'A separate headless coding run completed while browser input stayed paused.' 'observedTool'
    $pausedSnapshot = Send-Command $runPipe '/assist status'
    $session = Get-Session $pausedSnapshot $runId
    $pausedGeneration = $session.Generation
    Assert-True ($session.Owner -eq 'user' -and $session.Paused -and $session.UiActionCount -eq 1) 'The independent worker did not release or advance the paused browser interaction.' 'observedTool'

    $mainServer.Kill($true)
    $mainServer.WaitForExit()
    $mainServer.Dispose()
    $mainServer = Start-HiddenProcess @($coordinatorDll, 'serve', $state, $runPipe, '--assistance-cdp', $debuggerUrl) 'coordinator-reconnected'
    $null = Wait-ForPipe $runPipe
    $reconnected = Send-Command $runPipe '/assist reconnect'
    $session = Get-Session $reconnected $runId
    Assert-True ($session.Id -eq $result.interactionId -and $session.TargetId -and $session.Owner -eq 'user' -and
        $session.Paused -and $session.Generation -eq $pausedGeneration -and $session.UiActionCount -eq 1 -and $session.Url.EndsWith('/details')) `
        'Reconnect recovered the same paused browser interaction without replaying input.' 'observedTool'
    $released = Send-Command $runPipe '/assist release'
    $session = Get-Session $released $runId
    Assert-True (-not $session.Paused -and $session.Owner -eq $runId) 'The user explicitly returned control before further adapter actions.'

    $uploadReference = Find-Reference $session 'Upload local fixture'
    $outsideTransfer = Send-Command $runPipe "/assist upload `"$uploadReference`" `"$outsideFile`""
    Assert-True ($outsideTransfer.Message -like '*outside the session''s explicit local transfer root*') 'An upload path outside the explicit local transfer root is refused.'
    $insideTransfer = Send-Command $runPipe "/assist upload `"$uploadReference`" `"$uploadFile`""
    $session = Get-Session $insideTransfer $runId
    Assert-True ((Test-Path -LiteralPath (Join-Path $targetLogs 'local-uploads.log')) -and $session.Url.EndsWith('/upload')) `
        'An explicitly scoped file upload reached the local UI fixture.' 'observedTool'

    $backToDetails = Send-Command $runPipe "/assist navigate `"$($targetUrl)details`""
    $session = Get-Session $backToDetails $runId
    $downloadReference = Find-Reference $session 'Download local fixture'
    $outsideDownload = Send-Command $runPipe "/assist download `"$downloadReference`" `"$outsideFile`""
    Assert-True ($outsideDownload.Message -like '*outside the session''s explicit local transfer root*') 'A download path outside the explicit local transfer root is refused.'
    $downloaded = Send-Command $runPipe "/assist download `"$downloadReference`" `"$downloadFile`""
    Assert-True ((Get-Content -Raw -LiteralPath $downloadFile) -eq 'F10 local download fixture' + "`n") 'An explicitly scoped local download was saved under the transfer root.' 'observedTool'

    $sendReference = Find-Reference $session 'Send local fixture'
    $beforeSendCount = (Health).sendCount
    $unscopedSend = Send-Command $runPipe "/assist send `"$sendReference`""
    Assert-True ($unscopedSend.Message -like '*not in the session''s explicit send scope*' -and (Health).sendCount -eq $beforeSendCount) `
        'A local external-send action is refused when its origin has no explicit grant.'

    $captured = Send-Command $runPipe '/assist capture'
    if ($null -eq $captured.Artifacts -or @($captured.Artifacts).Count -ne 1) { throw 'Redacted screenshot was not recorded as a run artifact.' }
    $artifactId = [string] $captured.Artifacts[0].Id
    $artifactPath = "$state\fixture.json.artifact-$($artifactId.Replace('-', '').ToLowerInvariant())"
    $imagePath = Join-Path $out 'redacted-local-ui.png'
    [IO.File]::WriteAllBytes($imagePath, [Convert]::FromBase64String((Get-Content -Raw -LiteralPath $artifactPath)))
    $result.screenshot = $imagePath
    Assert-True ((Get-Item -LiteralPath $imagePath).Length -gt 1000) 'Redacted visual evidence was saved as a local run artifact.' 'observedTool'

    $stopped = Send-Command $runPipe '/assist stop'
    Assert-True ($stopped.Message -like '*Stopped browser assistance*') 'The stop action closed the active interaction.'
    $startedWithSendScope = Send-Command $runPipe "/assist start `"$targetUrl`" --transfer-root `"$transferRoot`" --send-origin `"$targetOrigin`""
    $session = Get-Session $startedWithSendScope $runId
    $openAgain = Find-Reference $session 'Open details'
    $detailsAgain = Send-Command $runPipe "/assist click `"$openAgain`""
    $session = Get-Session $detailsAgain $runId
    $sendReference = Find-Reference $session 'Send local fixture'
    $sent = Send-Command $runPipe "/assist send `"$sendReference`""
    Assert-True ($sent.Message -like '*Completed send*' -and (Health).sendCount -eq 1) 'An explicitly scoped send reached only the local fixture.' 'observedTool'

    $events = Adapter-Events
    $result.adapterEvents = $events
    $result.observedTool += @(
        'Accessibility target names and DevTools target ID returned by the external browser process',
        'CDP click changed the local browser page and its action counter',
        'Adapter event count did not change after stale-reference or takeover rejection',
        'Explicitly scoped local upload, local download, and local form send',
        'Same browser target ID, paused owner, generation and action count after coordinator restart'
    )
    $result.status = 'passed'
    $result.finishedAt = [DateTimeOffset]::UtcNow.ToString('o')
    $receiptPath = Join-Path $out 'acceptance.json'
    $result | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $receiptPath
    Write-Output "F10 acceptance passed. Evidence: $receiptPath"
    Write-Output "Redacted screenshot: $imagePath"
    $leaveUi = $KeepUi.IsPresent
} catch {
    $result.status = 'failed'
    $result.error = $_.ToString()
    $result.finishedAt = [DateTimeOffset]::UtcNow.ToString('o')
    $result | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $out 'acceptance.json')
    throw
} finally {
    if ($workerServer -and -not $workerServer.HasExited) { $workerServer.Kill($true); $workerServer.WaitForExit(); $workerServer.Dispose() }
    if (-not $leaveUi) {
        foreach ($process in @($mainServer,$targetServer)) {
            if ($process -and -not $process.HasExited) { $process.Kill($true); $process.WaitForExit(); $process.Dispose() }
        }
        if ($browserProcess -and -not $browserProcess.HasExited) { $browserProcess.Kill($true); $browserProcess.WaitForExit(); $browserProcess.Dispose() }
    }
}
