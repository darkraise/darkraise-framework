namespace Darkraise.Inference.Running;

/// <summary>Hands out neighbouring rows of a state, which several texts share.</summary>
/// <param name="rows">The rows of the state.</param>
internal sealed class RowSpace(int rows)
{
    // In their order.
    private readonly List<(int First, int Count)> _taken = [];

    /// <summary>Takes the first gap that is large enough.</summary>
    /// <returns>The first row; -1 when there is no such gap.</returns>
    internal int Take(int count)
    {
        int first = 0,
            place = 0;
        for (; place < _taken.Count && _taken[place].First - first < count; place++)
            first = _taken[place].First + _taken[place].Count;
        if (count > rows - first)
            return -1;
        _taken.Insert(place, (first, count));
        return first;
    }

    /// <summary>Gives back what <see cref="Take"/> gave.</summary>
    internal void Free(int first) => _taken.RemoveAt(_taken.FindIndex(part => part.First == first));
}
