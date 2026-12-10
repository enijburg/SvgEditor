using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Styling.UpdateStyle;

public sealed class UpdateFillColorHandler(EditorState editorState) : IRequestHandler<UpdateFillColorCommand, Unit>
{
    public Task<Unit> Handle(UpdateFillColorCommand request, CancellationToken cancellationToken = default)
    {
        editorState.Commit("Change color", document => DocumentStyleEdits.SetForeground(document, request.ElementIds, request.Color),
            cancellationToken: cancellationToken);
        return Task.FromResult(Unit.Value);
    }
}
