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

        Dictionary<string, object> settings = new(StringComparer.Ordinal) { ["hidden_act"] = "silu" };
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
            if (Number(key) is { } columns && !columns.Equals(head))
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

        // The file says with the weights that it has which products add a bias and whether the token table is used twice.
        settings["attention_bias"] =
            Has("blk.0.attn_output.bias") || (architecture != DecoderFamily.Qwen2 && Has("blk.0.attn_q.bias"));
        settings["mlp_bias"] = Has("blk.0.ffn_down.bias");
        settings["tie_word_embeddings"] = !Has("output.weight");
        if (gguf.Weights.GetValueOrDefault("token_embd.weight")?.Shape is [var tokens, _])
            settings["vocab_size"] = (double)tokens;
        return new ModelConfig(architecture, WeightNaming.Gguf, settings, limits) { RotaryDivisors = ReadDivisors(gguf, limits) };

        bool Has(string weight) => gguf.Weights.ContainsKey(weight);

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
