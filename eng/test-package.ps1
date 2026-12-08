param([Parameter(Mandatory)][string] $Archive, [Parameter(Mandatory)][string] $Evidence)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$python = $null
$pythonPrefix = @()
if ($env:PYTHON) {
    $command = Get-Command $env:PYTHON -ErrorAction SilentlyContinue
    if ($command -and $command.CommandType -eq 'Application') { $python = $command.Source }
    elseif (Test-Path -LiteralPath $env:PYTHON -PathType Leaf) { $python = (Resolve-Path -LiteralPath $env:PYTHON).ProviderPath }
    else { throw "PYTHON override is not executable or on PATH: $env:PYTHON" }
} else {
    foreach ($candidate in @('python3', 'python')) {
        $command = Get-Command $candidate -ErrorAction SilentlyContinue
        if ($command -and $command.CommandType -eq 'Application') { $python = $command.Source; break }
    }
    if (!$python) {
        $command = Get-Command py -ErrorAction SilentlyContinue
        if ($command -and $command.CommandType -eq 'Application') { $python = $command.Source; $pythonPrefix = @('-3') }
    }
    if (!$python) { throw 'Python 3 was not found on PATH. Install Python 3 or set PYTHON.' }
}
$writer = Join-Path $PSScriptRoot 'package/package.py'
$archiveAuditArgs = @($pythonPrefix) + @($writer, 'verify', '--archive', $Archive,
    '--source-ui', (Join-Path $root 'integrations/t3/desktop-ui'))
& $python @archiveAuditArgs
if ($LASTEXITCODE) { throw 'Shared package archive audit failed on the Windows-produced ZIP.' }
$unpacked = Join-Path $Evidence 'unpacked'
Expand-Archive -LiteralPath $Archive -DestinationPath $unpacked
$manifest = Get-Content "$unpacked/package.json" -Raw | ConvertFrom-Json
foreach ($file in $manifest.files) {
    if ((Get-FileHash -LiteralPath (Join-Path $unpacked $file.path)).Hash -ne $file.sha256) {
        throw "Packaged file hash mismatch for $($file.path)"
    }
}
$coordinator = Join-Path $unpacked 'coordinator/Coordinator.exe'
$desktop = Join-Path $unpacked 'desktop/Desktop.exe'
$state = Join-Path $Evidence 'portable state'
$launcher = Join-Path $unpacked 'Start-Harness.ps1'
$uiRoot = Join-Path $unpacked 'desktop/integrations/t3/desktop-ui'
foreach ($runtimePath in @('index.html', 'styles/tokens.css', 'styles/app.css', 'js/main.js', 'js/state.js', 'js/fixtures.js', 'js/announce.js', 'js/local-gateway/client.js', 'js/accessibility/core/announcer-policy.js', 'js/accessibility/core/focus-return-stack.js', 'js/accessibility/core/jump-anchoring.js', 'js/accessibility/core/motion-preference.js', 'js/accessibility/core/strings.js', 'js/accessibility/web/announcer.js', 'js/accessibility/web/focus-return.js', 'js/accessibility/web/jump-to-latest.js', 'js/accessibility/web/reduced-motion.js', 'fixtures/review/active.json')) {
    if (!(Test-Path -LiteralPath (Join-Path $uiRoot $runtimePath) -PathType Leaf)) {
        throw "Packaged M4 desktop UI file is missing: $runtimePath"
    }
}
$launcherText = Get-Content -LiteralPath $launcher -Raw
$launchPattern = '(?s)if\s*\(\s*!\s*\$CoordinatorOnly\s*\)\s*\{\s*\$desktopArguments\s*=\s*@\(\s*''--m4-desktop''\s*\).*?\$desktopArguments\s*\+=\s*\$pipe\s+\$desktopClient\s*=\s*Start-Process\s+-PassThru\s+-FilePath\s+"\$PSScriptRoot/desktop/Desktop\.exe"\s+-ArgumentList\s+\$desktopArguments'
if ($launcherText -notmatch $launchPattern) {
    throw 'The portable launcher does not select the M4 desktop view.'
}
$startup = (New-Item -ItemType Directory (Join-Path $Evidence 'isolated Startup')).FullName
$config = @{ StateDirectory = $state; StartupDirectory = $startup }
if ((& $launcher @config -SignIn Status).Enabled) { throw 'Sign-in startup was enabled by default.' }
$legacyTarget = Join-Path ([Environment]::GetFolderPath('System')) 'WindowsPowerShell\v1.0\powershell.exe'
$legacyArguments = '-NoProfile -NonInteractive -WindowStyle Hidden -File "{0}" -StateDirectory "{1}" -CoordinatorOnly' -f
    $launcher, $state.TrimEnd('\','/')
$legacyShortcut = (New-Object -ComObject WScript.Shell).CreateShortcut(
    (Join-Path $startup 'Frankenstein Harness Coordinator.lnk'))
$legacyShortcut.TargetPath = $legacyTarget
$legacyShortcut.Arguments = $legacyArguments
$legacyShortcut.WorkingDirectory = $unpacked
$legacyShortcut.Save()
if ((& $launcher @config -SignIn Status).NeedsMigration -ne $true) {
    throw 'The old PowerShell startup shortcut was not identified for migration.'
}
$registration = & $launcher @config -SignIn Enable
if (!$registration.Enabled -or !(& $launcher @config -SignIn Enable).Enabled -or
    !(& $launcher @config -SignIn Status).Enabled -or $registration.NeedsMigration) {
    throw 'Sign-in startup registration did not survive reopening.'
}
$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($registration.Shortcut)
$expectedStartupTarget = [IO.Path]::GetFullPath($desktop)
$expectedStartupArguments = '--start-coordinator "{0}"' -f $state.TrimEnd('\','/')
if ([IO.Path]::GetFullPath($shortcut.TargetPath) -ne $expectedStartupTarget -or
    $shortcut.Arguments -cne $expectedStartupArguments -or
    $shortcut.Arguments -match '(?i)powershell|pwsh|-file|-executionpolicy' -or
    (Test-Path -LiteralPath $state)) {
    throw 'Sign-in registration did not target the packaged desktop executable with isolated coordinator state.'
}
$launch = & $launcher -StateDirectory $state -CoordinatorOnly -PassThru
$pipe = $launch.Pipe
$server = $launch.Coordinator
if (!$server) { throw 'The launcher did not start a coordinator for the fresh state directory.' }
function Send([string] $Command, [string] $PipeName = $pipe) {
    $raw = & $coordinator send $PipeName ([guid]::NewGuid()) $Command
    if ($LASTEXITCODE) { throw 'Packaged coordinator client failed.' }
    $raw | ConvertFrom-Json
}
try {
    $first = Send '/goal Packaged reconnect'
    if ($null -eq $first.Run.Id) { throw 'The unpacked coordinator did not start a run.' }
    $reconnect = & $launcher -StateDirectory $state -CoordinatorOnly -PassThru
    if ($reconnect.Coordinator -or $reconnect.Pipe -ne $pipe) {
        throw 'The launcher did not reuse the running coordinator.'
    }
    $client = Start-Process -FilePath $desktop -ArgumentList @('--smoke', $pipe, $first.Run.Id) -PassThru -WindowStyle Hidden
    try {
        if (!$client.WaitForExit(15000)) { throw 'Packaged desktop connectivity check timed out.' }
        if ($client.ExitCode -ne 0) { throw "Packaged desktop connectivity check failed with $($client.ExitCode)." }
    } finally {
        if (!$client.HasExited) { Stop-Process -Id $client.Id }
        $client.Dispose()
    }

    $tempRoot = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\','/')
    $relocated = Join-Path $tempRoot ('Frankenstein Harness relocated ' + [guid]::NewGuid().ToString('N'))
    $launchCwd = Join-Path $tempRoot ('Frankenstein Harness cwd ' + [guid]::NewGuid().ToString('N'))
    $checkoutRoot = [IO.Path]::GetFullPath($root).TrimEnd('\','/')
    if ($relocated.StartsWith($checkoutRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Relocated-package smoke directory is inside the source checkout.'
    }
    New-Item -ItemType Directory -Path $relocated, $launchCwd | Out-Null
    Copy-Item -Path (Join-Path $unpacked '*') -Destination $relocated -Recurse -Force
    if (Test-Path -LiteralPath (Join-Path $relocated 'integrations/t3/desktop-ui')) {
        throw 'Relocated package contains a checkout-relative UI tree beside Desktop.exe.'
    }
    $hadUiOverride = Test-Path Env:M4_DESKTOP_UI_PATH
    $oldUiOverride = $env:M4_DESKTOP_UI_PATH
    Remove-Item Env:M4_DESKTOP_UI_PATH -ErrorAction SilentlyContinue
    try {
        $relocatedDesktop = Join-Path $relocated 'desktop/Desktop.exe'
        $directWindow = Start-Process -FilePath $relocatedDesktop `
            -ArgumentList @('--m4-desktop', '--smoke-handshake', $pipe) `
            -WorkingDirectory $launchCwd -PassThru -WindowStyle Hidden
        try {
            if (!$directWindow.WaitForExit(45000)) { throw 'Relocated direct Desktop.exe did not complete its M4 bridge handshake.' }
            if ($directWindow.ExitCode -ne 0) { throw "Relocated direct Desktop.exe returned $($directWindow.ExitCode) from the M4 handshake." }
        } finally {
            if (!$directWindow.HasExited) { Stop-Process -Id $directWindow.Id -Force }
            $directWindow.Dispose()
        }
        Push-Location $launchCwd
        try {
            $relocatedLauncher = Join-Path $relocated 'Start-Harness.ps1'
            & $relocatedLauncher -StateDirectory $state -WindowSmoke | Out-Host
        } finally { Pop-Location }
        Write-Output 'PASS relocated direct executable and launcher loaded bundled UI and completed the same M4 bridge handshake'
    } finally {
        if ($hadUiOverride) { $env:M4_DESKTOP_UI_PATH = $oldUiOverride }
        else { Remove-Item Env:M4_DESKTOP_UI_PATH -ErrorAction SilentlyContinue }
        Remove-Item -LiteralPath $relocated, $launchCwd -Recurse -Force -ErrorAction SilentlyContinue
    }

    $deadline = [DateTime]::UtcNow.AddSeconds(8)
    do {
        $next = Send '/status'
        if ($next.Run.Steps -gt $first.Run.Steps) { break }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($next.Run.Id -ne $first.Run.Id -or $next.Run.Steps -le $first.Run.Steps -or $server.HasExited) {
        throw 'Unpacked coordinator did not keep progressing after the desktop connectivity check.'
    }
    Write-Output "PASS unpacked Desktop and Coordinator $($manifest.version) shared run $($next.Run.Id)"

    Stop-Process -Id $server.Id
    if (!$server.WaitForExit(15000)) { throw 'Packaged coordinator did not stop before the startup test.' }
    $startupLaunch = Start-Process -FilePath $shortcut.TargetPath -ArgumentList $shortcut.Arguments `
        -WorkingDirectory $shortcut.WorkingDirectory -PassThru -WindowStyle Hidden
    try {
        if (!$startupLaunch.WaitForExit(30000)) { throw 'The startup shortcut target timed out.' }
        if ($startupLaunch.ExitCode -ne 0) { throw "The startup shortcut target failed with $($startupLaunch.ExitCode)." }
        $restored = Send '/status'
        if ($restored.Run.Id -ne $next.Run.Id -or $restored.Run.Steps -lt $next.Run.Steps) {
            throw 'Sign-in startup did not recover the persisted run from the configured state directory.'
        }
    } finally {
        if (!$startupLaunch.HasExited) { Stop-Process -Id $startupLaunch.Id }
        $startupLaunch.Dispose()
    }
    if ((& $launcher @config -SignIn Disable).Enabled -or (Test-Path -LiteralPath $registration.Shortcut) -or
        (& $launcher @config -SignIn Status).Enabled) {
        throw 'Sign-in startup registration was not removed.'
    }
    Write-Output "PASS direct desktop sign-in startup recovered persisted run $($restored.Run.Id)"

    $tempRoot = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\','/')
    $csvRoot = Join-Path $tempRoot ('hcsv-' + [guid]::NewGuid().ToString('N').Substring(0,8))
    $csvServer = $null
    try {
        New-Item -ItemType Directory -Path $csvRoot | Out-Null
        $csvProject = Join-Path $csvRoot 'p'
        & "$PSScriptRoot/new-csv-fixture.ps1" $csvProject | Out-Host
        $csvState = Join-Path $csvRoot 's'
        $csvLaunch = & $launcher -StateDirectory $csvState -CoordinatorOnly -PassThru
        $csvPipe = $csvLaunch.Pipe
        $csvServer = $csvLaunch.Coordinator
        if (!$csvServer) { throw 'The default packaged launcher did not start a fresh CSV coordinator.' }

        $selected = $null
        $readyBy = [DateTime]::UtcNow.AddSeconds(15)
        do {
            try {
                $raw = & $coordinator select-project $csvPipe ([guid]::NewGuid()) $csvProject 'HEAD'
                if ($LASTEXITCODE) { throw 'Packaged project selection failed.' }
                $selected = $raw | ConvertFrom-Json
            } catch {
                if ($csvServer.HasExited) { throw 'The packaged CSV coordinator exited during startup.' }
                Start-Sleep -Milliseconds 150
            }
        } while (!$selected -and [DateTime]::UtcNow -lt $readyBy)
        if (!$selected.Project) { throw 'The packaged coordinator did not accept the disposable CSV project.' }
        $csvHead = (git -C $csvProject rev-parse HEAD).Trim()
        if ($LASTEXITCODE) { throw 'Could not read the disposable CSV seed commit.' }
        $csvRun = Send '/run-csv' $csvPipe
        if (!$csvRun.Run.ProjectCsv -or $csvRun.Run.Project.BaseCommit -ne $csvHead) {
            throw 'The packaged coordinator did not start the selected CSV run from its pinned seed.'
        }

        $csvDeadline = [DateTime]::UtcNow.AddSeconds(90)
        do {
            $csvDone = Send '/status' $csvPipe
            if ($csvDone.Message -eq 'Completed') { break }
            if ($csvDone.Message -in 'Rejected','Cancelled' -or $csvServer.HasExited) {
                throw "The packaged unattended CSV run stopped: $($csvDone.Message)."
            }
            Start-Sleep -Milliseconds 200
        } while ([DateTime]::UtcNow -lt $csvDeadline)
        if ($csvDone.Message -ne 'Completed' -or $csvDone.Run.Steps -ne 20) {
            throw 'The packaged CSV run did not complete all 20 steps without steering input.'
        }
        $report = Send '/report' $csvPipe
        $accepted = $report.Report.AcceptedCommit
        $reference = 'refs/heads/harness/run-' + ([guid] $csvRun.Run.Id).ToString('N')
        $refCommit = (git -C $csvProject rev-parse --verify $reference).Trim()
        if ($LASTEXITCODE) { throw 'Could not read the accepted packaged run ref.' }
        $currentHead = (git -C $csvProject rev-parse HEAD).Trim()
        if ($LASTEXITCODE) { throw 'Could not verify the disposable project checkout.' }
        $checkoutStatus = git -C $csvProject status --porcelain
        if ($LASTEXITCODE) { throw 'Could not inspect the disposable project checkout.' }
        if (!$accepted -or $accepted -ne $refCommit -or $currentHead -ne $csvHead -or $checkoutStatus) {
            throw 'The packaged report did not match the accepted ref while preserving the source checkout.'
        }
        Write-Output "PASS default packaged launch completed CSV run $($csvRun.Run.Id) without steering; /report accepted $accepted"
    } finally {
        if ($csvServer) {
            if (!$csvServer.HasExited) { Stop-Process -Id $csvServer.Id -ErrorAction SilentlyContinue }
            if (!$csvServer.HasExited) { $null = $csvServer.WaitForExit(15000) }
            $csvServer.Dispose()
        }
        if (Test-Path -LiteralPath $csvRoot) {
            $resolvedCsvRoot = [IO.Path]::GetFullPath($csvRoot).TrimEnd('\','/')
            $resolvedParent = [IO.Path]::GetDirectoryName($resolvedCsvRoot).TrimEnd('\','/')
            if ($resolvedParent -ne $tempRoot -or
                [IO.Path]::GetFileName($resolvedCsvRoot) -notlike 'hcsv-*') {
                throw 'Refusing to remove a CSV package-test path outside its unique Temp folder.'
            }
            Remove-Item -LiteralPath $resolvedCsvRoot -Recurse -Force
        }
    }
} finally {
    Get-Process -Name Coordinator -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -eq $coordinator } |
        Stop-Process -ErrorAction SilentlyContinue
    $server.Dispose()
}
