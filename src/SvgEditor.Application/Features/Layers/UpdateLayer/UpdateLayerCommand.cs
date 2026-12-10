using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Layers.UpdateLayer;

public sealed record UpdateLayerCommand(string LayerId, string? Name = null, bool? Visible = null,
    bool? Locked = null) : IRequest<Unit>;
