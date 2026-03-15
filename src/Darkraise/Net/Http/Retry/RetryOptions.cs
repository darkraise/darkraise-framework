namespace Darkraise.Net.Http.Retry;

public sealed class RetryOptions
{
    public int MaxRetries { get; set; } = 3;
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(30);
    public BackoffStrategy Strategy { get; set; } = BackoffStrategy.Exponential;
    public Func<HttpResponseMessage, bool>? ShouldRetry { get; set; }

    public static RetryOptions Default => new();
}
