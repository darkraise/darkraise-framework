namespace Darkraise.Telegram;

public sealed class TelegramException(int errorCode, string description)
    : Exception($"Telegram API error {errorCode}: {description}")
{
    public int ErrorCode { get; } = errorCode;
    public string Description { get; } = description;
}
