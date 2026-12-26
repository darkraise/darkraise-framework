namespace Darkraise.Graphics;

// Ranges in a fixed order, with the ranges each run of 8, 64, ... of them covers together, so that those that hold a value
// are found in that order without looking at all of them.
internal sealed class RangeTree
{
    private const int Fan = 8;

    private readonly List<(double From, double To)[]> _levels = [];

    internal RangeTree((double From, double To)[] ranges)
    {
        _levels.Add(ranges);
        while (ranges.Length > Fan)
        {
            var above = new (double From, double To)[(ranges.Length + Fan - 1) / Fan];
            for (int i = 0; i < above.Length; i++)
            {
                (double from, double to) = (double.PositiveInfinity, double.NegativeInfinity);
                foreach ((double low, double high) in ranges.AsSpan(i * Fan, Math.Min(Fan, ranges.Length - (i * Fan))))
                    (from, to) = (Math.Min(from, low), Math.Max(to, high));
                above[i] = (from, to);
            }

            _levels.Add(ranges = above);
        }
    }

    internal int Next(int index, double value) => Next(index, value, out _);

    // The first range from an index on that holds a value, both ends included, or -1; looked counts the ranges read.
    internal int Next(int index, double value, out int looked)
    {
        looked = 0;
        int level = 0;
        bool entered = false;
        while (true)
        {
            while (!entered && level < _levels.Count - 1 && index % Fan == 0)
            {
                level++;
                index /= Fan;
            }

            looked++;
            (double From, double To)[] ranges = _levels[level];
            if (index >= ranges.Length)
                return -1;
            entered = ranges[index].From <= value && ranges[index].To >= value;
            if (!entered)
            {
                index++;
            }
            else if (level == 0)
            {
                return index;
            }
            else
            {
                level--;
                index *= Fan;
            }
        }
    }
}
