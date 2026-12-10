using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Canvas.RotateElements;

public sealed record RotateElementsCommand(IReadOnlyCollection<string> ElementIds, double Degrees) : IRequest<Unit>;
