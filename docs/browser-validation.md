# Browser validation

Run the complete validation locally:

```powershell
./scripts/Invoke-Validation.ps1
```

On Linux, when browser system dependencies are missing:

```powershell
./scripts/Invoke-Validation.ps1 -InstallBrowserDependencies
```

Linux dependency installation may require elevated OS package-manager access.
CI installs dependencies on its ephemeral runner. Chromium is cached outside
the repository. No Copilot login or actual API credential is used.

The animated harness adds browser-publish, browser-install and test-browser.
It publishes WebAssembly, runs the test project against ephemeral loopback
HTTPS, and cleans up the temporary publish directory. Each test has fresh
browser storage and synthetic data.

| Scenario | Assertion |
|---|---|
| Startup | Editor works without Copilot |
| Import/export/reimport | Rich text, namespaces and comments survive |
| Drag and resize | Correct geometry, one undo per gesture, redo |
| Fence and keyboard | Multi-element movement, deletion and restoration |
| Style and reload | Latest committed SVG and color restored |
| Rejected import | Existing document and undo history preserved |
| Corrupt storage | Restore error without replacing recovery data |
| Restricted SVG | No active nodes/events/external requests; local gradient and export confirmation |
| Persistent connector | Route and label update, undo restores both |
| Copilot review | Synthetic authenticated plan, preview, approval and undo |
| Stale preview | Selection change disables approval |

Trace, screenshot, browser-errors.txt and external-requests.txt are retained
under artifacts/validation/<session>/browser/. TRX results are under tests/browser.
Inspect a trace with the Playwright installer script's show-trace command.

Browser tests are Chromium-only. Visual evidence is diagnostic, not pixel-exact
comparison. Browser execution is not included in Coverlet line/branch coverage.
Live Copilot CLI and production host security remain separate acceptance gates.

## Host readiness and interaction regression evidence

The HTTPS host verifies a real pinned-certificate TLS request before Chromium
starts. On Windows, import the short-lived generated certificate's key into
a temporary current-user key container for Schannel compatibility; on other
platforms use an in-memory key. No machine trust-store modification is needed.
The test context remains isolated. The pointer coordinate frame is captured
at gesture start so selection-induced layout shifts cannot create edits.
The mediator preserves original handler exception types for rejected imports.

Revision 7f577239 passed all 12 Chromium cases on local Windows and Linux CI.
The migration to net11.0 requires rerunning the same full suite, without
skips or changed assertions. The installer path is resolved from the shared
TargetFramework in Directory.Build.props.

The net11.0 migration adds browser fault-injection cases for a one-time canvas
initialization failure (explicit retry, document preserved) and a failed
restricted-export confirmation (no download until a successful explicit
confirmation). They exercise the real interop error-handling paths; the
injected failures do not replace the ordinary interaction tests.

Fault injection must retain the resolved interop function identity. Blazor's
JSObject caches invocation handlers (see ASP.NET Core v11.0.1,
[src/JSInterop/Microsoft.JSInterop.JS/src/src/Microsoft.JSInterop.ts](https://github.com/dotnet/aspnetcore/blob/v11.0.1/src/JSInterop/Microsoft.JSInterop.JS/src/src/Microsoft.JSInterop.ts)).
The test wrappers throw only on the first invocation and delegate later calls
to the original function, preserving its receiver. Replacing the global
property after a failure does not invalidate Blazor's cached handler. The
recovery tests assert the failure and successful retry, including exact
invocation counts. No production test hooks are needed.

## Editor capabilities acceptance

The final editor capability workstream adds real UI scenarios for creating a
blank document, inserting shapes and text, rotation, appearance changes,
undo, layer creation/locking/hiding/export/reimport, SVG paint order, and
manual connector creation and label binding/detachment. The inspector is
opened by the Layers & style button, or automatically for a new document.
These tests run through the same required browser validation phase.

Local Windows session 20261210-203344475 on e90feebc passed all 18 Chromium
cases (35 s test execution), including all four capability scenarios, with
511 total passing cases. No skips. Local validation is authoritative; CI is
owner-disabled. The final revision's Linux execution is not asserted.
