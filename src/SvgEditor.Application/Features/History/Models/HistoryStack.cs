using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Web.Features.History.Models;

internal sealed class HistoryStack
{
    public const int DefaultCapacity = 100;
    private readonly LinkedList<HistoryEntry> _undo = new();
    private readonly LinkedList<HistoryEntry> _redo = new();

    public HistoryStack(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
    }

    public int Capacity { get; }
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;
    public bool CanUndo => UndoCount > 0;
    public bool CanRedo => RedoCount > 0;

    public void Push(HistoryEntry entry)
    {
        Add(_undo, new HistoryEntry(entry.Description, entry.Snapshot.DeepClone()));
        _redo.Clear();
    }

    public SvgDocument? Undo(SvgDocument current) => Transfer(current, _undo, _redo);

    public SvgDocument? Redo(SvgDocument current) => Transfer(current, _redo, _undo);

    private SvgDocument? Transfer(SvgDocument current, LinkedList<HistoryEntry> source, LinkedList<HistoryEntry> destination)
    {
        if (source.Last is not { } last)
            return null;

        var entry = last.Value;
        Add(destination, new HistoryEntry(entry.Description, current.DeepClone()));
        source.RemoveLast();
        return entry.Snapshot;
    }

    private void Add(LinkedList<HistoryEntry> entries, HistoryEntry entry)
    {
        entries.AddLast(entry);
        if (entries.Count > Capacity)
            entries.RemoveFirst();
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
