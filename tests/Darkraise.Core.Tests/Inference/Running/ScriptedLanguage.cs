using System.Text;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Tests.Inference.Compute;

namespace Darkraise.Tests.Inference.Running;

/// <summary>
/// A backend whose language model follows a script. What it gives for a token depends on the whole text that the cache holds up
/// to it, so a wrong row of the cache changes the answer. For a network with recurrent layers a cell holds the whole text before it,
/// and a step that fails leaves nothing of use in those that it writes.
/// </summary>
/// <param name="script">Gets the text and fills in the logits, which are zeros.</param>
internal sealed class ScriptedBackend(Action<int[], float[]> script) : IComputeBackend
{
    private readonly Action<int[], float[]> _script = script;
    private StateRequest _first;
    private int[] _cache = [];
    private int[]?[] _cells = [];

    public ComputeDevice Device { get; } = new("script", "test", "", null);

    public bool IsDisposed { get; private set; }

    /// <summary>The tokens and the chosen ones of each step.</summary>
    internal List<(int Rows, int Chosen)> Steps { get; } = [];

    /// <summary>Is called before each step.</summary>
    internal Action BeforeStep { get; set; } = () => { };

    public string? WhyTooLarge(IReadOnlyList<WeightRequest> weights, IReadOnlyList<StateRequest> states) => null;

    public IComputeWeight LoadWeight(WeightRequest request, IWeightSource source) => new FakeWeight(request);

    public IComputeState CreateState(StateRequest request)
    {
        if (request.Type == TensorType.F32)
        {
            _cells = new int[request.Rows][];
        }
        else if (_cache.Length == 0)
        {
            _first = request;
            _cache = new int[request.Rows];
        }

        return new FakeState(request);
    }

    public void CopyRows(IComputeState state, ReadOnlySpan<RowCopy> copies)
    {
        if (state.Request != _first)
            return;
        foreach (RowCopy copy in copies)
            _cache.AsSpan(copy.Source, copy.Count).CopyTo(_cache.AsSpan(copy.Target));
    }

    public IComputePlan Compile(
        ComputeGraph graph,
        IReadOnlyDictionary<string, IComputeWeight> weights,
        IReadOnlyDictionary<string, IComputeState> states
    ) => new Plan(this, graph);

    public void Dispose() => IsDisposed = true;

    private sealed class Plan(ScriptedBackend backend, ComputeGraph graph) : IComputePlan
    {
        private readonly FakePlan _inputs = new(graph);
        private float[] _logits = [];

        public Span<int> Integers(GraphValue input) => _inputs.Integers(input);

        public Span<float> Floats(GraphValue input) => _inputs.Floats(input);

        public void Run(ReadOnlySpan<AxisCount> rows, CancellationToken cancellationToken)
        {
            int[] counts = new int[graph.Axes.Count];
            graph.CountRows(rows, counts);
            graph.CheckIndexes(this, counts);
            int tokens = Count("tokens"),
                chosen = Count("chosen");
            backend.Steps.Add((tokens, chosen));
            backend.BeforeStep();
            cancellationToken.ThrowIfCancellationRequested();
            for (int i = 0; i < tokens; i++)
                backend._cache[Input("targets")[i]] = Input("ids")[i];
            bool isRecurrent = backend._cells.Length > 0;
            List<(int First, int Target, int[] Text)> texts = [];
            for (int i = 0; isRecurrent && i < Count("texts"); i++)
            {
                (int first, int count, int source, int target) = (Run(i, 0), Run(i, 1), Run(i, 2), Run(i, 3));
                int[] before = source < 0 ? [] : backend._cells[source]!;
                texts.Add((first, target, [.. before, .. Input("ids").Slice(first, count)]));
                backend._cells[target] = null;
            }

            List<float> logits = [];
            for (int i = 0; i < chosen; i++)
            {
                int row = Input("choice")[i],
                    first = Input("ranges")[2 * row],
                    count = Input("ranges")[2 * row + 1];
                Assert.Equal(count - 1, Input("positions")[row]);
                float[] next = new float[graph.Outputs[0].Columns];
                int[] text = backend._cache[first..(first + count)];
                if (isRecurrent)
                    Assert.Equal(text, texts.FindLast(other => other.First <= row).Text);
                backend._script(text, next);
                logits.AddRange(next);
            }

            foreach ((_, int target, int[] text) in texts)
                backend._cells[target] = text;

            _logits = [.. logits];

            int Run(int text, int column) => Input("runs")[4 * text + column];
            int Count(string axis) => counts[graph.Axes.Single(a => a.Name == axis).Index];
            Span<int> Input(string name) => _inputs.Integers(graph.Values.Single(value => value.Name == name));
        }

        public Span<float> Read(GraphValue output) => _logits;

        public void Dispose() { }
    }
}

/// <summary>A backend that tells of its steps before it runs them, and of the rows that it copies.</summary>
internal sealed class WatchedBackend(IComputeBackend inner, Action<int> beforeStep) : IComputeBackend
{
    private int _steps;

    public ComputeDevice Device => inner.Device;

    /// <summary>The rows that were copied in each state.</summary>
    internal List<RowCopy> Copies { get; } = [];

    public string? WhyTooLarge(IReadOnlyList<WeightRequest> weights, IReadOnlyList<StateRequest> states) =>
        inner.WhyTooLarge(weights, states);

    public IComputeWeight LoadWeight(WeightRequest request, IWeightSource source) => inner.LoadWeight(request, source);

    public IComputeState CreateState(StateRequest request) => inner.CreateState(request);

    public void CopyRows(IComputeState state, ReadOnlySpan<RowCopy> copies)
    {
        Copies.AddRange(copies);
        inner.CopyRows(state, copies);
    }

    public IComputePlan Compile(
        ComputeGraph graph,
        IReadOnlyDictionary<string, IComputeWeight> weights,
        IReadOnlyDictionary<string, IComputeState> states
    ) => new Plan(this, inner.Compile(graph, weights, states));

    public void RunOnHost(int chunks, Action<int> body) => inner.RunOnHost(chunks, body);

    public void Dispose() => inner.Dispose();

    private void Step() => beforeStep(++_steps);

    private sealed class Plan(WatchedBackend backend, IComputePlan plan) : IComputePlan
    {
        public Span<int> Integers(GraphValue input) => plan.Integers(input);

        public Span<float> Floats(GraphValue input) => plan.Floats(input);

        public void Run(ReadOnlySpan<AxisCount> rows, CancellationToken cancellationToken)
        {
            backend.Step();
            plan.Run(rows, cancellationToken);
        }

        public Span<float> Read(GraphValue output) => plan.Read(output);

        public void Dispose() => plan.Dispose();
    }
}

/// <summary>The tokens of the tiny models, one for each character, and runners for them.</summary>
internal static class TinyLanguage
{
    internal const int End = 2;
    internal const int ReasoningStart = 94;
    internal const int ReasoningEnd = 95;

    /// <summary>The bytes of "é", each a token.</summary>
    internal const int FirstByte = 92;

    internal static TextTokenizer Tokenizer { get; } = CreateTokenizer(LeadingSpaces.AreKept);

    internal static TextTokenizer CreateTokenizer(LeadingSpaces spaces, bool endsReasoning = true, params SpecialToken[] more) =>
        new(
            new TokenizerParts
            {
                Special =
                [
                    new SpecialToken("<s>", 1, IsControl: true),
                    new SpecialToken("</s>", End, IsControl: true),
                    new SpecialToken("<think>", ReasoningStart, IsControl: false),
                    .. endsReasoning ? [new SpecialToken("</think>", ReasoningEnd, IsControl: false)] : (SpecialToken[])[],
                    .. more,
                ],
                Model = new CharacterModel(),
                LeadingSpaces = spaces,
                // The first number has no token.
                Texts =
                [
                    null,
                    "<s>"u8.ToArray(),
                    "</s>"u8.ToArray(),
                    .. Enumerable.Range(3, FirstByte - 3).Select(token => new[] { (byte)CharacterOf(token) }),
                    [0xC3],
                    [0xA9],
                    "<think>"u8.ToArray(),
                    "</think>"u8.ToArray(),
                    .. more.Select(token => Encoding.UTF8.GetBytes(token.Text)),
                ],
            }
        );

    /// <summary>The tokens of a text, where <c>$</c> is the end, <c>[</c> and <c>]</c> are the marks of the reasoning.</summary>
    internal static int[] Tokens(string text) =>
        [
            .. text.SelectMany<char, int>(character =>
                character switch
                {
                    '$' => [End],
                    '[' => [ReasoningStart],
                    ']' => [ReasoningEnd],
                    'é' => [FirstByte, FirstByte + 1],
                    _ => [Enumerable.Range(3, FirstByte - 3).Single(token => CharacterOf(token) == character)],
                }
            ),
        ];

    /// <summary>A model that writes a text whatever its prompt is.</summary>
    internal static ScriptedBackend Writes(int promptLength, string answer)
    {
        int[] tokens = Tokens(answer);
        return new ScriptedBackend((text, logits) => logits[tokens[text.Length - promptLength]] = 1);
    }

    /// <summary>A model whose every next token depends on the whole text before it, has one letter, and is never the end.</summary>
    /// <param name="watch">Gets each text first; null for nobody.</param>
    internal static ScriptedBackend Mixes(Action<int[]>? watch = null) =>
        new(
            (text, logits) =>
            {
                watch?.Invoke(text);
                int seed = text.Aggregate(17, (hash, token) => unchecked(hash * 31 + token));
                Random random = new(seed);
                for (int i = 0; i < logits.Length; i++)
                    logits[i] = i is > 3 and < FirstByte ? 4 * random.NextSingle() : -100;
            }
        );

    internal static GenerationModel Model(IComputeBackend backend, GenerationSizes sizes, string id = "llama3")
    {
        if (id == RecurrentLanguage.Id)
            return RecurrentLanguage.Model(backend, sizes);
        using StoredModel stored = DecoderCorpus.Open(DecoderCorpus.PathOf(id, isGguf: true));
        return new GenerationModel(
            stored.Info,
            stored.Spec,
            sizes,
            backend,
            stored.Weights(WeightForm.Bytes, outputTokens: null),
            whyFewer: null,
            progress: null,
            TestContext.Current.CancellationToken
        );
    }

    internal static GenerationRunner Runner(
        IComputeBackend backend,
        GenerationSizes? sizes = null,
        string id = "llama3",
        GenerationSettings? settings = null,
        Func<GenerationModel>? load = null,
        TimeProvider? clock = null,
        TextTokenizer? tokenizer = null
    ) =>
        new(
            Model(backend, sizes ?? new GenerationSizes(4, 128, 512, 128), id),
            tokenizer ?? Tokenizer,
            settings ?? new GenerationSettings { EndTokens = [End, 4000] },
            _ => load?.Invoke() ?? throw new NotSupportedException(),
            clock ?? TimeProvider.System
        );

    internal static async Task<(GenerationResult Result, List<GenerationUpdate> Updates)> AnswerAsync(
        this GenerationRunner runner,
        GenerationPrompt prompt,
        GenerationOptions? options = null,
        CancellationToken? cancellationToken = null
    )
    {
        List<GenerationUpdate> updates = [];
        await foreach (
            GenerationUpdate update in runner
                .StreamAsync(prompt, options ?? new(), cancellationToken ?? TestContext.Current.CancellationToken)
                .ConfigureAwait(false)
        )
            updates.Add(update);
        GenerationResult result = updates[^1].Result!;
        Assert.All(updates[..^1], update => Assert.Null(update.Result));
        Assert.Equal(result.Text, string.Concat(updates.Where(update => !update.IsReasoning).Select(update => update.Text)));
        Assert.Equal(
            result.Reasoning ?? "",
            string.Concat(updates.Where(update => update.IsReasoning).Select(update => update.Text))
        );
        return (result, updates);
    }

    private static char CharacterOf(int token) => token == 3 ? '\n' : (char)(' ' + token - 4);

    private sealed class CharacterModel : TokenModel
    {
        internal override void Encode(ReadOnlySpan<byte> word, List<TokenPiece> pieces, CancellationToken cancellationToken)
        {
            foreach (byte value in word)
                pieces.Add(new TokenPiece(TokenOf(value), 1));
        }

        private static int TokenOf(byte value) =>
            value switch
            {
                (byte)'\n' => 3,
                0xC3 => FirstByte,
                0xA9 => FirstByte + 1,
                >= (byte)' ' when value - ' ' + 4 < FirstByte => value - ' ' + 4,
                _ => throw new NotSupportedException($"The tiny models have no token for the byte {value}."),
            };
    }
}
