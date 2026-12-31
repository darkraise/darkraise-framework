using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Architectures;

/// <summary>Who named the weights of a model's file.</summary>
internal enum WeightNaming
{
    CTranslate2,
    Transformers,
}

/// <summary>
/// What a model's files say about its network. The settings have the names of a <c>config.json</c> of transformers, also when
/// they come from elsewhere.
/// </summary>
internal sealed class ModelConfig
{
    /// <summary>The factor of the token table as a number, where <c>scale_embedding</c> only says whether there is one.</summary>
    internal const string EmbeddingFactor = "embedding_factor";

    private const string FileName = "config.json";

    // The settings of CTranslate2 that change nothing for one encoder and one decoder.
    private static readonly HashSet<string> Ignored =
    [
        "decoder/alibi_use_positive_positions",
        "decoder/alignment_heads",
        "decoder/alignment_layer",
        "decoder/scale_alibi",
    ];

    // Numbers, flags and texts.
    private readonly Dictionary<string, object> _settings;
    private readonly InferenceLimits _limits;

    private ModelConfig(string architecture, WeightNaming naming, Dictionary<string, object> settings, InferenceLimits limits)
    {
        Architecture = architecture;
        Naming = naming;
        _settings = settings;
        _limits = limits;
    }

    /// <summary>The name of the family, such as <c>marian</c>.</summary>
    internal string Architecture { get; }

    internal WeightNaming Naming { get; }

    /// <exception cref="FileFormatException">The settings are damaged, or something in them is not supported.</exception>
    /// <exception cref="FileNotFoundException">A model of transformers has no <c>config.json</c>.</exception>
    internal static ModelConfig Read(ModelFolder folder, InferenceLimits limits)
    {
        Dictionary<string, object>? file = folder.ReadFile(FileName) is { } json ? ReadJson(json) : null;
        if (folder.Weights is Ct2Container container)
            return FromCt2(container, file ?? [], limits);
        if (file is null)
            throw new FileNotFoundException($"The model has no {FileName}.", FileName);
        return file.GetValueOrDefault("model_type") is string architecture
            ? new ModelConfig(architecture, WeightNaming.Transformers, file, limits)
            : throw Wrong("has no model_type");
    }

    internal bool Has(string name) => _settings.ContainsKey(name);

    /// <summary>A whole number from 1 up.</summary>
    internal int Count(string name, int most)
    {
        if (_settings.GetValueOrDefault(name) is not double number || number < 1 || number != Math.Floor(number))
            throw Wrong($"has no {name} that is a whole number above zero");
        return number <= most
            ? (int)number
            : throw new InferenceLimitExceededException(
                string.Create(CultureInfo.InvariantCulture, $"The model has a {name} of {number}, and {most} are allowed.")
            );
    }

    internal int Layers(string name) => Count(name, _limits.MaxLayers);

    internal int Columns(string name) => Count(name, _limits.MaxWidth);

    internal float Number(string name, float otherwise) =>
        _settings.GetValueOrDefault(name) switch
        {
            null => otherwise,
            double number when float.IsFinite((float)number) => (float)number,
            _ => throw Wrong($"has a {name} that is not a number"),
        };

    internal bool Flag(string name, bool otherwise) =>
        _settings.GetValueOrDefault(name) switch
        {
            null => otherwise,
            bool flag => flag,
            _ => throw Wrong($"has a {name} that is neither true nor false"),
        };

    internal string Text(string name) => _settings.GetValueOrDefault(name) as string ?? throw Wrong($"has no {name}");

    private static MalformedFileException Wrong(string what) => new($"The {FileName} of the model {what}.");

    private static Dictionary<string, object> ReadJson(byte[] json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw Wrong("is no JSON object");
            Dictionary<string, object> settings = new(StringComparer.Ordinal);
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                object? value = property.Value.ValueKind switch
                {
                    JsonValueKind.Number => property.Value.TryGetDouble(out double number) ? number : double.NaN,
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => null,
                };
                if (value is not null)
                    settings[property.Name] = value;
            }

            return settings;
        }
        // The last one is for a text with half of a surrogate pair.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new MalformedFileException($"The {FileName} of the model is damaged: {e.Message}", e);
        }
    }

    // CTranslate2 keeps the network's settings beside the weights and its sizes in their shapes. It does not name the family:
    // every one that has just these settings and weights is computed as Marian is.
    private static ModelConfig FromCt2(Ct2Container container, Dictionary<string, object> file, InferenceLimits limits)
    {
        IReadOnlyDictionary<string, double> attributes = container.Attributes;
        Dictionary<string, object> settings = new(StringComparer.Ordinal);
        HashSet<string> read = [.. Ignored];
        foreach (string stack in new[] { "encoder", "decoder" })
        {
            settings[$"{stack}_layers"] = (double)CountLayers(container, stack);
            settings[$"{stack}_attention_heads"] = Attribute($"{stack}/num_heads");
            settings[$"{stack}_ffn_dim"] = (double)Shape($"{stack}/layer_0/ffn/linear_0/weight")[0];
        }

        settings["activation_function"] = Same("activation") switch
        {
            0 => "relu",
            2 => "swish",
            3 => "gelu",
            double other => throw new UnsupportedFormatException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The CTranslate2 model has the activation {other}, which is not supported."
                )
            ),
        };
        settings["normalize_before"] = Same("pre_norm") != 0;
        settings["start_from_zero_embedding"] = Attribute("decoder/start_from_zero_embedding") != 0;
        // Older converters wrote a flag for the root of the width, newer ones the number.
        double factor = Same("scale_embeddings");
        settings["scale_embedding"] = factor != 0;
        if (factor is not (0 or 1))
            settings[EmbeddingFactor] = factor;
        IReadOnlyList<int> tokens = Shape("decoder/embeddings/weight");
        settings["vocab_size"] = (double)tokens[0];
        settings["d_model"] = (double)tokens[1];
        settings["max_position_embeddings"] = (double)Shape("decoder/position_encodings/encodings")[0];
        if (file.TryGetValue("layer_norm_epsilon", out object? epsilon))
            settings["layer_norm_epsilon"] = epsilon;

        foreach ((string name, double value) in attributes)
        {
            if (value != 0 && !read.Contains(name))
                throw new UnsupportedFormatException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The CTranslate2 model has the setting {FileCursor.Quote(name)} = {value}, which is not supported."
                    )
                );
        }

        return new ModelConfig(MarianFamily.Name, WeightNaming.CTranslate2, settings, limits);

        double Attribute(string name)
        {
            read.Add(name);
            return attributes.TryGetValue(name, out double value)
                ? value
                : throw new MalformedFileException($"The CTranslate2 model has no setting '{name}'.");
        }

        double Same(string name)
        {
            double encoder = Attribute("encoder/" + name),
                decoder = Attribute("decoder/" + name);
            return encoder == decoder
                ? encoder
                : throw new UnsupportedFormatException(
                    $"The encoder and the decoder of the CTranslate2 model differ in '{name}', which is not supported."
                );
        }

        IReadOnlyList<int> Shape(string name) =>
            !container.Weights.TryGetValue(name, out WeightEntry? entry)
                ? throw new MalformedFileException($"The CTranslate2 model has no weight '{name}'.")
            : entry.Shape.Count == 2 ? entry.Shape
            : throw new MalformedFileException($"The weight '{name}' of the CTranslate2 model is no matrix.");
    }

    private static int CountLayers(Ct2Container container, string stack)
    {
        int layers = 0;
        while (
            container.Weights.ContainsKey(
                string.Create(CultureInfo.InvariantCulture, $"{stack}/layer_{layers}/self_attention/linear_0/weight")
            )
        )
            layers++;
        return layers;
    }
}
