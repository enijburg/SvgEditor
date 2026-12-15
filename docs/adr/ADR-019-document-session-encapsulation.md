# ADR-019: Exclusive document session ownership

## Status

Implemented on a feature branch; strict local validation and performance
measurement pending.

## Context

ADR-011 introduced detached-draft transactions, but EditorState still exposed
the live mutable SvgDocument, mutable selection and a separately registered
HistoryStack. The public document setter and legacy PushHistory command could
replace or change state outside the intended application operations. An edit
callback could also retain or return a mutable reference later published by the
session. These paths could bypass revision tracking, connector recalculation,
undo/redo, persistence notifications and Copilot context invalidation.

## Decision

- Keep Core's mutable SVG model and existing SVG/JSON formats. Treat a model
  outside the owned session as a draft or detached snapshot, never a live view.
- EditorState owns the committed document and one private history stack.
  Its public Document getter returns a deep copy; HasDocument is a cheap
  existence check. LoadDocument is the explicit replacement transition.
- Commit is internal to Application. Validate draft identities, deep-clone the
  returned draft, refresh connectors on the owned copy, and publish only after
  success. Retained input, output or draft references cannot modify the
  supported committed SVG graph. History receives independent copies.
- History is exposed as a value-only count/capability projection. Undo and redo
  operate on the session's own stack. Remove independent history registration
  and PushHistory, preserving gesture coalescing and bounded history.
- Selection is copied and reconciled with editable document identities; publish
  a read-only set and a controlled primary selection. Selection changes end
  gestures and notify the UI without advancing the document revision or
  scheduling persistence. Reject nested state changes inside a transaction.
- Web's canvas and layer inspector cache their own detached snapshot for the
  current session/revision, not a shared mutable view. Autosave already receives
  a detached copy and need not copy it a second time. Copilot reads remain
  detached, and existing explicit context checks remain in place.
- Tests use explicit load and selection transitions, with Application friend
  access only for SvgEditor.Web.Tests. Add regression cases for reference
  leakage, history projection, nested state transitions, stale Copilot plans
  and the public API shape.

## Consequences

The session boundary is enforced for supported SVG model instances without a
wholesale immutable-domain migration. Detached projections are mutable as
standalone objects, but they have no authority over the committed state.
Consumers must not mutate or share component-local cached snapshots.

The additional clone of an accepted edit result is intentional isolation.
Component-local revision caches avoid repeatedly deep-cloning within a render
or on selection-only notifications. Allocation and latency for large documents
and high-frequency pointer gestures must be measured; no performance
improvement is claimed without evidence. The editor remains single-dispatcher,
not a general concurrent document service. The browser remains authoritative
for its own local document; this is not a new server-side security boundary.

No new assemblies or package dependencies are required. The existing
Copilot development-only deployment restrictions, locked restore, strict
coverage thresholds and published-WASM browser acceptance remain unchanged.
