using System.Buffers;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu;

/// <summary>
/// Makes a plan from a graph: finds a place for every value and a step for every node. Results share the scratch memory as soon
/// as no later node reads them. A slice is no step but a view of the rows it is taken from, unless the host reads it.
/// </summary>
internal sealed unsafe class CpuPlanBuilder
{
    private const int FewRows = 4;
    private const int Alignment = 64;

    private readonly CpuBackend _backend;
    private readonly ComputeGraph _graph;
    private readonly IReadOnlyDictionary<string, IComputeWeight> _weights;
    private readonly IReadOnlyDictionary<string, IComputeState> _states;
    private readonly ValuePlace[] _places;
    private readonly int _threads;
    private readonly List<NativeBlock> _shared = [];
    private readonly List<MemoryHandle> _constants = [];

    // The scratch memory in use at the node that is being placed, in the order of the addresses.
    private readonly List<(long Start, long End, int LastNode)> _live = [];
    private long _scratchBytes;

    internal CpuPlanBuilder(
        CpuBackend backend,
        ComputeGraph graph,
        IReadOnlyDictionary<string, IComputeWeight> weights,
        IReadOnlyDictionary<string, IComputeState> states
    )
    {
        _backend = backend;
        _graph = graph;
        _weights = weights;
        _states = states;
        _places = new ValuePlace[graph.Values.Count];
        int mostRows = graph.Nodes.Max(node => (node.Result ?? ((StoreRows)node).X).Rows);
        _threads = mostRows <= FewRows ? backend.GenerationThreads : backend.Team.Threads;
    }

    internal CpuPlan Build()
    {
        PlanMemory memory = new(PlaceInputs(), _shared, _constants);
        try
        {
            foreach (GraphValue value in _graph.Values)
                PlaceGiven(value);
            int[] lastNodes = FindLastNodes();
            List<CpuStep> steps = [];
            for (int i = 0; i < _graph.Nodes.Count; i++)
            {
                GraphNode node = _graph.Nodes[i];
                if (IsView(node, out Slice slice))
                {
                    ValuePlace whole = _places[slice.X.Index];
                    _places[slice.Result!.Index] = whole with
                    {
                        Value = slice.Result,
                        Start = whole.Start + slice.Start * sizeof(float),
                    };
                    continue;
                }

                if (node.Result is { } result)
                {
                    nint start = Reserve((long)result.Rows * result.Columns * sizeof(float), i, lastNodes[result.Index]);
                    _places[result.Index] = new ValuePlace(result, start, IsScratch: true, result.Columns);
                }

                steps.Add(MakeStep(node, i));
            }

            return new CpuPlan(_backend, _graph, [.. steps], _places, memory, _scratchBytes, _threads);
        }
        catch
        {
            memory.Release();
            throw;
        }
    }

    private CpuStep MakeStep(GraphNode node, int index)
    {
        switch (node)
        {
            case GetRows get:
                CpuWeight? table = get.Weight.Kind == GraphValueKind.Weight ? WeightOf(get.Weight) : null;
                return new GetRowsStep(At(get.Ids), At(get.Weight), table, get.Scale, At(node.Result!));
            case Product product:
                CpuWeight weight = WeightOf(product.Weight);
                ValuePlace? bias = product.Bias is null ? null : At(product.Bias);
                if (weight is BytePanels bytes)
                {
                    long quantized = ByteProductStep.ScratchBytes(product.X.Rows, product.X.Columns);
                    nint scratch = Reserve(quantized, index, index);
                    return new ByteProductStep(product, At(product.X), bytes, bias, scratch, At(node.Result!));
                }

                if (weight is BlockPanels blocks)
                {
                    long quantized = BlockProductStep.ScratchBytes(product.X.Rows, blocks.BlocksPerPanel);
                    nint scratch = Reserve(quantized, index, index);
                    return new BlockProductStep(product, At(product.X), blocks, bias, scratch, At(node.Result!));
                }

                float* panels = ((FloatWeight)weight).RequirePanels();
                Share(weight.Blocks);
                return new FloatProductStep(product, At(product.X), panels, bias, At(node.Result!));
            case AddNormalize sum:
                return new AddNormalizeStep(At(sum.X), At(sum.Y), At(sum.Gamma), At(sum.Beta), sum.Epsilon, At(node.Result!));
            case Normalize normalize:
                return new NormalizeStep(normalize, At(normalize.X), At(normalize.Weight), At(node.Result!));
            case Add add:
                return new CombineStep(add, At(add.A), At(add.B), At(node.Result!));
            case Multiply multiply:
                return new CombineStep(multiply, At(multiply.A), At(multiply.B), At(node.Result!));
            case Unary unary:
                return new UnaryStep(unary, At(unary.X), At(node.Result!));
            case Rotate rotate:
                nint turns = Reserve(RotateStep.ScratchBytes(rotate.TurnedWidth, _threads), index, index);
                return new RotateStep(
                    rotate,
                    At(rotate.X),
                    At(rotate.Positions),
                    At(rotate.Frequencies),
                    turns,
                    At(node.Result!)
                );
            case Slice slice:
                return new SliceStep(At(slice.X), slice.Start, At(node.Result!));
            case SelectRows select:
                return new SelectRowsStep(At(select.X), At(select.Indexes), At(node.Result!));
            case StoreRows store:
                return new StoreRowsStep(At(store.State), At(store.X), At(store.Targets));
            case Convolve convolve:
                nint zeros = Reserve((long)convolve.X.Columns * sizeof(float), index, index);
                float* taps = ((FloatWeight)WeightOf(convolve.Weight)).RequirePanels();
                Share(WeightOf(convolve.Weight).Blocks);
                return new ConvolveStep(
                    convolve,
                    At(convolve.X),
                    taps,
                    At(convolve.State),
                    At(convolve.Runs),
                    zeros,
                    At(node.Result!)
                );
            case DeltaRule rule:
                nint factors = Reserve((long)rule.Decay.Rows * rule.ValueHeads * sizeof(float), index, index);
                return new DeltaRuleStep(
                    rule,
                    At(rule.Q),
                    At(rule.K),
                    At(rule.V),
                    At(rule.Write),
                    At(rule.Decay),
                    At(rule.Rates),
                    At(rule.State),
                    At(rule.Runs),
                    factors,
                    At(node.Result!)
                );
            case Attention attention:
                if (attention.Keys.Type != attention.Values.Type)
                    throw new NotSupportedException(
                        $"Attention '{node.Name}': the processor's backend needs keys and values of one type."
                    );
                nint scores = Reserve(AttentionStep.ScratchBytes(attention, _threads), index, index);
                return new AttentionStep(
                    attention,
                    At(attention.Q),
                    At(attention.Keys),
                    At(attention.Values),
                    At(attention.Ranges),
                    attention.Table is null ? null : At(attention.Table),
                    scores,
                    At(node.Result!)
                );
            default:
                throw new NotSupportedException($"The processor's backend does not know {node.GetType().Name} '{node.Name}'.");
        }
    }

    private ValuePlace At(GraphValue value) => _places[value.Index];

    private CpuWeight WeightOf(GraphValue value) => _backend.Own(_weights[value.Name]);

    private NativeBlock? PlaceInputs()
    {
        GraphValue[] inputs = [.. _graph.Values.Where(value => value.Kind == GraphValueKind.Input)];
        Int128 bytes = 0;
        foreach (GraphValue input in inputs)
            bytes += InputBytes(input);
        if (bytes == 0)
            return null;

        var block = NativeBlock.Allocate(bytes, "the inputs of a graph");
        byte* start = block.Pointer;
        foreach (GraphValue input in inputs)
        {
            _places[input.Index] = new ValuePlace(input, (nint)start, IsScratch: false, input.Columns);
            start += InputBytes(input);
        }

        return block;
    }

    private static long InputBytes(GraphValue input) => RoundUp((long)input.Rows * input.Columns * sizeof(float));

    // Weights, states and constants. The panels of a weight have no place, since only steps that know them read them.
    private void PlaceGiven(GraphValue value)
    {
        switch (value.Kind)
        {
            case GraphValueKind.Constant:
                MemoryHandle pinned = value.Data.Pin();
                _constants.Add(pinned);
                _places[value.Index] = new ValuePlace(value, (nint)pinned.Pointer, IsScratch: false, value.Columns);
                break;
            case GraphValueKind.Weight:
                CpuWeight weight = WeightOf(value);
                Share(weight.Blocks);
                nint row = weight is FloatWeight { IsOneRow: true } vector ? (nint)vector.Row : 0;
                _places[value.Index] = new ValuePlace(value, row, IsScratch: false, value.Columns);
                break;
            case GraphValueKind.State:
                CpuState state = _backend.Own(_states[value.Name]);
                Share([state.Block]);
                _places[value.Index] = new ValuePlace(value, (nint)state.Rows, IsScratch: false, value.Columns);
                break;
        }
    }

    private void Share(IEnumerable<NativeBlock> blocks)
    {
        foreach (NativeBlock block in blocks)
        {
            bool isTaken = false;
            block.DangerousAddRef(ref isTaken);
            _shared.Add(block);
        }
    }

    private bool IsView(GraphNode node, out Slice slice)
    {
        slice = (node as Slice)!;
        return slice is not null && !_graph.Outputs.Contains(slice.Result!);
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

    // The first gap that is large enough and stays free from this node to the last one.
    private nint Reserve(long bytes, int node, int lastNode)
    {
        bytes = RoundUp(bytes);
        _live.RemoveAll(part => part.LastNode < node);
        long start = 0;
        int place = 0;
        while (place < _live.Count && _live[place].Start - start < bytes)
            start = _live[place++].End;
        _live.Insert(place, (start, start + bytes, lastNode));
        _scratchBytes = Math.Max(_scratchBytes, start + bytes);
        return (nint)start;
    }

    private static long RoundUp(long bytes) => (bytes + Alignment - 1) & -Alignment;
}
