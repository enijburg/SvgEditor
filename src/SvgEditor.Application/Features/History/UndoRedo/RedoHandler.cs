using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.History.UndoRedo;

public sealed class RedoHandler(EditorState editorState) : IRequestHandler<RedoCommand, Unit>
{
    public Task<Unit> Handle(RedoCommand request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        editorState.RestoreHistory(redo: true);
        return Task.FromResult(Unit.Value);
    }
}
