using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Running;

/// <summary>The inputs of a step of the decoder, with room for the rows it was asked for.</summary>
internal readonly ref struct DecoderInputs
{
    /// <summary>The tokens; -1 is what a translation starts from.</summary>
    internal required Span<int> Ids { get; init; }

    /// <summary>The place of each token in its translation.</summary>
    internal required Span<int> Positions { get; init; }

    /// <summary>The cache row that each one gets, no two the same.</summary>
    internal required Span<int> CacheRows { get; init; }

    /// <summary>For each the place in <see cref="Table"/> where its translation starts, and the rows, its own included.</summary>
    internal required Span<int> Ranges { get; init; }

    /// <summary>The cache rows of the translations.</summary>
    internal required Span<int> Table { get; init; }

    /// <summary>For each the first row of its text among those that <see cref="SequenceModel.Encode"/> read, and their number.</summary>
    internal required Span<int> SourceRanges { get; init; }
}

/// <summary>
/// A model that is loaded on its backend: reads texts, and gives the logits of what can follow in their translations. One
/// thread uses it.
/// </summary>
internal sealed class SequenceModel : IDisposable
{
    /// <summary>The most tokens of a translation, whatever its limit is.</summary>
    internal const int MostTokens = 512;

    // For the processor; a backend of another BatchFactor gets more texts and rows of the cache.
    private const int MostTexts = 32;
    private const int LeastCacheRows = 16_384;
    private const int LeastSourceRows = 4096;

    private readonly IComputeBackend _backend;
    private readonly TransformerBuilder _graphs;
    private readonly IReadOnlyDictionary<string, WeightRequest> _requests;
    private readonly Dictionary<string, IComputeWeight> _weights = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IComputeState> _states = new(StringComparer.Ordinal);
    private readonly Dictionary<int, (EncoderGraph Graph, IComputePlan Plan)> _encoders = [];
    private readonly Dictionary<int, (DecoderGraph Graph, IComputePlan Plan)> _decoders = [];

    private SequenceModel(
        StoredModel stored,
        IReadOnlyList<int> outputTokens,
        Selection? selection,
        SearchSizes sizes,
        IComputeBackend backend,
        WeightSet weights,
        CancellationToken cancellationToken
    )
    {
        _backend = backend;
        _graphs = stored.Graphs;
        _requests = weights.Requests;
        Info = stored.Info;
        OutputTokens = outputTokens;
        Sizes = sizes;
        Selection = selection;
        foreach ((WeightRequest request, IWeightSource source) in weights.Sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _weights.Add(request.Name, backend.LoadWeight(request, source));
        }

        foreach (StateRequest state in _graphs.States(sizes.CacheRows, sizes.SourceRows))
            _states.Add(state.Name, backend.CreateState(state));
    }

    internal LocalModelInfo Info { get; }

    internal ComputeDevice Device => _backend.Device;

    /// <summary>The token of each column of the logits.</summary>
    internal IReadOnlyList<int> OutputTokens { get; }

    internal SearchSizes Sizes { get; }

    /// <summary>Which logits <see cref="Decode"/> gives; null for all.</summary>
    internal Selection? Selection { get; }

    /// <summary>Loads a model.</summary>
    /// <param name="stored">Its files, which are not needed afterwards.</param>
    /// <param name="outputTokens">The tokens that a translation may have, each once.</param>
    /// <param name="beams">The translations of a text that are followed at the same time.</param>
    /// <param name="options">What it runs on.</param>
    /// <param name="cancellationToken">Ends the loading between two weights.</param>
    /// <param name="keptTokens">
    /// How many of the output tokens, from the first one on, the search has rules for. Their logits are always there.
    /// </param>
    /// <param name="expandsRows">Computes with F32 where the file has 8-bit rows, for comparisons without their rounding.</param>
    /// <exception cref="FileFormatException">The weights are not those of the network.</exception>
    /// <exception cref="ComputeDeviceException">The device is missing, or its memory is too small.</exception>
    internal static SequenceModel Load(
        StoredModel stored,
        IReadOnlyList<int> outputTokens,
        int beams,
        ModelLoadOptions options,
        CancellationToken cancellationToken,
        int keptTokens = 0,
        bool expandsRows = false
    )
    {
        int rows = stored.Spec.TokenRows;
        if (outputTokens.Count == 0 || outputTokens.Any(token => (uint)token >= (uint)rows))
            throw new MalformedFileException($"The vocabulary has tokens that are not among the {rows} rows of the model.");
        // All rows in their order are the token table itself, which need not be loaded a second time.
        bool hasAll = outputTokens.Count == rows && outputTokens.Select((token, i) => token == i).All(same => same);

        BackendChoice choice = BackendSelector.Open(options, (backend, quantize) =>
        {
            SearchSizes sizes = SizesFor(backend);
            WeightSet weights = MakeWeights(quantize);
            return new ModelMemory(
                [.. weights.Sources.Select(weight => weight.Request)],
                stored.Graphs.States(sizes.CacheRows, sizes.SourceRows)
            )
            {
                Graphs =
                [
                    stored.Graphs.Encoder(weights.Requests, sizes.SourceRows, sizes.SourceRows).Graph,
                    DecoderOf(
                        stored.Graphs,
                        weights.Requests,
                        sizes,
                        SelectionFor(backend, sizes),
                        sizes.Texts * sizes.Beams
                    ).Graph,
                ],
            };
        });
        try
        {
            return new SequenceModel(
                stored,
                outputTokens,
                SelectionFor(choice.Backend, SizesFor(choice.Backend)),
                SizesFor(choice.Backend),
                choice.Backend,
                MakeWeights(choice.QuantizeWeights),
                cancellationToken
            );
        }
        catch
        {
            choice.Backend.Dispose();
            throw;
        }

        SearchSizes SizesFor(IComputeBackend backend) =>
            SearchSizes.For(
                MostTexts * backend.BatchFactor,
                beams,
                stored.Spec.Positions,
                LeastCacheRows * backend.BatchFactor,
                LeastSourceRows
            );

        Selection? SelectionFor(IComputeBackend backend, SearchSizes sizes) =>
            backend.SelectsLargest ? Selection.For(outputTokens.Count, keptTokens, sizes.Beams) : null;

        WeightSet MakeWeights(bool quantize) =>
            stored.Weights(
                expandsRows ? WeightForm.Floats
                    : quantize ? WeightForm.Bytes
                    : WeightForm.AsStored,
                hasAll ? null : outputTokens
            );
    }

    /// <summary>Reads texts and keeps what the decoder needs of them, until another text gets their rows.</summary>
    /// <param name="sources">
    /// The tokens of each text and the first of its rows, which are at most <see cref="SearchSizes.SourceRows"/> together.
    /// </param>
    /// <param name="cancellationToken">Ends the run.</param>
    internal void Encode(IReadOnlyList<(int[] Tokens, int FirstRow)> sources, CancellationToken cancellationToken)
    {
        int rows = sources.Sum(source => source.Tokens.Length);
        int capacity = CapacityFor(rows, Sizes.SourceRows);
        if (!_encoders.TryGetValue(capacity, out (EncoderGraph Graph, IComputePlan Plan) encoder))
        {
            EncoderGraph graph = _graphs.Encoder(_requests, capacity, Sizes.SourceRows);
            encoder = (graph, _backend.Compile(graph.Graph, _weights, _states));
            _encoders.Add(capacity, encoder);
        }

        (EncoderGraph inputs, IComputePlan plan) = encoder;
        Span<int> ids = plan.Integers(inputs.Ids),
            positions = plan.Integers(inputs.Positions),
            ranges = plan.Integers(inputs.Ranges),
            targets = plan.Integers(inputs.Targets);
        int row = 0;
        foreach ((int[] source, int firstRow) in sources)
        {
            int first = row;
            for (int i = 0; i < source.Length; i++, row++)
            {
                ids[row] = source[i];
                positions[row] = i;
                ranges[2 * row] = first;
                ranges[2 * row + 1] = source.Length;
                targets[row] = firstRow + i;
            }
        }

        plan.Run([new AxisCount(inputs.Rows, rows)], cancellationToken);
    }

    /// <summary>The places where the inputs of a step go.</summary>
    /// <param name="rows">The tokens that the step reads.</param>
    internal DecoderInputs InputsFor(int rows)
    {
        (DecoderGraph graph, IComputePlan plan) = DecoderFor(rows);
        return new DecoderInputs
        {
            Ids = plan.Integers(graph.Ids),
            Positions = plan.Integers(graph.Positions),
            CacheRows = plan.Integers(graph.Targets),
            Ranges = plan.Integers(graph.Ranges),
            Table = plan.Integers(graph.Table),
            SourceRanges = plan.Integers(graph.SourceRanges),
        };
    }

    /// <summary>
    /// Reads the tokens of <see cref="InputsFor"/> and gives a row of logits for each, or what <see cref="Selection"/> has of
    /// them. They are valid until the next step.
    /// </summary>
    /// <param name="rows">As there.</param>
    /// <param name="history">The rows of the table.</param>
    /// <param name="cancellationToken">Ends the step.</param>
    internal Span<float> Decode(int rows, int history, CancellationToken cancellationToken)
    {
        (DecoderGraph graph, IComputePlan plan) = DecoderFor(rows);
        plan.Run([new AxisCount(graph.Rows, rows), new AxisCount(graph.History, history)], cancellationToken);
        return plan.Read(graph.Logits);
    }

    /// <summary>Runs work of the host on the threads that the backend has.</summary>
    internal void RunOnHost(int chunks, Action<int> body) => _backend.RunOnHost(chunks, body);

    public void Dispose() => _backend.Dispose();

    private (DecoderGraph Graph, IComputePlan Plan) DecoderFor(int rows)
    {
        int capacity = CapacityFor(rows, Sizes.Texts * Sizes.Beams);
        if (!_decoders.TryGetValue(capacity, out (DecoderGraph Graph, IComputePlan Plan) decoder))
        {
            DecoderGraph graph = DecoderOf(_graphs, _requests, Sizes, Selection, capacity);
            decoder = (graph, _backend.Compile(graph.Graph, _weights, _states));
            _decoders.Add(capacity, decoder);
        }

        return decoder;
    }

    private static DecoderGraph DecoderOf(
        TransformerBuilder graphs,
        IReadOnlyDictionary<string, WeightRequest> requests,
        SearchSizes sizes,
        Selection? selection,
        int capacity
    ) =>
        graphs.Decoder(
            requests,
            capacity,
            capacity * sizes.MostTokens,
            sizes.CacheRows,
            sizes.SourceRows,
            selection is null ? null : (selection.Kept, selection.Count)
        );

    private static int CapacityFor(int rows, int most) => Math.Min((int)BitOperations.RoundUpToPowerOf2((uint)rows), most);
}

/// <summary>How much a model can do at the same time.</summary>
/// <param name="Texts">The most texts.</param>
/// <param name="Beams">The translations of a text that are followed.</param>
/// <param name="MostTokens">The most tokens of a translation.</param>
/// <param name="CacheRows">The tokens of all translations together.</param>
/// <param name="SourceRows">The tokens of all texts together, and at least the most tokens of one.</param>
/// <param name="Positions">The most tokens of one text.</param>
internal sealed record SearchSizes(int Texts, int Beams, int MostTokens, int CacheRows, int SourceRows, int Positions)
{
    internal static SearchSizes For(int texts, int beams, int positions, int cacheRows, int sourceRows)
    {
        int tokens = Math.Min(SequenceModel.MostTokens, positions);
        return new SearchSizes(
            texts,
            beams,
            tokens,
            Math.Max(cacheRows, beams * tokens),
            Math.Max(sourceRows, positions),
            positions
        );
    }

    /// <summary>
    /// The limit for the translation of a text, which only endless repetitions reach.
    /// </summary>
    /// <param name="sourceTokens">The tokens of the text, the end token included.</param>
    internal int LimitFor(int sourceTokens) => Math.Min(2 * sourceTokens + 32, MostTokens);
}
