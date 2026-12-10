using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Canvas.NewDocument;

public sealed record NewDocumentCommand(double Width, double Height) : IRequest<Unit>;
