using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu;

namespace Darkraise.Tests.Inference.Cpu;

/// <summary>
/// A graph of a test with random weights, run by the backend and by <see cref="PlainMachine"/> with the same inputs.
/// </summary>
internal sealed class CpuModel(int threads = 3, CpuKernels? kernels = null) : IDisposable
{
    private readonly Dictionary<string, IComputeWeight> _weights = [];
    private readonly Dictionary<string, IComputeState> _states = [];

    internal Random Random { get; } = new(7);

    internal CpuBackend Backend { get; } = new(threads, kernels: kernels);

    internal GraphBuilder Builder { get; } = new();

    internal PlainMachine Plain { get; } = new();

    internal ComputeGraph? Graph { get; private set; }

    internal IComputePlan? Plan { get; private set; }

    internal IReadOnlyDictionary<string, IComputeWeight> Weights => _weights;

    internal IReadOnlyDictionary<string, IComputeState> States => _states;

    internal GraphValue Weight(string name, TensorType type, int rows, int columns)
    {
        var weight = TestWeight.Random(name, type, rows, columns, Random);
        Plain.Weights.Add(name, weight);
        _weights.Add(name, Backend.LoadWeight(weight.Request, weight));
        return Builder.Weight(weight.Request);
    }

    internal GraphValue State(string name, TensorType type, int rows, int columns)
    {
        StateRequest request = new(name, type, rows, columns);
        Plain.States.Add(name, new float[rows * columns]);
        _states.Add(name, Backend.CreateState(request));
        return Builder.State(request);
    }

    internal float[] Numbers(int count, float range = 2) =>
        [.. Enumerable.Range(0, count).Select(_ => (Random.NextSingle() * 2 - 1) * range)];

    internal IComputePlan Compile()
    {
        Graph = Builder.Build();
        Plan = Backend.Compile(Graph, _weights, _states);
        return Plan;
    }

    internal void Set(GraphValue input, float[] numbers)
    {
        Plain.Set(input, numbers);
        numbers.CopyTo(Plan!.Floats(input));
    }

    internal void Set(GraphValue input, params int[] numbers)
    {
        Plain.Set(input, numbers);
        numbers.CopyTo(Plan!.Integers(input));
    }

    /// <summary>Runs both and compares every output.</summary>
    internal void RunBoth(params AxisCount[] rows) => RunBoth(1, rows);

    /// <summary>Runs both and compares every output, as if each had a number of the size <paramref name="least"/>.</summary>
    internal void RunBoth(float least, params AxisCount[] rows)
    {
        Plain.Run(Graph!);
        Plan!.Run(rows, CancellationToken.None);
        foreach (GraphValue output in Graph!.Outputs)
            AssertNear(Plain.Read(output), Plan.Read(output), output.Name, least);
    }

    internal static void AssertNear(float[] expected, ReadOnlySpan<float> actual, string name, float least = 1)
    {
        Assert.Equal(expected.Length, actual.Length);
        float tolerance = 1e-5f * Math.Max(least, expected.Max(Math.Abs));
        for (int i = 0; i < expected.Length; i++)
        {
            if (!(Math.Abs(expected[i] - actual[i]) <= tolerance))
                Assert.Fail($"{name}: number {i} is {actual[i]:R}, expected {expected[i]:R}");
        }
    }

    public void Dispose() => Backend.Dispose();
}
