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
