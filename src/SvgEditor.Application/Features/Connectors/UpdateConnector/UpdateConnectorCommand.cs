using SvgEditor.Core.Connectors;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Connectors.UpdateConnector;

public sealed record UpdateConnectorCommand(string ConnectorId, ConnectorDefinition Definition) : IRequest<Unit>;
