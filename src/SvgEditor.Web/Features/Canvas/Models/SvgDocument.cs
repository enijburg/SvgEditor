using System.Text.Json;
using System.Text.Json.Serialization;

namespace SvgEditor.Web.Features.Canvas.Models;

public sealed class SvgDocument : IJsonOnDeserialized
{
    public string? ViewBox { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    public List<SvgElement> Elements { get; init; } = [];
    public Dictionary<string, string> Attributes { get; init; } = [];

    /// <summary>
    /// XML comment text nodes that appear in the document prolog, before the root &lt;svg&gt; element.
    /// These are preserved from imported SVG files and re-emitted on export.
    /// </summary>
    public IReadOnlyList<string> PrologComments { get; init; } = [];
    public IReadOnlyList<string> EpilogComments { get; init; } = [];

    public void ValidateIdentity()
    {
        if (Elements is null || Attributes is null || PrologComments is null || EpilogComments is null)
            throw new InvalidOperationException("Incomplete SVG document.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        ValidateElements(Elements, ids, 0);
    }

    private static void ValidateElements(List<SvgElement> elements, HashSet<string> ids, int depth)
    {
        if (depth > 64 || elements is null)
            throw new InvalidOperationException("Invalid SVG element nesting.");

        foreach (var element in elements)
        {
            if (element is null || string.IsNullOrWhiteSpace(element.Id) ||
                element.Attributes is null || !ids.Add(element.Id))
                throw new InvalidOperationException("SVG element identities must be present and unique.");
            if (element is SvgGroup group)
                ValidateElements(group.Children, ids, depth + 1);
        }
    }

    void IJsonOnDeserialized.OnDeserialized()
    {
        try
        {
            ValidateIdentity();
        }
        catch (InvalidOperationException exception)
        {
            throw new JsonException("Invalid stored SVG document.", exception);
        }
    }

    public SvgDocument WithElements(List<SvgElement> elements) => new()
    {
        ViewBox = ViewBox,
        Width = Width,
        Height = Height,
        Elements = elements,
        Attributes = new Dictionary<string, string>(Attributes),
        PrologComments = PrologComments.ToArray(),
        EpilogComments = EpilogComments.ToArray()
    };

    public SvgElement? FindById(string id) => FindInList(Elements, id);

    private static SvgElement? FindInList(List<SvgElement> elements, string id)
    {
        foreach (var element in elements)
        {
            if (element.Id == id) return element;
            if (element is SvgGroup group)
            {
                var found = FindInList(group.Children, id);
                if (found is not null) return found;
            }
        }
        return null;
    }

    public SvgDocument DeepClone() => WithElements(Elements.Select(element => element.DeepClone()).ToList());

    public SvgDocument RemoveElements(IReadOnlyCollection<string> ids) => WithElements(RemoveFromList(Elements, ids));

    private static List<SvgElement> RemoveFromList(List<SvgElement> elements, IReadOnlyCollection<string> ids)
    {
        var result = new List<SvgElement>(elements.Count);
        foreach (var element in elements)
        {
            if (ids.Contains(element.Id)) continue;
            if (element is SvgGroup group)
            {
                result.Add(new SvgGroup
                {
                    Id = group.Id,
                    Attributes = new Dictionary<string, string>(group.Attributes),
                    Children = RemoveFromList(group.Children, ids)
                });
            }
            else
            {
                result.Add(element);
            }
        }
        return result;
    }

    public SvgDocument ReplaceElement(SvgElement updated) => WithElements(ReplaceInList(Elements, updated));

    private static List<SvgElement> ReplaceInList(List<SvgElement> elements, SvgElement updated)
    {
        var result = new List<SvgElement>(elements.Count);
        foreach (var element in elements)
        {
            if (element.Id == updated.Id)
            {
                result.Add(updated);
            }
            else if (element is SvgGroup group)
            {
                result.Add(new SvgGroup
                {
                    Id = group.Id,
                    Attributes = new Dictionary<string, string>(group.Attributes),
                    Children = ReplaceInList(group.Children, updated)
                });
            }
            else
            {
                result.Add(element);
            }
        }
        return result;
    }
}
