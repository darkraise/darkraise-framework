using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Architectures;

/// <summary>Who named the weights of a model's file.</summary>
internal enum WeightNaming
{
    CTranslate2,
    Transformers,

    /// <summary>The exporter of the GECToR models, whose <c>config.json</c> describes labels and no network.</summary>
    Gector,

    /// <summary>The converter of llama.cpp.</summary>
    Gguf,
}

/// <summary>
/// What a model's files say about its network. The settings have the names of a <c>config.json</c> of transformers, also when
/// they come from elsewhere.
/// </summary>
internal sealed partial class ModelConfig
{
    /// <summary>The factor of the token table as a number, where <c>scale_embedding</c> only says whether there is one.</summary>
    internal const string EmbeddingFactor = "embedding_factor";

    /// <summary>The labels of the GECToR models for whether a word is wrong.</summary>
    internal const string DetectionLabels = "d_id2label";

    /// <summary>The labels of a text or a word.</summary>
    internal const string LabelNames = "id2label";

    /// <summary>Whether the output's product uses the token table.</summary>
    internal const string TiesOutput = "tie_word_embeddings";

    /// <summary>The output's own matrix in the files of transformers.</summary>
    internal const string OutputMatrix = "lm_head";

    /// <summary>
    /// What the settings of rotary positions begin with here. A <c>config.json</c> has them in an object of their own, older ones
    /// in <c>rope_scaling</c> and newer ones in <c>rope_parameters</c>.
    /// </summary>
    internal const string Rotary = "rope_scaling.";

    /// <summary>Whether the rotary positions have an entry for each kind of layer.</summary>
    /// <remarks>It does not begin with <see cref="Rotary"/>, as every name does that a file gives to such a setting.</remarks>
    internal const string RotaryOfLayers = "rope_scaling:differ";

    /// <summary>The name of an entry of the rotary positions that is for none of the two kinds of layers.</summary>
    internal const string RotaryOfAnother = "rope_scaling:another";

    /// <summary>What the settings of the layers that see the whole text begin with, where the kinds of layers differ.</summary>
    internal const string RotaryOfFull = Rotary + DecoderFamily.FullLayer + ".";

    /// <summary>The same for the layers that see the last tokens alone.</summary>
    internal const string RotaryOfWindowed = Rotary + DecoderFamily.WindowedLayer + ".";

    private const string FileName = "config.json";

    // Stands for a value of a form that no setting has, so that a family that asks for it refuses it.
    private static readonly object Strange = new();

    // The models with images, whose part for texts has settings of its own.
    private static readonly HashSet<string> WithTextPart = ["gemma3", "qwen3_5"];

    // The settings of CTranslate2 that change nothing for one encoder and one decoder.
    private static readonly HashSet<string> Ignored =
    [
        "decoder/alibi_use_positive_positions",
        "decoder/alignment_heads",
        "decoder/alignment_layer",
        "decoder/scale_alibi",
    ];

    // Numbers, flags, texts, lists and maps of texts, and what is strange.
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

    /// <summary>
    /// What the frequencies of the rotary positions are divided by, where the file has that as a weight instead of settings; else
    /// null.
    /// </summary>
    internal IReadOnlyList<float>? RotaryDivisors { get; private init; }

    /// <exception cref="FileFormatException">The settings are damaged, or something in them is not supported.</exception>
    /// <exception cref="FileNotFoundException">A model of transformers has no <c>config.json</c>.</exception>
    internal static ModelConfig Read(ModelFolder folder, InferenceLimits limits)
    {
        if (folder.Weights is GgufContainer gguf)
            return FromGguf(gguf, limits);
        Dictionary<string, object>? file = folder.ReadFile(FileName) is { } json ? ReadJson(json) : null;
        if (folder.Weights is Ct2Container container)
            return FromCt2(container, file ?? [], limits);
        if (file is null)
            throw new FileNotFoundException($"The model has no {FileName}.", FileName);
        if (folder.Weights is OnnxContainer graph && !file.ContainsKey("model_type") && file.ContainsKey(DetectionLabels))
            return FromGector(graph, file, limits);
        if (file.GetValueOrDefault("model_type") is not string architecture)
            throw Wrong("has no model_type");
        // Some translators say that their output is not tied and have no matrix for it, because it was the same.
        if (architecture == MarianFamily.Name && !folder.Weights.Weights.ContainsKey(OutputMatrix + ".weight"))
            file[TiesOutput] = true;
        return new ModelConfig(architecture, WeightNaming.Transformers, file, limits);
    }

    internal bool Has(string name) => _settings.ContainsKey(name);

    /// <summary>A whole number from 1 up.</summary>
    internal int Count(string name, int most)
    {
        if (_settings.GetValueOrDefault(name) is not double number || number < 1 || number != Math.Floor(number))
            throw WrongSetting($"has no {name} that is a whole number above zero");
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
            _ => throw WrongSetting($"has a {name} that is not a number"),
        };

    internal bool Flag(string name, bool otherwise) =>
        _settings.GetValueOrDefault(name) switch
        {
            null => otherwise,
            bool flag => flag,
            _ => throw WrongSetting($"has a {name} that is neither true nor false"),
        };

    internal string Text(string name) => _settings.GetValueOrDefault(name) as string ?? throw WrongSetting($"has no {name}");

    internal Activation Activation(string name) =>
        Text(name) switch
        {
            "relu" => Compute.Activation.Relu,
            "swish" or "silu" => Compute.Activation.Swish,
            "gelu" => Compute.Activation.Gelu,
            "gelu_pytorch_tanh" => Compute.Activation.GeluTanh,
            string other => throw new UnsupportedFormatException(
                $"The model has the activation {FileCursor.Quote(other)}, which is not supported."
            ),
        };

    /// <summary>A number above zero.</summary>
    internal float Positive(string name, float otherwise) =>
        Number(name, otherwise) is > 0 and float number ? number : throw WrongSetting($"has a {name} that is not above zero");

    /// <summary>A list of texts; empty when there is none.</summary>
    internal IReadOnlyList<string> Texts(string name) =>
        _settings.GetValueOrDefault(name) switch
        {
            null => [],
            string[] texts => texts,
            _ => throw WrongSetting($"has a {name} that is no list of texts"),
        };

    /// <summary>The labels of a map from their numbers, in the order of these; null when there is no such map.</summary>
    internal IReadOnlyList<string>? Labels(string name)
    {
        if (_settings.GetValueOrDefault(name) is not { } value)
            return null;
        if (value is not Dictionary<string, string> map)
            throw WrongSetting($"has a {name} that is no map of texts");
        string[] labels = new string[map.Count];
        for (int i = 0; i < labels.Length; i++)
        {
            labels[i] = map.TryGetValue(i.ToString(CultureInfo.InvariantCulture), out string? label)
                ? label
                : throw WrongSetting($"has {labels.Length} entries in {name}, but none for {i}");
        }

        return labels;
    }

    private MalformedFileException WrongSetting(string what) =>
        Naming == WeightNaming.Gguf ? new($"The GGUF model {what}.") : Wrong(what);

    private static MalformedFileException Wrong(string what) => new($"The {FileName} of the model {what}.");

    private static Dictionary<string, object> ReadJson(byte[] json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw Wrong("is no JSON object");
            Dictionary<string, object> settings = ReadSettings(document.RootElement);
            if (settings.GetValueOrDefault("model_type") is not string whole || !WithTextPart.Contains(whole))
                return WithDefaults(settings, document.RootElement);
            Dictionary<string, object> text =
                document.RootElement.TryGetProperty("text_config", out JsonElement part) && part.ValueKind == JsonValueKind.Object
                    ? ReadSettings(part)
                    : throw Wrong("has no text_config");
            text.TryAdd("model_type", whole + "_text");
            foreach (string name in new[] { "architectures", TiesOutput })
            {
                if (settings.TryGetValue(name, out object? value))
                    text.TryAdd(name, value);
            }

            return WithDefaults(text, part);
        }
        // The last one is for a text with half of a surrogate pair.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new MalformedFileException($"The {FileName} of the model is damaged: {e.Message}", e);
        }
    }

    private static Dictionary<string, object> WithDefaults(Dictionary<string, object> settings, JsonElement config)
    {
        IReadOnlyDictionary<string, object>? defaults = settings.GetValueOrDefault("model_type") switch
        {
            DecoderFamily.Gemma3 => DecoderFamily.Gemma3Defaults,
            DecoderFamily.Qwen35 => DecoderFamily.Qwen35Defaults,
            _ => null,
        };
        // They are for what a file leaves out, which a null is not.
        foreach ((string name, object value) in defaults ?? ReadOnlyDictionary<string, object>.Empty)
            settings.TryAdd(name, config.TryGetProperty(name, out _) ? Strange : value);
        return settings;
    }

    private static Dictionary<string, object> ReadSettings(JsonElement config)
    {
        Dictionary<string, object> settings = new(StringComparer.Ordinal);
        foreach (JsonProperty property in config.EnumerateObject())
        {
            if (ReadValue(property) is { } value)
                settings[property.Name] = value;
            if (property.Name is "rope_scaling" or "rope_parameters" && property.Value.ValueKind == JsonValueKind.Object)
                ReadRotary(property.Value, settings, Rotary);
        }

        // The older form is for the full layers, also beside the newer one with an entry for each kind.
        if (
            settings.ContainsKey(RotaryOfLayers)
            && config.TryGetProperty("rope_scaling", out JsonElement scaling)
            && scaling.ValueKind == JsonValueKind.Object
        )
        {
            foreach (JsonProperty property in scaling.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.Object && ReadValue(property) is { } value)
                    settings[RotaryOfFull + property.Name] = value;
            }
        }

        return settings;
    }

    // Null for a null, which is the same as no setting.
    private static object? ReadValue(JsonProperty property)
    {
        JsonElement value = property.Value;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetDouble(out double number) ? number : double.NaN,
            JsonValueKind.String => value.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Array when value.EnumerateArray().All(IsText) => value
                .EnumerateArray()
                .Select(text => text.GetString()!)
                .ToArray(),
            JsonValueKind.Object
                when property.Name is LabelNames or DetectionLabels
                    || value.EnumerateObject().All(entry => IsText(entry.Value)) => ReadMap(property),
            JsonValueKind.Null => null,
            _ => Strange,
        };

        static bool IsText(JsonElement value) => value.ValueKind == JsonValueKind.String;
    }

    // The newer form can have one entry for each kind of layer.
    private static void ReadRotary(JsonElement rotary, Dictionary<string, object> settings, string prefix)
    {
        foreach (JsonProperty property in rotary.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                if (prefix != Rotary)
                    throw Wrong("has rotary positions with an object in the entry of a layer");
                settings[RotaryOfLayers] = true;
                if (property.Name is not (DecoderFamily.FullLayer or DecoderFamily.WindowedLayer))
                    settings[RotaryOfAnother] = property.Name;
                ReadRotary(property.Value, settings, $"{Rotary}{property.Name}.");
            }
            else if (ReadValue(property) is { } value)
                settings[prefix + property.Name] = value;
        }
    }

    private static Dictionary<string, string> ReadMap(JsonProperty property)
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        foreach (JsonProperty entry in property.Value.EnumerateObject())
        {
            string text = entry.Value.ValueKind switch
            {
                JsonValueKind.String => entry.Value.GetString()!,
                JsonValueKind.Number => entry.Value.GetRawText(),
                _ => throw Wrong($"has a {property.Name} that is no map of texts"),
            };
            if (!map.TryAdd(entry.Name, text))
                throw Wrong($"has the entry {FileCursor.Quote(entry.Name)} of {FileCursor.Quote(property.Name)} twice");
        }

        return map;
    }

    // The exporter of the GECToR models leaves the sizes of the network to the shapes of its weights, and the rest to the graph.
    private static ModelConfig FromGector(OnnxContainer graph, Dictionary<string, object> file, InferenceLimits limits)
    {
        IReadOnlyList<int> tokens = Shape("word_embeddings"),
            positions = Shape("position_embeddings"),
            types = Shape("token_type_embeddings");
        int layers = 0;
        while (graph.Weights.ContainsKey(Layer(layers, "attention.self.query.bias")))
            layers++;
        if (layers == 0 || graph.Weights.GetValueOrDefault(Layer(0, "intermediate.dense.bias"))?.Shape is not [var feedForward])
            throw new MalformedFileException("The ONNX model has no layers of a BERT network.");
        if (graph.HeadWidth is not { } head || tokens[1] % head != 0)
            throw new MalformedFileException("The graph of the ONNX model does not tell how many heads its attention has.");
        file["hidden_act"] =
            graph.Has("Erf") ? "gelu"
            : graph.Has("Relu") ? "relu"
            : throw new UnsupportedFormatException("The ONNX model has an activation that is not supported.");
        file["layer_norm_eps"] = (double)(graph.Epsilon ?? throw new MalformedFileException("The ONNX model has no norms."));
        file["vocab_size"] = (double)tokens[0];
        file["hidden_size"] = (double)tokens[1];
        file["max_position_embeddings"] = (double)positions[0];
        file["type_vocab_size"] = (double)types[0];
        file["num_hidden_layers"] = (double)layers;
        file["num_attention_heads"] = (double)(tokens[1] / head);
        file["intermediate_size"] = (double)feedForward;
        return new ModelConfig(EncoderFamily.Bert, WeightNaming.Gector, file, limits);

        IReadOnlyList<int> Shape(string table) =>
            graph.Weights.GetValueOrDefault($"{EncoderFamily.GectorPrefix}embeddings.{table}.weight")?.Shape is [_, _] shape
                ? shape
                : throw new MalformedFileException($"The ONNX model has no matrix '{table}' of a BERT network.");

        static string Layer(int layer, string name) =>
            string.Create(CultureInfo.InvariantCulture, $"{EncoderFamily.GectorPrefix}encoder.layer.{layer}.{name}");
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
        // Older converters wrote a flag for the root of the width, newer ones the number, which is 1 for no scale.
        double factor = Same("scale_embeddings");
        bool isFlag = container.Flags.Contains("encoder/scale_embeddings");
        if (factor != 0 && isFlag != container.Flags.Contains("decoder/scale_embeddings"))
            throw Differs("scale_embeddings");
        settings["scale_embedding"] = factor != 0;
        if (factor != 0 && !isFlag)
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
            return encoder == decoder ? encoder : throw Differs(name);
        }

        static UnsupportedFormatException Differs(string name) =>
            new($"The encoder and the decoder of the CTranslate2 model differ in '{name}', which is not supported.");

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
