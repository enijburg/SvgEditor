using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Connectors.DetachConnectorLabel;

public sealed record DetachConnectorLabelCommand(string TextId) : IRequest<Unit>;
