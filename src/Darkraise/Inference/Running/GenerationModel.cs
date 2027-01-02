using System.Globalization;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Running;

/// <summary>How much a language model does at the same time.</summary>
/// <param name="Sequences">The texts.</param>
/// <param name="ContextLength">The most tokens of one, prompt and answer together.</param>
/// <param name="StepRows">The most tokens that are read at once.</param>
/// <param name="PromptRows">The most tokens of prompts among them while another text waits for its next token.</param>
internal sealed record GenerationSizes(int Sequences, int ContextLength, int StepRows, int PromptRows)
{
    private const int UsualContext = 4096;
    private const int UsualStepRows = 512;
    private const int UsualPromptRows = 128;

    /// <param name="sequences">The texts.</param>
    /// <param name="contextLength">The most tokens of one; null for those of the model, and at most 4096.</param>
    /// <param name="positions">The most tokens that the model takes.</param>
    /// <exception cref="ArgumentException">A number is out of range, or both together are too much.</exception>
    internal static GenerationSizes For(int sequences, int? contextLength, int positions)
    {
        if (sequences is < 1 or > UsualStepRows)
            throw new ArgumentException($"{sequences} texts cannot run at the same time; 1 to {UsualStepRows} can.");
        int context = contextLength ?? Math.Min(positions, UsualContext);
        if (context < 1 || context > positions)
            throw new ArgumentException($"The context length is {context}, and the model takes 1 to {positions}.");
        return (long)sequences * context <= int.MaxValue
            ? new GenerationSizes(sequences, context, UsualStepRows, UsualPromptRows)
            : throw new ArgumentException($"{sequences} texts of {context} tokens are more than the cache can have.");
    }

    internal int CacheRows => Sequences * ContextLength;

    /// <summary>The cells of a model with recurrent layers.</summary>
    internal int Cells => Sequences * KeyValueCache.CellsOfASlot;
}

/// <summary>The inputs of a step, with room for the tokens it was asked for.</summary>
internal readonly ref struct GenerationInputs
{
    internal required Span<int> Ids { get; init; }

    /// <summary>The place of each token in its text.</summary>
    internal required Span<int> Positions { get; init; }

    /// <summary>The cache row that each one gets, no two the same.</summary>
    internal required Span<int> CacheRows { get; init; }

    /// <summary>For each the first cache row of its text, and the rows up to its own.</summary>
    internal required Span<int> Ranges { get; init; }

    /// <summary>The tokens whose logits are wanted, by their places here.</summary>
    internal required Span<int> Chosen { get; init; }

    /// <summary>
    /// For each text its first token here, the number of its tokens, the cell with what was before them, and the one for what is
    /// behind them; empty for a model that keeps no cells.
    /// </summary>
    internal required Span<int> Runs { get; init; }
}

/// <summary>
/// A language model that is loaded on its backend, with the keys and values of the texts that it runs. The rows of a text lie
/// together in a slot of their own; what recurrent layers keep of a text is in cells. One thread uses it.
/// </summary>
internal sealed class GenerationModel : IDisposable
{
    private const TensorType CacheType = TensorType.F16;

    private readonly IComputeBackend _backend;
    private readonly TransformerBuilder _graphs;
    private readonly IReadOnlyDictionary<string, WeightRequest> _requests;
    private readonly Dictionary<string, IComputeWeight> _weights = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IComputeState> _states = new(StringComparer.Ordinal);

    // Those with a row for each token.
    private readonly List<IComputeState> _tokenStates = [];
    private readonly Dictionary<int, (LanguageGraph Graph, IComputePlan Plan)> _plans = [];
    private (LanguageGraph Graph, IComputePlan Plan) _last;

    /// <param name="info">What its files say about it.</param>
    /// <param name="spec">Its network.</param>
    /// <param name="sizes">What it has to do at the same time.</param>
    /// <param name="backend">What it runs on, which is disposed with it.</param>
    /// <param name="weights">What is loaded.</param>
    /// <param name="whyFewer">Why it does less than it was asked for; null when it does not.</param>
    /// <param name="progress">Hears of each weight that is loaded; null for nobody.</param>
    /// <param name="cancellationToken">Ends the loading between two weights.</param>
    internal GenerationModel(
        LocalModelInfo info,
        TransformerSpec spec,
        GenerationSizes sizes,
        IComputeBackend backend,
        WeightSet weights,
        string? whyFewer,
        IProgress<ModelLoadProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        _backend = backend;
        _graphs = new TransformerBuilder(spec);
        _requests = weights.Requests;
        Info = info;
        Sizes = sizes;
        Columns = spec.TokenRows;
        string[] reasons = [.. new[] { backend.Device.FallbackReason, whyFewer }.OfType<string>()];
        Device = backend.Device with { FallbackReason = reasons.Length == 0 ? null : string.Join(' ', reasons) };
        ModelLoadProgress done = new(0, weights.Sources.Sum(weight => weight.Request.Bytes));
        foreach ((WeightRequest request, IWeightSource source) in weights.Sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _weights.Add(request.Name, backend.LoadWeight(request, source));
            done = done with { LoadedBytes = done.LoadedBytes + request.Bytes };
            progress?.Report(done);
        }

        foreach (StateRequest state in _graphs.LanguageStates(sizes.CacheRows, CacheType))
        {
            IComputeState created = backend.CreateState(state);
            _states.Add(state.Name, created);
            _tokenStates.Add(created);
        }

        foreach (StateRequest state in _graphs.TextStates(sizes.Cells))
            _states.Add(state.Name, backend.CreateState(state));
        KeepsTexts = _states.Count > _tokenStates.Count;
    }

    internal LocalModelInfo Info { get; }

    internal ComputeDevice Device { get; }

    internal GenerationSizes Sizes { get; }

    /// <summary>The logits of a token.</summary>
    internal int Columns { get; }

    /// <summary>
    /// Whether recurrent layers keep something of each text as a whole, in a cell. A text can then only go on from its end or from
    /// a place where that was saved.
    /// </summary>
    internal bool KeepsTexts { get; }

    /// <summary>
    /// Loads a model. When the memory is too small for the cache of all texts, half as many run at the same time, and half of
    /// those, down to one.
    /// </summary>
    /// <param name="stored">Its files, which are not needed afterwards.</param>
    /// <param name="sizes">What it has to do at the same time.</param>
    /// <param name="options">What it runs on.</param>
    /// <param name="generationThreads">The threads of the processor for steps of a few tokens; 0 for four at most.</param>
    /// <param name="progress">Hears of each weight that is loaded; null for nobody.</param>
    /// <param name="cancellationToken">Ends the loading between two weights.</param>
    /// <exception cref="FileFormatException">The weights are not those of the network.</exception>
    /// <exception cref="ComputeDeviceException">The device is missing, or its memory is too small for one text.</exception>
    internal static GenerationModel Load(
        StoredModel stored,
        GenerationSizes sizes,
        ModelLoadOptions options,
        int generationThreads,
        IProgress<ModelLoadProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        GenerationSizes fitting = sizes;
        string? whyFewer = null;
        BackendChoice choice = BackendSelector.Open(
            options,
            (backend, quantize) =>
            {
                WeightSet weights = MakeWeights(quantize);
                (fitting, whyFewer) = Fit(stored.Graphs, sizes, backend, weights);
                return MemoryOf(stored.Graphs, fitting, weights);
            },
            generationThreads
        );
        try
        {
            return new GenerationModel(
                stored.Info,
                stored.Spec,
                fitting with
                {
                    PromptRows = Math.Min(fitting.StepRows, fitting.PromptRows * choice.Backend.BatchFactor),
                },
                choice.Backend,
                MakeWeights(choice.QuantizeWeights),
                whyFewer,
                progress,
                cancellationToken
            );
        }
        catch
        {
            choice.Backend.Dispose();
            throw;
        }

        WeightSet MakeWeights(bool quantize) =>
            stored.Weights(quantize ? WeightForm.Bytes : WeightForm.AsStored, outputTokens: null);
    }

    /// <summary>The most texts that a backend has the memory for, and why they are fewer; one text when not even that fits.</summary>
    internal static (GenerationSizes Sizes, string? WhyFewer) Fit(
        TransformerBuilder graphs,
        GenerationSizes sizes,
        IComputeBackend backend,
        WeightSet weights
    )
    {
        GenerationSizes fitting = sizes;
        string? firstReason = null;
        while (fitting.Sequences > 1 && backend.WhyTooLarge(MemoryOf(graphs, fitting, weights)) is { } reason)
        {
            firstReason ??= reason;
            fitting = fitting with { Sequences = fitting.Sequences / 2 };
        }

        return firstReason is null
            ? (sizes, null)
            : (
                fitting,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{firstReason} That is with {sizes.Sequences} texts at the same time, so {fitting.Sequences} can run."
                )
            );
    }

    /// <summary>The places where the inputs of a step go.</summary>
    /// <param name="rows">The tokens that the step reads.</param>
    internal GenerationInputs InputsFor(int rows)
    {
        (LanguageGraph graph, IComputePlan plan) = PlanFor(rows);
        return new GenerationInputs
        {
            Ids = plan.Integers(graph.Ids),
            Positions = plan.Integers(graph.Positions),
            CacheRows = plan.Integers(graph.Targets),
            Ranges = plan.Integers(graph.Ranges),
            Chosen = plan.Integers(graph.Choice),
            Runs = graph.Runs is { } runs ? plan.Integers(runs.Places) : [],
        };
    }

    /// <summary>Reads the tokens of <see cref="InputsFor"/>.</summary>
    /// <param name="rows">As there.</param>
    /// <param name="chosen">How many of them are chosen.</param>
    /// <param name="texts">How many texts they belong to.</param>
    /// <param name="cancellationToken">Ends the step.</param>
    internal void Run(int rows, int chosen, int texts, CancellationToken cancellationToken)
    {
        _last = PlanFor(rows);
        (LanguageGraph graph, IComputePlan plan) = _last;
        graph.FillWindows(plan, rows);
        AxisCount read = new(graph.Rows, rows),
            wanted = new(graph.Chosen, chosen);
        plan.Run(graph.Runs is { } runs ? [read, wanted, new AxisCount(runs.Texts, texts)] : [read, wanted], cancellationToken);
    }

    /// <summary>The logits of a chosen token of the last step, which the caller may change. Several threads may ask.</summary>
    internal Span<float> LogitsOf(int chosen) => _last.Plan.Read(_last.Graph.Logits).Slice(chosen * Columns, Columns);

    /// <summary>Copies the keys and values of the first tokens of a slot to another one.</summary>
    internal void CopyRows(int source, int target, int count)
    {
        ReadOnlySpan<RowCopy> copy = [new RowCopy(source * Sizes.ContextLength, target * Sizes.ContextLength, count)];
        foreach (IComputeState state in _tokenStates)
            _backend.CopyRows(state, copy);
    }

    /// <summary>Runs work of the host on the threads that the backend has.</summary>
    internal void RunOnHost(int chunks, Action<int> body) => _backend.RunOnHost(chunks, body);

    public void Dispose() => _backend.Dispose();

    private static ModelMemory MemoryOf(TransformerBuilder graphs, GenerationSizes sizes, WeightSet weights) =>
        new(
            [.. weights.Sources.Select(weight => weight.Request)],
            [.. graphs.LanguageStates(sizes.CacheRows, CacheType), .. graphs.TextStates(sizes.Cells)]
        )
        {
            Graphs = [GraphOf(graphs, weights.Requests, sizes, sizes.StepRows).Graph],
        };

    private static LanguageGraph GraphOf(
        TransformerBuilder graphs,
        IReadOnlyDictionary<string, WeightRequest> requests,
        GenerationSizes sizes,
        int capacity
    ) => graphs.Language(requests, capacity, Math.Min(capacity, sizes.Sequences), sizes.CacheRows, CacheType, sizes.Cells);

    private (LanguageGraph Graph, IComputePlan Plan) PlanFor(int rows)
    {
        int capacity = Math.Min((int)BitOperations.RoundUpToPowerOf2((uint)rows), Sizes.StepRows);
        if (!_plans.TryGetValue(capacity, out (LanguageGraph Graph, IComputePlan Plan) plan))
        {
            LanguageGraph graph = GraphOf(_graphs, _requests, Sizes, capacity);
            plan = (graph, _backend.Compile(graph.Graph, _weights, _states));
            _plans.Add(capacity, plan);
        }

        return plan;
    }
}
