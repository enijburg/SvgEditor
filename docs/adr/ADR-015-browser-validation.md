# ADR-015: Browser acceptance against the published SVG editor

## Status

Implemented; validation pending.

## Decision

Use MSTest and Microsoft.Playwright 1.65.1 (the version used by MyFinancials)
in a separate SvgEditor.Browser.Tests project. Browser tests are mandatory
in the animated validation script and Windows/Linux CI. Publish the actual
WebAssembly bundle into an isolated temporary directory and serve it using
an ephemeral loopback HTTPS test host. No Aspire, real Copilot CLI, user
secrets, or developer machine ports are required. The test certificate is
ephemeral; certificate errors are ignored only in the isolated browser
context, not in application code.

Each case uses a fresh Chromium context. Intercept browser requests: only
loopback test assets and explicitly mocked Copilot plan/approval requests
are permitted. Use real file-picker, download, pointer, keyboard, style and
reload interactions. Verify SVG safety, connector layout, transactions and
explicit Copilot review using synthetic data. Preserve screenshots, traces,
browser errors and external-request evidence. Keep unit coverage separate.

Serialize the browser input queue so movement cannot overtake start/release
callbacks. Expose aria-busy during queued input and SVG imports; clear the
fence overlay after release. These fixes improve runtime interaction rather
than bypassing UI events in tests.

## Trade-offs

Chromium is the initial browser target. Screenshots are diagnostic rather
than pixel-exact baseline comparisons. Mocked Copilot responses exercise
client behavior; API integration tests independently cover authorization and
tickets. Live CLI behavior remains unverified. The static-file test host
does not establish production reverse-proxy behavior. Input is serialized
but not coalesced; performance with large documents remains unmeasured.

## Acceptance evidence

Revision 7f577239: Windows session 20261210-200214168 passed all 15 phases,
340 Web tests, 93 API tests and 12 Chromium cases (445 total). Linux CI
session 20261210-200221504 passed the same complete suite. Run 48635089175.
The platform migration requires fresh acceptance against net11.0.
