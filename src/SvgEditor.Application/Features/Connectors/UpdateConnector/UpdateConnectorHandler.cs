using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Connectors.UpdateConnector;

public sealed class UpdateConnectorHandler(EditorState editorState) : IRequestHandler<UpdateConnectorCommand, Unit>
{
    public Task<Unit> Handle(UpdateConnectorCommand request, CancellationToken cancellationToken = default)
    {
        editorState.Commit("Update connector", document => ConnectorEdits.Update(document,
            request.ConnectorId, request.Definition), cancellationToken: cancellationToken);
        return Task.FromResult(Unit.Value);
    }
}
