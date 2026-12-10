<#
.SYNOPSIS
Exports the actual NuGet lockfiles for every solution project, with revision
identity and SHA-256 evidence. Never synthesizes package resolutions.
.DESCRIPTION
During validation, copies the generated project lockfiles into its session.
For a completed session, -ExistingEvidence reads the archived copies instead
of the current checkout's generated lockfiles. The checkout must be at that
session's revision so its solution and target-framework inventory is correct.
#>
[CmdletBinding()]
param(
    [string]$RepositoryRoot = (Join-Path $PSScriptRoot '..'),
    [Parameter(Mandatory)][string]$ValidationDirectory,
    [string]$Revision,
    [switch]$ExistingEvidence
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $RepositoryRoot).Path
$directory = (Resolve-Path -LiteralPath $ValidationDirectory).Path
$lockRoot = Join-Path $directory 'lockfiles'

if ($ExistingEvidence) {
    $summary = Join-Path $directory 'prompt-summary.txt'
    if (-not (Test-Path -LiteralPath $summary -PathType Leaf)) {
        throw 'The original validation summary is missing.'
    }
    $summaryLines = @(Get-Content -LiteralPath $summary)
    $revisionLines = @($summaryLines | Where-Object { $_ -match '^Revision: [0-9a-f]{40}$' })
    if ($revisionLines.Count -ne 1) {
        throw 'The original validation revision is unavailable or ambiguous.'
    }
    $originalRevision = $revisionLines[0].Substring('Revision: '.Length)
    if ($Revision -and $Revision -cne $originalRevision) {
        throw 'The supplied revision differs from the original validation summary.'
    }
    $Revision = $originalRevision
}
if ($Revision -cnotmatch '^[0-9a-f]{40}$') {
    throw 'The original validation revision is required.'
}
$head = & git -C $root rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $head -cne $Revision) {
    throw 'The checkout must match the evidence revision.'
}

[xml]$solution = Get-Content -LiteralPath (Join-Path $root 'SvgEditor.slnx') -Raw
[xml]$buildProps = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw
$framework = $buildProps.SelectSingleNode('/Project/PropertyGroup/TargetFramework').InnerText
if ([string]::IsNullOrWhiteSpace($framework)) {
    throw 'The solution target framework is missing.'
}

$projects = @($solution.SelectNodes('//Project[@Path]') | ForEach-Object {
    $_.GetAttribute('Path').Replace('\', '/')
} | Sort-Object -Unique)
if ($projects.Count -eq 0) {
    throw 'No solution projects were found.'
}

$entries = [Collections.Generic.List[object]]::new()
$lockPaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($project in $projects) {
    if ($project -notmatch '^(src|tst)/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\.csproj$') {
        throw "Unexpected solution project path: $project"
    }
    if (-not (Test-Path -LiteralPath (Join-Path $root $project) -PathType Leaf)) {
        throw "Solution project missing: $project"
    }
    $relative = (Split-Path -Parent $project).Replace('\', '/') + '/packages.lock.json'
    if (-not $lockPaths.Add($relative)) {
        throw "More than one solution project shares lockfile $relative."
    }

    $destination = Join-Path $lockRoot $relative
    $source = if ($ExistingEvidence) { $destination } else { Join-Path $root $relative }
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "NuGet lockfile missing: $relative"
    }

    $lock = Get-Content -LiteralPath $source -Raw | ConvertFrom-Json -AsHashtable -Depth 100
    if ($lock -isnot [System.Collections.IDictionary] -or
        $lock.version -notin @(1, 2) -or
        $lock.dependencies -isnot [System.Collections.IDictionary] -or
        -not $lock.dependencies.Contains($framework)) {
        throw "Invalid or unsupported NuGet lockfile for $project (expected $framework)."
    }
    $targets = @(
        foreach ($target in ($lock.dependencies.Keys | Sort-Object)) {
            $dependencies = $lock.dependencies[$target]
            if ($dependencies -isnot [System.Collections.IDictionary]) {
                throw "Invalid dependency target $target in $relative."
            }
            [pscustomobject]@{
                name = $target
                entries = $dependencies.Count
            }
        }
    )

    if (-not $ExistingEvidence) {
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $source -Destination $destination -Force
    }

    $entries.Add([pscustomobject]@{
        project = $project
        path = $relative
        sha256 = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash
        formatVersion = $lock.version
        targets = $targets
    })
}

# Do not silently include unrelated project locks in a reviewed archive.
$archivedPaths = @(Get-ChildItem -LiteralPath $lockRoot -Recurse -File -Filter 'packages.lock.json' |
    ForEach-Object { [IO.Path]::GetRelativePath($lockRoot, $_.FullName).Replace('\', '/') })
foreach ($path in $archivedPaths) {
    if (-not $lockPaths.Contains($path)) {
        throw "Unexpected archived lockfile: $path"
    }
}
if ($archivedPaths.Count -ne $projects.Count) {
    throw 'The archived lockfile count does not match the solution inventory.'
}

$manifest = [pscustomobject]@{
    schemaVersion = 1
    revision = $Revision
    session = (Split-Path -Leaf $directory)
    targetFramework = $framework
    projectCount = $projects.Count
    lockfiles = $entries.ToArray()
}
$manifestPath = Join-Path $directory 'dependency-locks.json'
ConvertTo-Json -InputObject $manifest -Depth 10 | Set-Content -LiteralPath $manifestPath -Encoding utf8

$archive = Join-Path $directory 'dependency-locks.zip'
Compress-Archive -LiteralPath @($lockRoot, $manifestPath) -DestinationPath $archive -Force
Write-Output "Collected $($projects.Count) solution lockfiles: $archive"
