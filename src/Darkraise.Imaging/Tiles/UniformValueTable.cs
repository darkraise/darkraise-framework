namespace Darkraise.Imaging.Tiles;

public sealed class UniformValueTable
{
    private readonly List<ulong> _values = new();
    private readonly Dictionary<ulong, int> _index = new();
    private readonly Lock _gate = new();

    public int Intern(ulong value)
    {
        lock (_gate)
        {
            if (_index.TryGetValue(value, out int existing))
                return existing;
            int idx = _values.Count;
            _values.Add(value);
            _index[value] = idx;
            return idx;
        }
    }

    public ulong Get(int index)
    {
        lock (_gate)
            return _values[index];
    }
}
