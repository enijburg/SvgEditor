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
    'SvgEditor.AppHost' = @() # Aspire 17 runtime resources are path-based, not assembly references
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
# All solution projects inherit the same target framework. Keep the framework
# selection in one place; reject local overrides that would reintroduce a mixed
# runtime baseline unnoticed.
[xml]$buildProps = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw
$frameworks = @($buildProps.SelectNodes('/Project/PropertyGroup/TargetFramework'))
if ($frameworks.Count -ne 1 -or $frameworks[0].InnerText -cne 'net11.0') {
    throw 'The platform baseline requires one shared net11.0 target framework.'
}
foreach ($project in @(Get-ChildItem -LiteralPath $src, (Join-Path $root 'tst') -Filter '*.csproj' -File -Recurse)) {
    [xml]$projectXml = Get-Content -LiteralPath $project.FullName -Raw
    if ($projectXml.SelectNodes('/Project/PropertyGroup/TargetFramework | /Project/PropertyGroup/TargetFrameworks').Count -ne 0) {
        throw "$($project.Name) must inherit the shared target framework."
    }
}

# The orchestration graph is distinct from the assembly reference graph.
$appHostPath = Join-Path $src 'SvgEditor.AppHost'
[xml]$appHostProject = Get-Content -LiteralPath (Join-Path $appHostPath 'SvgEditor.AppHost.csproj') -Raw
$packages = @($appHostProject.SelectNodes('/Project/ItemGroup/PackageReference') |
    ForEach-Object { $_.GetAttribute('Include') })
if ($appHostProject.DocumentElement.GetAttribute('Sdk') -cne 'Microsoft.NET.Sdk' -or
    'Aspire.Hosting.AppHost' -cnotin $packages -or 'Aspire.Hosting.Dotnet' -cnotin $packages -or
    $appHostProject.SelectSingleNode('/Project/PropertyGroup/AspireUseCliBundle').InnerText -cne 'true') {
    throw 'AppHost must use the Aspire 17 standard SDK and CLI bundle.'
}

$appHostSource = Get-Content -LiteralPath (Join-Path $appHostPath 'AppHost.cs') -Raw
if ($appHostSource -match '\bAddProject\s*[<(]|\bAddCSharpApp\s*\(') {
    throw 'AppHost contains an obsolete Aspire project registration.'
}
$resourcePaths = [ordered]@{
    'svgeditor-api' = '../SvgEditor.Api/SvgEditor.Api.csproj'
    'svgeditor-web' = '../SvgEditor.Web/SvgEditor.Web.csproj'
}
$registrations = [regex]::Matches($appHostSource, 'AddDotnetProject\s*\(\s*"([^"]+)"\s*,\s*"([^"]+)"')
if ($registrations.Count -ne $resourcePaths.Count) {
    throw 'AppHost resource registrations differ from the declared orchestration graph.'
}
foreach ($registration in $registrations) {
    $resource = $registration.Groups[1].Value
    $path = $registration.Groups[2].Value
    if ($resource -cnotin $resourcePaths.Keys -or $path -cne $resourcePaths[$resource] -or
        -not (Test-Path -LiteralPath (Join-Path $appHostPath $path) -PathType Leaf)) {
        throw "Unexpected AppHost resource: $resource -> $path"
    }
}
foreach ($resource in $resourcePaths.Keys) {
    if (@($registrations | Where-Object { $_.Groups[1].Value -ceq $resource }).Count -ne 1) {
        throw "AppHost resource $resource must be registered exactly once."
    }
}
Write-Output 'Shared net11.0 target framework and Aspire 17 orchestration registrations PASSED.'
Write-Output 'Architecture graph PASSED.'
