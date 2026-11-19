param([Parameter(Mandatory)][string] $Destination)
$ErrorActionPreference = 'Stop'
$parent = (Resolve-Path -LiteralPath (Split-Path -Parent ([IO.Path]::GetFullPath($Destination)))).ProviderPath
$target = Join-Path $parent (Split-Path -Leaf $Destination)
if (Test-Path -LiteralPath $target) { throw 'The fixture destination must be new.' }
New-Item -ItemType Directory -Path $target | Out-Null
Copy-Item "$PSScriptRoot/../tests/fixtures/csv/people.csv" $target
git -C $target init -b main
if ($LASTEXITCODE) { throw 'Fixture init failed.' }
git -C $target add people.csv
if ($LASTEXITCODE) { throw 'Fixture staging failed.' }
git -C $target -c user.name='Harness fixture' -c user.email='fixture@example.invalid' commit -m 'Seed CSV project'
if ($LASTEXITCODE) { throw 'Fixture commit failed.' }
if (git -C $target status --porcelain) { throw 'Fixture checkout is dirty.' }
if ($LASTEXITCODE) { throw 'Fixture status failed.' }
