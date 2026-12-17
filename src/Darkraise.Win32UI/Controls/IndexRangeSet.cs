namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A set of item indices kept as sorted, disjoint, non-adjacent ranges, so selecting every item of a list of any
/// length costs one range.
/// </summary>
internal sealed class IndexRangeSet
{
    private readonly List<(int First, int Last)> _ranges = [];

    public int Count { get; private set; }

    public IReadOnlyList<(int First, int Last)> Ranges => _ranges;

    public IEnumerable<int> Indices
    {
        get
        {
            foreach (var (first, last) in _ranges)
            {
                for (int index = first; index <= last; index++)
                    yield return index;
            }
        }
    }

    public bool Contains(int index)
    {
        int at = FirstRangeEndingAtOrAfter(index);
        return at < _ranges.Count && _ranges[at].First <= index;
    }

    public void Clear()
    {
        _ranges.Clear();
        Count = 0;
    }

    public void Add(int index) => AddRange(index, index);

    public void AddRange(int first, int last)
    {
        if (first > last)
            (first, last) = (last, first);

        // Every range from the first one that reaches first - 1 up to the last one that starts by last + 1 overlaps or
        // touches the new range, and they merge into one.
        int from = FirstRangeEndingAtOrAfter(first - 1);
        int to = from;
        while (to < _ranges.Count && _ranges[to].First <= (long)last + 1)
        {
            first = Math.Min(first, _ranges[to].First);
            last = Math.Max(last, _ranges[to].Last);
            Count -= _ranges[to].Last - _ranges[to].First + 1;
            to++;
        }

        _ranges.RemoveRange(from, to - from);
        _ranges.Insert(from, (first, last));
        Count += last - first + 1;
    }

    public bool Remove(int index)
    {
        int at = FirstRangeEndingAtOrAfter(index);
        if (at >= _ranges.Count || _ranges[at].First > index)
            return false;

        var (first, last) = _ranges[at];
        if (first == last)
        {
            _ranges.RemoveAt(at);
        }
        else if (index == first)
        {
            _ranges[at] = (first + 1, last);
        }
        else if (index == last)
        {
            _ranges[at] = (first, last - 1);
        }
        else
        {
            _ranges[at] = (first, index - 1);
            _ranges.Insert(at + 1, (index + 1, last));
        }

        Count--;
        return true;
    }

    /// <summary>Drops every index at or past <paramref name="count"/>.</summary>
    public void ClampTo(int count)
    {
        while (_ranges.Count > 0)
        {
            var (first, last) = _ranges[^1];
            if (last < count)
                return;

            if (first >= count)
            {
                _ranges.RemoveAt(_ranges.Count - 1);
                Count -= last - first + 1;
            }
            else
            {
                _ranges[^1] = (first, count - 1);
                Count -= last - count + 1;
            }
        }
    }

    private int FirstRangeEndingAtOrAfter(int index)
    {
        int low = 0;
        int high = _ranges.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_ranges[middle].Last < index)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }
}
