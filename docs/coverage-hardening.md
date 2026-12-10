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
