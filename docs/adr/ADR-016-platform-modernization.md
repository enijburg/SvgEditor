# ADR-016: .NET 11 and Aspire 17 platform modernization

## Status

Accepted for build and regression validation; live AppHost/CLI acceptance pending.

## Context

The earlier engineering baseline uses SDK 11.0.101 to build net10.0 projects
and Aspire.AppHost.Sdk 13.6.5. The browser acceptance revision 7f577239
passed all 445 tests on local Windows and Linux CI. Modernize the runtime
and orchestrator without changing the SVG format or editing behavior.

## Decision

- Inherit net11.0 centrally across all seven production and three test projects.
- Retain the SDK pin in global.json and the existing warnings-as-errors,
  transitive vulnerability audit, reproducible build and coverage settings.
- Align ASP.NET Core/Blazor and Extensions.Http to 11.0.1; use 11.0.1 for
  resilience and service discovery. Upgrade the OpenTelemetry family together
  to 1.18.0, matching the Aspire 17.0.1 hosting dependency floor.
- Use Microsoft.NET.Sdk with explicit Aspire.Hosting.AppHost and
  Aspire.Hosting.Dotnet packages at 17.0.1, rather than suppressing the
  deprecated Aspire.AppHost.Sdk and AddProject diagnostics. Retain the
  SDK-paired CLI invocation via AspireUseCliBundle and DnxPinned.
- Register API and Web projects with AddDotnetProject and literal paths,
  preserving resource identities, default launch-profile selection, the
  API service reference and startup dependency. Remove AppHost resource-only
  assembly references; build all projects through the solution.
- Retain the existing standalone WASM developer server, API credential and
  HTTPS/CORS security boundary; do not introduce a new Blazor gateway or
  change production Copilot enablement in this platform-only migration.
- Keep the audited RPC/serialization package floors. Keep Copilot SDK 0.2.0
  and Microsoft.Extensions.AI 10.4.1 unchanged to preserve the verified
  runtime adapter contract. Keep MSTest 4.0.2, Coverlet 6.0.4 and Playwright
  1.65.1 unchanged to isolate framework migration from test-runner migration.
- Enforce net11.0 inheritance and distinguish the compile-time dependency
  graph from the path-based AppHost resource graph. Resolve the browser
  installer from the shared framework instead of a hard-coded net10.0 path.

## Acceptance

Run Invoke-Validation.ps1 on Windows and Linux; all 15 phases, all 445
regression cases and the published WASM acceptance suite must pass. Preserve
vulnerability audit, actual resolved lockfiles and coverage evidence. The
AppHost composition must build without obsolete API warnings.

A live AppHost run is separately required to establish actual resource
startup, endpoint resolution, service discovery and development certificate
behavior; isolated browser tests serve the published Web bundle and do not
launch Aspire. Start the AppHost with the HTTPS launch profile and verify
both resources in its dashboard, API health endpoints and an ordinary SVG
editing session. Copilot remains disabled by default; real CLI acceptance
is still separate. This does not claim production deployment readiness.

## References

- https://aspire.dev/integrations/dotnet/migrate-dotnet-project-resource/
- https://aspire.dev/get-started/aspire-sdk/
- https://www.nuget.org/packages/Aspire.Hosting.AppHost/17.0.1
- https://www.nuget.org/packages/Aspire.Hosting.Dotnet/17.0.1

## .NET 11 JavaScript interop diagnostics

The first net11.0 restore/audit succeeded locally, but BL0016 rejected six
unguarded interop calls. Catch expected runtime failures at the interop
boundary; storage failures propagate to restore/autosave handling, canvas
initialization reports a retryable error, and disposal always releases the
managed reference. Restricted-source export confirmation must succeed before
download. No analyzer suppression. Failure-path tests extend acceptance to
453 regression cases, including the eight new
storage/browser cases.

## Validation evidence

Revision e04fab70 passed all 15 validation phases and 453 tests on local
Windows (session 20261210-202151224, 66 s) and Windows/Linux CI
(https://github.com/enijburg/SvgEditor/actions/runs/48638547157).
Build and dependency audit passed; the two interop recovery scenarios passed.
Live Aspire orchestration and authenticated Copilot CLI remain unverified.
