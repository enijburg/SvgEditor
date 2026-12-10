# SvgEditor

Browser-based SVG editor using Blazor WebAssembly, with optional Copilot assistance
through an ASP.NET Core API.

## Development

Install .NET SDK 11.0.101 (or a newer patch in the 11.0.1xx feature band)
and PowerShell 7. All production and test projects target `net11.0`.
The AppHost uses Aspire 17.0.1 with the matching DNX-resolved CLI bundle.
A separate .NET 10 runtime is no longer required by this solution's tests.
See [ADR-016](docs/adr/ADR-016-platform-modernization.md).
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
lock files under `artifacts/validation/<session>`. Normal validation now
requires at least 95% line and 90% branch coverage independently in Core,
Application, Web, API and Contracts. The existing `-EnforceCoverage` switch
remains supported. An explicit `-EnforceCoverage:$false` run is diagnostic
only, not acceptance evidence; the copyable summary identifies this mode.
Published-WASM Playwright acceptance remains mandatory.
Local validation is authoritative; the repository owner has disabled CI.
The workflow is retained unchanged for optional future use.
See the [strict coverage acceptance](docs/coverage-hardening.md#increment-5--strict-local-acceptance).

Interactive validation uses the same numbered, animated Braille progress display
as MyFinancials, with elapsed times and a copyable final summary. Native command
output is written to the phase logs; failures print the last 30 log lines.
Use `-NoProgress` for plain, non-animated output. CI automatically uses plain output.

## Architecture

Core and Application are platform-independent editing libraries; Contracts owns
one typed Copilot protocol used by the browser and API. The validation script
includes the mandatory project dependency graph check and measures Core,
Application, Web, API and Contracts coverage separately. See [SolutionStructure.md](SolutionStructure.md).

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

## Editing capabilities

Use **New** to create a blank SVG with explicit dimensions. **Layers & style**
opens the inspector for primitive insertion, rotation, layers, z-order,
opacity/stroke/text controls and managed connectors. New shapes are placed
in document coordinates at the viewport center and may be inserted into an
editable layer. Use the existing canvas pointer and keyboard controls to
position them. Ctrl-click in the layer list for multiple selection. Layer
metadata persists in SVG and browser storage; hiding uses SVG display and
locking prevents ordinary editing of the layer and its descendants. See
[ADR-017](docs/adr/ADR-017-editor-capabilities.md) for precise limitations.

## Coverage hardening

Each validation session now includes `coverage-diagnostics.zip`, containing
both original Cobertura attachments, revision and session identity, SHA-256
hashes, and file/class/method-level gaps in JSON and plain text. Reconstruct
the diagnostics for an already completed validation session with:

```powershell
./scripts/Get-CoverageGaps.ps1 -ValidationDirectory artifacts/validation/<session>
```

The original package rates remain authoritative; source-mapped generated
classes can overlap on individual source lines. Do not treat diagnostic
class/method sums as a new coverage rate. Browser acceptance is separate.

## Dependency lockfile evidence

The lockfiles phase exports every solution project's actual NuGet
lockfile, its target-framework inventory and SHA-256 hash in
`dependency-locks.zip`. Missing or unexpected archived project locks
fail the phase. The package audit uses the graph from the explicit
restore instead of initiating another restore. All ten solution locks are
committed. Normal restore, build and validation require locked resolution;
the validation checks the committed/indexed/working lockfiles before restore
and again after build and browser acceptance. A deliberate dependency
update uses `dotnet restore SvgEditor.slnx --force-evaluate -p:RestoreLockedMode=false`,
followed by review and commit of the actual NuGet lockfile changes. The
explicit `-LockedRestore:$false` validation option is maintenance-only,
not acceptance evidence. See [dependency lockfiles](docs/dependency-lockfiles.md).
