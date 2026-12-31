namespace Darkraise.Llm;

/// <summary>What kind of failure an <see cref="LlmError"/> is.</summary>
public enum LlmErrorKind
{
    /// <summary>The provider refused the request as wrong; its message says what.</summary>
    InvalidRequest,

    /// <summary>The client can tell that the provider has no way to do what was asked; nothing was sent.</summary>
    Unsupported,

    /// <summary>The key is missing or wrong.</summary>
    Authentication,

    /// <summary>The key may not do this.</summary>
    PermissionDenied,

    /// <summary>There is no such model or address.</summary>
    NotFound,

    /// <summary>The credit, the quota or a spending limit is used up. Waiting does not help soon.</summary>
    Billing,

    /// <summary>The prompt does not fit into the model's context, or the request is too large.</summary>
    ContextTooLong,

    /// <summary>Too many requests or tokens for now.</summary>
    RateLimited,

    /// <summary>The provider has no capacity for now, or a model is still loading.</summary>
    Overloaded,

    /// <summary>The provider failed.</summary>
    ServerError,

    /// <summary>The provider was silent for longer than the client waits.</summary>
    Timeout,

    /// <summary>The provider could not be reached.</summary>
    Connection,

    /// <summary>The answer broke off before its end.</summary>
    Interrupted,

    /// <summary>What came back is not what the provider's API says, or passes a limit of the client.</summary>
    InvalidResponse,

    /// <summary>The model or a filter refused to answer.</summary>
    Refused,

    /// <summary>The answer was cut off, so its JSON or its tool calls are not complete.</summary>
    Truncated,

    /// <summary>The answer is not the JSON that was asked for.</summary>
    InvalidOutput,

    /// <summary>A <see cref="ChatSession"/> reached its limit of tool rounds or calls.</summary>
    ToolLimit,
}
