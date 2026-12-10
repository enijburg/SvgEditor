# ADR-009: Document persistence and semantic XML fidelity

## Status
Implemented; validation pending.

## Decision
Persist the concrete SVG element kind explicitly, along with stable editor identity,
source attributes, group children, text/comment contents and unknown XML fragments.
Avoid serializing derived geometry values that could overwrite lexical SVG attributes
(e.g. "1cm"). Use the same JSON settings in browser and in-memory storage. Read
recoverable legacy shape snapshots; reject incomplete legacy groups, text, comments
or unknown elements instead of manufacturing missing data. Report restore failure
without deleting the saved snapshot.

Use expanded XML attribute names and namespace declarations rather than local-name
flattening. Preserve group comments, prolog/epilog comments, metadata, namespace
bindings and structured content. Unsupported or rich elements are opaque SvgUnknown
nodes with a namespace URI and intact XML fragment. The inert preview still
allowlists tags and attributes; foreign namespaces and external references remain
restricted. XLink href is projected to a safe local href without modifying source.
Export stable editor identities and use a shared document replacement helper so
mutations retain document metadata. Reject duplicate editor identities, invalid
fragments and unsupported document/group processing instructions explicitly.

## Trade-offs
Semantic XML preservation is not byte-for-byte preservation. Whitespace-only
layout between group/root children, original declaration encoding, and formatting
may change. Namespace-less legacy SVG is normalized on export. Rich text and
structured shapes are preserved but not yet fully editable. Root inherited styling,
exact SVG 1.1 schema conformance, browser reload/security acceptance, and the
transactional autosave lifecycle require further work. Existing snapshots that
already lost derived content cannot be reconstructed from missing data.
