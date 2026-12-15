# ADR-011: Atomic document mutations and session revisions

## Status
Implemented; validation pending.

## Decision
Application edits use EditorState.Commit on the UI's single dispatcher. The edit
receives a detached draft, runs synchronously without external I/O, validates
identity, compares content, and publishes one committed revision only on success.
Failed/cancelled edits and no-ops do not change document, history or revision.
The session owns a bounded undo/redo history (100 entries). Pointer gestures
have unique tokens: successive successful updates share one undo snapshot,
and stale tokens cannot mutate a new document. Loads, edits, undo and redo
advance a session-local monotonic revision; loads allocate a new document ID.
Reconcile selection after document changes.

Copilot uses the same draft operations, not nested mediator dispatch or direct
handler calls. A multi-command plan commits once or fails entirely. Check the
captured document ID, revision and selection before HTTP validation and again
at the synchronous local application boundary. Invalid targets fail the batch.
The server validation response is not a document commit; the browser reports
success only after its local transaction succeeds.

Auto-save subscribes to committed document changes, snapshots on notification,
debounces with cancellation and serializes storage writes. A newer write cannot
be overtaken by an older already-started write. Selection events and rolled-back
drafts never schedule a save.

## Consequences and limits
The current SVG model remains mutable, and source-compatible public document and
selection setters are retained for existing initialization/tests. Production edits
use Commit; this is not yet a compiler-enforced immutable aggregate. Legacy
PushHistory commands remain for compatibility but the browser no longer issues
manual checkpoints. History is bounded by entry count, not total bytes. Each
gesture update clones and compares the document; optimize this with measured
large-document evidence rather than weakening the transaction boundary.
A gesture groups already-committed updates; it is not one deferred transaction
across pointer events. Revision identity is scoped to the loaded session, not
persisted across reloads. Full geometry validity, browser event ordering,
durable storage failure UI and Copilot authentication/trust remain later gates.

## Follow-up

[ADR-019](ADR-019-document-session-encapsulation.md) tightens this transaction
boundary by eliminating live mutable document and history references, preserving
the existing detached-draft, gesture and notification semantics.
