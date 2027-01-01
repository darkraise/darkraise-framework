using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Vulkan.Device;

namespace Darkraise.Inference.Vulkan.Plans;

/// <summary>
/// Makes a plan from a graph: finds a place for every value, and turns every node into calls of shaders. A slice is no call but
/// a view of the rows it is taken from, unless the host reads it or shaders cannot read four of its numbers at once.
/// </summary>
internal sealed class PlanCompiler
{
    /// <summary>
    /// The room for the number of the first product that was given a value that is not finite, at the start of the scratch memory
    /// and of the results.
    /// </summary>
    internal const int StatusBytes = VulkanMemory.Alignment;

    // What every driver allows in one dimension.
    private const int MostGroups = 65_535;
    private const int RowGroup = 128;
    private const int AttentionGroup = 64;

    // Wider heads would not fit into the memory of a group on every card.
    private const int MostHeadWidth = 1024;

    // A sum of more products of 8-bit numbers could pass 32 bits.
    private const int MostIntegerColumns = int.MaxValue / (127 * 128);

    private readonly VulkanBackend _backend;
    private readonly ComputeGraph _graph;
    private readonly IReadOnlyDictionary<string, IComputeWeight> _weights;
    private readonly IReadOnlyDictionary<string, IComputeState> _states;
    private readonly Place[] _places;
    private readonly ScratchLayout _scratch = new();
    private readonly List<SharedRegion> _kept = [];
    private readonly List<List<Dispatch>> _submissions =
    [
        [],
    ];

    // What the calls since the last barrier work with.
    private readonly List<Access> _open = [];
    private double _submittedWork;
    private long _parameterBytes;

    internal PlanCompiler(
        VulkanBackend backend,
        ComputeGraph graph,
        IReadOnlyDictionary<string, IComputeWeight> weights,
        IReadOnlyDictionary<string, IComputeState> states
    )
    {
        _backend = backend;
        _graph = graph;
        _weights = weights;
        _states = states;
        _places = new Place[graph.Values.Count];
    }

    internal VulkanPlan Compile()
    {
        try
        {
            _scratch.Reserve(StatusBytes, 0, int.MaxValue);
            _parameterBytes = RoundUp((long)_graph.Axes.Count * sizeof(int));
            foreach (GraphValue value in _graph.Values)
                PlaceGiven(value);
            int[] lastNodes = FindLastNodes();
            for (int i = 0; i < _graph.Nodes.Count; i++)
            {
                GraphNode node = _graph.Nodes[i];
                if (IsView(node, out Slice slice))
                {
                    _places[slice.Result!.Index] = At(slice.X).From(slice.Start);
                    continue;
                }

                if (node.Result is { } result)
                {
                    uint words = VulkanRows.WordsOf(TensorType.F32, result.Columns);
                    ulong start = _scratch.Reserve((long)result.Rows * words * sizeof(float), i, lastNodes[result.Index]);
                    _places[result.Index] = new Place(PlaceKind.Scratch, start, words);
                }

                AddNode(node, i);
            }

            var results = new Dictionary<GraphValue, long>();
            long resultBytes = StatusBytes;
            foreach (GraphValue output in _graph.Outputs)
            {
                results.Add(output, resultBytes);
                AddCopy(output, 0, new Place(PlaceKind.Results, (ulong)resultBytes, (uint)output.Columns), output);
                resultBytes += RoundUp((long)output.Rows * output.Columns * sizeof(float));
            }

            _backend.Pipelines.Require(_submissions.SelectMany(calls => calls).Select(call => call.Shader));
            return new VulkanPlan(
                _backend,
                _graph,
                [.. _submissions.Select(calls => calls.ToArray())],
                _places,
                results,
                _kept,
                new PlanSizes(_scratch.Bytes, _parameterBytes, resultBytes)
            );
        }
        catch
        {
            foreach (SharedRegion region in _kept)
                region.Release();
            throw;
        }
    }

    private void AddNode(GraphNode node, int index)
    {
        switch (node)
        {
            case GetRows get:
                AddGetRows(get);
                break;
            case Product product:
                AddProduct(product, index);
                break;
            case AddNormalize normalize:
                AddAddNormalize(normalize);
                break;
            case Add add:
                AddAdd(add);
                break;
            case Slice slice:
                AddCopy(slice.X, slice.Start, At(slice.Result!), slice.Result!);
                break;
            case SelectRows select:
                AddCopy(select.X, 0, At(select.Result!), select.Result!, sources: select.Indexes);
                break;
            case SelectLargest select:
                AddSelectLargest(select);
                break;
            case StoreRows store:
                AddCopy(store.X, 0, At(store.State), store.X, store: store);
                break;
            case Attention attention:
                AddAttention(attention);
                break;
            default:
                throw new NotSupportedException(
                    $"The graphics card's backend does not know {node.GetType().Name} '{node.Name}'."
                );
        }
    }

    private void AddGetRows(GetRows node)
    {
        GraphValue table = node.Weight,
            result = node.Result!;
        Place x = At(table),
            y = At(result);
        AddCalls(
            new ShaderVariant("rows" + SuffixOf(table.Type), RowGroup, 1, 0, 0, 0, 0),
            result.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: GroupsFor(result.Columns, RowGroup * 4),
            workPerRow: result.Columns,
            [WriteTo(result)],
            first =>
                new PushConstants()
                    .Add(x)
                    .Add(table.Type == TensorType.I8Row ? new Place(PlaceKind.Fixed, WeightOf(table).Scales, 1) : null)
                    .Add(At(node.Ids))
                    .Add(null)
                    .Add(y)
                    .Add(CountOf(result.Axis!))
                    .Add(first)
                    .Add((uint)result.Columns)
                    .Add(x.Words)
                    .Add(y.Words)
                    .Add(node.Scale)
        );
    }

    /// <summary>Copies rows of F32 into the scratch memory, into a state or to the host.</summary>
    /// <param name="x">The rows.</param>
    /// <param name="start">The first column that is copied.</param>
    /// <param name="y">Where they go.</param>
    /// <param name="like">A value with as many rows and columns as are copied.</param>
    /// <param name="sources">For each copied row its number in <paramref name="x"/>; null when it is its own.</param>
    /// <param name="store">What says for each copied row where in a state it goes; null when it is no state.</param>
    private void AddCopy(GraphValue x, int start, Place y, GraphValue like, GraphValue? sources = null, StoreRows? store = null)
    {
        Place from = At(x).From(start);
        int columns = like.Columns;
        bool toHalves = store?.State.Type == TensorType.F16,
            isPacked = y.Words % 4 != 0;
        long wordsUsed = isPacked ? columns : VulkanRows.WordsOf(toHalves ? TensorType.F16 : TensorType.F32, columns);
        AddCalls(
            new ShaderVariant(
                "rows_floats",
                RowGroup,
                Flag(sources is not null),
                Flag(store is not null),
                Flag(toHalves),
                Flag(start % 4 != 0),
                Flag(isPacked)
            ),
            like.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: GroupsFor(columns, RowGroup * 4),
            workPerRow: columns,
            [
                Access.To(from, x.Rows, columns, isWrite: false),
                Access.To(y, store?.State.Rows ?? like.Rows, wordsUsed, isWrite: true),
            ],
            first =>
                new PushConstants()
                    .Add(from)
                    .Add(null)
                    .Add(sources is null ? null : At(sources))
                    .Add(store is null ? null : At(store.Targets))
                    .Add(y)
                    .Add(CountOf(like.Axis!))
                    .Add(first)
                    .Add((uint)columns)
                    .Add(from.Words)
                    .Add(y.Words)
                    .Add(1f)
        );
    }

    private void AddSelectLargest(SelectLargest node)
    {
        // At most half of the shader's sample, which then gets smaller quickly.
        if (node.Count > RowGroup * 2)
            throw new NotSupportedException(
                $"SelectLargest '{node.Name}': the graphics card's backend selects at most {RowGroup * 2} numbers, not {node.Count}."
            );
        GraphValue result = node.Result!;
        Place x = At(node.X),
            y = At(result);
        AddCalls(
            new ShaderVariant("select_largest", RowGroup, (uint)node.Kept, (uint)node.Count),
            result.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: 1,
            workPerRow: 4L * node.X.Columns,
            [ReadOf(node.X), WriteTo(result)],
            first =>
                new PushConstants()
                    .Add(x)
                    .Add(y)
                    .Add(CountOf(result.Axis!))
                    .Add(first)
                    .Add((uint)node.X.Columns)
                    .Add(x.Words)
                    .Add(y.Words)
        );
    }

    private void AddAdd(Add node)
    {
        GraphValue result = node.Result!;
        Place a = At(node.A),
            b = At(node.B),
            y = At(result);
        AddCalls(
            new ShaderVariant("add", RowGroup),
            result.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: GroupsFor(result.Columns, RowGroup * 4),
            workPerRow: result.Columns,
            [ReadOf(node.A), ReadOf(node.B), WriteTo(result)],
            first =>
                new PushConstants()
                    .Add(a)
                    .Add(b)
                    .Add(y)
                    .Add(CountOf(result.Axis!))
                    .Add(first)
                    .Add((uint)result.Columns)
                    .Add(a.Words)
                    .Add(b.Words)
                    .Add(y.Words)
        );
    }

    private void AddAddNormalize(AddNormalize node)
    {
        GraphValue result = node.Result!;
        Place a = At(node.X),
            b = At(node.Y),
            y = At(result);
        AddCalls(
            new ShaderVariant("add_normalize", RowGroup),
            result.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: 1,
            workPerRow: 4L * result.Columns,
            [ReadOf(node.X), ReadOf(node.Y), WriteTo(result)],
            first =>
                new PushConstants()
                    .Add(a)
                    .Add(b)
                    .Add(At(node.Gamma))
                    .Add(At(node.Beta))
                    .Add(y)
                    .Add(CountOf(result.Axis!))
                    .Add(first)
                    .Add((uint)result.Columns)
                    .Add(a.Words)
                    .Add(b.Words)
                    .Add(y.Words)
                    .Add(node.Epsilon)
        );
    }

    private void AddProduct(Product node, int index)
    {
        GraphValue result = node.Result!;
        VulkanWeight weight = WeightOf(node.Weight);
        bool usesIntegers = _backend.UsesIntegers && weight.Request is { Type: TensorType.I8Row, Columns: <= MostIntegerColumns };
        ProductShape shape = usesIntegers
            ? ProductShape.ForIntegers(result.Rows, result.Columns)
            : ProductShape.For(result.Rows, result.Columns);
        string module = usesIntegers
            ? (shape.IsTile ? "product_dot" : "product_row_dot")
            : (shape.IsTile ? "product_tile" : "product_row") + SuffixOf(weight.Request.Type);
        uint activation = node.Activation switch
        {
            Activation.None => 0,
            Activation.Relu => 1,
            Activation.Swish => 2,
            Activation.Gelu => 3,
            _ => throw new NotSupportedException(
                $"Product '{node.Name}': the graphics card's backend does not know the activation {node.Activation}."
            ),
        };
        List<uint> constants = [shape.Group, shape.Rows, shape.Outputs, activation, Flag(node.Bias is not null)];
        if (shape.IsTile)
        {
            constants.AddRange([shape.BlockRows, shape.BlockOutputs]);
            if (!usesIntegers && _backend.UsesHalves)
                module += "_16";
        }

        Place x = At(node.X),
            y = At(result);
        Access read = ReadOf(node.X);
        if (usesIntegers)
            (x, read) = AddQuantize(node, index);
        AddCalls(
            new ShaderVariant(module, [.. constants]),
            result.Axis!,
            (int)shape.Rows,
            GroupsFor(result.Columns, (int)shape.Outputs),
            (long)node.X.Columns * result.Columns,
            [read, WriteTo(result)],
            first =>
                new PushConstants()
                    .Add(x)
                    .Add(new Place(PlaceKind.Fixed, weight.Rows, 0))
                    .Add(new Place(PlaceKind.Fixed, weight.Scales, 0))
                    .Add(node.Bias is null ? null : At(node.Bias))
                    .Add(y)
                    .Add(new Place(PlaceKind.Scratch, 0, 0))
                    .Add(CountOf(result.Axis!))
                    .Add(first)
                    .Add((uint)index)
                    .Add((uint)node.X.Columns)
                    .Add((uint)result.Columns)
                    .Add(x.Words)
                    .Add(VulkanRows.WordsOf(weight.Request.Type, weight.Request.Columns))
                    .Add(y.Words)
        );
    }

    // The rows of a product in 8 bits, which live only until it is done.
    private (Place Rows, Access Read) AddQuantize(Product node, int index)
    {
        GraphValue x = node.X;
        Place from = At(x);
        uint words = VulkanRows.WordsOf(TensorType.I8Row, x.Columns) + 4;
        Place to = new(PlaceKind.Scratch, _scratch.Reserve((long)x.Rows * words * VulkanRows.WordBytes, index, index), words);
        AddCalls(
            new ShaderVariant("quantize", RowGroup),
            x.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: 1,
            workPerRow: 2L * x.Columns,
            [ReadOf(x), Access.To(to, x.Rows, words, isWrite: true)],
            first =>
                new PushConstants()
                    .Add(from)
                    .Add(to)
                    .Add(new Place(PlaceKind.Scratch, 0, 0))
                    .Add(CountOf(x.Axis!))
                    .Add(first)
                    .Add((uint)index)
                    .Add((uint)x.Columns)
                    .Add(from.Words)
                    .Add(words)
        );
        return (to, Access.To(to, x.Rows, words, isWrite: false));
    }

    private void AddAttention(Attention node)
    {
        if (node.Keys.Type != node.Values.Type)
            throw new NotSupportedException(
                $"Attention '{node.Name}': the graphics card's backend needs keys and values of one type."
            );
        if (node.HeadWidth > MostHeadWidth)
            throw new NotSupportedException(
                $"Attention '{node.Name}': the graphics card's backend has heads of at most {MostHeadWidth} columns, not {node.HeadWidth}."
            );
        GraphValue result = node.Result!;
        Place q = At(node.Q),
            keys = At(node.Keys),
            values = At(node.Values),
            y = At(result);
        AddCalls(
            new ShaderVariant(
                "attention",
                AttentionGroup,
                (uint)node.HeadWidth,
                Flag(node.Table is not null),
                Flag(node.Keys.Type == TensorType.F16)
            ),
            result.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: (uint)node.Heads,
            workPerRow: 2L * Math.Min(node.Keys.Rows, node.Table?.Rows ?? int.MaxValue) * result.Columns,
            [ReadOf(node.Q), ReadOf(node.Keys), ReadOf(node.Values), WriteTo(result)],
            first =>
                new PushConstants()
                    .Add(q)
                    .Add(keys)
                    .Add(values)
                    .Add(At(node.Ranges))
                    .Add(node.Table is null ? null : At(node.Table))
                    .Add(y)
                    .Add(CountOf(result.Axis!))
                    .Add(first)
                    .Add(q.Words)
                    .Add(keys.Words)
                    .Add(values.Words)
                    .Add(y.Words)
                    .Add((uint)(node.Heads / node.KeyValueHeads))
                    .Add(node.Scale)
        );
    }

    /// <summary>Adds the calls that make the rows of a node, as many as one submission and one call can hold.</summary>
    /// <param name="shader">The shader.</param>
    /// <param name="axis">What the rows belong to.</param>
    /// <param name="rowsPerGroup">The rows of a group.</param>
    /// <param name="groupsPerRow">The groups that share these rows.</param>
    /// <param name="workPerRow">About how many products and sums a row takes at most.</param>
    /// <param name="accesses">The memory that is read and written, where anything writes at all.</param>
    /// <param name="push">Makes the constants of a call from its first row.</param>
    private void AddCalls(
        ShaderVariant shader,
        GraphAxis axis,
        int rowsPerGroup,
        uint groupsPerRow,
        long workPerRow,
        Access[] accesses,
        Func<uint, PushConstants> push
    )
    {
        if (groupsPerRow > MostGroups)
            throw new NotSupportedException($"A row of '{axis.Name}' is too long for the graphics card's backend.");
        bool waits = accesses.Any(access => _open.Exists(access.Conflicts));
        if (waits)
            _open.Clear();
        _open.AddRange(accesses);

        double groupWork = (double)workPerRow * rowsPerGroup;
        long mostRows = (long)Math.Clamp(_backend.MostWork / groupWork, 1, MostGroups) * rowsPerGroup;
        for (long first = 0; first < axis.Capacity; first += mostRows)
        {
            int rows = (int)Math.Min(mostRows, axis.Capacity - first);
            double work = (double)workPerRow * rows;
            if (_submissions[^1].Count > 0 && _submittedWork + work > _backend.MostWork)
            {
                _submissions.Add([]);
                _submittedWork = 0;
            }

            _submittedWork += work;
            _submissions[^1]
                .Add(new Dispatch(shader, push((uint)first), axis, (int)first, rows, rowsPerGroup, groupsPerRow, waits));
            waits = false;
        }
    }

    // Inputs, weights, states and constants.
    private void PlaceGiven(GraphValue value)
    {
        switch (value.Kind)
        {
            case GraphValueKind.Input:
                uint words = value.Type == TensorType.I32 ? (uint)value.Columns : VulkanRows.WordsOf(value.Type, value.Columns);
                _places[value.Index] = new Place(PlaceKind.Parameters, (ulong)_parameterBytes, words);
                _parameterBytes += RoundUp((long)value.Rows * words * VulkanRows.WordBytes);
                break;
            case GraphValueKind.Constant:
                VulkanRegion region = _backend.Card.Memory.Allocate(
                    VulkanRows.BytesOf(value.Type, value.Rows, value.Columns),
                    $"the constant '{value.Name}'"
                );
                _kept.Add(new SharedRegion(region));
                uint rowWords = VulkanRows.WordsOf(value.Type, value.Columns);
                _backend.Card.Memory.Upload(region, (int)rowWords * VulkanRows.WordBytes, (piece, offset) =>
                {
                    int rowBytes = (int)rowWords * VulkanRows.WordBytes,
                        first = (int)(offset / rowBytes);
                    piece.Clear();
                    for (int i = 0; i < piece.Length / rowBytes; i++)
                        MemoryMarshal
                            .AsBytes(value.Data.Span.Slice((first + i) * value.Columns, value.Columns))
                            .CopyTo(piece[(i * rowBytes)..]);
                });
                _places[value.Index] = new Place(PlaceKind.Fixed, region.Address, rowWords);
                break;
            case GraphValueKind.Weight:
                VulkanWeight weight = WeightOf(value);
                _kept.AddRange(weight.Regions.Select(part => part.Take()));
                _places[value.Index] = new Place(PlaceKind.Fixed, weight.Rows, VulkanRows.WordsOf(value.Type, value.Columns));
                break;
            case GraphValueKind.State:
                VulkanState state = _backend.Own(_states[value.Name]);
                _kept.Add(state.Rows.Take());
                _places[value.Index] = new Place(
                    PlaceKind.Fixed,
                    state.Rows.Region.Address,
                    VulkanRows.WordsOf(value.Type, value.Columns)
                );
                break;
        }
    }

    private Place At(GraphValue value) => _places[value.Index];

    private VulkanWeight WeightOf(GraphValue value) => _backend.Own(_weights[value.Name]);

    // The rows of a run stand at the start of what the host writes, in the order of the axes.
    private static Place CountOf(GraphAxis axis) => new(PlaceKind.Parameters, (ulong)axis.Index * sizeof(int), 0);

    private Access ReadOf(GraphValue value) => Access.To(At(value), value.Rows, WordsIn(value), isWrite: false);

    private Access WriteTo(GraphValue value) => Access.To(At(value), value.Rows, WordsIn(value), isWrite: true);

    private static long WordsIn(GraphValue value) => VulkanRows.WordsOf(value.Type, value.Columns);

    private static string SuffixOf(TensorType type) =>
        type switch
        {
            TensorType.I8Row => "_bytes",
            TensorType.F16 => "_halves",
            _ => "_floats",
        };

    private static uint Flag(bool value) => value ? 1u : 0;

    private static uint GroupsFor(int columns, int perGroup) => (uint)(((long)columns + perGroup - 1) / perGroup);

    private static long RoundUp(long bytes) => (bytes + VulkanMemory.Alignment - 1) & -VulkanMemory.Alignment;

    private bool IsView(GraphNode node, out Slice slice)
    {
        slice = (node as Slice)!;
        return slice is not null && slice.Start % 4 == 0 && !_graph.Outputs.Contains(slice.Result!);
    }

    // For each result the last node that reads it or a view of it.
    private int[] FindLastNodes()
    {
        int[] last = new int[_graph.Values.Count];
        int[] owner = [.. Enumerable.Range(0, last.Length)];
        for (int i = 0; i < _graph.Nodes.Count; i++)
        {
            GraphNode node = _graph.Nodes[i];
            foreach (GraphValue operand in node.Operands)
                last[owner[operand.Index]] = i;
            if (IsView(node, out Slice slice))
                owner[slice.Result!.Index] = owner[slice.X.Index];
            else if (node.Result is { } result)
                last[result.Index] = i;
        }

        foreach (GraphValue output in _graph.Outputs)
            last[output.Index] = int.MaxValue;
        return last;
    }
}
