using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Layers.CreateLayer;

public sealed record CreateLayerCommand(string Name, IReadOnlyCollection<string>? ElementIds = null) : IRequest<string>;
