<#
.SYNOPSIS
Creates revision-bound coverage diagnostics from a validation session.
.DESCRIPTION
Preserves collector attachments; class/method counters are diagnostics, not
replacement package rates. Generated types may share source locations.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ValidationDirectory,
    [string]$Revision
)

$ErrorActionPreference = 'Stop'
$directory = (Resolve-Path -LiteralPath $ValidationDirectory).Path
$out = Join-Path $directory 'coverage-diagnostics'
New-Item -ItemType Directory -Path $out -Force | Out-Null
if (-not $Revision) {
    $summary = Join-Path $directory 'prompt-summary.txt'
    if (Test-Path -LiteralPath $summary) {
        $revisionLines = @(Get-Content -LiteralPath $summary |
            Where-Object { $_ -match '^Revision: [0-9a-f]{40}$' })
        if ($revisionLines.Count -eq 1) {
            $Revision = $revisionLines[0].Substring('Revision: '.Length)
        }
    }
}
if ($Revision -cnotmatch '^[0-9a-f]{40}$') {
    throw 'Original validation revision missing. Supply the original revision, not the current HEAD.'
}

function Get-Attachment {
    param([string]$Suite)

    $reports = @(Get-ChildItem -LiteralPath (Join-Path $directory "tests/$Suite") -Recurse -File -Filter 'coverage.cobertura.xml')
    if ($reports.Count -eq 0) { throw "Coverage attachment missing for $Suite." }

    $hashes = @($reports | ForEach-Object { Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256 } |
        Group-Object -Property Hash)
    if ($hashes.Count -eq 1) { return $reports[0] }

    $reportedPaths = @(Get-Content -LiteralPath (Join-Path $directory "test-$Suite.log") |
        ForEach-Object { $_.Trim() })
    $reported = @($reports | Where-Object { $_.FullName -in $reportedPaths })
    if ($reported.Count -ne 1) {
        throw "Conflicting coverage attachments for $Suite."
    }
    return $reported[0]
}

function Get-LineMetrics {
    param([System.Xml.XmlElement[]]$Lines)

    $missing = [Collections.Generic.List[int]]::new()
    $partial = [Collections.Generic.List[object]]::new()
    $coveredBranches = 0
    $totalBranches = 0
    foreach ($line in $Lines) {
        $number = [int]$line.GetAttribute('number')
        if ([long]$line.GetAttribute('hits') -eq 0) {
            $missing.Add($number)
        }
        if ($line.GetAttribute('branch') -ieq 'true') {
            if ($line.GetAttribute('condition-coverage') -notmatch '\((\d+)/(\d+)\)\s*$') {
                throw "Invalid branch coverage at line $number."
            }
            $covered = [int]$Matches[1]
            $total = [int]$Matches[2]
            if ($covered -gt $total) { throw "Invalid branch counts at line $number." }
            $coveredBranches += $covered
            $totalBranches += $total
            if ($covered -lt $total) {
                $partial.Add([pscustomobject]@{
                    line = $number; covered = $covered; total = $total
                })
            }
        }
    }
    return [pscustomobject]@{
        measuredLines = $Lines.Count
        missedLines = $missing.Count
        measuredBranches = $totalBranches
        missedBranches = $totalBranches - $coveredBranches
        missingLineNumbers = @($missing.ToArray() | Sort-Object -Unique)
        partialBranches = $partial.ToArray()
    }
}

$targets = [ordered]@{
    web = @('SvgEditor.Core', 'SvgEditor.Application', 'SvgEditor.Web')
    api = @('SvgEditor.Api', 'SvgEditor.Contracts')
}
$modules = [Collections.Generic.List[object]]::new()
$attachments = [Collections.Generic.List[object]]::new()
$bundle = [Collections.Generic.List[string]]::new()
foreach ($suite in $targets.Keys) {
    $report = Get-Attachment $suite
    $destination = Join-Path $out "$suite.cobertura.xml"
    Copy-Item -LiteralPath $report.FullName -Destination $destination -Force
    $bundle.Add($destination)
    $attachments.Add([pscustomobject]@{
        suite = $suite
        file = [IO.Path]::GetFileName($destination)
        sha256 = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash
    })

    [xml]$xml = Get-Content -LiteralPath $destination -Raw
    foreach ($module in $targets[$suite]) {
        $packages = @($xml.SelectNodes('/coverage/packages/package') |
            Where-Object { $_.GetAttribute('name') -ceq $module })
        if ($packages.Count -ne 1) { throw "Coverage module $module is missing or ambiguous." }
        $package = $packages[0]
        $lineRate = [double]::Parse($package.GetAttribute('line-rate'), [Globalization.CultureInfo]::InvariantCulture)
        $branchRate = [double]::Parse($package.GetAttribute('branch-rate'), [Globalization.CultureInfo]::InvariantCulture)
        $classes = @(
            foreach ($class in $package.SelectNodes('classes/class')) {
                $metrics = Get-LineMetrics -Lines @($class.SelectNodes('lines/line'))
                if ($metrics.measuredLines -eq 0) { continue }
                $methods = @(
                    foreach ($method in $class.SelectNodes('methods/method')) {
                        $methodMetrics = Get-LineMetrics -Lines @($method.SelectNodes('lines/line'))
                        if ($methodMetrics.missedLines -eq 0 -and $methodMetrics.missedBranches -eq 0) { continue }
                        [pscustomobject]@{
                            name = $method.GetAttribute('name')
                            signature = $method.GetAttribute('signature')
                            metrics = $methodMetrics
                        }
                    }
                )
                [pscustomobject]@{
                    file = $class.GetAttribute('filename').Replace('\', '/')
                    name = $class.GetAttribute('name')
                    metrics = $metrics
                    methods = $methods
                }
            }
        )
        if ($classes.Count -eq 0) { throw "No measured classes for $module." }
        $fileGaps = @(
            foreach ($group in ($classes | Group-Object -Property file)) {
                $members = @($group.Group)
                $missingLocations = @($members | ForEach-Object { $_.metrics.missingLineNumbers } | Sort-Object -Unique)
                $partialLocations = @($members | ForEach-Object { $_.metrics.partialBranches } |
                    ForEach-Object { $_.line } | Sort-Object -Unique)
                $memberMetrics = @($members | ForEach-Object { $_.metrics })
                [pscustomobject]@{
                    file = $group.Name
                    measuredLines = ($memberMetrics | Measure-Object -Property measuredLines -Sum).Sum
                    missedLines = ($memberMetrics | Measure-Object -Property missedLines -Sum).Sum
                    measuredBranches = ($memberMetrics | Measure-Object -Property measuredBranches -Sum).Sum
                    missedBranches = ($memberMetrics | Measure-Object -Property missedBranches -Sum).Sum
                    missingLineNumbers = $missingLocations
                    partialBranchLineNumbers = $partialLocations
                    classes = $members
                }
            }
        )
        $sortProperties = @(
            @{ Expression = 'missedLines'; Descending = $true }
            @{ Expression = 'missedBranches'; Descending = $true }
            @{ Expression = 'file'; Descending = $false }
        )
        $fileGaps = @($fileGaps | Sort-Object -Property $sortProperties)
        $modules.Add([pscustomobject]@{
            module = $module
            suite = $suite
            linePercent = [Math]::Round($lineRate * 100, 2)
            branchPercent = [Math]::Round($branchRate * 100, 2)
            meetsTarget = $lineRate -ge 0.95 -and $branchRate -ge 0.90
            files = $fileGaps
        })
    }
}

$result = [pscustomobject]@{
    schemaVersion = 1
    revision = $Revision
    session = (Split-Path -Leaf $directory)
    notes = 'Official percentages come from package attributes. File/class/method counts may overlap at source lines; do not sum them into an alternative package rate. Contracts uses the API collector, matching the gate. Browser acceptance is separate.'
    attachments = $attachments.ToArray()
    modules = $modules.ToArray()
}
$json = Join-Path $out 'coverage-gaps.json'
ConvertTo-Json -InputObject $result -Depth 20 | Set-Content -LiteralPath $json -Encoding utf8
$bundle.Add($json)

$summaryLines = [Collections.Generic.List[string]]::new()
$summaryLines.Add("SvgEditor coverage gaps: $($result.revision)")
$summaryLines.Add("Session: $($result.session)")
$summaryLines.Add($result.notes)
foreach ($module in $result.modules) {
    $summaryLines.Add('')
    $summaryLines.Add("$($module.module): line $($module.linePercent)%; branch $($module.branchPercent)%")
    foreach ($file in $module.files | Where-Object { $_.missedLines -gt 0 -or $_.missedBranches -gt 0 }) {
        $summaryLines.Add("  $($file.file) | missed lines $($file.missedLines); missed branches $($file.missedBranches)")
        if ($file.missingLineNumbers.Count -gt 0) {
            $summaryLines.Add("    uncovered: $($file.missingLineNumbers -join ', ')")
        }
        if ($file.partialBranchLineNumbers.Count -gt 0) {
            $summaryLines.Add("    incomplete branches: $($file.partialBranchLineNumbers -join ', ')")
        }
    }
}
$summaryPath = Join-Path $out 'coverage-gaps.txt'
$summaryLines.ToArray() | Set-Content -LiteralPath $summaryPath -Encoding utf8
$bundle.Add($summaryPath)

$archive = Join-Path $directory 'coverage-diagnostics.zip'
Compress-Archive -LiteralPath ($bundle.ToArray()) -DestinationPath $archive -Force
Write-Output "Coverage diagnostics: $archive"
