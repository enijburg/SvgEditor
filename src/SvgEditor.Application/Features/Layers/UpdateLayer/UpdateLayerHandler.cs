using SvgEditor.Core.Layers;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Layers.UpdateLayer;

public sealed class UpdateLayerHandler(EditorState state) : IRequestHandler<UpdateLayerCommand, Unit>
{
    public Task<Unit> Handle(UpdateLayerCommand request, CancellationToken cancellationToken = default)
    {
        state.Commit("Update layer", doc =>
        {
            if (!LayerPolicy.CanConfigure(doc, request.LayerId) || doc.FindById(request.LayerId) is not SvgGroup layer)
                throw new InvalidOperationException("Layer is unavailable or belongs to a protected ancestor.");
            if (request.Name is not null)
                layer.Attributes[LayerPolicy.NameAttribute] = LayerNames.Validate(request.Name);
            if (request.Visible is { } visible)
            {
                if (layer.Attributes.GetValueOrDefault("style", "").Split(';')
                    .Any(part => string.Equals(part.Split(':', 2)[0].Trim(), "display", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("Layer visibility is controlled by imported inline CSS.");
                if (!visible && !LayerPolicy.IsHidden(layer))
                {
                    if (layer.Attributes.TryGetValue("display", out var previousDisplay))
                        layer.Attributes[LayerPolicy.PreviousDisplayAttribute] = previousDisplay;
                    else
                        layer.Attributes.Remove(LayerPolicy.PreviousDisplayAttribute);
                    layer.Attributes["display"] = "none";
                }
                else if (visible && LayerPolicy.IsHidden(layer))
                {
                    if (layer.Attributes.Remove(LayerPolicy.PreviousDisplayAttribute, out var previousDisplay))
                        layer.Attributes["display"] = previousDisplay;
                    else
                        layer.Attributes.Remove("display");
                }
            }
            if (request.Locked is { } locked)
            {
                if (locked)
                    layer.Attributes[LayerPolicy.LockedAttribute] = "true";
                else
                    layer.Attributes.Remove(LayerPolicy.LockedAttribute);
            }
            return doc;
        }, cancellationToken: cancellationToken);
        return Task.FromResult(Unit.Value);
    }
}
