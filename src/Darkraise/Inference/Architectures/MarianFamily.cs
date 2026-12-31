using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Architectures;

/// <summary>The Marian translators, such as the opus-mt models.</summary>
internal static class MarianFamily
{
    internal const string Name = "marian";

    // More positions than this are never used, however many a file declares.
    private const int MostPositions = 4096;

    /// <summary>The names of the weights by who wrote the file.</summary>
    internal static NameMap Names(WeightNaming naming) => naming == WeightNaming.CTranslate2 ? Ct2Names : TransformersNames;

    /// <exception cref="FileFormatException">A setting is missing, over a limit, or asks for what is not supported.</exception>
    internal static TransformerSpec Read(ModelConfig config, InferenceLimits limits)
    {
        int width = config.Columns("d_model");
        Refuse(config.Flag("normalize_before", false), "norms before its layers");
        Refuse(config.Flag("normalize_embedding", false), "a norm after its embedding");
        Refuse(!config.Flag("static_position_embeddings", true), "positions that were learned");
        Refuse(!config.Flag("share_encoder_decoder_embeddings", true), "a vocabulary for each language");
        int tokens = config.Count("vocab_size", limits.MaxVocabulary);
        Refuse(
            config.Has("decoder_vocab_size") && config.Count("decoder_vocab_size", limits.MaxVocabulary) != tokens,
            "a vocabulary for each language"
        );
        // The first input of the decoder is the pad token, whose row is zeros.
        bool startsFromZeros =
            config.Naming == WeightNaming.CTranslate2
                ? config.Flag("start_from_zero_embedding", false)
                : config.Number("decoder_start_token_id", -1) == config.Number("pad_token_id", -2);
        Refuse(!startsFromZeros, "a decoder that starts with a token of its vocabulary");
        return new TransformerSpec
        {
            Architecture = Name,
            Width = width,
            Encoder = ReadStack("encoder"),
            Decoder = ReadStack("decoder"),
            Activation = config.Text("activation_function") switch
            {
                "relu" => Activation.Relu,
                "swish" or "silu" => Activation.Swish,
                "gelu" => Activation.Gelu,
                string other => throw new UnsupportedFormatException(
                    $"The model has the activation '{other}', which is not supported."
                ),
            },
            Epsilon = config.Number("layer_norm_epsilon", 1e-5f) is > 0 and float epsilon
                ? epsilon
                : throw new MalformedFileException("The model has a layer_norm_epsilon that is not above zero."),
            TokenRows = tokens,
            EmbeddingScale = config.Number(
                ModelConfig.EmbeddingFactor,
                config.Flag("scale_embedding", false) ? MathF.Sqrt(width) : 1
            ),
            Positions = Math.Min(config.Count("max_position_embeddings", int.MaxValue), MostPositions),
        };

        StackSpec ReadStack(string stack)
        {
            int heads = config.Columns($"{stack}_attention_heads");
            return width % heads == 0
                ? new StackSpec(config.Layers($"{stack}_layers"), heads, config.Columns($"{stack}_ffn_dim"))
                : throw new MalformedFileException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The model has {width} columns, which {heads} heads cannot share."
                    )
                );
        }

        static void Refuse(bool condition, string what)
        {
            if (condition)
                throw new UnsupportedFormatException($"The Marian model has {what}, which is not supported.");
        }
    }

    private static NameMap Ct2Names { get; } = MakeCt2Names();

    private static NameMap TransformersNames { get; } = MakeTransformersNames();

    private static NameMap MakeCt2Names()
    {
        Dictionary<string, string[]> lines = new(StringComparer.Ordinal)
        {
            ["enc.token_embd.weight"] = ["encoder/embeddings_0/weight"],
            ["dec.token_embd.weight"] = ["decoder/embeddings/weight"],
            ["enc.position_embd.weight"] = ["encoder/position_encodings/encodings"],
            ["dec.position_embd.weight"] = ["decoder/position_encodings/encodings"],
            ["output.weight"] = ["decoder/projection/weight"],
            ["output.bias"] = ["decoder/projection/bias"],
        };
        foreach ((string side, string stack) in new[] { ("enc", "encoder"), ("dec", "decoder") })
        {
            string layer = side + ".blk.N.",
                stored = stack + "/layer_{N}/";
            Product(layer + "attn_qkv", stored + "self_attention/linear_0");
            Product(layer + "attn_output", stored + "self_attention/linear_1");
            Norm(layer + "attn_norm", stored + "self_attention/layer_norm");
            Product(layer + "ffn_up", stored + "ffn/linear_0");
            Product(layer + "ffn_down", stored + "ffn/linear_1");
            Norm(layer + "ffn_norm", stored + "ffn/layer_norm");
        }

        const string cross = "decoder/layer_{N}/attention/";
        Product("dec.blk.N.cross_attn_q", cross + "linear_0");
        Product("dec.blk.N.cross_attn_kv", cross + "linear_1");
        Product("dec.blk.N.cross_attn_output", cross + "linear_2");
        Norm("dec.blk.N.cross_attn_norm", cross + "layer_norm");
        return new NameMap(lines);

        void Product(string name, string from)
        {
            lines.Add(name + ".weight", [from + "/weight"]);
            lines.Add(name + ".bias", [from + "/bias"]);
        }

        void Norm(string name, string from)
        {
            lines.Add(name + ".weight", [from + "/gamma"]);
            lines.Add(name + ".bias", [from + "/beta"]);
        }
    }

    private static NameMap MakeTransformersNames()
    {
        Dictionary<string, string[]> lines = new(StringComparer.Ordinal)
        {
            ["enc.token_embd.weight"] = ["model.shared.weight"],
            ["dec.token_embd.weight"] = ["model.shared.weight"],
            ["enc.position_embd.weight"] = ["model.encoder.embed_positions.weight"],
            ["dec.position_embd.weight"] = ["model.decoder.embed_positions.weight"],
            ["output.weight"] = ["model.shared.weight"],
            ["output.bias"] = ["final_logits_bias"],
        };
        foreach ((string side, string stack) in new[] { ("enc", "encoder"), ("dec", "decoder") })
        {
            string layer = side + ".blk.N.",
                stored = $"model.{stack}.layers." + "{N}.";
            Add(layer + "attn_qkv", stored + "self_attn.q_proj", stored + "self_attn.k_proj", stored + "self_attn.v_proj");
            Add(layer + "attn_output", stored + "self_attn.out_proj");
            Add(layer + "attn_norm", stored + "self_attn_layer_norm");
            Add(layer + "ffn_up", stored + "fc1");
            Add(layer + "ffn_down", stored + "fc2");
            Add(layer + "ffn_norm", stored + "final_layer_norm");
        }

        const string cross = "model.decoder.layers.{N}.encoder_attn";
        Add("dec.blk.N.cross_attn_q", cross + ".q_proj");
        Add("dec.blk.N.cross_attn_kv", cross + ".k_proj", cross + ".v_proj");
        Add("dec.blk.N.cross_attn_output", cross + ".out_proj");
        Add("dec.blk.N.cross_attn_norm", cross + "_layer_norm");
        return new NameMap(lines);

        void Add(string name, params string[] from)
        {
            foreach (string kind in new[] { ".weight", ".bias" })
                lines.Add(name + kind, Array.ConvertAll(from, part => part + kind));
        }
    }
}
