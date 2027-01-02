using System.Runtime.InteropServices;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Running;

/// <summary>A tiny language model with random weights, most of whose layers are recurrent.</summary>
internal static class RecurrentLanguage
{
    internal const string Id = "recurrent";

    private const int Rows = 96;

    internal static TransformerSpec Spec { get; } = CreateSpec();

    internal static GenerationModel Model(IComputeBackend backend, GenerationSizes sizes) =>
        new(
            new LocalModelInfo(Id, Id, 1, Spec.Decoder!.Layers, Spec.Positions, "F32", HasChatTemplate: false),
            Spec,
            sizes,
            backend,
            Weights(),
            whyFewer: null,
            progress: null,
            TestContext.Current.CancellationToken
        );

    internal static WeightSet Weights()
    {
        WeightNeed[] needs = [.. new TransformerBuilder(Spec).Needs()];
        return new WeightSet(
            new RandomWeights(needs),
            new NameMap(needs.DistinctBy(need => LineOf(need.Name)).ToDictionary(need => LineOf(need.Name), StoredName)),
            needs,
            WeightForm.Bytes,
            outputTokens: null
        );
    }

    private static string[] StoredName(WeightNeed need) => [LineOf(need.Name).Replace("blk.N.", "blk.{N}.")];

    private static string LineOf(string name) =>
        name.Split('.') is ["dec", "blk", _, .. var rest] ? $"dec.blk.N.{string.Join('.', rest)}" : name;

    private static TransformerSpec CreateSpec()
    {
        LayerSpec recurrent = new([], Window: 0) { Kind = LayerKind.Recurrent },
            attention = new([1, 0.3f, 0.1f, 0.01f], Window: 0);
        return new TransformerSpec
        {
            Architecture = Id,
            Width = 32,
            Decoder = new StackSpec(Layers: 4, Heads: 2, FeedForward: 48),
            Language = new LanguageSpec(
                KeyValueHeads: 1,
                HeadWidth: 8,
                HeadNorm.BeforeRotation,
                HasBiases: false,
                1 / MathF.Sqrt(8),
                [recurrent, recurrent, attention, recurrent]
            )
            {
                Recurrent = new RecurrentSpec(KeyHeads: 2, ValueHeads: 4, HeadWidth: 8, Taps: 4, HeadSharing.Neighbours),
            },
            Activation = Activation.Swish,
            Epsilon = 1e-6f,
            TokenRows = Rows,
            EmbeddingScale = 1,
            Positions = 1 << 20,
        };
    }

    private sealed class RandomWeights : IWeightContainer
    {
        private readonly byte[] _bytes;

        internal RandomWeights(IEnumerable<WeightNeed> needs)
        {
            Random random = new(7);
            List<float> numbers = [];
            Dictionary<string, WeightEntry> entries = new(StringComparer.Ordinal);
            foreach (WeightNeed need in needs)
            {
                int count = need.Rows * need.Columns;
                int[] shape = need.Use == WeightUse.Vector ? [count] : [need.Rows, need.Columns];
                entries.Add(
                    need.Name,
                    new WeightEntry(TensorType.F32, shape, numbers.Count * sizeof(float), count * sizeof(float))
                );
                for (int i = 0; i < count; i++)
                    numbers.Add(
                        need.Name.EndsWith("ssm_rates", StringComparison.Ordinal) ? -0.05f - random.NextSingle() / 5
                        : need.Name.Contains("norm", StringComparison.Ordinal) ? 0.5f + random.NextSingle()
                        : random.NextSingle() - 0.5f
                    );
            }

            _bytes = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(numbers)).ToArray();
            Weights = entries;
        }

        public IReadOnlyDictionary<string, WeightEntry> Weights { get; }

        public ReadOnlySpan<byte> Slice(WeightEntry entry, long offset, int length) =>
            _bytes.AsSpan((int)(entry.Offset + offset), length);

        public void Dispose() { }
    }
}
