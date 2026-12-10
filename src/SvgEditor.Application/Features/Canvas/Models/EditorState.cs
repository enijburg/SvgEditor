using SvgEditor.Core.Layers;
using SvgEditor.Core.Connectors;
using SvgEditor.Web.Features.History.Models;

namespace SvgEditor.Web.Features.Canvas.Models;

/// <summary>
/// Single-dispatcher editing session. All application mutations use a detached draft and
/// a synchronous commit boundary; no external I/O or awaits are allowed inside an edit.
/// </summary>
public sealed class EditorState
{
    private SvgDocument? _document;
    private Guid? _gesture;
    private bool _gestureHasHistory;
    private bool _editing;

    public HistoryStack History { get; } = new();
    public string DocumentId { get; private set; } = Guid.NewGuid().ToString();
    public long Revision { get; private set; }

    // Retained for initial state construction. Replacing the document is a load,
    // not an ordinary editing operation. Live callers use LoadDocument.
    public SvgDocument? Document
    {
        get => _document;
        set => Load(value, notify: false);
    }

    public string? SelectedElementId { get; set; }
    public HashSet<string> SelectedElementIds { get; set; } = [];

    public event Action? OnStateChanged;
    public event Action? OnDocumentChanged;

    public void LoadDocument(SvgDocument document) => Load(document, notify: true);

    private void Load(SvgDocument? document, bool notify)
    {
        EnsureNotEditing();
        document?.ValidateIdentity();
        var snapshot = document?.DeepClone();
        if (snapshot is not null)
            ConnectorGraph.Refresh(snapshot);
        _document = snapshot;
        DocumentId = Guid.NewGuid().ToString();
        Revision++;
        History.Clear();
        EndGesture();
        SelectedElementIds.Clear();
        SelectedElementId = null;
        if (notify)
            PublishDocumentChange();
    }

    public Guid BeginGesture()
    {
        EnsureNotEditing();
        if (_document is null)
            throw new InvalidOperationException("No document loaded.");
        _gesture = Guid.NewGuid();
        _gestureHasHistory = false;
        return _gesture.Value;
    }

    public void EndGesture(Guid? gesture = null)
    {
        if (gesture.HasValue && _gesture != gesture)
            return;
        _gesture = null;
        _gestureHasHistory = false;
    }

    public bool IsGestureCurrent(Guid gesture) => _gesture == gesture;

    public bool Commit(string description, Func<SvgDocument, SvgDocument> edit,
        Guid? gesture = null, CancellationToken cancellationToken = default)
    {
        EnsureNotEditing();
        cancellationToken.ThrowIfCancellationRequested();
        var original = _document ?? throw new InvalidOperationException("No document loaded.");

        if (gesture.HasValue && _gesture != gesture)
            return false;

        _editing = true;
        try
        {
            var updated = edit(original.DeepClone());
            cancellationToken.ThrowIfCancellationRequested();
            updated.ValidateIdentity();
            ConnectorGraph.Refresh(updated, original);
            cancellationToken.ThrowIfCancellationRequested();
            if (original.ContentEquals(updated))
                return false;

            // Do not change the document, revision or history before the complete
            // operation has succeeded and the resulting identity graph is valid.
            if (!gesture.HasValue || !_gestureHasHistory)
                History.Push(new HistoryEntry(description, original));

            if (gesture.HasValue)
                _gestureHasHistory = true;
            else
                EndGesture();

            _document = updated;
            Revision++;
            ReconcileSelection();
        }
        finally
        {
            _editing = false;
        }

        PublishDocumentChange();
        return true;
    }

    // The explicit stack parameter retains compatibility with the existing history
    // handlers. Production composition supplies the session's own History instance.
    public void RestoreHistory(HistoryStack history, bool redo)
    {
        EnsureNotEditing();
        EndGesture();
        if (_document is null)
            return;

        var restored = redo ? history.Redo(_document) : history.Undo(_document);
        if (restored is null)
            return;

        _document = restored;
        Revision++;
        ReconcileSelection();
        PublishDocumentChange();
    }

    private void EnsureNotEditing()
    {
        if (_editing)
            throw new InvalidOperationException("Nested document transactions are not supported.");
    }

    private void ReconcileSelection()
    {
        SelectedElementIds.RemoveWhere(id => _document is null || !LayerPolicy.CanEdit(_document, id));
        if (SelectedElementId is not null && !SelectedElementIds.Contains(SelectedElementId))
            SelectedElementId = null;
        if (SelectedElementId is null && SelectedElementIds.Count == 1)
            SelectedElementId = SelectedElementIds.First();
    }

    // Selection-only changes notify the UI but do not invalidate the document revision
    // or schedule persistence. They terminate an in-progress gesture.
    public void NotifyStateChanged()
    {
        EnsureNotEditing();
        EndGesture();
        OnStateChanged?.Invoke();
    }

    private void PublishDocumentChange()
    {
        OnDocumentChanged?.Invoke();
        OnStateChanged?.Invoke();
    }
}
