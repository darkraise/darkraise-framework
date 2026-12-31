using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu;
using Darkraise.Inference.Quantization;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterCompute(List<Check> checks)
    {
        checks.Add(new("Inference/Compute", "a graph is recorded, and refused where it does not fit", Graph));
        checks.Add(new("Inference/Cpu", "a graph runs on threads and allocates nothing", Backend));
        checks.Add(new("Inference/Quantization", "a product of quantized rows is near the exact one", Quantization));
    }

    private static void Graph(CheckContext context)
    {
        GraphBuilder builder = new();
        GraphAxis tokens = builder.Axis("tokens", 8);
        GraphValue ids = builder.Input("ids", TensorType.I32, tokens, 1);
        GraphValue embedding = builder.Weight(new("token_embd", TensorType.I8Row, 100, 16));
        GraphValue x = builder.GetRows("token_embd", embedding, ids, 4);
        builder.Output(builder.Product("output", x, embedding));
        ComputeGraph graph = builder.Build();
        context.Require(
            graph.Weights is [{ Bytes: 100 * (16 + 4) }],
            $"the graph asks for {string.Join(", ", graph.Weights)}, expected one weight of 2,000 bytes"
        );

        int[] counts = new int[1];
        graph.CountRows([new(tokens, 5)], counts);
        context.Require(counts[0] == 5 && graph.Outputs[0].RowsIn(counts) == 5, $"the run has {counts[0]} rows, expected 5");

        string? message = null;
        try
        {
            builder.Product("wrong", x, builder.Weight(new("ffn", TensorType.F32, 4, 17)));
        }
        catch (ArgumentException e)
        {
            message = e.Message;
        }

        context.Require(
            message == "Product 'wrong': x has 16 columns, but the weight ffn has 17.",
            $"a product with the wrong width gave: {message ?? "nothing"}"
        );
    }

    // Every node of a translator, once with 8-bit rows and once with F32.
    private static void Backend(CheckContext context)
    {
        const int rows = 9,
            width = 32;
        Random random = new(5);
        using CpuBackend backend = new(3);
        Dictionary<string, IComputeWeight> weights = [];
        GraphBuilder builder = new();
        GraphAxis tokens = builder.Axis("tokens", rows);
        GraphValue ids = builder.Input("ids", TensorType.I32, tokens, 1),
            ranges = builder.Input("ranges", TensorType.I32, tokens, 2);
        GraphValue norm = Load("norm", 1, false);
        StateRequest cache = new("cache", TensorType.F16, rows, width);
        GraphValue x = builder.GetRows("embedding", Load("embedding", 50, true), ids, 2);
        foreach (bool quantize in new[] { true, false })
        {
            GraphValue y = builder.Product(
                $"ffn {quantize}",
                x,
                Load($"ffn {quantize}", 2 * width, quantize),
                null,
                Activation.Swish
            );
            x = builder.AddNormalize("norm", x, builder.Slice("half", y, width / 2, width), norm, norm, 1e-5f);
        }

        GraphValue state = builder.State(cache);
        builder.StoreRows("cache", state, x, ids);
        x = builder.Add("sum", x, builder.Attention("attention", x, state, state, ranges, ids, 4, 4, width / 4, 0.35f));
        GraphValue last = builder.SelectRows("last", x, ids);
        builder.Output(last);
        using IComputePlan plan = backend.Compile(
            builder.Build(),
            weights,
            new Dictionary<string, IComputeState> { ["cache"] = backend.CreateState(cache) }
        );
        for (int i = 0; i < rows; i++)
        {
            plan.Integers(ids)[i] = i;
            plan.Integers(ranges)[2 * i + 1] = i + 1;
        }

        plan.Run([new(tokens, rows)], CancellationToken.None);
        float[] first = plan.Read(last).ToArray();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
            plan.Run([new(tokens, rows)], CancellationToken.None);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        context.Require(allocated == 0, $"100 runs allocated {allocated} bytes, expected none");
        context.Require(first.All(float.IsFinite) && first.Distinct().Count() > rows * width / 2, "the results are no numbers");
        context.Require(plan.Read(last).SequenceEqual(first), "the same run gave other bits");
        context.Require(backend.Device.Details.Contains("3 threads"), $"the device is {backend.Device}");

        GraphValue Load(string name, int count, bool quantize)
        {
            WeightRequest stored = new(name, TensorType.F32, count, width);
            FloatSource source = new(random, count, width);
            RowQuantizer? quantizer = quantize ? new(stored, source) : null;
            WeightRequest request = quantizer?.Request ?? stored;
            weights[name] = backend.LoadWeight(request, (IWeightSource?)quantizer ?? source);
            return builder.Weight(request);
        }
    }

    private static void Quantization(CheckContext context)
    {
        const int inputs = 60,
            outputs = 20;
        FloatSource source = new(new Random(6), outputs, inputs);
        RowQuantizer quantizer = new(new("w", TensorType.F32, outputs, inputs), source);
        using CpuBackend backend = new(1);
        GraphBuilder builder = new();
        GraphAxis axis = builder.Axis("rows", 1);
        GraphValue x = builder.Input("x", TensorType.F32, axis, inputs);
        GraphValue y = builder.Product("y", x, builder.Weight(quantizer.Request));
        builder.Output(y);
        using IComputePlan plan = backend.Compile(
            builder.Build(),
            new Dictionary<string, IComputeWeight> { ["w"] = backend.LoadWeight(quantizer.Request, quantizer) },
            new Dictionary<string, IComputeState>()
        );
        for (int i = 0; i < inputs; i++)
            plan.Floats(x)[i] = MathF.Sin(i);
        plan.Run([new(axis, 1)], CancellationToken.None);

        for (int o = 0; o < outputs; o++)
        {
            float exact = 0;
            for (int i = 0; i < inputs; i++)
                exact += MathF.Sin(i) * source.Numbers[o * inputs + i];
            float off = MathF.Abs(plan.Read(y)[o] - exact);
            context.Require(off < 0.1f, $"output {o} is {off} from the exact product, expected less than 0.1");
        }
    }

    private sealed class FloatSource(Random random, int rows, int columns) : IWeightSource
    {
        internal float[] Numbers { get; } = [.. Enumerable.Range(0, rows * columns).Select(_ => random.NextSingle() * 2 - 1)];

        public void ReadRows(int firstRow, Span<byte> rows) =>
            MemoryMarshal
                .AsBytes(Numbers.AsSpan(firstRow * columns, rows.Length / (columns * sizeof(float)) * columns))
                .CopyTo(rows);

        public void ReadScales(int firstRow, Span<float> scales) => throw new NotSupportedException();
    }
}
