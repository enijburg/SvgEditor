# Solution structure

.NET SDK 11.0.101 builds all production and test projects for net11.0.
Shared build/package settings live in Directory.Build.props and
Directory.Packages.props. Aspire 17.0.1 uses explicit hosting packages
rather than the obsolete AppHost SDK.

## Production projects

| Project | Responsibility | Direct internal dependencies |
|---|---|---|
| SvgEditor.Core | SVG model, geometry, JSON element contract, bounded XML | None |
| SvgEditor.Contracts | Typed Copilot protocol and deterministic proposal validation | None |
| SvgEditor.Application | Editor state, history, editing slices, import/export, storage port, Copilot application | Core, Contracts |
| SvgEditor.Web | Blazor UI, safe render projection, browser storage, HTTP client, composition | Application, Core, Contracts, ServiceDefaults (conditional) |
| SvgEditor.Api | Copilot planning and validation, HTTP host, SDK adapter | Contracts, ServiceDefaults |
| SvgEditor.ServiceDefaults | Shared hosting and observability defaults | None |
| SvgEditor.AppHost | Aspire composition of path-based API and Web resources | None (runtime orchestration only) |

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
for Core, Application, Web, API and Contracts. Contracts validation coverage is
reported from the API test suite; shared protocol and local preview tests also
run in the Web suite.

```powershell
./scripts/Invoke-Validation.ps1
./scripts/Test-Architecture.ps1
dotnet run --project src/SvgEditor.AppHost
```

See [ADR-010](docs/adr/ADR-010-assembly-boundaries.md) and
[the engineering roadmap](docs/engineering-roadmap.md).

## Browser acceptance

SvgEditor.Browser.Tests has no production project reference. Its isolated
HTTPS static-file host serves the published Web bundle; Chromium runs the
actual UI and JavaScript interop. Browser tests use synthetic SVG and mocked
Copilot HTTP responses. The mandatory validation script publishes the bundle,
installs pinned Playwright Chromium, and runs browser tests. See ADR-015.

The AppHost has no compile-time project references. Its resource graph is
separately checked by `scripts/Test-Architecture.ps1`; the solution build still
builds every project. Live Aspire readiness is a separate acceptance check.

## Editor capabilities

The application owns the NewDocument, AddElement, RotateElements,
ReorderElements, CreateLayer, UpdateLayer and UpdatePresentation slices.
Core owns LayerPolicy and affine operations. Web's inspector dispatches
public commands and projects the document's layer tree; it does not mutate
SVG attributes or history. New document is a deliberate session replacement;
all other editing commands use the same atomic commit boundary.

## Strict coverage acceptance

The local validation entry point enforces 95% line and 90% branch
coverage per measured Core, Application, Web, API and Contracts
assembly by default. A report-only run is diagnostic, not acceptance.
The separate published-WASM browser suite is mandatory. Production Web
composition is owned by WebServiceRegistration.AddSvgEditorServices;
Program.cs owns only WebAssembly host startup and root components.
API transport integration is owned by CopilotSdkTransport, with
CopilotSessionRunner owning reviewed session configuration, lifecycle,
terminal events and cooperative deadlines. Native component interaction
and deterministic transport tests do not establish live integration
acceptance. See docs/coverage-hardening.md and ADR-018.

## Document session ownership (ADR-019)

Application's EditorState exclusively owns committed documents, selection and
undo/redo history. The public document projection is a detached copy of the
existing mutable Core SVG model; the history projection is a value and the
selection is a read-only set. Core serialization and SVG interchange are not
changed. The internal transaction boundary clones the returned edit result
before publication, preventing retained draft references from mutating committed
state. Web's canvas and layer inspector each cache a private detached projection
per document revision. The explicit load operation replaces a session document;
all ordinary document edits and history transitions use Application operations.
See [ADR-019](docs/adr/ADR-019-document-session-encapsulation.md).
