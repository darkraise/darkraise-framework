namespace Darkraise.Llm;

/// <summary>Counts the tokens of a request without answering it.</summary>
public interface ITokenCounter
{
    /// <summary>Gets the size of the prompt that the request would send.</summary>
    Task<LlmResult<long>> CountTokensAsync(ChatRequest request, CancellationToken cancellationToken = default);
}
