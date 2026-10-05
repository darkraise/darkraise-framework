namespace Darkraise.Imaging.Tiles;

public enum TileRefKind : byte
{
    InlineUniform = 0,
    Buffer = 1,
    InternedUniform = 2,
}

public readonly struct TileRef : IEquatable<TileRef>
{
    private const int TagShift = 62;
    private const ulong PayloadMask = (1ul << TagShift) - 1;
    private readonly ulong _bits;

    private TileRef(ulong bits) => _bits = bits;

    public TileRefKind Kind => (TileRefKind)(_bits >> TagShift);
    public ulong Payload => _bits & PayloadMask;
    public bool IsUniform => Kind != TileRefKind.Buffer;
    public int BufferHandle =>
        Kind == TileRefKind.Buffer
            ? (int)Payload
            : throw new InvalidOperationException("Not a buffer ref.");

    public static readonly TileRef Transparent;

    public static TileRef InlineUniform(ulong pixelValue)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pixelValue, PayloadMask);
        return new TileRef(pixelValue);
    }

    public static TileRef InternedUniform(int tableIndex) =>
        new(((ulong)TileRefKind.InternedUniform << TagShift) | (uint)tableIndex);

    public static TileRef Buffer(int handle) =>
        new(((ulong)TileRefKind.Buffer << TagShift) | (uint)handle);

    public ulong ResolveUniform(UniformValueTable interns) =>
        Kind switch
        {
            TileRefKind.InlineUniform => Payload,
            TileRefKind.InternedUniform => interns.Get((int)Payload),
            _ => throw new InvalidOperationException("Buffer refs carry no uniform value."),
        };

    public bool Equals(TileRef other) => _bits == other._bits;

    public override bool Equals(object? obj) => obj is TileRef r && Equals(r);

    public override int GetHashCode() => _bits.GetHashCode();

    public static bool operator ==(TileRef a, TileRef b) => a.Equals(b);

    public static bool operator !=(TileRef a, TileRef b) => !a.Equals(b);
}
