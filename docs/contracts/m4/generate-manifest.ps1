#!/usr/bin/env pwsh
# K0 tool: generates docs/contracts/m4/manifest.sha256 from the contract artifacts.
# Deterministic: sorted by relative path, LF line endings, UTF-8 no BOM, trailing newline.
# Run from the repository root:  powershell -NoProfile -ExecutionPolicy Bypass -File docs/contracts/m4/generate-manifest.ps1
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path

$paths = @(
  'docs/contracts/m4/schemas/capabilities.schema.json',
  'docs/contracts/m4/schemas/common.schema.json',
  'docs/contracts/m4/schemas/cursor.schema.json',
  'docs/contracts/m4/schemas/fixture-envelope.schema.json',
  'docs/contracts/m4/schemas/identifiers.schema.json',
  'docs/contracts/m4/schemas/idempotency.schema.json',
  'docs/contracts/m4/schemas/notifications.schema.json',
  'docs/contracts/m4/schemas/review.schema.json',
  'src/Core/M4/Contracts/M4Contracts.cs'
)
$areas = 'identifiers','capabilities','cursor','idempotency','review','notifications'
$cases = 'active','completion','stale','duplicate','denied'
foreach ($area in $areas) {
  foreach ($case in $cases) {
    $paths += "tests/fixtures/m4/contracts/$area/$case.json"
  }
}
$paths = $paths | Sort-Object { $_ }

$sha256 = [System.Security.Cryptography.SHA256]::Create()
$lines = foreach ($p in $paths) {
  $full = Join-Path $repoRoot ($p -replace '/', '\')
  if (-not (Test-Path $full)) { throw "Missing contract artifact: $p" }
  $bytes = [System.IO.File]::ReadAllBytes($full)
  if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
    $bytes = $bytes[3..($bytes.Length - 1)]
  }
  $normalized = New-Object System.Collections.Generic.List[byte] $bytes.Length
  for ($i = 0; $i -lt $bytes.Length; $i++) {
    if ($bytes[$i] -eq 13 -and ($i + 1) -lt $bytes.Length -and $bytes[$i + 1] -eq 10) { continue }
    $normalized.Add($bytes[$i])
  }
  $digest = ($sha256.ComputeHash($normalized.ToArray()) | ForEach-Object { $_.ToString('x2') }) -join ''
  "{0}  {1}" -f $digest, $p
}

$content = ($lines -join "`n") + "`n"
[System.IO.File]::WriteAllText((Join-Path $repoRoot 'docs\contracts\m4\manifest.sha256'), $content, (New-Object System.Text.UTF8Encoding $false))
Write-Host "Wrote docs/contracts/m4/manifest.sha256 with $($paths.Count) entries."
