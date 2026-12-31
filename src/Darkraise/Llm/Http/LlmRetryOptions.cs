namespace Darkraise.Llm.Http;

/// <summary>When a request is sent again.</summary>
public sealed class LlmRetryOptions
{
    /// <summary>How often after the first attempt; 4 by default, 0 for never.</summary>
    public int MaxRetries { get; set; } = 4;

    /// <summary>The first wait, doubled for each further one; one second by default.</summary>
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The longest wait; one minute by default. When the provider asks for a longer one, the call fails at once and says how long.
    /// </summary>
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Whether to send again when an answer was lost: a timeout, or a connection that broke. The provider may charge for both.
    /// False by default.
    /// </summary>
    public bool RetryLostAnswers { get; set; }
}
