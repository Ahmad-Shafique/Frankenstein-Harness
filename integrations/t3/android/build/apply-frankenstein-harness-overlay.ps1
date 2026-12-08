param(
    [Parameter(Mandatory = $true)]
    [string] $ProjectRoot
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $ProjectRoot).Path
$expectedPin = '9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb'
$git = $env:GIT
if ($git) {
    if (Test-Path -LiteralPath $git -PathType Leaf) { $git = (Resolve-Path -LiteralPath $git).ProviderPath }
    else {
        $gitCommand = Get-Command $git -ErrorAction SilentlyContinue
        if ($gitCommand -and $gitCommand.CommandType -eq 'Application') { $git = $gitCommand.Source }
        else { throw "GIT override is not executable or on PATH: $env:GIT" }
    }
} else {
    $gitCommand = Get-Command git -ErrorAction SilentlyContinue
    if (!$gitCommand -or $gitCommand.CommandType -ne 'Application') { throw 'Git was not found on PATH. Install Git or set GIT to its executable.' }
    $git = $gitCommand.Source
}
$actualPin = (& $git -C $root rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $actualPin -ne $expectedPin) {
    throw "Expected the verified T3 pin $expectedPin; found $actualPin."
}

$configPath = Join-Path $root 'apps/mobile/app.config.ts'
$config = [System.IO.File]::ReadAllText($configPath)
$identityMarker = 'Frankenstein Harness (N0 APP-IDENTITY field 10)'
if (-not $config.Contains($identityMarker)) {
    $identityPatch = Join-Path $PSScriptRoot 'frankenstein-harness-identity.patch'
    & $git -C $root apply --check $identityPatch
    if ($LASTEXITCODE -ne 0) { throw 'The N0 app identity patch did not apply cleanly.' }
    & $git -C $root apply $identityPatch
    if ($LASTEXITCODE -ne 0) { throw 'Applying the N0 app identity patch failed.' }
    $config = [System.IO.File]::ReadAllText($configPath)
}

$pluginSource = Join-Path $PSScriptRoot 'withFrankensteinHarnessSigning.cjs'
$pluginDirectory = Join-Path $root 'apps/mobile/plugins'
New-Item -ItemType Directory -Path $pluginDirectory -Force | Out-Null
$pluginTarget = Join-Path $pluginDirectory 'withFrankensteinHarnessSigning.cjs'
Copy-Item -LiteralPath $pluginSource -Destination $pluginTarget -Force

$pluginReference = '"./plugins/withFrankensteinHarnessSigning.cjs",'
if (-not $config.Contains($pluginReference)) {
    $needle = '  plugins: ['
    if (([regex]::Matches($config, [regex]::Escape($needle))).Count -ne 1) {
        throw 'Expected exactly one Expo plugins array in app.config.ts.'
    }
    $config = $config.Replace($needle, "$needle`n    $pluginReference")
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($configPath, $config, $utf8NoBom)
}

# expo-observe 58.0.19 requires an EAS project ID while its native module is created,
# before the app can disable dispatching from JavaScript. Frankenstein Harness intentionally
# has no EAS project yet. Keep the module available for the relay-backed integration,
# but make it inert when the manifest has no project ID rather than crashing startup.
$observePackagePath = Join-Path $root 'apps/mobile/node_modules/expo-observe/package.json'
$observeSourcePath = Join-Path $root 'apps/mobile/node_modules/expo-observe/android/src/main/java/expo/modules/observe/ObservabilityManager.kt'
if (-not (Test-Path -LiteralPath $observePackagePath) -or -not (Test-Path -LiteralPath $observeSourcePath)) {
    throw 'Pinned expo-observe package source is unavailable; install dependencies before applying the overlay.'
}
$observePackage = Get-Content -LiteralPath $observePackagePath -Raw | ConvertFrom-Json
if ($observePackage.version -ne '58.0.19') {
    throw "Expected expo-observe 58.0.19, found $($observePackage.version); review its missing-project behavior before patching."
}
$observeSource = [System.IO.File]::ReadAllText($observeSourcePath).Replace("`r`n", "`n")
$observeMarker = '// Frankenstein Harness: no EAS project; disable native dispatch until one is configured.'
if (-not $observeSource.Contains($observeMarker)) {
    $oldField = '  private val baseManager: BaseObservabilityManager'
    $newField = '  private val baseManager: BaseObservabilityManager?'
    if ($observeSource.IndexOf($oldField, [System.StringComparison]::Ordinal) -lt 0 -or
        $observeSource.IndexOf($oldField, [System.StringComparison]::Ordinal) -ne $observeSource.LastIndexOf($oldField, [System.StringComparison]::Ordinal)) {
        throw 'Pinned expo-observe manager field changed; review the native overlay before applying.'
    }
    $observeSource = $observeSource.Replace($oldField, $newField)

    $oldInit = @'
    val projectId = manifest.projectId
    checkNotNull(projectId) {
      "Project ID is required to send observability metrics. Make sure you have configured it correctly in app.json."
    }
    val baseUrl = manifest.baseUrl ?: OBSERVE_DEFAULT_BASE_URL

    baseManager = BaseObservabilityManager(
      context = context,
      sessionManager = sessionManager,
      projectId = projectId,
      baseUrl = baseUrl,
      isDebugBuild = BuildConfig.DEBUG
    )
'@.TrimEnd("`r", "`n")
    $newInit = @'
    val projectId = manifest.projectId
    val baseUrl = manifest.baseUrl ?: OBSERVE_DEFAULT_BASE_URL

    // Frankenstein Harness: no EAS project; disable native dispatch until one is configured.
    baseManager = projectId?.let {
      BaseObservabilityManager(
        context = context,
        sessionManager = sessionManager,
        projectId = it,
        baseUrl = baseUrl,
        isDebugBuild = BuildConfig.DEBUG
      )
    }
'@.TrimEnd("`r", "`n")
    if ($observeSource.IndexOf($oldInit, [System.StringComparison]::Ordinal) -lt 0 -or
        $observeSource.IndexOf($oldInit, [System.StringComparison]::Ordinal) -ne $observeSource.LastIndexOf($oldInit, [System.StringComparison]::Ordinal)) {
        throw 'Pinned expo-observe initialization changed; review the native overlay before applying.'
    }
    $observeSource = $observeSource.Replace($oldInit, $newInit)

    $oldDispatch = @'
  suspend fun dispatchUnsentMetrics() {
    baseManager.dispatchUnsentMetrics()
  }

  suspend fun dispatchUnsentLogs() {
    baseManager.dispatchUnsentLogs()
  }

  suspend fun dispatchUnsentSpans() {
    baseManager.dispatchUnsentSpans()
  }

  fun scheduleBackgroundDispatch() {
    ObservabilityBackgroundWorker.scheduleBackgroundDispatch(
      context = context,
      projectId = baseManager.projectId,
      baseUrl = baseManager.baseUrl
    )
  }
'@.TrimEnd("`r", "`n")
    $newDispatch = @'
  suspend fun dispatchUnsentMetrics() {
    baseManager?.dispatchUnsentMetrics()
  }

  suspend fun dispatchUnsentLogs() {
    baseManager?.dispatchUnsentLogs()
  }

  suspend fun dispatchUnsentSpans() {
    baseManager?.dispatchUnsentSpans()
  }

  fun scheduleBackgroundDispatch() {
    baseManager?.let { manager ->
      ObservabilityBackgroundWorker.scheduleBackgroundDispatch(
        context = context,
        projectId = manager.projectId,
        baseUrl = manager.baseUrl
      )
    }
  }
'@.TrimEnd("`r", "`n")
    if ($observeSource.IndexOf($oldDispatch, [System.StringComparison]::Ordinal) -lt 0 -or
        $observeSource.IndexOf($oldDispatch, [System.StringComparison]::Ordinal) -ne $observeSource.LastIndexOf($oldDispatch, [System.StringComparison]::Ordinal)) {
        throw 'Pinned expo-observe dispatch methods changed; review the native overlay before applying.'
    }
    $observeSource = $observeSource.Replace($oldDispatch, $newDispatch)
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($observeSourcePath, $observeSource, $utf8NoBom)
}

# expo-observe ships a prebuilt local Maven AAR by default. Request a source build so
# the no-project guard above becomes part of the release APK instead of being shadowed
# by that prebuilt binary.
$mobilePackagePath = Join-Path $root 'apps/mobile/package.json'
$mobilePackage = [System.IO.File]::ReadAllText($mobilePackagePath)
$buildFromSourceMatches = [System.Text.RegularExpressions.Regex]::Matches(
    $mobilePackage,
    '(?s)("buildFromSource"\s*:\s*\[)(.*?)(\r?\n\s*\])'
)
if ($buildFromSourceMatches.Count -ne 1) {
    throw 'The pinned Expo autolinking buildFromSource list changed; review before patching.'
}
$buildFromSourceMatch = $buildFromSourceMatches[0]
$buildFromSourceNames = @(
    [System.Text.RegularExpressions.Regex]::Matches($buildFromSourceMatch.Groups[2].Value, '"([^"]+)"') |
        ForEach-Object { $_.Groups[1].Value } |
        Select-Object -Unique
)
foreach ($requiredSourceModule in @('expo-observe', 'expo-app-metrics', 'expo-eas-client', 'expo-updates-interface')) {
    if ($buildFromSourceNames -notcontains $requiredSourceModule) {
        $buildFromSourceNames += $requiredSourceModule
    }
}
$buildFromSourceLines = for ($index = 0; $index -lt $buildFromSourceNames.Count; $index++) {
    $comma = if ($index -lt ($buildFromSourceNames.Count - 1)) { ',' } else { '' }
    "        `"$($buildFromSourceNames[$index])`"$comma"
}
$replacementBuildFromSource = $buildFromSourceMatch.Groups[1].Value + "`n" +
    ($buildFromSourceLines -join "`n") + $buildFromSourceMatch.Groups[3].Value
$mobilePackage = $mobilePackage.Substring(0, $buildFromSourceMatch.Index) +
    $replacementBuildFromSource +
    $mobilePackage.Substring($buildFromSourceMatch.Index + $buildFromSourceMatch.Length)
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($mobilePackagePath, $mobilePackage, $utf8NoBom)

Write-Output 'Frankenstein Harness Android identity and signing plugin applied.'
