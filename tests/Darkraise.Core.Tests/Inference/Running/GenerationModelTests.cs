using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Running;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Tests.Inference.Compute;

namespace Darkraise.Tests.Inference.Running;

public sealed class GenerationModelTests
{
    [Theory]
    [InlineData(4, null, 128, 4, 128)]
    [InlineData(4, null, 262_144, 4, 4096)]
    [InlineData(1, 8000, 262_144, 1, 8000)]
    public void The_context_is_that_of_the_model_and_bounded(int sequences, int? asked, int positions, int texts, int context)
    {
        GenerationSizes sizes = GenerationSizes.For(sequences, asked, positions);

        Assert.Equal((texts, context, texts * context), (sizes.Sequences, sizes.ContextLength, sizes.CacheRows));
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(513, null)]
    [InlineData(1, 0)]
    [InlineData(1, 10_000_001)]
    [InlineData(512, 10_000_000)]
    public void Sizes_that_cannot_be_are_refused(int sequences, int? context) =>
        Assert.Throws<ArgumentException>(() => GenerationSizes.For(sequences, context, 10_000_000));

    [Theory]
    [InlineData(8 * 128, 8, false)]
    [InlineData(5 * 128, 4, true)]
    [InlineData(128, 1, true)]
    [InlineData(1, 1, true)]
    public void Too_small_a_memory_halves_the_texts(int rows, int expected, bool isFewer)
    {
        using StoredModel stored = DecoderCorpus.Open(DecoderCorpus.PathOf("llama3", isGguf: true));
        using SmallBackend backend = new(rows);

        (GenerationSizes sizes, string? why) = GenerationModel.Fit(
            stored.Graphs,
            GenerationSizes.For(8, null, stored.Spec.Positions),
            backend,
            stored.Weights(WeightForm.AsStored, outputTokens: null)
        );

        Assert.Equal((expected, 128), (sizes.Sequences, sizes.ContextLength));
        // One text needs no question.
        ComputeGraph largest = Assert.Single(backend.Asked!.Graphs);
        Assert.Equal([512, Math.Max(expected, 2)], largest.Axes.Select(axis => axis.Capacity));
        Assert.Equal(
            isFewer ? $"There is room for {rows} rows. That is with 8 texts at the same time, so {expected} can run." : null,
            why
        );
    }

    [Fact]
    public async Task A_file_is_loaded_and_answers()
    {
        string path = DecoderCorpus.PathOf("qwen3", isGguf: true);
        using GenerationRunner runner = Load(
            path,
            new LanguageModelOptions
            {
                MaxSequences = 2,
                ContextLength = 100,
                GenerationThreads = 1,
                Threads = 2,
            }
        );

        GenerationResult result = (await runner.AnswerAsync(new GenerationPrompt([5, 6, 7]), new() { MaxTokens = 4 })).Result;

        Assert.Null(result.Error);
        Assert.Equal(("CPU", "qwen3", 100), (runner.Device.Backend, runner.Info.Architecture, runner.ContextLength));
        Assert.Null(runner.Device.FallbackReason);
    }

    [Fact]
    public void Another_model_or_vocabulary_is_refused()
    {
        UnsupportedFormatException other = Assert.Throws<UnsupportedFormatException>(() =>
            Load(MarianCorpus.Folder("base", "int8"), new LanguageModelOptions())
        );
        Assert.Contains("MarianTranslator", other.Message);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Load(DecoderCorpus.PathOf("llama", isGguf: false), new LanguageModelOptions { Threads = -1 })
        );
    }

    private static GenerationRunner Load(string path, LanguageModelOptions options) =>
        GenerationRunner.Load(path, _ => TinyLanguage.Tokenizer, options, progress: null, TestContext.Current.CancellationToken);

    private sealed class SmallBackend(int rows) : IComputeBackend
    {
        private readonly FakeBackend _inner = new("small");

        public ComputeDevice Device => _inner.Device;

        internal ModelMemory? Asked { get; private set; }

        public string? WhyTooLarge(ModelMemory memory)
        {
            Asked = memory;
            return WhyTooLarge(memory.Weights, memory.States);
        }

        public string? WhyTooLarge(IReadOnlyList<WeightRequest> weights, IReadOnlyList<StateRequest> states) =>
            states[0].Rows <= rows ? null : $"There is room for {rows} rows.";

        public IComputeWeight LoadWeight(WeightRequest request, IWeightSource source) => _inner.LoadWeight(request, source);

        public IComputeState CreateState(StateRequest request) => _inner.CreateState(request);

        public void CopyRows(IComputeState state, ReadOnlySpan<RowCopy> copies) => _inner.CopyRows(state, copies);

        public IComputePlan Compile(
            ComputeGraph graph,
            IReadOnlyDictionary<string, IComputeWeight> weights,
            IReadOnlyDictionary<string, IComputeState> states
        ) => _inner.Compile(graph, weights, states);

        public void Dispose() => _inner.Dispose();
    }
}
