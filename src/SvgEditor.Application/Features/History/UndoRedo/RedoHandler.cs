using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.History.Models;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.History.UndoRedo;

public sealed class RedoHandler(EditorState editorState, HistoryStack historyStack) : IRequestHandler<RedoCommand, Unit>
{
    public Task<Unit> Handle(RedoCommand request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        editorState.RestoreHistory(historyStack, redo: true);
        return Task.FromResult(Unit.Value);
    }
}
