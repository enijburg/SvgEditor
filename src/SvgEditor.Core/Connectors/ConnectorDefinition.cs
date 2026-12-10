namespace SvgEditor.Core.Connectors;

public enum ConnectorAnchor
{
    Border, Center, Left, Right, Top, Bottom
}

public enum ConnectorRoutingMode
{
    Curved, Straight
}

/// <summary>Persistent connection between two editable document elements.</summary>
public sealed record ConnectorDefinition(
    string SourceElementId,
    string TargetElementId,
    ConnectorAnchor SourceAnchor = ConnectorAnchor.Border,
    ConnectorAnchor TargetAnchor = ConnectorAnchor.Border,
    ConnectorRoutingMode Routing = ConnectorRoutingMode.Curved);

/// <summary>Position is a route parameter in [0,1]; offset is in document user units, perpendicular to upright text.</summary>
public sealed record ConnectorLabelBinding(string ConnectorId, double Position = 0.5, double Offset = -8);
