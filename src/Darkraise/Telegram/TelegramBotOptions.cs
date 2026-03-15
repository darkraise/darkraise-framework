using System.Net;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Telegram;

public sealed class TelegramBotOptions
{
    public string BotToken { get; set; } = "";
    public string BaseApiUrl { get; set; } = TelegramConstants.DefaultApiUrl;
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(100);
    public IWebProxy? Proxy { get; set; }
    public RetryOptions? Retry { get; set; }
}
