using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Canvas.SelectElement;

public sealed class SelectElementHandler(EditorState editorState) : IRequestHandler<SelectElementCommand, Unit>
{
    public Task<Unit> Handle(SelectElementCommand request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.ElementId is null || !editorState.CanSelect(request.ElementId))
        {
            editorState.SetSelection([]);
        }
        else if (request.CtrlKey)
        {
            var ids = new HashSet<string>(editorState.SelectedElementIds, StringComparer.Ordinal);
            var added = ids.Add(request.ElementId);
            if (!added)
                ids.Remove(request.ElementId);

            editorState.SetSelection(ids, added ? request.ElementId : ids.FirstOrDefault());
        }
        else if (editorState.SelectedElementIds.Contains(request.ElementId))
        {
            // Keep multiselection to enable dragging; change only the primary element.
            editorState.SetSelection(editorState.SelectedElementIds, request.ElementId);
        }
        else
        {
            editorState.SetSelection([request.ElementId], request.ElementId);
        }

        return Task.FromResult(Unit.Value);
    }
}
