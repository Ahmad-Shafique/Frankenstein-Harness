param([string] $StateDirectory = (Join-Path $env:LOCALAPPDATA 'CustomHarness/fixture'),
    [switch] $CoordinatorOnly, [switch] $PassThru, [ValidateSet('Enable','Disable','Status')][string] $SignIn,
    [string] $StartupDirectory = [Environment]::GetFolderPath('Startup'))
$ErrorActionPreference = 'Stop'
$statePath = [IO.Path]::GetFullPath($StateDirectory)
if ($SignIn) {
    if (![IO.Directory]::Exists($StartupDirectory)) { throw 'The Startup directory is unavailable.' }
    $path = Join-Path $StartupDirectory 'Custom Harness Coordinator.lnk'
    $target = Join-Path ([Environment]::GetFolderPath('System')) 'WindowsPowerShell\v1.0\powershell.exe'
    $argsForShortcut = '-NoProfile -NonInteractive -WindowStyle Hidden -File "{0}" -StateDirectory "{1}" -CoordinatorOnly' -f
        $PSCommandPath, $statePath.TrimEnd('\','/')
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($path)
    $exists = Test-Path -LiteralPath $path
    $enabled = $exists -and $shortcut.TargetPath -eq $target -and $shortcut.Arguments -ceq $argsForShortcut
    if ($exists -and !$enabled -and $SignIn -ne 'Status') {
        throw 'The existing startup shortcut points to another package or state directory.'
    }
    if ($SignIn -eq 'Enable' -and !$exists) {
        $shortcut.TargetPath = $target
        $shortcut.Arguments = $argsForShortcut
        $shortcut.WorkingDirectory = $PSScriptRoot
        $shortcut.Save()
        $enabled = $true
    }
    if ($SignIn -eq 'Disable' -and $enabled) {
        Remove-Item -LiteralPath $path
        $enabled = $false
    }
    [pscustomobject]@{ Enabled = $enabled; Shortcut = $path }
    return
}
New-Item -ItemType Directory -Force -Path $statePath | Out-Null
$bytes = [Text.Encoding]::UTF8.GetBytes($statePath.TrimEnd('\','/').ToUpperInvariant())
$hash = [Security.Cryptography.SHA256]::Create()
try { $suffix = [BitConverter]::ToString($hash.ComputeHash($bytes)).Replace('-', '') }
finally { $hash.Dispose() }
$pipe = "CustomHarness.Fixture.$suffix"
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
    Start-Process -FilePath "$PSScriptRoot/desktop/Desktop.exe" -ArgumentList @('--m4-desktop', $pipe)
}
if ($PassThru) { [pscustomobject]@{ Pipe = $pipe; Coordinator = $server } }
