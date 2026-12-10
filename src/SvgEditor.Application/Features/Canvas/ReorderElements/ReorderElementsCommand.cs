using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Canvas.ReorderElements;

public enum StackDirection { Forward, Backward, Front, Back }

public sealed record ReorderElementsCommand(IReadOnlyCollection<string> ElementIds, StackDirection Direction) : IRequest<Unit>;
