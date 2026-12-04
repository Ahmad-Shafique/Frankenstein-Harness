param(
    [Parameter(Mandatory = $true)]
    [string] $ProjectRoot
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $ProjectRoot).Path
$expectedPin = '9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb'
$actualPin = (& F:\Tools\Git\cmd\git.exe -C $root rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $actualPin -ne $expectedPin) {
    throw "Expected the verified T3 pin $expectedPin; found $actualPin."
}

$configPath = Join-Path $root 'apps/mobile/app.config.ts'
$config = [System.IO.File]::ReadAllText($configPath)
$identityMarker = 'Custom Harness (N0 APP-IDENTITY field 10)'
if (-not $config.Contains($identityMarker)) {
    $identityPatch = Join-Path $PSScriptRoot 'custom-harness-identity.patch'
    & F:\Tools\Git\cmd\git.exe -C $root apply --check $identityPatch
    if ($LASTEXITCODE -ne 0) { throw 'The N0 app identity patch did not apply cleanly.' }
    & F:\Tools\Git\cmd\git.exe -C $root apply $identityPatch
    if ($LASTEXITCODE -ne 0) { throw 'Applying the N0 app identity patch failed.' }
    $config = [System.IO.File]::ReadAllText($configPath)
}

$pluginSource = Join-Path $PSScriptRoot 'withCustomHarnessSigning.cjs'
$pluginDirectory = Join-Path $root 'apps/mobile/plugins'
New-Item -ItemType Directory -Path $pluginDirectory -Force | Out-Null
$pluginTarget = Join-Path $pluginDirectory 'withCustomHarnessSigning.cjs'
Copy-Item -LiteralPath $pluginSource -Destination $pluginTarget -Force

$pluginReference = '"./plugins/withCustomHarnessSigning.cjs",'
if (-not $config.Contains($pluginReference)) {
    $needle = '  plugins: ['
    if (([regex]::Matches($config, [regex]::Escape($needle))).Count -ne 1) {
        throw 'Expected exactly one Expo plugins array in app.config.ts.'
    }
    $config = $config.Replace($needle, "$needle`n    $pluginReference")
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($configPath, $config, $utf8NoBom)
}

Write-Output 'Custom Harness Android identity and signing plugin applied.'
