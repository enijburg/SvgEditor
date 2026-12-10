# Copilot security and local setup

## Default behavior

The SVG editor works without Copilot. The Copilot API returns 503 when disabled,
misconfigured or running outside Development. It rejects non-HTTPS requests,
requires a valid operator credential, and has no anonymous planning or approval
endpoint. Unit and integration tests use a deterministic fake runtime; they
do not need a GitHub login or a real operator credential.

## Enable local single-operator development

Use PowerShell from the repository root. Generate a new 256-bit credential and
store it in the API project's local .NET user-secrets store, never in the
repository. User-secrets are for development and are not an encrypted vault.

```powershell
$credential = [Convert]::ToHexString(
    [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
@{
    'Copilot:Enabled' = 'true'
    'Copilot:AccessToken' = $credential
    'Copilot:AllowedOrigins:0' = 'https://localhost:7140'
} | ConvertTo-Json -Compress | dotnet user-secrets set --project src/SvgEditor.Api
# Paste the credential into the HTTPS editor's password field.
Set-Clipboard -Value $credential
Remove-Variable credential
```

Trust the ASP.NET Core development HTTPS certificate if necessary:

```powershell
dotnet dev-certs https --trust
```

For predictable ports, start the API and the browser separately, in two terminals:

```powershell
dotnet run --project src/SvgEditor.Api --launch-profile https
```

```powershell
dotnet run --project src/SvgEditor.Web --launch-profile https
```

Open https://localhost:7140 and enter the generated local operator credential
in the Copilot panel. Clear the clipboard after pasting. The API endpoint
defaults to https://localhost:7079. The GitHub Copilot CLI must be installed
and authenticated under the API process's local operating-system account.
For Aspire-assigned HTTPS ports, configure the exact Web origin in user-secrets
and use the HTTPS API service reference; do not broaden CORS to all origins.

## SDK permission policy

The pinned GitHub.Copilot.SDK 0.2.0 contract does not expose ToolName on
PermissionRequest. The runtime adapter therefore rejects every permission
callback, while only the nine explicitly registered, in-memory proposal and
snapshot-reading functions use the per-tool skip_permission metadata. The
session builder checks the exact allowlist and flags before starting a
session. No generic custom-tool permission is granted. Live CLI behavior
still requires verification; if the runtime requests permission for an
exempt tool, it is denied rather than broadening access.

## Review and approval

1. Select the intended SVG elements and request an edit.
2. The API validates the selected-element snapshot, runs only proposal tools
   and returns validated commands with a five-minute, single-use plan ID.
3. The browser simulates the exact commands locally and displays their parameters.
4. Apply explicitly. The API verifies and consumes the ticket; the browser
   rechecks the live context and commits one undoable transaction.
5. If any edit, selection change, expiry or rejected approval intervenes,
   request a new plan.

Disable the local feature and remove its credential when not needed:

```powershell
dotnet user-secrets set 'Copilot:Enabled' 'false' --project src/SvgEditor.Api
dotnet user-secrets remove 'Copilot:AccessToken' --project src/SvgEditor.Api
```

Restart the API to apply configuration changes. Clear the credential field
in the browser. The service is not designed for Internet exposure or
multi-user use. Production is blocked in code.

## Evidence still required

Run the repository validation script. For a live smoke test, confirm that a
selected rectangle can be recolored via the genuine authenticated CLI, the
preview does not mutate the document, Apply creates exactly one undo entry,
and unauthorized access and changed/expired/replayed plans fail. Verify
runtime permission denial and check the actual CLI's transcript retention
and configuration discovery. A temporary working directory and SDK permission
filter are defense-in-depth, not a security sandbox. No production Copilot
acceptance is claimed by mocked integration tests.

## Runtime lifecycle boundary

The internal Copilot SDK transport adapter forwards client/session operations
to the pinned SDK. CopilotSessionRunner owns client startup and publication,
the permission-reviewed session configuration, terminal event handling and
resource cleanup. Startup, sessions and teardown are serialized; a failed
or canceled startup candidate is never published. A session has a 30-second
cooperative deadline covering creation, send and event completion, within
the planner's existing 45-second deadline. Late events cannot change the
completed result. The subscription is removed before session disposal.
Shutdown attempts client disposal even when stopping fails and attempts
workspace cleanup even when client disposal fails.

Deterministic tests inject transport failures and manually trigger deadlines
without starting the actual CLI. They preserve the existing permission and
proposal policies. A transport that ignores cancellation or stalls during
disposal can still delay teardown; hard process isolation/termination is not
provided by these changes. The authenticated live SDK/CLI smoke test and
production security acceptance are still required.
