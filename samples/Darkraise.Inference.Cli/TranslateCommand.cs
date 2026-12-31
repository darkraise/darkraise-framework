using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;
using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Inference.Translation;

namespace Darkraise.Inference.Cli;

/// <summary>Translates texts. One that fails stays as it is in lines and in a quest, and is null in JSON.</summary>
internal static class TranslateCommand
{
    internal static async Task<int> RunAsync(CommandLine line)
    {
        ModelOptions options = new(line);
        string? file = line.TakeValue("--file");
        string? target = line.TakeValue("--out");
        IReadOnlyList<string> arguments = line.TakeArguments(1, int.MaxValue);
        if (file is not null && arguments.Count > 1)
            throw new UsageException("the texts are on the command line or in the file, not in both");
        if (file is not null && (HasExtension(file, ".qm") || HasExtension(file, ".qmm")))
        {
            if (target is null || !HasExtension(target, ".qmm"))
                throw new UsageException("a quest needs --out with the .qmm file to write");
            return await TranslateQuestAsync(options, arguments[0], file, target);
        }

        if (target is not null)
            throw new UsageException("--out is for a quest, which is a .qm or .qmm file");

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

    private static async Task<int> TranslateQuestAsync(ModelOptions options, string model, string file, string target)
    {
        byte[] quest = await File.ReadAllBytesAsync(file);
        options.IsSpaceRangers = true;
        using MarianTranslator translator = options.Load(model);
        QuestTranslation translation = await new QuestTranslator(translator).TranslateAsync(quest);
        await File.WriteAllBytesAsync(target, translation.Data);
        foreach (QuestTextProblem problem in translation.Problems)
        {
            string state = problem.Translation is null ? "not translated" : "needs a look";
            (QmmTextKind kind, int owner, int index) = problem.Address;
            Console.Error.WriteLine($"darklm: {kind} {owner + 1}.{index + 1}: {state}. {string.Join(' ', problem.Reasons)}");
        }

        return translation.Problems.All(problem => problem.Translation is not null) ? 0 : 1;
    }

    private static bool HasExtension(string path, string extension) =>
        Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase);

    private static List<string> ReadLines(TextReader reader)
    {
        List<string> lines = [];
        while (reader.ReadLine() is { } line)
            lines.Add(line);
        return lines;
    }
}
