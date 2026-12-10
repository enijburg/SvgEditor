using SvgEditor.Core.Connectors;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Connectors.CreateConnector;

public sealed record CreateConnectorCommand(ConnectorDefinition Definition, string? Stroke = null,
    double? StrokeWidth = null, string? StrokeDashArray = null) : IRequest<string>;
