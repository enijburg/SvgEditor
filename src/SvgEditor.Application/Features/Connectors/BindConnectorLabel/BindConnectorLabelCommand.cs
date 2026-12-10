using SvgEditor.Core.Connectors;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Connectors.BindConnectorLabel;

public sealed record BindConnectorLabelCommand(string TextId, ConnectorLabelBinding Binding) : IRequest<Unit>;
