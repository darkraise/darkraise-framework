using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Inference.Evaluation;
using Darkraise.Inference.Translation;

namespace Darkraise.Inference.Cli;

/// <summary>
/// Compares translations with known ones. It writes numbers only, and names a text by its number, so a report never holds a text.
/// </summary>
internal static class EvaluateCommand
{
    internal static async Task<int> RunAsync(CommandLine line)
    {
        ModelOptions options = new(line);
        bool withTokens = line.TakeFlag("--with-tokens");
        IReadOnlyList<string> arguments = line.TakeArguments(2, 2);
        if (withTokens && !options.IsSpaceRangers)
            throw new UsageException("--with-tokens needs --space-rangers, which says what a tag or a value is");

        List<(string Text, string Translation)> pairs = TextFile.ReadPairs(arguments[1]);
        int[] rows =
        [
            .. Enumerable
                .Range(0, pairs.Count)
                .Where(row => !withTokens || SpaceRangerText.ProtectedText.IsMatch(pairs[row].Text)),
        ];
        using MarianTranslator translator = options.Load(arguments[0]);
        DeviceOptions.Report(translator.Device);
        Stopwatch clock = Stopwatch.StartNew();
        IReadOnlyList<MarianTranslation> translations = await translator.TranslateManyAsync([
            .. rows.Select(row => pairs[row].Text),
        ]);
        double seconds = clock.Elapsed.TotalSeconds;

        (int Row, MarianTranslation Translation)[] done =
        [
            .. rows.Zip(translations).Where(result => result.Second.Text is not null),
        ];
        int[] changed = options.IsSpaceRangers
            ? [.. done.Where(result => !AreKept(pairs[result.Row].Text, result.Translation.Text!)).Select(result => result.Row)]
            : [];
        TextFile.Write(json =>
        {
            json.WriteStartObject();
            json.WriteString("model", translator.Info.Name);
            json.WriteString("device", $"{translator.Device.Backend}, {translator.Device.Details}");
            json.WriteNumber("texts", rows.Length);
            json.WriteNumber("translated", done.Length);
            json.WriteNumber("translatedShare", rows.Length == 0 ? 0 : Math.Round((double)done.Length / rows.Length, 4));
            json.WriteNumber("translatedInParts", done.Count(result => result.Translation.WasSplit));
            WriteRows(json, "failedTexts", rows.Except(done.Select(result => result.Row)));
            WriteRows(json, "textsWithChangedTokens", changed);
            json.WriteNumber(
                "chrF++",
                Math.Round(
                    TranslationScores.Chrf(
                        [.. done.Select(result => result.Translation.Text!)],
                        [.. done.Select(result => pairs[result.Row].Translation)]
                    ),
                    2
                )
            );
            json.WriteNumber("seconds", Math.Round(seconds, 2));
            json.WriteNumber("textsPerSecond", Math.Round(rows.Length / seconds, 2));
            json.WriteEndObject();
        });
        return done.Length == rows.Length && changed.Length == 0 ? 0 : 1;
    }

    private static void WriteRows(Utf8JsonWriter json, string name, IEnumerable<int> rows)
    {
        json.WriteStartArray(name);
        foreach (int row in rows)
            json.WriteNumberValue(row + 1);
        json.WriteEndArray();
    }

    // Does not ask the translator, which claims to hold this.
    private static bool AreKept(string text, string translation)
    {
        string[] wanted = Tokens(text),
            written = Tokens(translation);
        return wanted.Where(IsTag).SequenceEqual(written.Where(IsTag))
            && wanted.Order(StringComparer.Ordinal).SequenceEqual(written.Order(StringComparer.Ordinal));

        static string[] Tokens(string text) => [.. SpaceRangerText.ProtectedText.Matches(text).Select(match => match.Value)];

        static bool IsTag(string token) =>
            SpaceRangerText.FormatTags.Match(token) is { Success: true } match && match.Length == token.Length;
    }
}
