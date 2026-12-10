using System.Globalization;
using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Core.Connectors;

/// <summary>
/// One canonical storage representation: versioned editor metadata on ordinary SVG
/// paths and text. JSON storage and SVG import/export already preserve these attributes.
/// </summary>
public static class ConnectorMetadata
{
    private const string ConnectorVersion = "data-svg-editor-connector";
    private const string SourceId = "data-svg-editor-source-id";
    private const string TargetId = "data-svg-editor-target-id";
    private const string SourceAnchor = "data-svg-editor-source-anchor";
    private const string TargetAnchor = "data-svg-editor-target-anchor";
    private const string Routing = "data-svg-editor-routing";
    private const string LabelVersion = "data-svg-editor-connector-label";
    private const string Position = "data-svg-editor-label-position";
    private const string Offset = "data-svg-editor-label-offset";
    private const string LinkedId = "data-line-id";

    public static bool IsConnector(SvgElement element) => element.Attributes.ContainsKey(ConnectorVersion);
    public static bool IsManagedLabel(SvgElement element) => element.Attributes.ContainsKey(LabelVersion);
    public static bool IsDerived(SvgElement element) => IsConnector(element) || IsManagedLabel(element);

    public static bool IsMetadataAttribute(string name) =>
        name is ConnectorVersion or SourceId or TargetId or SourceAnchor or TargetAnchor or Routing or LabelVersion or Position or Offset;

    public static ConnectorDefinition? ReadConnector(SvgElement element)
    {
        if (!IsConnector(element)) return null;
        if (element is not SvgPath || element.Attributes[ConnectorVersion] != "1" || IsManagedLabel(element))
            throw new InvalidOperationException("Unsupported connector metadata.");

        var definition = new ConnectorDefinition(
            Require(element, SourceId), Require(element, TargetId),
            ParseAnchor(Require(element, SourceAnchor)), ParseAnchor(Require(element, TargetAnchor)),
            Require(element, Routing) switch
            {
                "curved" => ConnectorRoutingMode.Curved,
                "straight" => ConnectorRoutingMode.Straight,
                _ => throw new InvalidOperationException("Unsupported connector routing.")
            });
        Validate(definition);
        return definition;
    }

    public static ConnectorLabelBinding? ReadLabel(SvgElement element)
    {
        if (!IsManagedLabel(element)) return null;
        if (element is not SvgText || element.Attributes[LabelVersion] != "1" || IsConnector(element))
            throw new InvalidOperationException("Unsupported connector label metadata.");

        var binding = new ConnectorLabelBinding(Require(element, LinkedId),
            ParseNumber(Require(element, Position)), ParseNumber(Require(element, Offset)));
        Validate(binding);
        return binding;
    }

    public static void WriteConnector(SvgPath path, ConnectorDefinition definition)
    {
        Validate(definition);
        path.Attributes[ConnectorVersion] = "1";
        path.Attributes[SourceId] = definition.SourceElementId;
        path.Attributes[TargetId] = definition.TargetElementId;
        path.Attributes[SourceAnchor] = AnchorName(definition.SourceAnchor);
        path.Attributes[TargetAnchor] = AnchorName(definition.TargetAnchor);
        path.Attributes[Routing] = definition.Routing switch
        {
            ConnectorRoutingMode.Curved => "curved",
            ConnectorRoutingMode.Straight => "straight",
            _ => throw new InvalidOperationException("Unsupported connector routing.")
        };
    }

    public static void WriteLabel(SvgText text, ConnectorLabelBinding binding)
    {
        Validate(binding);
        text.Attributes[LabelVersion] = "1";
        text.Attributes[LinkedId] = binding.ConnectorId;
        text.Attributes[Position] = Format(binding.Position);
        text.Attributes[Offset] = Format(binding.Offset);
        text.Attributes.Remove("path"); // position is derived into standard SVG text attributes
    }

    public static void DetachLabel(SvgText text)
    {
        text.Attributes.Remove(LabelVersion);
        text.Attributes.Remove(LinkedId);
        text.Attributes.Remove(Position);
        text.Attributes.Remove(Offset);
        text.Attributes.Remove("path");
    }

    public static ConnectorAnchor ParseAnchor(string? value) => (value ?? "border").ToLowerInvariant() switch
    {
        "border" => ConnectorAnchor.Border,
        "center" => ConnectorAnchor.Center,
        "left" => ConnectorAnchor.Left,
        "right" => ConnectorAnchor.Right,
        "top" => ConnectorAnchor.Top,
        "bottom" => ConnectorAnchor.Bottom,
        _ => throw new InvalidOperationException("Unsupported connector anchor.")
    };

    private static string AnchorName(ConnectorAnchor anchor) => anchor switch
    {
        ConnectorAnchor.Border => "border",
        ConnectorAnchor.Center => "center",
        ConnectorAnchor.Left => "left",
        ConnectorAnchor.Right => "right",
        ConnectorAnchor.Top => "top",
        ConnectorAnchor.Bottom => "bottom",
        _ => throw new InvalidOperationException("Unsupported connector anchor.")
    };

    private static string Require(SvgElement element, string name) =>
        element.Attributes.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value : throw new InvalidOperationException($"Missing connector metadata: {name}.");

    private static double ParseNumber(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) && double.IsFinite(result)
            ? result : throw new InvalidOperationException("Invalid connector label coordinate.");

    internal static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static void Validate(ConnectorDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(definition.SourceElementId) ||
            string.IsNullOrWhiteSpace(definition.TargetElementId) ||
            definition.SourceElementId == definition.TargetElementId ||
            !Enum.IsDefined(definition.SourceAnchor) || !Enum.IsDefined(definition.TargetAnchor) ||
            !Enum.IsDefined(definition.Routing))
            throw new InvalidOperationException("Invalid connector definition.");
    }

    private static void Validate(ConnectorLabelBinding binding)
    {
        if (string.IsNullOrWhiteSpace(binding.ConnectorId) || !double.IsFinite(binding.Position) ||
            binding.Position is < 0 or > 1 || !double.IsFinite(binding.Offset))
            throw new InvalidOperationException("Invalid connector label binding.");
    }
}
