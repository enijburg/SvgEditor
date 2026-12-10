# Reproducible dependency resolution

## Starting point

Validated main: 136900efaad758c0698a79eb6b75b1976746bd88.
Windows validation session 20261210-213111274 passed all 15 phases
and 853 tests in 69.87 s, with mandatory coverage enforcement.
There are ten solution projects (seven production, three test).
RestorePackagesWithLockFile is already enabled in Directory.Build.props;
the actual NuGet locks were collected in the validation session but none
is committed to Git. No package upgrades are part of this workstream.

## Phase 1 — collect and review

Use the actual lockfiles from the accepted session, not a reconstruction
from direct PackageReference versions. Verify all solution projects are
represented, including the dependency-free Core and Contracts projects,
and inspect every target framework and runtime-specific section (notably
the Blazor browser-wasm section). Preserve exact generated resolutions
and package content hashes. Review direct versions, security floors,
transitive closure, and cross-project references. A prior net10.0 lock
file is not evidence for the current net11.0 graph.

The validation script now inventories the solution, rejects missing
lockfiles, validates their top-level NuGet format and target framework,
and exports a ZIP containing the lockfiles and a revision-bound manifest.
It does not replace NuGet's own dependency graph validation. The package
audit uses dotnet package list --no-restore after the explicit restore.

For the already completed accepted session, archive its existing copies
and prompt-summary.txt together. No new restore is necessary:

```powershell
$session = Join-Path $PWD 'artifacts/validation/20261210-213111274'
Compress-Archive -LiteralPath @(
    (Join-Path $session 'lockfiles'),
    (Join-Path $session 'prompt-summary.txt')
) -DestinationPath (Join-Path $session 'dependency-locks.zip') -Force
```

The existing-evidence export option additionally generates a manifest
when run from a checkout at the evidence revision. It reads archived
copies, not the current working tree's generated lockfiles.

## Phase 2 — establish the committed graph

After reviewing the archive, commit the actual ten project lockfiles.
Enable locked restore for normal builds/validation only after all
lockfiles are present. Verify committed lockfiles before and after the
complete validation, including audit, build and browser publish.
Treat missing, modified or untracked expected locks as a failed
acceptance gate. Keep coverage enforcement mandatory.

Run a full locked validation on Windows. Verify the same graph with
the pinned SDK on Linux/WSL before claiming cross-platform reproducibility.
A changed SDK patch or runtime-specific graph can legitimately require
a reviewed lock update; do not silently regenerate it during acceptance.
A deliberate update must use a separate dependency-change workflow,
review the full lock diff, repeat the vulnerability audit and validate
the committed graph. Avoid combining force-evaluation and locked mode.

## Scope and limitations

This initial change does not enable default locked restore or claim
that the current lock graph has been reviewed. The exact archive from
the validated Windows session is required. NuGet lockfiles constrain
package resolution and package content; they do not establish bit-for-bit
identical build outputs, pin OS tooling or prove actual Copilot/Aspire
runtime acceptance. CI remains disabled; local validation is authoritative.

References:
- https://learn.microsoft.com/nuget/consume-packages/package-references-in-project-files#locking-dependencies
- https://learn.microsoft.com/dotnet/core/compatibility/sdk/10.0/dotnet-package-list-restore
- https://learn.microsoft.com/nuget/reference/errors-and-warnings/nu1512

## Reviewed lockfile baseline — Windows acceptance

Revision 273d078d61f3ffb3172beec1ef069b5388739f09 is the actual
operator-generated lockfile commit on feature/dependency-lockfiles.
Windows session 20261210-213723633 ran Invoke-Validation.ps1 -LockedRestore
with required coverage enforcement. All 15 phases passed, 853/853 tests
passed, elapsed 78.39 s, SDK 11.0.101, PowerShell 7.7.1. All five coverage
rates are unchanged from validated main 136900ef.

Git review confirmed that the commit added exactly the ten expected
lockfiles and modified no other files. Every file uses NuGet format 2.

| Project | net11.0 dependency entries |
|---|---:|
| Api | 39 |
| AppHost | 64 |
| Application | 2 |
| Contracts | 0 |
| Core | 0 |
| ServiceDefaults | 23 |
| Web | 30 |
| Api.Tests | 86 |
| Browser.Tests | 22 |
| Web.Tests | 48 |

Web also has an empty net11.0/browser-wasm section in the generated
lockfile. The solution contains 151 distinct non-project package/version
pairs. All content hashes have the expected base64 SHA-512 representation
and identical package/version pairs agree across lockfiles. All 21 centrally
declared direct package versions match the generated direct resolutions.
Three additional direct entries are SDK-generated Web assets, ILLink and
WebAssembly packages at 11.0.1. Every declared dependency name in the lock
entries resolves to a package or project in the corresponding graph.
MessagePack 2.5.307, Nerdbank.MessagePack 1.2.4 and StreamJsonRpc 2.25.29
retain their reviewed security floors. This review checks consistency of
the committed graph; the successful NuGet restore is the resolution
acceptance evidence, not an independent download/hash verification of
all upstream packages.

## Phase 3 — default locked restore and integrity gate

Set RestoreLockedMode=true by default in Directory.Build.props and
default the existing validation LockedRestore switch to true. Before
restore, Test-DependencyLocks.ps1 checks the exact solution inventory,
committed and indexed Git paths, and content against the validation
revision. Path-aware Git hashing permits normal checkout line ending
conversion without trusting status/index stat caches. The lockfile
phase repeats the committed-content check and verifies raw SHA-256
against the exported manifest and archived copies. After Chromium
tests, verify the same committed locks and evidence again. A failure
at any check prevents acceptance. The validation still has 15 phases,
including the existing mandatory coverage and browser gates.

A dependency update is an explicit operation, not a side effect of
normal build or validation:

```powershell
dotnet restore SvgEditor.slnx --force-evaluate -p:RestoreLockedMode=false
git diff -- Directory.Packages.props Directory.Build.props src tst
# Review and commit the actual dependency changes and generated lockfiles.
./scripts/Invoke-Validation.ps1
```

The existing -LockedRestore:$false switch is retained for maintenance
runs and overrides the project-level default for the explicit restore.
Such runs are diagnostic only. The copyable summary identifies this mode.
Do not enable CI. Windows verification of the new default and integrity
guards is pending, as is Linux/WSL locked acceptance. No package or
application code changes are included in this increment.

## Phase 3 — Windows default-gate acceptance

Revision 24cd2a06d7fa15424b14e0e64aa8b35d0e2fa34b passed Windows
session 20261210-214515897 in 90.44 s using the ordinary
Invoke-Validation.ps1 invocation, without switches. SDK 11.0.101;
PowerShell 7.7.1; Windows 10.0.26200. All 15 phases and 853 tests
passed (705 Web/Core/Application, 130 API/Contracts, 18 Chromium);
zero failures or skips.

The summary explicitly reported LOCKED (NuGet --locked-mode) and
REQUIRED (95% line / 90% branch per assembly). The restore, lockfiles
and final browser phase checks all passed, including committed/indexed
content checks and comparison of archived SHA-256 evidence.

| Assembly | Line % | Branch % |
|---|---:|---:|
| Core | 98.64 | 91.65 |
| Application | 98.44 | 91.97 |
| Web | 97.43 | 92.15 |
| API | 97.14 | 93.60 |
| Contracts | 95.10 | 93.01 |

The ten-lockfile Windows baseline and mandatory locked-restore default
are accepted. Consolidate by non-forced fast-forward to main. This
acceptance record changes documentation only; the validated scripts,
package declarations, lockfiles and application/test source are
unchanged. No independent execution of negative integrity-check
scenarios is claimed. Linux/WSL locked validation of this same graph
remains outstanding; Windows acceptance does not establish that result.
CI remains disabled.
