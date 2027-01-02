using Darkraise.Llm;

namespace Darkraise.Inference.Cli;

/// <summary>Writes the vectors of texts.</summary>
internal static class EmbedCommand
{
    internal static async Task<int> RunAsync(CommandLine line)
    {
        EmbedderOptions options = new(line);
        string? file = line.TakeValue("--file");
        int? dimensions = line.TakeNumber("--dimensions");
        EmbeddingInput? input = line.TakeValue("--input") switch
        {
            null => null,
            "query" => EmbeddingInput.Query,
            "document" => EmbeddingInput.Document,
            var other => throw new UsageException($"--input is query or document, not {other}"),
        };
        IReadOnlyList<string> arguments = line.TakeArguments(1, file is null ? int.MaxValue : 1);
        options.RequireUseOfPrompts(input);
        List<string> texts =
            file is not null ? TextFile.ReadTexts(file)
            : arguments.Count > 1 ? [.. arguments.Skip(1)]
            : TextFile.ReadLines(new StringReader(TextFile.ReadInput()));
        if (texts.Count == 0)
            throw new UsageException("there is no text");

        using EmbeddingModel model = options.Load(arguments[0]);
        DeviceOptions.Report(model.Device);
        LlmResult<EmbeddingBatch> result = await model.EmbedAsync(texts, new() { Input = input, Dimensions = dimensions });
        if (result.Error is { } error)
        {
            Console.Error.WriteLine($"darklm: {error.Message}");
            return 1;
        }

        TextFile.Write(
            json =>
            {
                json.WriteStartArray();
                foreach (ReadOnlyMemory<float> vector in result.Value!.Vectors)
                {
                    json.WriteStartArray();
                    foreach (float number in vector.Span)
                        json.WriteNumberValue(number);
                    json.WriteEndArray();
                }

                json.WriteEndArray();
            },
            isIndented: false
        );
        return 0;
    }
}
