using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Architectures;

/// <summary>How the next token is chosen. The defaults take the likeliest one.</summary>
internal sealed record SamplingSettings
{
    internal float Temperature { get; init; }

    internal float TopP { get; init; } = 1;

    internal int TopK { get; init; }

    internal float MinP { get; init; }

    internal float RepetitionPenalty { get; init; } = 1;

    internal float PresencePenalty { get; init; }

    /// <summary>The first setting that cannot be, for a message; null when all are right.</summary>
    internal string? FindMistake() =>
        !(float.IsFinite(Temperature) && Temperature >= 0) ? Mistake("temperature", Temperature, "a number from 0 up")
        : TopP is not (>= 0 and <= 1) ? Mistake("top-p", TopP, "a number from 0 to 1")
        : TopK < 0 ? Mistake("top-k", TopK, "a whole number from 0 up")
        : MinP is not (>= 0 and <= 1) ? Mistake("min-p", MinP, "a number from 0 to 1")
        : !(float.IsFinite(RepetitionPenalty) && RepetitionPenalty > 0)
            ? Mistake("repetition penalty", RepetitionPenalty, "a number above 0")
        : !float.IsFinite(PresencePenalty) ? Mistake("presence penalty", PresencePenalty, "a number")
        : null;

    private static string Mistake(string name, float value, string wanted) =>
        string.Create(CultureInfo.InvariantCulture, $"The {name} is {value} and has to be {wanted}.");
}

/// <summary>What a caller, a file or a family of models says about the choice of the next token; null where it says nothing.</summary>
internal sealed record SamplingChoice
{
    internal float? Temperature { get; init; }

    internal float? TopP { get; init; }

    internal int? TopK { get; init; }

    internal float? MinP { get; init; }

    internal float? RepetitionPenalty { get; init; }

    internal float? PresencePenalty { get; init; }
}

/// <summary>What the files of a language model say about the making of an answer.</summary>
internal sealed record GenerationSettings
{
    private const string GenerationFile = "generation_config.json";
    private const string ModelFile = "config.json";

    internal SamplingChoice Sampling { get; init; } = new();

    /// <summary>What the makers of the family recommend; null when nothing is known.</summary>
    internal SamplingChoice? OfFamily { get; init; }

    /// <summary>Whether the files ask for chance, with or without a temperature.</summary>
    internal bool Samples { get; init; }

    /// <summary>The tokens that end an answer. A file can name some that the vocabulary does not have.</summary>
    internal IReadOnlyList<int> EndTokens { get; init; } = [];

    /// <summary>The texts of more. The vocabulary can lack them too.</summary>
    internal IReadOnlyList<string> EndTexts { get; init; } = [];

    /// <summary>
    /// How tokens are chosen for a caller. The family's choice belongs to its temperature, so it counts only when neither the
    /// caller nor a file names one.
    /// </summary>
    internal SamplingSettings SamplingFor(SamplingChoice caller)
    {
        SamplingChoice? family = (caller.Temperature ?? Sampling.Temperature) is null ? OfFamily : null;
        SamplingSettings plain = new();
        return new SamplingSettings
        {
            Temperature = caller.Temperature ?? Sampling.Temperature ?? family?.Temperature ?? (Samples ? 1 : plain.Temperature),
            TopP = caller.TopP ?? Sampling.TopP ?? family?.TopP ?? plain.TopP,
            TopK = caller.TopK ?? Sampling.TopK ?? family?.TopK ?? plain.TopK,
            MinP = caller.MinP ?? Sampling.MinP ?? family?.MinP ?? plain.MinP,
            RepetitionPenalty = caller.RepetitionPenalty
                ?? Sampling.RepetitionPenalty
                ?? family?.RepetitionPenalty
                ?? plain.RepetitionPenalty,
            PresencePenalty = caller.PresencePenalty
                ?? Sampling.PresencePenalty
                ?? family?.PresencePenalty
                ?? plain.PresencePenalty,
        };
    }

    /// <param name="folder">The files of the model.</param>
    /// <param name="architecture">Its network, as <see cref="ModelConfig.Architecture"/> has it.</param>
    /// <exception cref="FileFormatException">A file is damaged or over a limit, or a setting cannot be.</exception>
    internal static GenerationSettings Read(ModelFolder folder, string architecture)
    {
        GenerationSettings settings = folder.Weights is GgufContainer gguf ? FromGguf(gguf.Metadata) : FromFiles(folder);
        (SamplingChoice? OfFamily, IReadOnlyList<string> Ends) known = architecture switch
        {
            DecoderFamily.Gemma3 => (DecoderFamily.Gemma3Sampling, [DecoderFamily.Gemma3End]),
            DecoderFamily.Qwen35 => (DecoderFamily.Qwen35Sampling, DecoderFamily.Qwen35Ends),
            _ => (null, []),
        };
        // Many files name only the end of a text, or only that of a turn.
        settings = settings with { OfFamily = known.OfFamily, EndTexts = [.. settings.EndTexts, .. known.Ends] };
        return settings.SamplingFor(new SamplingChoice()).FindMistake() is { } mistake
            ? throw new MalformedFileException($"The settings of the model for its answers are wrong. {mistake}")
            : settings;
    }

    private static GenerationSettings FromGguf(GgufMetadata metadata)
    {
        string[] ends = ["eos_token_id", "eot_token_id", "eom_token_id"];
        return new GenerationSettings
        {
            Sampling = MakeSampling(name => metadata.Number("general.sampling." + name), "temp", "penalty_repeat"),
            EndTokens = [.. Tokens(ends.Select(name => metadata.Number("tokenizer.ggml." + name)))],
        };
    }

    private static GenerationSettings FromFiles(ModelFolder folder)
    {
        SamplingChoice sampling = new();
        bool samples = false;
        List<int> ends = [];
        ModelJson.Read(folder, GenerationFile, root =>
        {
            ends.AddRange(ReadEnds(root));
            sampling = MakeSampling(name => ReadNumber(root, name), "temperature", "repetition_penalty");
            JsonValueKind flag = root.TryGetProperty("do_sample", out JsonElement value) ? value.ValueKind : JsonValueKind.Null;
            samples = flag == JsonValueKind.True;
            // Without the flag transformers does not look at the temperature.
            if (!samples)
                sampling = sampling with { Temperature = flag == JsonValueKind.Null ? null : 0 };
        });
        ModelJson.Read(folder, ModelFile, root => ends.AddRange(ReadEnds(root)));
        string? text = null;
        ModelJson.Read(folder, ModelJson.TokenizerFile, root => text = ModelJson.SpecialToken(root, "eos_token"));
        return new GenerationSettings
        {
            Sampling = sampling,
            Samples = samples,
            EndTokens = [.. ends.Distinct()],
            EndTexts = text is null ? [] : [text],
        };
    }

    private static SamplingChoice MakeSampling(Func<string, double?> read, string temperature, string penalty) =>
        new()
        {
            Temperature = (float?)read(temperature),
            TopP = (float?)read("top_p"),
            // Files write -1 too for all tokens.
            TopK = read("top_k") is { } count ? (int)Math.Clamp(count, 0, int.MaxValue) : null,
            MinP = (float?)read("min_p"),
            RepetitionPenalty = (float?)read(penalty),
        };

    private static IEnumerable<int> ReadEnds(JsonElement root)
    {
        if (!root.TryGetProperty("eos_token_id", out JsonElement ends))
            return [];
        IEnumerable<JsonElement> all = ends.ValueKind == JsonValueKind.Array ? ends.EnumerateArray() : [ends];
        return Tokens(all.Select(end => end.ValueKind == JsonValueKind.Number ? end.GetDouble() : (double?)null));
    }

    private static IEnumerable<int> Tokens(IEnumerable<double?> numbers) =>
        numbers.Where(number => number is >= 0 and <= int.MaxValue).Select(number => (int)number!.Value).Distinct();

    private static double? ReadNumber(JsonElement root, string name) =>
        !root.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null ? null
        : value.ValueKind == JsonValueKind.Number ? value.GetDouble()
        : throw new MalformedFileException($"The {GenerationFile} of the model has a {name} that is not a number.");
}
