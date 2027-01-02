namespace Darkraise.Inference.Cli;

/// <summary>The options that a model has which makes vectors.</summary>
internal sealed class EmbedderOptions(CommandLine line)
{
    private readonly DeviceOptions _device = new(line);
    private readonly string? _queryPrompt = line.TakeValue("--query-prompt");
    private readonly string? _documentPrompt = line.TakeValue("--document-prompt");

    /// <summary>Whether a path is that of a folder of sentence-transformers.</summary>
    internal static bool IsEmbedder(string path) => File.Exists(Path.Combine(path, "modules.json"));

    internal EmbeddingModel Load(string path) => EmbeddingModel.Load(path, options =>
        {
            _device.Configure(options);
            (options.QueryPrompt, options.DocumentPrompt) = (_queryPrompt, _documentPrompt);
        });
}
