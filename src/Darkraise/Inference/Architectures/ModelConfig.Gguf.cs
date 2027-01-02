using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Inference.Files;
using Darkraise.Inference.Quantization;

namespace Darkraise.Inference.Architectures;

internal sealed partial class ModelConfig
{
    // A GGUF file has the same settings as a config.json under names of its own.
    private static ModelConfig FromGguf(GgufContainer gguf, InferenceLimits limits)
    {
        GgufMetadata metadata = gguf.Metadata;
        string kind = metadata.Text("general.architecture")
            ?? throw new MalformedFileException("The GGUF file does not say what its model is.");
        if (!DecoderFamily.GgufNames.TryGetValue(kind, out string? architecture))
            throw new UnsupportedFormatException(
                $"The GGUF model is a {FileCursor.Quote(kind)}. Supported in this form are {StoredModel.ListOf(DecoderFamily.GgufNames.Keys)}."
            );
        if (Number("expert_count") > 0)
            throw new UnsupportedFormatException("The GGUF model is a mixture of experts, which is not supported.");
        bool seesBothSides = kind == DecoderFamily.GemmaEmbedding;

        Dictionary<string, object> settings = new(StringComparer.Ordinal)
        {
            ["hidden_act"] = "silu",
            [DecoderFamily.BothSides] = seesBothSides,
            ["is_causal"] = seesBothSides || (metadata.Flag($"{kind}.attention.causal") ?? true),
        };
        foreach (
            (string name, string key) in new[]
            {
                ("hidden_size", "embedding_length"),
                ("intermediate_size", "feed_forward_length"),
                ("num_hidden_layers", "block_count"),
                ("num_attention_heads", "attention.head_count"),
                ("num_key_value_heads", "attention.head_count_kv"),
                ("head_dim", "attention.key_length"),
                ("rms_norm_eps", "attention.layer_norm_rms_epsilon"),
                ("max_position_embeddings", "context_length"),
                ("rope_theta", "rope.freq_base"),
            }
        )
        {
            if (Number(key) is { } value)
                settings[name] = value;
        }

        object? head = settings.GetValueOrDefault("head_dim")
            ?? (
                settings.GetValueOrDefault("hidden_size") is double width
                && settings.GetValueOrDefault("num_attention_heads") is double heads
                    ? width / heads
                    : null
            );
        foreach (string key in new[] { "attention.value_length", "rope.dimension_count" })
        {
            // Qwen3.5 turns only a part of each head.
            bool isOfPart = architecture == DecoderFamily.Qwen35 && key == "rope.dimension_count";
            if (!isOfPart && Number(key) is { } columns && !columns.Equals(head))
                throw new UnsupportedFormatException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The GGUF model has heads of {head} columns and a {key} of {columns}, which is not supported."
                    )
                );
        }

        // Nothing but a factor means the linear kind, and no kind means that the factor is not used.
        double factor = Number("rope.scaling.factor") ?? Number("rope.scale_linear") ?? 1;
        string scaling = metadata.Text($"{kind}.rope.scaling.type") ?? "linear";
        if (scaling != "none" && (scaling != "linear" || factor is not (0 or 1)))
            settings[Rotary + "rope_type"] = scaling;

        if (settings.ContainsKey(Rotary + "rope_type"))
            settings[Rotary + "factor"] = factor;
        if (architecture == DecoderFamily.Gemma3)
            ReadGemma3();
        else if (architecture == DecoderFamily.Qwen35)
            ReadQwen35();

        // The file says with the weights that it has which products add a bias and whether the token table is used twice.
        settings["attention_bias"] =
            Has("blk.0.attn_output.bias") || (architecture != DecoderFamily.Qwen2 && Has("blk.0.attn_q.bias"));
        settings["mlp_bias"] = Has("blk.0.ffn_down.bias");
        settings[TiesOutput] = !Has("output.weight");
        if (gguf.Weights.GetValueOrDefault("token_embd.weight")?.Shape is [var tokens, _])
            settings["vocab_size"] = (double)tokens;
        return new ModelConfig(architecture, WeightNaming.Gguf, settings, limits) { RotaryDivisors = ReadDivisors(gguf, limits) };

        bool Has(string weight) => gguf.Weights.ContainsKey(weight);

        void ReadGemma3()
        {
            foreach (
                (string name, string key) in new[]
                {
                    (DecoderFamily.Window, "attention.sliding_window"),
                    ("rope_local_base_freq", "rope.freq_base_swa"),
                    ("attn_logit_softcapping", "attn_logit_softcapping"),
                    ("final_logit_softcapping", "final_logit_softcapping"),
                }
            )
            {
                // A window of 0 is none.
                if (Number(key) is { } value and not 0)
                    settings[name] = value;
            }

            const string pattern = "attention.sliding_window_pattern";
            if (metadata.IsList($"{kind}.{pattern}"))
                settings[DecoderFamily.LayerTypes] = metadata
                    .Flags($"{kind}.{pattern}", limits.MaxLayers, CancellationToken.None)!
                    .Select(isWindowed => isWindowed ? DecoderFamily.WindowedLayer : DecoderFamily.FullLayer)
                    .ToArray();
            else if (Number(pattern) is { } period)
                settings[DecoderFamily.WindowPattern] = period;

            // The file has no note for the scale of the attention, which is that of a head but for the model with 27 billion
            // weights. That one is told by its layers, as llama.cpp does it.
            if (
                kind != DecoderFamily.GemmaEmbedding
                && settings.GetValueOrDefault("num_hidden_layers") is 62.0
                && settings.GetValueOrDefault("hidden_size") is double columns
                && settings.GetValueOrDefault("num_attention_heads") is double count
            )
                settings[DecoderFamily.ScaledWidth] = Math.Floor(columns / count);
        }

        void ReadQwen35()
        {
            foreach (
                (string name, string key) in new[]
                {
                    (DecoderFamily.RecurrentKeyHeads, "ssm.group_count"),
                    (DecoderFamily.RecurrentValueHeads, "ssm.time_step_rank"),
                    (DecoderFamily.RecurrentKeyWidth, "ssm.state_size"),
                    (DecoderFamily.RecurrentTaps, "ssm.conv_kernel"),
                    (DecoderFamily.AttentionPeriod, DecoderFamily.AttentionPeriod),
                }
            )
            {
                if (Number(key) is { } value)
                    settings[name] = value;
            }

            if (
                Number("ssm.inner_size") is { } inner
                && settings.GetValueOrDefault(DecoderFamily.RecurrentValueHeads) is double valueHeads
            )
                settings[DecoderFamily.RecurrentValueWidth] = inner / valueHeads;
            if (Number("rope.dimension_count") is { } turned && head is double ofHead)
                settings[DecoderFamily.TurnedPart] = turned / ofHead;

            // Behind the layers are blocks that guess further tokens, which have an entry in the list too.
            double blocks = Number("block_count") ?? 0,
                extra = Number("nextn_predict_layers") ?? 0;
            settings["num_hidden_layers"] = blocks - extra;
            const string kinds = "attention.recurrent_layers";
            if (!metadata.IsList($"{kind}.{kinds}"))
                return;
            bool[] areRecurrent = metadata.Flags($"{kind}.{kinds}", limits.MaxLayers, CancellationToken.None)!;
            if (areRecurrent.Length != blocks || extra < 0)
                throw new MalformedFileException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The GGUF model has {blocks} blocks, of which {extra} are behind its layers, and the kinds of {areRecurrent.Length}."
                    )
                );
            settings[DecoderFamily.LayerTypes] = areRecurrent
                .SkipLast((int)Math.Min(extra, areRecurrent.Length))
                .Select(isRecurrent => isRecurrent ? DecoderFamily.RecurrentLayer : DecoderFamily.FullLayer)
                .ToArray();
        }

        // Some settings can be a list with a number for each layer.
        double? Number(string key)
        {
            key = $"{kind}.{key}";
            double[]? numbers = metadata.Numbers(key, limits.MaxLayers, CancellationToken.None);
            return numbers is null ? null
                : numbers.Length > 0 && numbers.All(number => number == numbers[0]) ? numbers[0]
                : throw new UnsupportedFormatException(
                    $"The GGUF model has layers that differ in {FileCursor.Quote(key)}, which is not supported."
                );
        }
    }

    private static float[]? ReadDivisors(GgufContainer gguf, InferenceLimits limits)
    {
        const string name = "rope_freqs.weight";
        if (!gguf.Weights.TryGetValue(name, out WeightEntry? entry))
            return null;
        if (entry.Shape is not [var count] || !FloatRows.CanRead(entry.Type))
            throw new MalformedFileException($"The weight '{name}' of the GGUF model is no list of numbers.");
        if (count > limits.MaxWidth)
            throw new InferenceLimitExceededException(
                $"The weight '{name}' of the GGUF model has {count} numbers, and {limits.MaxWidth} are allowed."
            );
        float[] divisors = new float[count];
        FloatRows.Read(entry.Type, gguf.Slice(entry, 0, checked((int)entry.Length)), divisors);
        return divisors;
    }
}
