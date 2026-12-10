using SvgEditor.Core.Connectors;
using SvgEditor.Core.Layers;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Layers.CreateLayer;

public sealed class CreateLayerHandler(EditorState state) : IRequestHandler<CreateLayerCommand, string>
{
    public Task<string> Handle(CreateLayerCommand request, CancellationToken cancellationToken = default)
    {
        var name = LayerNames.Validate(request.Name);
        var id = Guid.NewGuid().ToString();
        state.Commit("Create layer", doc =>
        {
            var ids = request.ElementIds?.ToHashSet(StringComparer.Ordinal) ?? [];
            var children = doc.Elements.Where(element => ids.Contains(element.Id)).ToList();
            if (children.Count != ids.Count)
                throw new InvalidOperationException("Only top-level elements can be grouped into a layer.");
            foreach (var child in children)
            {
                _ = DocumentEdits.RequireElement(doc, child.Id);
                if (!LayerPolicy.IsOrderable(child) || LayerPolicy.IsLayer(child) || ConnectorMetadata.IsDerived(child))
                    throw new InvalidOperationException("Layers cannot regroup opaque nodes, existing layers or managed connectors and labels.");
            }
            var index = children.Count == 0 ? doc.Elements.Count : doc.Elements.IndexOf(children[0]);
            if (children.Count > 0 && !doc.Elements.Skip(index).Take(children.Count).SequenceEqual(children))
                throw new InvalidOperationException("Select consecutive top-level elements to preserve SVG stacking order.");

            doc.Elements.RemoveRange(index, children.Count);
            doc.Elements.Insert(index, new SvgGroup
            {
                Id = id,
                Attributes = new Dictionary<string, string>
                {
                    [LayerPolicy.LayerAttribute] = "1",
                    [LayerPolicy.NameAttribute] = name
                },
                Children = children
            });
            return doc;
        }, cancellationToken: cancellationToken);
        return Task.FromResult(id);
    }
}
