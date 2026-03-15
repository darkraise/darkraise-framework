namespace Darkraise.Telegram.Polling;

public sealed class PollingOptions
{
    public int Timeout { get; set; } = TelegramConstants.DefaultPollingTimeout;
    public int Limit { get; set; } = TelegramConstants.DefaultPollingLimit;
    public string[]? AllowedUpdates { get; set; }
    public TimeSpan ErrorRetryDelay { get; set; } = TimeSpan.FromSeconds(5);
}
