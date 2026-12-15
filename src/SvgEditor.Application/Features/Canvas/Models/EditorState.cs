using System.Collections.ObjectModel;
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

    private readonly HistoryStack _history = new();
    private IReadOnlySet<string> _selection = new ReadOnlySet<string>(new HashSet<string>(StringComparer.Ordinal));

    public EditorHistoryStatus History => new(_history.UndoCount, _history.RedoCount, _history.Capacity);
    public string DocumentId { get; private set; } = Guid.NewGuid().ToString();
    public long Revision { get; private set; }

    // The mutable SVG model is never exposed from the owned session. Each caller
    // receives a detached snapshot; capture it once per operation or render revision.
    public bool HasDocument => _document is not null;
    public SvgDocument? Document => _document?.DeepClone();

    public string? SelectedElementId { get; private set; }
    public IReadOnlySet<string> SelectedElementIds => _selection;

    public event Action? OnStateChanged;
    public event Action? OnDocumentChanged;

    public void LoadDocument(SvgDocument document)
    {
        EnsureNotEditing();
        ArgumentNullException.ThrowIfNull(document);
        document.ValidateIdentity();
        var snapshot = document.DeepClone();
        ConnectorGraph.Refresh(snapshot);
        _document = snapshot;
        DocumentId = Guid.NewGuid().ToString();
        Revision++;
        _history.Clear();
        ResetGesture();
        UpdateSelection([], null);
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
        EnsureNotEditing();
        if (gesture.HasValue && _gesture != gesture)
            return;
        ResetGesture();
    }

    private void ResetGesture()
    {
        _gesture = null;
        _gestureHasHistory = false;
    }

    public bool IsGestureCurrent(Guid gesture) => _gesture == gesture;

    internal bool Commit(string description, Func<SvgDocument, SvgDocument> edit,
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
            var draft = edit(original.DeepClone());
            cancellationToken.ThrowIfCancellationRequested();
            draft.ValidateIdentity();
            // The edit may retain its draft or return caller-owned collections.
            // Publish only a separately owned graph, never a reference from the edit.
            var updated = draft.DeepClone();
            ConnectorGraph.Refresh(updated, original);
            cancellationToken.ThrowIfCancellationRequested();
            if (original.ContentEquals(updated))
                return false;

            // Do not change the document, revision or history before the complete
            // operation has succeeded and the resulting identity graph is valid.
            if (!gesture.HasValue || !_gestureHasHistory)
                _history.Push(new HistoryEntry(description, original));

            if (gesture.HasValue)
                _gestureHasHistory = true;
            else
                ResetGesture();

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

    internal void RestoreHistory(bool redo)
    {
        EnsureNotEditing();
        ResetGesture();
        if (_document is null)
            return;

        var restored = redo ? _history.Redo(_document) : _history.Undo(_document);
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

    internal bool CanSelect(string id) => _document is not null && LayerPolicy.CanEdit(_document, id);

    internal void SetSelection(IEnumerable<string> ids, string? primary = null)
    {
        EnsureNotEditing();
        UpdateSelection(ids, primary);
        NotifyStateChanged();
    }

    private void UpdateSelection(IEnumerable<string> ids, string? primary)
    {
        var selection = new HashSet<string>(ids.Where(CanSelect), StringComparer.Ordinal);
        _selection = new ReadOnlySet<string>(selection);
        SelectedElementId = primary is not null && selection.Contains(primary)
            ? primary
            : selection.Count == 1 ? selection.First() : null;
    }

    private void ReconcileSelection() => UpdateSelection(_selection, SelectedElementId);

    // Selection-only changes notify the UI but do not invalidate the document revision
    // or schedule persistence. They terminate an in-progress gesture.
    internal void NotifyStateChanged()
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

/// <summary>Value-only history projection; the mutable stack is owned by EditorState.</summary>
public readonly record struct EditorHistoryStatus(int UndoCount, int RedoCount, int Capacity)
{
    public bool CanUndo => UndoCount > 0;
    public bool CanRedo => RedoCount > 0;
}
