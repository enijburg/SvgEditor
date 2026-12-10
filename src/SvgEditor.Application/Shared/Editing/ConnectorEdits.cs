using System.Globalization;
using System.Xml.Linq;
using SvgEditor.Core.Connectors;
using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Web.Shared.Editing;

/// <summary>Draft operations used by both explicit connector editing slices and Copilot.</summary>
internal static class ConnectorEdits
{
    private const string DefaultArrowColor = "#333333";
    private const string DefaultArrowStrokeWidth = "2";
    private const int ArrowheadWidth = 10;
    private const int ArrowheadHeight = 7;

    public static SvgDocument Create(SvgDocument document, string connectorId, ConnectorDefinition definition,
        string? stroke = null, double? strokeWidth = null, string? strokeDashArray = null)
    {
        if (document.FindById(connectorId) is not null)
            throw new InvalidOperationException("Connector identity already exists.");
        if (strokeWidth.HasValue && (!double.IsFinite(strokeWidth.Value) || strokeWidth.Value < 0))
            throw new ArgumentException("Stroke width must be finite and non-negative.");

        var source = DocumentEdits.RequireElement(document, definition.SourceElementId);
        var target = DocumentEdits.RequireElement(document, definition.TargetElementId);
        var sourceBounds = SvgGeometry.Bounds(document, source.Id) ??
            throw new InvalidOperationException("Source has no editable bounds.");
        var targetBounds = SvgGeometry.Bounds(document, target.Id) ??
            throw new InvalidOperationException("Target has no editable bounds.");
        var route = ConnectorRouter.Route(sourceBounds, targetBounds, definition.SourceAnchor, definition.TargetAnchor, definition.Routing);

        var markerId = $"arrowhead-{Guid.NewGuid():N}";
        var (defs, path) = BuildArrowElements(route, markerId, connectorId, stroke,
            strokeWidth?.ToString(CultureInfo.InvariantCulture), strokeDashArray);
        ConnectorMetadata.WriteConnector(path, definition);

        var elements = new List<SvgElement>(document.Elements);
        var firstNonDefinition = elements.FindIndex(element => element is not SvgUnknown { Tag: "defs" });
        elements.Insert(firstNonDefinition < 0 ? elements.Count : firstNonDefinition, defs);
        elements.Add(path);
        return document.WithElements(elements);
    }

    public static SvgDocument Update(SvgDocument document, string connectorId, ConnectorDefinition definition)
    {
        var path = RequireConnector(document, connectorId);
        _ = DocumentEdits.RequireElement(document, definition.SourceElementId);
        _ = DocumentEdits.RequireElement(document, definition.TargetElementId);
        ConnectorMetadata.WriteConnector(path, definition);
        return document;
    }

    public static SvgDocument BindLabel(SvgDocument document, string textId, ConnectorLabelBinding binding)
    {
        _ = RequireConnector(document, binding.ConnectorId);
        if (DocumentEdits.RequireElement(document, textId) is not SvgText text)
            throw new InvalidOperationException("The label target must be editable text.");
        ConnectorMetadata.WriteLabel(text, binding);
        return document;
    }

    public static SvgDocument DetachLabel(SvgDocument document, string textId)
    {
        if (DocumentEdits.RequireElement(document, textId) is not SvgText text)
            throw new InvalidOperationException("The label target must be editable text.");
        if (ConnectorMetadata.ReadLabel(text) is not null)
            ConnectorMetadata.DetachLabel(text);
        return document;
    }

    private static SvgPath RequireConnector(SvgDocument document, string id)
    {
        var element = DocumentEdits.RequireElement(document, id);
        return element is SvgPath path && ConnectorMetadata.ReadConnector(path) is not null
            ? path : throw new InvalidOperationException("Element is not a managed connector.");
    }

    public static (SvgUnknown Defs, SvgPath Arrow) BuildArrowElements(ConnectorRoute route,
        string markerId, string arrowId, string? stroke = null, string? strokeWidth = null, string? strokeDashArray = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var arrowStroke = stroke ?? DefaultArrowColor;
        var arrowStrokeWidth = strokeWidth ?? DefaultArrowStrokeWidth;

        // Build arrowhead marker as a defs element
        var refX = ArrowheadWidth;
        var refY = (ArrowheadHeight / 2.0).ToString(inv);
        XNamespace svg = "http://www.w3.org/2000/svg";
        var markerXml = new XElement(svg + "marker",
            new XAttribute("id", markerId),
            new XAttribute("markerWidth", ArrowheadWidth),
            new XAttribute("markerHeight", ArrowheadHeight),
            new XAttribute("refX", refX),
            new XAttribute("refY", refY),
            new XAttribute("orient", "auto"),
            new XElement(svg + "polygon",
                new XAttribute("points", $"0 0, {ArrowheadWidth} {refY}, 0 {ArrowheadHeight}"),
                new XAttribute("fill", arrowStroke))).ToString(SaveOptions.DisableFormatting);
        var defs = new SvgUnknown("defs")
        {
            Id = Guid.NewGuid().ToString(),
            Attributes = [],
            InnerXml = markerXml
        };

        var pathD = route.ToPathData();
        var attrs = new Dictionary<string, string>
        {
            ["d"] = pathD,
            ["fill"] = "none",
            ["stroke"] = arrowStroke,
            ["stroke-width"] = arrowStrokeWidth,
            ["marker-end"] = $"url(#{markerId})",
            ["data-element-id"] = arrowId
        };
        if (!string.IsNullOrWhiteSpace(strokeDashArray))
        {
            attrs["stroke-dasharray"] = strokeDashArray;
        }

        var arrow = new SvgPath
        {
            Id = arrowId,
            Attributes = attrs
        };

        return (defs, arrow);
    }
}
