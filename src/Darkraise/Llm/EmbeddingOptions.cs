namespace Darkraise.Llm;

/// <summary>How texts are embedded.</summary>
public sealed record EmbeddingOptions
{
    /// <summary>The embedding model, in place of the client's.</summary>
    public string? Model { get; init; }

    /// <summary>The length of the vectors, for models that let it be chosen.</summary>
    public int? Dimensions { get; init; }

    /// <summary>What the texts are for, when the model tells queries from documents; null embeds them as they are.</summary>
    /// <remarks>Only a model of this process takes it. A hosted provider's client refuses it.</remarks>
    public EmbeddingInput? Input { get; init; }
}

/// <summary>What a text is for that is embedded.</summary>
public enum EmbeddingInput
{
    /// <summary>It searches.</summary>
    Query,

    /// <summary>It is to be found.</summary>
    Document,
}
