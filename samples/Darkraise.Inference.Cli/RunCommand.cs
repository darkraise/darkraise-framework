using System.Globalization;
using System.Text.Json.Nodes;
using Darkraise.Inference.Constraints;
using Darkraise.Llm;

namespace Darkraise.Inference.Cli;

/// <summary>Answers a message with a language model, and writes the answer while it is made.</summary>
internal static class RunCommand
{
    private const string CutOff = "the answer is cut off, because it reached --max-tokens or the end of the context";

    internal static async Task<int> RunAsync(CommandLine line)
    {
        DeviceOptions device = new(line);
        int? contextLength = line.TakeNumber("--context"),
            maxTokens = line.TakeNumber("--max-tokens"),
            seed = line.TakeNumber("--seed", least: 0);
        double? temperature = ReadTemperature(line.TakeValue("--temperature"));
        string? system = line.TakeValue("--system"),
            schemaFile = line.TakeValue("--schema");
        bool isRaw = line.TakeFlag("--raw"),
            thinks = line.TakeFlag("--think"),
            thinksNot = line.TakeFlag("--no-think");
        IReadOnlyList<string> arguments = line.TakeArguments(1, int.MaxValue);
        if (thinks && thinksNot)
            throw new UsageException("--think and --no-think exclude each other");
        if (isRaw && (system is not null || thinks || thinksNot))
            throw new UsageException("--raw goes without --system, --think and --no-think, which are for a conversation");
        JsonObject? schema = schemaFile is null ? null : ReadSchema(schemaFile);
        string text = arguments.Count > 1 ? string.Join(' ', arguments.Skip(1)) : TextFile.ReadInput();

        using LanguageModel model = LanguageModel.Load(arguments[0], options =>
        {
            device.Configure(options);
            options.ContextLength = contextLength;
            options.MaxSequences = 1;
        });
        DeviceOptions.Report(model.Device);
        string? error = isRaw
            ? await ContinueAsync(
                model,
                text,
                new GenerationOptions
                {
                    MaxTokens = maxTokens,
                    Temperature = (float?)temperature,
                    Seed = seed,
                    Constraint = schema is null ? null : OutputConstraint.FromJsonSchema(schema),
                }
            )
            : await AnswerAsync(
                model,
                text,
                new ChatOptions
                {
                    System = system,
                    MaxOutputTokens = maxTokens,
                    Temperature = temperature,
                    Seed = seed,
                    Reasoning =
                        thinks ? ReasoningEffort.High
                        : thinksNot ? ReasoningEffort.None
                        : null,
                    OutputFormat = schema is null ? null : new ChatOutputFormat("answer", schema),
                }
            );
        Console.Out.WriteLine();
        if (error is null)
            return 0;
        Console.Error.WriteLine($"darklm: {error}");
        return 1;
    }

    private static async Task<string?> AnswerAsync(LanguageModel model, string text, ChatOptions options)
    {
        using IChatClient client = model.AsChatClient();
        bool hasReasoned = false;
        ChatResponse? response = null;
        await foreach (ChatUpdate update in client.StreamAsync(text, options))
        {
            // The answer alone is the output, so that another program can read it.
            Console.Error.Write(update.Reasoning);
            hasReasoned |= update.Reasoning is not null;
            if (hasReasoned && update.Text is not null)
            {
                Console.Error.WriteLine();
                hasReasoned = false;
            }

            Console.Out.Write(update.Text);
            response = update.Response;
        }

        if (hasReasoned)
            Console.Error.WriteLine();
        foreach (string warning in response!.Warnings)
            Console.Error.WriteLine($"\ndarklm: {warning}");
        return response.Error?.Message ?? (response.FinishReason == ChatFinishReason.Length ? CutOff : null);
    }

    private static async Task<string?> ContinueAsync(LanguageModel model, string text, GenerationOptions options)
    {
        GenerationResult? result = null;
        await foreach (GenerationUpdate update in model.StreamAsync(text, options))
        {
            Console.Out.Write(update.Text);
            result = update.Result;
        }

        return result!.Error ?? (result.End is GenerationEnd.TokenLimit or GenerationEnd.ContextFull ? CutOff : null);
    }

    private static double? ReadTemperature(string? text) =>
        text is null ? null
        : double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number) ? number
        : throw new UsageException("--temperature needs a number, 0 or above");

    private static JsonObject ReadSchema(string path) =>
        JsonNode.Parse(TextFile.Read(path, out _)) as JsonObject ?? throw new UsageException($"{path} is no JSON object");
}
