namespace Darkraise.Git.Graph;

public enum GraphEdgeKind
{
    PassThrough,
    Incoming,
    Outgoing,
}

/// <summary>
/// Eight bytes: the lanes as 16-bit values, the kind in the top two bits of the color word.
/// </summary>
public readonly record struct GraphEdge
{
    private const int MaxColor = (1 << ColorBits) - 1;
    private const int ColorBits = 30;

    private readonly ushort _fromLane;
    private readonly ushort _toLane;
    private readonly int _kindAndColor;

    /// <summary>Creates an edge; each lane must fit 16 bits and the color 30 bits.</summary>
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

    /// <summary>The kind of the edge.</summary>
    public GraphEdgeKind Kind => (GraphEdgeKind)((uint)_kindAndColor >> ColorBits);

    /// <summary>The lane the edge starts from.</summary>
    public int FromLane => _fromLane;

    /// <summary>The lane the edge ends in.</summary>
    public int ToLane => _toLane;

    /// <summary>The color the edge is drawn in.</summary>
    public int Color => _kindAndColor & MaxColor;

    /// <summary>Deconstructs the edge into its kind, lanes and color.</summary>
    public void Deconstruct(out GraphEdgeKind Kind, out int FromLane, out int ToLane, out int Color)
    {
        Kind = this.Kind;
        FromLane = this.FromLane;
        ToLane = this.ToLane;
        Color = this.Color;
    }
}

/// <summary>
/// A builder row keeps its edges in its block, so the row holds one reference: the block, or a hand-built row's list.
/// </summary>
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

    /// <summary>The lane of the row's commit.</summary>
    public int Lane
    {
        get => _lane;
        init => _lane = Narrow(value);
    }

    /// <summary>The incoming and outgoing edges; a builder row's pass-through lanes come from GetPassThrough instead. Setting the edges makes the row a hand-built row, which has no block and no pass-through lanes.</summary>
    public IReadOnlyList<GraphEdge> Edges
    {
        get => _storage is GraphBlock block ? block.Edges(_blockIndex) : (IReadOnlyList<GraphEdge>)_storage;
        init
        {
            _storage = value;
            _blockIndex = 0;
        }
    }

    /// <summary>The block a builder row keeps its edges in; null for a hand-built row.</summary>
    public GraphBlock? Block => _storage as GraphBlock;

    /// <summary>The row's index in its block; 0 for a hand-built row.</summary>
    public int BlockIndex => _blockIndex;

    /// <summary>Fills lanes with the lanes that pass straight through the row, replaying them from the block; a hand-built row has none.</summary>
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
