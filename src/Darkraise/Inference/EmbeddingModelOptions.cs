namespace Darkraise.Inference;

/// <summary>How an <see cref="EmbeddingModel"/> is loaded.</summary>
public sealed class EmbeddingModelOptions : ModelLoadOptions
{
    /// <summary>What stands before a query; null for what the files say, and empty for nothing.</summary>
    public string? QueryPrompt { get; set; }

    /// <summary>What stands before a document; null for what the files say, and empty for nothing.</summary>
    public string? DocumentPrompt { get; set; }
}
