using Darkraise.Imaging;
using Darkraise.Llm;

namespace Darkraise.Inference.Cli;

/// <summary>The options that a model has which makes vectors.</summary>
internal sealed class EmbedderOptions(CommandLine line)
{
    private readonly DeviceOptions _device = new(line);
    private readonly string? _queryPrompt = line.TakeValue("--query-prompt");
    private readonly string? _documentPrompt = line.TakeValue("--document-prompt");

    /// <summary>Refuses what would stand before other texts than those of the command.</summary>
    internal void RequireUseOfPrompts(EmbeddingInput? input)
    {
        if (_queryPrompt is not null && input != EmbeddingInput.Query)
            throw new UsageException("--query-prompt is for --input query");
        if (_documentPrompt is not null && input != EmbeddingInput.Document)
            throw new UsageException("--document-prompt is for --input document");
    }

    /// <summary>Whether a path is that of a model which makes vectors, a folder of sentence-transformers or a <c>.gguf</c> file.</summary>
    internal static bool IsEmbedder(string path)
    {
        // Only a model that labels texts is loaded here, and the refusal of another one names the class that loads it.
        try
        {
            TextClassifier.Load(path).Dispose();
            return false;
        }
        catch (UnsupportedFormatException e)
        {
            return e.Message.EndsWith($"{nameof(EmbeddingModel)}.", StringComparison.Ordinal);
        }
    }

    internal EmbeddingModel Load(string path) => EmbeddingModel.Load(path, options =>
        {
            _device.Configure(options);
            (options.QueryPrompt, options.DocumentPrompt) = (_queryPrompt, _documentPrompt);
        });
}
