# ADR-008: Inert SVG preview

## Status
Accepted for implementation; acceptance tests pending.

## Context
SVG files are untrusted XML and may contain scripting, HTML, external references,
and CSS. Passing imported attributes or raw XML to the browser as markup violates
the editor's security boundary.

## Decision
Bound XML parsing by size, node count, attribute count and nesting, prohibit DTDs,
and require an SVG root. Render known elements through a positive attribute policy.
Render unknown SVG nodes through a reconstructed, allowlisted element tree and
Blazor render-tree APIs, never raw MarkupString. Escape text by using AddContent.
Strip unsupported tags, event attributes, arbitrary styles, and external resource
references. Rewrite local IDs and fragment references into an editor-specific DOM
namespace so source references cannot target the surrounding application's IDs.
Allow only common inert SVG constructs, restricted presentation CSS, local
references, and inline raster image data. Do not copy imported styles or IDs onto
hit-area elements.

Do not silently remove source content from the existing document model. The UI
warns when content is restricted in the preview and requires confirmation before
source export. Export is not a trusted/sanitized SVG service. Fidelity for unsupported
source constructs remains a separate workstream.

## Trade-offs
Stylesheets, filters, animation, foreignObject, external images, and arbitrary CSS
are not previewed in this initial allowlist. Some existing diagrams will look
different. Browser-level security and rendering regression tests are mandatory
before production acceptance; unit tests do not establish browser isolation.
Revisit support for safe styles and additional SVG features with explicit grammar
and browser tests rather than introducing a permissive fallback.
