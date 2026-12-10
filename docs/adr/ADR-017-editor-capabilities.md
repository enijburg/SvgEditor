# ADR-017: Transactional editor capabilities

## Status

Accepted for the development baseline (local regression PASS); see evidence below.

## Decisions

- A NewDocument command validates dimensions and explicitly replaces the
  editing session, resetting selection and history. The UI confirms the
  replacement through its separate Create blank document action.
- AddElement creates typed rectangle, circle, ellipse, line, polyline,
  polygon, quadratic path and text primitives. New elements are centered
  in the SVG viewBox (or document dimensions), or use explicit document-space
  bounds. Insertion into a transformed layer uses the inverse parent matrix.
- Rotation composes a document-space affine rotation about the editable
  selection's combined bounds; selected descendants of selected ancestors
  are not rotated twice. Derived connector paths/labels are excluded and
  refreshed at commit.
- Named layers are SVG groups with versioned data-svg-editor-layer metadata.
  Visibility is standard display=none with the previous display value
  preserved in metadata; locking is an editor policy. Explicit layer
  controls can show/unlock the layer itself. Direct mutation, selection,
  resize, movement, deletion, presentation edits and connector operations
  honor protected ancestors. A group containing a protected descendant
  cannot be moved, rotated, styled or deleted as a whole.
- Layer creation supports empty layers and grouping consecutive top-level
  editable items. Do not regroup opaque nodes, comments, existing layers
  or managed connector paths/labels. This preserves SVG coordinates and
  stacking order. New elements may be inserted into existing editable layers.
- Z-order commands reorder selected elements only among siblings, within
  contiguous editable runs; opaque content, comments and protected layers
  are stacking barriers. Stable relative order is maintained.
- Expose typed presentation changes: foreground, stroke, stroke width,
  opacity, fill/stroke opacity, font size/family/weight, text anchor and
  plain text content. Reject unsupported values and conflicting imported
  inline CSS instead of silently rewriting it. Managed labels retain their
  generated text anchor. Use existing marker-aware stroke handling.
- The layer/style inspector dispatches application commands for all
  mutations, including explicit connector creation and label binding/detach.
  No Copilot credentials are necessary for these capabilities.

## Constraints

Locking is an editor UX policy, not authorization or tamper resistance.
Undo/redo and explicit document replacement restore complete snapshots,
including layer flags. ConnectorGraph still owns derived updates and
cascading deletion/detachment, including changes to derived labels in
protected layers. Connectors remain top-level; hiding a layer does not hide
independent connectors referencing its endpoints. Imported layer inline
display overrides cannot be edited by the visibility command. Existing SVG
groups without editor layer metadata are not automatically promoted to
managed layers. Reparenting arbitrary nested or noncontiguous existing items
and importing raster images are outside this first capability scope. Path
insertion is a preset curve rather than a freehand or node editor. Advanced
CSS editing, precise font metrics, interactive rotation handles and touch
input remain separate enhancements.

## Acceptance

All existing unit/API and Chromium acceptance cases must remain green.
New application tests cover creation, geometry, rotation and connector
refresh, protected-layer enforcement, stable z-order, typed styles,
fidelity, rollback and history. New Chromium cases exercise the actual
inspector, layer controls, canvas gestures, save/reimport, connector
controls and undo/redo. Live Aspire/CLI acceptance and mandatory 95/90
coverage enforcement remain separate gates.

## Validation evidence

Revision e90feebc passed local Windows session 20261210-203344475:
15/15 phases, 511/511 cases (400 Web, 93 API, 18 Chromium), 74.07 s.
Coverage enforcement and live Aspire/Copilot acceptance remain outstanding.
The final capability revision is not claimed to have passed Linux. CI is
owner-disabled; local validation is the authoritative acceptance gate.
