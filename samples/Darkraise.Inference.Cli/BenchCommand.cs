using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Darkraise.Inference.Translation;
using Darkraise.Llm;

namespace Darkraise.Inference.Cli;

/// <summary>Measures how fast a model works, and writes numbers only.</summary>
internal static class BenchCommand
{
    private const int UsualAnswer = 64;

    // The first token of an answer belongs to the time of the prompt.
    private const int LeastAnswer = 2;

    internal static async Task<int> RunAsync(CommandLine line)
    {
        ModelOptions options = new(line);
        int rounds = line.TakeNumber("--rounds") ?? 5;
        int? answer = line.TakeNumber("--max-tokens", LeastAnswer);
        IReadOnlyList<string> arguments = line.TakeArguments(2, 2);
        bool isEmbedder = EmbedderOptions.IsEmbedder(arguments[0]);
        if (!isEmbedder && ModelOptions.IsLanguageModel(arguments[0]))
            return await ContinueAsync(options, arguments[0], TextFile.Read(arguments[1], out _), rounds, answer ?? UsualAnswer);
        if (answer is not null)
            throw new UsageException("--max-tokens is for a language model");
        List<string> texts = TextFile.ReadTexts(arguments[1]);
        return isEmbedder
            ? await EmbedAsync(options, arguments[0], texts, rounds)
            : await TranslateAsync(options, arguments[0], texts, rounds);
    }

    private static async Task<int> EmbedAsync(ModelOptions options, string path, List<string> texts, int rounds)
    {
        Stopwatch clock = Stopwatch.StartNew();
        using EmbeddingModel model = options.LoadEmbedder(path);
        DeviceOptions.Report(model.Device);
        double loading = clock.Elapsed.TotalSeconds;
        List<double> measured = [];
        long tokens = 0;
        for (int round = 0; round < rounds; round++)
        {
            clock.Restart();
            LlmResult<EmbeddingBatch> result = await model.EmbedAsync(texts);
            measured.Add(clock.Elapsed.TotalSeconds);
            if (result.Error is { } error)
            {
                Console.Error.WriteLine($"darklm: {error.Message}");
                return 1;
            }

            tokens = result.Value!.Usage!.InputTokens;
        }

        TextFile.Write(json =>
        {
            json.WriteStartObject();
            WriteModel(json, model.Info, model.Device, loading);
            json.WriteNumber("texts", texts.Count);
            json.WriteNumber("tokens", tokens);
            json.WriteStartArray("rounds");
            foreach (double seconds in measured)
            {
                json.WriteStartObject();
                json.WriteNumber("seconds", Math.Round(seconds, 3));
                json.WriteNumber("tokensPerSecond", Math.Round(tokens / seconds, 1));
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        });
        return 0;
    }

    private static async Task<int> TranslateAsync(ModelOptions options, string path, List<string> texts, int rounds)
    {
        Stopwatch clock = Stopwatch.StartNew();
        using MarianTranslator translator = options.Load(path);
        DeviceOptions.Report(translator.Device);
        double loading = clock.Elapsed.TotalSeconds;
        List<(double Seconds, double ProcessorSeconds)> measured = [];
        int failed = 0;
        for (int round = 0; round < rounds; round++)
        {
            TimeSpan before = Environment.CpuUsage.TotalTime;
            clock.Restart();
            IReadOnlyList<MarianTranslation> translations = await translator.TranslateManyAsync(texts);
            measured.Add((clock.Elapsed.TotalSeconds, (Environment.CpuUsage.TotalTime - before).TotalSeconds));
            failed = translations.Count(translation => translation.Error is not null);
        }

        TextFile.Write(json =>
        {
            json.WriteStartObject();
            WriteModel(json, translator.Info, translator.Device, loading);
            json.WriteNumber("texts", texts.Count);
            json.WriteNumber("failed", failed);
            json.WriteStartArray("rounds");
            foreach ((double seconds, double processorSeconds) in measured)
            {
                json.WriteStartObject();
                json.WriteNumber("seconds", Math.Round(seconds, 3));
                json.WriteNumber("processorSeconds", Math.Round(processorSeconds, 3));
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteNumber("bestTextsPerSecond", Math.Round(texts.Count / measured.Min(round => round.Seconds), 2));
            json.WriteEndObject();
        });
        return failed == 0 ? 0 : 1;
    }

    private static async Task<int> ContinueAsync(ModelOptions options, string path, string text, int rounds, int answer)
    {
        Stopwatch clock = Stopwatch.StartNew();
        using LanguageModel model = options.LoadLanguageModel(path);
        DeviceOptions.Report(model.Device);
        double loading = clock.Elapsed.TotalSeconds;
        List<(GenerationResult Result, int Updates, double PromptSeconds, double AnswerSeconds)> measured = [];
        for (int round = 0; round < rounds; round++)
        {
            // Another beginning, or the model would not read the prompt again.
            string prompt = string.Create(CultureInfo.InvariantCulture, $"{round + 1}. {text}");
            GenerationResult? result = null;
            int updates = 0;
            double first = 0,
                last = 0;
            clock.Restart();
            await foreach (GenerationUpdate update in model.StreamAsync(prompt, new() { MaxTokens = answer, Temperature = 0 }))
            {
                result = update.Result;
                if (update.Text.Length == 0)
                    continue;
                last = clock.Elapsed.TotalSeconds;
                if (updates++ == 0)
                    first = last;
            }

            if (result!.Error is { } error)
            {
                Console.Error.WriteLine($"darklm: {error}");
                return 1;
            }

            if (updates < 2)
            {
                Console.Error.WriteLine("darklm: the model wrote too little after this text to measure it");
                return 1;
            }

            measured.Add((result, updates, first, last - first));
        }

        TextFile.Write(json =>
        {
            json.WriteStartObject();
            WriteModel(json, model.Info, model.Device, loading);
            json.WriteStartArray("rounds");
            foreach ((GenerationResult result, int updates, double promptSeconds, double answerSeconds) in measured)
            {
                int promptTokens = result.PromptTokens - result.CachedTokens;
                json.WriteStartObject();
                json.WriteNumber("promptTokens", promptTokens);
                json.WriteNumber("promptTokensPerSecond", Math.Round(promptTokens / promptSeconds, 1));
                json.WriteNumber("answerTokens", result.AnswerTokens);
                // With fewer of them than tokens some were held back, which moves the first or the last time.
                json.WriteNumber("updates", updates);
                json.WriteNumber("answerTokensPerSecond", Math.Round((result.AnswerTokens - 1) / answerSeconds, 1));
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        });
        return 0;
    }

    private static void WriteModel(Utf8JsonWriter json, LocalModelInfo info, ComputeDevice device, double loading)
    {
        json.WriteString("model", info.Name);
        json.WriteString("device", $"{device.Backend}, {device.Details}");
        json.WriteNumber("loadSeconds", Math.Round(loading, 3));
    }
}
