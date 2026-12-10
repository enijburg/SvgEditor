using System.Globalization;
using SvgEditor.Api.Contracts;
using SvgEditor.Core.Connectors;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Styling.UpdatePresentation;

public sealed class UpdatePresentationHandler(EditorState state) : IRequestHandler<UpdatePresentationCommand, Unit>
{
    public Task<Unit> Handle(UpdatePresentationCommand request, CancellationToken cancellationToken = default)
    {
        var (attribute, value, textOnly) = Validate(request.Property, request.Value);
        state.Commit("Change " + request.Property, doc =>
        {
            var elements = request.ElementIds.Distinct(StringComparer.Ordinal)
                .Select(id => DocumentEdits.RequireElement(doc, id)).ToArray();
            foreach (var element in elements)
            {
                if (element is SvgUnknown or SvgComment || textOnly && element is not SvgText)
                    throw new InvalidOperationException("The selected element does not support this property.");
                if (request.Property == PresentationProperty.TextAnchor && ConnectorMetadata.IsManagedLabel(element))
                    throw new InvalidOperationException("Managed connector labels use the connector's text anchor.");
                if (attribute is not null)
                    DocumentStyleEdits.RequirePresentationAttribute(element, attribute);
            }

            if (request.Property == PresentationProperty.StrokeColor)
                return DocumentStyleEdits.SetStrokeColor(doc, request.ElementIds, value);

            foreach (var element in elements)
            {
                if (request.Property == PresentationProperty.TextContent)
                    doc = doc.ReplaceElement(new SvgText
                    {
                        Id = element.Id, Attributes = new Dictionary<string, string>(element.Attributes),
                        Content = value
                    });
                else
                    element.Attributes[attribute!] = value;
            }
            return doc;
        }, cancellationToken: cancellationToken);
        return Task.FromResult(Unit.Value);
    }

    private static (string? Attribute, string Value, bool TextOnly) Validate(PresentationProperty property, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return property switch
        {
            PresentationProperty.StrokeColor when CopilotCommandPolicy.IsSafeColor(value) => ("stroke", value, false),
            PresentationProperty.StrokeWidth => ("stroke-width", Number(value, 0, 1000), false),
            PresentationProperty.Opacity => ("opacity", Number(value, 0, 1), false),
            PresentationProperty.FillOpacity => ("fill-opacity", Number(value, 0, 1), false),
            PresentationProperty.StrokeOpacity => ("stroke-opacity", Number(value, 0, 1), false),
            PresentationProperty.FontSize => ("font-size", Number(value, 1, 1000), true),
            PresentationProperty.FontFamily when value is "sans-serif" or "serif" or "monospace" or
                "Arial" or "Verdana" or "Georgia" or "Courier New" => ("font-family", value, true),
            PresentationProperty.FontWeight when value is "normal" or "bold" => ("font-weight", value, true),
            PresentationProperty.TextAnchor when value is "start" or "middle" or "end" => ("text-anchor", value, true),
            PresentationProperty.TextContent => (null, EditableText.Validate(value), true),
            _ => throw new ArgumentException("Unsupported presentation property or value.")
        };
    }

    private static string Number(string value, double minimum, double maximum)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
            !double.IsFinite(number) || number < minimum || number > maximum)
            throw new ArgumentException("Presentation value is outside the permitted numeric range.");
        return number.ToString("R", CultureInfo.InvariantCulture);
    }
}
