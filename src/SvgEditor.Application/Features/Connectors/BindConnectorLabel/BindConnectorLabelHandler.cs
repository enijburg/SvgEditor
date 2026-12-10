using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Connectors.BindConnectorLabel;

public sealed class BindConnectorLabelHandler(EditorState editorState) : IRequestHandler<BindConnectorLabelCommand, Unit>
{
    public Task<Unit> Handle(BindConnectorLabelCommand request, CancellationToken cancellationToken = default)
    {
        editorState.Commit("Bind connector label", document => ConnectorEdits.BindLabel(document,
            request.TextId, request.Binding), cancellationToken: cancellationToken);
        return Task.FromResult(Unit.Value);
    }
}
