using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Styling.UpdatePresentation;

public enum PresentationProperty
{
    StrokeColor, StrokeWidth, Opacity, FillOpacity, StrokeOpacity,
    FontSize, FontFamily, FontWeight, TextAnchor, TextContent
}

public sealed record UpdatePresentationCommand(IReadOnlyCollection<string> ElementIds,
    PresentationProperty Property, string Value) : IRequest<Unit>;
