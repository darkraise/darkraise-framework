using Darkraise.Inference;
using Darkraise.Inference.Compute;

namespace Darkraise.Tests.Inference.Compute;

/// <summary>A backend that refuses to load, so a test sees what was asked of it before anything was loaded.</summary>
internal sealed class FakeBackend(string name, string? whyTooLarge = null, string? fallbackReason = null) : IComputeBackend
{
    public ComputeDevice Device { get; } = new(name, "fake", "", fallbackReason);

    public bool IsDisposed { get; private set; }

    public ModelMemory? Asked { get; private set; }

    public string? WhyTooLarge(IReadOnlyList<WeightRequest> weights, IReadOnlyList<StateRequest> states)
    {
        Asked = new ModelMemory(weights, states);
        return whyTooLarge;
    }

    public IComputeWeight LoadWeight(WeightRequest request, IWeightSource source) => throw new NotSupportedException();

    public IComputeState CreateState(StateRequest request) => throw new NotSupportedException();

    public void CopyRows(IComputeState state, ReadOnlySpan<RowCopy> copies) => throw new NotSupportedException();

    public IComputePlan Compile(
        ComputeGraph graph,
        IReadOnlyDictionary<string, IComputeWeight> weights,
        IReadOnlyDictionary<string, IComputeState> states
    ) => throw new NotSupportedException();

    public void Dispose() => IsDisposed = true;
}

/// <summary>The inputs of a plan, which cannot run.</summary>
internal sealed class FakePlan(ComputeGraph graph) : IComputePlan
{
    private readonly Dictionary<GraphValue, int[]> _integers = graph
        .Values.Where(v => v is { Kind: GraphValueKind.Input, Type: TensorType.I32 })
        .ToDictionary(v => v, v => new int[v.Rows * v.Columns]);

    public Span<int> Integers(GraphValue input) => _integers[input];

    public Span<float> Floats(GraphValue input) => throw new NotSupportedException();

    public void Run(ReadOnlySpan<AxisCount> rows, CancellationToken cancellationToken) => throw new NotSupportedException();

    public ReadOnlySpan<float> Read(GraphValue output) => throw new NotSupportedException();

    public void Dispose() { }
}

internal sealed class FakeWeight(WeightRequest request) : IComputeWeight
{
    public WeightRequest Request { get; } = request;

    public void Dispose() { }
}

internal sealed class FakeState(StateRequest request) : IComputeState
{
    public StateRequest Request { get; } = request;

    public void Dispose() { }
}
