using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Core.Connectors;

/// <summary>
/// Validates persistent relationships and materializes their derived SVG geometry.
/// Operates only on a detached document draft. No browser or storage dependencies.
/// </summary>
public static class ConnectorGraph
{
    /// <summary>
    /// During an edit, remove a pre-existing connector when its endpoint was deleted,
    /// and detach a pre-existing label when its connector was deleted. A newly
    /// introduced dangling relationship is invalid and must abort the transaction.
    /// On load (no previous document), all relationships must resolve.
    /// </summary>
    public static void Refresh(SvgDocument document, SvgDocument? previous = null)
    {
        var elements = Flatten(document.Elements).ToDictionary(element => element.Id, StringComparer.Ordinal);
        var connectors = elements.Values.Where(ConnectorMetadata.IsConnector).ToArray();
        var labels = elements.Values.Where(ConnectorMetadata.IsManagedLabel).ToArray();
        if (connectors.Length == 0 && labels.Length == 0)
            return;

        var roots = document.Elements.Select(element => element.Id).ToHashSet(StringComparer.Ordinal);
        var routes = new Dictionary<string, ConnectorRoute>(StringComparer.Ordinal);
        var deleted = new HashSet<string>(StringComparer.Ordinal);

        foreach (var element in connectors)
        {
            var definition = ConnectorMetadata.ReadConnector(element)!;
            if (!roots.Contains(element.Id))
                throw new InvalidOperationException("Managed connectors must be top-level SVG paths.");

            if (!elements.TryGetValue(definition.SourceElementId, out var source) ||
                !elements.TryGetValue(definition.TargetElementId, out var target))
            {
                if (previous is not null && previous.FindById(element.Id) is { } old &&
                    ConnectorMetadata.ReadConnector(old) == definition &&
                    previous.FindById(definition.SourceElementId) is not null &&
                    previous.FindById(definition.TargetElementId) is not null)
                {
                    deleted.Add(element.Id);
                    continue;
                }

                throw new InvalidOperationException("Connector endpoint does not exist.");
            }

            ValidateEndpoint(source);
            ValidateEndpoint(target);
            var sourceBounds = SvgGeometry.Bounds(document, source.Id) ??
                throw new InvalidOperationException("Source has no editable bounds.");
            var targetBounds = SvgGeometry.Bounds(document, target.Id) ??
                throw new InvalidOperationException("Target has no editable bounds.");
            var route = ConnectorRouter.Route(sourceBounds, targetBounds,
                definition.SourceAnchor, definition.TargetAnchor, definition.Routing);
            routes.Add(element.Id, route);
        }

        // All connector definitions have been resolved before writing any route.
        foreach (var (id, route) in routes)
        {
            var path = (SvgPath)elements[id];
            path.Attributes["d"] = route.ToPathData();
            path.Attributes.Remove("transform");
        }

        document.Elements.RemoveAll(element => deleted.Contains(element.Id));

        foreach (var element in labels)
        {
            var binding = ConnectorMetadata.ReadLabel(element)!;
            var text = (SvgText)element;
            if (!routes.TryGetValue(binding.ConnectorId, out var route))
            {
                var connectorWasRemoved = deleted.Contains(binding.ConnectorId) ||
                    !elements.ContainsKey(binding.ConnectorId);

                if (connectorWasRemoved && previous is not null && previous.FindById(text.Id) is { } old &&
                    ConnectorMetadata.ReadLabel(old) == binding &&
                    previous.FindById(binding.ConnectorId) is { } previousConnector &&
                    ConnectorMetadata.IsConnector(previousConnector))
                {
                    ConnectorMetadata.DetachLabel(text);
                    continue;
                }

                throw new InvalidOperationException("Connector label refers to an unavailable connector.");
            }

            PositionLabel(document, text, route.LabelPose(binding.Position, binding.Offset));
        }
    }

    private static void ValidateEndpoint(SvgElement element)
    {
        // Derived geometry must not participate in calculating its own route.
        // Groups are valid endpoints only when they contain no derived geometry.
        if (ConnectorMetadata.IsDerived(element) ||
            element is SvgGroup group && Flatten(group.Children).Any(ConnectorMetadata.IsDerived))
            throw new InvalidOperationException("Connector endpoints cannot depend on managed connectors or labels.");
    }

    private static void PositionLabel(SvgDocument document, SvgText text, ConnectorLabelPose pose)
    {
        if (!SvgGeometry.TryParentTransform(document, text.Id, out var parent) ||
            !parent.TryInverse(out var inverse))
            throw new InvalidOperationException("Connector label has an invalid or singular parent transform.");

        var local = inverse.Apply(pose.Position);
        if (!local.IsFinite)
            throw new InvalidOperationException("Connector label position exceeds the numeric range.");

        text.Attributes["x"] = ConnectorMetadata.Format(local.X);
        text.Attributes["y"] = ConnectorMetadata.Format(local.Y);
        text.Attributes["text-anchor"] = "middle";
        text.Attributes.Remove("path");

        // Cancel the parent's linear transform for managed text, so its baseline
        // follows the route tangent in document coordinates and stays upright.
        text.Attributes["transform"] = parent == SvgMatrix.Identity
            ? $"rotate({ConnectorMetadata.Format(pose.AngleDegrees)},{ConnectorMetadata.Format(local.X)},{ConnectorMetadata.Format(local.Y)})"
            : (inverse * SvgMatrix.Translation(pose.Position.X, pose.Position.Y) *
               SvgMatrix.Rotation(pose.AngleDegrees) * SvgMatrix.Translation(-local.X, -local.Y)).ToSvgString();
    }

    private static IEnumerable<SvgElement> Flatten(List<SvgElement> elements)
    {
        foreach (var element in elements)
        {
            yield return element;
            if (element is SvgGroup group)
            {
                foreach (var child in Flatten(group.Children))
                    yield return child;
            }
        }
    }
}
