using Darkraise.Inference.Compute;
using Darkraise.Inference.Vulkan;
using Darkraise.Inference.Vulkan.Device;
using Darkraise.Inference.Vulkan.Plans;
using Darkraise.Tests.Inference.Cpu;

namespace Darkraise.Tests.Inference.Vulkan;

/// <summary>
/// A graph of a test with random weights, run by a graphics card and by <see cref="PlainMachine"/> with the same inputs.
/// </summary>
internal sealed class VulkanModel : IDisposable
{
    private readonly Dictionary<string, IComputeWeight> _weights = [];
    private readonly Dictionary<string, IComputeState> _states = [];

    /// <param name="usesHalves">Whether large products compute with 16 bits, where the card can.</param>
    /// <param name="usesIntegers">Whether products with weights of 8 bits do, where the card can.</param>
    /// <param name="card">Null for the card of this machine.</param>
    internal VulkanModel(bool usesHalves = true, bool usesIntegers = true, VulkanDevice? card = null)
    {
        // Graphs as small as these would not share their keys by themselves.
        Backend = new VulkanBackend(card ?? RealCard.Open(), usesHalves, usesIntegers, fullGroups: 1);
        Plain = new PlainMachine { RoundsForBlocks = Backend.UsesIntegers };
    }

    internal Random Random { get; } = new(7);

    internal VulkanBackend Backend { get; }

    internal GraphBuilder Builder { get; } = new();

    internal PlainMachine Plain { get; }

    internal ComputeGraph? Graph { get; private set; }

    internal VulkanPlan? Plan { get; private set; }

    internal IReadOnlyDictionary<string, IComputeWeight> Weights => _weights;

    internal IReadOnlyDictionary<string, IComputeState> States => _states;

    internal GraphValue Weight(string name, TensorType type, int rows, int columns)
    {
        var weight = TestWeight.Random(name, type, rows, columns, Random);
        Plain.Weights.Add(name, Backend.UsesIntegers ? weight : weight.Divided());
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

    internal VulkanPlan Compile()
    {
        Graph = Builder.Build();
        Plan = (VulkanPlan)Backend.Compile(Graph, _weights, _states);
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
    /// <returns>The largest difference, in parts of the largest number of its row.</returns>
    internal float RunBoth(params AxisCount[] rows)
    {
        Plain.Run(Graph!);
        Plan!.Run(rows, TestContext.Current.CancellationToken);
        return Graph!.Outputs.Max(output => RequireNear(Plain.Read(output), Plan.Read(output), output));
    }

    private static float RequireNear(float[] expected, ReadOnlySpan<float> actual, GraphValue output)
    {
        const float tolerance = 1e-3f;
        Assert.Equal(expected.Length, actual.Length);
        float worst = 0;
        for (int first = 0; first < expected.Length; first += output.Columns)
        {
            // The plain Gelu has not enough digits for what is smaller.
            float largest = Math.Max(expected.Skip(first).Take(output.Columns).Max(Math.Abs), 1e-8f);
            for (int i = first; i < first + output.Columns; i++)
            {
                float off = Math.Abs(expected[i] - actual[i]) / largest;
                if (!(off <= tolerance))
                    Assert.Fail(
                        $"{output.Name}: row {first / output.Columns}, column {i - first} is {actual[i]:R}, expected {expected[i]:R}"
                    );
                worst = Math.Max(worst, off);
            }
        }

        return worst;
    }

    public void Dispose() => Backend.Dispose();
}
