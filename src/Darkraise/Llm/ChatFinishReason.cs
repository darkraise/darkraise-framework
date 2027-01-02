namespace Darkraise.Llm;

/// <summary>Why an answer ended.</summary>
public enum ChatFinishReason
{
    /// <summary>The provider gave no reason, because the call failed: <see cref="ChatResponse.Error"/> says why.</summary>
    None,

    /// <summary>The model was done, or met a stop sequence.</summary>
    Stop,

    /// <summary>The token limit or the end of the context cut the answer off.</summary>
    Length,

    /// <summary>The model waits for the results of its tool calls.</summary>
    ToolCalls,

    /// <summary>The model or a filter refused.</summary>
    Refusal,

    /// <summary>Something else; see <see cref="ChatResponse.RawFinishReason"/>.</summary>
    Other,
}
