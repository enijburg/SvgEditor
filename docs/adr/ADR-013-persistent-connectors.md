# ADR-013: Persistent connectors and derived label geometry

## Status
Implemented; validation pending.

## Decision
Core owns typed ConnectorDefinition, ConnectorLabelBinding, anchor/routing enums,
a metadata codec, routing and relationship reconciliation. Store one canonical
relationship representation in versioned data-svg-editor-* attributes on
ordinary SVG paths and text; reuse the existing JSON and XML persistence contracts.
Materialize standard SVG path data and text coordinates/rotation so exported
documents render in ordinary viewers without editor code. Do not copy relationship
metadata into the preview DOM. Legacy paths remain ordinary independent geometry.

Resolve six anchor modes against document-space bounding boxes, support straight
and quadratic curved routes, and position managed labels by curve parameter and
perpendicular offset relative to the upright tangent. Nested transformed endpoints
and labels are supported; label layout cancels parent scaling/rotation to maintain
document-space orientation. The existing curved Copilot arrow remains the default.
Explicit CreateConnector, UpdateConnector, BindConnectorLabel and DetachConnectorLabel
vertical slices share draft operations with Copilot.

Refresh relationships at import, JSON restore, document load, export and commit.
A failed relationship resolution prevents commit; undo/redo restore the complete
snapshot. Deleting a previously valid endpoint removes dependent connectors;
deleting a connector detaches surviving labels at their last pose. New dangling
relationships are rejected. Derived paths and labels are not independently moved
or resized; use connector or label update commands. The renderer shows no resize
handles for a derived-only selection.

## Limits
Managed connectors are top-level paths. Their endpoints cannot be derived
geometry or groups containing derived geometry, preventing recursive bounds
dependencies. Anchor positions are bounding-box based, not exact shape
intersections. Routing is not obstacle avoiding, and label parameter is not
arc-length fraction. Manual drag handles, routing/label property controls and
orthogonal routing are not included. Unused marker definitions are retained to
avoid deleting shared or opaque references. Older paths without relationship
metadata cannot reliably be converted automatically. Legacy text links retain
their existing behavior. Reconciliation currently recalculates all managed
relationships; large-diagram performance and browser acceptance remain open.
