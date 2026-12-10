using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Connectors.DetachConnectorLabel;

public sealed class DetachConnectorLabelHandler(EditorState editorState) : IRequestHandler<DetachConnectorLabelCommand, Unit>
{
    public Task<Unit> Handle(DetachConnectorLabelCommand request, CancellationToken cancellationToken = default)
    {
        editorState.Commit("Detach connector label", document => ConnectorEdits.DetachLabel(document,
            request.TextId), cancellationToken: cancellationToken);
        return Task.FromResult(Unit.Value);
    }
}
