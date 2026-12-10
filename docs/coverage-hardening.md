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
test project. The first coverage change remains unmeasured until the
operator runs local validation. Live Aspire/CLI and reviewed committed
dependency locks remain separate gates.
