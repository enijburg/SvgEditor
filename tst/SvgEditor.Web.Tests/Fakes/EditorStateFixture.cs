using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Web.Tests;

/// <summary>Builds test sessions through the same load and selection transitions as the editor.</summary>
internal static class EditorStateFixture
{
    internal static EditorState Create(SvgDocument? document = null,
        IEnumerable<string>? selectedIds = null, string? primary = null)
    {
        var state = new EditorState();
        if (document is not null)
            state.LoadDocument(document);
        if (selectedIds is not null)
            state.SetSelection(selectedIds, primary);
        return state;
    }
}
