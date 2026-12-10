using SvgEditor.Core.Geometry;
using SvgEditor.Core.Layers;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Canvas.ReorderElements;

public sealed class ReorderElementsHandler(EditorState state) : IRequestHandler<ReorderElementsCommand, Unit>
{
    public Task<Unit> Handle(ReorderElementsCommand request, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(request.Direction))
            throw new ArgumentException("Unknown stacking direction.");
        state.Commit("Reorder selection", doc =>
        {
            var ids = SvgGeometry.TopLevelSelection(doc, request.ElementIds).ToHashSet(StringComparer.Ordinal);
            foreach (var id in request.ElementIds)
            {
                var element = DocumentEdits.RequireElement(doc, id);
                if (!LayerPolicy.IsOrderable(element))
                    throw new InvalidOperationException("Opaque SVG content cannot be reordered.");
            }
            Reorder(doc.Elements, ids, request.Direction);
            return doc;
        }, cancellationToken: cancellationToken);
        return Task.FromResult(Unit.Value);
    }

    private static void Reorder(List<SvgElement> siblings, HashSet<string> ids, StackDirection direction)
    {
        foreach (var group in siblings.OfType<SvgGroup>())
            if (!ids.Contains(group.Id) && !LayerPolicy.IsProtected(group))
                Reorder(group.Children, ids, direction);

        // Opaque nodes/comments and protected layers are barriers. Reorder only
        // inside contiguous editable sibling runs, preserving their source.
        for (var start = 0; start < siblings.Count;)
        {
            if (IsBarrier(siblings[start]))
            {
                start++;
                continue;
            }
            var end = start + 1;
            while (end < siblings.Count && !IsBarrier(siblings[end]))
                end++;
            var run = siblings.GetRange(start, end - start);
            switch (direction)
            {
                case StackDirection.Front:
                    run = run.OrderBy(e => ids.Contains(e.Id)).ToList();
                    break;
                case StackDirection.Back:
                    run = run.OrderByDescending(e => ids.Contains(e.Id)).ToList();
                    break;
                case StackDirection.Forward:
                    for (var i = run.Count - 2; i >= 0; i--)
                        if (ids.Contains(run[i].Id) && !ids.Contains(run[i + 1].Id))
                            (run[i], run[i + 1]) = (run[i + 1], run[i]);
                    break;
                case StackDirection.Backward:
                    for (var i = 1; i < run.Count; i++)
                        if (ids.Contains(run[i].Id) && !ids.Contains(run[i - 1].Id))
                            (run[i], run[i - 1]) = (run[i - 1], run[i]);
                    break;
            }
            for (var i = 0; i < run.Count; i++)
                siblings[start + i] = run[i];
            start = end;
        }
    }

    private static bool IsBarrier(SvgElement element) =>
        !LayerPolicy.IsOrderable(element) || LayerPolicy.ContainsProtected(element);
}
