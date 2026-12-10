using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Canvas.DeleteElement;

public sealed class DeleteElementHandler(EditorState editorState) : IRequestHandler<DeleteElementCommand, Unit>
{
    public Task<Unit> Handle(DeleteElementCommand request, CancellationToken cancellationToken = default)
    {
        editorState.Commit("Delete elements", document => DocumentEdits.Delete(document, request.ElementIds),
            cancellationToken: cancellationToken);
        return Task.FromResult(Unit.Value);
    }
}
