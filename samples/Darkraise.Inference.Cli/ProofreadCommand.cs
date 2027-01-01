using System.Text;
using System.Text.Json;
using Darkraise.Inference.NGrams;
using Darkraise.Llm;
using Darkraise.Llm.OpenAiCompatible;
using Darkraise.Proofreading;

namespace Darkraise.Inference.Cli;

/// <summary>Finds errors in an EPUB book or in the lines of a text, and corrects those that are accepted.</summary>
internal static class ProofreadCommand
{
    private const string KeyVariable = "DARKLM_API_KEY";

    internal static async Task<int> RunAsync(CommandLine line)
    {
        DeviceOptions device = new(line);
        string? grammar = line.TakeValue("--grammar"),
            chat = line.TakeValue("--chat"),
            server = line.TakeValue("--server"),
            ngrams = line.TakeValue("--ngrams"),
            accept = line.TakeValue("--accept"),
            target = line.TakeValue("--out");
        string file = line.TakeArguments(1, 1)[0];
        if (accept is null == (grammar is null && chat is null && ngrams is null))
            throw new UsageException("proofread needs --grammar, --chat or --ngrams, or else --accept");
        if (chat is null && server is not null)
            throw new UsageException("--server needs --chat with a model of it");
        if (accept is not null && target is null)
            throw new UsageException("--accept needs --out with the file to write");
        if (target is not null)
            TextFile.RequireNew(target);

        if (accept is not null)
            return await WriteAsync(file, target!, ReadIssues(accept));

        List<IProofreadingCheck> checks = [];
        using GrammarTagger? tagger = grammar is null ? null : GrammarTagger.Load(grammar, device.Configure);
        using LanguageModel? model = chat is null || server is not null ? null : LanguageModel.Load(chat, device.Configure);
        DeviceOptions.Report(tagger?.Device);
        DeviceOptions.Report(model?.Device);
        using IChatClient? client = server is null ? model?.AsChatClient() : Connect(server, chat!);
        using NgramModel? characters = ngrams is null ? null : NgramModel.Load(ngrams);
        if (tagger is not null)
            checks.Add(new GrammarCheck(tagger));
        if (client is not null)
            checks.Add(new ChatCheck(client, model is null ? null : ForLocalModel()));
        if (characters is not null)
            checks.Add(new UnlikelyTextCheck(characters));
        Proofreader proofreader = new(checks);
        EpubProofreadingReport report = IsBook(file)
            ? await new EpubProofreader(proofreader).CheckAsync(file)
            : await CheckTextAsync(proofreader, file);

        TextFile.Write(json => WriteReport(json, report));
        foreach (string problem in report.Problems)
            Console.Error.WriteLine($"darklm: {problem}");
        int written = target is null ? 0 : await WriteAsync(file, target, report.Issues);
        return report.Problems.Count > 0 ? 1 : written;
    }

    private static OpenAiCompatibleClient Connect(string server, string model) =>
        new(CompatibleServer.At(server), Environment.GetEnvironmentVariable(KeyVariable) ?? "", model);

    private static ChatCheckOptions ForLocalModel() =>
        new()
        {
            Chat = new ChatOptions { Temperature = 0, Reasoning = ReasoningEffort.None },
        };

    private static bool IsBook(string path) => Path.GetExtension(path).Equals(".epub", StringComparison.OrdinalIgnoreCase);

    private static async Task<EpubProofreadingReport> CheckTextAsync(Proofreader proofreader, string file)
    {
        string[] lines = TextFile.Read(file, out _).Split('\n');
        IReadOnlyList<CheckedPassage> results = await proofreader.CheckAsync(lines);
        return new EpubProofreadingReport(
            [.. results.SelectMany((result, i) => result.Issues.Select(issue => new EpubIssue("", i, lines[i], issue)))],
            lines.Length,
            [.. results.Index().Where(one => one.Item.Error is not null).Select(one => $"Line {one.Index + 1}: {one.Item.Error}")]
        );
    }

    private static async Task<int> WriteAsync(string file, string target, IReadOnlyList<EpubIssue> accepted)
    {
        string? error = IsBook(file)
            ? (await EpubProofreader.ApplyAsync(file, target, accepted)).Message
            : await WriteTextAsync(file, target, accepted);
        if (error is null)
            return 0;
        Console.Error.WriteLine($"darklm: {error}");
        return 1;
    }

    private static async Task<string?> WriteTextAsync(string file, string target, IReadOnlyList<EpubIssue> accepted)
    {
        string[] lines = TextFile.Read(file, out Encoding encoding).Split('\n');
        foreach (IGrouping<int, EpubIssue> issues in accepted.GroupBy(one => one.Passage))
        {
            if (issues.Key < 0 || issues.Key >= lines.Length || issues.Any(one => one.Text != lines[issues.Key]))
                return $"line {issues.Key + 1} is not the one that was checked";
            StringBuilder line = new(lines[issues.Key]);
            int end = line.Length;
            foreach (TextIssue issue in issues.Select(one => one.Issue).OrderByDescending(issue => issue.Start))
            {
                if (issue.Replacement is null)
                    continue;
                if (issue.Start < 0 || issue.Length < 0 || issue.Start > end - issue.Length)
                    return $"an issue of line {issues.Key + 1} overlaps another one or lies outside of the line";
                line.Remove(issue.Start, issue.Length).Insert(issue.Start, issue.Replacement);
                end = issue.Start;
            }

            lines[issues.Key] = line.ToString();
        }

        await TextFile.WriteNewAsync(target, [.. encoding.GetPreamble(), .. encoding.GetBytes(string.Join('\n', lines))]);
        return null;
    }

    private static void WriteReport(Utf8JsonWriter json, EpubProofreadingReport report)
    {
        json.WriteStartObject();
        json.WriteNumber("passages", report.PassageCount);
        json.WriteStartArray("issues");
        foreach ((string document, int passage, string text, TextIssue issue) in report.Issues)
        {
            json.WriteStartObject();
            json.WriteString("document", document);
            json.WriteNumber("passage", passage);
            json.WriteNumber("start", issue.Start);
            json.WriteNumber("length", issue.Length);
            json.WriteString("original", issue.Original);
            json.WriteString("replacement", issue.Replacement);
            json.WriteString("source", issue.Source);
            json.WriteNumber("confidence", Math.Round(issue.Confidence, 3));
            json.WriteString("text", text);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static List<EpubIssue> ReadIssues(string path)
    {
        using JsonDocument file = JsonDocument.Parse(TextFile.Read(path, out _));
        try
        {
            return
            [
                .. file
                    .RootElement.GetProperty("issues")
                    .EnumerateArray()
                    .Select(issue => new EpubIssue(
                        Text(issue, "document")!,
                        Number(issue, "passage"),
                        Text(issue, "text")!,
                        new TextIssue(
                            Number(issue, "start"),
                            Number(issue, "length"),
                            Text(issue, "original")!,
                            Text(issue, "replacement"),
                            Text(issue, "source")!,
                            issue.GetProperty("confidence").GetSingle()
                        )
                    )),
            ];
        }
        catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new JsonException($"{path} is not a list of issues that this command wrote: {e.Message}", e);
        }

        static string? Text(JsonElement issue, string name) => issue.GetProperty(name).GetString();

        static int Number(JsonElement issue, string name) => issue.GetProperty(name).GetInt32();
    }
}
