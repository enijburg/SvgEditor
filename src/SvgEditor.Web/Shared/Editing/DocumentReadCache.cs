using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Web.Shared.Editing;

/// <summary>
/// Component-local projection of the editor document. The cache owns only detached
/// snapshots; it never exposes or modifies the session's committed graph.
/// </summary>
internal sealed class DocumentReadCache
{
    private EditorState? _session;
    private long _revision;
    private SvgDocument? _document;

    public SvgDocument? Get(EditorState session)
    {
        if (!ReferenceEquals(_session, session) || _revision != session.Revision)
        {
            _document = session.Document;
            _revision = session.Revision;
            _session = session;
        }

        return _document;
    }
}
