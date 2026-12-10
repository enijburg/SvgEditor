using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Canvas.UpdateElement;

public sealed class UpdateElementHandler(EditorState editorState) : IRequestHandler<UpdateElementCommand, Unit>
{
    public Task<Unit> Handle(UpdateElementCommand request, CancellationToken cancellationToken = default)
    {
        editorState.Commit("Move element",
            document => DocumentEdits.Move(document, [request.ElementId], request.Dx, request.Dy, requireAll: true),
            request.Gesture, cancellationToken);
        return Task.FromResult(Unit.Value);
    }
}

public sealed class UpdateMultipleElementsHandler(EditorState editorState) : IRequestHandler<UpdateMultipleElementsCommand, Unit>
{
    public Task<Unit> Handle(UpdateMultipleElementsCommand request, CancellationToken cancellationToken = default)
    {
        editorState.Commit("Move selection",
            document => DocumentEdits.Move(document, request.ElementIds, request.Dx, request.Dy),
            request.Gesture, cancellationToken);
        return Task.FromResult(Unit.Value);
    }
}
