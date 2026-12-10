# Coverage hardening

Baseline: main 7364ec71, local Windows session 20261210-203807707.
All 511 tests and all 15 phases passed. CI is disabled.

| Assembly | Line % | Branch % | Target |
|---|---:|---:|---|
| Core | 91.54 | 79.68 | 95/90 |
| Application | 92.60 | 83.11 | 95/90 |
| Web | 26.03 | 24.82 | 95/90 |
| API | 83.47 | 64.81 | 95/90 |
| Contracts | 95.10 | 93.01 | 95/90 met |

The coverage phase retains the existing gate and also exports
coverage-diagnostics.zip with the original attachments, hashes, source
file/class/method misses, and original revision. The script can also read a
previous complete session without running the editor again. The package
rates from Coverlet are authoritative; source-mapped state machines and
other generated types can cause overlapping line/branch locations. The
diagnostics are for prioritization, not a second coverage calculation.

## Sequence

1. Target Core and Application missed branches with observable invariants:
   invalid inputs, transformed geometry, rollback, persistence and connector
   behavior. Keep all existing tests.
2. Test the actual Web component rendering with native HtmlRenderer and
   MSTest, including typed SVG, restricted opaque markup and selection
   decorations. Test component events/lifecycle separately; static rendering
   alone does not establish interactive correctness. Keep the mandatory
   published WASM Playwright suite.
3. Isolate real Copilot transport lifecycle from deterministic tests with
   an explicit seam and verify cancellation, startup failure, disposal,
   timeout and fail-closed permission behavior. Do not call a live model in
   routine tests or count mocked transport acceptance as live CLI evidence.
4. Retain the Contracts gate, use the measured gaps to target remaining
   behavior, and run full validation with -EnforceCoverage once all modules
   independently satisfy both targets.

No new production dependency, altered coverage filter, skipped browser
scenario, or reduced target is introduced by this workstream. The initial
native component tests use the shared ASP.NET Core framework only in the
test project. The first coverage increment is measured in the local acceptance evidence below. Live Aspire/CLI and reviewed committed
dependency locks remain separate gates.

## Increment 1 — local acceptance

Revision bb8c72cdba7da7772ee48e7bbe542bca59f7cb45; Windows validation
session 20261210-204639872; Release; elapsed 78.88 s; SDK 11.0.101.
All 15 phases passed, with 449 Web/Core/Application, 93 API/Contracts,
and 18 Chromium cases (560 total; zero failures or skips).

| Assembly | Line % | Branch % | Line delta (pp) | Branch delta (pp) |
|---|---:|---:|---:|---:|
| Core | 94.17 | 83.12 | +2.63 | +3.44 |
| Application | 92.60 | 83.11 | 0.00 | 0.00 |
| Web | 41.89 | 40.22 | +15.86 | +15.40 |
| API | 83.47 | 64.81 | 0.00 | 0.00 |
| Contracts | 95.10 | 93.01 | 0.00 | 0.00 |

The coverage phase passed with the diagnostic export integrated. The
operator-provided summary establishes the module rates; the actual
coverage-diagnostics.zip for this revision has not yet been received for
file/method analysis. Use that exact session's attachments for subsequent
coverage changes rather than relying on a stale report. Only Contracts
meets both thresholds; the enforced 95/90 gate remains outstanding.
CI remains disabled.

## Increment 2 — measured-gap-driven Core and Application tests

Source evidence: coverage-diagnostics.zip, session 20261210-204639872,
revision bb8c72cdba7da7772ee48e7bbe542bca59f7cb45. Both original Cobertura
attachments were inspected and their SHA-256 hashes matched the manifest:

- web: B5327BDD4A812D67327B0857573B3F41E9E94B1C53C90A5986DC4CCB2D4F399E
- api: 84FD4D94CC4898B8057F1064D10FE6A18A0723222F087F1A9C2E335719BA57E8

The following counts are diagnostic sums of class-level lines and branch
outcomes. They agree with the baseline package percentages to the displayed
precision. The additional counts assume unchanged instrumented denominators.

| Assembly | Covered / measured lines | Covered / measured branches | Additional lines / branches to target |
|---|---:|---:|---:|
| Core | 1180 / 1253 | 847 / 1019 | 11 / 71 |
| Application | 952 / 1028 | 703 / 845 | 25 / 58 |
| Web | 375 / 895 | 280 / 689 | 476 / 341 |
| API | 475 / 569 | 88 / 140 | 66 / 38 |
| Contracts | 136 / 143 | 173 / 186 | 0 / 0 |

Core priorities were ConnectorMetadata (8 missed lines, 39 missed branches),
ConnectorRouter (8/23), SvgDocument (9/16), SvgPathGeometry (5/19),
ConnectorGraph (4/13), and transformed primitive operations. Application
priorities were CopilotCommandApplier (25/29), DocumentStyleEdits (10/13),
EditorContextBuilder (8/5), ImportSvgHandler (6/23), and editing/resize/layer
validation paths. Some defensive branches may be unreachable through valid
public operations; do not manufacture invalid internal state merely to meet
a metric. New tests assert public behavior, preservation of geometry and
source metadata, rejection of malformed persisted data, transaction rollback,
and history semantics.

Added 92 Core-focused and 53 Application-focused MSTest cases. Expected
suite totals: 594 Web/Core/Application, 93 API/Contracts, 18 Chromium
(705 total). Production source, coverage configuration, dependencies and
CI configuration are unchanged. The new cases have not yet been executed;
local validation remains required. Do not claim that either module meets
its target until measured. Archive the resulting coverage diagnostics.

The largest subsequent gaps are CanvasPage.razor (183/154), CopilotPanel.razor
(120/112), LayersPanel.razor (75/50), Toolbar.razor (55/22), and
CopilotSessionRunner.cs (68/31). Plan native component interaction/lifecycle
coverage and deterministic Copilot transport testing separately. The live CLI
and live Aspire acceptance gates remain open.

## Increment 2 — local acceptance

Revision 30af3ae0760cd6830c2288a980db651b3484977b; Windows session
20261210-205608718; Release; 74.98 s; SDK 11.0.101. All 15 phases passed,
with 594 Web/Core/Application, 93 API/Contracts, and 18 Chromium cases.
705 tests passed, zero failures or skips.

| Assembly | Line % | Branch % | Meets 95/90 |
|---|---:|---:|---|
| Core | 98.56 | 91.56 | Yes |
| Application | 98.34 | 91.26 | Yes |
| Web | 41.89 | 40.22 | No |
| API | 83.47 | 64.81 | No |
| Contracts | 95.10 | 93.01 | Yes |

Core gained 4.39/8.44 percentage points and Application gained 5.74/8.15
percentage points in line/branch coverage. Web, API and Contracts are unchanged.
Only Web and API remain below target. The aggregate rates come from the
operator-provided summary; no new per-method archive was supplied yet.

## Increment 3 — Copilot transport and planning lifecycle

The API was unchanged during increment 2. The preceding verified diagnostics
identified CopilotSessionRunner.cs (68 uncovered lines/31 missed branch
outcomes) and CopilotPlanningService.cs (23/17) as the principal API gaps.

- An internal client/session transport interface isolates the pinned SDK.
  Production still uses GitHub.Copilot.SDK 0.2.0. The exact SDK v0.2.0
  Client.cs, Session.cs, Types.cs and Generated/SessionEvents.cs contracts
  were inspected at microsoft/copilot-sdk.
- The runner owns startup publication, the reviewed SessionConfig, event
  completion and resource ownership. Startup, sessions and disposal serialize
  through one managed gate. Failed startup candidates are disposed, and
  cancellation observed before publication prevents caching a canceled client.
- The 30-second session deadline now includes session creation as well as
  send/wait. The planning deadline remains 45 seconds. Both use TimeProvider
  for deterministic, manually triggered tests. Cancellation is cooperative
  at the SDK boundary; these are not hard process termination guarantees.
- Terminal events freeze the result, late events are ignored, and session
  error payloads are not exposed. The subscription is disposed before the
  session. Client stop failures do not skip disposal, and workspace cleanup
  runs even if client disposal fails. Disposal is idempotent and waits for
  in-flight session completion. The managed gate is retained to allow queued
  calls to observe disposed state; no native wait handle is acquired.
- The existing nine-tool allowlist, skip_permission flags, deny-all permission
  callback, operator authentication, request policy, approval tickets and
  production disablement are unchanged.

Added 25 runner and 12 planner regression cases using the actual runner and
planner with deterministic fake transports and SDK event types. They cover
startup retry/concurrency, cancellation and timeout at create/send/wait,
late and terminal events, session ownership, shutdown failure, planning
concurrency, invalid proposals and exact summaries of all seven command
types. No real CLI, credentials, sleeps or new dependencies are required.
Expected totals: 594 Web/Core/Application + 130 API/Contracts + 18 Chromium
= 742 tests. Local validation is pending. The SDK adapter remains a thin
external integration seam; tests do not establish actual authenticated CLI
behavior, runtime isolation or live process termination.

No Core, Application, Web or Contracts production source is changed, and
coverage filters, thresholds, CI configuration and main remain unchanged.
Measure API coverage before claiming its target is met. After API
validation, prioritize native component interaction/lifecycle tests for the
Web module.

## Increment 3 — local acceptance

Revision ba99c81ace42af69345603e434dcbe1d145fe747; Windows session
20261210-210634193; Release; 70.48 s; SDK 11.0.101. All 15 phases passed:
594 Web/Core/Application, 130 API/Contracts, 18 Chromium (742 total).
No failures or skips.

| Assembly | Line % | Branch % | Meets 95/90 |
|---|---:|---:|---|
| Core | 98.56 | 91.56 | Yes |
| Application | 98.34 | 91.26 | Yes |
| Web | 41.89 | 40.22 | No |
| API | 97.14 | 93.60 | Yes |
| Contracts | 95.10 | 93.01 | Yes |

API gained 13.67 line and 28.79 branch percentage points. All 37
new deterministic lifecycle cases passed. Live SDK/CLI acceptance remains
separate. Web is the only module below target.

## Increment 4 — native Web component interaction

The previously verified diagnostic archive identified CanvasPage,
CopilotPanel, Toolbar and LayersPanel as the main Web gaps. Web production
code has not changed since that archive; the aggregate rate is unchanged.

Added a test-only ComponentTestHost using the native Blazor Renderer.
It mounts the actual Razor components with the real application mediator,
validators, editor state, history, context builder and command applier.
The fake browser JS runtime and HTTP handler isolate external I/O, not
document editing. Call public JS-invokable canvas callbacks on the renderer
dispatcher and dispatch actual rendered event-handler IDs for UI events.
Read current frames rather than using reflection to call private methods.
The harness is intentionally not an HTML DOM or browser emulator.

| Component | New cases |
|---|---:|
| CanvasPage | 34 |
| Toolbar and StylePanel | 23 |
| CopilotPanel | 29 |
| LayersPanel | 11 |
| Total | 97 |

Assertions cover gesture history, all eight resize handles, selection,
keyboard actions, restore and initialization recovery, callback disposal,
file import/export and explicit approval, document creation, style edits,
Copilot preview/approval races, safe errors, layer protection and managed
connector relationships. Synthetic HTTP responses use the real DTOs.
Bounded task synchronization covers in-flight requests.

The native Renderer frame API is framework-version-sensitive; the BL0006
warning is explicitly suppressed only around the test harness that uses it
(ADR-018). No production analyzer changes, coverage exclusions, package
changes or lowered coverage thresholds. Keep the existing 18 Playwright
tests mandatory. Expected 691 Web/Core/Application + 130 API/Contracts
+ 18 Chromium = 839 tests. Native interaction harness and new cases require
local compilation and execution. Do not claim Web reaches 95/90 until
the collector reports that result. CI remains disabled; main is unchanged.

## Increment 4 — local acceptance

Revision a5c1394d1abfc8e4d33a45b1b9f6942ab4f0d75e; Windows session
20261210-212204340; Release; 70.27 s; SDK 11.0.101. All 15 phases passed,
with 691 Web/Core/Application, 130 API/Contracts, and 18 Chromium cases.
839 tests passed, zero failures or skips.

| Assembly | Line % | Branch % | Meets 95/90 |
|---|---:|---:|---|
| Core | 98.64 | 91.65 | Yes |
| Application | 98.44 | 91.97 | Yes |
| Web | 93.96 | 89.87 | No |
| API | 97.14 | 93.60 | Yes |
| Contracts | 95.10 | 93.01 | Yes |

The native renderer and all 97 interaction cases passed. Web gained
52.07 line and 49.65 branch percentage points. Only Web remains below
target, by 1.04 line and 0.13 branch percentage points. No new Cobertura
archive from this session has been supplied; the available detailed
diagnostics are still from increment 1. Subsequent targeted tests are
based on source and existing test review, not claimed current uncovered
line locations.

## Increment 5 — production composition and remaining Web boundaries

The WebAssembly entry point delegates unchanged production service
registrations to WebServiceRegistration.AddSvgEditorServices. This makes
the real production composition independently testable, including shared
document/history lifetimes, scoped application handlers, Aspire endpoint
precedence and all-header redaction. The WebAssembly host still owns its
root components and startup. Endpoint selection and credential checks
are unchanged. No project references or package versions are changed.

Added 14 cases: five production composition, four workspace/navigation,
one typed browser-storage roundtrip, three Copilot endpoint/credential
rejection cases, and one autosave failure/recovery/disposal case.
No coverage filter changes or new analyzer exceptions. Existing
native and Playwright acceptance remains mandatory.

Run local validation with -EnforceCoverage to establish whether all
five assemblies independently meet the existing 95/90 thresholds.
Expected totals: 705 Web/Core/Application, 130 API/Contracts, 18 Chromium,
853 total. Compilation, execution and the resulting coverage rates are
verified by the strict acceptance below. CI remains disabled.

## Increment 5 — strict local acceptance

Validated revision 6dfe9660a39302829d304ebf2e236fb67e532410;
Windows session 20261210-212651540; Release; PowerShell 7.7.1;
SDK 11.0.101; elapsed 84.91 s. The operator ran
Invoke-Validation.ps1 -EnforceCoverage. All 15 phases passed, including
the enforced coverage gate, and 853 tests passed with no failures or skips
(705 Web/Core/Application, 130 API/Contracts, 18 Chromium).

| Assembly | Baseline line % | Baseline branch % | Final line % | Final branch % | Meets 95/90 |
|---|---:|---:|---:|---:|---|
| Core | 91.54 | 79.68 | 98.64 | 91.65 | Yes |
| Application | 92.60 | 83.11 | 98.44 | 91.97 | Yes |
| Web | 26.03 | 24.82 | 97.43 | 92.15 | Yes |
| API | 83.47 | 64.81 | 97.14 | 93.60 | Yes |
| Contracts | 95.10 | 93.01 | 95.10 | 93.01 | Yes |

Five coverage increments added 342 regression cases to the validated
511-test modernization baseline. No production coverage exclusions,
dependency upgrades or threshold reductions were introduced by these
increments. The operator-provided strict validation summary is the
acceptance evidence; the latest detailed coverage archive was not
independently inspected.

### Default gate and consolidation

Make the already-tested strict coverage behavior the default of
Invoke-Validation.ps1. Preserve the explicit -EnforceCoverage switch.
An explicit -EnforceCoverage:$false run is report-only and is not
acceptance evidence. Record the selected mode in prompt-summary.txt.
The unrounded threshold comparisons, collector settings, measured
assembly list, phase order and browser suite are unchanged.

The coverage-hardening branch is a descendant of main 7364ec71.
Consolidate by non-forced fast-forward and preserve all feature branches.
This acceptance-recording commit changes only documentation and the
validation entry point's switch default/summary. No application or test
source differs from the accepted revision. A normal invocation of the
consolidated revision still needs local verification; its validation
result must not be inferred from the previous revision.

The coverage workstream is accepted. Reviewed committed dependency
lockfiles and locked restore, legacy linked-label rotation pivot
review, live Aspire resource startup/service discovery, live authorized
Copilot CLI acceptance and production security readiness remain separate.
The final strict result is a Windows result; do not claim a Linux
validation of this revision. CI remains disabled.

## Consolidated main — default gate verification

Revision 136900efaad758c0698a79eb6b75b1976746bd88 passed Windows session
20261210-213111274 with the normal validation invocation (no switches).
All 15 phases and 853 tests passed in 69.87 s. The summary explicitly
reported REQUIRED coverage enforcement, with all five assemblies meeting
both thresholds. The rates are unchanged from strict acceptance at
6dfe9660. The coverage-hardening workstream and its consolidation are
complete. CI remains disabled.
