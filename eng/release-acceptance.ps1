param(
    [Parameter(Mandatory)][string] $Manifest,
    [string] $EvidenceIndex,
    [switch] $CreateIndex,
    [switch] $Finalize
)
$ErrorActionPreference = 'Stop'
if ($CreateIndex -and $Finalize) { throw 'Create the index before finalizing it.' }
$root = Split-Path -Parent $PSScriptRoot
$path = (Get-Item -LiteralPath $Manifest).FullName
$folder = Split-Path -Parent $path
$release = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json
# Earlier Release runs explicitly recorded this error after all automated gates passed.
$legacy = $release.status -eq 'blocked' -and $release.error -like 'Automated checks passed. Required release evidence is still open.*'
if ($release.scope -ne 'Release' -or $release.dirty -ne $false -or
    $release.sha -notmatch '^[0-9a-f]{40}$' -or
    (!$legacy -and $release.automationPassed -ne $true) -or
    $release.status -notin 'blocked','passed' -or
    (!$release.finished -and !$release.automationFinished)) {
    throw 'Acceptance requires a clean Release with completed automation.'
}
$commands = @($release.commands)
if (!$commands.Count -or @($commands | Where-Object { $null -eq $_.exitCode -or $_.exitCode -ne 0 }).Count) {
    throw 'A required automated command failed or has no result.'
}
foreach ($log in 'contracts.log','policy-mutations.log','package.log') {
    if ($commands.log -notcontains $log) {
        throw "Missing Release evidence: $log"
    }
}
foreach ($command in $commands) {
    # Earlier verifiers created no file for a successful, silent tree check.
    if ($legacy -and $command.log -eq 'tree.log') { continue }
    if (!$command.log -or !(Test-Path -LiteralPath (Join-Path $folder $command.log) -PathType Leaf)) {
        throw "Missing Release log: $($command.log)"
    }
}
$package = Get-Item -LiteralPath (Join-Path $folder $release.package.file)
if ((Get-FileHash -LiteralPath $package.FullName).Hash -ne $release.package.sha256) { throw 'Package digest mismatch.' }
$spec = (git -C $root show "$($release.sha):docs/HARNESS-HANDOVER.md") -join "`n"
if ($LASTEXITCODE) { throw 'Cannot read the acceptance criteria at the tested commit.' }
$sections = $spec -split '(?m)^## (?:9|10)\. '
if ($sections.Count -ne 3) { throw 'Release checklist missing from the tested commit.' }
$items = [regex]::Matches($sections[1], '(?m)^- \[([ xX])\] \*\*([^*]+)\.\*\*')
if ($items.Count -ne 14) { throw 'The 14 original release requirements could not be read from the tested commit.' }
$originalNames = @($items | ForEach-Object { $_.Groups[2].Value })
$names = $originalNames + @('Critical-policy mutation evidence','Verified release handover bundle')
if (!$EvidenceIndex) { $EvidenceIndex = Join-Path $folder 'acceptance-index.json' }
if ($CreateIndex) {
    $template = [ordered]@{sha=$release.sha; packageSha256=$release.package.sha256
        requirements=@(foreach ($name in $names) {
            [ordered]@{name=$name; status='open'; observation=''; artifact=''; sha256=''}
        })}
    $destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($EvidenceIndex)
    if (Test-Path -LiteralPath $destination) { throw "Evidence index already exists: $destination" }
    $temporary = "$destination.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        $template | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $temporary
        [IO.File]::Move($temporary, $destination)
    } finally { if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary } }
    Write-Host "Evidence index $destination"
}
$source = @{}
if (Test-Path -LiteralPath $EvidenceIndex -PathType Leaf) {
    $indexFile = Get-Item -LiteralPath $EvidenceIndex
    $index = Get-Content -Raw -LiteralPath $indexFile.FullName | ConvertFrom-Json
    if ($index.sha -ne $release.sha -or $index.packageSha256 -ne $release.package.sha256) {
        throw 'Evidence index belongs to a different candidate or package.'
    }
    foreach ($entry in $index.requirements) {
        if (!$entry.name -or $names -notcontains $entry.name -or $source.ContainsKey($entry.name)) {
            throw "Unknown or duplicate requirement: $($entry.name)"
        }
        $source[$entry.name] = $entry
    }
} elseif ($PSBoundParameters.ContainsKey('EvidenceIndex') -and $PSBoundParameters['EvidenceIndex']) {
    throw "Requested evidence index missing: $EvidenceIndex"
}

$open = @()
$accepted = @()
foreach ($name in $names) {
    $entry = $source[$name]
    if ($entry.status -ne 'passed') { $open += $name; continue }
    if ([string]::IsNullOrWhiteSpace($entry.observation) -or !$entry.artifact -or $entry.sha256 -notmatch '^[0-9a-f]{64}$') {
        throw "Incomplete sign-off for $name."
    }
    $file = $entry.artifact
    if (![IO.Path]::IsPathRooted($file)) { $file = Join-Path $indexFile.DirectoryName $file }
    $file = Get-Item -LiteralPath $file
    if (!$file.Length -or (Get-FileHash -LiteralPath $file.FullName).Hash -ne $entry.sha256) {
        throw "Evidence digest mismatch for $name."
    }
    if ($name -eq 'Verified release handover bundle') {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [IO.Compression.ZipFile]::OpenRead($file.FullName)
        try {
            $members = @($zip.Entries | Where-Object Name -eq $package.Name)
            if ($members.Count -ne 1) { throw 'The handover ZIP must contain one copy of the tested package.' }
            $stream = $members[0].Open()
            try { if ((Get-FileHash -InputStream $stream).Hash -ne $release.package.sha256) { throw 'Handover contains a different package.' } }
            finally { $stream.Dispose() }
        } finally { $zip.Dispose() }
    }
    $accepted += [ordered]@{name=$name; observation=$entry.observation; artifact=$file.FullName; sha256=$entry.sha256}
}
$originalPassed = @($originalNames | Where-Object { $open -notcontains $_ }).Count
$decision = [ordered]@{status=if ($open.Count) {'blocked'} else {'passed'}; sha=$release.sha
    runId=$release.runId; reviewed=[DateTimeOffset]::UtcNow.ToString('o')
    automatedCommandsPassed=$commands.Count; originalPassed=$originalPassed; originalTotal=$originalNames.Count
    originalPercent=[math]::Round(100 * $originalPassed / $originalNames.Count,1)
    supportingPassed=($accepted.Count - $originalPassed); supportingTotal=($names.Count - $originalNames.Count)
    packageSha256=$release.package.sha256; openRequirements=$open; acceptedEvidence=$accepted}
if ($Finalize) {
    # Keep the original automation manifest immutable. Each final review has its own receipt.
    $result = Join-Path $folder ("acceptance-" + [guid]::NewGuid().ToString('N') + '.json')
    $decision | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$result.tmp"
    [IO.File]::Move("$result.tmp",$result)
    Write-Host "Acceptance receipt $result"
    if ($open.Count) { throw "Open requirements: $($open -join ', ')" }
}
[pscustomobject]$decision
