namespace Darkraise.Ocr.Recognition;

/// <summary>
/// Items with a score, of which the worst is found fast. The order of the others decides between equal ones, so it is that of
/// <c>GenericHeap</c> of Tesseract 5.5.0.
/// </summary>
internal sealed class BestList<T>
{
    private readonly List<(double Score, T Item)> _heap = [];

    internal int Count => _heap.Count;

    internal double WorstScore => _heap[0].Score;

    internal T this[int index] => _heap[index].Item;

    internal void Clear() => _heap.Clear();

    internal void Add(double score, T item)
    {
        _heap.Add(default);
        MoveUp(_heap.Count - 1, (score, item));
    }

    internal T RemoveWorst()
    {
        T worst = _heap[0].Item;
        (double, T) last = _heap[^1];
        _heap.RemoveAt(_heap.Count - 1);
        if (_heap.Count > 0)
            _heap[MoveDown(0, last)] = last;
        return worst;
    }

    internal void Replace(int index, double score, T item)
    {
        index = MoveDown(index, (score, item));
        MoveUp(index, (score, item));
    }

    private void MoveUp(int index, (double Score, T Item) entry)
    {
        while (index > 0 && entry.Score < _heap[(index - 1) / 2].Score)
        {
            _heap[index] = _heap[(index - 1) / 2];
            index = (index - 1) / 2;
        }

        _heap[index] = entry;
    }

    private int MoveDown(int index, (double Score, T Item) entry)
    {
        for (int child; (child = 2 * index + 1) < _heap.Count; index = child)
        {
            if (child + 1 < _heap.Count && _heap[child + 1].Score < _heap[child].Score)
                child++;
            if (_heap[child].Score >= entry.Score)
                break;
            _heap[index] = _heap[child];
        }

        return index;
    }
}
