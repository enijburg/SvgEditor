# ADR-012: SVG geometry in document user coordinates

## Status
Implemented; validation pending.

## Decision
Core owns double-precision affine matrices, SVG number/list parsing, path grammar
and bounds. Parse all SVG path command families (M/L/H/V/C/S/Q/T/A/Z, upper/lower
case), implicit repetitions, exponent notation, reflected smooth controls,
subpaths and closepath. Resolve elliptical arcs using endpoint-to-center
conversion and radius correction. Evaluate analytic quadratic, cubic and arc
extrema after composing the affine transform, rather than bounding the control
polygon or transforming an already-expanded axis-aligned box.

Compose transforms using SVG column-vector order. Move/resize transformed
elements and groups without rewriting their source geometry; for children
of transformed groups convert document-space operations into the parent
coordinate system by conjugation. Preserve unit-bearing attributes; convert
supported absolute length units for bounds and leave viewport/font-dependent
lengths unresolved. Reject invalid or singular coordinate spaces when editing
would otherwise silently corrupt geometry. Preserve existing direct coordinate
edits for ordinary untransformed unitless primitives (including aspect-preserving
circle resize). When both group and child are selected, edit only the group.
Selection overlay, fence selection, Copilot summaries, alignment and connector
placement use document-space bounds. Keep text anchor-based fence selection.

## Limits
Bounds are geometric, excluding strokes, markers, clipping, masks, filters and
CSS cascade. Rectangles with rounded corners use their outer rectangle;
text bounds remain estimated and opaque SVG elements have no editable bounds.
Viewport-relative lengths, inherited font layout, nested svg viewports and CSS
transforms require browser context and are not solved by this engine. Source
path data is not rewritten into transformed path coordinates; matrix composition
preserves the original. Legacy path-linked labels use endpoint direction; the
connector domain model will address persistent routing, path tangents and
label layout. This is not a full SVG renderer or schema-conformance engine.
Browser acceptance and large-document profiling remain necessary.
