using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.History.Models;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.History.UndoRedo;

public sealed class UndoHandler(EditorState editorState, HistoryStack historyStack) : IRequestHandler<UndoCommand, Unit>
{
    public Task<Unit> Handle(UndoCommand request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        editorState.RestoreHistory(historyStack, redo: false);
        return Task.FromResult(Unit.Value);
    }
}
