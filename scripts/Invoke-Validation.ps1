[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$LockedRestore,
    [switch]$VerifyFormat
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
    Invoke-Phase 'test' @('test', 'SvgEditor.slnx', '-c', $Configuration, '--no-build', '--logger', 'trx', '--results-directory', (Join-Path $session 'tests'))
    Write-Host "Validation PASSED: $session"
}
finally {
    ConvertTo-Json -InputObject @($results.ToArray()) -Depth 4 | Set-Content (Join-Path $session 'summary.json')
    Pop-Location
}
