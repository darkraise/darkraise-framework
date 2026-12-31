namespace Darkraise.Llm;

/// <summary>How texts are embedded.</summary>
public sealed record EmbeddingOptions
{
    /// <summary>The embedding model, in place of the client's.</summary>
    public string? Model { get; init; }

    /// <summary>The length of the vectors, for models that let it be chosen.</summary>
    public int? Dimensions { get; init; }
}
