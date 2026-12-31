using Darkraise.Inference.Translation;

namespace Darkraise.Inference.Cli;

/// <summary>Translates texts. One that fails stays as it is in lines, and is null in JSON.</summary>
internal static class TranslateCommand
{
    internal static async Task<int> RunAsync(CommandLine line)
    {
        ModelOptions options = new(line);
        string? file = line.TakeValue("--file");
        IReadOnlyList<string> arguments = line.TakeArguments(1, int.MaxValue);
        if (file is not null && arguments.Count > 1)
            throw new UsageException("the texts are on the command line or in the file, not in both");

        using MarianTranslator translator = options.Load(arguments[0]);
        List<string> texts =
            arguments.Count > 1 ? [.. arguments.Skip(1)]
            : file is not null ? TextFile.ReadTexts(file)
            : ReadLines(Console.In);
        IReadOnlyList<MarianTranslation> translations = await translator.TranslateManyAsync(texts);
        if (file is not null && TextFile.IsJson(file))
        {
            TextFile.Write(json =>
            {
                json.WriteStartArray();
                foreach (MarianTranslation translation in translations)
                    json.WriteStringValue(translation.Text);
                json.WriteEndArray();
            });
        }
        else
        {
            for (int i = 0; i < texts.Count; i++)
                Console.Out.WriteLine(translations[i].Text ?? texts[i]);
        }

        for (int i = 0; i < texts.Count; i++)
        {
            if (translations[i].Error is { } error)
                Console.Error.WriteLine($"darklm: text {i + 1}: {error}");
        }

        return translations.All(translation => translation.Error is null) ? 0 : 1;
    }

    private static List<string> ReadLines(TextReader reader)
    {
        List<string> lines = [];
        while (reader.ReadLine() is { } line)
            lines.Add(line);
        return lines;
    }
}
