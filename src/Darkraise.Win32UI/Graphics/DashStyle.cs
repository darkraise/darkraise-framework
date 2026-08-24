namespace Darkraise.Win32UI.Graphics;

/// <summary>Dash pattern (lengths in DIPs) plus an animation offset. FX-05 (marching-ants selection).</summary>
public readonly struct DashStyle : IEquatable<DashStyle>
{
    /// <summary>Value equality over the pattern and offset, so a resolved dash can be compared to <see cref="Solid"/>.</summary>
    public bool Equals(DashStyle other) =>
        Offset == other.Offset && (_pattern is null ? other._pattern is null : other._pattern is not null && _pattern.AsSpan().SequenceEqual(other._pattern));

    public override bool Equals(object? obj) => obj is DashStyle other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Offset);
        if (_pattern is not null)
            foreach (float f in _pattern)
                hash.Add(f);
        return hash.ToHashCode();
    }

    public static bool operator ==(DashStyle left, DashStyle right) => left.Equals(right);

    public static bool operator !=(DashStyle left, DashStyle right) => !left.Equals(right);

    private readonly float[]? _pattern; // null == solid

    private DashStyle(float[]? pattern, float offset)
    {
        _pattern = pattern;
        Offset = offset;
    }

    public static DashStyle Solid { get; } = new(null, 0f);

    public static DashStyle Dash(float dashLength, float gapLength, float offset = 0f) => new([dashLength, gapLength], offset);

    public static DashStyle Custom(ReadOnlyMemory<float> pattern, float offset = 0f) => new(pattern.ToArray(), offset);

    internal bool IsSolid => _pattern is null;

    internal ReadOnlySpan<float> Pattern => _pattern;

    internal float Offset { get; }

    /// <summary>FNV-1a hash over the pattern floats, offset, and cap/join — the stroke-style LRU cache key.</summary>
    internal long Key(int lineCap, int lineJoin)
    {
        unchecked
        {
            const long fnvOffset = unchecked((long)1469598103934665603UL);
            const long fnvPrime = 1099511628211L;
            long h = fnvOffset;

            void Mix(int v)
            {
                for (int i = 0; i < 4; i++)
                {
                    h ^= (byte)(v >> (i * 8));
                    h *= fnvPrime;
                }
            }

            Mix(_pattern?.Length ?? 0);
            if (_pattern is not null)
            {
                foreach (float f in _pattern)
                    Mix(BitConverter.SingleToInt32Bits(f));
            }
            Mix(BitConverter.SingleToInt32Bits(Offset));
            Mix(lineCap);
            Mix(lineJoin);
            return h;
        }
    }
}
