# SvgEditor

Browser-based SVG editor using Blazor WebAssembly, with optional Copilot assistance
through an ASP.NET Core API.

## Development

Install .NET SDK 11.0.101 (or a newer patch in the 11.0.1xx feature band),
the .NET 10 and ASP.NET Core 10 runtimes, and PowerShell 7.
The current target framework remains `net10.0` until platform modernization.
The AppHost opts into the Aspire CLI bundle with SDK-paired DNX resolution.
The normal MSTest suite uses a deterministic Copilot runtime fake and does not
require GitHub credentials or access to a model. Live Copilot smoke testing is a
separate acceptance activity.

```powershell
./scripts/Invoke-Validation.ps1
dotnet run --project src/SvgEditor.AppHost
```

The canvas can also run independently: `dotnet run --project src/SvgEditor.Web`.
The Copilot API is a development integration; do not expose it publicly before the
security boundary and production deployment acceptance checks are complete.

See [architecture decisions](docs/adr), [solution structure](SolutionStructure.md)
and [engineering roadmap](docs/engineering-roadmap.md).

## Validation evidence

The validation script collects per-module line/branch coverage and generated NuGet
lock files under `artifacts/validation/<session>`. Use `-EnforceCoverage` to
require 95% line and 90% branch coverage per measured module. During the initial
baseline phase the default run records coverage without enforcing those thresholds.

Interactive validation uses the same numbered, animated Braille progress display
as MyFinancials, with elapsed times and a copyable final summary. Native command
output is written to the phase logs; failures print the last 30 log lines.
Use `-NoProgress` for plain, non-animated output. CI automatically uses plain output.

## Architecture

Core and Application are platform-independent editing libraries; Contracts owns
one typed Copilot protocol used by the browser and API. The validation script
includes the mandatory project dependency graph check and measures Core,
Application, Web and API coverage separately. See [SolutionStructure.md](SolutionStructure.md).

## Copilot access

Copilot is disabled by default and unavailable in Production. The current SDK
uses the local host's Copilot identity, not a delegated browser identity. For
explicitly authorized single-operator development over HTTPS, see
[Copilot local setup and security boundary](docs/copilot-security.md). Do not
place the operator credential in browser configuration, source control or
shared environment files. The ordinary SVG editor does not require Copilot.

## Browser validation

The shared validation command includes published WebAssembly browser acceptance.
Playwright Chromium is installed into the normal user cache. On Linux, use
`./scripts/Invoke-Validation.ps1 -InstallBrowserDependencies` when OS browser
dependencies are missing. See [docs/browser-validation.md](docs/browser-validation.md).
