using System.Collections.Immutable;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>
/// Which slices are selected. View state, not document state: changing it writes no history. One instance per
/// workspace, shared by the canvas overlay, the Slice tool and the Slices panel.
/// </summary>
public sealed class SliceSelectionState
{
    /// <summary>The selected ids; empty by default.</summary>
    public ImmutableHashSet<SliceId> Selected { get; private set; } = [];

    /// <summary>Raised once per change of <see cref="Selected"/>, on the thread that changed it.</summary>
    public event Action? Changed;

    /// <summary>Replaces the selection with <paramref name="ids"/>; returns whether it changed.</summary>
    public bool Set(IEnumerable<SliceId> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var next = ids.ToImmutableHashSet();
        if (next.SetEquals(Selected))
            return false;
        Selected = next;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Empties the selection; returns whether it changed.</summary>
    public bool Clear() => Set([]);

    /// <summary>Drops the ids <paramref name="slices"/> no longer holds; returns whether the selection changed.</summary>
    public bool Prune(ImmutableArray<Slice> slices)
    {
        if (Selected.IsEmpty)
            return false;
        var present = slices.IsDefault ? [] : slices.Select(s => s.Id).ToHashSet();
        return Set(Selected.Where(present.Contains));
    }
}
