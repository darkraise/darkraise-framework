using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Architectures;

/// <summary>
/// The language models of the form of Llama: a decoder alone, root mean square norms before its layers, rotary positions and a
/// gate in the feed-forward part. Llama, Mistral, Qwen2, Qwen3 and the dense HunYuan models differ in how they make the queries
/// and keys. Gemma 3 also normalizes what each part gives, and most of its layers see the last tokens alone. Most layers of
/// Qwen3.5 have no attention but a state that each token changes.
/// </summary>
internal static class DecoderFamily
{
    internal const string Llama = "llama";
    internal const string Mistral = "mistral";
    internal const string Qwen2 = "qwen2";
    internal const string Qwen3 = "qwen3";
    internal const string HunYuan = "hunyuan_v1_dense";

    internal const string Gemma3 = "gemma3_text";
    internal const string Qwen35 = "qwen3_5_text";

    /// <summary>The setting with the kind of each layer, and the kinds.</summary>
    internal const string LayerTypes = "layer_types";
    internal const string FullLayer = "full_attention";
    internal const string WindowedLayer = "sliding_attention";
    internal const string RecurrentLayer = "linear_attention";

    /// <summary>The setting that gives every layer of this number attention, where the kinds are not listed.</summary>
    internal const string AttentionPeriod = "full_attention_interval";

    /// <summary>The sizes of recurrent layers.</summary>
    internal const string RecurrentKeyHeads = "linear_num_key_heads";
    internal const string RecurrentValueHeads = "linear_num_value_heads";
    internal const string RecurrentKeyWidth = "linear_key_head_dim";
    internal const string RecurrentValueWidth = "linear_value_head_dim";
    internal const string RecurrentTaps = "linear_conv_kernel_dim";

    /// <summary>The setting with the part of a head that rotary positions turn.</summary>
    internal const string TurnedPart = "partial_rotary_factor";

    /// <summary>The setting with the tokens that a layer with a window sees.</summary>
    internal const string Window = "sliding_window";

    /// <summary>The setting that makes every layer of this number a full one, where the kinds are not listed.</summary>
    internal const string WindowPattern = "sliding_window_pattern";

    /// <summary>The setting whose root the products of queries and keys are divided by.</summary>
    internal const string ScaledWidth = "query_pre_attn_scalar";

    /// <summary>The name that GGUF files have for a Gemma 3 that makes vectors and sees both sides of a token.</summary>
    internal const string GemmaEmbedding = "gemma-embedding";

    /// <summary>Whether a token sees what follows it too.</summary>
    internal const string BothSides = "use_bidirectional_attention";

    private const string NetworkSuffix = "ForCausalLM";

    // The networks with images, of which only the part for texts is used.
    private static readonly Dictionary<string, string> NetworksWithImages = new(StringComparer.Ordinal)
    {
        [Gemma3] = "Gemma3ForConditionalGeneration",
        [Qwen35] = "Qwen3_5ForConditionalGeneration",
    };

    // The widest head of a recurrent layer, and the most rows that its convolution looks at.
    private const int MaxRecurrentWidth = 256;
    private const int MaxTaps = 16;

    // The most numbers that a recurrent layer keeps of a text.
    private const int MaxStateNumbers = 1 << 24;

    // Where the weights of a model of transformers lie. The second and the third are those of models with images, and the last
    // one is that of a network without an output.
    private static readonly string[] Roots = ["model.", "language_model.model.", "model.language_model.", ""];

    // The networks without an output, which only make vectors.
    private static readonly string[] NetworksOfVectors = ["Gemma3TextModel", "Qwen3Model"];

    /// <summary>What ends a turn of a chat with Gemma 3.</summary>
    internal const string Gemma3End = "<end_of_turn>";

    /// <summary>How Google's settings for Gemma 3 choose tokens.</summary>
    internal static SamplingChoice Gemma3Sampling { get; } =
        new()
        {
            Temperature = 1,
            TopK = 64,
            TopP = 0.95f,
        };

    /// <summary>The texts that end a turn and a text of Qwen3.5.</summary>
    internal static IReadOnlyList<string> Qwen35Ends { get; } = ["<|im_end|>", "<|endoftext|>"];

    /// <summary>How the publisher of Qwen3.5 advises to choose tokens when the model thinks.</summary>
    internal static SamplingChoice Qwen35Sampling { get; } =
        new()
        {
            Temperature = 1,
            TopK = 20,
            TopP = 0.95f,
            PresencePenalty = 1.5f,
        };

    /// <summary>What transformers takes for a setting that a file of Qwen3.5 leaves out.</summary>
    internal static IReadOnlyDictionary<string, object> Qwen35Defaults { get; } =
        new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["vocab_size"] = 248_320.0,
            ["hidden_size"] = 4096.0,
            ["intermediate_size"] = 12_288.0,
            ["num_hidden_layers"] = 32.0,
            ["num_attention_heads"] = 16.0,
            ["num_key_value_heads"] = 4.0,
            ["head_dim"] = 256.0,
            ["max_position_embeddings"] = 32_768.0,
            [TurnedPart] = 0.25,
            [RecurrentTaps] = 4.0,
            [RecurrentKeyWidth] = 128.0,
            [RecurrentValueWidth] = 128.0,
            [RecurrentKeyHeads] = 16.0,
            [RecurrentValueHeads] = 32.0,
        };

    /// <summary>What transformers takes for a setting that a file of Gemma 3 leaves out. Google's own leave out most.</summary>
    internal static IReadOnlyDictionary<string, object> Gemma3Defaults { get; } =
        new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["vocab_size"] = 262_208.0,
            ["hidden_size"] = 2304.0,
            ["intermediate_size"] = 9216.0,
            ["num_hidden_layers"] = 26.0,
            ["num_attention_heads"] = 8.0,
            ["num_key_value_heads"] = 4.0,
            ["head_dim"] = 256.0,
            ["max_position_embeddings"] = 131_072.0,
            [ModelConfig.TiesOutput] = true,
            [ScaledWidth] = 256.0,
            [Window] = 4096.0,
        };

    /// <summary>The names that GGUF files have for the families. A Mistral model is called Llama there.</summary>
    internal static IReadOnlyDictionary<string, string> GgufNames { get; } =
        new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [GemmaEmbedding] = Gemma3,
            ["gemma3"] = Gemma3,
            ["hunyuan-dense"] = HunYuan,
            ["llama"] = Llama,
            ["qwen2"] = Qwen2,
            ["qwen3"] = Qwen3,
            ["qwen35"] = Qwen35,
        };

    /// <summary>The families whose models can make vectors.</summary>
    internal static IReadOnlyList<string> OfVectors { get; } = [Gemma3, Qwen3];

    /// <param name="config">What the files say about the network.</param>
    /// <param name="vectors">The head of a model that makes vectors; null for one that continues texts.</param>
    /// <param name="limits">The sizes that the files may declare.</param>
    /// <exception cref="FileFormatException">A setting is missing, over a limit, or asks for what is not supported.</exception>
    internal static TransformerSpec Read(ModelConfig config, HeadSpec? vectors, InferenceLimits limits)
    {
        foreach (string network in config.Texts("architectures"))
        {
            if (
                !network.EndsWith(NetworkSuffix, StringComparison.Ordinal)
                && network != NetworksWithImages.GetValueOrDefault(config.Architecture)
                && (vectors is null || !NetworksOfVectors.Contains(network))
            )
                throw new UnsupportedFormatException(
                    $"The model is a {FileCursor.Quote(network)}. Of its family only networks that continue texts (…{NetworkSuffix}) are supported, and those that make vectors when the {VectorSettings.ModulesFile} of sentence-transformers lies beside them."
                );
        }

        Refuse(config.Flag("attention_bias", false), "biases in its attention");
        Refuse(config.Flag("mlp_bias", false), "biases behind its attention");
        bool isGemma = config.Architecture == Gemma3,
            isQwen35 = config.Architecture == Qwen35;
        Refuse(
            !config.Flag("is_causal", true) || (!isGemma && config.Flag(BothSides, false)),
            "attention to what follows a token"
        );
        if (isGemma)
        {
            foreach (string name in new[] { "attn_logit_softcapping", "final_logit_softcapping" })
                Refuse(config.Number(name, 0) != 0, $"a {name}");
        }

        int width = config.Columns("hidden_size"),
            heads = config.Columns("num_attention_heads"),
            shared = config.Has("num_key_value_heads") ? config.Columns("num_key_value_heads") : heads,
            headWidth = config.Has("head_dim") ? config.Columns("head_dim") : WidthOfHead(width, heads);
        if (heads % shared != 0)
            throw new MalformedFileException(
                string.Create(CultureInfo.InvariantCulture, $"The model has {heads} heads, which cannot share {shared} of keys.")
            );
        if (headWidth % 2 != 0)
            throw new MalformedFileException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The heads of the model have {headWidth} columns, which are no pairs for rotary positions."
                )
            );
        if ((long)heads * headWidth > limits.MaxWidth)
            throw new InferenceLimitExceededException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The model has {heads} heads of {headWidth} columns, and {limits.MaxWidth} columns are allowed."
                )
            );
        int layers = config.Layers("num_hidden_layers");
        LayerSpec[] list =
            isGemma ? ReadGemma3Layers(config, layers, headWidth)
            : isQwen35 ? ReadQwen35Layers(config, layers, headWidth)
            : ReadEqualLayers(config, layers, headWidth);
        return new TransformerSpec
        {
            Architecture = config.Architecture,
            Width = width,
            Decoder = new StackSpec(layers, heads, config.Columns("intermediate_size")),
            Head = vectors,
            Language = new LanguageSpec(
                shared,
                headWidth,
                config.Architecture switch
                {
                    Qwen3 or Gemma3 or Qwen35 => HeadNorm.BeforeRotation,
                    HunYuan => HeadNorm.AfterRotation,
                    _ => HeadNorm.None,
                },
                HasBiases: config.Architecture == Qwen2,
                1 / MathF.Sqrt(isGemma ? config.Positive(ScaledWidth, headWidth) : headWidth),
                list
            )
            {
                NormsAfterParts = isGemma,
                HasGate = isQwen35,
                Recurrent = Array.Exists(list, layer => layer.Kind == LayerKind.Recurrent) ? ReadRecurrent(config, limits) : null,
                SeesBothSides = isGemma && config.Flag(BothSides, false),
            },
            Activation =
                isGemma && !config.Has("hidden_activation") ? Compute.Activation.GeluTanh
                : isGemma ? config.Activation("hidden_activation")
                : config.Has("hidden_act") ? config.Activation("hidden_act")
                : Compute.Activation.Swish,
            Epsilon = config.Positive("rms_norm_eps", config.Architecture == HunYuan ? 1e-5f : 1e-6f),
            TokenRows = config.Count("vocab_size", limits.MaxVocabulary),
            EmbeddingScale = isGemma ? MathF.Sqrt(width) : 1,
            Positions = Math.Min(config.Count("max_position_embeddings", int.MaxValue), MostInWindow(config)),
        };
    }

    /// <summary>The names of the weights.</summary>
    /// <param name="config">What the files say about the network.</param>
    /// <param name="spec">The network.</param>
    /// <param name="weights">The weights that the files have.</param>
    internal static NameMap Names(ModelConfig config, TransformerSpec spec, IReadOnlyDictionary<string, WeightEntry> weights)
    {
        bool isGguf = config.Naming == WeightNaming.Gguf,
            isGemma = config.Architecture == Gemma3,
            isQwen35 = config.Architecture == Qwen35,
            isTied = config.Flag(ModelConfig.TiesOutput, false);
        Dictionary<string, string[]> lines = new(StringComparer.Ordinal);
        const string layer = "dec.blk.N.";
        string root =
                (
                    isGemma || isQwen35 || spec.Head is not null
                        ? Roots.FirstOrDefault(name => weights.ContainsKey(name + "embed_tokens.weight"))
                        : null
                ) ?? Roots[0],
            stored = isGguf ? "blk.{N}." : root + "layers.{N}.",
            tokens = isGguf ? "token_embd" : root + "embed_tokens";
        Add("dec.token_embd", tokens);
        Add("dec.output_norm", isGguf ? "output_norm" : root + "norm");
        Add(
            "output",
            isTied ? tokens
                : isGguf ? "output"
                : root == Roots[1] ? "language_model." + ModelConfig.OutputMatrix
                : ModelConfig.OutputMatrix
        );
        LanguageSpec language = spec.Language!;
        bool normsFirst = language.HeadNorm == HeadNorm.BeforeRotation;
        foreach (
            (string name, string transformers) in new[]
            {
                ("attn_norm", "input_layernorm"),
                ("attn_q", "self_attn.q_proj"),
                ("attn_k", "self_attn.k_proj"),
                ("attn_v", "self_attn.v_proj"),
                ("attn_output", "self_attn.o_proj"),
                ("attn_q_norm", normsFirst ? "self_attn.q_norm" : "self_attn.query_layernorm"),
                ("attn_k_norm", normsFirst ? "self_attn.k_norm" : "self_attn.key_layernorm"),
                ("ffn_gate", "mlp.gate_proj"),
                ("ffn_up", "mlp.up_proj"),
                ("ffn_down", "mlp.down_proj"),
            }
        )
            Add(layer + name, stored + (isGguf ? name : transformers));
        Add(
            layer + "ffn_norm",
            stored
                + (
                    !isGguf
                        ? isGemma
                            ? "pre_feedforward_layernorm"
                            : "post_attention_layernorm"
                        : isQwen35
                            ? "post_attention_norm"
                            : "ffn_norm"
                )
        );
        if (isGemma)
        {
            Add(layer + "attn_post_norm", stored + (isGguf ? "post_attention_norm" : "post_attention_layernorm"));
            Add(layer + "ffn_post_norm", stored + (isGguf ? "post_ffw_norm" : "post_feedforward_layernorm"));
        }

        // llama.cpp turns neighbouring columns of Llama and those half a head apart of all others, so its converter puts the
        // rows that make the two columns of a pair beside each other.
        Dictionary<string, RowChoice> rows = new(StringComparer.Ordinal);
        int heads = spec.Decoder!.Heads,
            shared = language.KeyValueHeads;
        if (isGguf && config.Architecture == Llama)
        {
            rows.Add(layer + "attn_q.weight", RowChoice.Paired(heads * language.HeadWidth, heads));
            rows.Add(layer + "attn_k.weight", RowChoice.Paired(shared * language.HeadWidth, shared));
        }

        // The gate of the attention is the second half of each head of the queries.
        if (language.HasGate)
        {
            lines.Add(layer + "attn_q_gate.weight", lines[layer + "attn_q.weight"]);
            rows.Add(layer + "attn_q.weight", RowChoice.HalfOfHeads(heads, language.HeadWidth, isSecond: false));
            rows.Add(layer + "attn_q_gate.weight", RowChoice.HalfOfHeads(heads, language.HeadWidth, isSecond: true));
        }

        Dictionary<string, Func<float, float>> numbers = new(StringComparer.Ordinal);
        if ((isGemma || isQwen35) && !isGguf)
        {
            foreach (string name in lines.Keys.Where(name => name.EndsWith("_norm.weight", StringComparison.Ordinal)))
                numbers.Add(name, number => number + 1);
        }

        if (language.Recurrent is { } recurrent)
            AddRecurrent(recurrent);
        return new NameMap(lines, rows, numbers);

        void AddRecurrent(RecurrentSpec recurrent)
        {
            const string part = "linear_attn.";
            foreach (
                (string name, string gguf, string transformers) in new[]
                {
                    ("ssm_conv.weight", "ssm_conv1d.weight", "conv1d.weight"),
                    ("ssm_alpha.bias", "ssm_dt.bias", "dt_bias"),
                    ("ssm_rates", "ssm_a", "A_log"),
                    ("ssm_norm.weight", "ssm_norm.weight", "norm.weight"),
                    ("ssm_out.weight", "ssm_out.weight", "out_proj.weight"),
                }
            )
                lines.Add(layer + name, [stored + (isGguf ? gguf : part + transformers)]);
            if (!isGguf)
                numbers.Add(layer + "ssm_rates", number => -MathF.Exp(number));
            AddPair(
                "attn_qkv",
                "attn_gate",
                "attn_qkv_gate",
                "in_proj_qkv",
                "in_proj_z",
                recurrent.Channels,
                recurrent.ValueColumns
            );
            AddPair(
                "ssm_beta",
                "ssm_alpha",
                "ssm_beta_alpha",
                "in_proj_b",
                "in_proj_a",
                recurrent.ValueHeads,
                recurrent.ValueHeads
            );

            // Newer GGUF files have two matrices of the same input in one, one behind the other.
            void AddPair(
                string first,
                string second,
                string merged,
                string ofFirst,
                string ofSecond,
                int firstRows,
                int secondRows
            )
            {
                if (isGguf && weights.Keys.Any(name => name.EndsWith($".{merged}.weight", StringComparison.Ordinal)))
                {
                    int all = firstRows + secondRows;
                    foreach (
                        (string name, int start, int count) in new[] { (first, 0, firstRows), (second, firstRows, secondRows) }
                    )
                    {
                        lines.Add($"{layer}{name}.weight", [$"{stored}{merged}.weight"]);
                        rows.Add($"{layer}{name}.weight", RowChoice.Part(all, start, count));
                    }

                    return;
                }

                foreach ((string name, string transformers) in new[] { (first, ofFirst), (second, ofSecond) })
                    lines.Add($"{layer}{name}.weight", [$"{stored}{(isGguf ? name : part + transformers)}.weight"]);
            }
        }

        void Add(string name, string from)
        {
            foreach (string kind in new[] { ".weight", ".bias" })
                lines.Add(name + kind, [from + kind]);
        }
    }

    private static int WidthOfHead(int width, int heads) =>
        width % heads == 0
            ? width / heads
            : throw new MalformedFileException(
                string.Create(CultureInfo.InvariantCulture, $"The model has {width} columns, which {heads} heads cannot share.")
            );

    // A token of these models sees only the last ones before it, in some layers or in all. A text that is no longer than the
    // window is the same with and without it, so the window is the most that a text may have.
    private static int MostInWindow(ModelConfig config)
    {
        bool isUsed = config.Architecture switch
        {
            Mistral => config.Has(Window),
            Qwen2 or Qwen3 => config.Flag("use_sliding_window", false)
                && config.Has(Window)
                && (
                    config.Has(LayerTypes)
                        ? config.Texts(LayerTypes).Contains(WindowedLayer)
                        : config.Number("max_window_layers", 28) < config.Layers("num_hidden_layers")
                ),
            _ => false,
        };
        return isUsed ? config.Count(Window, int.MaxValue) : int.MaxValue;
    }

    private static LayerSpec[] ReadEqualLayers(ModelConfig config, int layers, int headWidth)
    {
        Refuse(config.Has(ModelConfig.RotaryOfLayers), "rotary positions that differ from layer to layer");
        double theta = config.Number(ModelConfig.Rotary + "rope_theta", config.Number("rope_theta", 10_000));
        LayerSpec layer = new(ReadFrequencies(config, headWidth, theta, ModelConfig.Rotary), 0);
        return [.. Enumerable.Repeat(layer, layers)];
    }

    private static LayerSpec[] ReadQwen35Layers(ModelConfig config, int layers, int headWidth)
    {
        Refuse(config.Has(ModelConfig.RotaryOfLayers), "rotary positions that differ from layer to layer");
        // The part is a quotient, which a number of 32 bits rounds.
        double turned = Math.Round(
            headWidth * (double)config.Number(ModelConfig.Rotary + TurnedPart, config.Number(TurnedPart, 1)),
            3
        );
        if (turned is not (>= 2 and <= ushort.MaxValue) || turned > headWidth || turned % 2 != 0)
            throw new UnsupportedFormatException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The model turns {turned} of the {headWidth} columns of its heads, which are no pairs of them."
                )
            );
        double theta = config.Number(ModelConfig.Rotary + "rope_theta", config.Number("rope_theta", 10_000));
        LayerSpec attention = new(ReadFrequencies(config, (int)turned, theta, ModelConfig.Rotary), 0),
            recurrent = new([], 0) { Kind = LayerKind.Recurrent };
        int period = config.Has(AttentionPeriod) ? config.Count(AttentionPeriod, int.MaxValue) : 4;
        LayerSpec[] list = ReadKinds(config, layers, FullLayer, attention, RecurrentLayer, recurrent)
            ?? [.. Enumerable.Range(1, layers).Select(layer => layer % period == 0 ? attention : recurrent)];
        Refuse(!list.Contains(attention), "no layer with attention");
        return list;
    }

    private static RecurrentSpec ReadRecurrent(ModelConfig config, InferenceLimits limits)
    {
        int keys = config.Columns(RecurrentKeyHeads),
            values = config.Columns(RecurrentValueHeads),
            width = config.Count(RecurrentKeyWidth, MaxRecurrentWidth),
            taps = config.Count(RecurrentTaps, MaxTaps);
        Refuse(taps == 1, "recurrent layers that look at one token alone");
        Refuse(
            config.Columns(RecurrentValueWidth) != width,
            "recurrent layers whose keys and values have heads of different widths"
        );
        if (width % 4 != 0 || values % keys != 0)
            throw new UnsupportedFormatException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The model has recurrent layers with {keys} heads of keys and {values} of values, of {width} columns each, which is not supported."
                )
            );
        long channels = (2L * keys + values) * width,
            state = Math.Max((long)values * width * width, (taps - 1) * channels);
        if (channels > limits.MaxWidth || state > MaxStateNumbers)
            throw new InferenceLimitExceededException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The model has recurrent layers of {channels} columns that keep {state} numbers of a text. {limits.MaxWidth} columns and {MaxStateNumbers} numbers are allowed."
                )
            );
        return new RecurrentSpec(
            keys,
            values,
            width,
            taps,
            // The converter of llama.cpp puts the value heads into another order.
            config.Naming == WeightNaming.Gguf
                ? Compute.HeadSharing.Alternating
                : Compute.HeadSharing.Neighbours
        );
    }

    // The layers by their listed kinds; null when they are not listed.
    private static LayerSpec[]? ReadKinds(
        ModelConfig config,
        int layers,
        string firstKind,
        LayerSpec first,
        string secondKind,
        LayerSpec second
    )
    {
        if (!config.Has(LayerTypes))
            return null;
        IReadOnlyList<string> types = config.Texts(LayerTypes);
        if (types.Count != layers)
            throw new MalformedFileException(
                string.Create(CultureInfo.InvariantCulture, $"The model has {layers} layers and the kinds of {types.Count}.")
            );
        return
        [
            .. types.Select(type =>
                type == firstKind ? first
                : type == secondKind ? second
                : throw new UnsupportedFormatException(
                    $"The model has a layer of the kind {FileCursor.Quote(type)}, which is not supported."
                )
            ),
        ];
    }

    // The older settings have a base for each kind of layer and a scaling that is for the full ones alone.
    private static LayerSpec[] ReadGemma3Layers(ModelConfig config, int layers, int headWidth)
    {
        if (config.Has(ModelConfig.RotaryOfAnother))
            throw new UnsupportedFormatException(
                $"The model has rotary positions for {FileCursor.Quote(config.Text(ModelConfig.RotaryOfAnother))}, which is no kind of its layers."
            );
        bool differ = config.Has(ModelConfig.RotaryOfLayers);
        string ofFull = differ ? ModelConfig.RotaryOfFull : ModelConfig.Rotary;
        const string ofWindowed = ModelConfig.RotaryOfWindowed;
        LayerSpec full = new(
            ReadFrequencies(
                config,
                headWidth,
                config.Number(ofFull + "rope_theta", config.Number("rope_theta", 1_000_000)),
                ofFull
            ),
            0
        );
        bool needsWindow = !config.Has(LayerTypes) || config.Texts(LayerTypes).Contains(WindowedLayer);
        int window = needsWindow && config.Has(Window) ? config.Count(Window, int.MaxValue) : 0;
        // A model that sees both sides is given the tokens of both together, and half of them on each side beside its own.
        if (window > 0 && config.Flag(BothSides, false))
            window = window / 2 * 2 + 1;
        LayerSpec windowed =
            window == 0
                ? full
                : new(
                    ReadFrequencies(
                        config,
                        headWidth,
                        config.Number(ofWindowed + "rope_theta", config.Number("rope_local_base_freq", 10_000)),
                        ofWindowed
                    ),
                    window
                );
        int period = config.Has(WindowPattern) ? config.Count(WindowPattern, int.MaxValue) : 6;
        return ReadKinds(config, layers, FullLayer, full, WindowedLayer, windowed)
            ?? [.. Enumerable.Range(1, layers).Select(layer => layer % period == 0 ? full : windowed)];
    }

    // How far each pair of columns is turned from one position to the next, of those of a head that are turned. The settings begin
    // with the prefix.
    private static float[] ReadFrequencies(ModelConfig config, int turnedWidth, double theta, string prefix)
    {
        Refuse(
            config.Architecture != Qwen35 && config.Number(prefix + TurnedPart, config.Number(TurnedPart, 1)) != 1,
            "heads that are turned in part"
        );
        string type =
            config.Has(prefix + "rope_type") ? config.Text(prefix + "rope_type")
            : config.Has(prefix + "type") ? config.Text(prefix + "type")
            : "default";
        Refuse(
            !config.Has(prefix + "rope_type") && !config.Has(prefix + "type") && config.Number(prefix + "factor", 1) != 1,
            "rotary positions with a factor of no type"
        );
        bool isLlama3 = type == "llama3";
        double factor = 1;
        if (type == "dynamic" && config.Architecture == HunYuan && config.Has(ModelConfig.Rotary + "alpha"))
            theta *= Math.Pow(config.Number(ModelConfig.Rotary + "alpha", 1), turnedWidth / (turnedWidth - 2.0));
        else if (type == "linear" && config.Architecture == Gemma3)
            factor = config.Has(prefix + "factor")
                ? config.Positive(prefix + "factor", 1)
                : throw new MalformedFileException("The model has rotary positions of the type 'linear' without a factor.");
        else if (type != "default" && !isLlama3)
            throw new UnsupportedFormatException(
                $"The model has rotary positions of the type {FileCursor.Quote(type)}, which are not supported."
            );

        IReadOnlyList<float>? divisors = config.RotaryDivisors;
        if (divisors is not null && divisors.Count != turnedWidth / 2)
            throw new MalformedFileException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The model has {divisors.Count} divisors for the rotary positions of {turnedWidth} columns."
                )
            );
        float[] frequencies = new float[turnedWidth / 2];
        for (int i = 0; i < frequencies.Length; i++)
        {
            double frequency = Math.Pow(theta, -2.0 * i / turnedWidth) / factor;
            if (isLlama3)
                frequency = Stretch(config, frequency);
            if (divisors is not null)
                frequency /= divisors[i];
            frequencies[i] = (float)frequency;
            if (!float.IsFinite(frequencies[i]) || frequency < 0)
                throw new MalformedFileException("The settings of the model give rotary positions that are no numbers.");
        }

        return frequencies;
    }

    // Llama 3 slows down what turns once in many tokens and leaves the rest, with a soft border between the two.
    private static double Stretch(ModelConfig config, double frequency)
    {
        double factor = Setting("factor"),
            low = Setting("low_freq_factor"),
            high = Setting("high_freq_factor");
        const string trained = ModelConfig.Rotary + "original_max_position_embeddings";
        int context = config.Count(config.Has(trained) ? trained : "max_position_embeddings", int.MaxValue);
        double turns = context * frequency / (2 * Math.PI);
        if (turns > high)
            return frequency;
        if (turns < low)
            return frequency / factor;
        double share = (turns - low) / (high - low);
        return (1 - share) * frequency / factor + share * frequency;

        double Setting(string name) =>
            config.Has(ModelConfig.Rotary + name)
                ? config.Number(ModelConfig.Rotary + name, 0)
                : throw new MalformedFileException($"The model has rotary positions of the type 'llama3' without a {name}.");
    }

    private static void Refuse(bool condition, string what)
    {
        if (condition)
            throw new UnsupportedFormatException($"The model has {what}, which is not supported.");
    }
}
