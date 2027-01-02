namespace Darkraise.Llm;

/// <summary>Turns texts into vectors.</summary>
public interface IEmbeddingClient
{
    /// <summary>Gets one vector for each text, in the order of the texts, in one request. How many texts it may hold is the provider's rule.</summary>
    Task<LlmResult<EmbeddingBatch>> EmbedAsync(
        IReadOnlyList<string> texts,
        EmbeddingOptions? options = null,
        CancellationToken cancellationToken = default
    );
}
