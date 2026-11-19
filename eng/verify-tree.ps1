param([string] $Repository = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'
$expected = (Resolve-Path -LiteralPath $Repository).ProviderPath
$actual = git -C $expected rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0 -or [IO.Path]::GetFullPath($actual) -ne $expected) {
    throw "Expected Git root at $expected"
}
$paths = @(git -C $expected -c core.quotePath=false ls-files --cached)
if ($LASTEXITCODE -ne 0) { throw 'Could not read Git index' }
$forbidden = @($paths | Where-Object {
    $_ -match '(?i)(^|/)(harness-samples|vendor-harnesses)/|\.(exe|msi|msix|7z|zip)$'
})
if ($forbidden.Count) { throw "Forbidden indexed paths: $($forbidden -join ', ')" }
