using System.Globalization;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Architectures;

/// <summary>Reads texts and keeps, for each of their tokens, the keys and values that the decoder looks at.</summary>
/// <param name="Graph">The graph, which has no output.</param>
/// <param name="Rows">One for each token of all texts.</param>
/// <param name="Ids">The tokens.</param>
/// <param name="Positions">The place of each in its text.</param>
/// <param name="Ranges">For each the first row of its text, and the number of its rows.</param>
/// <param name="Targets">Where its keys and values go.</param>
internal sealed record EncoderGraph(
    ComputeGraph Graph,
    GraphAxis Rows,
    GraphValue Ids,
    GraphValue Positions,
    GraphValue Ranges,
    GraphValue Targets
);

/// <summary>Gives the logits of the tokens that can follow.</summary>
/// <param name="Graph">The graph.</param>
/// <param name="Rows">One for each token that is read.</param>
/// <param name="History">The rows of the table.</param>
/// <param name="Ids">The tokens; -1 is what a translation starts from.</param>
/// <param name="Positions">The place of each in its translation.</param>
/// <param name="Targets">Where its keys and values go in the cache.</param>
/// <param name="Ranges">For each the place in the table where its translation starts, and the number of rows, its own included.</param>
/// <param name="Table">The cache rows of the translations.</param>
/// <param name="SourceRanges">For each the first row of the text that is translated, and the number of its rows.</param>
/// <param name="Logits">The result, or what was selected of it.</param>
internal sealed record DecoderGraph(
    ComputeGraph Graph,
    GraphAxis Rows,
    GraphAxis History,
    GraphValue Ids,
    GraphValue Positions,
    GraphValue Targets,
    GraphValue Ranges,
    GraphValue Table,
    GraphValue SourceRanges,
    GraphValue Logits
);

/// <summary>Reads texts and gives what the head of the model makes of some of their tokens, or the rows of these.</summary>
/// <param name="Graph">The graph.</param>
/// <param name="Rows">One for each token of all texts.</param>
/// <param name="Chosen">One for each token whose row goes to the head.</param>
/// <param name="Ids">The tokens.</param>
/// <param name="Types">Which of two texts each belongs to, 0 for the first; null for a network that knows no pairs.</param>
/// <param name="Positions">The row of the position table for each, or its place in its text for a network without such a table.</param>
/// <param name="Ranges">For each the first row of its text, and the number of the rows that it sees from there.</param>
/// <param name="Choice">The rows that go to the head.</param>
/// <param name="Results">
/// The logits of the labels and, for a model that gives edits, those of whether a word is right or wrong. For a model with a label
/// for a text this is the input of the tangent that <see cref="TransformerBuilder.TextHead"/> wants, and for one that makes vectors
/// the chosen rows themselves.
/// </param>
internal sealed record ReaderGraph(
    ComputeGraph Graph,
    GraphAxis Rows,
    GraphAxis Chosen,
    GraphValue Ids,
    GraphValue? Types,
    GraphValue Positions,
    GraphValue Ranges,
    GraphValue Choice,
    IReadOnlyList<GraphValue> Results
)
{
    /// <summary>The layers that see only the neighbours of a token, one entry for each length.</summary>
    internal IReadOnlyList<LanguageWindow> Windows { get; init; } = [];

    /// <summary>For each token the first row of its text; null without such layers.</summary>
    internal GraphValue? Origins { get; init; }

    /// <summary>Whether a token sees what follows it too.</summary>
    internal bool SeesBothSides { get; init; } = true;

    /// <summary>Fills in what the rows of a text see.</summary>
    /// <param name="plan">The plan of the graph.</param>
    /// <param name="first">The first row of the text.</param>
    /// <param name="count">The number of its rows.</param>
    internal void FillRanges(IComputePlan plan, int first, int count)
    {
        int end = first + count;
        Fill(Ranges, count);
        if (Origins is not null)
            plan.Integers(Origins).Slice(first, count).Fill(first);
        foreach (LanguageWindow window in Windows)
            Fill(window.Ranges, SeesBothSides ? window.Length / 2 : window.Length - 1);

        void Fill(GraphValue ranges, int before)
        {
            Span<int> numbers = plan.Integers(ranges);
            for (int row = first; row < end; row++)
            {
                int from = Math.Max(first, row - before),
                    to = SeesBothSides ? (int)Math.Min(end, (long)row + before + 1) : row + 1;
                numbers[2 * row] = from;
                numbers[2 * row + 1] = to - from;
            }
        }
    }
}

/// <summary>The last products of a model that labels whole texts or makes vectors of them.</summary>
/// <param name="Graph">The graph.</param>
/// <param name="Rows">One for each text.</param>
/// <param name="Input">
/// A row for each text: for labels the hyperbolic tangents of what <see cref="ReaderGraph"/> gives, and for vectors what the pooling
/// makes of it.
/// </param>
/// <param name="Result">The logits of the labels, or the vectors.</param>
internal sealed record TextHeadGraph(ComputeGraph Graph, GraphAxis Rows, GraphValue Input, GraphValue Result);

/// <summary>Makes the graphs of a network.</summary>
internal sealed partial class TransformerBuilder(TransformerSpec spec)
{
    /// <summary>The weights of the network.</summary>
    internal IEnumerable<WeightNeed> Needs()
    {
        if (spec.Language is { } language)
        {
            foreach (WeightNeed need in LanguageNeeds(language))
            {
                // Vectors are made of the rows before the output.
                if (spec.Head is null || need.Name != WeightSet.Output)
                    yield return need;
            }

            yield break;
        }

        int width = spec.Width;
        foreach ((string side, StackSpec? stack) in new[] { ("enc", spec.Encoder), ("dec", spec.Decoder) })
        {
            if (stack is null)
                continue;
            yield return new WeightNeed(side + ".token_embd.weight", WeightUse.Matrix, spec.TokenRows, width);
            yield return new WeightNeed(
                side + ".position_embd.weight",
                spec.Head is null ? WeightUse.Positions : WeightUse.Table,
                spec.FirstPosition + spec.Positions,
                width
            );
            for (int i = 0; i < stack.Layers; i++)
            {
                string layer = Layer(side, i);
                List<(string Name, int Rows, int Columns)> products =
                [
                    ("attn_qkv", 3 * width, width),
                    ("attn_output", width, width),
                    ("ffn_up", stack.FeedForward, width),
                    ("ffn_down", width, stack.FeedForward),
                ];
                List<string> norms = ["attn_norm", "ffn_norm"];
                if (side == "dec")
                {
                    products.AddRange([
                        ("cross_attn_q", width, width),
                        ("cross_attn_kv", 2 * width, width),
                        ("cross_attn_output", width, width),
                    ]);
                    norms.Add("cross_attn_norm");
                }

                foreach ((string name, int rows, int columns) in products)
                {
                    yield return new WeightNeed($"{layer}.{name}.weight", WeightUse.Matrix, rows, columns);
                    yield return new WeightNeed($"{layer}.{name}.bias", WeightUse.Vector, 1, rows);
                }

                foreach (string name in norms)
                {
                    yield return new WeightNeed($"{layer}.{name}.weight", WeightUse.Vector, 1, width);
                    yield return new WeightNeed($"{layer}.{name}.bias", WeightUse.Vector, 1, width);
                }
            }
        }

        if (spec.Head is not { } head)
        {
            yield return new WeightNeed(WeightSet.Output, WeightUse.Matrix, spec.TokenRows, width);
            yield return new WeightNeed(WeightSet.OutputBias, WeightUse.Vector, 1, spec.TokenRows);
            yield break;
        }

        // A single text only needs the row of the first type.
        yield return new WeightNeed("enc.token_types.weight", WeightUse.Table, 1, width);
        yield return new WeightNeed("enc.embd_norm.weight", WeightUse.Vector, 1, width);
        yield return new WeightNeed("enc.embd_norm.bias", WeightUse.Vector, 1, width);
        if (head.Kind == HeadKind.Vectors)
            yield break;
        List<(string Name, int Rows)> heads = [("cls", head.Labels.Count)];
        if (head.Kind == HeadKind.Text)
            heads.Add(("cls_dense", width));
        else if (head.Kind == HeadKind.Edits)
            heads.Add(("cls_detect", 2));
        foreach ((string name, int rows) in heads)
        {
            yield return new WeightNeed(name + ".weight", WeightUse.Matrix, rows, width);
            yield return new WeightNeed(name + ".bias", WeightUse.Vector, 1, rows);
        }
    }

    /// <summary>The weights of a product behind the pooling.</summary>
    /// <param name="dense">The product.</param>
    /// <param name="number">Its place among them.</param>
    internal static IEnumerable<WeightNeed> DenseNeeds(DenseSpec dense, int number)
    {
        yield return new WeightNeed(Dense(number) + ".weight", WeightUse.Matrix, dense.Outputs, dense.Inputs);
        if (dense.HasBias)
            yield return new WeightNeed(Dense(number) + ".bias", WeightUse.Vector, 1, dense.Outputs);
    }

    /// <summary>The name of a product behind the pooling.</summary>
    internal static string Dense(int number) => string.Create(CultureInfo.InvariantCulture, $"dense.{number}");

    /// <summary>What lives between runs: the keys and values of the cache and of the texts.</summary>
    /// <param name="cacheRows">The rows of the cache, one for each token that a translation has read.</param>
    /// <param name="sourceRows">The rows of the texts, one for each of their tokens.</param>
    internal IReadOnlyList<StateRequest> States(int cacheRows, int sourceRows) =>
        [
            .. Enumerable
                .Range(0, DecoderStack.Layers)
                .SelectMany(layer =>
                    new[]
                    {
                        State("cache_k", layer, cacheRows),
                        State("cache_v", layer, cacheRows),
                        State("source_k", layer, sourceRows),
                        State("source_v", layer, sourceRows),
                    }
                ),
        ];

    /// <param name="weights">The weights of the network, by its names.</param>
    /// <param name="capacity">The most rows of a run.</param>
    /// <param name="sourceRows">The rows of the texts that <see cref="States"/> was asked for.</param>
    internal EncoderGraph Encoder(IReadOnlyDictionary<string, WeightRequest> weights, int capacity, int sourceRows)
    {
        var graph = new Building(spec, new GraphBuilder(), weights);
        GraphBuilder builder = graph.Builder;
        GraphAxis rows = builder.Axis("tokens", capacity);
        GraphValue ids = builder.Input("ids", TensorType.I32, rows, 1),
            positions = builder.Input("positions", TensorType.I32, rows, 1),
            ranges = builder.Input("ranges", TensorType.I32, rows, 2),
            targets = builder.Input("targets", TensorType.I32, rows, 1);

        GraphValue x = graph.Embed("enc", ids, positions);
        x = graph.ReadLayers(EncoderStack, x, ranges);
        for (int i = 0; i < DecoderStack.Layers; i++)
        {
            GraphValue fused = graph.Product($"{Layer("dec", i)}.cross_attn_kv", x);
            graph.Store(State("source_k", i, sourceRows), graph.Part(fused, 0), targets);
            graph.Store(State("source_v", i, sourceRows), graph.Part(fused, 1), targets);
        }

        return new EncoderGraph(builder.Build(), rows, ids, positions, ranges, targets);
    }

    /// <param name="weights">The weights of the network, by its names.</param>
    /// <param name="capacity">The most rows of a run.</param>
    /// <param name="history">The most rows of the table.</param>
    /// <param name="cacheRows">The rows of the cache that <see cref="States"/> was asked for.</param>
    /// <param name="sourceRows">The rows of the texts, as there.</param>
    /// <param name="selection">The numbers that <see cref="SelectLargest"/> takes; null for the logits as they are.</param>
    internal DecoderGraph Decoder(
        IReadOnlyDictionary<string, WeightRequest> weights,
        int capacity,
        int history,
        int cacheRows,
        int sourceRows,
        (int Kept, int Count)? selection = null
    )
    {
        var graph = new Building(spec, new GraphBuilder(), weights);
        GraphBuilder builder = graph.Builder;
        GraphAxis rows = builder.Axis("tokens", capacity),
            tableRows = builder.Axis("history", history);
        GraphValue ids = builder.Input("ids", TensorType.I32, rows, 1),
            positions = builder.Input("positions", TensorType.I32, rows, 1),
            targets = builder.Input("targets", TensorType.I32, rows, 1),
            ranges = builder.Input("ranges", TensorType.I32, rows, 2),
            table = builder.Input("table", TensorType.I32, tableRows, 1),
            sourceRanges = builder.Input("source ranges", TensorType.I32, rows, 2);

        GraphValue x = graph.Embed("dec", ids, positions);
        int heads = DecoderStack.Heads;
        for (int i = 0; i < DecoderStack.Layers; i++)
        {
            string layer = Layer("dec", i);
            GraphValue fused = graph.Product($"{layer}.attn_qkv", x);
            GraphValue keys = graph.Store(State("cache_k", i, cacheRows), graph.Part(fused, 1), targets),
                values = graph.Store(State("cache_v", i, cacheRows), graph.Part(fused, 2), targets);
            GraphValue seen = graph.Attend($"{layer}.attn", graph.Part(fused, 0), keys, values, ranges, table, heads);
            x = graph.AddNormalize($"{layer}.attn_norm", graph.Product($"{layer}.attn_output", seen), x);

            seen = graph.Attend(
                $"{layer}.cross_attn",
                graph.Product($"{layer}.cross_attn_q", x),
                builder.State(State("source_k", i, sourceRows)),
                builder.State(State("source_v", i, sourceRows)),
                sourceRanges,
                null,
                heads
            );
            x = graph.AddNormalize($"{layer}.cross_attn_norm", graph.Product($"{layer}.cross_attn_output", seen), x);
            x = graph.FeedForward(layer, x);
        }

        GraphValue logits = graph.Product("output", x);
        if (selection is var (kept, count))
            logits = builder.SelectLargest("selection", logits, kept, count);
        builder.Output(logits);
        return new DecoderGraph(builder.Build(), rows, tableRows, ids, positions, targets, ranges, table, sourceRanges, logits);
    }

    /// <summary>For a model that only reads.</summary>
    /// <param name="weights">The weights of the network, by its names.</param>
    /// <param name="capacity">The most tokens of a run.</param>
    /// <param name="chosen">The most rows that go to the head.</param>
    internal ReaderGraph Reader(IReadOnlyDictionary<string, WeightRequest> weights, int capacity, int chosen)
    {
        HeadKind kind = Head.Kind;
        if (spec.Language is not null)
            return Pooled(weights, capacity, chosen);
        var graph = new Building(spec, new GraphBuilder(), weights);
        GraphBuilder builder = graph.Builder;
        GraphAxis rows = builder.Axis("tokens", capacity),
            chosenRows = builder.Axis("chosen", chosen);
        GraphValue ids = builder.Input("ids", TensorType.I32, rows, 1),
            types = builder.Input("types", TensorType.I32, rows, 1),
            positions = builder.Input("positions", TensorType.I32, rows, 1),
            ranges = builder.Input("ranges", TensorType.I32, rows, 2),
            choice = builder.Input("choice", TensorType.I32, chosenRows, 1);

        GraphValue x = graph.ReadLayers(EncoderStack, graph.EmbedTyped("enc", ids, types, positions), ranges);
        x = builder.SelectRows("chosen", x, choice);
        string[] heads = kind switch
        {
            HeadKind.Text => ["cls_dense"],
            HeadKind.Edits => ["cls", "cls_detect"],
            HeadKind.Vectors => [],
            _ => ["cls"],
        };
        GraphValue[] results = heads.Length == 0 ? [x] : Array.ConvertAll(heads, head => graph.Product(head, x));
        foreach (GraphValue result in results)
            builder.Output(result);
        return new ReaderGraph(builder.Build(), rows, chosenRows, ids, types, positions, ranges, choice, results);
    }

    /// <summary>
    /// For a model that labels texts, what follows <see cref="Reader"/>, and for one that makes vectors its dense layers. No backend
    /// computes a tangent or a mean, so the host does it between the two.
    /// </summary>
    /// <param name="weights">The weights of the network, by its names.</param>
    /// <param name="capacity">The most texts of a run.</param>
    internal TextHeadGraph TextHead(IReadOnlyDictionary<string, WeightRequest> weights, int capacity)
    {
        var graph = new Building(spec, new GraphBuilder(), weights);
        GraphBuilder builder = graph.Builder;
        GraphAxis rows = builder.Axis("texts", capacity);
        GraphValue input = builder.Input("pooled", TensorType.F32, rows, spec.Width),
            result = input;
        string[] products = Head.Vectors is { } vectors ? [.. Enumerable.Range(0, vectors.Dense.Count).Select(Dense)] : ["cls"];
        foreach (string product in products)
            result = graph.Product(product, result);
        builder.Output(result);
        return new TextHeadGraph(builder.Build(), rows, input, result);
    }

    private StackSpec EncoderStack => spec.Encoder ?? throw new InvalidOperationException("The network has no encoder.");

    private StackSpec DecoderStack => spec.Decoder ?? throw new InvalidOperationException("The network has no decoder.");

    private HeadSpec Head => spec.Head ?? throw new InvalidOperationException("The network gives neither labels nor vectors.");

    private static string Layer(string side, int layer) => string.Create(CultureInfo.InvariantCulture, $"{side}.blk.{layer}");

    private StateRequest State(string name, int layer, int rows) =>
        new(string.Create(CultureInfo.InvariantCulture, $"{name}.{layer}"), TensorType.F32, rows, spec.Width);

    /// <summary>A graph that is being made, with the steps that layers share.</summary>
    private readonly struct Building(
        TransformerSpec spec,
        GraphBuilder builder,
        IReadOnlyDictionary<string, WeightRequest> weights
    )
    {
        internal GraphBuilder Builder => builder;

        internal GraphValue Embed(string side, GraphValue ids, GraphValue positions) =>
            builder.Add(
                side + ".embd",
                builder.GetRows(side + ".token_embd", Weight(side + ".token_embd.weight"), ids, spec.EmbeddingScale),
                builder.GetRows(side + ".position_embd", Weight(side + ".position_embd.weight"), positions)
            );

        /// <summary>The embedding of a model that was trained on pairs of texts.</summary>
        internal GraphValue EmbedTyped(string side, GraphValue ids, GraphValue types, GraphValue positions) =>
            AddNormalize(
                side + ".embd_norm",
                builder.Add(
                    side + ".embd",
                    builder.GetRows(side + ".token_embd", Weight(side + ".token_embd.weight"), ids, spec.EmbeddingScale),
                    builder.GetRows(side + ".token_types", Weight(side + ".token_types.weight"), types)
                ),
                builder.GetRows(side + ".position_embd", Weight(side + ".position_embd.weight"), positions)
            );

        /// <summary>The layers of the encoder, in which each token sees all of its text.</summary>
        internal GraphValue ReadLayers(StackSpec stack, GraphValue x, GraphValue ranges)
        {
            for (int i = 0; i < stack.Layers; i++)
            {
                string layer = Layer("enc", i);
                GraphValue fused = Product($"{layer}.attn_qkv", x),
                    q = Part(fused, 0),
                    keys = Part(fused, 1),
                    values = Part(fused, 2);
                GraphValue seen = Attend($"{layer}.attn", q, keys, values, ranges, null, stack.Heads);
                x = AddNormalize($"{layer}.attn_norm", Product($"{layer}.attn_output", seen), x);
                x = FeedForward(layer, x);
            }

            return x;
        }

        /// <summary>A product, with a bias where the network has one.</summary>
        internal GraphValue Product(string name, GraphValue x, Activation activation = Activation.None)
        {
            string bias = name + ".bias";
            return builder.Product(
                name,
                x,
                Weight(name + ".weight"),
                weights.ContainsKey(bias) ? Weight(bias) : null,
                activation
            );
        }

        internal GraphValue AddNormalize(string name, GraphValue x, GraphValue y) =>
            builder.AddNormalize(name, x, y, Weight(name + ".weight"), Weight(name + ".bias"), spec.Epsilon);

        /// <summary>The root mean square norm of each <paramref name="width"/> columns.</summary>
        internal GraphValue Normalize(string name, GraphValue x, int width) =>
            builder.Normalize(name, x, Weight(name + ".weight"), spec.Epsilon, width);

        internal GraphValue FeedForward(string layer, GraphValue x) =>
            AddNormalize($"{layer}.ffn_norm", Product($"{layer}.ffn_down", Product($"{layer}.ffn_up", x, spec.Activation)), x);

        /// <summary>The queries, the keys or the values of a product that made more than one of them.</summary>
        internal GraphValue Part(GraphValue fused, int index) =>
            builder.Slice($"{fused.Name}.{index}", fused, index * spec.Width, spec.Width);

        internal GraphValue Store(StateRequest request, GraphValue x, GraphValue targets)
        {
            GraphValue state = builder.State(request);
            builder.StoreRows(request.Name, state, x, targets);
            return state;
        }

        internal GraphValue Attend(
            string name,
            GraphValue q,
            GraphValue keys,
            GraphValue values,
            GraphValue ranges,
            GraphValue? table,
            int heads
        )
        {
            int headWidth = spec.Width / heads;
            return builder.Attention(name, q, keys, values, ranges, table, heads, heads, headWidth, 1 / MathF.Sqrt(headWidth));
        }

        internal GraphValue Weight(string name) => builder.Weight(weights[name]);
    }
}
