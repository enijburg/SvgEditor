<#
.SYNOPSIS
Runs SvgEditor validation with the animated console progress used by MyFinancials.
Command output is retained in per-phase logs; CI and redirected output use plain text.
Coverage is enforced by default for all five measured assemblies. Explicitly
use -EnforceCoverage:$false for diagnostic-only runs; these are not acceptance.
Restore is locked by default. -LockedRestore:$false explicitly permits graph
updates for dependency maintenance only and does not qualify as acceptance.
.EXAMPLE
pwsh ./scripts/Invoke-Validation.ps1
.EXAMPLE
pwsh ./scripts/Invoke-Validation.ps1 -NoProgress
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$LockedRestore = $true,
    [switch]$VerifyFormat,
    [switch]$EnforceCoverage = $true,
    [switch]$NoProgress,
    [switch]$InstallBrowserDependencies
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$sessionName = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff')
$session = Join-Path $root "artifacts/validation/$sessionName"
New-Item -ItemType Directory -Path $session -Force | Out-Null
$startedUtc = [DateTime]::UtcNow
$stepNames = @('sdk', 'sdk-info', 'architecture', 'restore', 'audit')
if ($VerifyFormat) { $stepNames += 'format' }
$stepNames += @('build', 'lockfiles', 'test-web', 'coverage-web', 'test-api', 'coverage-api', 'coverage', 'browser-publish', 'browser-install', 'test-browser')
$steps = @($stepNames | ForEach-Object {
    [pscustomobject]@{
        name = $_
        status = 'NOT RUN'
        detail = ''
        elapsedSeconds = $null
        exitCode = $null
        warnings = $null
    }
})
$coverageResults = [Collections.Generic.List[object]]::new()

# Ported from MyFinancials/scripts/Invoke-Validation.ps1
# Source revision d7354b2fd02ed988e6b66297b8a93a6a4281ffa6.
# The step label is widened for SvgEditor's module-specific phases.
# Animate only a real console. Plain output remains suitable for CI and transcripts.
$showLiveProgress = $false
if (-not $NoProgress -and $env:CI -ne 'true' -and $Host.Name -eq 'ConsoleHost' -and -not [Console]::IsOutputRedirected) {
    try {
        $showLiveProgress = [Console]::WindowWidth -ge 50 -and
            $null -ne (Get-Command Start-ThreadJob -ErrorAction SilentlyContinue)
    }
    catch {
        # Some hosts expose ConsoleHost but do not have a usable console window.
    }
}
$stepCount = $steps.Count

function Get-StepLabel {
    param([string] $Name)

    $step = $steps | Where-Object Name -eq $Name
    $index = [array]::IndexOf($steps, $step) + 1
    return '[{0}/{1}] {2,-12}' -f $index, $stepCount, $Name
}

function Start-StepProgress {
    param([string] $Label, [Diagnostics.Stopwatch] $Watch)

    if (-not $showLiveProgress) { return $null }

    # The worker renders the spinner only. Native commands still execute in
    # the original runspace with their existing arguments and log redirection.
    $stop = [Threading.ManualResetEventSlim]::new($false)
    try {
        $job = Start-ThreadJob -ArgumentList $Label, $Watch, $stop -ScriptBlock {
            param($Label, $Watch, $Stop)

            # Explicit code points also work when Windows PowerShell reads a BOM-less script.
            $frames = @([char]0x280B, [char]0x2819, [char]0x2839, [char]0x2838, [char]0x283C,
                [char]0x2834, [char]0x2826, [char]0x2827, [char]0x2807, [char]0x280F)
            $frame = 0
            while (-not $Stop.IsSet) {
                $line = '{0} {1} RUNNING  {2}' -f $Label, $frames[$frame],
                    $Watch.Elapsed.ToString('hh\:mm\:ss')
                [Console]::Write("`r{0,-48}" -f $line)
                $frame = ($frame + 1) % $frames.Count
                if ($Stop.Wait(150)) { break }
            }
        }
    }
    catch {
        $stop.Dispose()
        return $null
    }

    return [pscustomobject]@{ Job = $job; Stop = $stop }
}

function Stop-StepProgress {
    param($Progress)

    if ($null -eq $Progress) { return }

    $Progress.Stop.Set()
    try {
        $Progress.Job | Wait-Job -Timeout 2 -ErrorAction SilentlyContinue | Out-Null
    }
    finally {
        $Progress.Job | Remove-Job -Force -ErrorAction SilentlyContinue
        $Progress.Stop.Dispose()
    }
}

function Write-StepResult {
    param(
        [string] $Name,
        [ValidateSet('PASSED', 'FAILED')]
        [string] $Status,
        [string] $Duration,
        [switch] $ReplaceLine
    )

    $symbol = if ($Status -eq 'PASSED') { '+' } else { '!' }
    $line = '{0} {1} {2,-7}  {3}' -f (Get-StepLabel $Name), $symbol, $Status, $Duration
    if ($ReplaceLine) {
        $color = if ($Status -eq 'PASSED') { 'Green' } else { 'Red' }
        Write-Host ("`r{0,-48}" -f $line) -ForegroundColor $color
    }
    else {
        Write-Host $line.TrimEnd()
    }
}

function Invoke-Phase {
    param(
        [string]$Name,
        [string[]]$Arguments,
        [scriptblock]$Work
    )

    $step = $steps | Where-Object Name -eq $Name
    $log = Join-Path $session "$Name.log"
    $step.Status = 'RUNNING'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $progress = Start-StepProgress (Get-StepLabel $Name) $watch
    if ($null -eq $progress) { Write-Host "$(Get-StepLabel $Name)   RUNNING" }
    $exitCode = $null
    $errorMessage = $null
    try {
        if ($null -ne $Work) {
            & $Work *> $log
            $exitCode = 0
        }
        else {
            $global:LASTEXITCODE = $null
            & dotnet @Arguments *> $log
            $exitCode = $LASTEXITCODE
            if ($null -eq $exitCode) {
                throw 'The command did not return an exit code.'
            }
        }
    }
    catch {
        $errorMessage = $_.Exception.Message
        if ($null -ne $Work) { $exitCode = 1 }
        Add-Content -LiteralPath $log -Value ($_.ToString())
    }
    finally {
        $watch.Stop()
        Stop-StepProgress $progress
    }

    $duration = $watch.Elapsed.ToString('hh\:mm\:ss')
    $lines = @()
    if (Test-Path -LiteralPath $log) {
        $lines = @(Get-Content -LiteralPath $log)
    }
    $warnings = @($lines | Where-Object { $_ -match '(?i)\bwarning\s+([A-Z]+\d+|:)' } | Select-Object -Unique)
    $step.ElapsedSeconds = [Math]::Round($watch.Elapsed.TotalSeconds, 3)
    $step.ExitCode = $exitCode
    $step.Warnings = $warnings.Count
    $step.Detail = "duration $duration"
    if ($warnings.Count -gt 0) { $step.Detail += ", $($warnings.Count) distinct warning(s), see $log" }

    if ($Name -like 'test-*') {
        $counts = @($lines | Where-Object { $_ -match '(?i)(Passed!|Failed!)\s+-\s+Failed:' } |
            ForEach-Object { $_.Trim() })
        if ($counts.Count -gt 0) { $step.Detail += "; $($counts -join '; ')" }
    }
    elseif ($Name -eq 'sdk' -and $lines.Count -gt 0) {
        $step.Detail += "; SDK $($lines[0].Trim())"
    }

    if ($errorMessage -or $exitCode -ne 0) {
        $step.Status = 'FAILED'
        if ($errorMessage) { $step.Detail += "; $errorMessage" }
        elseif ($null -ne $exitCode) { $step.Detail += "; exit code $exitCode" }
        Write-StepResult $Name FAILED $duration -ReplaceLine:($null -ne $progress)
        $lines | Select-Object -Last 30 | ForEach-Object { Write-Host $_ }
        throw "Validation stopped at $Name."
    }

    $step.Status = 'PASSED'
    Write-StepResult $Name PASSED $duration -ReplaceLine:($null -ne $progress)
}

Write-Host "Logs: $session"
$failed = $false
$validationError = $null
$previousConsoleOutputEncoding = $null
$previousBrowserWebroot = $env:SVGEDITOR_BROWSER_WEBROOT
$previousBrowserArtifacts = $env:SVGEDITOR_BROWSER_ARTIFACTS
$revision = $null
Push-Location $root
try {
    if ($showLiveProgress) {
        try {
            if ([Console]::OutputEncoding.CodePage -ne 65001) {
                $previousConsoleOutputEncoding = [Console]::OutputEncoding
                [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
            }
        }
        catch {
            $showLiveProgress = $false
        }
    }
    $revision = & git rev-parse HEAD 2>$null
    if ($LASTEXITCODE -ne 0) { $revision = $null }
    Invoke-Phase 'sdk' @('--version')
    Invoke-Phase 'sdk-info' @('--info')
    Invoke-Phase -Name 'architecture' -Work {
        & (Join-Path $PSScriptRoot 'Test-Architecture.ps1')
    }
    Invoke-Phase -Name 'restore' -Work {
        $restore = @('restore', 'SvgEditor.slnx')
        if ($LockedRestore) {
            & (Join-Path $PSScriptRoot 'Test-DependencyLocks.ps1') -RepositoryRoot $root -Revision $revision
            $restore += '--locked-mode'
        }
        else {
            $restore += '-p:RestoreLockedMode=false'
        }
        & dotnet @restore
        if ($LASTEXITCODE -ne 0) { throw "Restore failed (exit $LASTEXITCODE)." }
    }
    # The .NET 10+ package list command otherwise performs an implicit restore.
    # Audit exactly the graph produced by the preceding explicit restore.
    Invoke-Phase 'audit' @('package', 'list', '--project', 'SvgEditor.slnx', '--vulnerable', '--include-transitive', '--no-restore')
    if ($VerifyFormat) {
        Invoke-Phase 'format' @('format', 'SvgEditor.slnx', '--verify-no-changes', '--no-restore')
    }
    Invoke-Phase 'build' @('build', 'SvgEditor.slnx', '-c', $Configuration, '--no-restore', '-warnaserror')
    Invoke-Phase -Name 'lockfiles' -Work {
        if ($LockedRestore) {
            & (Join-Path $PSScriptRoot 'Test-DependencyLocks.ps1') -RepositoryRoot $root -Revision $revision
        }
        & (Join-Path $PSScriptRoot 'Export-DependencyLocks.ps1') -RepositoryRoot $root -ValidationDirectory $session -Revision $revision
        if ($LockedRestore) {
            & (Join-Path $PSScriptRoot 'Test-DependencyLocks.ps1') -RepositoryRoot $root -Revision $revision -EvidenceDirectory $session
        }
    }

    $targets = @(
        @{ Name = 'web'; Project = 'tst/SvgEditor.Web.Tests/SvgEditor.Web.Tests.csproj'; Modules = @('SvgEditor.Core', 'SvgEditor.Application', 'SvgEditor.Web') },
        @{ Name = 'api'; Project = 'tst/SvgEditor.Api.Tests/SvgEditor.Api.Tests.csproj'; Modules = @('SvgEditor.Api', 'SvgEditor.Contracts') }
    )
    foreach ($target in $targets) {
        $testDirectory = Join-Path $session ('tests/' + $target.Name)
        Invoke-Phase ('test-' + $target.Name) @('test', $target.Project, '-c', $Configuration, '--no-build', '--logger', 'trx', '--results-directory', $testDirectory, '--settings', (Join-Path $root 'coverlet.runsettings'), '--collect', 'XPlat Code Coverage')
        Invoke-Phase -Name ('coverage-' + $target.Name) -Work {
            $reports = @(Get-ChildItem -Path $testDirectory -Recurse -File -Filter 'coverage.cobertura.xml')
            if ($reports.Count -eq 0) { throw "Coverage report missing for $($target.Name)" }
    
            # VSTest can retain a copy of the same collector attachment in the TRX
            # results directory. Identical reports are evidence of one run, not two.
            $hashes = @($reports | ForEach-Object { Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256 } | Group-Object -Property Hash)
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
            foreach ($module in $target.Modules) {
                $package = @($coverage.coverage.packages.package | Where-Object { $_.name -eq $module })
                if ($package.Count -ne 1) { throw "Coverage module $($module) missing or ambiguous" }
                $lines = @($package[0].classes.class | ForEach-Object { $_.lines.line } | Where-Object { $_ -is [System.Xml.XmlElement] })
                if ($lines.Count -eq 0) { throw "No measured lines for $($module)" }
                $lineRate = [double]::Parse($package[0].GetAttribute('line-rate'), [Globalization.CultureInfo]::InvariantCulture)
                $branchRate = [double]::Parse($package[0].GetAttribute('branch-rate'), [Globalization.CultureInfo]::InvariantCulture)
                $linePercent = [Math]::Round($lineRate * 100, 2)
                $branchPercent = [Math]::Round($branchRate * 100, 2)
                Write-Host "$($module): line $linePercent%; branch $branchPercent%"
                $coverageResults.Add([pscustomobject]@{
                    module = $module
                    linePercent = $linePercent
                    branchPercent = $branchPercent
                    meetsTarget = ($lineRate -ge 0.95 -and $branchRate -ge 0.90)
                })
            }
        }
    }
    Invoke-Phase -Name 'coverage' -Work {
        ConvertTo-Json -InputObject @($coverageResults.ToArray()) -Depth 4 |
            Set-Content -LiteralPath (Join-Path $session 'coverage-summary.json') -Encoding utf8
        & (Join-Path $PSScriptRoot 'Get-CoverageGaps.ps1') -ValidationDirectory $session -Revision $revision
        if ($EnforceCoverage -and @($coverageResults | Where-Object { -not $_.meetsTarget }).Count -gt 0) {
            throw 'Coverage gate failed (95% line / 90% branch).'
        }
    }

    # Publish into an isolated temporary directory rather than the evidence
    # directory: preserve logs/results, not a second copy of the entire runtime.
    $browserPublish = Join-Path ([IO.Path]::GetTempPath()) "svgeditor-browser-$sessionName-$([Guid]::NewGuid().ToString('N'))"
    try {
        Invoke-Phase 'browser-publish' @('publish', 'src/SvgEditor.Web/SvgEditor.Web.csproj', '-c', $Configuration,
            '--no-restore', '-warnaserror', '-o', $browserPublish)
        $env:SVGEDITOR_BROWSER_WEBROOT = Join-Path $browserPublish 'wwwroot'
        $env:SVGEDITOR_BROWSER_ARTIFACTS = Join-Path $session 'browser'
        New-Item -ItemType Directory -Path $env:SVGEDITOR_BROWSER_ARTIFACTS -Force | Out-Null

        Invoke-Phase -Name 'browser-install' -Work {
            [xml]$buildProps = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw
            $targetFramework = $buildProps.SelectSingleNode('/Project/PropertyGroup/TargetFramework').InnerText
            $installer = Join-Path $root "tst/SvgEditor.Browser.Tests/bin/$Configuration/$targetFramework/playwright.ps1"
            if (-not (Test-Path -LiteralPath $installer)) { throw "Playwright installer not found: $installer" }
            $installArguments = @('install')
            if ($IsLinux -and ($InstallBrowserDependencies -or $env:CI -eq 'true')) {
                $installArguments += '--with-deps'
            }
            $installArguments += 'chromium'
            & pwsh -NoLogo -NoProfile -File $installer @installArguments
            if ($LASTEXITCODE -ne 0) { throw "Playwright installation failed (exit $LASTEXITCODE)." }
        }
        Invoke-Phase -Name 'test-browser' -Work {
            & dotnet test 'tst/SvgEditor.Browser.Tests/SvgEditor.Browser.Tests.csproj' -c $Configuration --no-build --no-restore --logger trx --results-directory (Join-Path $session 'tests/browser')
            if ($LASTEXITCODE -ne 0) { throw "Browser tests failed (exit $LASTEXITCODE)." }
            if ($LockedRestore) {
                & (Join-Path $PSScriptRoot 'Test-DependencyLocks.ps1') -RepositoryRoot $root -Revision $revision -EvidenceDirectory $session
            }
        }
    }
    finally {
        if (Test-Path -LiteralPath $browserPublish) {
            Remove-Item -LiteralPath $browserPublish -Recurse -Force
        }
    }
}
catch {
    $failed = $true
    $validationError = $_.Exception.Message
    $runningStep = $steps | Where-Object Status -eq 'RUNNING'
    if ($runningStep) {
        $runningStep.Status = 'FAILED'
        $runningStep.Detail = $validationError
        Write-StepResult $runningStep.Name FAILED -ReplaceLine:$showLiveProgress
    }
    elseif (-not ($steps | Where-Object Status -eq 'FAILED')) {
        Write-Host "Validation error: $validationError"
    }
}
finally {
    try {
        if ($null -ne $previousConsoleOutputEncoding) {
            [Console]::OutputEncoding = $previousConsoleOutputEncoding
        }
    }
    catch {
        Write-Warning "Unable to restore console encoding: $($_.Exception.Message)"
    }
    finally {
        $env:SVGEDITOR_BROWSER_WEBROOT = $previousBrowserWebroot
        $env:SVGEDITOR_BROWSER_ARTIFACTS = $previousBrowserArtifacts
        Pop-Location
    }
}

$status = if ($failed) { 'FAILED' } else { 'PASSED' }
$elapsed = [Math]::Round(([DateTime]::UtcNow - $startedUtc).TotalSeconds, 2)
ConvertTo-Json -InputObject @($steps) -Depth 4 |
    Set-Content -LiteralPath (Join-Path $session 'summary.json') -Encoding utf8
$summary = [Collections.Generic.List[string]]::new()
$summary.Add("SvgEditor validation summary: $status")
$summary.Add("Session: $sessionName | $Configuration | elapsed: $elapsed s")
$summary.Add("Revision: $revision")
$coverageMode = if ($EnforceCoverage) { 'REQUIRED (95% line / 90% branch per assembly)' } else { 'REPORT ONLY (not acceptance)' }
$summary.Add("Coverage enforcement: $coverageMode")
$restoreMode = if ($LockedRestore) { 'LOCKED (NuGet --locked-mode)' } else { 'UNLOCKED (dependency maintenance only; not acceptance)' }
$summary.Add("Dependency restore: $restoreMode")
$summary.Add("Environment: $([System.Runtime.InteropServices.RuntimeInformation]::OSDescription) | PowerShell $($PSVersionTable.PSVersion)")
foreach ($step in $steps) {
    $summary.Add("  $($step.Name): $($step.Status) | $($step.Detail)")
}
foreach ($result in $coverageResults) {
    $summary.Add("  $($result.module): line $($result.linePercent)%; branch $($result.branchPercent)%; meets 95/90 target: $($result.meetsTarget)")
}
if ($validationError) { $summary.Add("Validation error: $validationError") }
$summary.Add("Artifacts: $session")
$summary.ToArray() | Set-Content -LiteralPath (Join-Path $session 'prompt-summary.txt') -Encoding utf8
Write-Host ""
Write-Host "=== COPY START: RUN SUMMARY ==="
$summary | ForEach-Object { Write-Host $_ }
Write-Host "=== COPY END: RUN SUMMARY ==="
if ($failed) { exit 1 }
Write-Host "Validation PASSED: $session"
