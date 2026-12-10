<#
.SYNOPSIS
Verifies that every solution project uses the lockfile committed at the
specified revision. Compares both the Git index and working-tree content.
Optionally verifies the session archive against the live lockfile bytes.
#>
[CmdletBinding()]
param(
    [string]$RepositoryRoot = (Join-Path $PSScriptRoot '..'),
    [Parameter(Mandatory)][string]$Revision,
    [string]$EvidenceDirectory
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $RepositoryRoot).Path

function Invoke-GitChecked {
    param([Parameter(Mandatory)][string[]]$Arguments)
    $result = & git -C $root @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Git lockfile verification failed: $($Arguments -join ' ')"
    }
    return $result
}

if ($Revision -cnotmatch '^[0-9a-f]{40}$') {
    throw 'A full Git revision is required for locked restore.'
}
$head = Invoke-GitChecked -Arguments @('rev-parse', 'HEAD')
if ($head -cne $Revision) {
    throw 'The checkout revision changed during validation.'
}

[xml]$solution = Get-Content -LiteralPath (Join-Path $root 'SvgEditor.slnx') -Raw
$projects = @($solution.SelectNodes('//Project[@Path]') | ForEach-Object {
    $_.GetAttribute('Path').Replace('\', '/')
})
if ($projects.Count -eq 0) {
    throw 'No solution projects were found.'
}
$expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($project in $projects) {
    if ($project -cnotmatch '^(src|tst)/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\.csproj$' -or
        -not (Test-Path -LiteralPath (Join-Path $root $project) -PathType Leaf)) {
        throw "Invalid or missing solution project: $project"
    }
    $relative = (Split-Path -Parent $project).Replace('\', '/') + '/packages.lock.json'
    if (-not $expected.Add($relative)) {
        throw "More than one solution project shares lockfile $relative."
    }
}

$committed = @(Invoke-GitChecked -Arguments @('ls-tree', '-r', '--name-only', $Revision, '--', 'src', 'tst') |
    Where-Object { $_ -cmatch '(^|/)packages\.lock\.json$' })
$indexed = @(Invoke-GitChecked -Arguments @('ls-files', '--cached', '--', 'src', 'tst') |
    Where-Object { $_ -cmatch '(^|/)packages\.lock\.json$' })
$untracked = @(Invoke-GitChecked -Arguments @('ls-files', '--others', '--exclude-standard', '--', 'src', 'tst') |
    Where-Object { $_ -cmatch '(^|/)packages\.lock\.json$' })
foreach ($relative in $expected) {
    if ($relative -cnotin $committed) {
        throw "Expected lockfile is not committed: $relative"
    }
    if ($relative -cnotin $indexed) {
        throw "Expected lockfile is not in the index: $relative"
    }
}
foreach ($relative in @($committed + $indexed + $untracked)) {
    if (-not $expected.Contains($relative)) {
        throw "Unexpected lockfile outside the solution inventory: $relative"
    }
}
if ($committed.Count -ne $expected.Count -or $indexed.Count -ne $expected.Count -or $untracked.Count -ne 0) {
    throw 'Committed, indexed and working-tree lockfile inventories differ.'
}

$manifestEntries = @{}
$evidenceRoot = $null
if ($EvidenceDirectory) {
    $evidenceRoot = (Resolve-Path -LiteralPath $EvidenceDirectory).Path
    $manifestPath = Join-Path $evidenceRoot 'dependency-locks.json'
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    if ($manifest.schemaVersion -ne 1 -or $manifest.revision -cne $Revision -or
        $manifest.session -cne (Split-Path -Leaf $evidenceRoot) -or
        $manifest.projectCount -ne $expected.Count -or
        @($manifest.lockfiles).Count -ne $expected.Count) {
        throw 'Dependency evidence manifest does not match the validation revision or solution inventory.'
    }
    foreach ($entry in $manifest.lockfiles) {
        if (-not $expected.Contains([string]$entry.path) -or
            $manifestEntries.ContainsKey($entry.path) -or
            $entry.sha256 -cnotmatch '^[0-9A-F]{64}$') {
            throw 'Invalid or duplicate dependency evidence entry.'
        }
        $manifestEntries.Add($entry.path, $entry.sha256)
    }
}

foreach ($relative in ($expected | Sort-Object)) {
    $fullPath = Join-Path $root $relative
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
        throw "Expected lockfile is missing from the working tree: $relative"
    }

    $committedBlob = Invoke-GitChecked -Arguments @('rev-parse', '--verify', ($Revision + ':' + $relative))
    $indexedBlob = Invoke-GitChecked -Arguments @('rev-parse', '--verify', (':' + $relative))
    if ($indexedBlob -cne $committedBlob) {
        throw "Lockfile has staged changes: $relative"
    }

    # Use Git's path-aware clean conversion to allow ordinary Windows CRLF /
    # Linux LF checkouts. Unlike git status this reads the file even when an
    # index entry is marked assume-unchanged or skip-worktree.
    $workingBlob = Invoke-GitChecked -Arguments @('hash-object', ('--path=' + $relative), '--', $relative)
    if ($workingBlob -cne $committedBlob) {
        throw "Lockfile has uncommitted changes: $relative"
    }

    if ($evidenceRoot) {
        $archived = Join-Path (Join-Path $evidenceRoot 'lockfiles') $relative
        $liveHash = (Get-FileHash -LiteralPath $fullPath -Algorithm SHA256).Hash
        $archivedHash = (Get-FileHash -LiteralPath $archived -Algorithm SHA256).Hash
        if ($liveHash -cne $archivedHash -or $liveHash -cne $manifestEntries[$relative]) {
            throw "Lockfile evidence differs from the validated working tree: $relative"
        }
    }
}

if ($evidenceRoot) {
    Write-Output "Verified $($expected.Count) committed lockfiles and archived SHA-256 hashes."
}
else {
    Write-Output "Verified $($expected.Count) committed lockfiles against revision $Revision."
}
