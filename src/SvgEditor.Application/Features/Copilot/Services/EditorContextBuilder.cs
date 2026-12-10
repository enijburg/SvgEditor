using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Api.Contracts;

namespace SvgEditor.Web.Features.Copilot.Services;

public sealed class EditorContextBuilder(EditorState editorState)
{
    public string CurrentVersion => editorState.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public bool IsCurrent(EditorContext context) =>
        editorState.Document is not null &&
        context.DocumentId == editorState.DocumentId &&
        context.DocumentVersion == CurrentVersion &&
        editorState.SelectedElementIds.SetEquals(context.Selection);

    public EditorContext Build()
    {
        var doc = editorState.Document;
        if (doc is null)
        {
            return new EditorContext
            {
                DocumentId = editorState.DocumentId,
                DocumentVersion = CurrentVersion,
                Canvas = new CanvasSize { Width = 0, Height = 0 },
                Selection = [],
                Elements = []
            };
        }

        var selectedIds = editorState.SelectedElementIds.ToList();
        var elements = new List<ElementSummary>();

        foreach (var id in selectedIds)
        {
            var element = doc.FindById(id);
            if (element is not null)
            {
                elements.Add(MapElement(doc, element));
            }
        }

        return new EditorContext
        {
            DocumentId = editorState.DocumentId,
            DocumentVersion = CurrentVersion,
            Canvas = new CanvasSize { Width = doc.Width, Height = doc.Height },
            Selection = selectedIds,
            Elements = elements
        };
    }

    private static ElementSummary MapElement(SvgDocument doc, SvgElement element)
    {
        var bbox = SvgGeometry.Bounds(doc, element.Id);
        return new ElementSummary
        {
            Id = element.Id,
            Type = element.Tag,
            X = bbox?.X,
            Y = bbox?.Y,
            Width = bbox?.Width,
            Height = bbox?.Height,
            Fill = SafePaint(element.Attributes.GetValueOrDefault("fill")),
            Stroke = SafePaint(element.Attributes.GetValueOrDefault("stroke"))
        };
    }
    private static string? SafePaint(string? value)
    {
        if (value is not { Length: > 0 and <= 32 })
            return null;
        if (value[0] == '#')
            return value.Length is 4 or 7 or 9 && value.AsSpan(1).ToArray().All(char.IsAsciiHexDigit) ? value : null;
        return value.ToLowerInvariant() switch
        {
            "black" or "white" or "red" or "green" or "blue" or "yellow" or "cyan" or "magenta" or
            "orange" or "purple" or "pink" or "brown" or "gray" or "grey" or "navy" or "teal" or
            "lime" or "aqua" or "maroon" or "olive" or "silver" or "fuchsia" or "transparent" or "none" => value,
            _ => null
        };
    }
}
