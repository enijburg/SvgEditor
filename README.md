# SvgEditor

Browser-based SVG editor using Blazor WebAssembly, with optional Copilot assistance
through an ASP.NET Core API.

## Development

Install the .NET SDK selected by `global.json` and PowerShell 7.

```powershell
./scripts/Invoke-Validation.ps1
dotnet run --project src/SvgEditor.AppHost
```

The canvas can also run independently: `dotnet run --project src/SvgEditor.Web`.
The Copilot API is a development integration; do not expose it publicly before the
security boundary and production deployment acceptance checks are complete.

See [architecture decisions](docs/adr), [solution structure](SolutionStructure.md)
and [engineering roadmap](docs/engineering-roadmap.md).
