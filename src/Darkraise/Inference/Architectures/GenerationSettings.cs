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

    /// <summary>The first setting that cannot be, for a message; null when all are right.</summary>
    internal string? FindMistake() =>
        !(float.IsFinite(Temperature) && Temperature >= 0) ? Mistake("temperature", Temperature, "a number from 0 up")
        : TopP is not (>= 0 and <= 1) ? Mistake("top-p", TopP, "a number from 0 to 1")
        : TopK < 0 ? Mistake("top-k", TopK, "a whole number from 0 up")
        : MinP is not (>= 0 and <= 1) ? Mistake("min-p", MinP, "a number from 0 to 1")
        : !(float.IsFinite(RepetitionPenalty) && RepetitionPenalty > 0)
            ? Mistake("repetition penalty", RepetitionPenalty, "a number above 0")
        : null;

    private static string Mistake(string name, float value, string wanted) =>
        string.Create(CultureInfo.InvariantCulture, $"The {name} is {value} and has to be {wanted}.");
}

/// <summary>What the files of a language model say about the making of an answer.</summary>
internal sealed record GenerationSettings
{
    private const string GenerationFile = "generation_config.json";
    private const string ModelFile = "config.json";
    private const string TokenizerFile = "tokenizer_config.json";

    /// <summary>What a caller gets who asks for nothing else.</summary>
    internal SamplingSettings Sampling { get; init; } = new();

    /// <summary>The tokens that end an answer. A file can name some that the vocabulary does not have.</summary>
    internal IReadOnlyList<int> EndTokens { get; init; } = [];

    /// <summary>The text of one more; null for none.</summary>
    internal string? EndText { get; init; }

    /// <exception cref="FileFormatException">A file is damaged or over a limit, or a setting cannot be.</exception>
    internal static GenerationSettings Read(ModelFolder folder)
    {
        GenerationSettings settings = folder.Weights is GgufContainer gguf ? FromGguf(gguf.Metadata) : FromFiles(folder);
        return settings.Sampling.FindMistake() is { } mistake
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
        SamplingSettings sampling = new();
        List<int> ends = [];
        Read(folder, GenerationFile, root =>
        {
            ends.AddRange(ReadEnds(root));
            sampling = MakeSampling(name => ReadNumber(root, name), "temperature", "repetition_penalty");
            bool samples = root.TryGetProperty("do_sample", out JsonElement flag) && flag.ValueKind == JsonValueKind.True;
            // A temperature that the file does not name is 1 there.
            sampling = sampling with
            {
                Temperature =
                    !samples ? 0
                    : ReadNumber(root, "temperature") is null ? 1
                    : sampling.Temperature,
            };
        });
        Read(folder, ModelFile, root => ends.AddRange(ReadEnds(root)));
        string? text = null;
        Read(folder, TokenizerFile, root =>
        {
            if (!root.TryGetProperty("eos_token", out JsonElement token))
                return;
            if (token.ValueKind == JsonValueKind.Object && token.TryGetProperty("content", out JsonElement content))
                token = content;
            text = token.ValueKind == JsonValueKind.String ? token.GetString() : null;
        });
        return new GenerationSettings
        {
            Sampling = sampling,
            EndTokens = [.. ends.Distinct()],
            EndText = text,
        };
    }

    private static SamplingSettings MakeSampling(Func<string, double?> read, string temperature, string penalty) =>
        new()
        {
            Temperature = (float)(read(temperature) ?? 0),
            TopP = (float)(read("top_p") ?? 1),
            // Files write -1 too for all tokens.
            TopK = (int)Math.Clamp(read("top_k") ?? 0, 0, int.MaxValue),
            MinP = (float)(read("min_p") ?? 0),
            RepetitionPenalty = (float)(read(penalty) ?? 1),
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

    private static void Read(ModelFolder folder, string name, Action<JsonElement> read)
    {
        if (folder.ReadFile(name) is not { } json)
            return;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new MalformedFileException($"The {name} of the model is no JSON object.");
            read(document.RootElement);
        }
        // The last one is for a text with half of a surrogate pair.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new MalformedFileException($"The {name} of the model is damaged: {e.Message}", e);
        }
    }
}
