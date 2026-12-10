# Copilot security and local setup

## Default behavior

The SVG editor works without Copilot. The Copilot API returns 503 when disabled,
misconfigured or running outside Development. It rejects non-HTTPS requests,
requires a valid operator credential, and has no anonymous planning or approval
endpoint. Unit and integration tests use a deterministic fake runtime; they
do not need a GitHub login or a real operator credential.

## Authentication boundary

The local operator credential authenticates the browser to the SvgEditor API.
It is a randomly generated 256-bit value represented by 64 hexadecimal
characters, sent as an HTTPS `Authorization: Bearer` header on planning and
approval requests. The value is case-sensitive and held in the browser's
component state, not browser storage or client configuration. The API compares
it with the configured credential using a fixed-time comparison.

The GitHub Copilot CLI has a separate authentication boundary: it must be
installed and authenticated under the operating-system account running the API.
The local operator credential is not a GitHub token and does not sign in to
GitHub or delegate the browser user's identity. See
[ADR-014](adr/ADR-014-copilot-security-boundary.md).

## Enable local single-operator development

Use PowerShell 7 from the repository root. Stop the API or Aspire AppHost
before changing configuration. Generate a new 256-bit credential and store
it in the API project's local .NET user-secrets store, never in the repository.
User-secrets are for development and are not an encrypted vault. Run this setup
only for initial configuration; to reuse an existing credential, use the
retrieval procedure below instead.

Before copying any credential on Windows, disable clipboard history and
clipboard synchronization in Settings > System > Clipboard. Do not copy
credentials into chat, issue reports, logs, screenshots or shared files.
Never pass the credential as a literal in a command or print the user-secrets
list to the terminal. The examples below keep the secret out of normal command
output and avoid passing it as a native process command-line argument.

```powershell
$credential = [Convert]::ToHexString(
    [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
try {
    @{
        'Copilot:Enabled' = 'true'
        'Copilot:AccessToken' = $credential
        'Copilot:AllowedOrigins:0' = 'https://localhost:7140'
    } | ConvertTo-Json -Compress | dotnet user-secrets set --project src/SvgEditor.Api
    if ($LASTEXITCODE -ne 0) { throw 'Unable to configure Copilot.' }
    Set-Clipboard -Value $credential
} finally {
    Remove-Variable credential -ErrorAction SilentlyContinue
}
```

Trust the ASP.NET Core development HTTPS certificate if necessary:

```powershell
dotnet dev-certs https --trust
```

### Start with Aspire AppHost

From the repository root, start the HTTPS profile:

```powershell
$env:DOTNET_ENVIRONMENT = 'Development'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project src/SvgEditor.AppHost --launch-profile https
```

The AppHost registers `svgeditor-api` and `svgeditor-web`, with an API service
reference and startup dependency from Web. In the Aspire dashboard, verify
that both resources are running. Open the **HTTPS** endpoint of `svgeditor-web`
(normally https://localhost:7140); the API's normal HTTPS endpoint is
https://localhost:7079. Use the actual dashboard endpoints rather than assuming
these ports when Aspire assigns different ones.

The exact browser origin (scheme, host and port, without a trailing slash or
path) must be configured in `Copilot:AllowedOrigins`. If the Web HTTPS endpoint
differs from the configured origin, stop the AppHost, replace the example
origin below with the actual origin, and restart:

```powershell
dotnet user-secrets set 'Copilot:AllowedOrigins:0' 'https://localhost:7140' --project src/SvgEditor.Api
```

Verify the origin and HTTPS API service reference again after restart. If the
assigned ports keep changing, use the standalone HTTPS profiles below for
predictable ports. Keep the allowed origins limited to explicitly authorized
local HTTPS origins; never introduce a wildcard or allow HTTP.

### Alternative: standalone HTTPS profiles

For predictable ports without Aspire, start the API and the browser separately
in two terminals:

```powershell
dotnet run --project src/SvgEditor.Api --launch-profile https
```

```powershell
dotnet run --project src/SvgEditor.Web --launch-profile https
```

Open https://localhost:7140. The API endpoint defaults to
https://localhost:7079. Do not run these standalone processes concurrently
with the AppHost on the same ports.

### Enter or retrieve the existing credential

In the editor, paste the credential into **Local operator credential** in the
Copilot panel. If the clipboard no longer contains the value, run the
following in a second PowerShell terminal from the repository root:

```powershell
try {
    $entries = @(dotnet user-secrets list --project src/SvgEditor.Api |
        Where-Object { $_ -clike 'Copilot:AccessToken = *' })
    if ($LASTEXITCODE -ne 0 -or $entries.Count -ne 1) {
        throw 'No unique Copilot credential found in API user-secrets.'
    }
    $credential = $entries[0] -creplace '^Copilot:AccessToken = ', ''
    if ($credential -cnotmatch '^[0-9A-Fa-f]{64}$') {
        throw 'The stored Copilot credential is invalid.'
    }
    Set-Clipboard -Value $credential
} finally {
    Remove-Variable -Name entries, credential -ErrorAction SilentlyContinue
}
```

Paste with Ctrl+V. Retrieving the existing credential does not change it and
does not require restarting the API or AppHost. If retrieval fails, do not
paste a potentially stale clipboard value. A page reload or new editor tab
requires entering the credential again.

After pasting, overwrite the current clipboard contents:

```powershell
Set-Clipboard -Value ' '
```

This overwrites the active clipboard with a space; it does not erase stored
clipboard history or synchronized copies. If history or synchronization was
enabled, clear saved entries and rotate the credential if exposure is suspected.
Use the Copilot panel's **Clear** button when finished to remove the credential
from the component state.

### Rotate the operator credential

Stop the API or AppHost first and clear the browser credential. Generate and
store a replacement without altering `Copilot:Enabled` or the allowed origins:

```powershell
$credential = [Convert]::ToHexString(
    [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
try {
    @{ 'Copilot:AccessToken' = $credential } |
        ConvertTo-Json -Compress | dotnet user-secrets set --project src/SvgEditor.Api
    if ($LASTEXITCODE -ne 0) { throw 'Unable to rotate the Copilot credential.' }
    Set-Clipboard -Value $credential
} finally {
    Remove-Variable credential -ErrorAction SilentlyContinue
}
```

Restart using the same HTTPS profile. The previous credential must now fail
authentication; outstanding in-memory plan tickets are lost when the API
restarts. Paste the new credential, overwrite the clipboard, and request a
new plan. Rotation is independent of the GitHub Copilot CLI login. If the
rotation fails, keep the API stopped until the configuration is corrected.

### Troubleshoot authentication and connectivity

| Symptom | Interpretation and action |
| --- | --- |
| 401 Unauthorized | The operator credential is absent, malformed or does not match the configured value. Retrieve the current value without regenerating it, paste it exactly (including case), and verify the API was restarted after a rotation. |
| 403 Forbidden | The API rejects non-HTTPS Copilot requests when access is configured. Use the HTTPS Web and API endpoints; do not bypass TLS or certificate validation. |
| 429 Too Many Requests | The API permits eight planning and 32 approval requests per one-minute fixed window, with no request queue. Allow the applicable window to reset before retrying. Do not disable rate limiting. |
| 503 Service Unavailable | Copilot is disabled, its configured token is missing/invalid, or the API is outside Development. Verify the environment and local user-secrets configuration and restart the API. Do not enable Copilot in Production. |
| Browser network, TLS or CORS error | Check the actual HTTPS endpoints in Aspire, certificate trust, the HTTPS API service reference and the exact allowed browser origin. A denied CORS preflight may appear as a network error, not an HTTP 403. |
| Planning fails after operator authentication | Check that the actual GitHub Copilot CLI is installed and authenticated as the API host account. The operator credential does not provide GitHub authentication. |

For a non-secret local Windows boundary check, send an unauthenticated POST
to the API HTTPS endpoint (adjust the example port to the dashboard endpoint):

```powershell
curl.exe --silent --show-error --output NUL --write-out '%{http_code}\n' `
    --request POST https://localhost:7079/api/copilot/plan
```

Expect 401 when access is configured in Development, or 503 when disabled or
unavailable. This verifies rejection only; it is not evidence that the actual
Copilot CLI can plan or that approval and document mutation work. Do not log
the Authorization header or use `curl --insecure`.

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

Stop the API or AppHost, then disable the local feature and remove its
credential when not needed:

```powershell
dotnet user-secrets set 'Copilot:Enabled' 'false' --project src/SvgEditor.Api
dotnet user-secrets remove 'Copilot:AccessToken' --project src/SvgEditor.Api
```

Check both commands succeed before restarting, then verify the Copilot endpoint returns 503. Clear the
credential field in the browser and overwrite the clipboard as described above.
The service is not designed for Internet exposure or multi-user use.
Production is blocked in code.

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
