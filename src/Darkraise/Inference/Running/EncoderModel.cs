using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Running;

/// <summary>The tokens of a text, or of a part of one, for a model that only reads.</summary>
/// <param name="Tokens">All tokens that the model reads, with those that frame a text.</param>
/// <param name="Chosen">The places of the tokens whose rows go to the head.</param>
/// <param name="CancellationToken">Drops the text.</param>
internal sealed record EncoderRequest(int[] Tokens, int[] Chosen, CancellationToken CancellationToken = default);

/// <summary>What the head of a model says about the chosen tokens of a text.</summary>
/// <param name="Labels">A row of logits for each, with a column for each label.</param>
/// <param name="Detection">
/// A row of the two logits that say whether a word is right, for a model that gives edits; otherwise empty.
/// </param>
internal sealed record EncoderResult(float[] Labels, float[] Detection);

/// <summary>A model that only reads, loaded on its backend. One thread uses it.</summary>
internal sealed class EncoderModel : IDisposable
{
    /// <summary>The most texts that are read together.</summary>
    internal const int MostTexts = 64;

    // A processor is not faster with more, and a caller that waits gets its answer sooner.
    private const int LeastRows = 2048;

    private readonly IComputeBackend _backend;
    private readonly TransformerBuilder _graphs;
    private readonly IReadOnlyDictionary<string, WeightRequest> _requests;
    private readonly Dictionary<string, IComputeWeight> _weights = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IComputeState> _states = [];
    private readonly Dictionary<int, (ReaderGraph Graph, IComputePlan Plan)> _readers = [];
    private (TextHeadGraph Graph, IComputePlan Plan)? _textHead;

    private EncoderModel(
        StoredModel stored,
        HeadSpec head,
        IComputeBackend backend,
        WeightSet weights,
        CancellationToken cancellationToken
    )
    {
        _backend = backend;
        _graphs = stored.Graphs;
        _requests = weights.Requests;
        Info = stored.Info;
        Head = head;
        Spec = stored.Spec;
        MostRows = MostRowsOf(Spec);
        foreach ((WeightRequest request, IWeightSource source) in weights.Sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _weights.Add(request.Name, backend.LoadWeight(request, source));
        }
    }

    internal LocalModelInfo Info { get; }

    internal ComputeDevice Device => _backend.Device;

    internal HeadSpec Head { get; }

    internal TransformerSpec Spec { get; }

    /// <summary>The most tokens of all texts of a batch together, and at least the most of one.</summary>
    internal int MostRows { get; }

    /// <summary>Loads a model.</summary>
    /// <param name="stored">Its files, which are not needed afterwards.</param>
    /// <param name="options">What it runs on.</param>
    /// <param name="cancellationToken">Ends the loading between two weights.</param>
    /// <exception cref="FileFormatException">The weights are not those of the network.</exception>
    /// <exception cref="ComputeDeviceException">The device is missing, or its memory is too small.</exception>
    internal static EncoderModel Load(StoredModel stored, ModelLoadOptions options, CancellationToken cancellationToken)
    {
        HeadSpec head = stored.Spec.Head ?? throw new ArgumentException("The model has no head for labels.", nameof(stored));
        BackendChoice choice = BackendSelector.Open(options, (_, quantize) =>
        {
            WeightSet weights = MakeWeights(quantize);
            int rows = MostRowsOf(stored.Spec);
            return new ModelMemory([.. weights.Sources.Select(weight => weight.Request)], [])
            {
                Graphs = [stored.Graphs.Reader(weights.Requests, rows, MostChosenOf(head, rows)).Graph],
            };
        });
        try
        {
            return new EncoderModel(stored, head, choice.Backend, MakeWeights(choice.QuantizeWeights), cancellationToken);
        }
        catch
        {
            choice.Backend.Dispose();
            throw;
        }

        WeightSet MakeWeights(bool quantize) =>
            stored.Weights(quantize ? WeightForm.Bytes : WeightForm.AsStored, outputTokens: null);
    }

    /// <summary>Reads texts together.</summary>
    /// <returns>For each what the head says about its chosen tokens.</returns>
    /// <exception cref="NotFiniteNumberException">The model computed something that is no number.</exception>
    /// <exception cref="ComputeDeviceException">The device was lost or has too little memory.</exception>
    internal EncoderResult?[] Run(IReadOnlyList<EncoderRequest> texts, CancellationToken cancellationToken)
    {
        int rows = texts.Sum(text => text.Tokens.Length),
            chosen = texts.Sum(text => text.Chosen.Length);
        (ReaderGraph graph, IComputePlan plan) = ReaderFor(rows);
        Span<int> ids = plan.Integers(graph.Ids),
            positions = plan.Integers(graph.Positions),
            ranges = plan.Integers(graph.Ranges),
            choice = plan.Integers(graph.Choice);
        plan.Integers(graph.Types)[..rows].Clear();
        int row = 0,
            place = 0;
        foreach (EncoderRequest text in texts)
        {
            int first = row;
            foreach (int index in text.Chosen)
                choice[place++] = first + index;
            for (int i = 0; i < text.Tokens.Length; i++, row++)
            {
                ids[row] = text.Tokens[i];
                positions[row] = Spec.FirstPosition + i;
                ranges[2 * row] = first;
                ranges[2 * row + 1] = text.Tokens.Length;
            }
        }

        plan.Run([new AxisCount(graph.Rows, rows), new AxisCount(graph.Chosen, chosen)], cancellationToken);
        Span<float> labels = plan.Read(graph.Results[0]);
        if (Head.Kind == HeadKind.Text)
            labels = LabelTexts(labels, chosen, cancellationToken);
        Span<float> detection = Head.Kind == HeadKind.Edits ? plan.Read(graph.Results[1]) : [];

        EncoderResult[] results = new EncoderResult[texts.Count];
        int columns = Head.Labels.Count,
            detectionColumns = detection.Length / chosen;
        place = 0;
        for (int i = 0; i < results.Length; i++)
        {
            int count = texts[i].Chosen.Length;
            results[i] = new EncoderResult(
                labels.Slice(place * columns, count * columns).ToArray(),
                detection.Slice(place * detectionColumns, count * detectionColumns).ToArray()
            );
            place += count;
        }

        return results;
    }

    public void Dispose() => _backend.Dispose();

    private Span<float> LabelTexts(ReadOnlySpan<float> dense, int texts, CancellationToken cancellationToken)
    {
        if (_textHead is not { } head)
        {
            TextHeadGraph graph = _graphs.TextHead(_requests, MostTexts);
            head = (graph, _backend.Compile(graph.Graph, _weights, _states));
            _textHead = head;
        }

        Span<float> tangents = head.Plan.Floats(head.Graph.Input);
        for (int i = 0; i < dense.Length; i++)
            tangents[i] = MathF.Tanh(dense[i]);
        head.Plan.Run([new AxisCount(head.Graph.Rows, texts)], cancellationToken);
        return head.Plan.Read(head.Graph.Logits);
    }

    private static int MostRowsOf(TransformerSpec spec) => Math.Max(LeastRows, spec.Positions);

    private static int MostChosenOf(HeadSpec head, int rows) => head.Kind == HeadKind.Text ? Math.Min(rows, MostTexts) : rows;

    private (ReaderGraph Graph, IComputePlan Plan) ReaderFor(int rows)
    {
        int capacity = Math.Min((int)BitOperations.RoundUpToPowerOf2((uint)rows), MostRows);
        if (!_readers.TryGetValue(capacity, out (ReaderGraph Graph, IComputePlan Plan) reader))
        {
            ReaderGraph graph = _graphs.Reader(_requests, capacity, MostChosenOf(Head, capacity));
            reader = (graph, _backend.Compile(graph.Graph, _weights, _states));
            _readers.Add(capacity, reader);
        }

        return reader;
    }
}

/// <summary>The queue of a model that only reads.</summary>
internal sealed class EncoderQueue(ReloadingModel<EncoderModel> model)
    : WorkQueue<EncoderRequest, EncoderResult>(
        (work, cancellationToken) => model.Use(loaded => Run(loaded, work, cancellationToken), cancellationToken)
    )
{
    /// <summary>
    /// Adds texts, of which each has at least one token and no more than the model takes, and at least one chosen token and no
    /// more than it has tokens.
    /// </summary>
    internal Task<EncoderResult>[] Add(IReadOnlyList<EncoderRequest> requests) => Enqueue(requests);

    protected override int LengthOf(EncoderRequest request) => request.Tokens.Length;

    protected override CancellationToken TokenOf(EncoderRequest request) => request.CancellationToken;

    private static void Run(EncoderModel model, IWork<EncoderRequest, EncoderResult> work, CancellationToken cancellationToken)
    {
        int texts = 0,
            rows = 0;
        IReadOnlyList<WorkItem<EncoderRequest, EncoderResult>> items = work.Take(request =>
            ++texts <= EncoderModel.MostTexts && (rows += request.Tokens.Length) <= model.MostRows
        );
        // Every caller of those that waited may have given up.
        if (items.Count == 0)
            return;
        SharedStep.Run([.. items], Read, static (item, failure) => item.Fail(failure));

        void Read(List<WorkItem<EncoderRequest, EncoderResult>> some)
        {
            // The first part of a call that fails ends the others.
            some.RemoveAll(item => item.Task.IsCompleted);
            if (some.Count == 0)
                return;
            EncoderResult?[] results = model.Run([.. some.Select(item => item.Request)], cancellationToken);
            for (int i = 0; i < results.Length; i++)
                some[i].Finish(results[i]);
        }
    }
}
