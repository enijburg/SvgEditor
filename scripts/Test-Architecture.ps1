<#
.SYNOPSIS
Enforces the declared production project dependency graph.
The pure libraries must remain free of package, assembly and framework references.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$src = Join-Path $root 'src'
$graph = [ordered]@{
    'SvgEditor.Core' = @()
    'SvgEditor.Contracts' = @()
    'SvgEditor.Application' = @('SvgEditor.Core', 'SvgEditor.Contracts')
    'SvgEditor.Web' = @('SvgEditor.Application', 'SvgEditor.Core', 'SvgEditor.Contracts', 'SvgEditor.ServiceDefaults')
    'SvgEditor.Api' = @('SvgEditor.Contracts', 'SvgEditor.ServiceDefaults')
    'SvgEditor.AppHost' = @('SvgEditor.Api', 'SvgEditor.Web')
    'SvgEditor.ServiceDefaults' = @()
}

$projects = @(Get-ChildItem -LiteralPath $src -Filter '*.csproj' -File -Recurse)
$actualNames = @($projects | ForEach-Object { $_.BaseName } | Sort-Object)
$expectedNames = @($graph.Keys | Sort-Object)
if (($actualNames -join '|') -cne ($expectedNames -join '|')) {
    throw "Production project set differs from the architecture graph: $($actualNames -join ', ')"
}

foreach ($name in $graph.Keys) {
    $project = Join-Path $src "$name/$name.csproj"
    [xml]$xml = Get-Content -LiteralPath $project -Raw
    $expectedReferences = @($graph[$name] | Sort-Object)
    $actualReferences = @(
        foreach ($reference in $xml.SelectNodes('/Project/ItemGroup/ProjectReference')) {
            $include = $reference.GetAttribute('Include').Replace('\', '/')
            if (-not $include -or $include -match '[$*?]') {
                throw "$name contains a non-literal project reference."
            }
            $absolute = [IO.Path]::GetFullPath([IO.Path]::Combine((Split-Path -Parent $project), $include))
            $dependency = [IO.Path]::GetFileNameWithoutExtension($absolute)
            $expectedPath = [IO.Path]::GetFullPath((Join-Path $src "$dependency/$dependency.csproj"))
            if ($absolute -cne $expectedPath) {
                throw "$name references an unexpected project path: $include"
            }
            $dependency
        }
    ) | Sort-Object
    if (($actualReferences -join '|') -cne ($expectedReferences -join '|')) {
        throw "$name dependency boundary violated. Expected [$($expectedReferences -join ', ')]; actual [$($actualReferences -join ', ')]."
    }

    if ($name -in @('SvgEditor.Core', 'SvgEditor.Contracts', 'SvgEditor.Application')) {
        if ($xml.DocumentElement.GetAttribute('Sdk') -ne 'Microsoft.NET.Sdk' -or
            $xml.SelectNodes('/Project/ItemGroup/PackageReference | /Project/ItemGroup/FrameworkReference | /Project/ItemGroup/Reference').Count -ne 0) {
            throw "$name must remain a platform-independent BCL-only library."
        }
    }
    Write-Output "$name -> [$($actualReferences -join ', ')]"
}
Write-Output 'Architecture graph PASSED.'
