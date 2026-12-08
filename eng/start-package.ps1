param([string] $StateDirectory = (Join-Path $env:LOCALAPPDATA 'FrankensteinHarness/fixture'),
    [switch] $CoordinatorOnly, [switch] $PassThru, [ValidateSet('Enable','Disable','Status')][string] $SignIn,
    [switch] $WindowSmoke,
    [string] $StartupDirectory = [Environment]::GetFolderPath('Startup'))
$ErrorActionPreference = 'Stop'
$statePath = [IO.Path]::GetFullPath($StateDirectory)
if ($SignIn) {
    if (![IO.Directory]::Exists($StartupDirectory)) { throw 'The Startup directory is unavailable.' }
    $path = Join-Path $StartupDirectory 'Frankenstein Harness Coordinator.lnk'
    $target = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'desktop/Desktop.exe'))
    $argsForShortcut = '--start-coordinator "{0}"' -f $statePath.TrimEnd('\','/')
    $legacyTarget = Join-Path ([Environment]::GetFolderPath('System')) 'WindowsPowerShell\v1.0\powershell.exe'
    $legacyArguments = '-NoProfile -NonInteractive -WindowStyle Hidden -File "{0}" -StateDirectory "{1}" -CoordinatorOnly' -f
        $PSCommandPath, $statePath.TrimEnd('\','/')
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($path)
    $exists = Test-Path -LiteralPath $path
    $enabled = $exists -and $shortcut.TargetPath -eq $target -and $shortcut.Arguments -ceq $argsForShortcut
    $legacy = $exists -and $shortcut.TargetPath -eq $legacyTarget -and $shortcut.Arguments -ceq $legacyArguments
    if ($exists -and !$enabled -and !$legacy -and $SignIn -ne 'Status') {
        throw 'The existing startup shortcut points to another package or state directory.'
    }
    if ($SignIn -eq 'Enable' -and (!$exists -or $legacy)) {
        $shortcut.TargetPath = $target
        $shortcut.Arguments = $argsForShortcut
        $shortcut.WorkingDirectory = $PSScriptRoot
        $shortcut.Save()
        $enabled = $true
        $legacy = $false
    }
    if ($SignIn -eq 'Disable' -and ($enabled -or $legacy)) {
        Remove-Item -LiteralPath $path
        $enabled = $false
        $legacy = $false
    }
    [pscustomobject]@{ Enabled = $enabled; Shortcut = $path; NeedsMigration = $legacy }
    return
}
New-Item -ItemType Directory -Force -Path $statePath | Out-Null
$bytes = [Text.Encoding]::UTF8.GetBytes($statePath.TrimEnd('\','/').ToUpperInvariant())
$hash = [Security.Cryptography.SHA256]::Create()
try { $suffix = [BitConverter]::ToString($hash.ComputeHash($bytes)).Replace('-', '') }
finally { $hash.Dispose() }
$pipe = "FrankensteinHarness.Fixture.$suffix"
$lockPath = Join-Path $statePath 'coordinator.lock'
$running = $false
if (Test-Path -LiteralPath $lockPath) {
    try {
        $probe = [IO.File]::Open($lockPath, 'Open', 'ReadWrite', 'None')
        $probe.Dispose()
    } catch [IO.IOException] {
        $running = $true
    }
}
$server = $null
if (!$running) {
    $server = Start-Process -PassThru -FilePath "$PSScriptRoot/coordinator/Coordinator.exe" -ArgumentList @(
        'serve', ('"' + $statePath.TrimEnd('\','/') + '"'), $pipe
    ) -WindowStyle Hidden
}
if (!$CoordinatorOnly) {
    $desktopArguments = @('--m4-desktop')
    if ($WindowSmoke) { $desktopArguments += '--smoke-handshake' }
    $desktopArguments += $pipe
    $desktopClient = Start-Process -PassThru -FilePath "$PSScriptRoot/desktop/Desktop.exe" -ArgumentList $desktopArguments
    if ($WindowSmoke) {
        if (!$desktopClient.WaitForExit(30000)) {
            Stop-Process -Id $desktopClient.Id -Force
            throw 'M4 desktop bridge handshake timed out.'
        }
        if ($desktopClient.ExitCode -ne 0) { throw "M4 desktop bridge handshake failed with $($desktopClient.ExitCode)." }
        Write-Output 'PASS M4 desktop window and bridge handshake'
    }
}
if ($PassThru) { [pscustomobject]@{ Pipe = $pipe; Coordinator = $server } }
