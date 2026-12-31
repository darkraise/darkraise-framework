namespace Darkraise.Llm;

/// <summary>Why there is no answer.</summary>
/// <param name="Kind">What kind of failure it is.</param>
/// <param name="Message">What happened, in the provider's words where there are any. It never holds the API key.</param>
public sealed record LlmError(LlmErrorKind Kind, string Message)
{
    /// <summary>The HTTP status, or null.</summary>
    public int? StatusCode { get; init; }

    /// <summary>The provider's own code, such as <c>overloaded_error</c>, or null.</summary>
    public string? Code { get; init; }

    /// <summary>The provider's id of the request, for its support, or null.</summary>
    public string? RequestId { get; init; }

    /// <summary>How long the provider asks to wait, or null.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>The start of the error body, at most 64 KiB, without the API key; or null.</summary>
    public string? Body { get; init; }

    /// <summary>Whether the same request may succeed later.</summary>
    public bool IsTransient =>
        Kind
            is LlmErrorKind.RateLimited
                or LlmErrorKind.Overloaded
                or LlmErrorKind.ServerError
                or LlmErrorKind.Timeout
                or LlmErrorKind.Connection
                or LlmErrorKind.Interrupted;
}
