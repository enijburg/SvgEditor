using System.Globalization;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Canvas.NewDocument;

public sealed class NewDocumentHandler(EditorState state) : IRequestHandler<NewDocumentCommand, Unit>
{
    public Task<Unit> Handle(NewDocumentCommand request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!double.IsFinite(request.Width) || !double.IsFinite(request.Height) ||
            request.Width < 1 || request.Height < 1 || request.Width > 100_000 || request.Height > 100_000)
            throw new ArgumentException("Canvas dimensions must be between 1 and 100000 user units.");

        state.LoadDocument(new SvgDocument
        {
            Width = request.Width,
            Height = request.Height,
            ViewBox = string.Create(CultureInfo.InvariantCulture, $"0 0 {request.Width:R} {request.Height:R}")
        });
        return Task.FromResult(Unit.Value);
    }
}
