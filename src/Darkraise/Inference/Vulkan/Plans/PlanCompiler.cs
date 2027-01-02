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
    /// The room for the numbers of the first product that was given a value that is not finite and of the first that gave one, at
    /// the start of the scratch memory and of the results.
    /// </summary>
    internal const int StatusBytes = VulkanMemory.Alignment;

    /// <summary>The groups of a call that every driver allows in one dimension.</summary>
    internal const int MostGroups = 65_535;
    private const int RowGroup = 128;

    // Attention takes the keys in parts of 16, and a group of it some of them at the same time.
    private const int KeysPerPart = 16;
    private const int MostKeyParts = 8;

    // The shader for rows that share their keys: 16 invocations divide the columns of a head among them.
    private const int SharedLanes = 16;
    private const int MostSharedRows = 8;
    private const int SharedOwnRows = 4;

    // What the groups of a shader may share on every card.
    internal const int LeastGroupMemory = 16 << 10;

    // A group that makes the norm of a narrow head alone.
    private const int HeadGroup = 32;
    private const int WideHead = 512;
    private const int PartGroup = 64;

    // The specialization constant of blocks.glsl, and the functions of functions.glsl.
    private const int FormatConstant = 7;
    private const uint SwishFunction = 2;
    private const uint GeluFunction = 3;
    private const uint TanhFunction = 4;
    private const uint GeluTanhFunction = 5;
    private const uint SigmoidFunction = 6;

    // Wider heads would not fit into the memory of a group on every card.
    private const int MostHeadWidth = 1024;

    // The delta rule: an invocation has 16 rows of a matrix, and the group may have as many invocations as every driver allows.
    private const int DeltaPartRows = 16;
    private const int MostDeltaLanes = 128;
    private const int MostDeltaWidth = 256;

    // A sum of more products of 8-bit numbers could pass 32 bits.
    private const int MostIntegerColumns = int.MaxValue / (127 * 128);

    private readonly VulkanBackend _backend;
    private readonly ComputeGraph _graph;

    // Null as long as nothing is loaded and only the sizes are asked for. Then no place has an address.
    private readonly IReadOnlyDictionary<string, IComputeWeight>? _weights;
    private readonly IReadOnlyDictionary<string, IComputeState>? _states;
    private readonly Place[] _places;

    // The step of each node: those of one need nothing of each other.
    private readonly int[] _steps;
    private readonly ScratchLayout _scratch = new();
    private readonly List<SharedRegion> _kept = [];
    private readonly List<RotationTable> _rotations = [];

    // Every call with its multiplications and its step, of which a node may take two.
    private readonly List<(Dispatch Call, int Step, double Work)> _calls = [];
    private readonly List<(Access Access, int Step)> _accesses = [];

    // The rows that were rounded to 8 bits, for the products that have the same ones.
    private readonly Dictionary<(GraphValue X, bool IsGrouped), (Place Rows, Access Read)> _rounded = [];
    private long _parameterBytes;

    internal PlanCompiler(
        VulkanBackend backend,
        ComputeGraph graph,
        IReadOnlyDictionary<string, IComputeWeight>? weights,
        IReadOnlyDictionary<string, IComputeState>? states
    )
    {
        _backend = backend;
        _graph = graph;
        _weights = weights;
        _states = states;
        _places = new Place[graph.Values.Count];
        _steps = new int[graph.Nodes.Count];
    }

    /// <summary>The memory that a run of a graph needs for the results of its nodes, before anything is loaded.</summary>
    /// <exception cref="NotSupportedException">The backend does not know a node of the graph, or not with this type.</exception>
    internal static long MeasureScratch(VulkanBackend backend, ComputeGraph graph)
    {
        PlanCompiler compiler = new(backend, graph, weights: null, states: null);
        compiler.AddNodes();
        return compiler._scratch.Bytes;
    }

    internal VulkanPlan Compile()
    {
        try
        {
            AddNodes();
            var results = new Dictionary<GraphValue, long>();
            long resultBytes = StatusBytes;
            foreach (GraphValue output in _graph.Outputs)
            {
                results.Add(output, resultBytes);
                AddCopy(output, 0, new Place(PlaceKind.Results, (ulong)resultBytes, (uint)output.Columns), output);
                resultBytes += RoundUp((long)output.Rows * output.Columns * sizeof(float));
            }

            _backend.Pipelines.Require(_calls.Select(call => call.Call.Shader));
            return new VulkanPlan(
                _backend,
                _graph,
                MakeSubmissions(),
                _places,
                results,
                _kept,
                _rotations,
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

    private void AddNodes()
    {
        _scratch.Reserve(StatusBytes, 0, int.MaxValue);
        _parameterBytes = RoundUp((long)_graph.Axes.Count * sizeof(int));
        foreach (GraphValue value in _graph.Values)
            PlaceGiven(value);
        FindSteps();
        int[] lastSteps = FindLastSteps();
        foreach ((int i, GraphNode node) in _graph.Nodes.Index().OrderBy(node => _steps[node.Index]))
        {
            if (IsView(node, out Slice slice))
            {
                _places[slice.Result!.Index] = At(slice.X).From(slice.Start);
                continue;
            }

            if (node.Result is { } result)
            {
                uint words = VulkanRows.WordsOf(TensorType.F32, result.Columns);
                ulong start = _scratch.Reserve((long)result.Rows * words * sizeof(float), _steps[i], lastSteps[result.Index]);
                _places[result.Index] = new Place(PlaceKind.Scratch, start, words);
            }

            AddNode(node, i);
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
            case Normalize normalize:
                AddNormalize(normalize);
                break;
            case Add add:
                AddElementwise(add, add.A, add.B);
                break;
            case Multiply multiply:
                AddElementwise(multiply, multiply.A, multiply.B, isProduct: true);
                break;
            case Unary unary:
                AddElementwise(unary, unary.X, unary.X, function: FunctionOf(unary));
                break;
            case Rotate rotate:
                AddRotate(rotate);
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
            case Convolve convolve:
                AddConvolve(convolve);
                break;
            case DeltaRule rule:
                AddDeltaRule(rule);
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
            new ShaderVariant("rows" + SuffixOf(table.Type), [RowGroup, 1, 0, 0, 0, 0, .. FormatOf(table.Type, before: 6)]),
            result.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: GroupsFor(result.Columns, RowGroup * 4),
            workPerRow: result.Columns,
            [WriteTo(result)],
            first =>
                new PushConstants()
                    .Add(x)
                    .Add(table.Type == TensorType.I8Row ? ScalesOf(table) : null)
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

    private void AddElementwise(GraphNode node, GraphValue first, GraphValue second, bool isProduct = false, uint function = 0)
    {
        GraphValue result = node.Result!;
        Place a = At(first),
            b = At(second),
            y = At(result);
        AddCalls(
            new ShaderVariant("elementwise", RowGroup, Flag(isProduct), function),
            result.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: GroupsFor(result.Columns, RowGroup * 4),
            workPerRow: result.Columns,
            [ReadOf(first), ReadOf(second), WriteTo(result)],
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

    private void AddNormalize(Normalize node)
    {
        GraphValue result = node.Result!;
        Place x = At(node.X),
            y = At(result);
        AddCalls(
            new ShaderVariant("normalize", (uint)(node.Width < WideHead ? HeadGroup : RowGroup), (uint)node.Width),
            result.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: (uint)(result.Columns / node.Width),
            workPerRow: 2L * result.Columns,
            [ReadOf(node.X), WriteTo(result)],
            first =>
                new PushConstants()
                    .Add(x)
                    .Add(At(node.Weight))
                    .Add(y)
                    .Add(CountOf(result.Axis!))
                    .Add(first)
                    .Add(x.Words)
                    .Add(y.Words)
                    .Add(node.Epsilon)
        );
    }

    private void AddRotate(Rotate node)
    {
        if (node.Frequencies.Kind != GraphValueKind.Constant)
            throw new NotSupportedException(
                $"Rotate '{node.Name}': the graphics card's backend needs frequencies that are given with the graph."
            );
        GraphValue result = node.Result!;
        Place x = At(node.X),
            y = At(result),
            turns = TurnsFor(node);
        int turned = node.TurnedWidth / 2,
            heads = result.Columns / node.HeadWidth;
        AddCalls(
            new ShaderVariant("rotate", RowGroup, (uint)turned, (uint)node.HeadWidth),
            result.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: GroupsFor(heads * ((turned + 3) / 4 + (node.HeadWidth - node.TurnedWidth + 3) / 4), RowGroup),
            workPerRow: 2L * result.Columns,
            [ReadOf(node.X), WriteTo(result)],
            first =>
                new PushConstants()
                    .Add(x)
                    .Add(turns)
                    .Add(y)
                    .Add(CountOf(result.Axis!))
                    .Add(first)
                    .Add((uint)heads)
                    .Add(x.Words)
                    .Add(turns.Words)
                    .Add(y.Words)
        );
    }

    // All layers of a model turn their heads alike, so they share a table.
    private Place TurnsFor(Rotate node)
    {
        RotationTable? table = _rotations.Find(known =>
            known.Positions == node.Positions && known.Frequencies == node.Frequencies && known.Magnitude == node.Magnitude
        );
        if (table is null)
        {
            uint words = VulkanRows.WordsOf(TensorType.F32, node.TurnedWidth);
            Place place = new(PlaceKind.Parameters, (ulong)_parameterBytes, words);
            _parameterBytes += RoundUp((long)node.Positions.Rows * words * VulkanRows.WordBytes);
            table = new RotationTable(node.Positions, node.Frequencies, node.Magnitude, place);
            _rotations.Add(table);
        }

        return table.Place;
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
        GraphValue weight = node.Weight;
        (TensorType type, int columns) = (weight.Type, weight.Columns);
        bool isGrouped = VulkanRows.IsGrouped(type),
            usesIntegers = _backend.UsesIntegers && (isGrouped || (type == TensorType.I8Row && columns <= MostIntegerColumns));
        ProductShape shape = usesIntegers
            ? isGrouped
                ? ProductShape.ForBlocks(type, result.Rows, columns, result.Columns)
                : ProductShape.ForIntegers(result.Rows, result.Columns)
            : ProductShape.For(result.Rows, result.Columns);
        string module = (shape.IsTile, usesIntegers, isGrouped) switch
        {
            (true, true, true) => "product_blocks_dot",
            (true, true, false) => "product_dot",
            (false, true, true) => "product_row_blocks_dot",
            (false, true, false) => "product_row_dot",
            (true, false, _) => "product_tile" + SuffixOf(type),
            _ => "product_row" + SuffixOf(type),
        };
        uint activation = node.Activation switch
        {
            Activation.None => 0,
            Activation.Relu => 1,
            Activation.Swish => SwishFunction,
            Activation.Gelu => GeluFunction,
            Activation.GeluTanh => GeluTanhFunction,
            Activation.Sigmoid => SigmoidFunction,
            _ => throw new NotSupportedException(
                $"Product '{node.Name}': the graphics card's backend does not know the activation {node.Activation}."
            ),
        };
        List<uint> constants = [shape.Group, shape.Rows, shape.Outputs, activation, Flag(node.Bias is not null)];
        if (shape.IsTile)
        {
            constants.AddRange([shape.BlockRows, shape.BlockOutputs]);
            if (!usesIntegers && !isGrouped && _backend.UsesHalves)
                module += "_16";
        }
        else if (usesIntegers && isGrouped)
            constants.Add((uint)PartsOf(columns));
        constants.AddRange(FormatOf(type, before: constants.Count));

        Place x = At(node.X),
            y = At(result);
        Access read = ReadOf(node.X);
        if (usesIntegers)
            (x, read) = RoundedFor(node, index, isGrouped);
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
                    .Add(At(weight))
                    .Add(ScalesOf(weight))
                    .Add(node.Bias is null ? null : At(node.Bias))
                    .Add(y)
                    .Add(new Place(PlaceKind.Scratch, 0, 0))
                    .Add(CountOf(result.Axis!))
                    .Add(first)
                    .Add((uint)index)
                    .Add((uint)node.X.Columns)
                    .Add((uint)result.Columns)
                    .Add(x.Words)
                    .Add(At(weight).Words)
                    .Add(y.Words)
        );
    }

    // The rows of a product in 8 bits, which live only until it is done. For a weight in blocks each 256 columns have a scale and
    // some sums of their own, in 12 words behind the row; for another one the row has one scale.
    private (Place Rows, Access Read) RoundedFor(Product node, int index, bool isGrouped)
    {
        GraphValue x = node.X;
        if (_rounded.TryGetValue((x, isGrouped), out (Place, Access) known))
            return known;
        // Only a state changes between two products.
        int last =
            x.Kind == GraphValueKind.State
                ? _steps[index]
                : _graph
                    .Nodes.Index()
                    .Where(other => other.Item is Product product && product.X == x && IsGrouped(product) == isGrouped)
                    .Max(other => _steps[other.Index]);
        Place from = At(x);
        int parts = isGrouped ? PartsOf(x.Columns) : 1;
        uint words = VulkanRows.WordsOf(TensorType.I8Row, x.Columns) + (isGrouped ? 12 * (uint)parts : 4);
        Place to = new(
            PlaceKind.Scratch,
            _scratch.Reserve((long)x.Rows * words * VulkanRows.WordBytes, _steps[index], last),
            words
        );
        AddCalls(
            isGrouped ? new ShaderVariant("quantize_blocks", PartGroup) : new ShaderVariant("quantize", RowGroup),
            x.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: (uint)parts,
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
        (Place, Access) rounded = (to, Access.To(to, x.Rows, words, isWrite: false));
        if (x.Kind != GraphValueKind.State)
            _rounded.Add((x, isGrouped), rounded);
        return rounded;

        static bool IsGrouped(Product product) => VulkanRows.IsGrouped(product.Weight.Type);
    }

    private void AddConvolve(Convolve node)
    {
        GraphValue result = node.Result!,
            texts = node.Runs;
        (int taps, int columns) = (node.Weight.Columns, result.Columns);
        if (columns % 4 != 0)
            throw new NotSupportedException(
                $"Convolve '{node.Name}': the graphics card's backend needs a multiple of 4 columns, not {columns}."
            );
        Place x = At(node.X),
            weight = At(node.Weight),
            cells = At(node.State),
            y = At(result);
        // No cell is read and written in a run, so both calls can work at the same time.
        int step = StepFor([ReadOf(node.X), WriteTo(node.State), WriteTo(result)]);
        AddCalls(
            new ShaderVariant("convolve", RowGroup, (uint)taps, Flag(false)),
            result.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: GroupsFor(columns, RowGroup * 4),
            workPerRow: (long)taps * columns,
            step,
            Push
        );
        AddCalls(
            new ShaderVariant("convolve", RowGroup, (uint)taps, Flag(true)),
            texts.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: GroupsFor(node.State.Columns, RowGroup * 4),
            workPerRow: node.State.Columns,
            step,
            Push
        );

        PushConstants Push(uint first) =>
            new PushConstants()
                .Add(x)
                .Add(weight)
                .Add(cells)
                .Add(At(texts))
                .Add(y)
                .Add(CountOf(texts.Axis!))
                .Add(first)
                .Add((uint)columns)
                .Add(x.Words)
                .Add(weight.Words)
                .Add(cells.Words)
                .Add(y.Words);
    }

    private void AddDeltaRule(DeltaRule node)
    {
        int width = node.Width;
        if (width % 4 != 0 || width > MostDeltaWidth)
            throw new NotSupportedException(
                $"DeltaRule '{node.Name}': the graphics card's backend needs heads of a multiple of 4 columns up to {MostDeltaWidth}, not {width}."
            );
        GraphValue result = node.Result!;
        GraphAxis texts = node.Runs.Axis!;
        Place q = At(node.Q),
            k = At(node.K),
            v = At(node.V),
            write = At(node.Write),
            decay = At(node.Decay),
            cells = At(node.State),
            y = At(result);
        int parts = (width + DeltaPartRows - 1) / DeltaPartRows,
            reads = Math.Min(width / 4, MostDeltaLanes / parts),
            groupsPerHead = (int)GroupsFor(width / 4, reads);
        bool areNeighbours = node.Sharing == HeadSharing.Neighbours;
        ShaderVariant shader = new(
            "delta_rule",
            (uint)(parts * reads),
            (uint)width,
            (uint)parts,
            Flag(areNeighbours),
            (uint)(areNeighbours ? node.ValueHeads / node.KeyHeads : node.KeyHeads)
        );
        int step = StepFor([
            ReadOf(node.Q),
            ReadOf(node.K),
            ReadOf(node.V),
            ReadOf(node.Write),
            ReadOf(node.Decay),
            WriteTo(node.State),
            WriteTo(result),
        ]);

        // The rows of a text go one after the other, so what is too much for one submission is cut by heads. All texts together
        // have no more rows than the result.
        double headWork = 4.0 * width * width * result.Rows;
        int mostHeads = (int)Math.Clamp(_backend.MostWork / headWork, 1, MostGroups / groupsPerHead);
        for (int first = 0; first < node.ValueHeads; first += mostHeads)
        {
            int firstHead = first,
                heads = Math.Min(mostHeads, node.ValueHeads - first);
            AddCalls(
                shader,
                texts,
                rowsPerGroup: 1,
                groupsPerRow: (uint)(heads * groupsPerHead),
                workPerRow: (long)(headWork * heads / texts.Capacity) + 1,
                step,
                firstText =>
                    new PushConstants()
                        .Add(q)
                        .Add(k)
                        .Add(v)
                        .Add(write)
                        .Add(decay)
                        .Add(At(node.Rates))
                        .Add(cells)
                        .Add(At(node.Runs))
                        .Add(y)
                        .Add(firstText)
                        .Add((uint)firstHead)
                        .Add(q.Words)
                        .Add(k.Words)
                        .Add(v.Words)
                        .Add(write.Words)
                        .Add(decay.Words)
                        .Add(cells.Words)
                        .Add(y.Words)
            );
        }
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
        bool isInHalves = node.Keys.Type == TensorType.F16;
        int most = Math.Min(node.Keys.Rows, node.Table?.Rows ?? int.MaxValue),
            step = StepFor([ReadOf(node.Q), ReadOf(node.Keys), ReadOf(node.Values), WriteTo(result)]);
        int sharedRows = node.Table is null && result.Rows > MostSharedRows ? SharedRowsFor(node.HeadWidth, isInHalves) : 0;
        KeySharing? sharing = sharedRows > 0 ? new(node.Origins ?? node.Ranges, sharedRows, node.Heads) : null;
        int parts = KeyPartsFor(node.HeadWidth);
        AddCalls(
            new ShaderVariant(
                "attention",
                (uint)(parts * KeysPerPart),
                (uint)node.HeadWidth,
                Flag(isInHalves),
                Flag(node.Table is not null),
                (uint)parts,
                Flag(node.Origins is not null)
            ),
            result.Axis!,
            rowsPerGroup: 1,
            groupsPerRow: (uint)node.Heads,
            workPerRow: 2L * most * result.Columns,
            step,
            Push,
            sharing is null ? null : new KeyChoice(sharing, AreShared: false)
        );
        if (sharing is not null)
            AddCalls(
                new ShaderVariant(
                    "attention_shared",
                    (uint)(SharedLanes * (sharedRows / SharedOwnRows)),
                    (uint)node.HeadWidth,
                    Flag(isInHalves),
                    (uint)sharedRows,
                    SharedOwnRows,
                    Flag(node.Origins is not null)
                ),
                result.Axis!,
                rowsPerGroup: sharedRows,
                groupsPerRow: (uint)node.Heads,
                workPerRow: 2L * most * result.Columns,
                step,
                Push,
                new KeyChoice(sharing, AreShared: true)
            );

        PushConstants Push(uint first) =>
            new PushConstants()
                .Add(q)
                .Add(keys)
                .Add(values)
                .Add(At(node.Ranges))
                .Add(node.Table is null ? null : At(node.Table))
                .Add(node.Origins is null ? null : At(node.Origins))
                .Add(y)
                .Add(CountOf(result.Axis!))
                .Add(first)
                .Add(q.Words)
                .Add(keys.Words)
                .Add(values.Words)
                .Add(y.Words)
                .Add((uint)(node.Heads / node.KeyValueHeads))
                .Add(node.Scale);
    }

    // A group keeps the head of the query, and for each part a head of sums.
    private static int KeyPartsFor(int headWidth)
    {
        int parts = MostKeyParts;
        while (16L * ((headWidth + 3) / 4 * (parts + 1) + KeysPerPart * parts) > LeastGroupMemory)
            parts /= 2;
        return parts;
    }

    // The rows of a group that shares its keys, or none when the group does not fit into the card. It keeps the heads of the
    // queries, those of a part of the keys, a score for each row and key, and five numbers for each row.
    private int SharedRowsFor(int headWidth, bool isInHalves)
    {
        int reads = headWidth / 4,
            held = isInHalves ? reads / 2 : reads;
        if (headWidth % 4 != 0 || reads % SharedLanes != 0)
            return 0;
        for (int rows = MostSharedRows; rows >= SharedOwnRows; rows /= 2)
        {
            long bytes = 16L * (rows * reads + KeysPerPart * held) + sizeof(float) * rows * (KeysPerPart + 5);
            if (bytes <= _backend.GroupMemory)
                return rows;
        }

        return 0;
    }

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
        AddCalls(shader, axis, rowsPerGroup, groupsPerRow, workPerRow, StepFor(accesses), push);
    }

    // The first step in which a call can work with these places.
    private int StepFor(Access[] accesses)
    {
        int step = 0;
        foreach ((Access earlier, int itsStep) in _accesses)
        {
            if (itsStep >= step && accesses.Any(access => access.Conflicts(earlier)))
                step = itsStep + 1;
        }

        _accesses.AddRange(accesses.Select(access => (access, step)));
        return step;
    }

    // Step after step, and in parts that the card does not work on for too long.
    private Dispatch[][] MakeSubmissions()
    {
        List<List<Dispatch>> submissions =
        [
            [],
        ];
        double submitted = 0;
        int last = 0;
        foreach ((Dispatch call, int step, double work) in _calls.OrderBy(call => call.Step))
        {
            if (submissions[^1].Count > 0 && submitted + work > _backend.MostWork)
            {
                submissions.Add([]);
                submitted = 0;
            }

            submitted += work;
            submissions[^1].Add(call with { WaitsForEarlier = step != last });
            last = step;
        }

        return [.. submissions.Select(calls => calls.ToArray())];
    }

    private void AddCalls(
        ShaderVariant shader,
        GraphAxis axis,
        int rowsPerGroup,
        uint groupsPerRow,
        long workPerRow,
        int step,
        Func<uint, PushConstants> push,
        KeyChoice? choice = null
    )
    {
        if (groupsPerRow > MostGroups)
            throw new NotSupportedException($"A row of '{axis.Name}' is too long for the graphics card's backend.");
        double groupWork = (double)workPerRow * rowsPerGroup;
        long mostRows = (long)Math.Clamp(_backend.MostWork / groupWork, 1, MostGroups) * rowsPerGroup;
        for (long first = 0; first < axis.Capacity; first += mostRows)
        {
            int rows = (int)Math.Min(mostRows, axis.Capacity - first);
            _calls.Add(
                (
                    new Dispatch(shader, push((uint)first), axis, (int)first, rows, rowsPerGroup, groupsPerRow, choice),
                    step,
                    (double)workPerRow * rows
                )
            );
        }
    }

    // Inputs, weights, states and constants.
    private void PlaceGiven(GraphValue value)
    {
        switch (value.Kind)
        {
            case GraphValueKind.Constant or GraphValueKind.Weight or GraphValueKind.State when _weights is null:
                _places[value.Index] = new Place(PlaceKind.Fixed, 0, VulkanRows.WordsOf(value.Type, value.Columns));
                break;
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
                VulkanState state = _backend.Own(_states![value.Name]);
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

    private VulkanWeight WeightOf(GraphValue value) => _backend.Own(_weights![value.Name]);

    private Place ScalesOf(GraphValue value) => new(PlaceKind.Fixed, _weights is null ? 0 : WeightOf(value).Scales, 1);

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
            TensorType.BF16 => "_brains",
            TensorType.F32 => "_floats",
            _ => "_blocks",
        };

    // The constant that names a block type, behind as many as there are before it; the shaders of other types have none.
    private static IEnumerable<uint> FormatOf(TensorType type, int before) =>
        VulkanRows.IsGrouped(type) ? [.. new uint[FormatConstant - before], VulkanRows.FormatOf(type)] : [];

    private static int PartsOf(int columns) => (columns + ProductShape.PartColumns - 1) / ProductShape.PartColumns;

    private static uint FunctionOf(Unary node) =>
        node.Kind switch
        {
            UnaryKind.Swish => SwishFunction,
            UnaryKind.Gelu => GeluFunction,
            UnaryKind.Tanh => TanhFunction,
            UnaryKind.GeluTanh => GeluTanhFunction,
            UnaryKind.Sigmoid => SigmoidFunction,
            _ => throw new NotSupportedException(
                $"Unary '{node.Name}': the graphics card's backend does not know the function {node.Kind}."
            ),
        };

    private static uint Flag(bool value) => value ? 1u : 0;

    private static uint GroupsFor(int columns, int perGroup) => (uint)(((long)columns + perGroup - 1) / perGroup);

    private static long RoundUp(long bytes) => (bytes + VulkanMemory.Alignment - 1) & -VulkanMemory.Alignment;

    private bool IsView(GraphNode node, out Slice slice)
    {
        slice = (node as Slice)!;
        return slice is not null && slice.Start % 4 == 0 && !_graph.Outputs.Contains(slice.Result!);
    }

    private void FindSteps()
    {
        // The first step after the one that made a value, or after the last one that changed a state.
        int[] made = new int[_graph.Values.Count];
        int[] read = new int[_graph.Values.Count];
        foreach ((int i, GraphNode node) in _graph.Nodes.Index())
        {
            int step = node.Operands.Select(operand => made[operand.Index]).DefaultIfEmpty().Max();
            GraphValue? written = node.Written;
            if (written is not null)
                step = Math.Max(step, Math.Max(made[written.Index], read[written.Index]));
            _steps[i] = step;
            if (written is not null)
                made[written.Index] = step + 1;
            if (node.Result is { } result)
                made[result.Index] = IsView(node, out _) ? step : step + 1;
            foreach (GraphValue operand in node.Operands)
                read[operand.Index] = Math.Max(read[operand.Index], step + 1);
        }
    }

    // For each result the last step that reads it or a view of it.
    private int[] FindLastSteps()
    {
        int[] last = new int[_graph.Values.Count];
        int[] owner = [.. Enumerable.Range(0, last.Length)];
        foreach ((int i, GraphNode node) in _graph.Nodes.Index())
        {
            foreach (GraphValue operand in node.Operands)
                last[owner[operand.Index]] = Math.Max(last[owner[operand.Index]], _steps[i]);
            if (IsView(node, out Slice slice))
                owner[slice.Result!.Index] = owner[slice.X.Index];
            else if (node.Result is { } result)
                last[result.Index] = _steps[i];
        }

        foreach (GraphValue output in _graph.Outputs)
            last[owner[output.Index]] = int.MaxValue;
        return last;
    }
}
