using SvgEditor.Core.Connectors;
using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Canvas.RotateElements;

public sealed class RotateElementsHandler(EditorState state) : IRequestHandler<RotateElementsCommand, Unit>
{
    public Task<Unit> Handle(RotateElementsCommand request, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(request.Degrees))
            throw new ArgumentException("Rotation must be finite.");
        state.Commit("Rotate selection", doc =>
        {
            foreach (var id in request.ElementIds)
                _ = DocumentEdits.RequireElement(doc, id);
            var ids = SvgGeometry.TopLevelSelection(doc, request.ElementIds)
                .Where(id => !ConnectorMetadata.IsDerived(doc.FindById(id)!) &&
                    doc.FindById(id) is not (SvgUnknown or SvgComment or SvgText { LinkedLineId: not null }))
                .ToArray();
            if (ids.Length == 0 || request.Degrees % 360 == 0)
                return doc;

            var bounds = ids.Select(id => SvgGeometry.Bounds(doc, id) ??
                throw new InvalidOperationException("Selection has no editable bounds.")).ToArray();
            var cx = (bounds.Min(b => b.X) + bounds.Max(b => b.X + b.Width)) / 2;
            var cy = (bounds.Min(b => b.Y) + bounds.Max(b => b.Y + b.Height)) / 2;
            var matrix = SvgMatrix.Translation(cx, cy) * SvgMatrix.Rotation(request.Degrees) * SvgMatrix.Translation(-cx, -cy);
            foreach (var id in ids)
                doc = doc.ReplaceElement(SvgGeometry.TransformInDocument(doc, doc.FindById(id)!, matrix));
            return doc;
        }, cancellationToken: cancellationToken);
        return Task.FromResult(Unit.Value);
    }
}
