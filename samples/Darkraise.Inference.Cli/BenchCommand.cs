using System.Diagnostics;
using Darkraise.Inference.Translation;

namespace Darkraise.Inference.Cli;

/// <summary>Measures how fast texts are translated, and writes numbers only.</summary>
internal static class BenchCommand
{
    internal static async Task<int> RunAsync(CommandLine line)
    {
        ModelOptions options = new(line);
        int rounds = line.TakeNumber("--rounds") ?? 5;
        IReadOnlyList<string> arguments = line.TakeArguments(2, 2);
        List<string> texts = TextFile.ReadTexts(arguments[1]);

        Stopwatch clock = Stopwatch.StartNew();
        using MarianTranslator translator = options.Load(arguments[0]);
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
            json.WriteString("model", translator.Info.Name);
            json.WriteString("device", $"{translator.Device.Backend}, {translator.Device.Details}");
            json.WriteNumber("loadSeconds", Math.Round(loading, 3));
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
}
