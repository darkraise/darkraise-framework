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
/// <param name="Logits">The result.</param>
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

/// <summary>Makes the graphs of a network.</summary>
internal sealed class TransformerBuilder(TransformerSpec spec)
{
    /// <summary>The weights of the network.</summary>
    internal IEnumerable<WeightNeed> Needs()
    {
        int width = spec.Width;
        foreach ((string side, StackSpec stack) in new[] { ("enc", spec.Encoder), ("dec", spec.Decoder) })
        {
            yield return new WeightNeed(side + ".token_embd.weight", WeightUse.Matrix, spec.TokenRows, width);
            yield return new WeightNeed(side + ".position_embd.weight", WeightUse.Positions, spec.Positions, width);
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

        yield return new WeightNeed(WeightSet.Output, WeightUse.Matrix, spec.TokenRows, width);
        yield return new WeightNeed(WeightSet.OutputBias, WeightUse.Vector, 1, spec.TokenRows);
    }

    /// <summary>What lives between runs: the keys and values of the cache and of the texts.</summary>
    /// <param name="cacheRows">The rows of the cache, one for each token that a translation has read.</param>
    /// <param name="sourceRows">The rows of the texts, one for each of their tokens.</param>
    internal IReadOnlyList<StateRequest> States(int cacheRows, int sourceRows) =>
        [
            .. Enumerable
                .Range(0, spec.Decoder.Layers)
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
        for (int i = 0; i < spec.Encoder.Layers; i++)
        {
            string layer = Layer("enc", i);
            GraphValue fused = graph.Product($"{layer}.attn_qkv", x),
                q = graph.Part(fused, 0),
                keys = graph.Part(fused, 1),
                values = graph.Part(fused, 2);
            GraphValue seen = graph.Attend($"{layer}.attn", q, keys, values, ranges, null, spec.Encoder.Heads);
            x = graph.AddNormalize($"{layer}.attn_norm", graph.Product($"{layer}.attn_output", seen), x);
            x = graph.FeedForward(layer, x);
        }

        for (int i = 0; i < spec.Decoder.Layers; i++)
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
    internal DecoderGraph Decoder(
        IReadOnlyDictionary<string, WeightRequest> weights,
        int capacity,
        int history,
        int cacheRows,
        int sourceRows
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
        int heads = spec.Decoder.Heads;
        for (int i = 0; i < spec.Decoder.Layers; i++)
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
        builder.Output(logits);
        return new DecoderGraph(builder.Build(), rows, tableRows, ids, positions, targets, ranges, table, sourceRanges, logits);
    }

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

        internal GraphValue Product(string name, GraphValue x, Activation activation = Activation.None) =>
            builder.Product(name, x, Weight(name + ".weight"), Weight(name + ".bias"), activation);

        internal GraphValue AddNormalize(string name, GraphValue x, GraphValue y) =>
            builder.AddNormalize(name, x, y, Weight(name + ".weight"), Weight(name + ".bias"), spec.Epsilon);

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

        private GraphValue Weight(string name) => builder.Weight(weights[name]);
    }
}
