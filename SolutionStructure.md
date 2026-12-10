# Solution structure

.NET SDK 11.0.101 builds net10.0 projects; framework modernization is a separate
workstream. Shared build/package settings live in Directory.Build.props and
Directory.Packages.props.

## Production projects

| Project | Responsibility | Direct internal dependencies |
|---|---|---|
| SvgEditor.Core | SVG model, geometry, JSON element contract, bounded XML | None |
| SvgEditor.Contracts | Typed Copilot commands and HTTP request/response DTOs | None |
| SvgEditor.Application | Editor state, history, editing slices, import/export, storage port, Copilot application | Core, Contracts |
| SvgEditor.Web | Blazor UI, safe render projection, browser storage, HTTP client, composition | Application, Core, Contracts, ServiceDefaults (conditional) |
| SvgEditor.Api | Copilot planning and validation, HTTP host, SDK adapter | Contracts, ServiceDefaults |
| SvgEditor.ServiceDefaults | Shared hosting and observability defaults | None |
| SvgEditor.AppHost | Aspire composition | API, Web |

Core, Application and Contracts are BCL-only libraries. The application cannot
reference the browser or server hosts. API and Web share exactly one typed
Copilot protocol, including the strokeWidth property for arrow commands.

The existing namespaces are retained deliberately during assembly extraction
to minimize mechanical churn and preserve source compatibility. Assembly
ownership and dependency direction, not legacy namespace prefixes, are the
authoritative boundaries. Namespace normalization and further slice decomposition
are separate refactorings.

## Tests and validation

The existing Web and API MSTest projects remain in place. The Web suite exercises
Core and Application along with the host adapter. Coverage is reported separately
for Core, Application, Web and API. Contracts contains declarative DTOs only;
its wire contract is verified by roundtrip tests rather than a line-coverage target.

```powershell
./scripts/Invoke-Validation.ps1
./scripts/Test-Architecture.ps1
dotnet run --project src/SvgEditor.AppHost
```

See [ADR-010](docs/adr/ADR-010-assembly-boundaries.md) and
[the engineering roadmap](docs/engineering-roadmap.md).
