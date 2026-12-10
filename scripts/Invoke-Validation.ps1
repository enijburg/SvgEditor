[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$LockedRestore,
    [switch]$VerifyFormat,
    [switch]$EnforceCoverage
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$session = Join-Path $root ('artifacts/validation/' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff'))
New-Item -ItemType Directory -Path $session -Force | Out-Null
$results = [System.Collections.Generic.List[object]]::new()
function Invoke-Phase([string]$Name, [string[]]$Arguments) {
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    Write-Host "=== $Name ==="
    & dotnet @Arguments 2>&1 | Tee-Object -FilePath (Join-Path $session "$Name.log") | Out-Host
    $code = $LASTEXITCODE
    $results.Add(@{ name = $Name; exitCode = $code; elapsedSeconds = $timer.Elapsed.TotalSeconds })
    if ($code -ne 0) { throw "$Name failed with exit code $code" }
}
Push-Location $root
try {
    Invoke-Phase 'sdk' @('--version')
    Invoke-Phase 'sdk-info' @('--info')
    $restore = @('restore', 'SvgEditor.slnx')
    if ($LockedRestore) { $restore += '--locked-mode' }
    Invoke-Phase 'restore' $restore
    Invoke-Phase 'audit' @('list', 'SvgEditor.slnx', 'package', '--vulnerable', '--include-transitive')
    if ($VerifyFormat) {
        Invoke-Phase 'format' @('format', 'SvgEditor.slnx', '--verify-no-changes', '--no-restore')
    }
    Invoke-Phase 'build' @('build', 'SvgEditor.slnx', '-c', $Configuration, '--no-restore', '-warnaserror')
    $lockRoot = Join-Path $session 'lockfiles'
    $lockFiles = Get-ChildItem -Path (Join-Path $root 'src'), (Join-Path $root 'tst') -Recurse -File -Filter 'packages.lock.json'
    foreach ($lockFile in $lockFiles) {
        $relative = [IO.Path]::GetRelativePath($root, $lockFile.FullName)
        $destination = Join-Path $lockRoot $relative
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $lockFile.FullName -Destination $destination
    }

    $targets = @(
        @{ Name = 'web'; Project = 'tst/SvgEditor.Web.Tests/SvgEditor.Web.Tests.csproj'; Module = 'SvgEditor.Web' },
        @{ Name = 'api'; Project = 'tst/SvgEditor.Api.Tests/SvgEditor.Api.Tests.csproj'; Module = 'SvgEditor.Api' }
    )
    $coverageResults = foreach ($target in $targets) {
        $testDirectory = Join-Path $session ('tests/' + $target.Name)
        Invoke-Phase ('test-' + $target.Name) @('test', $target.Project, '-c', $Configuration, '--no-build', '--logger', 'trx', '--results-directory', $testDirectory, '--settings', (Join-Path $root 'coverlet.runsettings'), '--collect', 'XPlat Code Coverage')
        $reports = @(Get-ChildItem -Path $testDirectory -Recurse -File -Filter 'coverage.cobertura.xml')
        if ($reports.Count -eq 0) { throw "Coverage report missing for $($target.Name)" }

        # VSTest can retain a copy of the same collector attachment in the TRX
        # results directory. Identical reports are evidence of one run, not two.
        $hashes = @($reports | Get-FileHash -Algorithm SHA256 | Group-Object -Property Hash)
        if ($hashes.Count -eq 1) {
            $report = $reports[0]
        }
        else {
            # If copies differ, use only the attachment actually reported by
            # this test invocation; never average or silently pick the largest.
            $testLog = Join-Path $session ('test-' + $target.Name + '.log')
            $reportedPaths = @(Get-Content -LiteralPath $testLog | ForEach-Object { $_.Trim() })
            $reported = @($reports | Where-Object { $_.FullName -in $reportedPaths })
            if ($reported.Count -ne 1) {
                throw "Conflicting coverage reports for $($target.Name); cannot identify the collector attachment"
            }
            $report = $reported[0]
        }
        Write-Host "Coverage attachment: $($report.FullName)"
        [xml]$coverage = Get-Content -LiteralPath $report.FullName -Raw
        $package = @($coverage.coverage.packages.package | Where-Object { $_.name -eq $target.Module })
        if ($package.Count -ne 1) { throw "Coverage module $($target.Module) missing or ambiguous" }
        $lines = @($package[0].classes.class | ForEach-Object { $_.lines.line } | Where-Object { $_ -is [System.Xml.XmlElement] })
        if ($lines.Count -eq 0) { throw "No measured lines for $($target.Module)" }
        $lineRate = [double]::Parse($package[0].GetAttribute('line-rate'), [Globalization.CultureInfo]::InvariantCulture)
        $branchRate = [double]::Parse($package[0].GetAttribute('branch-rate'), [Globalization.CultureInfo]::InvariantCulture)
        $linePercent = [Math]::Round($lineRate * 100, 2)
        $branchPercent = [Math]::Round($branchRate * 100, 2)
        Write-Host "$($target.Module): line $linePercent%; branch $branchPercent%"
        [pscustomobject]@{
            module = $target.Module
            linePercent = $linePercent
            branchPercent = $branchPercent
            meetsTarget = ($lineRate -ge 0.95 -and $branchRate -ge 0.90)
        }
    }
    ConvertTo-Json -InputObject @($coverageResults) -Depth 4 | Set-Content (Join-Path $session 'coverage-summary.json')
    if ($EnforceCoverage -and @($coverageResults | Where-Object { -not $_.meetsTarget }).Count -gt 0) {
        throw 'Coverage gate failed (95% line / 90% branch).'
    }
    Write-Host "Validation PASSED: $session"
}
finally {
    ConvertTo-Json -InputObject @($results.ToArray()) -Depth 4 | Set-Content (Join-Path $session 'summary.json')
    Pop-Location
}
