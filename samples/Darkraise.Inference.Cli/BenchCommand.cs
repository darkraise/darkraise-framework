using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Darkraise.Inference.Translation;

namespace Darkraise.Inference.Cli;

/// <summary>Measures how fast texts are translated, and writes numbers only.</summary>
internal static class BenchCommand
{
    private const int UsualAnswer = 64;

    internal static async Task<int> RunAsync(CommandLine line)
    {
        ModelOptions options = new(line);
        int rounds = line.TakeNumber("--rounds") ?? 5;
        int? answer = line.TakeNumber("--max-tokens");
        IReadOnlyList<string> arguments = line.TakeArguments(2, 2);
        if (ModelOptions.IsLanguageModel(arguments[0]))
            return await ContinueAsync(options, arguments[0], TextFile.Read(arguments[1], out _), rounds, answer ?? UsualAnswer);
        if (answer is not null)
            throw new UsageException("--max-tokens is for a language model");
        return await TranslateAsync(options, arguments[0], TextFile.ReadTexts(arguments[1]), rounds);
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
        List<(int PromptTokens, double PromptSeconds, int AnswerTokens, double AnswerSeconds)> measured = [];
        for (int round = 0; round < rounds; round++)
        {
            // Another beginning, or the model would not read the prompt again.
            string prompt = string.Create(CultureInfo.InvariantCulture, $"{round + 1}. {text}");
            GenerationResult read = await RunAsync(1);
            double reading = clock.Elapsed.TotalSeconds;
            GenerationResult written = await RunAsync(answer);
            if ((read.Error ?? written.Error) is { } error)
            {
                Console.Error.WriteLine($"darklm: {error}");
                return 1;
            }

            measured.Add((read.PromptTokens - read.CachedTokens, reading, written.AnswerTokens, clock.Elapsed.TotalSeconds));

            async Task<GenerationResult> RunAsync(int tokens)
            {
                clock.Restart();
                GenerationResult? result = null;
                await foreach (
                    GenerationUpdate update in model.StreamAsync(prompt, new() { MaxTokens = tokens, Temperature = 0 })
                )
                    result = update.Result;
                return result!;
            }
        }

        TextFile.Write(json =>
        {
            json.WriteStartObject();
            WriteModel(json, model.Info, model.Device, loading);
            json.WriteStartArray("rounds");
            foreach ((int promptTokens, double promptSeconds, int answerTokens, double answerSeconds) in measured)
            {
                json.WriteStartObject();
                json.WriteNumber("promptTokens", promptTokens);
                json.WriteNumber("promptTokensPerSecond", Math.Round(promptTokens / promptSeconds, 1));
                json.WriteNumber("answerTokens", answerTokens);
                json.WriteNumber("answerTokensPerSecond", Math.Round(answerTokens / answerSeconds, 1));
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
