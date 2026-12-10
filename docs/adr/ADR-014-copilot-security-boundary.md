# ADR-014: Restricted Copilot planning and bound approvals

## Status
Implemented; validation pending. Production deployment is intentionally blocked.

## Context
The Copilot CLI runs under the API host's identity. Earlier endpoints allowed
anonymous callers in Development, accepted command lists independently of a
generated plan, logged prompt data and granted every SDK permission.

## Decision
Require explicit opt-in and a randomly generated 256-bit operator bearer
credential on HTTPS endpoints in Development only. Check it before invoking
planning. CORS allows explicitly configured HTTPS origins, never wildcard
origins. Production remains disabled pending delegated identity and isolation.
No credential is packaged with the browser; the operator enters it into a
password field and can clear it. No browser storage is used for the credential.

Limit HTTP requests to 64 KiB, prompts to 4000 characters, selected elements
to 128, proposals to 32, geometry and style parameters to bounded finite
values. Use eight plan requests and 32 approval requests per minute and one
concurrent planning operation. Use cancellation deadlines for SDK startup,
session creation and message processing. Unknown/invalid context and
commands fail closed. Only safe structured selected-element summaries are
sent; text content, arbitrary XML, and external paint references are omitted.

The server-side SDK exposes exactly nine registered in-memory proposal/read-summary
tools. The SDK 0.2.0 base PermissionRequest has no ToolName property; do not
infer a tool identity from its request kind or reflect over untrusted fields.
Explicitly exempt only these application-owned functions at registration
(skip_permission), verify the exact tool allowlist and exemption flags before
creating a session, and deny every permission callback. Shell, file access,
URL, MCP, memory, hook and unknown permission requests are never approved.
Run from a temporary working directory. Do not trust model-generated descriptions or raw errors.
Generate plan summaries from validated commands. Application telemetry
contains counts and outcomes, not prompt or credential contents.

Use the same deterministic request and command validation policy in Contracts
from API and Application. Each valid plan receives an opaque random ticket
bound to a SHA-256 fingerprint of the ordered typed commands and exact context.
Tickets expire after five minutes, are consumed once atomically, and are
held in a bounded in-memory store (128 entries). Approval reports authorization
for local application, not server-side document mutation. Invalid, stale,
changed, missing, expired or replayed tickets cannot authorize application.

The browser displays exact typed commands and simulates them on a detached
draft before offering Apply. Recheck the live document identity, revision,
selection, geometry and summary data before approval and immediately before
atomic local commit. The user must explicitly apply the plan.

## Consequences
The browser remains authoritative for its own document; the API does not
claim to validate a server-side document database. Tickets are process-local
and are lost on restart or capacity eviction. The local operator token is
not multi-user identity, and application-level permission denial plus a
temporary working directory are not an OS sandbox. The CLI may retain its own
transcripts and credentials outside the editor's application logging controls.
Live authenticated runtime smoke tests, browser validation, production
identity delegation, process isolation, egress restrictions and an operational
retention policy are still required before production enablement.
