namespace Darkraise.Llm.Http;

/// <summary>Decides whether the request of one call is sent again, and counts how often it was.</summary>
/// <param name="options">The limits.</param>
/// <param name="model">The model, for the log; or null.</param>
internal sealed class RetryBudget(LlmRetryOptions options, string? model)
{
    internal string? Model => model;

    /// <summary>How often the request was sent again.</summary>
    internal int Retries { get; private set; }

    internal int MaxRetries => options.MaxRetries;

    /// <summary>Takes one more attempt, when there is one and it can help.</summary>
    /// <param name="error">How the last attempt ended.</param>
    /// <param name="wasSent">Whether the provider may have received the request.</param>
    /// <param name="advice">What the provider says of sending it again, or null.</param>
    /// <returns>How long to wait first, or null when the error is final.</returns>
    internal TimeSpan? TakeNext(LlmError error, bool wasSent, bool? advice)
    {
        if (Retries >= options.MaxRetries || advice == false || !CanHelp(error.Kind, wasSent, advice))
            return null;
        if (error.RetryAfter > options.MaxDelay)
            return null;

        var wait = error.RetryAfter ?? Backoff();
        Retries++;
        return wait;
    }

    private bool CanHelp(LlmErrorKind kind, bool wasSent, bool? advice) =>
        kind switch
        {
            LlmErrorKind.Billing => false,
            LlmErrorKind.RateLimited or LlmErrorKind.Overloaded or LlmErrorKind.ServerError => true,
            LlmErrorKind.Connection => !wasSent || options.RetryLostAnswers,
            LlmErrorKind.Timeout or LlmErrorKind.Interrupted => options.RetryLostAnswers,
            _ => advice == true,
        };

    private TimeSpan Backoff()
    {
        // The factor spreads the calls of many clients that failed together.
        var ticks = options.BaseDelay.Ticks * Math.Pow(2, Retries) * (0.5 + Random.Shared.NextDouble());
        return ticks < options.MaxDelay.Ticks ? TimeSpan.FromTicks((long)ticks) : options.MaxDelay;
    }
}
