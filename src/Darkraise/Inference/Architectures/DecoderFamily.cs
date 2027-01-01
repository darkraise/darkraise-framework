using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Architectures;

/// <summary>
/// The language models of the form of Llama: a decoder alone, root mean square norms before its layers, rotary positions and a
/// gate in the feed-forward part. Llama, Mistral, Qwen2, Qwen3 and the dense HunYuan models differ in how they make the queries
/// and keys.
/// </summary>
internal static class DecoderFamily
{
    internal const string Llama = "llama";
    internal const string Mistral = "mistral";
    internal const string Qwen2 = "qwen2";
    internal const string Qwen3 = "qwen3";
    internal const string HunYuan = "hunyuan_v1_dense";

    private const string NetworkSuffix = "ForCausalLM";

    /// <summary>The names that GGUF files have for the families. A Mistral model is called Llama there.</summary>
    internal static IReadOnlyDictionary<string, string> GgufNames { get; } =
        new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["hunyuan-dense"] = HunYuan,
            ["llama"] = Llama,
            ["qwen2"] = Qwen2,
            ["qwen3"] = Qwen3,
        };

    /// <exception cref="FileFormatException">A setting is missing, over a limit, or asks for what is not supported.</exception>
    internal static TransformerSpec Read(ModelConfig config, InferenceLimits limits)
    {
        foreach (string network in config.Texts("architectures"))
        {
            if (!network.EndsWith(NetworkSuffix, StringComparison.Ordinal))
                throw new UnsupportedFormatException(
                    $"The model is a {FileCursor.Quote(network)}. Of its family only networks that continue texts (…{NetworkSuffix}) are supported."
                );
        }

        Refuse(config.Flag("attention_bias", false), "biases in its attention");
        Refuse(config.Flag("mlp_bias", false), "biases behind its attention");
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
        return new TransformerSpec
        {
            Architecture = config.Architecture,
            Width = width,
            Decoder = new StackSpec(config.Layers("num_hidden_layers"), heads, config.Columns("intermediate_size")),
            Language = new LanguageSpec(
                shared,
                headWidth,
                config.Architecture switch
                {
                    Qwen3 => HeadNorm.BeforeRotation,
                    HunYuan => HeadNorm.AfterRotation,
                    _ => HeadNorm.None,
                },
                HasBiases: config.Architecture == Qwen2,
                ReadFrequencies(config, headWidth)
            ),
            Activation = config.Has("hidden_act") ? config.Activation("hidden_act") : Compute.Activation.Swish,
            Epsilon = config.Epsilon("rms_norm_eps", config.Architecture == HunYuan ? 1e-5f : 1e-6f),
            TokenRows = config.Count("vocab_size", limits.MaxVocabulary),
            EmbeddingScale = 1,
            Positions = Math.Min(config.Count("max_position_embeddings", int.MaxValue), Window(config)),
        };
    }

    /// <summary>The names of the weights.</summary>
    internal static NameMap Names(ModelConfig config, TransformerSpec spec)
    {
        bool isGguf = config.Naming == WeightNaming.Gguf,
            isTied = config.Flag(ModelConfig.TiesOutput, false);
        Dictionary<string, string[]> lines = new(StringComparer.Ordinal);
        const string layer = "dec.blk.N.";
        string stored = isGguf ? "blk.{N}." : "model.layers.{N}.",
            tokens = isGguf ? "token_embd" : "model.embed_tokens";
        Add("dec.token_embd", tokens);
        Add("dec.output_norm", isGguf ? "output_norm" : "model.norm");
        Add(
            "output",
            isTied ? tokens
                : isGguf ? "output"
                : ModelConfig.OutputMatrix
        );
        bool normsFirst = config.Architecture == Qwen3;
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
                ("ffn_norm", "post_attention_layernorm"),
                ("ffn_gate", "mlp.gate_proj"),
                ("ffn_up", "mlp.up_proj"),
                ("ffn_down", "mlp.down_proj"),
            }
        )
            Add(layer + name, stored + (isGguf ? name : transformers));

        // llama.cpp turns neighbouring columns of Llama and those half a head apart of all others, so its converter puts the
        // rows that make the two columns of a pair beside each other.
        Dictionary<string, int> paired = new(StringComparer.Ordinal);
        if (isGguf && config.Architecture == Llama)
        {
            paired.Add(layer + "attn_q.weight", spec.Decoder!.Heads);
            paired.Add(layer + "attn_k.weight", spec.Language!.KeyValueHeads);
        }

        return new NameMap(lines, paired);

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
    private static int Window(ModelConfig config)
    {
        const string name = "sliding_window";
        bool isUsed = config.Architecture switch
        {
            Mistral => config.Has(name),
            Qwen2 or Qwen3 => config.Flag("use_sliding_window", false)
                && config.Has(name)
                && config.Number("max_window_layers", 28) < config.Layers("num_hidden_layers"),
            _ => false,
        };
        return isUsed ? config.Count(name, int.MaxValue) : int.MaxValue;
    }

    // How far each pair of columns of a head is turned from one position to the next.
    private static float[] ReadFrequencies(ModelConfig config, int headWidth)
    {
        double theta = config.Number(ModelConfig.Rotary + "rope_theta", config.Number("rope_theta", 10_000));
        Refuse(
            config.Number(ModelConfig.Rotary + "partial_rotary_factor", config.Number("partial_rotary_factor", 1)) != 1,
            "heads that are turned in part"
        );
        string type =
            config.Has(ModelConfig.Rotary + "rope_type") ? config.Text(ModelConfig.Rotary + "rope_type")
            : config.Has(ModelConfig.Rotary + "type") ? config.Text(ModelConfig.Rotary + "type")
            : "default";
        Refuse(
            !config.Has(ModelConfig.Rotary + "rope_type")
                && !config.Has(ModelConfig.Rotary + "type")
                && config.Number(ModelConfig.Rotary + "factor", 1) != 1,
            "rotary positions with a factor of no type"
        );
        bool isLlama3 = type == "llama3";
        if (type == "dynamic" && config.Architecture == HunYuan && config.Has(ModelConfig.Rotary + "alpha"))
            theta *= Math.Pow(config.Number(ModelConfig.Rotary + "alpha", 1), headWidth / (headWidth - 2.0));
        else if (type != "default" && !isLlama3)
            throw new UnsupportedFormatException(
                $"The model has rotary positions of the type {FileCursor.Quote(type)}, which are not supported."
            );

        IReadOnlyList<float>? divisors = config.RotaryDivisors;
        if (divisors is not null && divisors.Count != headWidth / 2)
            throw new MalformedFileException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The model has {divisors.Count} divisors for the rotary positions of heads with {headWidth} columns."
                )
            );
        float[] frequencies = new float[headWidth / 2];
        for (int i = 0; i < frequencies.Length; i++)
        {
            double frequency = Math.Pow(theta, -2.0 * i / headWidth);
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
