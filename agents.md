# agents.md – SvgEditor Development Principles

This document anchors the architectural principles and coding conventions for all contributors
(human or AI) working on the **SvgEditor** codebase. Any automated agent must adhere to these
rules before proposing or committing changes.

---

## 1. Project Purpose

**SvgEditor** is a .NET 11 Blazor WebAssembly application for creating and editing SVG graphics
in the browser. Core capabilities include:

- Interactive canvas with element selection, move, resize, and rotate
- Shape primitives: rect, circle, ellipse, line, polyline, polygon, path, text
- Style panel: fill, stroke, opacity, font properties
- Layer management (z-order, show/hide, lock)
- Undo/redo history
- Import/export of `.svg` files via the browser File API
- Document state persisted to `localStorage` so work survives page reloads

---

## 2. Architecture: Vertical Slice Architecture (VSA)

Each feature lives in its own directory under `src/SvgEditor.Web/Features/`.  
A "slice" owns everything it needs: command/query, handler, page/component, and validator.  
Shared cross-cutting code lives in `src/SvgEditor.Web/Shared/`.

```
src/SvgEditor.Web/
├── Features/
│   ├── Canvas/
│   │   ├── Models/            ← SvgDocument, SvgElement, BoundingBox, …
│   │   ├── AddElement/        ← command + handler
│   │   ├── UpdateElement/
│   │   ├── DeleteElement/
│   │   ├── SelectElement/
│   │   ├── ReorderElements/   ← layer z-order
│   │   └── CanvasPage/        ← .razor page + supporting components
│   ├── History/
│   │   ├── Models/            ← HistoryEntry, HistoryStack
│   │   ├── PushHistory/
│   │   └── UndoRedo/
│   ├── Styling/
│   │   ├── Models/            ← FillStyle, StrokeStyle, FontStyle
│   │   ├── UpdateStyle/
│   │   └── StylePanel/        ← .razor component
│   ├── IO/
│   │   ├── ImportSvg/         ← parse SVG file → SvgDocument
│   │   └── ExportSvg/         ← serialise SvgDocument → .svg download
│   └── Layers/
│       ├── Models/            ← Layer
│       ├── AddLayer/
│       ├── DeleteLayer/
│       └── LayersPanel/       ← .razor component
├── Shared/
│   ├── Mediator/              ← lightweight custom IMediator
│   ├── Validation/            ← lightweight custom IValidator
│   └── Storage/               ← browser storage abstraction (IStorageService)
└── Pages/                     ← top-level routing pages
```

**Rules:**
- No feature may import code from another feature's internal folder.
- Cross-feature shared types belong in `Shared/` or `Features/*/Models/`.
- One handler per slice; handlers must not call other handlers directly.
- All canvas mutations must go through the `History` feature so undo/redo remains consistent.

---

## 3. No Commercial Packages

**Do not add** MediatR, FluentValidation, AutoMapper, or any other commercial/paid abstraction
packages. Instead use:

| Need                   | Solution                                            |
|------------------------|-----------------------------------------------------|
| Request dispatching    | `SvgEditor.Web.Shared.Mediator` (custom IMediator)  |
| Validation             | `SvgEditor.Web.Shared.Validation` (custom IValidator)|
| Object mapping         | Explicit constructor / `init` property assignment   |
| Logging                | `ILogger<T>` from `Microsoft.Extensions.Logging`    |
| SVG serialisation      | `System.Xml` / `System.Xml.Linq` (built-in)         |

When .NET natively supports a pattern, prefer it over a custom implementation.

---

## 4. SVG Domain Rules

- `SvgDocument` is the root model; it owns an ordered list of `SvgElement` objects.
- `SvgElement` is an abstract base; concrete types are `SvgRect`, `SvgCircle`, `SvgPath`, `SvgText`, etc.
- All coordinates are in SVG user units (no unit suffix). Conversions to/from screen pixels happen only in the canvas component.
- IDs are stable `string` GUIDs assigned at creation and never changed — do not use array indices as identity.
- SVG export must produce well-formed XML that validates against the SVG 1.1 schema.

---

## 5. Testing

- Test framework: **MSTest 4.x** (latest stable). Use `[TestClass]` / `[TestMethod]`.
- Assertions: **MSTest `Assert.*`** exclusively — `Assert.AreEqual`, `Assert.IsNotNull`,
  `Assert.IsTrue`, `CollectionAssert.*`, `Assert.ThrowsExactlyAsync<T>`, etc.
- Do **not** use xUnit, NUnit, Shouldly, FluentAssertions, or any third-party assertion library.
- Tests live under `tst/SvgEditor.Web.Tests/` mirroring the `src/` structure.
- UI-independent logic (handlers, serialisation, geometry calculations) must have unit tests.
- Use `InMemoryStorageService` (in `tst/…/Fakes/`) to isolate handler tests from the browser.

---

## 6. Storage Strategy

Current implementation: `BrowserStorageService` via JS interop → `localStorage`.

The active `SvgDocument` is serialised as JSON and stored under a well-known key defined in
`StorageKeys.cs`. File import/export uses the browser File API via JS interop — not `localStorage`.

Future: replace `BrowserStorageService` with a server-syncing implementation that implements
the same `IStorageService` interface. No other code should need to change.

---

## 7. Code Style

- Language: C# 13 / .NET 10. Enable `<Nullable>enable</Nullable>` and `<ImplicitUsings>enable</ImplicitUsings>`.
- Use `sealed` on non-inheritable classes.
- Use primary constructors for DI injection (`SomeHandler(IStorageService storage)`).
- Records / `init`-only properties for commands, queries, and model snapshots.
- Keep Razor components thin: delegate all data access and mutations to handlers via `IMediator`.
- No business logic in `.razor` code blocks — geometry, hit-testing, and serialisation live in handlers or domain types.
- Alsways prefer LoggerMessage code generator if logging is added
- Enable errors on warnings

---

## 8. Project Layout

```
SvgEditor/
├── src/
│   └── SvgEditor.Web/          ← Blazor WASM application
├── tst/
│   └── SvgEditor.Web.Tests/    ← MSTest unit tests
├── docs/
│   └── adr/                    ← Architecture Decision Records
├── agents.md                   ← this file
├── SvgEditor.sln
└── .gitignore
```

---

## 9. No Sample / Template Code

The project must not contain default Blazor template boilerplate. When scaffolding or resetting
the project, remove the following immediately:

- **Sample pages**: `Counter.razor`, `Weather.razor`, `Home.razor` (in `Pages/`)
- **Sample data**: `wwwroot/sample-data/` directory (e.g. `weather.json`)
- **Placeholder tests**: `Test1.cs` or any empty test stubs
- **Template nav links**: remove Counter, Weather, and any other sample entries from `NavMenu.razor`
- **Template chrome**: remove the "About" link in `MainLayout.razor` top row

Only application-specific pages, components, and test files should exist in the repository.

---

## 10. Architecture Decision Records

Every significant architectural decision must have a corresponding ADR in `docs/adr/`.  
Format: `ADR-NNN-short-title.md`. Template in `docs/adr/ADR-000-template.md`.

---

## 11. Contribution Checklist (for agents)

Before submitting any change:

- [ ] All existing tests pass (`dotnet test`).
- [ ] New behaviour has corresponding MSTest unit tests with `Assert.*` assertions.
- [ ] No new commercial packages introduced.
- [ ] Vertical slice boundaries respected (no cross-feature imports).
- [ ] All canvas mutations route through the `History` feature.
- [ ] SVG export produces well-formed XML.
- [ ] `agents.md` updated if architectural rules change.
- [ ] Relevant ADR created or updated in `docs/adr/` if a significant decision was made.

---

## 12. Assembly boundaries (ADR-010)

The production project structure and allowed dependencies in SolutionStructure.md
and scripts/Test-Architecture.ps1 supersede the original single-Web-project layout
above. Core owns domain models/geometry/XML; Application owns editing state and
vertical slices; Contracts owns the shared Copilot wire protocol; Web owns UI and
browser adapters; API owns server-side Copilot hosting. Core, Application and
Contracts are BCL-only libraries. Do not introduce reverse references or duplicate
wire DTOs. Existing namespace prefixes are transitional and do not determine
assembly ownership. The mandatory architecture phase and compiled boundary tests
must pass. Keep the existing test suite intact and report module coverage separately.

## Copilot security boundary (ADR-014)

Copilot is development-only, disabled by default and requires an explicitly
configured HTTPS operator credential. Never publish credentials in client files
or record prompt/context/credential contents in application telemetry. Reject every SDK permission callback.
Only the explicitly allowlisted, application-owned in-memory proposal and
summary functions may use the per-tool registration exemption. Never exempt
shell, file, network, MCP, memory or arbitrary tools. Both API and Application must enforce the shared
Contracts proposal policy. Bind approval to the exact ordered commands and
context with an expiring single-use ticket; simulate and check live state before
commit. Production identity delegation and runtime isolation are release gates.

## Browser acceptance (ADR-015)

Mandatory published WASM browser tests use Microsoft.Playwright and MSTest.
Use fresh contexts, actual UI/file/pointer/keyboard interactions, synthetic
documents, bounded waits and no real Copilot credentials. Capture screenshots,
traces and diagnostics. Do not bypass production interaction paths or silently
skip browser phases. Keep Coverlet unit coverage separate from acceptance.

## Platform baseline (ADR-016)

All projects inherit `net11.0`; keep SDK and package versions centralized.
Use `Microsoft.NET.Sdk` plus the Aspire 17 hosting packages in AppHost, with
path-based `AddDotnetProject` registrations and a pinned CLI bundle. Do not
reintroduce legacy AppHost SDK, generated Projects types or resource-only
ProjectReferences. Keep warnings and dependency audit enabled. Verify the
full solution and browser suite after package changes.

## Editor capabilities (ADR-017)

Implement shape creation, layer operations, rotations and appearance changes
through application commands. Use Core LayerPolicy for hidden/locked ancestor
checks; neither UI nor Copilot may edit protected elements directly. Preserve
opaque nodes, comments and SVG sibling ordering. Do not silently flatten
transformed layers or replace imported CSS. Managed connector geometry remains
derived by ConnectorGraph. Use typed presentation properties rather than an
arbitrary attribute editor. New document is an explicit load, not an ordinary
undoable edit. Preserve layer metadata through SVG/JSON and do not render it
as untrusted DOM attributes.

## Coverage hardening

Use the revision-bound coverage diagnostics from a passing local validation
session to identify missing behavior. Keep the 95/90 targets unchanged.
Never add exclusions or meaningless calls just to inflate coverage. Native
static component rendering tests supplement but do not replace Playwright.
Live Copilot session lifecycle coverage requires a deterministic transport
seam; do not require real credentials or weaken permission checks in unit tests.
CI is owner-disabled; use local validation evidence.

## Native component interaction tests (ADR-018)

Mount actual Razor components using the shared test-only native renderer.
Resolve real application handlers, dispatch rendered event IDs, exercise
public JS-invokable callbacks on the dispatcher, and isolate JS and HTTP
with scripted test transports. Assert visible state and document/history
invariants. Do not invoke private component methods through reflection.
Only the version-sensitive renderer harness may locally suppress BL0006;
do not suppress production diagnostics, change coverage filters, or reduce
published WASM browser acceptance. The harness must be checked on framework
upgrades. Use bounded task synchronization for in-flight I/O.

## Mandatory coverage acceptance

All five measured assemblies passed the enforced 95% line / 90% branch
gate on revision 6dfe9660 (853 tests, Windows session 20261210-212651540).
Normal local validation must enforce the existing unrounded per-module
thresholds. A report-only run with -EnforceCoverage:$false is useful for
diagnostics but cannot establish acceptance, even when its execution
summary says PASSED. Preserve separate coverage attachments, the
revision-bound gap archive, and all mandatory browser tests. Do not
change filters, reduce thresholds, or bypass a gate to accept a change.
The native component harness retains only its documented local BL0006
exception. CI remains owner-disabled.

## Dependency lockfiles

Review and commit actual NuGet-generated lockfiles for the complete
solution before enabling the locked-restore default. Do not hand-author
resolved dependency versions or content hashes. Derive the lockfile
inventory from SvgEditor.slnx, retain revision/hash evidence and audit
the explicitly restored graph without another implicit restore. Keep
dependency changes separate from coverage or application changes.

The accepted ten-project lockfile baseline is revision 273d078d, Windows
session 20261210-213723633 (locked restore, 853 tests, all 15 phases).
Use mandatory locked restore by default. Keep the Git inventory and blob
verification before restore, the evidence checks after build, and the
final integrity check after browser acceptance. Never accept staged,
uncommitted, missing or unexpected project lockfiles. Use an explicit
unlocked restore only to generate reviewed dependency changes; commit
them before locked validation. Diagnostic unlocked runs do not establish
acceptance. Linux/WSL locked validation remains independent of the
accepted Windows run.

## Document session ownership (ADR-019)

EditorState is the sole owner of the committed SVG document, selection and
history. Its public Document getter returns a detached copy, not a mutable
reference to live state. The mutable Core model remains available for isolated
drafts and interchange. Only Application may commit a draft, change selection
or restore owned history; never register a separate HistoryStack or reintroduce
a history-push command. Initial document setup must use LoadDocument.
Validate and clone externally supplied documents and edit results before
publishing them. Web consumers may cache a private detached snapshot per
session/revision; do not share or mutate that snapshot. Selection changes do not
advance the document revision or trigger autosave. Tests use actual session
transitions; test-only friend access is limited to SvgEditor.Web.Tests.
Keep the existing undo gesture semantics, persistence format, Copilot context
checks, dependency locks and 95/90 coverage/browser acceptance gates.
