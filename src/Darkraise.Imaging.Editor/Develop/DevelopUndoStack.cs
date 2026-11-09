using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Develop;

namespace Darkraise.Imaging.Editor.Develop;

/// <summary>One step of Develop's undo: the parameters and the pending crop a finished gesture started from (spec §3.4).</summary>
public sealed record DevelopUndoEntry(DevelopParameters Parameters, DevelopCrop? Crop);

/// <summary>
/// Develop's undo and redo (D137): one entry per finished gesture, owned by the document's session so a tab switch keeps
/// it, and capped at <see cref="Capacity"/> each. Crop mode and the Alt preview are view state and never recorded.
/// </summary>
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "The name is deliberate. It is Develop's undo history, not the Stack<T>-like collection the rule "
        + "guards against: it is not enumerable, and Undo and Redo swap the caller's current value onto the opposite list."
)]
public sealed class DevelopUndoStack
{
    public const int Capacity = 100;

    private readonly LinkedList<DevelopUndoEntry> _undo = new();
    private readonly Stack<DevelopUndoEntry> _redo = new();

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>Records the value a gesture started from; any new gesture clears the redo stack.</summary>
    public void Push(DevelopUndoEntry before)
    {
        ArgumentNullException.ThrowIfNull(before);
        AddUndo(before);
        _redo.Clear();
    }

    /// <summary>The value to put back, keeping <paramref name="current"/> for redo, or null with nothing to undo.</summary>
    public DevelopUndoEntry? Undo(DevelopUndoEntry current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (_undo.Last is not { } last)
            return null;
        _undo.RemoveLast();
        _redo.Push(current);
        return last.Value;
    }

    /// <summary>The value to put back, keeping <paramref name="current"/> for undo, or null with nothing to redo.</summary>
    public DevelopUndoEntry? Redo(DevelopUndoEntry current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (!_redo.TryPop(out var next))
            return null;
        AddUndo(current);
        return next;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    private void AddUndo(DevelopUndoEntry entry)
    {
        _undo.AddLast(entry);
        if (_undo.Count > Capacity)
            _undo.RemoveFirst();
    }
}
