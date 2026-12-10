# ADR-018: Native component interaction coverage

## Status

Accepted for native component regression testing (local PASS).

## Context

The four non-Web assemblies exceed the 95% line / 90% branch thresholds.
Web remains at 41.89% / 40.22%. The existing HtmlRenderer tests cover
static rendering, while Playwright covers published WASM behavior but
does not contribute to the native Coverlet collection.

## Decision

Use an isolated, test-only subclass of the ASP.NET Core Renderer to
mount actual components, obtain current frame trees and dispatch rendered
event handlers. Use the same application mediator, validators and
editing services as production. Script only external JS/HTTP/storage
boundaries. Public JS-invokable canvas methods are tested through the
renderer dispatcher. No reflection into private methods or test hooks
are added to production components.

RenderTree inspection is version-sensitive. Scope the BL0006 diagnostic
exception to the renderer harness only, and review it when upgrading
ASP.NET Core. No other warning or coverage setting changes. No third-party
component testing package is needed.

## Consequences

The native tests execute event callbacks, render state, document
transactions and lifecycle paths deterministically. They do not prove
DOM event propagation, browser layout, WASM interop, actual file dialogs
or JavaScript behavior. The independent published-WASM Playwright suite
remains mandatory. All tests must retain meaningful behavioral assertions;
unreachable defensive branches are not a reason to synthesize invalid
private state. All five assemblies now satisfy the measured thresholds
and local validation enforces them by default. Live Aspire and
authenticated CLI acceptance remain independent.

## Local acceptance

Revision a5c1394d passed session 20261210-212204340: all 839 tests and
15 phases, including 97 native component interaction cases and 18
published-WASM Chromium cases. Web coverage measured 93.96% line and
89.87% branch. The native harness does not replace the browser suite.

The subsequent production Web composition and boundary tests passed
strict local validation at 6dfe9660, session 20261210-212651540.
Web measured 97.43% line and 92.15% branch. All 853 tests passed.
