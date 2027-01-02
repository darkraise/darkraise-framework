using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Architectures;

/// <summary>
/// What the files of a model say about the vectors that it makes of texts: those of sentence-transformers in a folder, or a note in
/// a <c>.gguf</c> file.
/// </summary>
internal sealed record VectorSettings
{
    /// <summary>The list of the parts that make a vector.</summary>
    internal const string ModulesFile = "modules.json";

    // More tokens than this are never read as one text, however many a file declares.
    private const int LongestText = 8192;

    private const int MostModules = 16;
    private const int MostDense = 4;
    private const int MostPrompts = 64;
    private const int LongestPrompt = 4096;
    private const string Package = "sentence_transformers.";
    private const string PromptsFile = "config_sentence_transformers.json";
    private const string PartFile = "config.json";
    private const string PoolingFlag = "pooling_mode_";

    // How transformers names a network that ends behind its layers.
    private const string HeadlessSuffix = "Model";

    // The result of the pooling has this name between the modules.
    private const string Vector = "sentence_embedding";

    // One folder has one of them, named after the network that the model was trained from.
    private static readonly string[] TextFiles =
    [
        "sentence_bert_config.json",
        "sentence_roberta_config.json",
        "sentence_xlm-roberta_config.json",
    ];

    // The dense layers of a .gguf file, in their order.
    private static readonly string[] DenseNames = ["dense_2", "dense_3"];

    private static readonly string[] ByPurpose = ["query_length", "document_length", "query_expansion"];

    // These count before the settings of the model's other files.
    private static readonly string[] OfNetwork = ["config_args", "config_kwargs", "model_args", "model_kwargs"];
    private static readonly string[] OfTokenizer = ["tokenizer_args", "processor_kwargs"];

    // Settings for the program that loads the network or the tokenizer, which change no vector.
    private static readonly string[] OfLoading =
    [
        "trust_remote_code",
        "torch_dtype",
        "dtype",
        "attn_implementation",
        "padding_side",
        "use_fast",
    ];

    /// <summary>How a vector is made.</summary>
    internal required VectorSpec Vectors { get; init; }

    /// <summary>The most tokens of a text that the files allow, which can be more than the network has positions.</summary>
    internal int MostTokens { get; init; } = LongestText;

    /// <summary>What stands before a query; null when the files do not say it.</summary>
    internal string? QueryPrompt { get; init; }

    /// <summary>What stands before a document; null when the files do not say it.</summary>
    internal string? DocumentPrompt { get; init; }

    /// <summary>Reads the settings; null for a model that makes no vectors.</summary>
    /// <exception cref="FileFormatException">A file is damaged or over a limit, or wants what would give other vectors here.</exception>
    /// <exception cref="FileNotFoundException">A file that another one names is not there.</exception>
    internal static VectorSettings? Read(ModelFolder folder, ModelConfig config, InferenceLimits limits) =>
        folder.Weights is GgufContainer gguf ? FromGguf(gguf, limits)
        : config.Naming == WeightNaming.Transformers ? FromFiles(folder, config, limits)
        : null;

    private static VectorSettings? FromGguf(GgufContainer gguf, InferenceLimits limits)
    {
        string? kind = gguf.Metadata.Text("general.architecture");
        string key = $"{kind}.pooling_type";
        return gguf.Metadata.Number(key) switch
        {
            null or 0 => kind != DecoderFamily.GemmaEmbedding
                ? null
                : throw new UnsupportedFormatException(
                    "The GGUF model makes vectors of texts and does not say how it pools them, which is not supported."
                ),
            1 => Of(TextPooling.Mean),
            2 => Of(TextPooling.First),
            3 => Of(TextPooling.Last),
            4 => throw new UnsupportedFormatException("The GGUF model ranks pairs of texts, which is not supported."),
            { } type => throw new UnsupportedFormatException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The GGUF model has the {FileCursor.Quote(key)} {type}, which is not supported."
                )
            ),
        };

        VectorSettings Of(TextPooling pooling) => new() { Vectors = new VectorSpec(pooling, ReadDense(gguf, kind, limits)) };
    }

    // A converter that was not asked for the dense layers leaves them out, and nothing in its file tells it.
    private static DenseSpec[] ReadDense(GgufContainer gguf, string? kind, InferenceLimits limits)
    {
        string[] names = [.. DenseNames.Where(name => gguf.Weights.ContainsKey(name + ".weight"))];
        if (kind == DecoderFamily.GemmaEmbedding && names.Length < DenseNames.Length)
            throw new UnsupportedFormatException(
                $"The GGUF model has no {string.Join(" and no ", DenseNames.Except(names).Select(name => $"'{name}.weight'"))}. It was converted without its dense layers, so its vectors would be others."
            );
        return Array.ConvertAll(names, name =>
            gguf.Weights[name + ".weight"].Shape is not [var outputs, var inputs]
                ? throw new MalformedFileException($"The weight '{name}.weight' of the GGUF model is no matrix.")
            : Math.Max(outputs, inputs) <= limits.MaxWidth
                ? new DenseSpec(name, inputs, outputs, gguf.Weights.ContainsKey(name + ".bias"))
            : throw new InferenceLimitExceededException(
                $"The weight '{name}.weight' of the GGUF model is [{outputs}, {inputs}], and {limits.MaxWidth} columns are allowed."
            )
        );
    }

    private static VectorSettings? FromFiles(ModelFolder folder, ModelConfig config, InferenceLimits limits)
    {
        if (ReadModules(folder, config) is not { } modules)
            return null;
        List<DenseSpec> dense = [];
        foreach ((string kind, string path) in modules)
        {
            if (kind == "Dense")
                dense.Add(ReadDense(folder, path, limits));
        }

        if (dense.Count > MostDense)
            throw new InferenceLimitExceededException(
                $"The {ModulesFile} of the model has {dense.Count} dense layers, and {MostDense} are allowed."
            );
        (string? query, string? document) = ReadPrompts(folder);
        return new VectorSettings
        {
            Vectors = new VectorSpec(ReadPooling(folder, modules[1].Path), dense),
            MostTokens = Math.Min(LongestText, ReadLength(folder)),
            QueryPrompt = query,
            DocumentPrompt = document,
        };
    }

    // The modules run in the order of the list. sentence-transformers also writes it for a network with a head of its own, which
    // then makes something else than vectors when nothing pools.
    private static List<(string Kind, string Path)>? ReadModules(ModelFolder folder, ModelConfig config)
    {
        if (folder.ReadFile(ModulesFile) is not { } json)
            return null;
        List<(string Type, string Kind, string Path)> modules = [];
        ModelJson.Read(ModulesFile, json, JsonValueKind.Array, root =>
        {
            if (root.GetArrayLength() > MostModules)
                throw new InferenceLimitExceededException(
                    $"The {ModulesFile} of the model has {root.GetArrayLength()} modules, and {MostModules} are allowed."
                );
            foreach (JsonElement module in root.EnumerateArray())
            {
                if (module.ValueKind != JsonValueKind.Object || Text(module, "type") is not { } type)
                    throw new MalformedFileException($"The {ModulesFile} of the model has a module without a type.");
                modules.Add((type, type[(type.LastIndexOf('.') + 1)..], Text(module, "path") ?? ""));
            }
        });

        if (
            !modules.Any(module => module.Kind == "Pooling")
            && !config.Texts("architectures").Any(network => network.EndsWith(HeadlessSuffix, StringComparison.Ordinal))
        )
            return null;
        foreach ((string type, string kind, _) in modules)
        {
            // A module of another package is code of the model's own, whatever its name is.
            if (
                !type.StartsWith(Package, StringComparison.Ordinal)
                || kind is not ("Transformer" or "Pooling" or "Dense" or "Normalize")
            )
                throw new UnsupportedFormatException(
                    $"The {ModulesFile} of the model has the module {FileCursor.Quote(type)}, which is not supported."
                );
        }

        string order = string.Join(' ', modules.Select(module => module.Kind));
        int last = modules.Count - (order.EndsWith(" Normalize", StringComparison.Ordinal) ? 1 : 0);
        if (
            last < 2
            || (modules[0].Kind, modules[1].Kind) != ("Transformer", "Pooling")
            || modules[2..last].Any(module => module.Kind != "Dense")
        )
            throw new UnsupportedFormatException(
                $"The {ModulesFile} of the model has the modules '{order}'. Only a Transformer, a Pooling, any Dense and a Normalize are supported, in this order."
            );
        if (modules[0].Path.Length > 0)
            throw new UnsupportedFormatException(
                $"The network of the model lies in the folder {FileCursor.Quote(modules[0].Path)} of its own, which is not supported."
            );
        return [.. modules.Select(module => (module.Kind, module.Path))];
    }

    private static TextPooling ReadPooling(ModelFolder folder, string path)
    {
        List<string> modes = [];
        ReadPart(folder, path, root =>
        {
            foreach (JsonProperty setting in root.EnumerateObject())
            {
                if (
                    setting.Name.StartsWith(PoolingFlag, StringComparison.Ordinal)
                    && setting.Value.ValueKind == JsonValueKind.True
                )
                    modes.Add(setting.Name[PoolingFlag.Length..]);
            }

            // Newer files have one name or a list in the place of the flags.
            if (root.TryGetProperty("pooling_mode", out JsonElement mode))
            {
                modes.Clear();
                modes.AddRange(mode.ValueKind == JsonValueKind.Array ? mode.EnumerateArray().Select(Name) : [Name(mode)]);
                if (modes.Count == 0)
                    throw new MalformedFileException("The model has an empty list as its pooling_mode.");
            }

            if (Flag(root, "include_prompt", true) is false)
                throw NotSupported("a pooling that leaves out the prompt");
        });
        return modes switch
        {
            [] or ["mean_tokens" or "mean"] => TextPooling.Mean,
            ["cls_token" or "cls"] => TextPooling.First,
            ["lasttoken"] => TextPooling.Last,
            [var other] => throw NotSupported($"the pooling {FileCursor.Quote(other)}"),
            _ => throw NotSupported($"several poolings together, {FileCursor.Quote(string.Join(", ", modes))}"),
        };

        static string Name(JsonElement mode) =>
            mode.GetString() ?? throw new MalformedFileException("The model has a pooling_mode without a name.");
    }

    private static DenseSpec ReadDense(ModelFolder folder, string path, InferenceLimits limits)
    {
        DenseSpec? dense = null;
        ReadPart(folder, path, root =>
        {
            // What the files do not name is a hyperbolic tangent.
            string activation = Text(root, "activation_function") ?? "Tanh";
            if (activation[(activation.LastIndexOf('.') + 1)..] != "Identity")
                throw NotSupported($"a dense layer with the activation {FileCursor.Quote(activation)}");
            if (Flag(root, "use_residual", false))
                throw NotSupported("a dense layer that adds what it got");
            if ((Text(root, "module_input_name") ?? Vector) != Vector || (Text(root, "module_output_name") ?? Vector) != Vector)
                throw NotSupported("a dense layer that does not take the vector and give it");
            dense = new DenseSpec(path, Columns("in_features"), Columns("out_features"), Flag(root, "bias", true));

            int Columns(string name) =>
                Number(root, name, path) is not { } columns
                    ? throw new MalformedFileException($"The {PartFile} of {FileCursor.Quote(path)} has no {name}.")
                : columns <= limits.MaxWidth ? columns
                : throw new InferenceLimitExceededException(
                    $"The model has a dense layer with an {name} of {columns}, and {limits.MaxWidth} are allowed."
                );
        });
        return dense!;
    }

    private static int ReadLength(ModelFolder folder)
    {
        int most = int.MaxValue;
        if (TextFiles.FirstOrDefault(name => folder.ReadFile(name) is not null) is not { } file)
            return most;
        ModelJson.Read(folder, file, root =>
        {
            if (Flag(root, "do_lower_case", false))
                throw NotSupported("a setting to make texts lower case");
            foreach (string name in ByPurpose)
            {
                if (root.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null)
                    throw NotSupported($"the setting {name}, by which queries and documents differ");
            }

            foreach (string name in OfNetwork)
            {
                if (HasMoreThanLoading(root, name))
                    throw NotSupported($"settings of its network in {name}");
            }

            foreach (string name in OfTokenizer)
            {
                if (HasMoreThanLoading(root, name))
                    throw NotSupported($"settings of its tokenizer in {name}");
            }

            const string processing = "processing_kwargs";
            if (
                Part(root, processing) is { } settings
                && (HasMoreThanLoading(settings, "common") || HasMoreThanLoading(settings, "text"))
            )
                throw NotSupported($"settings of its tokenizer in {processing}");

            RequireText(root, "transformer_task", "feature-extraction");
            RequireText(root, "module_output_name", "token_embeddings");
            if (Part(root, "modality_config") is { } kinds)
            {
                if (kinds.TryGetProperty("message", out _))
                    throw NotSupported("texts that are put into a chat");
                if (Part(kinds, "text") is not { } ofTexts)
                    throw NotSupported("a modality_config without texts");
                RequireText(ofTexts, "method", "forward");
                RequireText(ofTexts, "method_output_name", "last_hidden_state");
            }

            most = Number(root, "max_seq_length", file) ?? most;
        });
        return most;

        static bool HasMoreThanLoading(JsonElement root, string name) =>
            Part(root, name) is { } settings && settings.EnumerateObject().Any(setting => !OfLoading.Contains(setting.Name));

        static void RequireText(JsonElement root, string name, string usual)
        {
            if (Text(root, name) is { } text && text != usual)
                throw NotSupported($"the {name} {FileCursor.Quote(text)}");
        }
    }

    private static (string? Query, string? Document) ReadPrompts(ModelFolder folder)
    {
        Dictionary<string, string> prompts = new(StringComparer.Ordinal);
        ModelJson.Read(folder, PromptsFile, root =>
        {
            if (!root.TryGetProperty("prompts", out JsonElement all) || all.ValueKind == JsonValueKind.Null)
                return;
            if (all.ValueKind != JsonValueKind.Object)
                throw new MalformedFileException($"The {PromptsFile} of the model has prompts that are no map of texts.");
            int count = 0;
            foreach (JsonProperty prompt in all.EnumerateObject())
            {
                if (++count > MostPrompts)
                    throw new InferenceLimitExceededException(
                        $"The {PromptsFile} of the model has more than the {MostPrompts} prompts that are allowed."
                    );
                // A name without a text is that of a prompt that nobody knows.
                if (Text(all, prompt.Name) is not { } text)
                    continue;
                if (text.Length > LongestPrompt)
                    throw new InferenceLimitExceededException(
                        $"The {PromptsFile} of the model has a prompt of {text.Length} characters, and {LongestPrompt} are allowed."
                    );
                prompts[prompt.Name] = text;
            }
        });
        return (First("query", "web_search_query"), First("document", "passage", "corpus"));

        string? First(params string[] names) =>
            names.Select(name => prompts.GetValueOrDefault(name)).FirstOrDefault(text => text is not null);
    }

    private static void ReadPart(ModelFolder folder, string path, Action<JsonElement> read)
    {
        string name = $"{path}/{PartFile}";
        byte[] json = folder.ReadFile(path, PartFile)
            ?? throw new FileNotFoundException($"The model has no {name}, which its {ModulesFile} names.", name);
        ModelJson.Read(name, json, JsonValueKind.Object, read);
    }

    private static string? Text(JsonElement root, string name) =>
        !root.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null ? null
        : value.ValueKind == JsonValueKind.String ? value.GetString()
        : throw new MalformedFileException($"The model has the setting {FileCursor.Quote(name)}, which is no text.");

    private static JsonElement? Part(JsonElement root, string name) =>
        !root.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null ? null
        : value.ValueKind == JsonValueKind.Object ? value
        : throw new MalformedFileException($"The model has the setting {name}, which is no JSON object.");

    private static bool Flag(JsonElement root, string name, bool otherwise) =>
        !root.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null ? otherwise
        : value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean()
        : throw new MalformedFileException($"The model has the setting {name}, which is neither true nor false.");

    private static int? Number(JsonElement root, string name, string file) =>
        !root.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null ? null
        : value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number > 0 ? number
        : throw new MalformedFileException(
            $"The model has a {name} in {FileCursor.Quote(file)} that is no whole number above zero."
        );

    private static UnsupportedFormatException NotSupported(string what) =>
        new($"The model has {what}, which is not supported for vectors.");
}
