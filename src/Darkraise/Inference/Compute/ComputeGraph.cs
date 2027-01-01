namespace Darkraise.Inference.Compute;

/// <summary>The operators of a model, in the order in which they run. A <see cref="GraphBuilder"/> makes it.</summary>
internal sealed class ComputeGraph
{
    private readonly IndexRule[] _rules;

    internal ComputeGraph(
        IReadOnlyList<GraphAxis> axes,
        IReadOnlyList<GraphValue> values,
        IReadOnlyList<GraphNode> nodes,
        IReadOnlyList<GraphValue> outputs
    )
    {
        Axes = axes;
        Values = values;
        Nodes = nodes;
        Outputs = outputs;
        Weights =
        [
            .. values
                .Where(v => v.Kind == GraphValueKind.Weight)
                .Select(v => new WeightRequest(v.Name, v.Type, v.Rows, v.Columns)),
        ];
        States =
        [
            .. values.Where(v => v.Kind == GraphValueKind.State).Select(v => new StateRequest(v.Name, v.Type, v.Rows, v.Columns)),
        ];
        _rules = [.. nodes.SelectMany(Rules).Distinct()];
    }

    internal IReadOnlyList<GraphAxis> Axes { get; }

    /// <summary>Every value; <see cref="GraphValue.Index"/> is its place here.</summary>
    internal IReadOnlyList<GraphValue> Values { get; }

    internal IReadOnlyList<GraphNode> Nodes { get; }

    /// <summary>The results that the host reads.</summary>
    internal IReadOnlyList<GraphValue> Outputs { get; }

    /// <summary>What the graph needs of the model.</summary>
    internal IReadOnlyList<WeightRequest> Weights { get; }

    internal IReadOnlyList<StateRequest> States { get; }

    /// <summary>Makes sure that every weight and state is there, in the type and size that the graph was made for.</summary>
    /// <exception cref="ArgumentException">One is missing or different.</exception>
    internal void RequireBound(
        IReadOnlyDictionary<string, IComputeWeight> weights,
        IReadOnlyDictionary<string, IComputeState> states
    )
    {
        foreach (WeightRequest wanted in Weights)
        {
            if (!weights.TryGetValue(wanted.Name, out IComputeWeight? weight))
                throw new ArgumentException($"The weight '{wanted.Name}' is missing.", nameof(weights));
            if (weight.Request != wanted)
                throw new ArgumentException(
                    $"The weight '{wanted.Name}' is {weight.Request}, but the graph needs {wanted}.",
                    nameof(weights)
                );
        }

        foreach (StateRequest wanted in States)
        {
            if (!states.TryGetValue(wanted.Name, out IComputeState? state))
                throw new ArgumentException($"The state '{wanted.Name}' is missing.", nameof(states));
            if (state.Request != wanted)
                throw new ArgumentException(
                    $"The state '{wanted.Name}' is {state.Request}, but the graph needs {wanted}.",
                    nameof(states)
                );
        }
    }

    /// <summary>Checks the rows of a run and puts them in the order of <see cref="GraphAxis.Index"/>.</summary>
    /// <param name="rows">The rows of every axis, each once.</param>
    /// <param name="counts">One place for each axis.</param>
    /// <exception cref="ArgumentException">An axis is missing, foreign, there twice or over its capacity.</exception>
    internal void CountRows(ReadOnlySpan<AxisCount> rows, Span<int> counts)
    {
        counts.Fill(-1);
        foreach (AxisCount row in rows)
        {
            GraphAxis axis = row.Axis;
            if (axis.Index >= Axes.Count || Axes[axis.Index] != axis)
                throw new ArgumentException($"The axis '{axis.Name}' is not of this graph.", nameof(rows));
            if (counts[axis.Index] >= 0)
                throw new ArgumentException($"The axis '{axis.Name}' is there twice.", nameof(rows));
            if (row.Count < 0 || row.Count > axis.Capacity)
                throw new ArgumentException(
                    $"The axis '{axis.Name}' has {row.Count} rows, of {axis.Capacity} at most.",
                    nameof(rows)
                );
            counts[axis.Index] = row.Count;
        }

        // An enumerator of the interface would be allocated in every run.
        for (int i = 0; i < Axes.Count; i++)
        {
            if (counts[i] < 0)
                throw new ArgumentException($"The rows of the axis '{Axes[i].Name}' are missing.", nameof(rows));
        }
    }

    /// <summary>Checks that every row number the host has written names a row, because kernels do not.</summary>
    /// <param name="plan">The plan of this graph whose inputs are read.</param>
    /// <param name="counts">What <see cref="CountRows"/> gave.</param>
    /// <exception cref="ArgumentException">A number is out of range; the message names its input and place.</exception>
    internal void CheckIndexes(IComputePlan plan, ReadOnlySpan<int> counts)
    {
        foreach (IndexRule rule in _rules)
        {
            int rows = rule.Axis is null ? rule.Rows : counts[rule.Axis.Index];
            int count = rule.Input.RowsIn(counts);
            ReadOnlySpan<int> numbers = plan.Integers(rule.Input)[..(count * rule.Input.Columns)];
            if (rule.Ranges is not null)
                CheckOrigins(rule.Input, numbers, plan.Integers(rule.Ranges));
            else if (rule.IsRange)
                CheckRanges(rule.Input, numbers, rows);
            else
                CheckRows(rule.Input, numbers, rule.Lowest, rows);
        }
    }

    private static void CheckRows(GraphValue input, ReadOnlySpan<int> numbers, int lowest, int rows)
    {
        for (int i = 0; i < numbers.Length; i++)
        {
            if (numbers[i] < lowest || numbers[i] >= rows)
                throw new ArgumentException($"Row {i} of '{input.Name}' is {numbers[i]}, but there are {rows} rows.");
        }
    }

    private static void CheckRanges(GraphValue input, ReadOnlySpan<int> numbers, int rows)
    {
        for (int i = 0; i < numbers.Length; i += 2)
        {
            int first = numbers[i],
                count = numbers[i + 1];
            if (first < 0 || count < 1 || first > rows - count)
                throw new ArgumentException(
                    $"Row {i / 2} of '{input.Name}' asks for {count} rows from {first} on, but there are {rows}."
                );
        }
    }

    private static void CheckOrigins(GraphValue input, ReadOnlySpan<int> numbers, ReadOnlySpan<int> ranges)
    {
        for (int i = 0; i < numbers.Length; i++)
        {
            if (numbers[i] < 0 || numbers[i] > ranges[2 * i])
                throw new ArgumentException($"Row {i} of '{input.Name}' is {numbers[i]}, but its first key is {ranges[2 * i]}.");
        }
    }

    private static IEnumerable<IndexRule> Rules(GraphNode node)
    {
        switch (node)
        {
            case GetRows get:
                yield return new(get.Ids, get.Weight.Axis, get.Weight.Rows, Lowest: -1, IsRange: false);
                break;
            case SelectRows select:
                yield return new(select.Indexes, select.X.Axis, select.X.Rows, Lowest: 0, IsRange: false);
                break;
            case StoreRows store:
                yield return new(store.Targets, null, store.State.Rows, Lowest: 0, IsRange: false);
                break;
            case Attention attention:
                GraphValue ranged = attention.Table ?? attention.Keys;
                yield return new(attention.Ranges, ranged.Axis, ranged.Rows, Lowest: 0, IsRange: true);
                if (attention.Table is not null)
                    yield return new(attention.Table, attention.Keys.Axis, attention.Keys.Rows, Lowest: 0, IsRange: false);
                if (attention.Origins is not null)
                    yield return new(attention.Origins, null, 0, Lowest: 0, IsRange: false, attention.Ranges);
                break;
        }
    }

    // With ranges the numbers are origins of their rows; else each names one of the rows, or begins a range of them.
    private sealed record IndexRule(
        GraphValue Input,
        GraphAxis? Axis,
        int Rows,
        int Lowest,
        bool IsRange,
        GraphValue? Ranges = null
    );
}
