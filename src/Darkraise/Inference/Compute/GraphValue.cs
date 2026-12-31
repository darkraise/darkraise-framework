namespace Darkraise.Inference.Compute;

/// <summary>Rows whose number is known only when a plan runs.</summary>
/// <param name="name">What the rows are, for messages.</param>
/// <param name="capacity">The most rows of a run.</param>
/// <param name="index">The axis' place among those of its graph.</param>
internal sealed class GraphAxis(string name, int capacity, int index)
{
    internal string Name { get; } = name;

    internal int Capacity { get; } = capacity;

    internal int Index { get; } = index;

    public override string ToString() => $"{Name}[{Capacity}]";
}

internal enum GraphValueKind
{
    /// <summary>Written by the host before each run.</summary>
    Input,

    /// <summary>A table that is given with the graph.</summary>
    Constant,

    /// <summary>A tensor of the model, bound by its name.</summary>
    Weight,

    /// <summary>Rows that live between runs, bound by their name.</summary>
    State,

    /// <summary>What a node makes.</summary>
    Result,
}

/// <summary>A matrix of a graph. Heads are an attribute of nodes, not a dimension.</summary>
internal sealed class GraphValue
{
    /// <summary>The value's place among those of its graph.</summary>
    internal required int Index { get; init; }

    internal required GraphValueKind Kind { get; init; }

    /// <summary>The value's name; for a result that of its node.</summary>
    internal required string Name { get; init; }

    internal required TensorType Type { get; init; }

    /// <summary>What the rows belong to; null when their number never changes.</summary>
    internal GraphAxis? Axis { get; init; }

    /// <summary>The rows, or the most there can be when they belong to an axis.</summary>
    internal required int Rows { get; init; }

    internal required int Columns { get; init; }

    /// <summary>The numbers of a constant, row after row.</summary>
    internal ReadOnlyMemory<float> Data { get; init; }

    /// <summary>The rows in a run.</summary>
    /// <param name="counts">What <see cref="ComputeGraph.CountRows"/> gave.</param>
    internal int RowsIn(ReadOnlySpan<int> counts) => Axis is null ? Rows : counts[Axis.Index];

    public override string ToString() => $"{Kind} {Name} {Type}[{Axis?.ToString() ?? $"{Rows}"}, {Columns}]";
}
