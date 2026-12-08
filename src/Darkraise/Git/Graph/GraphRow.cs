namespace Darkraise.Git.Graph;

public enum GraphEdgeKind
{
    PassThrough,
    Incoming,
    Outgoing,
}

// Eight bytes: the lanes as 16-bit values, the kind in the top two bits of the color word.
public readonly record struct GraphEdge
{
    private const int MaxColor = (1 << ColorBits) - 1;
    private const int ColorBits = 30;

    private readonly ushort _fromLane;
    private readonly ushort _toLane;
    private readonly int _kindAndColor;

    public GraphEdge(GraphEdgeKind Kind, int FromLane, int ToLane, int Color)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(FromLane);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(FromLane, ushort.MaxValue);
        ArgumentOutOfRangeException.ThrowIfNegative(ToLane);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ToLane, ushort.MaxValue);
        ArgumentOutOfRangeException.ThrowIfNegative(Color);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Color, MaxColor);

        _fromLane = (ushort)FromLane;
        _toLane = (ushort)ToLane;
        _kindAndColor = ((int)Kind << ColorBits) | Color;
    }

    public GraphEdgeKind Kind => (GraphEdgeKind)((uint)_kindAndColor >> ColorBits);

    public int FromLane => _fromLane;

    public int ToLane => _toLane;

    public int Color => _kindAndColor & MaxColor;

    public void Deconstruct(out GraphEdgeKind Kind, out int FromLane, out int ToLane, out int Color)
    {
        Kind = this.Kind;
        FromLane = this.FromLane;
        ToLane = this.ToLane;
        Color = this.Color;
    }
}

// A builder row keeps its edges in its block, so the row holds one reference: the block, or a hand-built row's list.
public sealed record GraphRow(int Lane, int Color, IReadOnlyList<GraphEdge> Edges, int LaneCount)
{
    private readonly object _storage = Edges;
    private readonly ushort _lane = Narrow(Lane);
    private readonly byte _blockIndex;

    internal GraphRow(int lane, int color, GraphBlock block, int blockIndex, int laneCount)
        : this(lane, color, [], laneCount)
    {
        _storage = block;
        _blockIndex = (byte)blockIndex;
    }

    public int Lane
    {
        get => _lane;
        init => _lane = Narrow(value);
    }

    public IReadOnlyList<GraphEdge> Edges
    {
        get => _storage is GraphBlock block ? block.Edges(_blockIndex) : (IReadOnlyList<GraphEdge>)_storage;
        init
        {
            _storage = value;
            _blockIndex = 0;
        }
    }

    public GraphBlock? Block => _storage as GraphBlock;

    public int BlockIndex => _blockIndex;

    public void GetPassThrough(List<GraphLane> lanes)
    {
        ArgumentNullException.ThrowIfNull(lanes);

        if (_storage is GraphBlock block)
            block.GetPassThrough(_blockIndex, lanes);
        else
            lanes.Clear();
    }

    private static ushort Narrow(int lane)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lane, nameof(Lane));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(lane, ushort.MaxValue, nameof(Lane));
        return (ushort)lane;
    }
}
