using SvgEditor.Core.Layers;
using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Api.Contracts;

namespace SvgEditor.Web.Features.Copilot.Services;

public sealed class EditorContextBuilder(EditorState editorState)
{
    public string CurrentVersion => editorState.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public bool IsCurrent(EditorContext context)
    {
        if (editorState.Document is null || context.DocumentId != editorState.DocumentId ||
            context.DocumentVersion != CurrentVersion)
            return false;

        var current = Build();
        return current.Canvas == context.Canvas &&
            current.Selection.SequenceEqual(context.Selection, StringComparer.Ordinal) &&
            current.Elements.SequenceEqual(context.Elements);
    }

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

        var selectedIds = editorState.SelectedElementIds.Where(id => LayerPolicy.CanEdit(doc, id)).ToList();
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
    private static string? SafePaint(string? value) =>
        CopilotCommandPolicy.IsSafeColor(value) ? value : null;
}
