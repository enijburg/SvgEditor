# Engineering roadmap

Baseline: main 7e60053eb436fbedd6f1c76f48eb2032477540ac.

Each feature branch must preserve the main branch until reviewed and validated.
No implementation is considered accepted until restore/build/tests and the
relevant browser/security checks have succeeded.

| Workstream | Acceptance criteria |
|---|---|
| Engineering baseline | Reproducible SDK, dependency management, validation and CI; measured coverage and reviewed lock files |
| Secure SVG rendering | No active content, external network requests or unsafe attributes from imported SVG in editor DOM |
| Persistence and fidelity | Typed storage roundtrip, comments/namespaces/metadata preserved; unsupported constructs never silently lost |
| Architecture boundaries | Pure editing core, application operations and shared contracts with enforced dependencies |
| Document transactions | Atomic commit, rollback, undo/redo, bounded history, revision checks |
| Geometry | Affine transforms, full path semantics, consistent bounds, repeated resize, nested groups |
| Connectors | Stable semantic endpoints, routing and label recalculation on all relevant mutations |
| Copilot boundary | Fail-closed deployment, least privilege, request limits, private telemetry, shared contracts and validated execution |
| Browser validation | Browser tests for import, render, move, resize, history, persistence and malicious input |
| Platform modernization | Verified .NET 11/Aspire upgrade with dependency audit and passing regression suite |
| Editor capabilities | Creation, rotation, layers, z-order and styling via the same transaction boundary |

The proposed workstream order does not waive security requirements. Production
deployment remains blocked until the security and validation acceptance gates pass.

## Evidence

Windows baseline revision 470d8960: restore, audit, warning-free build and 252 tests PASS.
Coverage measurement and cross-platform lockfile review are still required.
Feature branches may be prepared as stacked branches but must not be merged into
main before their prerequisite validation and review gates are met.

Secure preview implementation: feature/secure-svg-rendering. Bounded XML,
allowlisted render projection, scoped DOM IDs, source-export confirmation and
policy regression tests are implemented. Browser security tests and validation
remain pending. See ADR-008.

Windows secure-rendering revision 4ea4ffee: session 20261210-185651548, all 11 phases
PASS, 272 tests, 24.81 s. Web coverage 59.95% line / 58.02% branch;
API 82.34% / 64.63%. Previous revision 83945fe6 passed Windows and Linux CI.
https://github.com/enijburg/SvgEditor/actions/runs/48621284889

Document persistence and fidelity: feature/document-persistence-fidelity.
Explicit typed JSON storage, stable identities, namespace-aware XML import/export,
structured source preservation and restore-error feedback implemented. See ADR-009.

Document persistence revision e7a7f573: Windows session 20261210-190313781,
21.88 s, all 11 phases PASS, 285 tests (230 Web, 55 API). Web coverage 63.57% line /
63.74% branch, API 82.34% / 64.63%. Windows and Linux CI PASS:
https://github.com/enijburg/SvgEditor/actions/runs/48623447465.

Architecture boundaries: feature/architecture-boundaries. Core, Application and
Contracts assemblies, shared typed Copilot protocol, mandatory dependency graph
validation and per-module coverage implemented. See ADR-010. Atomic mutations,
namespace normalization, slice-level boundary refinements and browser validation
are not accepted by assembly extraction alone.

Architecture revision fa4adccc: Windows session 20261210-191012360, all 12 phases
PASS, 293 tests, 25.27 s. Core line/branch 80.44%/78.55%, Application
82.76%/80.60%, Web 26.86%/31.25%, API 82.34%/64.63%. Assembly-specific
measurements supersede the prior combined Web coverage baseline.

Document transactions: feature/document-transactions. Detached-draft commits,
monotonic revision/document identity, bounded history, gesture tokens, stale-plan
rejection, shared style/move operations and commit-only serialized autosave.
See ADR-011. Validation and browser-level acceptance pending.

Document transaction revision 5083a70a: Windows session 20261210-191609673,
24.58 s, 12/12 phases, 313/313 tests. Core line/branch 81.30%/78.09%,
Application 91.29%/83.03%, Web 30.06%/30.40%, API 82.34%/64.63%.
Windows and Linux CI PASS: https://github.com/enijburg/SvgEditor/actions/runs/48625849259.

Geometry engine: feature/svg-geometry-engine. Double-precision transforms,
SVG path grammar and analytical curve/arc bounds, nested-group coordinate-space
editing, transform-aware selection and regression tests. See ADR-012.

Geometry revision a6d0b2c4: Windows session 20261210-192432228,
23.42 s, 12/12 phases, 366/366 tests. Core line/branch 88.60%/83.12%,
Application 90.98%/81.01%, Web 30.06%/30.27%, API 82.34%/64.63%.

Connector domain model: feature/connector-domain-model. Typed persistent
relationships, straight/curved routing, tangent-based labels, atomic rerouting,
deletion rules and SVG/JSON roundtrip tests. See ADR-013. CI and browser acceptance pending.

Connector revision 2e1ed50b: Windows session 20261210-193107853,
25.59 s, 12/12 phases, 384/384 tests. Core line/branch 89.71%/80.25%,
Application 91.32%/80.03%, Web 30.07%/30.31%, API 82.34%/64.63%.

Copilot security boundary: feature/copilot-security-boundary. Explicit
local operator authentication, fail-closed production policy, bounded planning,
restricted SDK permissions, shared proposal validation, single-use plan tickets,
client simulation and regression tests. See ADR-014 and copilot-security.md.
Live Copilot CLI and browser acceptance pending.

Copilot revision 8eec88ce: Windows session 20261210-194144338 stopped at
build (CS1061: PermissionRequest.ToolName absent in SDK 0.2.0); architecture,
restore and audit passed. Corrected the runtime adapter to deny every
permission callback and verify the explicitly exempt in-memory tool registrations.
No SDK upgrade or suppression; new validation pending.

Copilot revision 58b32ff5: Windows session 20261210-194729394,
27.09 s, 12/12 phases, 431/431 tests. Core line/branch 89.71%/80.25%,
Application 91.46%/80.31%, Web 30.87%/29.70%, API 83.47%/64.81%,
Contracts 95.10%/93.01% (both targets met). CI: https://github.com/enijburg/SvgEditor/actions/runs/48632161157.

Browser validation: feature/editor-browser-validation. Separate Playwright
MSTest suite, real published WASM bundle, isolated HTTPS host, mandatory
browser publish/install/test phases and trace/screenshot evidence. See ADR-015.
Windows and Linux acceptance pending.

Browser validation revision 646baee3: Windows session 20261210-195732091,
14/15 phases, 431/431 unit/API tests, 0/11 browser cases due to shared
loopback HTTPS startup failure (ERR_CONNECTION_CLOSED). Windows CI reproduced
that failure. Ubuntu CI passed 7/11 browser cases; traces identified a
selection-induced canvas layout shift creating a false drag (rectangle y
changed 40 -> 32.779991149902344 on click), and TargetInvocationException
wrapping the rejected SVG import. Corrected Windows certificate key storage,
added pinned HTTPS readiness probe, stabilized the pointer gesture coordinate
frame, and preserved mediator handler exceptions. Added click-only and
synchronous/faulted-task exception regression cases. Revalidation pending.

Browser validation revision 7f577239: Windows session 20261210-200214168,
64.09 s, 15/15 phases, 445/445 tests (340 Web, 93 API, 12 Chromium).
Core line/branch 89.71%/80.25%, Application 91.37%/80.31%, Web 30.70%/29.40%,
API 83.47%/64.81%, Contracts 95.10%/93.01%. Linux CI session
20261210-200221504 passed all 445 cases in 128.95 s, run 48635089175.
Browser validation confirms host TLS, actual interactions, rejected import,
restricted SVG, persistence, connectors and mocked Copilot approval.

Platform modernization: feature/platform-modernization, all projects net11.0,
SDK 11.0.101, framework and hosting integration patch updates, Aspire 17.0.1
path-based resources, updated architecture guardrails and retained browser gates.
See ADR-016. Full cross-platform validation and live AppHost acceptance pending.

Platform revision 1e009f0f: Windows session 20261210-200645706 passed SDK,
architecture, restore and dependency audit; build stopped at six BL0016
(.NET 11 JS interop exception handling) diagnostics in browser storage, canvas
initialization/teardown and export confirmation. Corrected these boundaries
without disabling BL0016, kept storage failures explicit, added recoverable
canvas initialization and fail-closed export confirmation. Six storage and two
browser failure-path regression cases added. Revalidation pending.

Platform revision 7026a9fc: Windows session 20261210-201343419 passed 14/15
phases, warning-free net11.0 build, 346 Web and 93 API cases, all original
12 browser cases. The two new interop retry cases timed out (451/453 total).
The ASP.NET Core v11.0.1 JSObject implementation caches resolved invocation
handlers, so replacing a global function after its first invocation does not
replace the cached failure wrapper. Corrected the test-only injection to
throw once and forward later calls through the same wrapper; assert exactly
two invocations in each recovery case. No production changes or assertion
relaxation. Revalidation pending.

Platform modernization revision e04fab70: Windows session 20261210-202151224,
66.00 s, 15/15 phases, 453/453 tests (346 Web, 93 API, 14 Chromium).
Core line/branch 89.71%/80.25%, Application 91.37%/80.31%, Web 31.01%/29.30%,
API 83.47%/64.81%, Contracts 95.10%/93.01%. Windows/Linux CI run 48638547157
passed. All projects target net11.0, Aspire 17.0.1. Live AppHost and Copilot
CLI acceptance remain separate.

Editor capabilities: feature/editor-capabilities. Implement new document,
shape creation, affine rotation, named layers with visibility/locking,
sibling z-order, presentation controls and explicit connector creation/binding.
All editing commands use transactional state; existing imported opaque content
is preserved. Application and Chromium regression cases added. See ADR-017.
Validation pending.

## Consolidated development baseline — 2026-12-10

All eleven workstreams have passed local regression validation. The final
accepted source revision is e90feebcedd4c982e90ffc2f7ba2466308209b01.
Windows session 20261210-203344475: 15/15 phases, 511/511 tests,
74.07 s, SDK 11.0.101, net11.0, PowerShell 7.7.1. Test totals: 400
Web/Core/Application, 93 API/Contracts, 18 Chromium; none failed or skipped.
Restore, transitive vulnerability audit, architecture, build, lockfile
collection and browser publication all passed.

| Assembly | Line % | Branch % | Meets 95/90 |
|---|---:|---:|---|
| Core | 91.54 | 79.68 | No |
| Application | 92.60 | 83.11 | No |
| Web | 26.03 | 24.82 | No |
| API | 83.47 | 64.81 | No |
| Contracts | 95.10 | 93.01 | Yes |

Acceptance evidence is the operator-provided local validation summary;
GitHub Actions has been disabled by the repository owner. The existing
workflow is retained unchanged for optional future use. Local validation
is authoritative. Do not require or re-enable CI to accept this baseline.

The development baseline is eligible for a non-forced fast-forward to main:
main 7e60053eb436fbedd6f1c76f48eb2032477540ac is the ancestor of the validated
52-commit feature stack. This documentation update does not modify source,
tests, packages, scripts or workflow configuration. Preserve feature branches.

### Outstanding gates and separate work

- At this historical baseline, only Contracts met the enforced 95% line /
  90% branch coverage target. The later strict coverage acceptance below
  supersedes this open item. Browser acceptance remains separate.
- Live Aspire resource startup/service discovery and explicitly authorized
  live Copilot CLI acceptance are not established by the isolated test suite.
  Production Copilot remains disabled and production readiness is not claimed.
- Generated dependency lockfiles are collected but still require a reviewed,
  committed locked-restore baseline; lockfile collection PASS is not that gate.
- Final Windows regression is verified; the final capability revision has no
  claimed Linux run. Prior platform revision passed both Windows and Linux.
- The historical codex/fix-label-alignment-with-arrow-on-resize branch remains
  separate. Its additional commit remaps legacy three-argument rotate pivots
  during resize; the validated mainline-derived handler intentionally retains
  the existing pivot while updating the angle, with regression tests for that
  behavior. The persistent connector model recalculates managed labels, but
  this does not establish equivalence for legacy linked text. Review and port
  the legacy pivot behavior separately with geometry and browser evidence;
  do not merge the obsolete handler over the transaction/geometry boundaries.
  No historical branch or pull request is removed or closed by consolidation.

## Main verification and coverage hardening

Consolidated main revision 7364ec714b74426329d9c33b217c51ef579c6031 passed
local Windows session 20261210-203807707: 15/15 phases, 511/511 tests
(400 Web, 93 API, 18 Chromium), 84.01 s. Coverage is unchanged from the
editor-capabilities baseline; only Contracts meets both thresholds.
CI remains disabled. Branch feature/coverage-hardening adds revision-bound
Cobertura diagnostics and native component rendering tests. No production
coverage exclusions, package-version changes or lowered thresholds.
The archived earlier browser report identified Razor rendering and the real
Copilot session runner as major gaps; current per-method evidence is required
before claiming a coverage improvement. See docs/coverage-hardening.md.

## Coverage hardening — accepted

Five coverage-hardening increments completed. Local strict validation
of revision 6dfe9660a39302829d304ebf2e236fb67e532410, Windows session
20261210-212651540, passed all 15 phases and 853 tests in 84.91 s.
All five measured assemblies independently exceed 95% line and 90%
branch coverage. See docs/coverage-hardening.md for exact measurements
and the 342 added regression cases. Native component tests and
deterministic Copilot transport tests supplement the existing mandatory
18 published-WASM browser cases.

The local validation entry point now enforces coverage by default;
explicit report-only runs are not acceptance. The final script-default
change and documentation do not modify validated application/test code.
A fresh normal local run on consolidated main is required to verify
that default behavior. CI remains disabled.

Coverage enforcement is no longer an outstanding engineering objective.
Remaining gates are committed/reviewed dependency locks and locked
restore, legacy linked-label pivot review, live Aspire and authorized
Copilot CLI acceptance, and production security readiness. No production
release or final Linux acceptance is inferred from this Windows result.

## Main strict-default verification and dependency lock baseline

Consolidated main 136900ef passed local Windows session
20261210-213111274: 15/15 phases, 853/853 tests, 69.87 s,
required coverage 95/90 met by all five measured assemblies.
The default gate is confirmed. See docs/coverage-hardening.md.

Begin feature/dependency-lockfiles from this validated main. No NuGet
lockfiles were committed at this baseline. Improve the lockfile
inventory/evidence collection and ensure the package audit does not
implicitly restore a second graph. Review the actual generated lockfiles
from the validated session, then commit that graph and enforce locked
restore. Do not construct lockfiles from central version declarations or
copy them from an earlier platform revision. See
docs/dependency-lockfiles.md. CI remains disabled.

## Dependency locks — reviewed Windows baseline

Operator commit 273d078d added exactly ten NuGet-generated lockfiles.
Locked Windows validation session 20261210-213723633 passed all 15
phases, 853 tests and five coverage targets in 78.39 s. The committed
graph was reviewed for inventory, central versions, dependency names,
consistent hashes and existing security floors (151 unique package/version
pairs). Default locked restore and pre/post-validation lock integrity
checks are now implemented on feature/dependency-lockfiles. Validate
the new gate before consolidation; Linux/WSL reproducibility is not
yet established. See docs/dependency-lockfiles.md.

## Dependency locks — default gate accepted on Windows

Feature revision 24cd2a06d7fa15424b14e0e64aa8b35d0e2fa34b passed
session 20261210-214515897 with the normal invocation: 15/15 phases,
853/853 tests, 90.44 s. Locked restore and all five coverage thresholds
were enforced. Lockfile integrity was checked before restore, during
evidence export and after browser acceptance. All ten committed locks
and central package versions remain unchanged. The feature branch can
be fast-forwarded into main; no application, test or validation-script
changes are needed for this documentation-only acceptance record.

Outstanding: Linux/WSL locked verification, historical linked-label
rotation-pivot review, live Aspire resource startup/service discovery,
authorized live Copilot CLI acceptance and production security readiness.
CI remains owner-disabled.

## Document session encapsulation — implementation, validation pending

The next architecture increment is ADR-019: session-owned document and
history, controlled selection, internal-only transactions, detached document
reads and component-local revision caches. No SVG/storage format or package
change is intended. Legacy independent history pushing is removed; integration
tests use actual editing commands and gesture tokens. Acceptance requires a
fresh strict local validation on the exact feature revision, including all
published-WASM browser tests and the existing coverage/locked-restore gates.
