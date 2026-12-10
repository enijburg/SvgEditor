using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Connectors.CreateConnector;

public sealed class CreateConnectorHandler(EditorState editorState) : IRequestHandler<CreateConnectorCommand, string>
{
    public Task<string> Handle(CreateConnectorCommand request, CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid().ToString();
        editorState.Commit("Create connector", document => ConnectorEdits.Create(document, id,
            request.Definition, request.Stroke, request.StrokeWidth, request.StrokeDashArray),
            cancellationToken: cancellationToken);
        return Task.FromResult(id);
    }
}
