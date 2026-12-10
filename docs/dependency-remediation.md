# Dependency security remediation

Observed on Windows using SDK 11.0.101, revision f5a3bb60: restore failed on NU1902,
NU1903 and NU1904; build and tests were not reached.

| Component | Observed version | Remediation |
|---|---|---|
| Microsoft.Extensions.Validation | 10.0.5 | Update Blazor and ASP.NET Core references to 10.0.16 |
| Aspire Dashboard / Hosting / Hosting.AppHost | 13.2.0 | AppHost SDK 13.6.5 |
| OpenTelemetry.Api and OTLP exporter | 1.15.0 | Align OpenTelemetry references at 1.17.0 |
| MessagePack | 2.5.192 / 2.5.198 | Explicit floor 2.5.307 |
| Nerdbank.MessagePack | 1.0.2 | Explicit floor 1.2.4; align StreamJsonRpc at 2.25.29 |

## Evidence

- https://github.com/advisories/GHSA-rqwp-67g9-2w53
- https://github.com/advisories/GHSA-4g86-54fm-h9h8
- https://github.com/advisories/GHSA-f7vh-h5g3-7jrh
- https://github.com/advisories/GHSA-g94r-2vxg-569j
- https://github.com/advisories/GHSA-4625-4j76-fww9
- https://github.com/advisories/GHSA-mr8r-92fq-pj8p
- https://github.com/advisories/GHSA-q834-8qmm-v933
- https://github.com/advisories/GHSA-hv8m-jj95-wg3x
- https://github.com/advisories/GHSA-vh6j-jc39-fggf
- https://github.com/advisories/GHSA-2cwq-pwfr-wcw3
- https://github.com/advisories/GHSA-92vj-hp7m-gwcj
- https://github.com/advisories/GHSA-qjvr-435c-5fjh
- https://www.nuget.org/packages/StreamJsonRpc/2.25.29
- https://www.nuget.org/packages/Aspire.Hosting/13.6.5

## Acceptance (pending)

A clean restore must resolve the complete graph without audit warnings, including any
additional advisories revealed by the new graph. The build, MSTest suite and actual
Copilot session smoke test must pass before these updates are accepted. Verify lock files
on Windows and Linux; do not generate or edit lock files by hand. No audit suppression.

## Windows validation evidence: 5e75ce70

User-provided validation log, session 20261210-184311191, Release, SDK 11.0.101:

- Restore: all six projects succeeded.
- Audit: no vulnerable packages reported in any project by the configured sources.
- Build: succeeded with zero errors and one ASPIRE010 warning.
- Web tests: 195 passed, one failed (stale path-label expectation).
- API tests: 51 passed, one failed (unavailable-CLI test assumed an unauthenticated environment).

The follow-up enables the SDK-paired Aspire CLI bundle and removes the dependency
on live Copilot in routine tests. Its validation is pending; the prior evidence
must not be treated as a passing gate for the follow-up revision.

## Windows validation evidence: 470d8960

User-provided validation log, session 20261210-184609329, Release, SDK 11.0.101:

- Restore and vulnerability audit: PASS (six projects).
- Build: PASS, 0 warnings, 0 errors, 5.82 seconds.
- Web tests: 197/197 passed.
- API tests: 55/55 passed.
- Overall: PASS, 252 tests, 0 failures, 0 skipped.

This confirms the Windows engineering baseline on that revision. Live Copilot,
Linux CI, generated lockfile review, and coverage acceptance are separate gates.

## Linux validation evidence: 470d8960

GitHub Actions run 48620052051, job 149415530987, session 20261210-184617876:
restore and audit PASS; build PASS (0 warnings/errors); 197 Web + 55 API tests PASS.
https://github.com/enijburg/SvgEditor/actions/runs/48620052051

Coverage follow-up f77e124d: both Windows and Linux built without warnings and
passed Web tests, but validation stopped because VSTest retained two copies of
the Cobertura attachment. The report resolver now deduplicates identical copies
by SHA-256 and requires an unambiguous reported attachment if copies differ.

## Windows coverage baseline: 5bff3f8e

User-provided validation log, session 20261210-185249668, Release, SDK 11.0.101:
restore and audit PASS, build PASS (0 warnings/errors, 5.77 s), tests PASS
(197 Web + 55 API, 252 total). Both coverage attachments were resolved successfully.

| Module | Line | Branch | Meets 95/90 target |
|---|---:|---:|---|
| SvgEditor.Web | 55.93% | 52.04% | No |
| SvgEditor.Api | 82.34% | 64.63% | No |

These are measured module-wide baselines, not accepted final core thresholds.
The console progress change preserves measurement and the opt-in coverage gate.
