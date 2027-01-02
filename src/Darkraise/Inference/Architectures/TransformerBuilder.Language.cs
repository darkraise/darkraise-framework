using System.Globalization;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Architectures;

/// <summary>Reads tokens of some sequences and gives the logits of what can follow on those that were chosen.</summary>
/// <param name="Graph">The graph.</param>
/// <param name="Rows">One for each token that is read.</param>
/// <param name="Chosen">One for each token whose logits are wanted.</param>
/// <param name="Ids">The tokens.</param>
/// <param name="Positions">The place of each in its sequence.</param>
/// <param name="Targets">Where its keys and values go in the cache.</param>
/// <param name="Ranges">
/// For each the first cache row of its sequence and the number of its rows, its own included. The rows of a sequence lie
/// together and in its order, so those behind a token are never seen by it.
/// </param>
/// <param name="Choice">The chosen ones among the rows.</param>
/// <param name="Logits">The result, with a column for each row of the token table.</param>
/// <param name="Windows">For the layers that see the last tokens alone, one for each length of them.</param>
/// <param name="Origins">For each token the first cache row of its sequence; null without such layers.</param>
/// <param name="Runs">For the recurrent layers, where the rows of each sequence are; null without such layers.</param>
internal sealed record LanguageGraph(
    ComputeGraph Graph,
    GraphAxis Rows,
    GraphAxis Chosen,
    GraphValue Ids,
    GraphValue Positions,
    GraphValue Targets,
    GraphValue Ranges,
    GraphValue Choice,
    GraphValue Logits,
    IReadOnlyList<LanguageWindow> Windows,
    GraphValue? Origins,
    LanguageRuns? Runs
)
{
    /// <summary>Fills in what the layers with a window see of what <see cref="Ranges"/> says.</summary>
    /// <param name="plan">The plan of the graph, with the ranges of all rows.</param>
    /// <param name="rows">The rows.</param>
    internal void FillWindows(IComputePlan plan, int rows)
    {
        if (Origins is null)
            return;
        Span<int> whole = plan.Integers(Ranges)[..(2 * rows)],
            origins = plan.Integers(Origins);
        for (int row = 0; row < rows; row++)
            origins[row] = whole[2 * row];
        foreach (LanguageWindow window in Windows)
        {
            Span<int> ranges = plan.Integers(window.Ranges);
            for (int i = 0; i < whole.Length; i += 2)
            {
                int count = Math.Min(whole[i + 1], window.Length);
                ranges[i] = whole[i] + whole[i + 1] - count;
                ranges[i + 1] = count;
            }
        }
    }
}

/// <summary>What the layers that see the last tokens alone see.</summary>
/// <param name="Length">The most tokens of a sequence, a token itself included.</param>
/// <param name="Ranges">For each token its first cache row that is seen, and the number of them.</param>
internal sealed record LanguageWindow(int Length, GraphValue Ranges);

/// <summary>What the recurrent layers know of the sequences of a run.</summary>
/// <param name="Texts">One for each sequence.</param>
/// <param name="Places">
/// For each its first row, the number of its rows, the cell with what was before them, or -1 for nothing, and the cell for what is
/// behind them. All recurrent layers use the same numbers (<see cref="DeltaRule"/>).
/// </param>
/// <param name="Cells">The cells that there are.</param>
internal sealed record LanguageRuns(GraphAxis Texts, GraphValue Places, int Cells);

internal sealed partial class TransformerBuilder
{
    // What the reference adds to the sum of the squares of a query or a key.
    private const float LeastLength = 1e-6f;

    /// <summary>What lives between the runs of a language model with a row for each token: the keys and values.</summary>
    /// <param name="cacheRows">The rows of the cache, one for each token.</param>
    /// <param name="cacheType">F16, which needs half the memory, or F32, which rounds nothing.</param>
    internal IReadOnlyList<StateRequest> LanguageStates(int cacheRows, TensorType cacheType) =>
        [
            .. LayersOf(LayerKind.Attention)
                .SelectMany(layer =>
                    new[]
                    {
                        LanguageState("cache_k", layer, cacheRows, cacheType),
                        LanguageState("cache_v", layer, cacheRows, cacheType),
                    }
                ),
        ];

    /// <summary>
    /// What lives between its runs with a row, a cell, for what the recurrent layers keep of a whole sequence; empty without such
    /// layers.
    /// </summary>
    /// <param name="cells">The cells.</param>
    internal IReadOnlyList<StateRequest> TextStates(int cells) =>
        [.. LayersOf(LayerKind.Recurrent).SelectMany(layer => new[] { InputState(layer, cells), RuleState(layer, cells) })];

    /// <summary>For a language model.</summary>
    /// <param name="weights">The weights of the network, by its names.</param>
    /// <param name="capacity">The most tokens of a run, of all sequences together.</param>
    /// <param name="chosen">The most tokens of a run whose logits are wanted.</param>
    /// <param name="cacheRows">The rows of the cache that <see cref="LanguageStates"/> was asked for.</param>
    /// <param name="cacheType">Their type, as there.</param>
    /// <param name="cells">The cells that <see cref="TextStates"/> was asked for.</param>
    internal LanguageGraph Language(
        IReadOnlyDictionary<string, WeightRequest> weights,
        int capacity,
        int chosen,
        int cacheRows,
        TensorType cacheType,
        int cells = 0
    )
    {
        var graph = new Building(spec, new GraphBuilder(), weights);
        GraphBuilder builder = graph.Builder;
        GraphAxis rows = builder.Axis("tokens", capacity),
            chosenRows = builder.Axis("chosen", chosen);
        GraphValue ids = builder.Input("ids", TensorType.I32, rows, 1),
            positions = builder.Input("positions", TensorType.I32, rows, 1),
            targets = builder.Input("targets", TensorType.I32, rows, 1),
            ranges = builder.Input("ranges", TensorType.I32, rows, 2),
            choice = builder.Input("choice", TensorType.I32, chosenRows, 1);
        LanguageRuns? runs = null;
        if (LayersOf(LayerKind.Recurrent).Any())
        {
            // Each sequence writes a cell of its own.
            GraphAxis texts = builder.Axis("texts", Math.Min(capacity, cells));
            runs = new LanguageRuns(texts, builder.Input("runs", TensorType.I32, texts, 4), cells);
        }

        (GraphValue x, IReadOnlyList<LanguageWindow> windows, GraphValue? origins) = ReadLanguage(
            graph,
            ids,
            positions,
            ranges,
            (name, layer, made) => graph.Store(LanguageState(name, layer, cacheRows, cacheType), made, targets),
            runs
        );
        x = builder.SelectRows("chosen", x, choice);
        GraphValue logits = graph.Product("output", graph.Normalize("dec.output_norm", x, spec.Width));
        builder.Output(logits);
        return new LanguageGraph(
            builder.Build(),
            rows,
            chosenRows,
            ids,
            positions,
            targets,
            ranges,
            choice,
            logits,
            windows,
            origins,
            runs
        );
    }

    /// <summary>The embedding and the layers of a language model.</summary>
    /// <param name="graph">The graph, which gets further inputs for layers with a window.</param>
    /// <param name="ids">The tokens.</param>
    /// <param name="positions">The place of each in its sequence.</param>
    /// <param name="ranges">For each the first of the kept rows of its sequence, and the number of rows that it sees.</param>
    /// <param name="keep">
    /// Takes the name of a state, the number of a layer, and the keys or the values that the rows make there, and gives those
    /// that the rows look at.
    /// </param>
    /// <param name="runs">Where the recurrent layers find what is before the rows; null refuses such layers.</param>
    /// <returns>The rows behind the last layer, and what the layers with a window look at.</returns>
    private (GraphValue X, IReadOnlyList<LanguageWindow> Windows, GraphValue? Origins) ReadLanguage(
        Building graph,
        GraphValue ids,
        GraphValue positions,
        GraphValue ranges,
        Func<string, int, GraphValue, GraphValue> keep,
        LanguageRuns? runs = null
    )
    {
        LanguageSpec language = LanguagePart;
        GraphBuilder builder = graph.Builder;
        // Layers that are turned in the same way share one constant.
        List<(IReadOnlyList<float> Numbers, GraphValue Constant)> turns = [];
        foreach (LayerSpec spec in language.Layers.Where(layer => layer.Kind == LayerKind.Attention))
        {
            if (!turns.Exists(turn => turn.Numbers.SequenceEqual(spec.Frequencies)))
                turns.Add(
                    (
                        spec.Frequencies,
                        builder.Constant(Numbered("frequencies", turns.Count), spec.Frequencies.Count, spec.Frequencies.ToArray())
                    )
                );
        }

        LanguageWindow[] windows =
        [
            .. language
                .Layers.Select(layer => layer.Window)
                .Where(window => window > 0)
                .Distinct()
                .Select(window => new LanguageWindow(
                    window,
                    builder.Input(
                        string.Create(CultureInfo.InvariantCulture, $"ranges of {window}"),
                        TensorType.I32,
                        ids.Axis!,
                        2
                    )
                )),
        ];
        GraphValue? origins = windows.Length == 0 ? null : builder.Input("origins", TensorType.I32, ids.Axis!, 1);

        GraphValue x = builder.GetRows("dec.token_embd", graph.Weight("dec.token_embd.weight"), ids, spec.EmbeddingScale);
        for (int i = 0; i < DecoderStack.Layers; i++)
        {
            string layer = Layer("dec", i);
            LayerSpec own = language.Layers[i];
            GraphValue y = graph.Normalize($"{layer}.attn_norm", x, spec.Width),
                seen = own.Kind == LayerKind.Recurrent ? Remember(graph, i, y, runs) : Attend(i, own, y);
            x = builder.Add($"{layer}.attn_added", x, Behind($"{layer}.attn_post_norm", seen));

            y = graph.Normalize($"{layer}.ffn_norm", x, spec.Width);
            GraphValue gated = builder.Multiply(
                $"{layer}.ffn_gated",
                graph.Product($"{layer}.ffn_gate", y, spec.Activation),
                graph.Product($"{layer}.ffn_up", y)
            );
            x = builder.Add($"{layer}.ffn_added", x, Behind($"{layer}.ffn_post_norm", graph.Product($"{layer}.ffn_down", gated)));
        }

        return (x, windows, origins);

        // What a token finds among those before it.
        GraphValue Attend(int number, LayerSpec own, GraphValue y)
        {
            string layer = Layer("dec", number);
            GraphValue frequencies = turns.Find(turn => turn.Numbers.SequenceEqual(own.Frequencies)).Constant,
                q = Turned($"{layer}.attn_q", y, frequencies),
                keys = keep("cache_k", number, Turned($"{layer}.attn_k", y, frequencies)),
                values = keep("cache_v", number, graph.Product($"{layer}.attn_v", y));
            GraphValue seen = builder.Attention(
                $"{layer}.attn",
                q,
                keys,
                values,
                own.Window == 0 ? ranges : windows.Single(window => window.Length == own.Window).Ranges,
                table: null,
                DecoderStack.Heads,
                language.KeyValueHeads,
                language.HeadWidth,
                language.AttentionScale,
                own.Window == 0 ? null : origins
            );
            if (language.HasGate)
                seen = builder.Multiply(
                    $"{layer}.attn_gated",
                    seen,
                    graph.Product($"{layer}.attn_q_gate", y, Activation.Sigmoid)
                );
            return graph.Product($"{layer}.attn_output", seen);
        }

        // What a part of a layer gives.
        GraphValue Behind(string name, GraphValue x) => language.NormsAfterParts ? graph.Normalize(name, x, spec.Width) : x;

        // The queries or the keys, with their places in them.
        GraphValue Turned(string name, GraphValue x, GraphValue frequencies)
        {
            GraphValue made = graph.Product(name, x);
            if (language.HeadNorm == HeadNorm.BeforeRotation)
                made = graph.Normalize(name + "_norm", made, language.HeadWidth);
            made = builder.Rotate(
                name + "_turned",
                made,
                positions,
                frequencies,
                language.HeadWidth,
                turnedWidth: 2 * frequencies.Columns
            );
            return language.HeadNorm == HeadNorm.AfterRotation ? graph.Normalize(name + "_norm", made, language.HeadWidth) : made;
        }
    }

    /// <summary>A recurrent layer, without the norm before it.</summary>
    /// <param name="graph">The graph.</param>
    /// <param name="number">The number of the layer.</param>
    /// <param name="y">Its rows.</param>
    /// <param name="runs">What was before the rows.</param>
    private GraphValue Remember(Building graph, int number, GraphValue y, LanguageRuns? runs)
    {
        if (runs is null)
            throw new InvalidOperationException("A recurrent layer needs cells for what it keeps.");
        RecurrentSpec recurrent = RecurrentPart;
        GraphBuilder builder = graph.Builder;
        string layer = Layer("dec", number);
        int width = recurrent.HeadWidth;
        GraphValue mixed = builder.Unary(
                $"{layer}.ssm_mixed",
                builder.Convolve(
                    $"{layer}.ssm_conv",
                    graph.Product($"{layer}.attn_qkv", y),
                    graph.Weight($"{layer}.ssm_conv.weight"),
                    builder.State(InputState(number, runs.Cells)),
                    runs.Places
                ),
                UnaryKind.Swish
            ),
            gate = graph.Product($"{layer}.attn_gate", y, Activation.Swish);
        GraphValue learned = builder.DeltaRule(
            $"{layer}.ssm",
            Directed($"{layer}.ssm_q", 0, 1f / width),
            Directed($"{layer}.ssm_k", recurrent.KeyColumns, 1 / MathF.Sqrt(width)),
            builder.Slice($"{layer}.ssm_v", mixed, 2 * recurrent.KeyColumns, recurrent.ValueColumns),
            graph.Product($"{layer}.ssm_beta", y, Activation.Sigmoid),
            graph.Product($"{layer}.ssm_alpha", y),
            graph.Weight($"{layer}.ssm_rates"),
            builder.State(RuleState(number, runs.Cells)),
            runs.Places,
            recurrent.KeyHeads,
            recurrent.ValueHeads,
            width,
            recurrent.Sharing
        );
        return graph.Product(
            $"{layer}.ssm_out",
            builder.Multiply($"{layer}.ssm_gated", graph.Normalize($"{layer}.ssm_norm", learned, width), gate)
        );

        // Heads of the length 1, times a factor: the root of a sum of squares is that of their mean times the root of the width.
        GraphValue Directed(string name, int start, float factor)
        {
            float[] factors = new float[width];
            factors.AsSpan().Fill(factor);
            return builder.Normalize(
                name + "_norm",
                builder.Slice(name, mixed, start, recurrent.KeyColumns),
                builder.Constant(name + "_factor", width, factors),
                LeastLength / width,
                width
            );
        }
    }

    private IEnumerable<int> LayersOf(LayerKind kind) =>
        LanguagePart.Layers.Index().Where(layer => layer.Item.Kind == kind).Select(layer => layer.Index);

    private RecurrentSpec RecurrentPart =>
        LanguagePart.Recurrent ?? throw new InvalidOperationException("The network has no recurrent layers.");

    // The first has the plain name.
    private static string Numbered(string name, int number) =>
        number == 0 ? name : string.Create(CultureInfo.InvariantCulture, $"{name} {number}");

    private LanguageSpec LanguagePart =>
        spec.Language ?? throw new InvalidOperationException("The network is no language model.");

    private IEnumerable<WeightNeed> LanguageNeeds(LanguageSpec language)
    {
        int width = spec.Width,
            heads = DecoderStack.Heads * language.HeadWidth,
            shared = language.KeyValueHeads * language.HeadWidth;
        yield return new WeightNeed("dec.token_embd.weight", WeightUse.Matrix, spec.TokenRows, width);
        for (int i = 0; i < DecoderStack.Layers; i++)
        {
            string layer = Layer("dec", i);
            bool isRecurrent = language.Layers[i].Kind == LayerKind.Recurrent;
            foreach (WeightNeed need in isRecurrent ? RecurrentNeeds(layer) : AttentionNeeds(layer))
                yield return need;
            foreach (
                (string name, int rows, int columns) in new[]
                {
                    ("ffn_gate", DecoderStack.FeedForward, width),
                    ("ffn_up", DecoderStack.FeedForward, width),
                    ("ffn_down", width, DecoderStack.FeedForward),
                }
            )
                yield return new WeightNeed($"{layer}.{name}.weight", WeightUse.Matrix, rows, columns);
            yield return new WeightNeed($"{layer}.attn_norm.weight", WeightUse.Vector, 1, width);
            yield return new WeightNeed($"{layer}.ffn_norm.weight", WeightUse.Vector, 1, width);
            if (language.NormsAfterParts)
            {
                yield return new WeightNeed($"{layer}.attn_post_norm.weight", WeightUse.Vector, 1, width);
                yield return new WeightNeed($"{layer}.ffn_post_norm.weight", WeightUse.Vector, 1, width);
            }
        }

        yield return new WeightNeed("dec.output_norm.weight", WeightUse.Vector, 1, width);
        yield return new WeightNeed(WeightSet.Output, WeightUse.Matrix, spec.TokenRows, width);

        IEnumerable<WeightNeed> AttentionNeeds(string layer)
        {
            foreach (
                (string name, int rows, int columns) in new[]
                {
                    ("attn_q", heads, width),
                    ("attn_k", shared, width),
                    ("attn_v", shared, width),
                    ("attn_output", width, heads),
                }
            )
            {
                yield return new WeightNeed($"{layer}.{name}.weight", WeightUse.Matrix, rows, columns);
                if (language.HasBiases && name != "attn_output")
                    yield return new WeightNeed($"{layer}.{name}.bias", WeightUse.Vector, 1, rows);
            }

            if (language.HasGate)
                yield return new WeightNeed($"{layer}.attn_q_gate.weight", WeightUse.Matrix, heads, width);
            if (language.HeadNorm != HeadNorm.None)
            {
                yield return new WeightNeed($"{layer}.attn_q_norm.weight", WeightUse.Vector, 1, language.HeadWidth);
                yield return new WeightNeed($"{layer}.attn_k_norm.weight", WeightUse.Vector, 1, language.HeadWidth);
            }
        }

        IEnumerable<WeightNeed> RecurrentNeeds(string layer)
        {
            RecurrentSpec recurrent = RecurrentPart;
            foreach (
                (string name, int rows, int columns) in new[]
                {
                    ("attn_qkv", recurrent.Channels, width),
                    ("attn_gate", recurrent.ValueColumns, width),
                    ("ssm_beta", recurrent.ValueHeads, width),
                    ("ssm_alpha", recurrent.ValueHeads, width),
                    ("ssm_out", width, recurrent.ValueColumns),
                }
            )
                yield return new WeightNeed($"{layer}.{name}.weight", WeightUse.Matrix, rows, columns);
            yield return new WeightNeed($"{layer}.ssm_alpha.bias", WeightUse.Vector, 1, recurrent.ValueHeads);
            yield return new WeightNeed($"{layer}.ssm_rates", WeightUse.Vector, 1, recurrent.ValueHeads);
            yield return new WeightNeed($"{layer}.ssm_norm.weight", WeightUse.Vector, 1, recurrent.HeadWidth);
            yield return new WeightNeed($"{layer}.ssm_conv.weight", WeightUse.Convolution, recurrent.Channels, recurrent.Taps);
        }
    }

    /// <summary>The last inputs of a convolution.</summary>
    private StateRequest InputState(int layer, int cells) =>
        new(
            string.Create(CultureInfo.InvariantCulture, $"text_inputs.{layer}"),
            TensorType.F32,
            cells,
            (RecurrentPart.Taps - 1) * RecurrentPart.Channels
        );

    /// <summary>The matrices of a delta rule.</summary>
    private StateRequest RuleState(int layer, int cells) =>
        new(
            string.Create(CultureInfo.InvariantCulture, $"text_rule.{layer}"),
            TensorType.F32,
            cells,
            RecurrentPart.ValueColumns * RecurrentPart.HeadWidth
        );

    private StateRequest LanguageState(string name, int layer, int rows, TensorType type) =>
        new(
            string.Create(CultureInfo.InvariantCulture, $"{name}.{layer}"),
            type,
            rows,
            LanguagePart.KeyValueHeads * LanguagePart.HeadWidth
        );
}
